using UnityEngine;
using VRC.SDKBase;

namespace Yamadev.YamaStream
{
  // What this player's listeners know of its video's end. Outside the class, as
  // U# takes no type within one.
  public enum EndNews
  {
    None,
    // It has ended, and nobody was told: the video may be the one of the track
    // chosen before, or it waited to be placed elsewhere.
    Held,
    // Told here. Whether the track is over is the owner's to say.
    Told
  }

  // Where this player's video is placed, and whether its end is the track's
  // (issue #409). The video player tells what is so (PlayerHandler.AtEnd and
  // those after it); what follows from it, together with what is shared, is
  // decided here. Only this file changes the placement timer and end state.
  public partial class Controller
  {
    // Drift is measured in real seconds. A tighter margin caused repeated
    // seeks when a seek itself took longer than the allowed drift (#235).
    private const float SYNC_INTERVAL = 1f;
    private const float SYNC_MARGIN = 0.9f;
    // Placed later, when a new shared time is on its way or a move may be lost.
    private const float PLACE_WAIT = 1f;
    // How often the place of a video whose move is held is looked at.
    private const float HELD_INTERVAL = 0.1f;

    private float _lastSync;
    private float _lastCheckedVideoTime = -1f;
    private int _lastSetTimeFrame;
    private float _localDelay;
    // A negative local delay can put the target before the video begins.
    private bool _beforeBeginning;

    // VRChat does not tell when a seek is done, and until then the video player
    // may give the place it was at before, or that of an earlier seek. So a
    // video that was moved is left alone for a while, as VideoTXL does, before
    // a drift is put right.
    private const float AFTER_MOVE_WAIT = 5f;
    private float _lastMoveTime = -AFTER_MOVE_WAIT;

    // The move being told of (MoveVideo).
    private const int MOVE_ROUNDS = 3;
    private bool _tellingMove;
    private bool _moveUntold;
    private float _movedTo;

    // When _PlaceWaitingVideo is due, or 0 for never. One wait at a time: the
    // events sent for the others find that it is not their time.
    private float _placeAt;
    // True only when the timer serves a held seek alone.
    private bool _placeHeld;
    // The last move (_movedTo) was not handed to the video player (HoldMove).
    private bool _moveHeld;
    // Where this player put its own video during a pause, or -1 for nowhere.
    // The shared place cannot give it back: this player's delay may put it
    // before the beginning or after the end, where nothing is shared.
    private float _placeChosen = -1f;

    private EndNews _endNews;
    // Whether this player was the owner as its video ended.
    private bool _endedAsOwner;
    // When _SettleWaitingEnd is due, or 0 for never.
    private float _settleAt;
    // The handler counts the answer before AfterVideoReady. Keep the deadline
    // we were waiting for, independently of when the next check runs.
    private float _answerUntil;

    // While its video waits to be placed it is not where it belongs, so that
    // its end, its loop or a repeated section's end is not gone by.
    private bool PlaceBooked => _placeAt > 0f && !_placeHeld;

    // Counts the tracks loaded here, each selection anew.
    private int _selection;
    // The length of the last video that got ready here, with the selection and
    // the video player it did for, and that of another here before it, for this
    // selection or the one before. The same video loaded anew leaves the latter
    // as it is, however its length comes out this time.
    private float _readyLength;
    private int _readySelection;
    private PlayerHandler _readyHandler;
    private float _lengthBefore;

    // The video here may be the one of the track chosen before: loads for both
    // were under way at the same time, and nothing tells which of them a video
    // player answers.
    private bool MayBeEarlier => ActiveHandler.TookPlace || ActiveHandler.GivesWayUntil > 0f;

    // The video here is the one that the shared time was taken from, where that
    // one may be the earlier one, and not the other: told by its length. Taken
    // over by another owner, that time belongs to no video any more.
    private bool HasSharedVideo => _ownerLength == 0f && IsSameLength(Duration, _syncedLength);

    // 0 is no length. Two live streams are as long.
    private bool IsSameLength(float one, float other)
      => one > 0f && other > 0f && (one == other || Mathf.Abs(one - other) < 0.5f);

    // The video here stands at its end, while the track goes on.
    public bool IsEndHeld => SyncedState == PlayerState.Playing && _endNews == EndNews.Held;

    // What goes along with the video stands as well: until it is placed, and
    // for the owner who took over the time of another video, which nobody may
    // be left to have.
    public bool StandsAtEnd => IsEndHeld && (PlaceBooked || IsSameLength(Duration, _ownerLength));

