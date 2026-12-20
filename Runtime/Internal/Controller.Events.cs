using VRC.SDKBase;
using VRC.SDK3.Components.Video;
using UnityEngine;

namespace Yamadev.YamaStream
{
  public partial class Controller
  {
    // A load following an existing clock must not publish a new one
    // when Play calls back synchronously.
    private bool _playingOnReady;

    public override void AfterVideoPlayed()
    {
      if (Networking.IsOwner(gameObject) && !_isLocal && !_reloading && !_playingOnReady && !IsStarting)
      {
        UpdateSyncedVideoTime(VideoTime);
        RequestSerialization();
      }

      int len = _listeners.Length;
      for (int i = 0; i < len; i++)
      {
        var listener = _listeners[i];
        if (Utilities.IsValid(listener)) listener.AfterVideoPlayed();
      }
      if (NeedsReports) _AskWhoIsPlaying();
      ReportIfChanged();
      PrintLog($"{_handler.Type.GetString()}: Video play.");
    }

    public override void AfterVideoPaused()
    {
      if (Networking.IsOwner(gameObject) && !_isLocal && !_reloading && !IsStarting)
      {
        UpdateSyncedVideoTime(VideoTime);
        RequestSerialization();
      }

      int len = _listeners.Length;
      for (int i = 0; i < len; i++)
      {
        var listener = _listeners[i];
        if (Utilities.IsValid(listener)) listener.AfterVideoPaused();
      }
      ResetReports();
      PrintLog($"{_handler.Type.GetString()}: Video pause.");
    }

    public override void AfterVideoStopped()
    {
      _failedHere = false;
      if (!_reloading) ResetReports();
      _errorRetryCount = 0;
      _retryTargetTrack = null;

      if (!_reloading)
      {
        _repeat = 0;
        SetUseFallback(false);

        if (Networking.IsOwner(gameObject) && !_isLocal)
        {
          if (!string.IsNullOrEmpty(TrackUtils.GetUrl(Track).Get()) && Utilities.IsValid(_history))
          {
            _history.AddTrack(Track);
          }
          Track = TrackUtils.CreateEmptyTrack();
          ResetSyncedVideoTime();
          RequestSerialization();
        }
        else
        {
          Track = TrackUtils.CreateEmptyTrack();
        }
      }

      int len = _listeners.Length;
      for (int i = 0; i < len; i++)
      {
        var listener = _listeners[i];
        if (Utilities.IsValid(listener)) listener.AfterVideoStopped();
      }
      PrintLog($"{_handler.Type.GetString()}: Video stop.");
    }

    // Retry and ReSync intervals run from the actual native load, which
    // may be later than the selection when another URL was still resolving.
    public override void BeforeDeferredVideoLoad() => _lastLoadTime = Time.time;

    public override void AfterVideoReady()
    {
      // A ready peer is still waiting. Keep the owner's retry count until
      // playback really starts: Ready followed by an error is not success.
      if (!IsStarting && !_skipFailedTracks) _errorRetryCount = 0;
      _failedHere = false;
      if (ManagesPlayback) CancelSkip();
      _retryTargetTrack = null;
      _lastCheckedVideoTime = -1f;
      _playingOnReady = true;
      ApplySyncedState();
      _playingOnReady = false;
      CheckRepeat();

      // A late joiner or reload follows the established clock exactly.
      // Never publish zero over a running track on takeover (#234).
      EnsureVideoTime(true);

      int len = _listeners.Length;
      for (int i = 0; i < len; i++)
      {
        var listener = _listeners[i];
        if (Utilities.IsValid(listener)) listener.AfterVideoReady();
      }
      PrintLog($"{_handler.Type.GetString()}: Video ready.");
      _reloading = false;

      // A change of speed or resolution made while loading reloads now.
      if (_reloadAfterLoad)
      {
        _reloadAfterLoad = false;
        RequestReload();
      }
    }

