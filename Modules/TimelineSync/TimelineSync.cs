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
    private const float LIVE_MARGIN = 0.1f;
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
    // The timeline has played for this track, so it may go on without its video.
    private bool _hasPlayed;
    // The video here failed: until it is ready again, it tells of no play or pause.
    private bool _videoLost;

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
      _hasPlayed = true;
      ShowTimeline();
      CurrentTimeline.time = time;
      CurrentTimeline.Play();
    }

    // One that stands draws nothing for a new time by itself.
    private void PauseTimeline(float time)
    {
      if (!Utilities.IsValid(CurrentTimeline)) return;

      _pausedAt = time;
      _running = false;
      ShowTimeline();
      CurrentTimeline.time = time;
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

      if (_pausedAt >= 0f) PauseTimeline(time);
      else CurrentTimeline.time = time;
    }

    private void StopTimeline()
    {
      _pausedAt = -1f;
      _startDue = false;
      _running = false;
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
      _hasPlayed = false;
      string url = TrackUtils.GetUrl(_track).Get();
      _currentIndex = string.IsNullOrEmpty(url) ? -1 : Array.IndexOf(_urls, url);
      StopTimeline();
    }

    // It stands until its video plays; only one paused for everyone shows
    // where it is.
    public override void AfterVideoReady()
    {
      if (!Utilities.IsValid(_controller)) return;
      _videoLost = false;
      FollowTrack();
      // The owner's own video sent everyone back to waiting for the start, and
      // has been asked to play.
      if (_controller.IsStarting && _hasPlayed)
      {
        StopTimeline();
        _hasPlayed = false;
        _startDue = true;
      }
      if (_controller.SyncedState == PlayerState.Paused) PauseTimeline(_controller.SharedVideoTime);
      else _pausedAt = -1f;
    }

    public override void AfterVideoLooped()
    {
      if (!Utilities.IsValid(_controller) || _controller.HasSharedLiveTime) return;
      PlayTimeline(0f);
    }

    // A video is asked to play some time before it starts, and may be paused
    // again meanwhile without a word: a timeline that stands waits for the
    // start.
    public override void AfterVideoPlayed()
    {
      if (!Utilities.IsValid(_controller)) return;
      _startDue = _controller.IsStarting || !_controller.HasStarted;
      if (!_startDue) PlayTimeline(VideoPlace);
    }

    // Someone may have paused it since, as slide mode does as it starts.
    public override void AfterVideoStarted()
    {
      if (!_startDue || !Utilities.IsValid(_controller)) return;
      _startDue = false;
      if (_controller.SyncedState == PlayerState.Playing) PlayTimeline(VideoPlace);
    }

    // After a pause, where the timeline waits, which is where the video was
    // put: a seek still under way has the video give the place it was at
    // before, and the shared time, which is never before the beginning, may be
    // off by this player's delay. Only a shared pause puts the video in its
    // place; without a shared time the video is asked. A live stream is not put
    // there, and may start again well after everyone's did.
    private float VideoPlace => _pausedAt >= 0f && _controller.HasSharedVideoTime && !_controller.HasSharedLiveTime
      ? _pausedAt : _controller.SharedVideoTime;

    // Where the video here stands still, but for a live stream, whose own time
    // begins again with each load.
    private float StoppedPlace => _controller.HasSharedLiveTime ? _controller.SharedVideoTime : _controller.VideoTime;

    // While everyone waits for the start, it is the video that is put back to
    // wait, and the timeline has yet to show.
    public override void AfterVideoPaused()
    {
      if (!Utilities.IsValid(_controller) || _controller.IsStarting) return;
      PauseTimeline(StoppedPlace);
    }

    // One whose delay is ahead ends before the others do: nothing tells it of
    // a pause then, as it stands still already. A live stream goes on for the
    // others, so the timeline does as after an error.
    public override void AfterVideoEnded()
    {
      if (!Utilities.IsValid(_controller)) return;
      if (_controller.HasSharedLiveTime)
      {
        _videoLost = true;
        FollowSharedState();
        return;
      }
      PauseTimeline(StoppedPlace);
    }

    public override void AfterVideoStopped()
    {
      _videoLost = false;
      StopTimeline();
      if (Utilities.IsValid(_controller)) FollowTrack();
    }

    public override void AfterVideoErrorOccurred(VideoError videoError)
    {
      _startDue = false;
      _videoLost = true;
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

    // Follows what is shared where the video here tells nothing of it. Once
    // started, the video goes on for everyone else after an error here, and so
    // does the timeline, with their pauses and plays. A video that got ready
    // while everyone waited is paused already when a pause is the first thing
    // it hears of. Everyone may also be back to waiting for the start, when
    // someone who had not heard of it became the owner: it begins again then.
    // Without a shared time nothing tells where to go on from: a timeline that
    // a reload stopped waits for its video then. On a live stream no move of
    // the video tells of a new shared time either, as when a pause and a play
    // arrive as one: a timeline that shows is put in its place here.
    private void FollowSharedState()
    {
      if (!Utilities.IsValid(_controller)) return;
      FollowTrack();
      if (!Utilities.IsValid(CurrentTimeline)) return;
      switch (_controller.SyncedState)
      {
        case PlayerState.Playing:
          // Nobody else goes on where nothing is shared.
          bool goesOn = _controller.HasSharedVideoTime && !_controller.IsEndHeldByOwner;
          if (_running)
          {
            if (_controller.IsEndHeld && !goesOn) PauseTimeline(StoppedPlace);
            else if (IsOffLiveTime) CurrentTimeline.time = SharedPlace;
          }
          else if (_hasPlayed && (_videoLost || _controller.IsEndHeld) && goesOn)
          {
            PlayTimeline(SharedPlace);
          }
          break;
        case PlayerState.Paused:
          bool unplaced = _pausedAt < 0f && !_controller.Stopped && !_controller.IsLoading;
          if (_running || unplaced || (_pausedAt >= 0f && IsOffLiveTime)) PauseTimeline(SharedPlace);
          break;
        default:
          _hasPlayed = false;
          StopTimeline();
          break;
      }
    }

    // Without a shared time nothing but the video gives a place, and without
    // the video the timeline goes by its own.
    private float SharedPlace => _controller.HasSharedVideoTime ? _controller.SharedVideoTime : (float)CurrentTimeline.time;

    private bool IsOffLiveTime => _controller.HasSharedLiveTime
      && Mathf.Abs((float)CurrentTimeline.time - _controller.SharedVideoTime) > LIVE_MARGIN;

    public override void AfterTimeChanged(float time)
    {
      SetTimelineTime(time);
    }

    public override void AfterTrackLoaded()
    {
      if (!Utilities.IsValid(_controller)) return;
      FollowTrack();
    }
  }
}