    // That one is over for everyone, and another load may not be answered yet.
    // Without one, it was the track chosen, unless the one it took the place of
    // here was as long: nobody can tell then, and it is played. So is one that
    // never played here and took no other's place: it may be as long as well.
    // While a load is unanswered, the first to open is taken for the earlier one.
    private bool AwaitsChosen
    {
      get
      {
        if (!HasSharedVideo) return false;
        if (ActiveHandler.TookPlace && !IsSameLength(Duration, _lengthBefore)) return true;
        if (ActiveHandler.GivesWayUntil > 0f) return ActiveHandler.HasStarted || ActiveHandler.OpenedFirst;
        return ActiveHandler.HasStarted && !ActiveHandler.TookPlace;
      }
    }

    // A reload preserves the user's paused seek. A different video taking
    // its place discards it, even within the same selection.
    private void RecordReadyVideo()
    {
      ForgetVideoPlace();
      _lastCheckedVideoTime = -1f;
      float length = Duration;
      bool another = ActiveHandler.MayBeAnother || _readyHandler != ActiveHandler;
      if (_readySelection < _selection - 1) _lengthBefore = 0f;
      else if (ActiveHandler.TookPlace || _readySelection != _selection || another && !IsSameLength(length, _readyLength))
        _lengthBefore = _readyLength;
      _readyLength = length;
      _readySelection = _selection;
      _readyHandler = ActiveHandler;
      if (ActiveHandler.TookPlace) ForgetPlaceChosen();
    }

    // Stopped, failed, or replaced: neither its end nor a move that waited for
    // it tells anything of the video that comes next.
    private void ForgetVideoPlace()
    {
      ClearEnd();
      ClearPlacementTimer();
      _moveHeld = false;
      _movedTo = 0f;
      _beforeBeginning = false;
    }

    #region Local delay and seeking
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

    public void SetTime(float time)
    {
      if (!CanControl || IsLive || IsPicture || Time.frameCount == _lastSetTimeFrame) return;
      _lastSetTimeFrame = Time.frameCount;
      // In Udon even a rejected second call replaces the method argument.
      float target = time;

      TakeOwnership();
      if (SharesPlayback)
      {
        bool resume = IsStarting;
        if (resume) _syncedState = (byte)PlayerState.Playing;
        // Chosen on this player's screen, whose delay the others do not have.
        ShareVideoTime(target - _localDelay);
        RememberPlace(target);
        _beforeBeginning = false;
        RequestSerialization();
        if (resume)
        {
          // Play before seeking: Unity may rewind if started on its last frame.
          // Respect a listener that stops, replaces, pauses or repositions
          // the video by changing its local delay during Play.
          int stops = _stopsTold;
          float delay = _localDelay;
          ApplySyncedState();
          if (stops != _stopsTold || SyncedState != PlayerState.Playing || delay != _localDelay) return;
        }
      }
      PrintLog($"{ActiveHandler.Type.GetString()}: Set video time: {target}.");
      MoveVideo(target);
    }

    // Places this player's video by the shared time, without sharing a time:
    // following the shared time is not a seek by the owner. Going through
    // SetTime made the owner send everyone the time they already had, each
    // time its own video drifted or reloaded (issue #235). The one seek a frame
    // is for shared ones: a script may pause and then seek, or seek and then
    // change the delay.
    private void SeekLocal(float time)
    {
      if (IsLive) return;

      PrintLog($"{ActiveHandler.Type.GetString()}: Follow the shared time: {time}.");
      MoveVideo(time);
    }

    #endregion

    #region The place chosen in a pause
    private void RememberPlace(float time)
    {
      if (SyncedState == PlayerState.Paused && Duration > 0f) _placeChosen = Mathf.Clamp(time, 0f, Duration);
    }

    // The shared time has changed, or this player's delay, or the track.
    private void ForgetPlaceChosen() => _placeChosen = -1f;

    // After resume and any queued placement, drift checks use the configured
    // delay again. Near zero, clamping can make this differ from the seek.
    private void ForgetPlaceChosenOncePlaced()
    {
      if (SyncedState == PlayerState.Playing && !PlaceBooked) ForgetPlaceChosen();
    }

    // The place shared is brought up to now, and the one chosen goes with it.
    private void MovePlaceChosen(float by)
    {
      if (_placeChosen >= 0f) _placeChosen += by;
    }
    #endregion

