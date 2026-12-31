using VRC.SDKBase;
using VRC.SDK3.Components.Video;
using UnityEngine;

namespace Yamadev.YamaStream
{
  public partial class Controller
  {
    // Counts what the listeners are told of playing, pausing and stopping. One
    // may answer with the opposite, which all hear of at once: those who had
    // still to hear of the first are then not told of it any more, or they
    // would take it for the newer.
    private int _playbackNotice;
    // Counts the stops told of. What a listener is told of a video that was
    // loaded, got ready, started, was moved or is loaded again stays true when
    // another pauses it, but not once it was stopped or replaced: those who had
    // still to hear of it are then not told, or they would take it for the
    // newer.
    private int _stopsTold;
    // The load under way is still to be told of. A field, as a listener told of
    // the track may choose another meanwhile, whose load is then told of first.
    private bool _loadUntold;

    // The owner's place came while no video was ready here: whose time is shared
    // is known once one is.
    private bool _tookOverLoading;

    public override void AfterVideoPlayed()
    {
      PlayOn();
      // Its end may come before the look that was due while it was paused.
      CheckRepeat();
      _playbackNotice++;
      int notice = _playbackNotice;
      int len = _listeners.Length;
      for (int i = 0; i < len && notice == _playbackNotice; i++)
      {
        var listener = _listeners[i];
        if (Utilities.IsValid(listener)) listener.AfterVideoPlayed();
      }
      PrintLog($"{_handler.Type.GetString()}: Video play.");
    }

    public override void AfterVideoPaused()
    {
      _playbackNotice++;
      int notice = _playbackNotice;
      int len = _listeners.Length;
      for (int i = 0; i < len && notice == _playbackNotice; i++)
      {
        var listener = _listeners[i];
        if (Utilities.IsValid(listener)) listener.AfterVideoPaused();
      }
      PrintLog($"{_handler.Type.GetString()}: Video pause.");
    }

    // Every stop is told between here and the end of AfterVideoStopped, also
    // when a script stopped the video player itself.
    public override void BeforeVideoStop()
    {
      _noticesUnderWay++;
      _tellingStop = true;
      _stopReported = false;
      _stopEndsShared = OwnsPlayback && !_reloading && !_receiving;
    }

    private void EndNotice()
    {
      _noticesUnderWay--;
      if (_noticesUnderWay > 0) return;
      PlayChosenTrack();
      RunRequestedReload();
    }

    public override void AfterVideoStopped()
    {
      _stopReported = true;
      _playbackNotice++;
      _stopsTold++;
      _loadUntold = false;
      _startRequested = false;
      _errorRetryCount = 0;
      _retryAt = 0f;
      ForgetVideoPlace();
      if (!_reloading) EndTrack();

      int len = _listeners.Length;
      for (int i = 0; i < len; i++)
      {
        var listener = _listeners[i];
        if (Utilities.IsValid(listener)) listener.AfterVideoStopped();
      }
      PrintLog($"{_handler.Type.GetString()}: Video stop.");
      _tellingStop = false;
      EndNotice();
    }

    private void EndTrack()
    {
      SetUseFallback(false);
      // The track's own player still holds the error that the fallback took
      // over from.
      if (Handler.IsError) Handler.Stop();

      // Shared, like the track, so they are the owner's to clear, also when a
      // script stopped the video player itself.
      if (_stopEndsShared)
      {
        _syncedState = (byte)PlayerState.Idle;
        _repeat = 0;
        _toldRepeat = 0;
      }
      // Read before the track goes, and told only once all is settled.
      if (_stopEndsShared && !_isLocal) UpdateSharedTitle();
      _track = TrackUtils.CreateEmptyTrack();
      if (_stopEndsShared && !_isLocal) EndSharedTrack();
      NotifyTrackUpdated();
    }

    // A load really begins, which may be later than the selection when another
    // began less than 5.1 s before. Retry and ReSync intervals run from here. It
    // takes the speed and resolution as they are, so the reload that waited
    // for the load before it to be ready is no longer needed.
    public override void BeforeVideoLoad()
    {
      _lastLoadTime = Time.time;
      _reloadAfterLoad = false;
      ForgetVideoPlace();
    }

