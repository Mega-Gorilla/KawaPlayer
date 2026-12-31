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
    [UdonSynced] private float _syncedVideoTime = 0;
    // The server time (Networking.GetServerTimeInMilliseconds) when
    // _syncedVideoTime was taken, or 0 while there is none. GetNetworkDateTime,
    // used before, stays on the local clock on a client whose date sync fails,
    // and that client played off by its clock's error for good (issue #237).
    // The value wraps, so it is only compared through CalculateServerDeltaTime.
    // Its type changed with it, so VRChat keeps instances of older builds apart.
    [UdonSynced] private int _syncedServerTimeMs = 0;
    // How long the video is that the shared time was taken from, while it may be
    // the one of the track chosen before (MayBeEarlier), also once that one is
    // over and all wait for the next. 0: a time to go by as it is.
    [UdonSynced] private float _syncedLength = 0;
    // How long the owner's own video is, once an owner has taken that time over
    // for whatever they have open (TakeSharedTime). 0: the time is their own.
    [UdonSynced] private float _ownerLength = 0;
    // The shared time is that of a live stream, told by the owner's video as it
    // began: a player whose own is still loading, or has failed, cannot tell.
    [UdonSynced] private bool _syncedLive = false;
    // Which selection of a track this is; only compared for being the same.
    [UdonSynced] private int _trackVersion = 0;
    // The track last taken from what is shared, or shared from here.
    private int _appliedTrackVersion = 0;
    private string _appliedUrl = string.Empty;
    private int _appliedHandlerIndex = 0;
    private float _lastSync = 0;
    // Where the video was at the last check.
    private float _lastCheckedVideoTime = -1f;
    // The shared time last placed by: a new one is the owner's seek, pause or
    // play, and is followed exactly, while other synced changes are not.
    private int _appliedSyncedServerTimeMs = 0;
    // What was shared with it, and how fast the shared place went on from
    // there: 0 in a pause.
    private float _appliedSyncedVideoTime = 0f;
    private float _appliedRate = 0f;
    private float _localDelay = 0;

    // A load can finish before or after the owner's state arrives. Both
    // paths use this decision, as does a new owner already ready to start.
    private bool _startRequested;
    // This player's delay puts its video before the beginning, where it cannot
    // be: it is placed once the shared place has gone far enough.
    private bool _beforeBeginning;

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
          if (!SharesPlayback)
          {
            // It started here before someone still loading, who had not heard
            // of that, became the owner: the start is theirs to give now.
            if (IsPlaying) ActiveHandler.Pause();
            break;
          }
          if (_startRequested) break;
          // Seen already, it is not played again in place of the track chosen.
          if (AwaitsChosen)
          {
            if (Time.time < ActiveHandler.GivesWayUntil)
            {
              if (LookAgain(ActiveHandler.GivesWayUntil)) NotifyTrackSynced();
            }
            else if (ActiveHandler.AtEnd) SettleEnd(false);
            // Paused as the owner's was over, it stands short of its end here.
            else FinishTrack();
            break;
          }
          // Moved a moment ago, by the time of the video before it: moved once
          // more now, for the beginning, it might stand still.
          if (Time.time < ActiveHandler.MovesLostUntil)
          {
            if (IsPlaying) ActiveHandler.Pause();
            if (LookAgain(ActiveHandler.MovesLostUntil)) NotifyTrackSynced();
            break;
          }
          _startRequested = true;
          ActiveHandler.Play();
          if (!_startRequested || !ActiveHandler.HasStarted) break;
          // One that started here before, while the player was someone
          // else's, was paused then, and AVPro tells of no second start. It
          // starts for everyone from the beginning, as at the first start:
          // the place it was paused at has this player's own delay in it.
          StartFromBeginning();
          break;
        case PlayerState.Playing:
          // One that ended here stays there until it is moved from its end.
          if (!IsPlaying && !ActiveHandler.AtEnd) ActiveHandler.Play();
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
        ForgetPlaceChosen();
        PlaceVideo(0f);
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
      ForgetPlaceChosen();
      // One that is loading gives no length to end at.
      float duration = Duration;
      _syncedLength = MayBeEarlier ? duration : 0f;
      _ownerLength = 0f;
      _syncedVideoTime = Mathf.Max(duration > 0f ? Mathf.Min(time, duration) : time, 0f);
      MarkSharedTime(SharedClockNow());
    }

    // Where the video is for everyone. A live stream takes no speed.
    private float SharedVideoPlace()
    {
      if (SyncedState != PlayerState.Playing) return _syncedVideoTime;
      return _syncedVideoTime + SecondsSinceSyncedVideoTime() * (_syncedLive ? 1f : _speed);
    }

    // The section that repeats (issue #398). The shared time runs on past its
    // end, and every player works out from it, for themselves, which round this
    // is and where in it the video belongs. So the owner sends no time each
    // round, and a player whose seek takes long moves nobody else.
    private const float SECTION_CHECK_INTERVAL = 0.5f;
    // In local mode, by the video itself.
    private const float LOCAL_SECTION_CHECK_INTERVAL = 0.1f;
    // One shorter would seek all the time (FitSection).
    private const float SHORTEST_SECTION = 1f;
    // The start may come out a little before itself, once a delay was taken
    // off and put on again: that is not the end of the round before.
    private const float SECTION_ROUNDING = 0.005f;
    // How far from the shared place this player's video was last put (MoveVideo).
    private float _ownOffset;

    // The same on every player, also on one whose own video has failed and
    // gives no length: it may be the owner, and pause or turn the section off.
    // Without a shared time yet, _syncedLive tells of the track before.
    private bool RepeatsSection => RepeatUtils.IsOn(_repeat) && !(_syncedLive && HasSyncedVideoTime) && !IsLive;
    private float SectionStart => RepeatUtils.GetStartTime(_repeat);
    private float SectionEnd => RepeatUtils.GetEndTime(_repeat);
    // Its last few milliseconds are the next round's already (RoundsBefore).
    private bool IsInSection(float place) => place >= SectionStart && place < SectionEnd - SECTION_ROUNDING;

    // The place someone picks, or a video starts at: outside the section that
    // repeats, the section's start.
    private float PickInSection(float place) => RepeatsSection && !IsInSection(place) ? SectionStart : place;

    // Gone round within the section that repeats, if one does.
    private float InSection(float place) => RepeatsSection ? Mathf.Max(place - RoundsBefore(place), SectionStart) : place;

    // How long the rounds before a place took.
    private float RoundsBefore(float place)
    {
      if (!RepeatsSection) return 0f;
      float length = SectionEnd - SectionStart;
      return Mathf.Floor((place - SectionStart + SECTION_ROUNDING) / length) * length;
    }

    private float OwnOffset(float shared)
    {
      if (_syncedLive) return 0f;
      if (_placeChosen >= 0f && !RepeatsSection) return _placeChosen - _syncedVideoTime;
      return _localDelay - RoundsBefore(shared + _localDelay);
    }

    // Whether this player's video was last put in another round, or by another
    // section, than it belongs in.
    private bool BelongsElsewhere => Mathf.Abs(OwnOffset(SharedVideoPlace()) - _ownOffset) > SECTION_ROUNDING * 2f;

    // Turned on, off or changed, by whoever it was, the section can put this
    // player's video, which has a delay of its own, elsewhere: in a pause, where
    // a place chosen does not hold in a section, exactly. One at its end waited
    // there for a round that may not come now, and so did one that looped by
    // itself, a little ahead of everyone. Before TellRepeat.
    private void FollowSection()
    {
      if (HasSharedVideoTime)
      {
        // In a pause always: nothing tells whether the video is where it was
        // last put, and nothing puts it right until it plays.
        if (SyncedState == PlayerState.Paused || _placeChosen >= 0f || BelongsElsewhere || _loopedInSection
          || (RepeatUtils.IsOn(_toldRepeat) && ActiveHandler.AtEnd)) FollowSharedTime();
      }
      // While it plays, or a seek into the section may be under way,
      // _CheckRepeat does.
      else if (_isLocal && SyncedState == PlayerState.Paused && RepeatsSection && !IsInSection(VideoTime)
        && (!IsInSection(_movedTo) || Time.time - _lastMoveTime >= AFTER_MOVE_WAIT)) SeekLocal(SectionStart);
    }

    // How far the new shared place is behind the one gone by until now.
    private float TakenFromPlace()
    {
      float since = (float)Networking.CalculateServerDeltaTime(_syncedServerTimeMs * 0.001, _appliedSyncedServerTimeMs * 0.001);
      return _appliedSyncedVideoTime + since * _appliedRate - _syncedVideoTime;
    }

    // Whether that is only the rounds of the section that was on until now
    // (ChangeSection). No video has to move for that: each goes on in the round
    // it was last put in.
    private bool IsRoundsTaken(float taken)
    {
      if (_repeat == _toldRepeat || !RepeatUtils.IsOn(_toldRepeat) || _syncedLive) return false;
      if (_appliedSyncedServerTimeMs == 0 || !HasSyncedVideoTime) return false;
      float length = RepeatUtils.GetEndTime(_toldRepeat) - RepeatUtils.GetStartTime(_toldRepeat);
      return Mathf.Abs(taken - Mathf.Round(taken / length) * length) <= SECTION_ROUNDING * 2f;
    }

    private void MarkRateApplied() => _appliedRate = SyncedState == PlayerState.Playing ? _speed : 0f;

    // What is shared is the section that repeats, so that everyone sees the
    // one that does: long enough, and within the video.
    // One turned on before the length was known is mended once it is
    // (MendSection).
    private ulong FitSection(ulong repeat)
    {
      if (!RepeatUtils.IsOn(repeat)) return repeat;
      float start = RepeatUtils.GetStartTime(repeat);
      float end = Mathf.Max(RepeatUtils.GetEndTime(repeat), start + SHORTEST_SECTION);
      float duration = Duration;
      if (duration > 0f && end > duration)
      {
        end = duration;
        start = Mathf.Clamp(start, 0f, Mathf.Max(end - SHORTEST_SECTION, 0f));
      }
      return RepeatUtils.GetPackedData(RepeatUtils.NewRepeatStatus(true, start, end));
    }

    // By the owner, once its video is ready, or by the next one, whose video
    // may have been ready before.
    private void MendSection(bool placed) => ChangeSection(FitSection(_repeat), placed);

    // Local mode and a picture have no place but the video's own.
    public bool HasSharedVideoTime => !_isLocal && !IsPicture && HasSyncedVideoTime;

    // The shared time is the time since a live stream began for everyone. No
    // video is moved by it, so nothing is told when it changes but
    // AfterTrackSynced.
    public bool HasSharedLiveTime => _syncedLive && HasSharedVideoTime;

    // Where this player's video belongs by the shared time. The video itself is
    // there only once a seek under way is done. One that failed gives no length
    // to end at. A live stream is placed by nobody, and its own time tells the
    // others nothing: what goes along with it goes by the time since it began
    // for everyone, which no player's delay moves.
    public float SharedVideoTime
    {
      get
      {
        if (!HasSharedVideoTime) return VideoTime;
        float place = Mathf.Max(OwnVideoPlace(), 0f);
        if (_syncedLive) return place;
        float duration = Duration;
        return duration > 0f ? Mathf.Min(place, duration) : place;
      }
    }

    // Before a play, a pause or a change of speed: shares the same place as of
    // now. It never comes from this player's own video, which may be loading,
    // have failed, or still give the place it was at before a seek.
    private void ShareVideoPlace()
    {
      if (!SharesPlayback || !HasSyncedVideoTime) return;
      // A round the video has yet to go back for is still to be made.
      float place = SharedVideoPlace();
      float own = place + _ownOffset;
      float inSection = InSection(place);
      MovePlaceChosen(inSection - _syncedVideoTime);
      _syncedVideoTime = inSection;
      MarkSharedTime(SharedClockNow());
      _ownOffset = own - _syncedVideoTime;
    }

    // 0 means that there is no shared time.
    private int SharedClockNow()
    {
      int now = Networking.GetServerTimeInMilliseconds();
      return now == 0 ? 1 : now;
    }

    private void ResetSyncedVideoTime()
    {
      ForgetPlaceChosen();
      _syncedVideoTime = 0;
      _syncedLength = 0;
      _ownerLength = 0;
      MarkSharedTime(0);
    }

    // A time shared from here is one this player goes by already: it is not
    // placed by it again when someone else becomes the owner and sends it back.
    private void MarkSharedTime(int serverTimeMs)
    {
      _syncedServerTimeMs = serverTimeMs;
      _appliedSyncedServerTimeMs = serverTimeMs;
      _appliedSyncedVideoTime = _syncedVideoTime;
      _ownOffset = OwnOffset(SharedVideoPlace());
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

    public override void OnPreSerialization()
    {
      UpdateSharedTitle();
      MarkRateApplied();
    }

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
      if (_syncedServerTimeMs != _appliedSyncedServerTimeMs) ForgetPlaceChosen();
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
      bool moved = _syncedServerTimeMs != _appliedSyncedServerTimeMs;
      if (moved)
      {
        float taken = TakenFromPlace();
        moved = !IsRoundsTaken(taken);
        if (!moved) _ownOffset += taken;
      }

      _appliedSyncedServerTimeMs = _syncedServerTimeMs;
      _appliedSyncedVideoTime = _syncedVideoTime;
      MarkRateApplied();
      if (moved) FollowSharedTime();
      else if (_repeat != _toldRepeat) FollowSection();
      if (_repeat != _toldRepeat) TellRepeat();
      if (SyncedState == PlayerState.Playing) SettleEnd(false);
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