    #region Placing
    // Where this player's video belongs: at the place everyone has and its own
    // delay, or where it was put here in a pause. That stays exact in the
    // pause: a rounding just short of the end would start the video again.
    private float OwnVideoPlace()
    {
      float shared = SharedVideoPlace();
      if (_syncedLive) return shared;
      if (_placeChosen >= 0f) return _placeChosen + (shared - _syncedVideoTime);
      return shared + _localDelay;
    }

    // Places the video where it belongs, now or at that time: 0 for now. It is
    // placed by what is shared then.
    private void PlaceVideo(float at)
    {
      if (Time.time >= at)
      {
        _lastSync = Time.time;
        EnsureVideoTime(true);
        return;
      }
      DropHeldMove();
      WaitToPlace(at, false);
      // The check made once a second leaves it alone as well.
      _lastMoveTime = Time.time;
    }

    // A held seek may use an existing shared placement. Only a timer
    // created for the seek alone is cancelled when that seek is dropped.
    private void WaitToPlace(float at, bool heldOnly)
    {
      _placeAt = at;
      _placeHeld = heldOnly;
      SendCustomEventDelayedSeconds(nameof(_PlaceWaitingVideo), at - Time.time);
    }

    private void ClearPlacementTimer()
    {
      _placeAt = 0f;
      _placeHeld = false;
    }

    // One that waits already goes by the shared time there is once it is due.
    private void FollowSharedTime()
    {
      DropHeldMove();
      float at = ActiveHandler.MovesLostUntil;
      if (_placeAt == 0f || Time.time >= at) PlaceVideo(at);
    }

    // Everyone is to begin, and the owner's video still stands elsewhere than
    // at the beginning: in a pause, where that place is shared already, or as
    // the start is waited for (ApplySyncedState). Not where this player chose
    // the place, which the delay may bring to 0 for the others.
    private bool BeginsOnceMoved => PlaceBooked && _placeChosen < 0f
      && HasSyncedVideoTime && _syncedVideoTime == 0f && !_syncedLive;
    private bool StartsFromElsewhere => IsStarting && !_startRequested && ActiveHandler.IsReady && !HasNoLength
      && (_movedTo > 0f || ActiveHandler.HasStarted) && !AwaitsChosen;

    // Paused by this player. A video paused among its last pictures does not
    // end by itself, so the move that was held is made.
    private void PlacePaused()
    {
      if (_moveHeld) SeekLocal(_movedTo);
      else PlaceVideo(ActiveHandler.MovesLostUntil);
    }

    // A move made meanwhile has placed it, unless it may be lost (MoveVideo).
    public void _PlaceWaitingVideo()
    {
      if (_placeAt == 0f || Time.time < _placeAt - DELAYED_EVENT_MARGIN) return;
      // Before the move, whose listeners may have it wait again.
      ClearPlacementTimer();
      float at = ActiveHandler.MovesLostUntil;
      bool lost = Time.time < at - DELAYED_EVENT_MARGIN;
      if (_moveHeld)
      {
        if (lost || ShowsLastPictures)
        {
          HoldMove();
          return;
        }
        PlaceAt(_movedTo);
      }
      else PlaceVideo(lost ? at : 0f);
      ForgetPlaceChosenOncePlaced();
      // It came to its end meanwhile, and that is where it has to be.
      SettleEnd(false);
    }

    // The time is checked before the handler is asked: IsPlaying is a call
    // into another behaviour, whose answer made garbage, and was asked every
    // frame (#356). While not playing, it is asked again a second later.
    private void Update()
    {
      if (Time.time - _lastSync <= SYNC_INTERVAL) return;
      _lastSync = Time.time;
      if (IsPlaying) CheckVideoTime();
    }

    // The check made once a second while playing. A video that has not moved
    // since the last check is buffering: seeking again would throw away what
    // has loaded, and leave it stuck.
    private void CheckVideoTime()
    {
      float videoTime = VideoTime;
      bool moving = videoTime != _lastCheckedVideoTime;
      _lastCheckedVideoTime = videoTime;
      if (!moving || Time.time - _lastMoveTime < AFTER_MOVE_WAIT) return;
      ForgetPlaceChosenOncePlaced();
      EnsureVideoTime(false);
    }

