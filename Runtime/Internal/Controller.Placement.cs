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
  // (issue #409). The fields below are written in this file only.
  public partial class Controller
  {
    // Placed later, when a new shared time is on its way or a move may be lost.
    private const float PLACE_WAIT = 1f;
    // How often the place of a video whose move is held is looked at.
    private const float HELD_INTERVAL = 0.1f;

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

    // This player's video is at its end, and plays no further until it is moved
    // from there. The owner's may play on, and whoever becomes the owner then
    // has no end to come.
    private bool _videoEnded;
    // It was moved back from its end, and has not played since: it plays on
    // once the listeners have been told of the move, or, moved while paused,
    // with the next play. Moved to its end again before that, it has ended.
    private bool _resumeDue;
    // Until then a move may be lost, and one by the shared time waits. Unity
    // Video Player stands still at times when a video that has just got ready
    // is moved twice within about 0.1 s.
    private float _movesLostUntil;
    private float _readyAt = -PLACE_WAIT;
    // Played after its end, it starts from the beginning even when it was moved
    // just before, and at times tells of its end once more a frame later. Once
    // it plays, it takes the move.
    private const float RESUME_WAIT = 0.1f;

    // Moved to its end while it shows its last picture, a video on Unity Video
    // Player stands there and never tells its end: the next track does not
    // come. This is as long as a picture of 10 a second.
    private const float LAST_PICTURES = 0.1f;

    private EndNews _endNews;
    // Whether this player was the owner as its video ended.
    private bool _endedAsOwner;
    // When _SettleWaitingEnd is due, or 0 for never.
    private float _settleAt;

    // While its video waits to be placed it is not where it belongs, so that
    // its end, its loop or a repeated section's end is not gone by.
    private bool PlaceBooked => _placeAt > 0f && !_placeHeld;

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
      _videoEnded = false;
      _resumeDue = false;
      _movesLostUntil = 0f;
    }

    #region The place chosen in a pause
    private void RememberPlace(float time)
    {
      if (SyncedState == PlayerState.Paused && Duration > 0f) _placeChosen = Mathf.Clamp(time, 0f, Duration);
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
    // delay, or where it was put here in a pause.
    private float OwnVideoPlace()
    {
      if (_syncedLive) return SharedVideoPlace();
      if (_placeChosen >= 0f) return _placeChosen + SharedVideoPlace() - _syncedVideoTime;
      return SharedVideoPlace() + _localDelay;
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
      float at = _movesLostUntil;
      if (_placeAt == 0f || Time.time >= at) PlaceVideo(at);
    }

    // Paused by this player. A video paused among its last pictures does not
    // end by itself, so the move that was held is made.
    private void PlacePaused()
    {
      if (_moveHeld) SeekLocal(_movedTo);
      else PlaceVideo(0f);
    }

    // A move made meanwhile has placed it, unless it may be lost (MoveVideo).
    public void _PlaceWaitingVideo()
    {
      if (_placeAt == 0f || Time.time < _placeAt - DELAYED_EVENT_MARGIN) return;
      // Before the move, whose listeners may have it wait again.
      _placeAt = 0f;
      _placeHeld = false;
      float at = _movesLostUntil;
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

      float place = OwnVideoPlace();
      bool leavesBeginning = _beforeBeginning && place >= 0f;
      _beforeBeginning = place < 0f;
      float targetTime = Mathf.Clamp(place, 0, Duration);
      // In seconds of real time.
      if (force || leavesBeginning || Mathf.Abs(VideoTime - targetTime) / Mathf.Max(_speed, 0.1f) >= SYNC_MARGIN)
        PlaceAt(targetTime);

      _lastSync = Time.time;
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
      bool sure = Time.time >= _movesLostUntil;
      DropHeldMove();
      _movedTo = time;
      _lastMoveTime = Time.time;
      if (ShowsLastPictures && time >= Duration - LAST_PICTURES) HoldMove();
      else
      {
        ActiveHandler.Time = time;
        if (Time.time - _readyAt < PLACE_WAIT) _movesLostUntil = Time.time + PLACE_WAIT;
      }
      // One that has ended plays on from there, unless it is still at its end.
      if (_videoEnded || _resumeDue)
      {
        _videoEnded = time >= Duration;
        _resumeDue = !_videoEnded;
      }
      // The one that waits is made all the same when this one may be lost or
      // is held, or an end is still to be told with it (_PlaceWaitingVideo).
      if (sure && !_moveHeld && !_videoEnded) _placeAt = 0f;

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
      if (_resumeDue) ApplySyncedState();
    }

    // Without a length yet, there are none.
    private bool ShowsLastPictures =>
      IsPlaying && !_videoEnded && Duration > LAST_PICTURES && VideoTime >= Duration - LAST_PICTURES;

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
      if (_resumeDue && ActiveHandler.Type == VideoPlayerType.UnityVideoPlayer)
      {
        _movesLostUntil = Time.time + RESUME_WAIT;
        PlaceVideo(_movesLostUntil);
      }
      _resumeDue = false;
      ForgetPlaceChosenOncePlaced();
    }

    public override void AfterVideoEnded()
    {
      // The end from before it was moved back: a video that stands ends no more.
      if (IsStarting || (_resumeDue && !IsPlaying)) return;
      _videoEnded = true;
      _resumeDue = false;
      // One that has ended has no move under way.
      _movesLostUntil = 0f;
      DropHeldMove();
      // The owner had moved it already, and it waits here to be placed. Not
      // placed right now: Unity Video Player, moved and played from within
      // this notice, often tells of its end again.
      if (PlaceBooked) PlaceVideo(Time.time + PLACE_WAIT);
      SettleEnd(true);
    }

    public void _SettleWaitingEnd()
    {
      if (_settleAt == 0f || Time.time < _settleAt - DELAYED_EVENT_MARGIN) return;
      _settleAt = 0f;
      SettleEnd(false);
    }

    // Asked whenever the answer may have changed: as the video ends (notice),
    // once it was placed or no other video can come any more, and when someone
    // plays on or takes the owner's place.
    private void SettleEnd(bool notice)
    {
      if (Stopped || IsLoading || IsStarting || !_videoEnded) return;
      bool first = notice && _endNews == EndNews.None;
      if (first) _endedAsOwner = OwnsPlayback;

      // It may have to be elsewhere, or the track goes on with the video that
      // is still to come.
      if (PlaceBooked || ActiveHandler.MayGiveWay)
      {
        if (first) _endNews = EndNews.Held;
        if (PlaceBooked || _settleAt > 0f) return;
        _settleAt = Time.time + SYNC_INTERVAL;
        SendCustomEventDelayedSeconds(nameof(_SettleWaitingEnd), SYNC_INTERVAL);
        return;
      }
      // Paused meanwhile, it waits for the next play.
      if (SyncedState == PlayerState.Paused && !first) return;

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
