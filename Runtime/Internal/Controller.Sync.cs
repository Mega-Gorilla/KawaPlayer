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
    // What the video player gave as the place at the last check, or right
    // after a move since.
    private float _lastCheckedVideoTime = -1f;
    // How many checks in a row have found that the video went on.
    private int _wentOnFor;
    // The shared time last placed by: a new one is the owner's seek, pause or
    // play, and is followed exactly, while other synced changes are not.
    private int _appliedSyncedServerTimeMs = 0;
    private float _localDelay = 0;

    // A load can finish before or after the owner's state arrives. Both
    // paths use this decision, as does a new owner already ready to start.
    private bool _startRequested;
    // This player's video ended while someone else was the owner, whose own
    // still played. Whoever becomes the owner then has no end to come.
    private bool _videoEnded;
    // It was moved back from its end, and has not played since: it plays on
    // once the listeners have been told of the move, or, moved while paused,
    // with the next play. Moved to its end again before that, it has ended.
    private bool _resumeDue;
    // This player's delay puts its video before the beginning, where it cannot
    // be: it is placed once the shared place has gone far enough.
    private bool _beforeBeginning;

    // Where the video was moved to last, from where, how much of it may have
    // played since, and how many moves it may still have to make. VRChat does
    // not tell when a move is done. Until then the video player may give the
    // place it was at before, and, as Unity Video Player makes several one
    // after the other, that of an earlier move.
    private const float MOVED_MARGIN = 0.2f;
    private const float PLAYED_MARGIN = 0.5f;
    private float _movedTo;
    private float _movedFrom;
    private float _playedSinceMove;
    private float _playingFrom;
    private int _movesOpen;
    private const float LOOK_INTERVAL = 0.1f;
    private float _nextLook;
    private float _lastSeenVideoTime;

    // The move being told of (MoveVideo).
    private const int MOVE_ROUNDS = 3;
    private bool _tellingMove;
    private bool _moveUntold;

    private void ApplySyncedState()
    {
      if (SyncedState == PlayerState.Idle)
      {
        if (Stopped && !IsError && !RetryWaiting) return;
        StopAndReport();
        return;
      }
      if (Stopped || IsLoading || !ActiveHandler.IsReady) return;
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
          if (!_startRequested || !ActiveHandler.HasStarted) break;
          // One that started here before, while the player was someone
          // else's, was paused then, and AVPro tells of no second start. It
          // starts for everyone from the beginning, as at the first start:
          // the place it was paused at has this player's own delay in it.
          SeekLocal(0f);
          if (_startRequested) StartAt(0f);
          break;
        case PlayerState.Playing:
          // One that ended here stays there until it is moved from its end.
          if (!IsPlaying && !_videoEnded) ActiveHandler.Play();
          break;
        case PlayerState.Paused:
          if (!Paused) ActiveHandler.Pause();
          break;
      }
    }

    public float LocalDelay
    {
      get => _localDelay;
      set
      {
        if (value == _localDelay) return;
        _localDelay = value;
        EnsureVideoTime(true);
        int len = _listeners.Length;
        for (int i = 0; i < len; i++)
        {
          var listener = _listeners[i];
          if (Utilities.IsValid(listener)) listener.AfterLocalDelayChanged(_localDelay);
        }
      }
    }

    private void ShareVideoTime(float time)
    {
      _syncedVideoTime = Mathf.Clamp(time, 0f, Duration);
      MarkSharedTime(SharedClockNow());
    }

    // Where the video is for everyone.
    private float SharedVideoPlace()
    {
      return SyncedState == PlayerState.Playing ? _syncedVideoTime + SecondsSinceSyncedVideoTime() * _speed : _syncedVideoTime;
    }

    // Before a play, a pause or a change of speed: shares the same place as of
    // now. It never comes from this player's own video, which may be loading,
    // have failed, or still give the place it was at before a seek.
    private void ShareVideoPlace()
    {
      if (!SharesPlayback || !HasSyncedVideoTime) return;
      _syncedVideoTime = SharedVideoPlace();
      // While this player's video is held up, the shared time may run past the
      // end of a repeated section, which it goes back at.
      if (RepeatUtils.IsOn(_repeat))
        _syncedVideoTime = Mathf.Min(_syncedVideoTime, RepeatUtils.GetEndTime(_repeat) - _localDelay);
      MarkSharedTime(SharedClockNow());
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
      MarkSharedTime(0);
    }

    // A time shared from here is one this player goes by already: it is not
    // placed by it again when someone else becomes the owner and sends it back.
    private void MarkSharedTime(int serverTimeMs)
    {
      _syncedServerTimeMs = serverTimeMs;
      _appliedSyncedServerTimeMs = serverTimeMs;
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

      float place = SharedVideoPlace() + _localDelay;
      bool leavesBeginning = _beforeBeginning && place >= 0f;
      _beforeBeginning = place < 0f;
      float targetTime = Mathf.Clamp(place, 0, Duration);
      // In seconds of real time. The owner's video, which goes back at the end
      // of a repeated section, is not taken past it.
      if (force || leavesBeginning || Mathf.Abs(VideoTime - targetTime) / Mathf.Max(_speed, 0.1f) >= SYNC_MARGIN)
      {
        if (!force && OwnsPlayback && RepeatUtils.IsOn(_repeat) && targetTime > RepeatUtils.GetEndTime(_repeat))
          SetTime(RepeatUtils.GetStartTime(_repeat));
        else
          SeekLocal(targetTime);
      }

      _lastSync = Time.time;
    }

    // Whether the video can have played on from one place to another since it
    // was moved last. While it is paused, it plays nothing.
    private bool CanHavePlayed(float from, float to)
    {
      float since = _playedSinceMove + (IsPlaying ? (Time.time - _playingFrom) * _speed : 0f);
      return to - from >= -MOVED_MARGIN && to - from <= since + MOVED_MARGIN;
    }

    // When it is paused, and before the speed changes: what has played so far
    // did so at the speed there was.
    private void CountPlayed()
    {
      _playedSinceMove += (Time.time - _playingFrom) * _speed;
      _playingFrom = Time.time;
    }

    // Only a move takes a video back (a loop does too, and leaves none open), so
    // one that went back has made one. While a short section is repeated, the
    // next move comes before the check made once a second can tell that the last
    // is done, and they would add up. That check counts anew, or it would take
    // the same move off twice.
    private void LookForMoveBack()
    {
      _nextLook = Time.time + LOOK_INTERVAL;
      float videoTime = VideoTime;
      if (videoTime < _lastSeenVideoTime - MOVED_MARGIN)
      {
        _movesOpen--;
        _wentOnFor = 0;
      }
      _lastSeenVideoTime = videoTime;
    }

    // Where the video is, or is on its way to. VideoTime is what the video
    // player gives, which may be a place it is about to leave.
    public float VideoPlace
    {
      get
      {
        float time = VideoTime;
        return _movesOpen == 0 || CanHavePlayed(_movedTo, time) ? time : _movedTo;
      }
    }

    // Whether the video plays on, with no move left to make.
    public bool VideoGoesOn => _movesOpen == 0 && _wentOnFor >= 2;

    // The check made once a second while playing. A video that has not gone on
    // since the last check is buffering, or still has a move to make: moving it
    // again would throw away what has loaded, and leave it stuck. A move can
    // look like going on, once each, wherever it leads, so the video has to go
    // on for more checks than there are moves left.
    private void CheckVideoTime()
    {
      float videoTime = VideoTime;
      float played = (videoTime - _lastCheckedVideoTime) / Mathf.Max(_speed, 0.1f);
      _lastCheckedVideoTime = videoTime;
      _wentOnFor = played > 0f && played <= Time.time - _lastSync + PLAYED_MARGIN ? _wentOnFor + 1 : 0;
      if (_wentOnFor > _movesOpen) _movesOpen = 0;
      if (!VideoGoesOn)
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
      bool ended = HasSharedTrack;
      UpdateSharedTitle();
      object[] track = BuildSyncedTrack(SyncedHandlerIndex());
      ShareTrack(TrackUtils.CreateEmptyTrack());
      ResetSyncedVideoTime();
      RequestSerialization();
      if (ended && Utilities.IsValid(_history)) _history.AddTrack(track);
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
      if (SyncedState == PlayerState.Idle)
      {
        // Stopped to change the player: as where it was changed, no listener
        // may answer that stop with a track.
        _replacing = _videoPlayerHandlers[SyncedHandlerIndex()] != Handler;
        ApplySyncedState();
        _replacing = false;
        // A listener answered the stop with a track: that is the newer choice.
        if (SyncedState != PlayerState.Idle) return;
      }

      // Read after that stop: a listener may have chosen another player.
      int handlerIndex = SyncedHandlerIndex();
      bool handlerChanged = _videoPlayerHandlers[handlerIndex] != Handler;
      object[] track = BuildSyncedTrack(handlerIndex);

      // The URL and the player as well: two selections made in the same
      // millisecond can still have the same version (NextTrackVersion keeps
      // seven bits of the player's number).
      bool trackChanged = _trackVersion != _appliedTrackVersion
        || SharedUrl != _appliedUrl || _handlerIndex != _appliedHandlerIndex;
      MarkSharedTrackApplied();

      // Switching the player tells the listeners; the same player now chosen,
      // or now switched to by a track, has to be told on its own.
      bool fromTrackChanged = _handlerFromTrack != _appliedHandlerFromTrack;
      _appliedHandlerFromTrack = _handlerFromTrack;
      bool newTrack = SyncedState != PlayerState.Idle && trackChanged && HasSharedTrack;
      _replacing = newTrack;
      _receiving = newTrack;
      SwitchToHandlerIndex(handlerIndex);
      if (fromTrackChanged && !handlerChanged) NotifyPlayerHandlerChanged();
      if (newTrack) LoadTrackLocal(track, false);

      ApplySyncedState();
      if (_syncedServerTimeMs != _appliedSyncedServerTimeMs)
      {
        _appliedSyncedServerTimeMs = _syncedServerTimeMs;
        EnsureVideoTime(true);
      }
      NotifyTrackSynced();
    }

    private void NotifyTrackSynced()
    {
      int len = _listeners.Length;
      for (int i = 0; i < len; i++)
      {
        var listener = _listeners[i];
        if (Utilities.IsValid(listener)) listener.AfterTrackSynced();
      }
    }
  }
}
