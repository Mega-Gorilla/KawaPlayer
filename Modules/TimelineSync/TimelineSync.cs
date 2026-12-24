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
    [SerializeField] private string[] _urls;
    [SerializeField] private PlayableDirector[] _timelines;
    [SerializeField] private bool[] _hideOnStop;
    private int _currentIndex = -1;
    // Where a paused timeline waits, or -1 while it is not paused.
    private float _pausedAt = -1f;
    private bool _running;
    // The video was asked to play, and has yet to start.
    private bool _startDue;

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

    private PlayableDirector GetTimelineForUrl(string url)
    {
      if (!Utilities.IsValid(_urls) || !Utilities.IsValid(_timelines)) return null;
      if (string.IsNullOrEmpty(url)) return null;

      for (int i = 0; i < _urls.Length; i++)
      {
        if (i >= _timelines.Length) break;
        if (_urls[i] == url) return _timelines[i];
      }
      return null;
    }

    private void PlayTimeline(float time)
    {
      _pausedAt = -1f;
      if (!Utilities.IsValid(CurrentTimeline)) return;

      if (!CurrentTimeline.gameObject.activeSelf || !CurrentTimeline.enabled)
      {
        CurrentTimeline.gameObject.SetActive(true);
        CurrentTimeline.enabled = true;
      }

      _running = true;
      CurrentTimeline.time = time;
      CurrentTimeline.Play();
    }

    private void PauseTimeline(float time)
    {
      _pausedAt = time;
      _running = false;
      if (!Utilities.IsValid(CurrentTimeline)) return;

      CurrentTimeline.time = time;
      CurrentTimeline.Pause();
    }

    private void SetTimelineTime(float time)
    {
      if (_pausedAt >= 0f) _pausedAt = time;
      if (!Utilities.IsValid(CurrentTimeline)) return;

      CurrentTimeline.time = time;
    }

    private void StopTimeline()
    {
      _pausedAt = -1f;
      _running = false;
      if (!Utilities.IsValid(CurrentTimeline)) return;

      CurrentTimeline.time = 0f;
      CurrentTimeline.Stop();
      if (_currentIndex >= 0 && _currentIndex < _hideOnStop.Length && _hideOnStop[_currentIndex])
        _timelines[_currentIndex].gameObject.SetActive(false);
      _currentIndex = -1;
    }

    private void UpdateCurrentTimeline()
    {
      if (!Utilities.IsValid(_controller) || !Utilities.IsValid(_controller.Track)) return;

      string url = TrackUtils.GetUrl(_controller.Track).Get();
      var timeline = GetTimelineForUrl(url);

      if (CurrentTimeline != timeline)
      {
        StopTimeline();
        _currentIndex = Array.IndexOf(_urls, url);
        if (_currentIndex >= 0 && _currentIndex < _hideOnStop.Length && _hideOnStop[_currentIndex])
          _timelines[_currentIndex].gameObject.SetActive(true);
      }
    }

    public override void AfterVideoReady()
    {
      UpdateCurrentTimeline();
      if (!Utilities.IsValid(_controller)) return;
      if (_controller.SyncedState != PlayerState.Playing) PauseTimeline(_controller.SharedVideoTime);
    }

    public override void AfterVideoLooped()
    {
      PlayTimeline(0f);
    }

    // A video is asked to play some time before it starts, and may be paused
    // again meanwhile without a word: a timeline that stands waits for the
    // start. After a pause it goes on from where it waits, which is where the
    // video was put: a seek still under way has the video give the place it was
    // at before, and the shared time, which is never before the beginning, may
    // be off by this player's delay. Only a shared pause puts the video in its
    // place, so local mode asks the video.
    public override void AfterVideoPlayed()
    {
      if (!Utilities.IsValid(_controller)) return;
      _startDue = _controller.IsStarting || !_controller.HasStarted;
      if (_startDue) return;
      bool fromPause = _pausedAt >= 0f && !_controller.IsLocal && !_controller.IsLive;
      PlayTimeline(fromPause ? _pausedAt : _controller.SharedVideoTime);
    }

    // Someone may have paused it since, as slide mode does as it starts.
    public override void AfterVideoStarted()
    {
      if (!_startDue || !Utilities.IsValid(_controller)) return;
      _startDue = false;
      if (_controller.SyncedState == PlayerState.Playing) PlayTimeline(_controller.SharedVideoTime);
    }

    public override void AfterVideoPaused()
    {
      if (!Utilities.IsValid(_controller)) return;
      PauseTimeline(_controller.VideoTime);
    }

    // One whose delay is ahead ends before the others do: nothing tells it of
    // a pause then, as it stands still already.
    public override void AfterVideoEnded()
    {
      if (!Utilities.IsValid(_controller)) return;
      PauseTimeline(_controller.VideoTime);
    }

    public override void AfterVideoStopped()
    {
      StopTimeline();
    }

    // Once started, the video goes on for everyone else after an error here,
    // and so does the timeline.
    public override void AfterVideoErrorOccurred(VideoError videoError)
    {
      if (!Utilities.IsValid(_controller)) return;
      if (_controller.SyncedState == PlayerState.Idle) StopTimeline();
    }

    // Nothing else tells of a pause, or of going on, while this player's video
    // is not there: one that failed here, and went on for everyone else.
    public override void AfterTrackSynced()
    {
      if (!Utilities.IsValid(_controller) || !Utilities.IsValid(CurrentTimeline)) return;
      bool playing = _controller.SyncedState == PlayerState.Playing;
      if (!playing && _running) PauseTimeline((float)CurrentTimeline.time);
      else if (playing && _pausedAt >= 0f && _controller.Stopped) PlayTimeline(_pausedAt);
    }

    public override void AfterTimeChanged(float time)
    {
      SetTimelineTime(time);
    }

    // No stop is told where this player's video had failed: the timeline that
    // went on without it ends here, also when the new track has the same one.
    public override void AfterTrackLoaded()
    {
      if (!Utilities.IsValid(_controller)) return;
      if (_controller.IsStarting) StopTimeline();
      UpdateCurrentTimeline();
    }
  }
}
