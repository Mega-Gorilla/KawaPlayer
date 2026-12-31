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
  // decided here. The fields below are written in this file only.
  public partial class Controller
  {
    // A drift this large, in seconds of real time, is put right.
    private const float SYNC_MARGIN = 0.9f;
    // Placed later, when a new shared time is on its way or a move may be lost.
    private const float PLACE_WAIT = 1f;
    // How often the place of a video whose move is held is looked at.
    private const float HELD_INTERVAL = 0.1f;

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
    // Or -1 for nowhere, as with a video just loaded, or one that has looped.
    private float _movedTo = -1f;

    // When _PlaceWaitingVideo is due, or 0 for never. One wait at a time: the
    // events sent for the others find that it is not their time.
    private float _placeAt;
    // It waits only to make a move that is held, and counts as no placing.
    private bool _placeHeld;
    // The last move (_movedTo) was not handed to the video player (HoldMove).
    private bool _moveHeld;
    // Where this player put its own video during a pause, or -1 for nowhere.
    // The shared place cannot give it back: this player's delay may put it
    // before the beginning or after the end, where nothing is shared.
    private float _placeChosen = -1f;

    // When the video, played on from where it was last put, comes to its end.
    private float _endDue;
    // Until then, an end or a loop that is told may be from before the move.
    private float _noEndUntil;
    // It looped by itself in a section that repeats, and has not been put back.
    private bool _loopedInSection;
    // How exact that is, as the length of a video is not.
    private const float END_ROUNDING = 0.1f;
    // Before a video that ended while it was taken back is put there again:
    // some frames, and less than what is left to a real end (END_ROUNDING).
    private const float LATE_NOTICE_WAIT = 0.1f;

    private EndNews _endNews;
    // Whether this player was the owner as its video ended.
    private bool _endedAsOwner;
    // When _SettleWaitingEnd is due, or 0 for never.
    private float _settleAt;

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

    // So it does for the owner, who took over the time of another video. Nobody
    // may be left who has that one, so what goes along with it stands as well.
    public bool IsEndHeldByOwner => IsEndHeld && IsSameLength(Duration, _ownerLength);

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

    private void RememberLength()
    {
      float length = Duration;
      bool another = ActiveHandler.MayBeAnother || _readyHandler != ActiveHandler;
      if (_readySelection < _selection - 1) _lengthBefore = 0f;
      else if (ActiveHandler.TookPlace || _readySelection != _selection || another && !IsSameLength(length, _readyLength))
        _lengthBefore = _readyLength;
      _readyLength = length;
      _readySelection = _selection;
      _readyHandler = ActiveHandler;
    }

    // Stopped, failed, or replaced: neither its end nor a move that waited for
    // it tells anything of the video that comes next.
    private void ForgetVideoPlace()
    {
      _endNews = EndNews.None;
      _settleAt = 0f;
      _placeAt = 0f;
      _placeHeld = false;
      _moveHeld = false;
      _beforeBeginning = false;
      _noEndUntil = 0f;
      _loopedInSection = false;
      _movedTo = -1f;
    }

    #region The place chosen in a pause
    // In a section that repeats, the shared place, which is then within it,
    // gives it back by itself.
    private void RememberPlace(float time)
    {
      if (SyncedState == PlayerState.Paused && !RepeatsSection && Duration > 0f) _placeChosen = Mathf.Clamp(time, 0f, Duration);
    }

    // The shared time has changed, or this player's delay, or the track.
    private void ForgetPlaceChosen() => _placeChosen = -1f;

    // Once it plays and is where it belongs, it goes by the shared time.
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
    // delay, gone round within the section that repeats, or where it was put
    // here in a pause. A live stream is moved by none of them. The place put in
    // a pause stays exact in it: a rounding just short of the end would start
    // the video again.
    private float OwnVideoPlace()
    {
      // Read once: at the end of a round, the clock may go on between two.
      float shared = SharedVideoPlace();
      float place = shared + OwnOffset(shared);
      return RepeatsSection ? Mathf.Max(place, SectionStart) : place;
    }

    // Places the video where it belongs, now or at that time: 0 for now. It is
    // placed by what is shared then.
    private void PlaceVideo(float at)
    {
      if (Time.time >= at)
      {
        EnsureVideoTime(true);
        return;
      }
      DropHeldMove();
      WaitToPlace(at);
      // The check made once a second leaves it alone as well.
      _lastMoveTime = Time.time;
    }

    private void WaitToPlace(float at)
    {
      _placeAt = at;
      SendCustomEventDelayedSeconds(nameof(_PlaceWaitingVideo), at - Time.time);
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
    // the start is waited for (ApplySyncedState).
    private bool BeginsOnceMoved => PlaceBooked && HasSyncedVideoTime && _syncedVideoTime == 0f && !_syncedLive;
    private bool StartsFromElsewhere => IsStarting && !_startRequested && ActiveHandler.IsReady && !HasNoLength
      && (_movedTo > 0f || ActiveHandler.HasStarted) && !AwaitsChosen;

    // Paused by this player. A video paused among its last pictures does not
    // end by itself, so the move that was held is made.
    private void PlacePaused()
    {
      if (_moveHeld) MakeHeldMove();
      else if (!_isLocal) PlaceVideo(ActiveHandler.MovesLostUntil);
      else if (PlaceBooked) PutBack();
    }

    // On one's own there is no shared place to go by. A video that ended and
    // was played on from where it was put may have begun again from its start.
    private void PutBack()
    {
      if (VideoTime < _movedTo - END_ROUNDING) SeekLocal(_movedTo);
    }

    // In a section that repeats, the next round may have begun since.
    private void MakeHeldMove()
    {
      if (RepeatsSection && HasSharedVideoTime) PlaceVideo(0f);
      else SeekLocal(_movedTo);
    }

    // A move made meanwhile has placed it, unless it may be lost (MoveVideo).
    public void _PlaceWaitingVideo()
    {
      if (_placeAt == 0f || Time.time < _placeAt - DELAYED_EVENT_MARGIN) return;
      // Before the move, whose listeners may have it wait again.
      _placeAt = 0f;
      _placeHeld = false;
      float at = ActiveHandler.MovesLostUntil;
      bool lost = Time.time < at - DELAYED_EVENT_MARGIN;
      if (_moveHeld)
      {
        if (lost || ShowsLastPictures)
        {
          HoldMove();
          return;
        }
        MakeHeldMove();
      }
      else if (_isLocal) PutBack();
      else PlaceVideo(lost ? at : 0f);
      ForgetPlaceChosenOncePlaced();
      // It came to its end meanwhile, and that is where it has to be.
      SettleEnd(false);
    }

    // The check made once a second while playing. A video that has not moved
    // since the last check is buffering: seeking again would throw away what
    // has loaded, and leave it stuck.
    private void CheckVideoTime()
    {
      float videoTime = VideoTime;
      bool moving = videoTime != _lastCheckedVideoTime;
      _lastCheckedVideoTime = videoTime;
      if (!moving || Time.time - _lastMoveTime < AFTER_MOVE_WAIT)
      {
        _lastSync = Time.time;
        return;
      }
      ForgetPlaceChosenOncePlaced();
      EnsureVideoTime(false);
    }

    private void EnsureVideoTime(bool force)
    {
      if (!HasSyncedVideoTime || Stopped || IsLoading || IsLive || Duration <= 0f)
      {
        _lastSync = Time.time;
        return;
      }

      bool roundDue = RepeatsSection && BelongsElsewhere;
      float place = OwnVideoPlace();
      bool leavesBeginning = _beforeBeginning && place >= 0f;
      _beforeBeginning = place < 0f;
      float targetTime = Mathf.Clamp(place, 0, Duration);
      // In seconds of real time.
      if (force || leavesBeginning || roundDue || Mathf.Abs(VideoTime - targetTime) / Mathf.Max(_speed, 0.1f) >= SYNC_MARGIN)
        SeekLocal(targetTime);

      _lastSync = Time.time;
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
      _ownOffset = time - SharedVideoPlace();
      _lastMoveTime = Time.time;
      if (ShowsLastPictures && time >= Duration - ActiveHandler.LastPictures) HoldMove();
      else
      {
        ExpectNoEnd(time);
        _loopedInSection = false;
        ActiveHandler.Time = time;
      }
      // The one that waits is made all the same when this one may be lost or
      // is held, or an end is still to be told with it (_PlaceWaitingVideo).
      if (sure && !_moveHeld && !ActiveHandler.AtEnd) _placeAt = 0f;
      // Without a shared place, the video would be asked before the seek is done.
      if (HasSharedVideoTime) CheckRepeat();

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
      if (!ActiveHandler.MovedFromEnd) return;
      // One that plays already was told late of an end from before, and has its
      // own still to come. One that has ended plays on from there.
      if (IsPlaying)
      {
        ActiveHandler.DropEnd();
        _endNews = EndNews.None;
      }
      ApplySyncedState();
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
      _placeHeld = true;
      WaitToPlace(Time.time + HELD_INTERVAL);
    }

    private void DropHeldMove()
    {
      _moveHeld = false;
      if (!_placeHeld) return;
      _placeHeld = false;
      _placeAt = 0f;
    }
    #endregion

    #region The end
    // It plays, also from where it was moved back to from its end.
    private void PlayOn()
    {
      _endNews = EndNews.None;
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
      // The owner had moved it already, and it waits here to be placed. Not
      // placed right now: Unity Video Player, moved and played from within
      // this notice, often tells of its end again.
      if (NoticeIsLate) PlaceVideo(Mathf.Min(Time.time + LATE_NOTICE_WAIT, LateNoticesUntil));
      else if (PlaceBooked) PlaceVideo(Time.time + PLACE_WAIT);
      SettleEnd(true);
    }

    // A section that repeats up to the video's end takes the video back as it
    // ends, and that end, or the loop, may be told only after the move, also
    // once the section is off. A real one comes only once the video has played
    // from where it was put.
    private void ExpectNoEnd(float time)
    {
      _endDue = Time.time + (Duration - time) / Mathf.Max(_speed, 0.01f);
      if (RepeatUtils.IsOn(_repeat) || RepeatUtils.IsOn(_toldRepeat)) _noEndUntil = Time.time + PLACE_WAIT;
    }

    private bool NoticeIsLate => HasSharedVideoTime && !HasSharedLiveTime && Time.time < LateNoticesUntil;

    // In a pause, no video plays on to its end.
    private float LateNoticesUntil => SyncedState == PlayerState.Paused ? _noEndUntil : Mathf.Min(_noEndUntil, _endDue - END_ROUNDING);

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
      SendCustomEventDelayedSeconds(nameof(_SettleWaitingEnd), until - Time.time);
      return true;
    }

    // Asked whenever the answer may have changed: as the video ends (notice),
    // once it was placed or no other video can come any more, and when someone
    // plays on or takes the owner's place.
    private void SettleEnd(bool notice)
    {
      if (Stopped || IsLoading || !ActiveHandler.AtEnd) return;
      bool first = notice && _endNews == EndNews.None;
      if (first) _endedAsOwner = OwnsPlayback;

      // It may have to be elsewhere, or the track goes on with the video that
      // is still to come.
      if (PlaceBooked)
      {
        if (first) _endNews = EndNews.Held;
        return;
      }
      // It waits there for the next round of the section that repeats
      // (_CheckRepeat), and is asked again if that is turned off before. There
      // is no round while all wait for the start.
      if (RepeatsSection && !IsStarting)
      {
        if (first) _endNews = EndNews.Held;
        return;
      }
      if (Time.time < ActiveHandler.GivesWayUntil)
      {
        if (first) _endNews = EndNews.Held;
        bool news = LookAgain(ActiveHandler.GivesWayUntil) || first;
        // Over for everyone: all wait for the start of the track chosen, which
        // no time is shared for. Another may have the chosen one already.
        if (SharesPlayback && SyncedState == PlayerState.Playing && !_syncedLive && HasSharedVideo)
        {
          WaitForStart();
          _syncedLength = Duration;
          RequestSerialization();
          ApplySyncedState();
          news = true;
        }
        if (news) NotifyTrackSynced();
        return;
      }
      // Paused meanwhile, it waits for the next play.
      if (SyncedState == PlayerState.Paused && !first) return;
      // The start is the owner's to give, and so is what comes in its place.
      if (IsStarting && !OwnsPlayback) return;

      // A live stream loaded again after it was over, as a recording, may have
      // ended here while it went on for the others: that ends no track, whoever
      // the owner is by now.
      bool finishes = OwnsPlayback && (_endedAsOwner || !HasSharedLiveTime);
      // Read before the track ends, which forgets it.
      bool told = _endNews == EndNews.Told;
      _endNews = EndNews.Told;
      if (!told) _noticesUnderWay++;
      if (finishes) FinishTrack();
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