    public override void AfterVideoReady()
    {
      // A ready peer is still waiting. Keep the owner's retry count until
      // playback really starts: Ready followed by an error is not success.
      if (!IsStarting) _errorRetryCount = 0;
      _lastCheckedVideoTime = -1f;
      // The video of the track chosen before may have got ready first and
      // played until now (BaseVideoPlayerHandler): what it left is over.
      _startRequested = false;
      ForgetVideoPlace();
      RememberLength();
      if (ActiveHandler.TookPlace) ForgetPlaceChosen();
      if (ActiveHandler.TookPlace && OwnsPlayback)
      {
        if (SharesPlayback && !IsStarting) StartAgain();
        ForgetSection();
      }
      TakeSharedTime(_tookOverLoading);
      _tookOverLoading = false;
      if (OwnsPlayback) MendSection(false);
      ApplySyncedState();
      CheckRepeat();

      // A late joiner or reload follows the established clock exactly.
      // Never publish zero over a running track on takeover (#234).
      // The owner's video gives way at about the same time as one here, and a
      // new shared time is then on its way.
      if (ActiveHandler.TookPlace && !OwnsPlayback) PlaceVideo(Time.time + PLACE_WAIT);
      else if (_isLocal) FollowSection();
      else PlaceVideo(0f);
      // It was stopped meanwhile, or a listener told that it plays chose
      // another track.
      if (Stopped || IsLoading) return;

      int stops = _stopsTold;
      int len = _listeners.Length;
      for (int i = 0; i < len && stops == _stopsTold; i++)
      {
        var listener = _listeners[i];
        if (Utilities.IsValid(listener)) listener.AfterVideoReady();
      }
      PrintLog($"{_handler.Type.GetString()}: Video ready.");

      // A change of speed or resolution made while loading reloads now.
      if (_reloadAfterLoad)
      {
        _reloadAfterLoad = false;
        RequestReload();
      }
    }

    // Another video took the place of the one the owner had. The last to come
    // is taken for the track's own, and begins for everyone from its beginning,
    // as in VizVid, whoever the owner was as the one before began (#391). The
    // same URL loaded twice, as by a ReSync while it loaded, is only placed,
    // also when a live stream has become a recording meanwhile.
    private void StartAgain()
    {
      if (SyncedState == PlayerState.Paused)
      {
        _syncedLive = HasNoLength;
        ShareVideoTime(0f);
      }
      else
      {
        WaitForStart();
      }
      RequestSerialization();
    }

    // The section was chosen on the video that gave way.
    private void ForgetSection()
    {
      if (!RepeatUtils.IsOn(_repeat)) return;
      _repeat = 0;
      TellRepeat();
    }

    private void WaitForStart()
    {
      _syncedState = (byte)PlayerState.Starting;
      ResetSyncedVideoTime();
    }

    public override void AfterVideoStarted()
    {
      // Placed before its start by the time of the video before it, which is
      // gone, as that move may still be under way: it begins at the beginning.
      if (IsStarting && _startRequested && SharesPlayback && !HasNoLength && _movedTo > 0f) StartFromBeginning();
      else StartAt(VideoTime);
    }

    // With a delay, or a section that repeats, StartAt makes the one move there
    // is: Unity Video Player may stand still when it is moved twice.
    private void StartFromBeginning()
    {
      if ((_localDelay == 0f && !RepeatsSection) || HasNoLength) SeekLocal(0f);
      if (_startRequested) StartAt(0f);
    }

    private void StartAt(float time)
    {
      if (IsStarting)
      {
        // The owner's place went to someone else after Play: the start is
        // theirs to give. On Unity Video Player a pause given before this
        // does not hold, so it is given here as well.
        if (!_startRequested || !SharesPlayback)
        {
          _startRequested = false;
          ActiveHandler.Pause();
          return;
        }
        _startRequested = false;
        _syncedState = (byte)PlayerState.Playing;
        _syncedLive = HasNoLength;
        ShareVideoTime(_syncedLive ? 0f : PickInSection(time));
        RequestSerialization();
        // Everyone starts at the same place, and only then does the owner's
        // delay move the owner's own video. A section chosen by a script before
        // the start begins at its own.
        if (_localDelay != 0f || RepeatsSection) PlaceVideo(0f);
        // A listener told of that move stopped it or chose another track.
        if (Stopped || IsLoading) return;
      }
      _errorRetryCount = 0;

      // Someone paused between this player's Play and its start, and on Unity
      // Video Player a pause given before the start does not hold. The start
      // is told once it plays on.
      if (SyncedState == PlayerState.Paused && IsPlaying)
      {
        ApplySyncedState();
        if (!PlaceBooked) FollowSharedTime();
        return;
      }

      int stops = _stopsTold;
      int len = _listeners.Length;
      for (int i = 0; i < len && stops == _stopsTold; i++)
      {
        var listener = _listeners[i];
        if (Utilities.IsValid(listener)) listener.AfterVideoStarted();
      }
      PrintLog($"{_handler.Type.GetString()}: Video start.");
    }