    private void EnsureVideoTime(bool force)
    {
      if (!HasSyncedVideoTime || Stopped || IsLoading || IsLive || Duration <= 0f) return;

      float place = OwnVideoPlace();
      bool leavesBeginning = _beforeBeginning && place >= 0f;
      _beforeBeginning = place < 0f;
      float targetTime = Mathf.Clamp(place, 0, Duration);
      // In seconds of real time.
      if (force || leavesBeginning || Mathf.Abs(VideoTime - targetTime) / Mathf.Max(_speed, 0.1f) >= SYNC_MARGIN)
        PlaceAt(targetTime);
    }

    // The owner's video, which goes back at the end of a repeated section, is
    // not taken past it, where the video may end.
    private void PlaceAt(float time)
    {
      if (SyncedState == PlayerState.Playing && OwnsPlayback
        && RepeatUtils.IsOn(_repeat) && time > RepeatUtils.GetEndTime(_repeat))
        SetTime(RepeatUtils.GetStartTime(_repeat));
      else
        SeekLocal(time);
    }

    // Whoever seeks has settled what is shared before this: a listener told of
    // it may stop or choose another track, and nothing is written over that.
    // One that moves the video again, by a change of the delay, moves it at
    // once, and all are told of the last place. A script whose delay depends on
    // the place may never come to rest: the rounds have an end.
    private void MoveVideo(float time)
    {
      bool sure = Time.time >= ActiveHandler.MovesLostUntil;
      DropHeldMove();
      _movedTo = time;
      _lastMoveTime = Time.time;
      if (ShowsLastPictures && time >= Duration - ActiveHandler.LastPictures) HoldMove();
      else ActiveHandler.Time = time;
      if (ActiveHandler.MovedFromEnd) _answerUntil = 0f;
      // The one that waits is made all the same when this one may be lost or
      // is held, or an end is still to be told with it (_PlaceWaitingVideo).
      if (sure && !_moveHeld && !ActiveHandler.AtEnd) ClearPlacementTimer();

      _moveUntold = true;
      if (_tellingMove) return;
      _tellingMove = true;
      int stops = _stopsTold;
      int len = _listeners.Length;
      for (int round = 0; round < MOVE_ROUNDS && _moveUntold && stops == _stopsTold; round++)
      {
        _moveUntold = false;
        for (int i = 0; i < len && stops == _stopsTold; i++)
        {
          var listener = _listeners[i];
          if (Utilities.IsValid(listener)) listener.AfterTimeChanged(_movedTo);
        }
      }
      _tellingMove = false;
      // One that has ended plays on from there.
      if (ActiveHandler.MovedFromEnd) ApplySyncedState();
    }

    // Without a length yet, there are none.
    private bool ShowsLastPictures
    {
      get
      {
        float last = ActiveHandler.LastPictures;
        return last > 0f && IsPlaying && !ActiveHandler.AtEnd && Duration > last && VideoTime >= Duration - last;
      }
    }

    // A video that plays its last pictures ends by itself, and is not moved
    // among them, where it may stand still without telling its end. A seek made
    // before may still take it away from there, though, which nothing tells but
    // the place it gives: then the move is made. A placing that waits already
    // makes it when it is due.
    private void HoldMove()
    {
      _moveHeld = true;
      if (_placeAt > 0f) return;
      WaitToPlace(Time.time + HELD_INTERVAL, true);
    }

    private void DropHeldMove()
    {
      _moveHeld = false;
      if (_placeHeld) ClearPlacementTimer();
    }
    #endregion

    #region The end
    private void ClearEnd()
    {
      _endNews = EndNews.None;
      _settleAt = 0f;
      _answerUntil = 0f;
    }

    // It plays, also from where it was moved back to from its end.
    private void PlayOn()
    {
      ClearEnd();
      if (ActiveHandler.PlaceAgainAt > 0f) PlaceVideo(ActiveHandler.PlaceAgainAt);
      ForgetPlaceChosenOncePlaced();
    }

    public override void AfterVideoEnded()
    {
      if (IsStarting)
      {
        ActiveHandler.DropEnd();
        return;
      }
      DropHeldMove();
      SettleEnd(true);
    }

    public void _SettleWaitingEnd()
    {
      if (_settleAt == 0f || Time.time < _settleAt - DELAYED_EVENT_MARGIN) return;
      _settleAt = 0f;
      if (IsStarting) ApplySyncedState();
      else SettleEnd(false);
    }

