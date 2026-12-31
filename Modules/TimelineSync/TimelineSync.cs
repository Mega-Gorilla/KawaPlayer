using System;
using UdonSharp;
using UnityEngine;
using UnityEngine.Playables;
using VRC.SDK3.Components.Video;
using VRC.SDKBase;

namespace Yamadev.YamaStream.Modules.TimelineSync
{
  [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
  public class TimelineSync : YamaPlayerModule
  {
    // In seconds: the clock of a timeline and the shared one differ by less.
    private const float SHARED_MARGIN = 0.1f;
    // The place a video gives is less exact.
    private const float VIDEO_MARGIN = 0.3f;
    // The controller, which checks at other times, may find the same video a
    // little more or less off. By then it has checked one put in its place, or
    // whose speed changed, and has moved it or left it where it is.
    private const float MOVE_ROUNDING = 0.05f;
    private const float MOVE_DECIDED_WAIT = 7f;
    private const float CHECK_INTERVAL = 1f;
    // VRChat does not tell when a seek is done, and until then the video may
    // give the place it was at before. A place taken too early is put right by
    // the next check.
    private const float AFTER_PLACE_WAIT = 3f;
    // An event may come a little before it is due.
    private const float LEAVE_MARGIN = 0.02f;
    [SerializeField] private string[] _urls;
    [SerializeField] private PlayableDirector[] _timelines;
    [SerializeField] private bool[] _hideOnStop;
    private int _currentIndex = -1;
    // Where a paused timeline waits, or -1 while it is not paused.
    private float _pausedAt = -1f;
    // The video was asked to play, and has yet to start.
    private bool _startDue;
    private object[] _track;
    private bool _running;
    // Where the timeline was last put, and when. This player's delay may have
    // one that runs begin later than everyone's: its place is before the
    // beginning until then, and it stands there.
    private float _placedTime;
    private float _placedAt;
    private bool _standing;
    // When _LeaveBeginning is due, or 0 for never.
    private float _leaveAt;
    // The timeline goes on for everyone without a video here, until one starts.
    private bool _withoutVideo;
    // When the speed changed while a seek may have been under way, or the video
    // started after a timeline that went on without it, or 0: the timeline is
    // checked against the video once that is over, also when the video is moved
    // again before.
    private float _videoCheckSince;
    private bool _checkWaiting;
    private float _checkedVideoTime;

    public override void Start()
    {
      base.Start();

      var len = _hideOnStop.Length;
      for (int i = 0; i < len; i++)
      {
        if (i >= _timelines.Length) break;
        if (_hideOnStop[i])
        {
          var timeline = _timelines[i];
          if (Utilities.IsValid(timeline)) timeline.gameObject.SetActive(false);
        }
      }
    }

    public string[] Urls => _urls;
    public PlayableDirector[] Timelines => _timelines;
    public PlayableDirector CurrentTimeline
    {
      get
      {
        if (_currentIndex < 0 || _currentIndex >= _timelines.Length) return null;
        return _timelines[_currentIndex];
      }
    }

    private void PlayTimeline(float time)
    {
      if (!Utilities.IsValid(CurrentTimeline)) return;

      _pausedAt = -1f;
      _running = true;
      _videoCheckSince = 0f;
      ShowTimeline();
      PlaceTimeline(time);
      if (!_standing) CurrentTimeline.Play();
    }

    // One that stands draws nothing for a new time by itself.
    private void PauseTimeline(float time)
    {
      if (!Utilities.IsValid(CurrentTimeline)) return;

      _pausedAt = time;
      _running = false;
      _videoCheckSince = 0f;
      ShowTimeline();
      PlaceTimeline(time);
      CurrentTimeline.Pause();
      CurrentTimeline.Evaluate();
    }

    private void ShowTimeline()
    {
      if (CurrentTimeline.gameObject.activeSelf && CurrentTimeline.enabled) return;
      CurrentTimeline.gameObject.SetActive(true);
      CurrentTimeline.enabled = true;
    }

    private void SetTimelineTime(float time)
    {
      if (!Utilities.IsValid(CurrentTimeline)) return;

      if (_pausedAt >= 0f)
      {
        PauseTimeline(time);
        return;
      }
      PlaceTimeline(time);
      // One that came to its end before the video did does not go on for a new
      // time by itself.
      if (_running && !_standing && time < CurrentTimeline.duration) CurrentTimeline.Play();
    }

    private void PlaceTimeline(float time)
    {
      CurrentTimeline.time = Mathf.Max(time, 0f);
      _placedTime = time;
      _placedAt = Time.time;
      if (_running || _pausedAt >= 0f) WaitForCheck();
      bool stood = _standing;
      _standing = _running && time < 0f;
      if (!_standing)
      {
        if (stood && _running) CurrentTimeline.Play();
        return;
      }
      WaitToLeaveBeginning();
      if (stood) return;
      CurrentTimeline.Pause();
      CurrentTimeline.Evaluate();
    }

    // Another event is sent only where the beginning is to be left sooner than
    // the one that waits comes, or where that one came too soon.
    private void WaitToLeaveBeginning()
    {
      float wait = -TimelinePlace;
      if (_leaveAt > Time.time && _leaveAt <= Time.time + wait) return;
      _leaveAt = Time.time + wait;
      SendCustomEventDelayedSeconds(nameof(_LeaveBeginning), wait);
    }

    public void _LeaveBeginning()
    {
      if (Time.time < _leaveAt - Controller.DELAYED_EVENT_MARGIN) return;
      _leaveAt = 0f;
      if (!_standing) return;
      if (TimelinePlace < -LEAVE_MARGIN) WaitToLeaveBeginning();
      else PlaceTimeline(Mathf.Max(TimelinePlace, 0f));
    }

    private void WaitForCheck()
    {
      if (_checkWaiting) return;
      _checkWaiting = true;
      SendCustomEventDelayedSeconds(nameof(_CheckPlace), CHECK_INTERVAL);
    }

    // How far the timeline has come. Its own time is another once it has ended,
    // or begun again, before the video did.
    private float TimelinePlace => _running ? _placedTime + (Time.time - _placedAt) : _placedTime;

    private void StopTimeline()
    {
      _pausedAt = -1f;
      _startDue = false;
      _running = false;
      _withoutVideo = false;
      _videoCheckSince = 0f;
      _standing = false;
      _placedTime = 0f;
      if (!Utilities.IsValid(CurrentTimeline)) return;

      CurrentTimeline.time = 0f;
      CurrentTimeline.Stop();
      if (_currentIndex < _hideOnStop.Length && _hideOnStop[_currentIndex])
        CurrentTimeline.gameObject.SetActive(false);
    }

    // A new track, or none, and not the same one loaded again, which keeps its
    // array. No stop is told of the one before where its video had failed, and
    // the timeline of the new one may be running in the scene.
    private void FollowTrack()
    {
      if (_controller.Track == _track) return;
      StopTimeline();
      _track = _controller.Track;
      string url = TrackUtils.GetUrl(_track).Get();
      _currentIndex = string.IsNullOrEmpty(url) ? -1 : Array.IndexOf(_urls, url);
      StopTimeline();
    }

    // One that everyone's playback has not started yet stands until the video
    // here plays; one paused for everyone shows where it is. One that stands in
    // a pause already is where the video was put, or where another listener put
    // it as it heard of this first.
    public override void AfterVideoReady()
    {
      if (!Utilities.IsValid(_controller)) return;
      FollowTrack();
      // The owner's own video sent everyone back to waiting for the start, and
      // has been asked to play.
      if (_controller.IsStarting && (_running || _pausedAt >= 0f))
      {
        StopTimeline();
        _startDue = true;
      }
      if (_controller.SyncedState != PlayerState.Paused) _pausedAt = -1f;
      else if (_pausedAt < 0f) PauseTimeline(_controller.SharedVideoTime);
    }

    public override void AfterVideoLooped()
    {
      if (!Utilities.IsValid(_controller) || _controller.HasSharedLiveTime) return;
      PlayTimeline(0f);
    }

    // A video is asked to play some time before it starts, and may be paused
    // again meanwhile without a word: a timeline that stands waits for the
    // start, unless it went on without a video before. The one who plays it
    // again hears of that from here alone.
    public override void AfterVideoPlayed()
    {
      if (!Utilities.IsValid(_controller)) return;
      _startDue = _controller.IsStarting || !_controller.HasStarted;
      if (_startDue)
      {
        if (_withoutVideo && !_running && _controller.SyncedState == PlayerState.Playing)
          PlayTimeline(_controller.TimeToBeginning > 0f ? SharedPlace : VideoPlace);
        return;
      }
      _withoutVideo = false;
      PlayTimeline(VideoPlace);
    }

    // Someone may have paused it since, as slide mode does as it starts. A
    // timeline that went on without the video is ahead of it by the time the
    // video took to start, and is checked against it a little later: a seek may
    // be under way. So is one whose video another took the place of, as where a
    // ReSync and the load before it both came. Without a shared time, the new
    // video alone tells where to go on from.
    public override void AfterVideoStarted()
    {
      _withoutVideo = false;
      if (!_startDue || !Utilities.IsValid(_controller)) return;
      _startDue = false;
      if (_controller.SyncedState != PlayerState.Playing) return;
      if (!_running || !_controller.HasSharedVideoTime) PlayTimeline(VideoPlace);
      else if (!_controller.HasSharedLiveTime)
      {
        PlaceTimeline(TimelinePlace);
        _videoCheckSince = Time.time;
      }
    }

    // After a pause, where the timeline waits, which is where the video was
    // put: a seek still under way has the video give the place it was at
    // before, and the shared time, which is never before the beginning, may be
    // off by this player's delay. Only a shared pause puts the video in its
    // place; without a shared time the video is asked. A live stream is not put
    // there, and may start again well after everyone's did.
    private float VideoPlace => _pausedAt >= 0f && _controller.HasSharedVideoTime && !_controller.HasSharedLiveTime
      ? _pausedAt : _controller.SharedVideoTime;

    // While everyone waits for the start, it is the video that is put back to
    // wait, and the timeline has yet to show. The place is where the video is
    // put: until a seek is done, the video itself may give the one before.
    public override void AfterVideoPaused()
    {
      if (!Utilities.IsValid(_controller) || _controller.IsStarting) return;
      PauseTimeline(_controller.SharedVideoTime);
    }

    // One whose delay is ahead ends before the others do: nothing tells it of
    // a pause then, as it stands still already. A live stream loaded again may
    // end here, as a recording, while it goes on for the others: the timeline
    // goes on with them, as without a video.
    public override void AfterVideoEnded()
    {
      if (!Utilities.IsValid(_controller)) return;
      if (_controller.HasSharedLiveTime)
      {
        _withoutVideo = true;
        FollowSharedState();
        return;
      }
      PauseTimeline(_controller.VideoTime);
    }

    // A reload stops the video here alone: what everyone shares goes on, and
    // so does the timeline.
    public override void AfterVideoStopped()
    {
      _startDue = false;
      if (!Utilities.IsValid(_controller) || !_controller.HasSharedVideoTime) StopTimeline();
      FollowSharedState();
    }

    public override void AfterVideoErrorOccurred(VideoError videoError)
    {
      _startDue = false;
      FollowSharedState();
    }

    public override void AfterTrackSynced()
    {
      FollowSharedState();
    }

    // The video here may have ended while the owner before was at another one,
    // with which the timeline went on.
    public override void AfterOwnerChanged()
    {
      if (Utilities.IsValid(_controller) && _controller.IsEndHeld) FollowSharedState();
    }

    // Follows what is shared where the video here tells nothing of it: still
    // loading, or failed, perhaps without ever having shown. The timeline then
    // starts as everyone's playback does, and goes on with their pauses, plays
    // and seeks (issue #400). A video that is ready is waited for: it is about
    // to start. One that got ready while everyone waited is paused already
    // when a pause is the first thing it hears of. A timeline that went on
    // without one does so until the video starts, through a pause as well: how
    // long a video that got ready takes to start is not known. Everyone may
    // also be back to waiting for the start, when someone who had not heard of
    // it became the owner: it begins again then. Without a shared time nothing
    // tells where to be: a timeline that a reload stopped waits for its video
    // then. On a live stream no move of the video tells of a new shared time
    // either, as when a pause and a play arrive as one.
    private void FollowSharedState()
    {
      if (!Utilities.IsValid(_controller)) return;
      FollowTrack();
      if (!Utilities.IsValid(CurrentTimeline)) return;
      bool shared = _controller.HasSharedVideoTime;
      if (shared && !HasVideo) _withoutVideo = true;
      switch (_controller.SyncedState)
      {
        case PlayerState.Playing:
          // Nobody else goes on where nothing is shared.
          bool goesOn = shared && !_controller.IsEndHeldByOwner;
          if (_controller.IsEndHeld && !goesOn)
          {
            if (_running) PauseTimeline(_controller.VideoTime);
            break;
          }
          if (!_running && (_withoutVideo || _controller.IsEndHeld)) PlayTimeline(SharedPlace);
          if (_running) CheckSharedPlace();
          break;
        case PlayerState.Paused:
          if (_running || (_pausedAt < 0f && (shared || HasVideo)))
            PauseTimeline(shared ? _controller.SharedVideoTime : TimelinePlace);
          else CheckSharedPlace();
          break;
        default:
          StopTimeline();
          break;
      }
    }

    // Whether there is a video here to go by. One that got ready tells where it
    // is put while all stands, and nothing more until it starts.
    private bool HasVideo => !_controller.Stopped && !_controller.IsLoading && (!_withoutVideo || _pausedAt >= 0f);

    // Nor is a video asked that is yet to start, though it tells of its moves,
    // and may have been put elsewhere than everyone is.
    private bool GoesBySharedTime => _controller.HasSharedVideoTime && (_controller.HasSharedLiveTime || (!HasVideo && !_startDue));

    // Where everyone's playback has the timeline of this player, with its
    // delay: before the beginning while it has yet to begin here.
    private float SharedPlace => _controller.SyncedState == PlayerState.Playing && _controller.TimeToBeginning > 0f
      ? -_controller.TimeToBeginning : _controller.SharedVideoTime;

    // No clock runs in a pause, so nothing is off by a little there.
    private void CheckSharedPlace()
    {
      if (GoesBySharedTime) CheckPlace(SharedPlace, _pausedAt >= 0f ? 0f : SHARED_MARGIN);
    }

    private void CheckPlace(float place, float margin)
    {
      if (Mathf.Abs(TimelinePlace - place) > margin) SetTimelineTime(place);
    }

    // Once a second while the timeline shows. Whatever put it off, a hitch, a
    // video that stood still to load, or a place taken in the middle of a
    // seek, is put right here (issue #399). A video that everyone shares needs
    // no check, as the controller moves it to its place and tells of the move,
    // except once where they may have come apart (_videoCheckSince). Nor is
    // there one while the timeline runs at another speed, which it does not
    // take: it would jump all the while, and is put right as the speed changes
    // (AfterSpeedChanged). A live stream takes none either.
    public void _CheckPlace()
    {
      _checkWaiting = false;
      if (!Utilities.IsValid(_controller) || !Utilities.IsValid(CurrentTimeline)) return;
      if (!_running && _pausedAt < 0f) return;
      WaitForCheck();
      // The word to leave the beginning came too soon, and no other is to come.
      if (_standing && TimelinePlace >= 0f) PlaceTimeline(TimelinePlace);
      if (_running && !Mathf.Approximately(_controller.Speed, 1f) && !_controller.HasSharedLiveTime) return;

      CheckSharedPlace();
      bool due = _videoCheckSince > 0f;
      if (!_controller.IsLocal && !due) return;
      // One that has not moved is loading. A picture and a live stream have no
      // place.
      float videoTime = _controller.VideoTime;
      bool still = _running && videoTime == _checkedVideoTime;
      _checkedVideoTime = videoTime;
      if (still || !HasVideo || _controller.IsLive || _controller.Duration <= 0f) return;
      if (Time.time - _placedAt < AFTER_PLACE_WAIT) return;
      // The controller may be about to put this one in its place, and tells of
      // it: following the video before would have the timeline jump twice.
      bool decided = Time.time - Mathf.Max(_placedAt, _videoCheckSince) >= MOVE_DECIDED_WAIT;
      if (due && _controller.IsMoveDue(decided ? MOVE_ROUNDING : -MOVE_ROUNDING)) return;
      // Left where it is, so close to that, it may be moved all the same later.
      _videoCheckSince = due && _controller.IsMoveDue(-MOVE_ROUNDING) ? Time.time : 0f;
      // No clock runs in a pause here either.
      CheckPlace(videoTime, _pausedAt >= 0f ? 0f : due ? SHARED_MARGIN : VIDEO_MARGIN);
    }

    // Another listener may put the video elsewhere as it hears of a pause, before
    // this one has heard of it. A video that gets ready, or starts, before the
    // beginning is put at 0, and the timeline that waits there still does.
    public override void AfterTimeChanged(float time)
    {
      if (Utilities.IsValid(_controller) && _controller.SyncedState == PlayerState.Paused)
      {
        FollowTrack();
        PauseTimeline(time);
        return;
      }
      SetTimelineTime((_standing || _withoutVideo) && _controller.TimeToBeginning > 0f ? SharedPlace : time);
    }

    // Without a video that is moved, nothing else tells of it before the next
    // check, which lets a small one be, and the beginning may have gone by then.
    public override void AfterLocalDelayChanged(float localDelay)
    {
      if ((!_running && _pausedAt < 0f) || !Utilities.IsValid(_controller) || !Utilities.IsValid(CurrentTimeline)) return;
      if (GoesBySharedTime && !_controller.HasSharedLiveTime) CheckPlace(SharedPlace, 0f);
    }

    // The one who changes the speed shares the place anew but stays in it, so no
    // move of the video tells of it, as the others' does, and the timeline
    // would stay off by what it did not follow at the other speed. It goes by
    // the video, which may be off the shared place by this player's delay after
    // a seek to the beginning. While a seek may still be under way, or the video
    // is about to be moved, it takes the shared place, and the video is asked
    // once that is over. A timeline that stands is in its place already.
    public override void AfterSpeedChanged(float speed)
    {
      if (!_running || !Utilities.IsValid(_controller) || !_controller.HasSharedVideoTime) return;
      bool hasPlace = HasVideo && !_controller.HasSharedLiveTime;
      bool byVideo = hasPlace && Time.time - _placedAt >= AFTER_PLACE_WAIT && !_controller.IsMoveDue(-MOVE_ROUNDING);
      CheckPlace(byVideo ? _controller.VideoTime : SharedPlace, SHARED_MARGIN);
      _videoCheckSince = hasPlace && !byVideo ? Time.time : 0f;
    }

    // Also where a track is ended in the middle of another stop, such as that of
    // a reload, of which no stop is told again.
    public override void AfterTrackUpdated()
    {
      if (!Utilities.IsValid(_controller)) return;
      FollowTrack();
    }
  }
}
