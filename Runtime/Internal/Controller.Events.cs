using VRC.SDKBase;
using VRC.SDK3.Components.Video;
using UnityEngine;

namespace Yamadev.YamaStream
{
  public partial class Controller
  {
    // Set while AfterVideoReady starts the video: that is not the owner
    // pressing play, and AfterVideoReady decides itself what to share.
    private bool _playingOnReady;

    public override void AfterVideoPlayed()
    {
      if (Networking.IsOwner(gameObject) && !_isLocal && !_reloading && !_playingOnReady)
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
      if (Networking.IsOwner(gameObject) && !_isLocal && !_reloading)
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
      _stopTold = true;
      _errorStays = false;
      EndRetries();
      _hadPlayerError = false;

      if (!_reloading)
      {
        ClearReloadReason();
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

    public override void AfterVideoReady()
    {
      EndRetries();
      _hadPlayerError = false;
      MarkYouTubePagePlayable();
      ClearReloadReason();
      _lastCheckedVideoTime = -1f;
      _playingOnReady = true;
      if (SyncedState == PlayerState.Playing) ActiveHandler.Play();
      if (SyncedState == PlayerState.Idle) ActiveHandler.Stop();
      _playingOnReady = false;
      CheckRepeat();

      // The owner starts the shared time only when there is none: the track it
      // has just started. Any other load -- a reload, a retry after an error,
      // or one an owner took over while it was loading -- is placed by the
      // time already shared. Sharing 0 then sent everyone back to the start
      // (issue #234). That placing is exact: the margin of the check made
      // once a second is for drift, and a client that got ready later than
      // the owner would otherwise stay behind by up to that margin.
      if (Networking.IsOwner(gameObject) && !_isLocal && !HasSyncedVideoTime)
      {
        UpdateSyncedVideoTime(0f);
        RequestSerialization();
      }
      else EnsureVideoTime(true);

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
        _requestedReloadReason = _reloadAfterLoadReason;
        RequestReload();
      }
    }

    public override void AfterVideoStarted()
    {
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
      // An error of a load stopped meanwhile: nothing to show or load again.
      if (SyncedState == PlayerState.Idle)
      {
        PrintLog($"{videoError} after the stop, ignored.");
        return;
      }

      RecordError(videoError);

      HandleErrorRetry(videoError);
      _errorStays = !_retryWaiting;
      RecordErrorRetry();
      int len = _listeners.Length;
      for (int i = 0; i < len; i++)
      {
        var listener = _listeners[i];
        if (Utilities.IsValid(listener)) listener.AfterVideoErrorOccurred(videoError);
      }
    }

    private void HandleErrorRetry(VideoError videoError)
    {
      // A reload that failed is retried as any load is, and shown as such,
      // and one left to the try that failed is not told of the next.
      ClearReloadReason();
      _mergedReloadReason = string.Empty;

      switch (videoError)
      {
        case VideoError.AccessDenied:
          PrintError("Access denied - no retry will be attempted");
          EndRetries();
          _reloading = false;
          return;
        case VideoError.InvalidURL:
          PrintError("Invalid URL - no retry will be attempted");
          EndRetries();
          _reloading = false;
          return;
        case VideoError.PlayerError:
          _hadPlayerError = true;
          ReadYouTubePage();
          break;
      }

      if (!string.IsNullOrEmpty(UnplayableReason))
      {
        PrintError($"YouTube's page says the video cannot be played ({UnplayableReason}) - no retry will be attempted");
        EndRetries();
        _reloading = false;
        return;
      }

      if (_errorRetryCount < _maxErrorRetry)
      {
        ChooseRetryPlayer(videoError);
        _errorRetryCount++;
        _retryTargetTrack = Track;

        var nextSafeRetryTime = _lastLoadTime + SAFETY_RETRY_INTERVAL;
        var delay = Time.time >= nextSafeRetryTime ? 0 : nextSafeRetryTime - Time.time;
        _retryWaiting = true;
        _retryAt = Time.time + delay;
        _retryEventsScheduled++;
        SendCustomEventDelayedSeconds(nameof(ErrorRetry), delay);
        PrintLog($"Scheduling retry {_errorRetryCount}/{_maxErrorRetry} in {delay} seconds");
      }
      else
      {
        EndRetries();
        _reloading = false;
        PrintError($"Maximum retry count ({_maxErrorRetry}) reached. Stopping retry attempts.");
      }
    }

    // The player a retry uses, chosen only when one is to come, so that an
    // error that stays is on the player that failed. A YouTube video is
    // retried on AVPro only (issue #384), whatever the error: Unity reads
    // YouTube at 360p and no live stream (#139, #166), so going over to it
    // lost the quality a retry on AVPro gets back, and a live stream's try.
    // Any other video goes over to the other player at the
    // _useFallbackAfterErrors-th error, and back for the next, after a Player
    // Error; the other errors keep the player.
    private void ChooseRetryPlayer(VideoError videoError)
    {
      bool useFallback;
      if (TrackProviderUtils.IsYouTubeTrack(Track)) useFallback = GoesOverToAVPro(Track);
      else if (videoError == VideoError.PlayerError) useFallback = _useFallbackAfterErrors > 0 && _errorRetryCount == _useFallbackAfterErrors - 1 && Utilities.IsValid(Handler.FallbackHandler);
      else return;
      if (useFallback && !_useFallback) PrintLog($"Switching to fallback handler: {Handler.FallbackHandler.Type.GetString()}");
      SetUseFallback(useFallback);
    }

    // Whether the track is a YouTube video on Unity: once it has failed there
    // it goes over to AVPro, its retries and a reload after them alike.
    private bool GoesOverToAVPro(object[] track)
    {
      var fallback = Handler.FallbackHandler;
      return Handler.Type != VideoPlayerType.AVProVideoPlayer && Utilities.IsValid(fallback)
        && fallback.Type == VideoPlayerType.AVProVideoPlayer && TrackProviderUtils.IsYouTubeTrack(track);
    }

    // No retry waits or loads any more: the video got ready, stopped or
    // loads anew, or the retries ended.
    private void EndRetries()
    {
      _errorRetryCount = 0;
      _retryTargetTrack = null;
      _retryWaiting = false;
      _mergedReloadReason = string.Empty;
    }

    // ErrorRetry events not run yet. One scheduled for an earlier load, which
    // a new track has since replaced, runs before the one now waiting (each
    // runs 5.1 s after its load), and is left for it: loading then would
    // come within 5 s of the last load.
    private int _retryEventsScheduled;

    public void ErrorRetry()
    {
      if (_retryEventsScheduled > 0) _retryEventsScheduled--;
      if (_retryEventsScheduled > 0 || !_retryWaiting) return;
      _retryWaiting = false;

      if (SyncedState == PlayerState.Idle || _retryTargetTrack == null || !TrackUtils.Equals(_retryTargetTrack, Track))
      {
        EndRetries();
        PrintLog("Retry cancelled: the track was stopped or has changed.");
        SendCustomVideoEvent(RetryChangedEvent);
        return;
      }

      if (!ActiveHandler.IsValidTrack(Track))
      {
        PrintError($"Retry cancelled: {ActiveHandler.Type.GetString()} cannot load the track.");
        KeepError();
        return;
      }

      // The try is made even while the failed player still plays: a video that
      // gets ready ends the wait, and the screen has said that it loads again.
      MarkLoadStarted();
      ActiveHandler.LoadTrack(Track);

      int len = _listeners.Length;
      for (int i = 0; i < len; i++)
      {
        var listener = _listeners[i];
        if (Utilities.IsValid(listener)) listener.AfterVideoRetry();
      }
    }

    // The retry waiting is given up. The error then stays, as after the last
    // retry, on the player that failed, and its details say no other try came.
    private void KeepError()
    {
      EndRetries();
      _reloading = false;
      _errorStays = true;
      if (_errorCount > 0)
      {
        _errorNextPlayers[ErrorSlot(0)] = -1;
        SetUseFallback(Handler.Type != GetErrorPlayer(0));
      }
      SendCustomVideoEvent(RetryChangedEvent);
    }

    public override void OnOwnershipTransferred(VRCPlayerApi player)
    {
      int len = _listeners.Length;
      for (int i = 0; i < len; i++)
      {
        var listener = _listeners[i];
        if (Utilities.IsValid(listener)) listener.AfterOwnerChanged();
      }
    }
  }
}