    public override void AfterVideoLooped()
    {
      if (IsStarting) return;
      DropHeldMove();
      // The owner had moved it already, and it waits here to be placed.
      if (PlaceBooked) return;
      // Nor is one told late, from before the last round, where the video is
      // now. A section that repeats up to the video's end goes back to its own
      // start with its next round (_CheckRepeat).
      if (NoticeIsLate) return;
      // It is no longer where it was put, unless that was only a moment ago:
      // on one's own, a late one comes this far.
      if (Time.time >= _endDue - END_ROUNDING) _movedTo = -1f;
      if (RepeatsSection)
      {
        _loopedInSection = true;
        return;
      }
      if (SharesPlayback && !IsLive)
      {
        ShareVideoTime(0f);
        RequestSerialization();
      }

      int notice = _playbackNotice;
      int len = _listeners.Length;
      for (int i = 0; i < len && notice == _playbackNotice; i++)
      {
        var listener = _listeners[i];
        if (Utilities.IsValid(listener)) listener.AfterVideoLooped();
      }
      PrintLog($"{_handler.Type.GetString()}: Video loop.");
      if (_localDelay != 0f && SharesPlayback) PlaceVideo(0f);
    }

    // The track is over for everyone once the owner's video has ended.
    private void FinishTrack()
    {
      if (_forwardInterval >= 0)
      {
        _autoForward = true;
        WaitForAutoForward();
      }
      else
      {
        SetPlaylistPlace(-1, -1, string.Empty);
      }
      ActiveHandler.Stop();
    }

    public override void AfterVideoErrorOccurred(VideoError videoError)
    {
      _startRequested = false;
      ForgetVideoPlace();
      RecordError(videoError);

      HandleErrorRetry(videoError);
      RecordErrorRetry();
      TellError(videoError);
    }

    // The owner's error that no retry is to come for also ends the wait for the
    // start: everyone else has to leave it. The error and its details stay
    // here, unless a listener told of this stops.
    private void TellError(VideoError videoError)
    {
      _noticesUnderWay++;
      int notice = _playbackNotice;
      if (!RetryWaiting && IsStarting && SharesPlayback)
      {
        _syncedState = (byte)PlayerState.Idle;
        EndSharedTrack();
      }

      int len = _listeners.Length;
      for (int i = 0; i < len && notice == _playbackNotice; i++)
      {
        var listener = _listeners[i];
        if (Utilities.IsValid(listener)) listener.AfterVideoErrorOccurred(videoError);
      }
      EndNotice();
    }