    public override void AfterVideoStarted()
    {
      if (IsStarting)
      {
        if (!_startRequested || !Networking.IsOwner(gameObject)) return;
        _startRequested = false;
        _syncedState = (byte)PlayerState.Playing;
        UpdateSyncedVideoTime(IsLive ? 0f : VideoTime);
        RequestSerialization();
      }
      _errorRetryCount = 0;
      _failedHere = false;
      _personalLoad = false;
      if (ManagesPlayback)
      {
        CancelSkip();
        ResetFailedRun();
      }
      ReportIfChanged();

      int len = _listeners.Length;
      for (int i = 0; i < len; i++)
      {
        var listener = _listeners[i];
        if (Utilities.IsValid(listener)) listener.AfterVideoStarted();
      }
      PrintLog($"{_handler.Type.GetString()}: Video start.");
    }

    public override void AfterVideoLooped()
    {
      if (IsStarting) return;
      if (Networking.IsOwner(gameObject) && !_isLocal)
      {
        UpdateSyncedVideoTime(0f);
        RequestSerialization();
      }

      int len = _listeners.Length;
      for (int i = 0; i < len; i++)
      {
        var listener = _listeners[i];
        if (Utilities.IsValid(listener)) listener.AfterVideoLooped();
      }
      PrintLog($"{_handler.Type.GetString()}: Video loop.");
    }

    public override void AfterVideoEnded()
    {
      if (SyncedState != PlayerState.Playing || _endedLocally) return;
      // The peer may reach the end just before it becomes owner. It won't
      // get another end event when the old owner goes to sleep.
      _endedLocally = true;
      ReportIfChanged();
      if (_isLocal || (IsObjectOwner && !_claimingOwnership)) FinishTrack();

      int len = _listeners.Length;
      for (int i = 0; i < len; i++)
      {
        var listener = _listeners[i];
        if (Utilities.IsValid(listener)) listener.AfterVideoEnded();
      }
      PrintLog($"{_handler.Type.GetString()}: Video end.");
    }

    public override void AfterVideoErrorOccurred(VideoError videoError)
    {
      _startRequested = false;
      RecordError(videoError);

      HandleErrorRetry(videoError);
      RecordErrorRetry();
      if (_skipFailedTracks)
      {
        _failedHere = _retryTargetTrack == null;
        ReportIfChanged();
        if (_failedHere && ManagesPlayback) DecideFailure();
        if (!SkipAnnounced) _AskWhoIsPlaying();
      }
      else if (_retryTargetTrack == null && IsStarting && IsObjectOwner) StopAfterFailure();
      int len = _listeners.Length;
      for (int i = 0; i < len; i++)
      {
        var listener = _listeners[i];
        if (Utilities.IsValid(listener)) listener.AfterVideoErrorOccurred(videoError);
      }
    }

    private void HandleErrorRetry(VideoError videoError)
    {
      switch (videoError)
      {
        case VideoError.AccessDenied:
          PrintError("Access denied - no retry will be attempted");
          _errorRetryCount = 0;
          _retryTargetTrack = null;
          _reloading = false;
          return;
        case VideoError.InvalidURL:
          PrintError("Invalid URL - no retry will be attempted");
          _errorRetryCount = 0;
          _retryTargetTrack = null;
          _reloading = false;
          return;
        case VideoError.PlayerError:
          if (_errorRetryCount >= _maxErrorRetry) break;
          if (_useFallbackAfterErrors > 0 && _errorRetryCount == _useFallbackAfterErrors - 1)
          {
            if (Utilities.IsValid(Handler.FallbackHandler))
            {
              SetUseFallback(true);
              PrintLog($"Switching to fallback handler: {Handler.FallbackHandler.Type.GetString()}");
            }
          }
          else
          {
            SetUseFallback(false);
          }
          break;
      }

      if (_errorRetryCount < _maxErrorRetry)
      {
        _errorRetryCount++;
        _retryTargetTrack = Track;

        _retryRequested = false;
        _retryFrom = Time.time;
        SetRetryDeadline();
        SendCustomEventDelayedSeconds(nameof(ErrorRetry), RetryRemaining);
        PrintLog($"Scheduling retry {_errorRetryCount}/{_maxErrorRetry} in {RetryRemaining} seconds");
      }
      else
      {
        _errorRetryCount = 0;
        _retryTargetTrack = null;
        _reloading = false;
        PrintError($"Maximum retry count ({_maxErrorRetry}) reached. Stopping retry attempts.");
      }
    }

