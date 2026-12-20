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
      PrintLog($"{_handler.Type.GetString()}: Video pause.");
    }

    public override void AfterVideoStopped()
    {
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
      if (!IsStarting) _errorRetryCount = 0;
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
      if (IsStarting) return;
      if (Networking.IsOwner(gameObject) || _isLocal)
      {
        if (_forwardInterval >= 0)
        {
          _autoForward = true;
          SendCustomEventDelayedSeconds(nameof(AutoForward), _forwardInterval);
        }
        else
        {
          ClearPlaylistIndexes();
        }
        _syncedState = (byte)PlayerState.Idle;
        ActiveHandler.Stop();
      }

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
      if (_retryTargetTrack == null && IsStarting && Networking.IsOwner(gameObject))
        EndFailedStart();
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

        var nextSafeRetryTime = _lastLoadTime + SAFETY_RETRY_INTERVAL;
        var delay = Time.time >= nextSafeRetryTime ? 0 : nextSafeRetryTime - Time.time;
        SendCustomEventDelayedSeconds(nameof(ErrorRetry), delay);
        PrintLog($"Scheduling retry {_errorRetryCount}/{_maxErrorRetry} in {delay} seconds");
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
      if (SyncedState == PlayerState.Idle || _retryTargetTrack == null || !TrackUtils.Equals(_retryTargetTrack, Track))
      {
        _errorRetryCount = 0;
        _retryTargetTrack = null;
        PrintLog("Retry cancelled: track has changed.");
        return;
      }

      if (IsPlaying || !ActiveHandler.IsValidTrack(Track))
      {
        _retryTargetTrack = null;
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
    private void EndFailedStart()
    {
      _syncedState = (byte)PlayerState.Idle;
      RequestSerialization();
    }

    public override void OnOwnershipTransferred(VRCPlayerApi player)
    {
      if (IsStarting)
      {
        if (Networking.IsOwner(gameObject))
        {
          // A button may be taking ownership to stop or replace the track.
          SendCustomEventDelayedFrames(nameof(_ResumePendingStart), 1);
        }
        else if (_startRequested)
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

    public void _ResumePendingStart()
    {
      if (!IsStarting || !Networking.IsOwner(gameObject)) return;
      if (_retryTargetTrack != null) return;
      if (IsError) EndFailedStart();
      else ApplySyncedState();
    }
  }
}