    // Looks once more when no other video can come any more, or once the video
    // here can be moved again.
    private bool LookAgain(float until)
    {
      if (_settleAt == until) return false;
      _settleAt = until;
      float left = until - Time.time;
      if (left <= DELAYED_EVENT_MARGIN) SendCustomEventDelayedFrames(nameof(_SettleWaitingEnd), 1);
      else SendCustomEventDelayedSeconds(nameof(_SettleWaitingEnd), left);
      return true;
    }

    // Ready wins on the deadline frame, regardless of the order of the two
    // callbacks. A check on that frame simply asks again on the next one.
    // Load time + 60 and the clock on that frame can round to adjacent
    // floats. Allow one representable step at the deadline (23 fraction bits).
    private const float FLOAT_PRECISION = 1f / (1 << 23);
    private bool AnswerExpired => _answerUntil > 0f && Time.time - _answerUntil > _answerUntil * FLOAT_PRECISION;

    private bool WaitForAnswer(bool first)
    {
      float until = ActiveHandler.GivesWayUntil;
      bool changed = first || until != _answerUntil;
      _answerUntil = until;
      if (until == 0f || AnswerExpired) return false;
      LookAgain(until);
      // When the owner's earlier video ends, nobody should follow its time.
      if (SharesPlayback && SyncedState == PlayerState.Playing && !_syncedLive && HasSharedVideo)
      {
        WaitForStart();
        _syncedLength = Duration;
        RequestSerialization();
        changed = true;
      }
      if (changed) NotifyTrackSynced();
      return true;
    }

    // The same deadline applies at Ready, on the delayed check and on resume.
    // Anyone can resume. Keep the end pending on each player during a pause.
    private bool SettleAnswer(bool ready)
    {
      if (_answerUntil == 0f) return false;
      if (!AnswerExpired)
      {
        if (ready) return false;
        LookAgain(_answerUntil);
        return true;
      }
      if (SyncedState == PlayerState.Paused) return true;
      if (_endNews == EndNews.Held && EndsTrack) CompleteEnd();
      else if (IsStarting && OwnsPlayback) FinishTrack();
      else return false;
      return true;
    }

    // Only a real move back should postpone the decision about the other load.
    private void CheckEndPlace()
    {
      if (!PlaceBooked || ActiveHandler.GivesWayUntil == 0f || SyncedState != PlayerState.Playing
        || !HasSyncedVideoTime || IsLive || RepeatUtils.IsOn(_repeat)) return;
      float rest = Duration - OwnVideoPlace();
      if (rest <= 0f) ClearPlacementTimer();
      else LookAgain(Time.time + rest / Mathf.Max(_speed, 0.1f));
    }

    // Asked whenever the answer may have changed: as the video ends (notice),
    // once it was placed or no other video can come any more, and when someone
    // plays on or takes the owner's place.
    private void SettleEnd(bool notice)
    {
      if (Stopped || IsLoading || !ActiveHandler.AtEnd) return;
      bool first = notice && _endNews == EndNews.None;
      if (first)
      {
        _endedAsOwner = OwnsPlayback;
        _endNews = EndNews.Held;
      }

      CheckEndPlace();
      if (PlaceBooked)
      {
        // Moving and playing in Unity's end callback can trigger another end.
        if (notice) PlaceVideo(Time.time + PLACE_WAIT);
        if (first) NotifyTrackSynced();
        return;
      }
      if (WaitForAnswer(first)) return;
      // Paused meanwhile, it waits for the next play.
      if (SyncedState == PlayerState.Paused && !first) return;
      // The start is the owner's to give, and so is what comes in its place.
      if (IsStarting && !OwnsPlayback) return;
      CompleteEnd();
    }

    // A recording of a live stream may end here while the others still watch
    // the stream. Taking ownership later does not end it for everyone.
    private bool EndsTrack => OwnsPlayback && (_endedAsOwner || !HasSharedLiveTime);

    private void CompleteEnd()
    {
      _answerUntil = 0f;
      // Read before the track ends, which forgets it.
      bool told = _endNews == EndNews.Told;
      _endNews = EndNews.Told;
      if (!told) _noticesUnderWay++;
      if (EndsTrack) FinishTrack();
      if (told) return;

      int playback = _playbackNotice;
      int len = _listeners.Length;
      for (int i = 0; i < len && playback == _playbackNotice; i++)
      {
        var listener = _listeners[i];
        if (Utilities.IsValid(listener)) listener.AfterVideoEnded();
      }
      PrintLog($"{_handler.Type.GetString()}: Video end.");
      EndNotice();
    }
    #endregion
  }
}