    private void HandleErrorRetry(VideoError videoError)
    {
      switch (videoError)
      {
        case VideoError.AccessDenied:
          PrintError("Access denied - no retry will be attempted");
          _errorRetryCount = 0;
          return;
        case VideoError.InvalidURL:
          PrintError("Invalid URL - no retry will be attempted");
          _errorRetryCount = 0;
          return;
        case VideoError.PlayerError:
          if (_errorRetryCount >= _maxErrorRetry) break;
          // The other player may not take the URL (Unity plays no rtmp):
          // that retry then stays on the track's own.
          if (_useFallbackAfterErrors > 0 && _errorRetryCount == _useFallbackAfterErrors - 1
            && Utilities.IsValid(Handler.FallbackHandler) && Handler.FallbackHandler.IsValidTrack(TrackToLoadAgain))
          {
            SetUseFallback(true);
            PrintLog($"Switching to fallback handler: {Handler.FallbackHandler.Type.GetString()}");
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
        _retryAt = Mathf.Max(Time.time, _lastLoadTime + SAFETY_RETRY_INTERVAL);
        var delay = _retryAt - Time.time;
        SendCustomEventDelayedSeconds(nameof(ErrorRetry), delay);
        PrintLog($"Scheduling retry {_errorRetryCount}/{_maxErrorRetry} in {delay} seconds");
      }
      else
      {
        _errorRetryCount = 0;
        PrintError($"Maximum retry count ({_maxErrorRetry}) reached. Stopping retry attempts.");
      }
    }

    // A scheduled event cannot be taken back, so one made for a retry that a
    // stop or another load has replaced still comes. It finds no retry
    // waiting, or one whose own time, and own event, is still ahead.
    public void ErrorRetry()
    {
      if (!RetryWaiting || Time.time < _retryAt - DELAYED_EVENT_MARGIN) return;
      _retryAt = 0f;
      if (IsPlaying && !IsStarting) return;

      LoadOnPlayer(TrackToLoadAgain);

      int stops = _stopsTold;
      int len = _listeners.Length;
      for (int i = 0; i < len && stops == _stopsTold; i++)
      {
        var listener = _listeners[i];
        if (Utilities.IsValid(listener)) listener.AfterVideoRetry();
      }
    }

    public override void OnOwnershipTransferred(VRCPlayerApi player)
    {
      if (IsStarting && _startRequested && !SharesPlayback)
      {
        _startRequested = false;
        ActiveHandler.Pause();
      }
      // At once, or the event of an earlier wait of this player's own could
      // come before the frame is over, and find its time gone by.
      if (_autoForward && SharesPlayback) WaitForAutoForward();
      // Before the operation that takes the ownership goes on, and before the
      // video here ends.
      _tookOverLoading = SharesPlayback && !ActiveHandler.IsReady;
      // A seek (SetTime) places it itself: moved twice at once, a video may
      // stand still.
      if (TakeSharedTime(true) && Time.frameCount != _lastSetTimeFrame) PlaceVideo(ActiveHandler.MovesLostUntil);
      SendCustomEventDelayedFrames(nameof(_AfterOwnerChanged), 1);
    }

    // A frame later, as this player may be becoming the owner in the middle of
    // an operation, such as to stop or replace the track: it is done by now.
    public void _AfterOwnerChanged()
    {
      if (SharesPlayback) TakeOverPlayback();
      int len = _listeners.Length;
      for (int i = 0; i < len; i++)
      {
        var listener = _listeners[i];
        if (Utilities.IsValid(listener)) listener.AfterOwnerChanged();
      }
    }

    // The shared time may be that of the earlier video, and the owner's another.
    // When this player had that one before, and takes the owner's place (taken),
    // its video begins for everyone: the time tells nothing of it. Otherwise,
    // also after the owner's own ReSync, the time goes on for it as it is, and
    // the others are told what the owner has open now (_ownerLength). So it does
    // where the owner before had the same one open: it has gone on by that time
    // already. Whether a pause has to be placed at the beginning.
    private bool TakeSharedTime(bool taken)
    {
      if (!SharesPlayback || !ActiveHandler.IsReady || Duration <= 0f || HasSharedVideo) return false;
      if (taken && IsSameLength(_syncedLength, _lengthBefore)
        && !IsSameLength(_syncedLength, Duration) && !IsSameLength(_ownerLength, Duration))
      {
        StartAgain();
        ForgetSection();
        return SyncedState == PlayerState.Paused;
      }
      float length = MayBeEarlier || _syncedLength > 0f ? Duration : 0f;
      if (!HasSyncedVideoTime || _syncedLive || length == _ownerLength) return false;
      // The same video may be a little longer elsewhere, which tells nothing.
      // The rounds made so far go into the time that goes on.
      if (MayBeEarlier && _syncedLength > 0f && _ownerLength == 0f && RepeatUtils.IsOn(_repeat))
      {
        ShareVideoPlace();
        ForgetSection();
      }
      _ownerLength = length;
      RequestSerialization();
      return false;
    }

    // What the owner before left for the new one: a section chosen before that
    // one knew the video's length, a track that ended here first, or a start
    // that all wait for.
    private void TakeOverPlayback()
    {
      MendSection(true);
      if (SyncedState == PlayerState.Playing) SettleEnd(false);
      // What was sent as the ownership moved may not have reached everyone. A
      // video whose start this player had not heard of may play already for
      // them: they wait for it now, however long its load takes here.
      Share();
      if (!IsStarting || RetryWaiting) return;
      // Its video had failed while the start was still someone else's to give.
      // Told once more, now that all stop, the listeners stop too.
      if (IsError) TellError(GetVideoError(0));
      // Stopped here alone, by a script that stopped the video player itself.
      else if (Stopped) RequestReload();
      else ApplySyncedState();
    }
  }
}