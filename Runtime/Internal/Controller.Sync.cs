using System;
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace Yamadev.YamaStream
{
  public partial class Controller
  {
    // Every client checks its video against the shared time once a second,
    // and seeks only when it is 0.9 s of real time off (issue #235). The 0.9 s
    // is VizVid's, though VizVid checks every 0.5 s and measures the 0.9 s in
    // video time, not real time. The 0.3 s used before was less than what a
    // seek itself costs, so a client that seeked was off again by the next
    // check. They were fields, but no inspector showed them, and a value saved
    // in a world would have kept the old timing.
    private const float SYNC_INTERVAL = 1f;
    private const float SYNC_MARGIN = 0.9f;
    [UdonSynced] private float _syncedVideoTime = 0;
    // The server time (Networking.GetServerTimeInMilliseconds) when
    // _syncedVideoTime was taken, or 0 while there is none. GetNetworkDateTime,
    // used before, stays on the local clock on a client whose date sync fails,
    // and that client played off by its clock's error for good (issue #237).
    // The value wraps, so it is only compared through CalculateServerDeltaTime.
    // Its type changed with it, so VRChat keeps instances of older builds apart.
    [UdonSynced] private int _syncedServerTimeMs = 0;
    // Which selection of a track this is; only compared for being the same.
    [UdonSynced] private int _trackVersion = 0;
    // The track last taken from what is shared, or shared from here.
    private int _appliedTrackVersion = 0;
    private string _appliedUrl = string.Empty;
    private int _appliedHandlerIndex = 0;
    private float _lastSync = 0;
    // Where the video was at the last check, or where it was sent by a seek.
    private float _lastCheckedVideoTime = -1f;
    // The shared time last placed by: a new one is the owner's seek, pause or
    // play, and is followed exactly, while other synced changes are not.
    private int _appliedSyncedServerTimeMs = 0;
    private float _localDelay = 0;

    // A load can finish before or after the owner's state arrives. Both
    // paths use this decision, as does a new owner already ready to start.
    private bool _startRequested;
    // This player's video is being brought to what is shared, which must not
    // share its place in turn: a load that follows a running time would send
    // everyone to the start.
    private bool _followingShared;

    private void ApplySyncedState()
    {
      if (SyncedState == PlayerState.Idle)
      {
        if (Stopped && !IsError && !RetryWaiting) return;
        StopAndReport();
        return;
      }
      if (Stopped || IsLoading || !ActiveHandler.IsReady) return;
      _followingShared = true;
      switch (SyncedState)
      {
        case PlayerState.Starting:
          if (!Networking.IsOwner(gameObject))
          {
            // It started here before someone still loading, who had not heard
            // of that, became the owner: the start is theirs to give now.
            if (IsPlaying) ActiveHandler.Pause();
            break;
          }
          if (_startRequested) break;
          _startRequested = true;
          ActiveHandler.Play();
          // One that started here before, while the player was someone
          // else's, was paused then, and AVPro tells of no second start.
          if (_startRequested && ActiveHandler.HasStarted) AfterVideoStarted();
          break;
        case PlayerState.Playing:
          if (!IsPlaying) ActiveHandler.Play();
          break;
        case PlayerState.Paused:
          if (!Paused) ActiveHandler.Pause();
          break;
      }
      _followingShared = false;
    }

    public float LocalDelay
    {
      get => _localDelay;
      set
      {
        _localDelay = value;
        EnsureVideoTime(true);
        int len = _listeners.Length;
        for (int i = 0; i < len; i++)
        {
          var listener = _listeners[i];
          if (Utilities.IsValid(listener)) listener.AfterLocalDelayChanged(value);
        }
      }
    }

    private void UpdateSyncedVideoTime(float time)
    {
      _syncedVideoTime = Mathf.Clamp(time - _localDelay, 0f, Duration);
      _syncedServerTimeMs = SharedClockNow();
    }

    // Before the speed changes, or a pause: the time shared so far ran at the
    // old speed. An owner whose own video is still loading, failed, or has yet
    // to be brought to the shared time, has no place to read, and moves the
    // shared time on instead.
    private void CloseSyncedVideoTime()
    {
      if (!SharesPlayback) return;
      if (CanControl && !_followingShared)
      {
        UpdateSyncedVideoTime(VideoTime);
        return;
      }
      if (!HasSyncedVideoTime || SyncedState != PlayerState.Playing) return;
      _syncedVideoTime += SecondsSinceSyncedVideoTime() * _speed;
      _syncedServerTimeMs = SharedClockNow();
    }

    // 0 means that there is no shared time.
    private int SharedClockNow()
    {
      int now = Networking.GetServerTimeInMilliseconds();
      return now == 0 ? 1 : now;
    }

    private void ResetSyncedVideoTime()
    {
      _syncedVideoTime = 0;
      _syncedServerTimeMs = 0;
    }

    // Made of the time and of who selects: two players who each take the
    // owner's place and select, before either hears of the other, would count
    // up from the same version to the same one, and the player whose track
    // was replaced would keep playing it.
    private int NextTrackVersion()
    {
      int version = (Networking.GetServerTimeInMilliseconds() << 7) | (Networking.LocalPlayer.playerId & 127);
      return version == _trackVersion ? version + 128 : version;
    }

    private bool HasSyncedVideoTime => _syncedServerTimeMs != 0;

    // CalculateServerDeltaTime takes seconds, as GetServerTimeInSeconds gives.
    private float SecondsSinceSyncedVideoTime()
    {
      return (float)Networking.CalculateServerDeltaTime(Networking.GetServerTimeInSeconds(), _syncedServerTimeMs * 0.001);
    }

    private void EnsureVideoTime(bool force = false)
    {
      if (!HasSyncedVideoTime || Stopped || IsLoading || IsLive || Duration <= 0f)
      {
        _lastSync = Time.time;
        return;
      }

      float offset = Paused ? 0 : SecondsSinceSyncedVideoTime() * Speed;
      float targetTime = Mathf.Clamp(_syncedVideoTime + offset + _localDelay, 0, Duration);
      if (force || Mathf.Abs(VideoTime - targetTime) / Mathf.Max(Speed, 0.1f) >= SYNC_MARGIN)
      {
        SeekLocal(targetTime);
        _lastCheckedVideoTime = targetTime;
      }

      _lastSync = Time.time;
    }

    // The check made once a second while playing. A video that has not moved
    // since the last check is buffering, or stuck at the place a seek sent it
    // to: seeking again would throw away what has loaded and leave it stuck.
    private void CheckVideoTime()
    {
      float videoTime = VideoTime;
      bool moving = videoTime != _lastCheckedVideoTime;
      _lastCheckedVideoTime = videoTime;
      if (!moving)
      {
        _lastSync = Time.time;
        return;
      }
      EnsureVideoTime();
    }

    // What is shared changes only when the owner selects a track or stops,
    // not with what plays here: whoever takes the owner's place, for whatever
    // reason, passes on the track that everyone has.
    private void ShareTrack(object[] track)
    {
      _title = TrackUtils.GetTitle(track);
      _url = TrackUtils.GetUrl(track);
      _trackExtension = TrackUtils.GetExtension(track);
      MarkSharedTrackApplied();
    }

    private void MarkSharedTrackApplied()
    {
      _appliedTrackVersion = _trackVersion;
      _appliedUrl = SharedUrl;
      _appliedHandlerIndex = _handlerIndex;
    }

    private string SharedUrl => Utilities.IsValid(_url) ? _url.Get() : string.Empty;

    private bool HasSharedTrack => !string.IsNullOrEmpty(SharedUrl);

    // The history gets the track that everyone had, made from what is shared:
    // this player's own copy may be gone, as after an error.
    private void EndSharedTrack()
    {
      if (HasSharedTrack && Utilities.IsValid(_history))
      {
        UpdateSharedTitle();
        _history.AddTrack(BuildSyncedTrack(SyncedHandlerIndex()));
      }
      ShareTrack(TrackUtils.CreateEmptyTrack());
      ResetSyncedVideoTime();
      RequestSerialization();
    }

    // A title can be found after its track was shared. One shared already is
    // kept by a player whose own copy has none.
    private void UpdateSharedTitle()
    {
      string title = TrackUtils.GetTitle(Track);
      if (!string.IsNullOrEmpty(title) && TrackUtils.GetUrl(Track).Get() == SharedUrl) _title = title;
    }

    public override void OnPreSerialization() => UpdateSharedTitle();

    // The player the owner shares, or the one in use when the shared index
    // is not one of ours.
    private int SyncedHandlerIndex()
    {
      int handlerIndex = _handlerIndex;
      if (IsValidHandlerIndex(handlerIndex)) return handlerIndex;
      return Mathf.Max(Array.IndexOf(_videoPlayerHandlers, Handler), 0);
    }

    // The track the owner shares, as played on the given player.
    private object[] BuildSyncedTrack(int handlerIndex)
    {
      bool hasSyncedExtension = _trackExtension != null && _trackExtension.Length > 0;
      return hasSyncedExtension
        ? TrackUtils.NewTrackWithExtension(_videoPlayerHandlers[handlerIndex].Type, _title, _url, _trackExtension)
        : TrackUtils.NewTrack(_videoPlayerHandlers[handlerIndex].Type, _title, _url);
    }

    // What a retry or a reload loads: the track that everyone has, also when
    // this player's own copy is gone.
    private object[] TrackToLoadAgain => _isLocal ? Track : BuildSyncedTrack(SyncedHandlerIndex());

    public override void OnDeserialization()
    {
      int handlerIndex = SyncedHandlerIndex();
      object[] track = BuildSyncedTrack(handlerIndex);

      int len = _listeners.Length;
      for (int i = 0; i < len; i++)
      {
        var listener = _listeners[i];
        if (Utilities.IsValid(listener)) listener.AfterTrackSynced();
      }

      // The URL and the player as well: two selections made in the same
      // millisecond can still have the same version (NextTrackVersion keeps
      // seven bits of the player's number).
      bool trackChanged = _trackVersion != _appliedTrackVersion
        || SharedUrl != _appliedUrl || _handlerIndex != _appliedHandlerIndex;
      MarkSharedTrackApplied();

      // Switching the player tells the listeners; the same player now chosen,
      // or now switched to by a track, has to be told on its own.
      bool handlerChanged = _videoPlayerHandlers[handlerIndex] != Handler;
      bool fromTrackChanged = _handlerFromTrack != _appliedHandlerFromTrack;
      _appliedHandlerFromTrack = _handlerFromTrack;
      SwitchToHandlerIndex(handlerIndex);
      if (fromTrackChanged && !handlerChanged) NotifyPlayerHandlerChanged();
      if (SyncedState != PlayerState.Idle && trackChanged && HasSharedTrack)
      {
        LoadTrackLocal(track, false);
      }

      ApplySyncedState();
      bool newSharedTime = _syncedServerTimeMs != _appliedSyncedServerTimeMs;
      _appliedSyncedServerTimeMs = _syncedServerTimeMs;
      EnsureVideoTime(newSharedTime);
    }
  }
}
