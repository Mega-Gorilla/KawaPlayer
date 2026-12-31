using System;
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace Yamadev.YamaStream
{
  public enum PlayerState
  {
    Idle,
    Playing,
    Paused,
    Starting,
  }

  [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
  [DefaultExecutionOrder(-1000)]
  [DisallowMultipleComponent]
  public partial class Controller : YamaPlayerListener
  {
    [SerializeField, HideInInspector] private string _version;
    [SerializeField] private PlayerHandler[] _videoPlayerHandlers = new PlayerHandler[0];
    [SerializeField] private bool _allowAutoSwitchHandler = true;
    [SerializeField, Range(0, 10)] private int _useFallbackAfterErrors = 1;
    [SerializeField] private string _timeFormat = @"hh\:mm\:ss";
    [SerializeField] private bool _isLocal;
    [SerializeField, Range(0, 10)] private int _maxErrorRetry = 5;
    [SerializeField, UdonSynced, FieldChangeCallback(nameof(SyncedLoop))] private bool _loop;
    [UdonSynced, FieldChangeCallback(nameof(SyncedSpeed))] private float _speed = 1f;
    [UdonSynced] private ulong _repeat;
    [UdonSynced] private byte _syncedState;
    [UdonSynced] private int _handlerIndex;
    [UdonSynced] private string _title = string.Empty;
    [UdonSynced] private VRCUrl _url = VRCUrl.Empty;
    [UdonSynced] private byte[] _trackExtension = new byte[0];
    // Whether the player in use was switched to by a track -- a picture from
    // the tablet, a URL played on the player picked for it in the URL dialog,
    // or a track from a playlist or the queue -- rather than chosen in the
    // settings (issue #182). A URL entered next does not keep the image
    // viewer a picture left behind.
    [UdonSynced] private bool _handlerFromTrack;
    private bool _appliedHandlerFromTrack;
    private object[] _track;
    private PlayerHandler _handler;
    private bool _useFallback;
    private YamaPlayerListener[] _listeners = new YamaPlayerListener[0];
    private int _errorRetryCount;
    // When the retry waiting after an error loads; 0 while none waits.
    private float _retryAt;
    // How many stops, ends and errors are being told: a listener told of one
    // may stop again meanwhile. A track that it chooses, or a reload that it
    // asks for, runs once all have heard, or the stop would end that as well.
    private int _noticesUnderWay;
    private bool _stopReported;
    // A stop is being told. Another one then adds to it, and is not told again.
    private bool _tellingStop;
    // Whether the stop being told ends the track for everyone. Settled before
    // anyone hears of it: a listener that changes the queue becomes the owner.
    private bool _stopEndsShared;
    // What stops now makes room for a reload, or for a track that came in: the
    // track that everyone has goes on.
    private bool _reloading;
    private bool _receiving;
    // What stops now makes room for a track, player or load decided already: a
    // track that a listener would play in answer to that stop is turned away.
    private bool _replacing;
    // The track chosen last and its place in a playlist, until it plays, which
    // is at once except while a stop is being told.
    private object[] _chosenTrack;
    // The queue's own copy when it was chosen there. It leaves the queue only
    // as it plays: another choice, or a stop, may come before that.
    private object[] _chosenQueueTrack;
    private int _chosenPlaylistIndex;
    private int _chosenTrackIndex;
    private string _chosenPlaylistKey = string.Empty;
    private int _lastSetTimeFrame = 0;
    private float _lastLoadTime = 0f;
    // When the section that repeats is looked at next (_CheckRepeat), or 0.
    private float _sectionCheckAt;
    // The section the listeners were last told of.
    private ulong _toldRepeat;
    private string _uiLanguage = string.Empty;

    public const float SAFETY_RETRY_INTERVAL = 5.1f;
    // A delayed event may come a little before the time it was asked for.
    public const float DELAYED_EVENT_MARGIN = 0.05f;
    // A reload while loading waits this long, so a load that is only slow is
    // not restarted: normal loads took up to 8.1 s in VRChat, resolving the
    // URL alone 3 to 5 s (issue #232). An error can be reloaded at once. The
    // global reload button waits as long after a send (GlobalReloadButton).
    public const float RELOAD_WAIT_WHILE_LOADING = 15f;
    // _RunPendingReload is scheduled: one at a time.
    private bool _reloadPending;
    // When a reload was last asked for; a load begun since covers it.
    private float _reloadRequestedAt;
    // A change of speed or resolution came while loading: reload once ready.
    private bool _reloadAfterLoad;

    private void Start()
    {
      if (!Utilities.IsValid(_videoPlayerHandlers) || _videoPlayerHandlers.Length == 0)
      {
        PrintError($"Video player handlers are not assigned to {name}");
        return;
      }

      SetupHandlers();
      ReadPlaylists();

      InitializeScreen();
      InitializeAudio();

      RegisterHandlerListeners();
    }

    // The time is checked before the handler is asked: IsPlaying is a call
    // into another behaviour, whose answer made garbage, and was asked every
    // frame (#356). While not playing, it is asked again a second later.
    private void Update()
    {
      if (Time.time - _lastSync <= SYNC_INTERVAL) return;
      if (IsPlaying) CheckVideoTime();
      else _lastSync = Time.time;
    }

    // Whoever plays, stops, seeks or changes a setting that everyone shares
    // becomes the owner first, whether from a UI or from a script: only the
    // owner's changes are sent, and one made by anyone else would stay on
    // their own screen, and go out later as if it were everyone's. What the
    // player does by itself is left to the owner. A local player shares
    // nothing, so nothing is taken.
    public override void TakeOwnership()
    {
      if (!_isLocal) base.TakeOwnership();
    }

    // Whether this player's playback is the one that counts: the owner's, or
    // a local player's own.
    public bool OwnsPlayback => _isLocal || Networking.IsOwner(gameObject);
    private bool SharesPlayback => !_isLocal && Networking.IsOwner(gameObject);

    private void Share()
    {
      if (SharesPlayback) RequestSerialization();
    }

    public string Version => _version;
    public string TimeFormat => _timeFormat;
    public bool IsLocal => _isLocal;
    public PlayerState SyncedState => (PlayerState)_syncedState;
    public bool IsStarting => SyncedState == PlayerState.Starting;
    private bool RetryWaiting => _retryAt > 0f;
    public bool IsLoading => ActiveHandler.IsLoading;
    // Whether there is a video here to play, pause or seek. One still loading
    // has no place of its own yet: sharing it sent everyone to the start.
    // A start that the video before waits for has that one to control.
    public bool CanControl => (!IsStarting || AwaitsChosen) && !IsLoading && !Stopped;
    // Whether a screen offers to pause. A video whose end is held stands still
    // while the track goes on, and tells of no pause and no play.
    public bool OffersPause => IsPlaying || IsEndHeld || (IsStarting && CanControl);
    // Nothing plays, for anyone. What this player's own screen shows does not
    // say: a video that failed here may be playing for everyone else. A local
    // player shares nothing, and asks itself.
    public bool IsIdle => _isLocal ? Stopped && !RetryWaiting : SyncedState == PlayerState.Idle;
    // Whether something may start by itself: not between two tracks, where the
    // next one is on its way.
    public bool CanAutoStart => IsIdle && !WaitingForNextTrack && !Utilities.IsValid(_chosenTrack);
    // Whether there is a video or a track to stop, for this player or for the
    // others.
    private bool HasSomethingToStop => !Stopped || IsError || RetryWaiting || SyncedState != PlayerState.Idle;
    // Whether a stop would do anything: a track that is on its way is called
    // off as well.
    public bool CanStop => HasSomethingToStop || WaitingForNextTrack || Utilities.IsValid(_chosenTrack);
    public bool Paused => ActiveHandler.IsPaused;
    public bool Stopped => ActiveHandler.IsStopped;
    public bool IsPlaying => ActiveHandler.IsPlaying;
    // Whether the video loaded has begun to play, and not only been asked to.
    public bool HasStarted => ActiveHandler.HasStarted;
    public bool IsError => ActiveHandler.IsError;
    public float Duration => ActiveHandler.Duration;
    public float VideoTime => ActiveHandler.Time;
    // Nobody is moved in a live stream. One that everyone started as live stays
    // so for a player whose own video has a length after a reload, as when the
    // stream is over and its URL gives a recording: that player's screen would
    // move the others.
    public bool IsLive => HasSharedLiveTime || HasNoLength;
    private bool HasNoLength => float.IsInfinity(Duration) || float.IsNaN(Duration);
    private bool IsPicture => ActiveHandler.Type == VideoPlayerType.ImageViewer;
    public string FormatedDuration => IsLive ? string.Empty : TimeSpan.FromSeconds(Duration).ToString(_timeFormat);
    public string FormatedVideoTime => IsLive ? string.Empty : TimeSpan.FromSeconds(VideoTime).ToString(_timeFormat);

    public YamaPlayerListener[] EventListeners
    {
      get => _listeners;
      set => _listeners = value;
    }

    public void AddListener(YamaPlayerListener listener)
    {
      if (!Utilities.IsValid(listener) || Array.IndexOf(_listeners, listener) >= 0) return;
      _listeners = _listeners.Add(listener);
      if (Utilities.IsValid(_shownTexture)) listener.AfterTextureUpdated(_shownTexture);
    }

    public void SendCustomVideoEvent(string eventName)
    {
      int len = _listeners.Length;
      for (int i = 0; i < len; i++)
      {
        _listeners[i].SendCustomEvent(eventName);
      }
    }

    // The language the local player last chose on any UI of this player.
    // Every UI follows it, so the screen and a tablet never show two
    // languages (issue #159). It is the player's own and is not synced.
    public string UILanguage => _uiLanguage;

    public void SetUILanguage(string language)
    {
      if (string.IsNullOrEmpty(language) || language == _uiLanguage) return;
      _uiLanguage = language;
      SendCustomVideoEvent("_OnUILanguageChanged");
    }

    public PlayerHandler Handler
    {
      get
      {
        if (!Utilities.IsValid(_handler))
        {
          _handler = _videoPlayerHandlers[0];
        }
        return _handler;
      }
#if !COMPILER_UDONSHARP
      [Obsolete("Handler への代入はなくなりました。SetPlayerType(VideoPlayerType.…) を呼んでください。 / Handler can no longer be assigned. Call SetPlayerType(VideoPlayerType.…) instead.", true)]
      set { }
#endif
    }

    private void SetHandler(PlayerHandler handler)
    {
      SetUseFallback(false);
      _handler = handler;
      _handlerIndex = Array.IndexOf(_videoPlayerHandlers, handler);
      Share();
      NotifyPlayerHandlerChanged();
      PrintLog($"Player handler changed to {_handler.Type.GetString()}.");
    }

    public bool HandlerFromTrack => _handlerFromTrack;

    // Also told when the same player stops or starts counting as switched to
    // by a track: which player a UI offers for the next URL follows that too.
    private void NotifyPlayerHandlerChanged()
    {
      int len = _listeners.Length;
      for (int i = 0; i < len; i++)
      {
        var listener = _listeners[i];
        if (Utilities.IsValid(listener)) listener.AfterPlayerHandlerChanged(_handler.Type);
      }
    }

    public PlayerHandler ActiveHandler
    {
      get
      {
        if (_useFallback && Utilities.IsValid(Handler.FallbackHandler)) return Handler.FallbackHandler;
        return Handler;
      }
    }

    private void SetUseFallback(bool value)
    {
      if (_useFallback == value) return;
      if (value)
      {
        if (!Utilities.IsValid(Handler.FallbackHandler)) return;
        _useFallback = true;
        return;
      }
      _useFallback = false;
      var fallback = Handler.FallbackHandler;
      if (Utilities.IsValid(fallback) && !fallback.IsStopped) fallback.Stop();
    }

    private void RegisterHandlerListeners()
    {
      int len = _videoPlayerHandlers.Length;
      for (int i = 0; i < len; i++)
      {
        var handler = _videoPlayerHandlers[i];
        if (Utilities.IsValid(handler)) handler.SetListener(this);
      }
    }

    private void SetupHandlers()
    {
      if (!Utilities.IsValid(_handler)) _handler = _videoPlayerHandlers[0];

      int len = _videoPlayerHandlers.Length;
      for (int i = 0; i < len; i++)
      {
        var handler = _videoPlayerHandlers[i];
        if (Utilities.IsValid(handler)) handler.Loop = _loop;
      }
    }

    public bool AllowAutoSwitchHandler
    {
      get => _allowAutoSwitchHandler;
      set => _allowAutoSwitchHandler = value;
    }

    public void SetPlayerType(VideoPlayerType playerType)
    {
      if (Handler.Type == playerType) SetPlayerHandler(Array.IndexOf(_videoPlayerHandlers, Handler));
      else SetPlayerHandler(FindHandlerIndexByType(playerType));
    }

    // Chooses the player rather than switches to it for a track: it stays for
    // the URLs entered next, even when a track had switched to it already.
    // The listeners told of a switch see it as chosen.
    public void SetPlayerHandler(int index)
    {
      if (!IsValidHandlerIndex(index))
      {
        PrintError($"Cannot switch handler: invalid handler index {index}.");
        return;
      }
      bool inUse = _videoPlayerHandlers[index] == Handler;
      if (_replacing || (inUse && !_handlerFromTrack)) return;

      TakeOwnership();
      if (!inUse)
      {
        _replacing = true;
        Stop();
        _replacing = false;
      }
      SetHandlerFromTrack(false);
      if (!inUse)
      {
        SwitchToHandlerIndex(index);
        return;
      }
      Share();
      NotifyPlayerHandlerChanged();
    }

    // The applied copy follows every change made here, so OnDeserialization
    // notices only one that came over the network.
    private void SetHandlerFromTrack(bool value)
    {
      _handlerFromTrack = value;
      _appliedHandlerFromTrack = value;
    }

    private bool IsValidHandlerIndex(int index)
    {
      return index >= 0 && index < _videoPlayerHandlers.Length && Utilities.IsValid(_videoPlayerHandlers[index]);
    }

    private bool SwitchToHandlerIndex(int index)
    {
      if (!IsValidHandlerIndex(index))
      {
        PrintError($"Cannot switch handler: invalid handler index {index}.");
        return false;
      }

      var next = _videoPlayerHandlers[index];
      _handlerIndex = index;
      if (next == _handler) return true;

      ActiveHandler.Stop();
      SetHandler(next);
      return true;
    }

    private int FindHandlerIndexByType(VideoPlayerType playerType)
    {
      int len = _videoPlayerHandlers.Length;
      for (int i = 0; i < len; i++)
      {
        var handler = _videoPlayerHandlers[i];
        if (Utilities.IsValid(handler) && handler.Type == playerType) return i;
      }
      return -1;
    }

    public int FindHandlerIndexForUrl(VRCUrl url)
    {
      return FindHandlerIndexForTrack(TrackUtils.NewTrack(0, string.Empty, url));
    }

    public int FindHandlerIndexForTrack(object[] track)
    {
      int len = _videoPlayerHandlers.Length;
      for (int i = 0; i < len; i++)
      {
        var handler = _videoPlayerHandlers[i];
        if (Utilities.IsValid(handler) && handler.IsValidTrack(track)) return i;
      }
      return -1;
    }

    private int ResolveHandlerIndexForTrack(object[] track)
    {
      int declared = FindHandlerIndexByType(TrackUtils.GetPlayerType(track));
      if (declared >= 0 && _videoPlayerHandlers[declared].IsValidTrack(track)) return declared;
      if (_allowAutoSwitchHandler) return FindHandlerIndexForTrack(track);
      return -1;
    }

    public void Play()
    {
      if (!CanControl || IsPlaying) return;
      TakeOwnership();
      if (SharesPlayback && BeginsOnceMoved) ResetSyncedVideoTime();
      ShareVideoPlace();
      // Paused while the start was waited for: it is waited for again.
      bool started = !SharesPlayback || HasSyncedVideoTime || IsPicture;
      if (started) _syncedState = (byte)PlayerState.Playing;
      else _syncedState = (byte)PlayerState.Starting;
      if (started && !ActiveHandler.AtEnd) ActiveHandler.Play();
      else
      {
        // In a section that repeats, it goes on from where that is by now.
        if (RepeatsSection && started) PlaceVideo(0f);
        // Paused while its video had ended here already: that has no end to
        // come, and tells nothing of the play, as of a live stream that goes
        // on for the others.
        else if (started) SettleEnd(false);
        else ApplySyncedState();
        NotifyTrackSynced();
      }
      Share();
    }

    // Pauses for everyone also when this player's own video failed or is still
    // loading: slide mode, which pauses, can be switched on then as well.
    public void Pause()
    {
      if ((IsStarting && !CanControl) || SyncedState == PlayerState.Idle || (SyncedState == PlayerState.Paused && !IsPlaying)) return;
      bool wasPlaying = IsPlaying;
      TakeOwnership();
      if (SharesPlayback && StartsFromElsewhere) ShareVideoTime(PickInSection(0f));
      ShareVideoPlace();
      _syncedState = (byte)PlayerState.Paused;
      if (_moveHeld) RememberPlace(_movedTo);
      Share();
      ActiveHandler.Pause();
      // Everyone pauses at the same place, this player too.
      PlacePaused();
      // Told as to those who receive it: a video that did not play here tells
      // of no pause.
      if (!wasPlaying) NotifyTrackSynced();
    }

    // Stops for everyone, also what plays for the others when this player's
    // own video failed, and calls off what waits: a track chosen, the next
    // track, a retry, or a reload, which would start the video again.
    public void Stop()
    {
      bool canStop = CanStop || _autoForward;
      _reloadRequestedAt = 0f;
      _chosenTrack = null;
      if (!canStop) return;
      TakeOwnership();
      SetPlaylistPlace(-1, -1, string.Empty);
      Share();

      // Every stop is told once. Told of one, a listener may stop as well: the
      // stop of a reload, or for a track that came in, then ends the track.
      if (_tellingStop)
      {
        _reloading = false;
        _receiving = false;
        _stopEndsShared = true;
        if (_stopReported && SyncedState != PlayerState.Idle) EndTrack();
      }
      else if (HasSomethingToStop)
      {
        StopAndReport();
      }
      else
      {
        // Nothing played any more, so there is no stop to tell.
        NotifyTrackSynced();
      }
    }

#if !COMPILER_UDONSHARP
    // Calls of 1.5.0 that are gone, here only so that a script that still has
    // one is told in Unity's console what to write instead, as are the setters
    // of Handler and Track. They are errors, and in no world: U# does not see
    // them.
    [Obsolete("Play の引数はなくなりました。Play() と書いてください。 / Play no longer takes an argument. Write Play().", true)]
    public void Play(bool force) { }
    [Obsolete("Pause の引数はなくなりました。Pause() と書いてください。 / Pause no longer takes an argument. Write Pause().", true)]
    public void Pause(bool force) { }
    [Obsolete("Stop の引数はなくなりました。Stop() と書いてください。 / Stop no longer takes an argument. Write Stop().", true)]
    public void Stop(bool force) { }
    [Obsolete("ClearPlaylistIndexes はなくなりました。この行を消してください。再生中の曲のプレイリストの中の場所は、KawaPlayer が片付けます。 / ClearPlaylistIndexes is gone. Remove this line: KawaPlayer clears the place in the playlist itself.", true)]
    public void ClearPlaylistIndexes() { }
#endif

    // A player stopped already, by an error or because a retry has yet to
    // load on it, does not report the stop. It is shared and shown all the
    // same, or everyone else would wait for a start that never comes.
    private void StopAndReport()
    {
      _reloading = false;
      _receiving = false;
      _stopReported = false;
      ActiveHandler.Stop();
      if (_stopReported) return;
      BeforeVideoStop();
      AfterVideoStopped();
    }

    // Whether reloading would do anything now: the video is shared as playing
    // or paused, and this player is not in a load that may still finish.
    public bool CanReload => SyncedState != PlayerState.Idle && !(IsLoading && Time.time - _lastLoadTime < RELOAD_WAIT_WHILE_LOADING);

    // Reloads this player's video, and only this player's: it also brings
    // back a video that stopped on an error or is stuck loading, which it did
    // nothing for before (issue #232), and nothing is sent.
    public void Reload()
    {
      if (!CanReload) return;
      RequestReload();
    }

    // The reload a change of speed or of the maximum resolution needs on
    // AVPro. A load going on is not restarted: the video is reloaded once it
    // is ready, so the change is not lost.
    public void ReloadForSettings()
    {
      if (Stopped) return;
      if (IsLoading)
      {
        _reloadAfterLoad = true;
        return;
      }
      RequestReload();
    }

    // Asks the player in use for a load. It may begin only later, so what
    // changes only then is in BeforeVideoLoad.
    private void LoadOnPlayer(object[] track)
    {
      _startRequested = false;
      _lastLoadTime = Time.time;
      _retryAt = 0f;
      float from = ActiveHandler.LoadsFrom;
      int len = _videoPlayerHandlers.Length;
      for (int i = 0; i < len; i++)
      {
        var handler = _videoPlayerHandlers[i];
        if (Utilities.IsValid(handler)) from = Mathf.Max(from, handler.LoadsFrom);
      }
      ActiveHandler.LoadsFrom = from;
      ActiveHandler.LoadTrack(track);
    }

    // Asks for a reload. It runs once this Controller's last load is 5.1 s
    // old, as VRChat turns away a second load within 5 s, and requests made
    // while it waits make one reload, of the track there is when it runs.
    private void RequestReload()
    {
      _reloadRequestedAt = Time.time;
      RunRequestedReload();
    }

    public void _RunPendingReload()
    {
      _reloadPending = false;
      RunRequestedReload();
    }

    // A load begun after the last request -- a retry after an error, due at
    // the same 5.1 s, or a new track -- already does what the reload would,
    // so the request is dropped. A request made after that load still runs,
    // 5.1 s after it: the wait is worked out again whenever it ends, as a
    // load may have begun meanwhile.
    private void RunRequestedReload()
    {
      if (_replacing || _noticesUnderWay > 0 || _lastLoadTime >= _reloadRequestedAt || SyncedState == PlayerState.Idle) return;
      float wait = _lastLoadTime + SAFETY_RETRY_INTERVAL - Time.time;
      if (wait > 0)
      {
        if (!_reloadPending)
        {
          _reloadPending = true;
          SendCustomEventDelayedSeconds(nameof(_RunPendingReload), wait);
        }
        return;
      }
      ReloadNow();
    }

    // Reloads this player's video on the track's own player. A reload never
    // changes what is shared.
    private void ReloadNow()
    {
      _errorRetryCount = 0;
      var track = TrackToLoadAgain;
      if (string.IsNullOrEmpty(TrackUtils.GetUrl(track).Get())) return;

      // Marked as a reload before anything stops: the fallback player reports
      // a stop, which otherwise reads as the owner stopping the video,
      // clearing the track and the shared time.
      _reloading = true;
      _replacing = true;
      SetUseFallback(false);
      LoadTrackLocal(track, true);
    }

    // Each setting that everyone shares has two ways in. The public one is the
    // operation: it takes the owner's place, and sends. The Synced one is what
    // follows from the value on every client, and also runs when the value
    // comes in, so it must take nothing.
    public bool Loop
    {
      get => _loop;
      set
      {
        if (_loop == value) return;
        TakeOwnership();
        SyncedLoop = value;
        Share();
      }
    }

    private bool SyncedLoop
    {
      get => _loop;
      set
      {
        _loop = value;
        int handlerLen = _videoPlayerHandlers.Length;
        for (int i = 0; i < handlerLen; i++)
        {
          var handler = _videoPlayerHandlers[i];
          if (Utilities.IsValid(handler)) handler.Loop = _loop;
        }

        int listenerLen = _listeners.Length;
        for (int i = 0; i < listenerLen; i++)
        {
          var listener = _listeners[i];
          if (Utilities.IsValid(listener)) listener.AfterLoopChanged(value);
        }
        PrintLog($"Loop changed to {_loop}.");
      }
    }

    public float Speed
    {
      get => _speed;
      set
      {
        // Not while the start is waited for: on AVPro it reloads the video.
        if (_speed == value || (IsStarting && !CanControl)) return;
        TakeOwnership();
        ShareVideoPlace();
        SyncedSpeed = value;
        Share();
      }
    }

    private float SyncedSpeed
    {
      get => _speed;
      set
      {
        // Its end comes sooner, or later, than was worked out as it moved.
        _endDue = Time.time + (_endDue - Time.time) * Mathf.Max(_speed, 0.01f) / Mathf.Max(value, 0.01f);
        _speed = value;
        UpdateSpeed();
        CheckRepeat();
        int len = _listeners.Length;
        for (int i = 0; i < len; i++)
        {
          var listener = _listeners[i];
          if (Utilities.IsValid(listener)) listener.AfterSpeedChanged(value);
        }
        PrintLog($"Speed changed to {_speed:F2}x.");
      }
    }

    public void UpdateSpeed()
    {
      int len = _videoPlayerHandlers.Length;
      for (int i = 0; i < len; i++)
      {
        var handler = _videoPlayerHandlers[i];
        if (Utilities.IsValid(handler)) handler.Speed = _speed;
      }
      if (!Stopped && ActiveHandler.Type == VideoPlayerType.AVProVideoPlayer)
        SendCustomEventDelayedFrames(nameof(ReloadForSettings), 0);
      UpdateAudioPitch();
    }

    public ulong Repeat
    {
      get => _repeat;
      set => ChangeSection(FitSection(value), true);
    }

    // placed: whether this player's video is in its place already, and is to
    // follow. One that has just got ready is placed after this.
    private void ChangeSection(ulong section, bool placed)
    {
      if (_repeat == section) return;
      TakeOwnership();
      // The rounds made so far go into the shared place, as they are worked
      // out from the section, which changes here. Before the first one there
      // is nothing to share, which would have everyone's video seek.
      if (RepeatsSection && RoundsBefore(SharedVideoPlace()) != 0f) ShareVideoPlace();
      // The place is settled before anyone is told: a listener may pause.
      _repeat = section;
      if (SharesPlayback && HasSyncedVideoTime && RepeatsSection && !IsInSection(SharedVideoPlace()))
      {
        ShareVideoTime(SectionStart);
        if (placed) FollowSharedTime();
      }
      else if (placed) FollowSection();
      // Whoever heard of that move may have chosen another track or section,
      // which all are told of by now. The shared place may have changed even
      // then, as when the section is the one before again, and is sent.
      if (_repeat != _toldRepeat) TellRepeat();
      Share();
      // One that is still at its end, without a shared place or with a delay
      // that puts it there, is at the track's now.
      if (SyncedState == PlayerState.Playing) SettleEnd(false);
    }

    // Once this player's video is in its place. A listener may choose another
    // track or section, which all are told of: the rest hear nothing of this one.
    private void TellRepeat()
    {
      ulong repeat = _repeat;
      _toldRepeat = repeat;
      CheckRepeat();
      int stops = _stopsTold;
      int len = _listeners.Length;
      for (int i = 0; i < len && _repeat == repeat && stops == _stopsTold; i++)
      {
        var listener = _listeners[i];
        if (Utilities.IsValid(listener)) listener.AfterRepeatChanged(repeat);
      }

      if (RepeatUtils.IsOn(repeat)) PrintLog($"Repeat on, start: {RepeatUtils.GetStartTime(repeat)}, end: {RepeatUtils.GetEndTime(repeat)}.");
    }

    // Looks at the section anew, where a move, a speed or another section
    // changes when its end comes. One look is due at a time: an event sent for
    // another time finds that it is not.
    public void CheckRepeat()
    {
      if (!RepeatUtils.IsOn(_repeat) || _sectionCheckAt == Time.time) return;
      _sectionCheckAt = Time.time;
      SendCustomEventDelayedFrames(nameof(_CheckRepeat), 0);
    }

    private float TimeToSectionEnd(float place) => (SectionEnd - place) / Mathf.Max(_speed, 0.1f) + 0.01f;

    // Each player's video goes back to the section's start by the shared time,
    // which everyone has, with nothing sent (issue #398). The video player's
    // answer is not asked: until a seek is done, it may give the place before.
    // The next look is no later than the section's end.
    public void _CheckRepeat()
    {
      if (_sectionCheckAt == 0f || Time.time < _sectionCheckAt - DELAYED_EVENT_MARGIN) return;
      if (!RepeatsSection || Stopped)
      {
        _sectionCheckAt = 0f;
        return;
      }

      float wait = SECTION_CHECK_INTERVAL;
      if (SyncedState == PlayerState.Playing && !IsLoading)
      {
        if (HasSharedVideoTime)
        {
          // One that has just got ready is not placed twice in a row, and one
          // that waits (PlaceVideo) is placed in the round of then.
          if (!PlaceBooked && BelongsElsewhere) FollowSharedTime();
          wait = Mathf.Min(wait, TimeToSectionEnd(OwnVideoPlace()));
        }
        else if (_isLocal)
        {
          // Looked at often, as a seek may put the video anywhere once it is
          // done. Until then the place before may be given: one put within the
          // section has some time before it is taken to be outside. An end that
          // was told came after the move.
          float place = VideoTime;
          bool atEnd = ActiveHandler.AtEnd;
          if (!atEnd && IsInSection(place)) wait = TimeToSectionEnd(place);
          else if (atEnd || !IsInSection(_movedTo) || Time.time - _lastMoveTime >= Mathf.Min(SECTION_CHECK_INTERVAL, TimeToSectionEnd(_movedTo))) SeekLocal(SectionStart);
          wait = Mathf.Min(wait, LOCAL_SECTION_CHECK_INTERVAL);
        }
      }
      // A seek that was under way as the section was turned on may have taken
      // it out of there (FollowSection), or it may have looped by itself just
      // before the pause, or gone past the section's end. No seek is waited for
      // where none is under way (_movedTo), and the start is not sought twice
      // for a video that came out a little before it.
      else if (_isLocal && SyncedState == PlayerState.Paused && !IsLoading
        && (_movedTo < 0f || Time.time - _lastMoveTime >= AFTER_MOVE_WAIT) && !IsInSection(VideoTime)
        && (_movedTo != SectionStart || VideoTime > SectionStart)) SeekLocal(SectionStart);

      _sectionCheckAt = Time.time + wait;
      SendCustomEventDelayedSeconds(nameof(_CheckRepeat), wait);
    }

    public void SetTime(float time)
    {
      if (!CanControl || IsLive || IsPicture || Time.frameCount == _lastSetTimeFrame) return;
      _lastSetTimeFrame = Time.frameCount;

      TakeOwnership();
      time = PickInSection(time);
      if (SharesPlayback)
      {
        if (IsStarting)
        {
          _syncedState = (byte)PlayerState.Playing;
          ApplySyncedState();
        }
        // Chosen on this player's screen, whose delay the others do not have.
        ShareVideoTime(InSection(time - _localDelay));
        // Among its last milliseconds, the next round may have begun by now.
        if (RepeatsSection) time = OwnVideoPlace();
        RememberPlace(time);
        _beforeBeginning = false;
        RequestSerialization();
      }
      PrintLog($"{ActiveHandler.Type.GetString()}: Set video time: {time}.");
      MoveVideo(time);
    }

    // Places this player's video by the shared time, without sharing a time:
    // following the shared time is not a seek by the owner. Going through
    // SetTime made the owner send everyone the time they already had, each
    // time its own video drifted or reloaded (issue #235). The one seek a frame
    // is for shared ones: a script may pause and then seek, or seek and then
    // change the delay.
    private void SeekLocal(float time)
    {
      if (IsLive) return;

      PrintLog($"{ActiveHandler.Type.GetString()}: Follow the shared time: {time}.");
      MoveVideo(time);
    }

    public object[] Track
    {
      get
      {
        if (!Utilities.IsValid(_track))
        {
          _track = TrackUtils.CreateEmptyTrack();
        }
        return _track;
      }
#if !COMPILER_UDONSHARP
      [Obsolete("Track への代入はなくなりました。曲を流すには PlayTrack(track) を呼んでください。 / Track can no longer be assigned. Call PlayTrack(track) to play a track.", true)]
      set { }
#endif
    }

    private void NotifyTrackUpdated()
    {
      int len = _listeners.Length;
      for (int i = 0; i < len; i++)
      {
        var listener = _listeners[i];
        if (Utilities.IsValid(listener)) listener.AfterTrackUpdated();
      }
    }

    public void PlayTrack(object[] track) => ChooseTrack(track, -1, -1, string.Empty, false);

    // Every track that is played comes through here, with its place in a
    // playlist, or -1 when it has none. U# keeps one set of arguments for each
    // method, and a listener may choose a track in the middle of this: what was
    // chosen is kept apart from them.
    private void ChooseTrack(object[] track, int playlistIndex, int trackIndex, string playlistKey, bool fromQueue)
    {
      if (_replacing || !Utilities.IsValid(track)) return;

      // The caller may go on to use its array for something else.
      _chosenTrack = TrackUtils.Copy(track);
      _chosenQueueTrack = fromQueue ? track : null;
      _chosenPlaylistIndex = playlistIndex;
      _chosenTrackIndex = trackIndex;
      _chosenPlaylistKey = playlistKey;
      if (_noticesUnderWay == 0) PlayChosenTrack();
    }

    // What is shared is settled before the load, whose listeners may stop or
    // choose another track: theirs is the newer choice, and nothing is written
    // over it.
    private void PlayChosenTrack()
    {
      if (!Utilities.IsValid(_chosenTrack)) return;
      var track = _chosenTrack;
      _chosenTrack = null;
      _replacing = true;
      if (Utilities.IsValid(_chosenQueueTrack)) _queue.RemoveTrack(Array.IndexOf(_queue.Tracks, _chosenQueueTrack));

      int index = ResolveHandlerIndexForTrack(track);
      if (index < 0)
      {
        _replacing = false;
        PrintError($"Track is not playable: url={TrackUtils.GetUrl(track).Get()}, extension={TrackUtils.GetExtensionString(track)}.");
        return;
      }

      TakeOwnership();
      // Between two tracks there is nothing left to stop: the end of the last
      // one has been told.
      _autoForward = false;
      // The track that everyone had ends here and goes into the history, also
      // when this player's own video of it had failed.
      Stop();

      SetPlaylistPlace(_chosenPlaylistIndex, _chosenTrackIndex, _chosenPlaylistKey);
      // Only a switch counts: a track on the player chosen leaves it chosen.
      if (_videoPlayerHandlers[index] != Handler) SetHandlerFromTrack(true);
      SwitchToHandlerIndex(index);

      // Images, loaded with LoadUrl, have no OnVideoStart event to wait for,
      // and a local player has nobody who waits.
      // Not a conditional expression: U# leaves the value of one an int, which
      // the byte field cannot hold, and the Controller stops.
      if (_isLocal || Handler.Type == VideoPlayerType.ImageViewer)
        _syncedState = (byte)PlayerState.Playing;
      else
        _syncedState = (byte)PlayerState.Starting;
      if (!_isLocal)
      {
        _trackVersion = NextTrackVersion();
        ResetSyncedVideoTime();
        ShareTrack(track);
        RequestSerialization();
      }
      LoadTrackLocal(track, false);
    }

    private void LoadTrackLocal(object[] track, bool isReload)
    {
      if (!isReload) ForgetPlaceChosen();
      _reloading = isReload;
      _replacing = true;
      if (!Stopped) ActiveHandler.Stop();
      if (!isReload)
      {
        SetUseFallback(false);
        _errorRetryCount = 0;
        _selection++;
      }
      _reloading = false;
      _receiving = false;
      _replacing = false;
      // A listener told of the stop that a reload makes stopped for everyone.
      if (SyncedState == PlayerState.Idle) return;

      bool trackUpdated = !isReload || string.IsNullOrEmpty(TrackUtils.GetUrl(Track).Get());
      if (trackUpdated) _track = track;
      _loadUntold = true;
      LoadOnPlayer(track);
      PrintLog($"Load url: {TrackUtils.GetUrl(track)}.");

      if (trackUpdated) NotifyTrackUpdated();
      if (!_loadUntold) return;
      _loadUntold = false;
      int stops = _stopsTold;
      int len = _listeners.Length;
      for (int i = 0; i < len && stops == _stopsTold; i++)
      {
        var listener = _listeners[i];
        if (Utilities.IsValid(listener)) listener.AfterTrackLoaded();
      }
    }
  }
}