    public void ErrorRetry()
    {
      // Delayed Udon events cannot be cancelled. Only consume the current
      // request once, even after selecting the same URL or extending a wait.
      if (_retryTargetTrack == null) return;
      if (SyncedState == PlayerState.Idle || !TrackUtils.Equals(_retryTargetTrack, Track))
      {
        _errorRetryCount = 0;
        _retryTargetTrack = null;
        return;
      }
      if (RetryRemaining > 0f || SkipAnnounced)
      {
        SendCustomEventDelayedSeconds(nameof(ErrorRetry), Mathf.Max(RetryRemaining, SkipAnnounced ? Mathf.Max(SkipRemaining, 0.25f) : 0f));
        return;
      }
      _retryTargetTrack = null;
      if (IsPlaying) return;
      if (!ActiveHandler.IsValidTrack(Track))
      {
        if (_skipFailedTracks)
        {
          _failedHere = true;
          DecideFailure();
          NotifyRecovery();
        }
        return;
      }

      ActiveHandler.LoadTrack(Track);
      MarkLoadStarted();

      int len = _listeners.Length;
      for (int i = 0; i < len; i++)
      {
        var listener = _listeners[i];
        if (Utilities.IsValid(listener)) listener.AfterVideoRetry();
      }
    }

    // Peers must leave the wait screen even when the owner never started.
    // Keep the owner's error and its details visible. A failed local reload
    // of an already playing video never gets here.
    private void StopAfterFailure()
    {
      _syncedState = (byte)PlayerState.Idle;
      _skipAtMs = 0;
      ResetReports();
      if (!_isLocal) RequestSerialization();
      NotifyRecovery();
    }

    public override void OnOwnershipTransferred(VRCPlayerApi player)
    {
      _claimingOwnership = false;
      if (!_isLocal)
      {
        ObserveOwner();
        ParticipantsChanged();
        if (_skipFailedTracks)
        {
          if (IsObjectOwner) CancelSkip();
          NotifyRecovery();
        }
        if (Utilities.IsValid(player) && player.isLocal && IsObjectOwner)
        {
          // Let queue, history and dynamic slots take ownership first.
          SendCustomEventDelayedFrames(nameof(_ResumePlaybackAfterTransfer), 1);
        }
        else if (IsStarting && _startRequested)
        {
          _startRequested = false;
          ActiveHandler.Pause();
        }
      }
      int len = _listeners.Length;
      for (int i = 0; i < len; i++)
      {
        var listener = _listeners[i];
        if (Utilities.IsValid(listener)) listener.AfterOwnerChanged();
      }
    }

    public void _ResumePlaybackAfterTransfer()
    {
      if (_isLocal || !IsObjectOwner || _claimingOwnership) return;
      if (_forwardAtMs != 0) AutoForward();
      else if (_endedLocally && SyncedState == PlayerState.Playing) FinishTrack();
      else if (_skipFailedTracks && _failedHere) DecideFailure();
      else if (_skipFailedTracks && IsPlaying && SyncedState == PlayerState.Playing) ResetFailedRun();
      else if (IsStarting && !_waitingToLoad && _retryTargetTrack == null)
      {
        if (IsError) StopAfterFailure();
        else ApplySyncedState();
      }
    }
  }
}