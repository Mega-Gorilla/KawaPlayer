using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace Yamadev.YamaStream
{
  public partial class Controller
  {
    [SerializeField] private bool _skipFailedTracks;
    private const int SKIP_DELAY_MS = 3000;
    [UdonSynced] private int _skipAtMs;
    [UdonSynced] private int _skipOwnerId;
    // Only committed skips count. On takeover the current item still gets
    // a chance on the new owner. A queue item is removed when it is played.
    [UdonSynced] private byte[] _skipped = new byte[0];
    private int _skipVersion;
    private object[][] _failureList;
    private bool _personalLoad;
    private bool _failedHere;
    private bool _waitingToLoad;
    private bool _hasLoaded;
    private bool _retryRequested;
    private float _retryFrom;
    private float _retryAt;

    private bool ManagesPlayback => _isLocal || (IsObjectOwner && !_claimingOwnership);
    public bool FailedHere => _failedHere;
    public bool WaitingToRetry => _skipFailedTracks && _retryTargetTrack != null;
    public int RetryNumber => _errorRetryCount;
    public float RetryDelay => _retryAt - _retryFrom;
    public float RetryRemaining => Mathf.Max(0f, _retryAt - Time.time);
    public bool SkipAnnounced
    {
      get
      {
        if (!_skipFailedTracks || _skipAtMs == 0 || SyncedState == PlayerState.Idle) return false;
        if (_isLocal) return true;
        var owner = Networking.GetOwner(gameObject);
        return Utilities.IsValid(owner) && owner.playerId == _skipOwnerId;
      }
    }
    public float SkipRemaining => _skipAtMs == 0 ? 0f : Mathf.Max(0, _skipAtMs - Networking.GetServerTimeInMilliseconds()) * 0.001f;

    private void NotifyRecovery()
    {
      if (_skipFailedTracks) SendCustomVideoEvent("_RefreshRecovery");
    }

    private void ClearSkipped()
    {
      if (_skipped.Length > 0) _skipped = new byte[0];
      _failureList = null;
    }

    private void ResetFailedRun()
    {
      if (_skipped.Length == 0) return;
      ClearSkipped();
      if (!_isLocal) RequestSerialization();
    }

    private void CancelSkip()
    {
      if (_skipAtMs == 0) return;
      _skipAtMs = 0;
      if (!_isLocal && IsObjectOwner) RequestSerialization();
      NotifyRecovery();
    }

    private void DecideFailure()
    {
      if (!ManagesPlayback || !_failedHere || _retryTargetTrack != null || SyncedState == PlayerState.Idle) return;
      if (_personalLoad)
      {
        if (IsStarting) StopAfterFailure();
        return;
      }
      if (SkipAnnounced) return;
      bool queued = Utilities.IsValid(_queue) && _queue.TrackCount > 0;
      if (_forwardInterval < 0 || (!queued && NextPlaylistIndex(true, false) < 0))
      {
        StopAfterFailure();
        return;
      }

      _failureList = Utilities.IsValid(ActivePlaylist) ? ActivePlaylist.Tracks : null;
      _skipVersion = _trackVersion;
      _skipOwnerId = _isLocal ? 0 : LocalPlayer.playerId;
      _skipAtMs = Networking.GetServerTimeInMilliseconds() + SKIP_DELAY_MS;
      if (_skipAtMs == 0) _skipAtMs = 1;
      if (!_isLocal) RequestSerialization();
      SendCustomEventDelayedSeconds(nameof(_SkipFailedTrack), SKIP_DELAY_MS * 0.001f);
      NotifyRecovery();
    }

    public void _SkipFailedTrack()
    {
      if (!SkipAnnounced || !ManagesPlayback || _trackVersion != _skipVersion ||
          !_failedHere || _personalLoad || _retryTargetTrack != null) return;
      float remaining = SkipRemaining;
      if (remaining > 0f)
      {
        SendCustomEventDelayedSeconds(nameof(_SkipFailedTrack), remaining);
        return;
      }
      if (!_isLocal && Utilities.IsValid(_queue) && !Networking.IsOwner(_queue.gameObject))
      {
        _queue.TakeOwnership();
        SendCustomEventDelayedSeconds(nameof(_SkipFailedTrack), 1f);
        return;
      }
      _skipAtMs = 0;
      if (_forwardInterval < 0 || !Advance(true)) StopAfterFailure();
      NotifyRecovery();
    }

    private void OnRecoveryListChanged(string eventName)
    {
      if (!_skipFailedTracks || !ManagesPlayback) return;
      if (eventName == nameof(AfterPlaylistsUpdated))
      {
        if (_failureList == null || (Utilities.IsValid(ActivePlaylist) && ActivePlaylist.Tracks == _failureList)) return;
        ResetFailedRun();
      }
      else if (eventName != nameof(AfterQueueUpdated)) return;
      if (_skipAtMs != 0)
      {
        CancelSkip();
        StopAfterFailure();
      }
    }

    // The shared cutover is three seconds. The next native load may have
    // to wait longer on a particular client, including a late joiner.
    private void LoadSelectedTrack()
    {
      if (_skipFailedTracks && _hasLoaded && ActiveHandler.Type != VideoPlayerType.ImageViewer)
      {
        float wait = _lastLoadTime + SAFETY_RETRY_INTERVAL - Time.time;
        if (wait > 0f)
        {
          _waitingToLoad = true;
          SendCustomEventDelayedSeconds(nameof(_LoadSelectedTrack), wait);
          return;
        }
      }
      _waitingToLoad = false;
      ActiveHandler.LoadTrack(Track);
      MarkLoadStarted();
    }

    public void _LoadSelectedTrack()
    {
      if (!_waitingToLoad || SyncedState == PlayerState.Idle) return;
      LoadSelectedTrack();
    }

    private void SetRetryDeadline()
    {
      float delay = 0f;
      if (_skipFailedTracks && !_retryRequested && _playingIds.Length > 0)
        delay = _errorRetryCount == 1 ? 3f : _errorRetryCount == 2 ? 5f : _errorRetryCount == 3 ? 10f : 20f;
      _retryAt = Mathf.Max(_retryFrom + delay, _lastLoadTime + SAFETY_RETRY_INTERVAL);
    }
  }
}
