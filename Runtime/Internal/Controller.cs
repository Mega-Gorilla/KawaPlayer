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
    [SerializeField, UdonSynced, FieldChangeCallback(nameof(Loop))] private bool _loop;
    [UdonSynced, FieldChangeCallback(nameof(Speed))] private float _speed = 1f;
    [UdonSynced, FieldChangeCallback(nameof(Repeat))] private ulong _repeat;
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
    private bool _stopReported;
    private bool _reloading;
    private int _lastSetTimeFrame = 0;
    private float _lastLoadTime = 0f;
    private bool _checkRepeatRunning = false;
    private string _uiLanguage = string.Empty;

    public const float SAFETY_RETRY_INTERVAL = 5.1f;
    // A delayed event may come a little before the time it was asked for.
    public const float RETRY_TIME_MARGIN = 0.05f;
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

    public string Version => _version;
    public string TimeFormat => _timeFormat;
    public bool IsLocal => _isLocal;
    public PlayerState SyncedState => (PlayerState)_syncedState;
    public bool IsStarting => SyncedState == PlayerState.Starting;
    private bool RetryWaiting => _retryAt > 0f;
    public bool IsLoading => ActiveHandler.IsLoading;
    // Whether there is a video here to play, pause or seek. One still loading
    // has no place of its own yet: sharing it sent everyone to the start.
    public bool CanControl => !IsStarting && !IsLoading && !Stopped;
    // Nothing plays here, and nothing is about to: no owner's start, nor a
    // retry after an error, is waited for.
    public bool IsIdle => Stopped && !IsStarting && !RetryWaiting;
    // Whether something may start by itself. What this player has stopped,
    // or cannot load, may be playing for everyone else.
    public bool CanAutoStart => _isLocal ? IsIdle : SyncedState == PlayerState.Idle;
    public bool Paused => ActiveHandler.IsPaused;
    public bool Stopped => ActiveHandler.IsStopped;
    public bool IsPlaying => ActiveHandler.IsPlaying;
    public bool IsError => ActiveHandler.IsError;
    public float Duration => ActiveHandler.Duration;
    public float VideoTime => ActiveHandler.Time;
    public bool IsLive => float.IsInfinity(Duration) || float.IsNaN(Duration);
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
      set
      {
        SetUseFallback(false);
        _handler = value;
        _handlerIndex = Array.IndexOf(_videoPlayerHandlers, value);
        if (Networking.IsOwner(gameObject) && !_isLocal) RequestSerialization();
        NotifyPlayerHandlerChanged();
        PrintLog($"Player handler changed to {_handler.Type.GetString()}.");
      }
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

    // Both choose the player rather than switch to it for a track: it stays
    // for the URLs entered next, even when a track had switched to it
    // already.
    public void SetPlayerType(VideoPlayerType playerType)
    {
      if (Utilities.IsValid(Handler) && Handler.Type == playerType)
      {
        KeepHandler();
        return;
      }
      Stop();
      SwitchToChosenHandler(FindHandlerIndexByType(playerType));
    }

    public void SetPlayerHandler(int index)
    {
      if (index >= 0 && index < _videoPlayerHandlers.Length && _videoPlayerHandlers[index] == Handler)
      {
        KeepHandler();
        return;
      }
      Stop();
      SwitchToChosenHandler(index);
    }

    private void KeepHandler()
    {
      if (!_handlerFromTrack) return;
      SetHandlerFromTrack(false);
      if (Networking.IsOwner(gameObject) && !_isLocal) RequestSerialization();
      NotifyPlayerHandlerChanged();
    }

    // Cleared before switching, so the listeners told of the switch see it.
    private void SwitchToChosenHandler(int index)
    {
      if (IsValidHandlerIndex(index)) SetHandlerFromTrack(false);
      SwitchToHandlerIndex(index);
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

      StopLocal();
      Handler = next;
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

    public void Play(bool force = false)
    {
      if (IsStarting || IsLoading || ((Stopped || IsPlaying) && !force)) return;
      _syncedState = (byte)PlayerState.Playing;
      ActiveHandler.Play();
    }

    public void Pause(bool force = false)
    {
      if (IsStarting || IsLoading || ((Stopped || Paused) && !force)) return;
      _syncedState = (byte)PlayerState.Paused;
      ActiveHandler.Pause();
    }

    public void Stop(bool force = false)
    {
      _autoForward = false;
      _reloading = false;
      bool share = _isLocal || Networking.IsOwner(gameObject);
      if (Stopped && !IsError && !RetryWaiting && (!share || SyncedState == PlayerState.Idle) && !force) return;
      // A player who stops without taking the owner's place stops only what
      // plays here. What is shared stays as it came, or it would go out as
      // stopped when they later take that place for something else.
      if (share || !HasSharedTrack)
      {
        _syncedState = (byte)PlayerState.Idle;
        ClearPlaylistIndexes();
      }
      StopAndReport();
    }

    // A player stopped already, by an error or because a retry has yet to
    // load on it, does not report the stop. It is shared and shown all the
    // same, or everyone else would wait for a start that never comes.
    private void StopAndReport()
    {
      _reloading = false;
      _stopReported = false;
      StopLocal();
      if (!_stopReported) AfterVideoStopped();
    }

    private void StopLocal()
    {
      _autoForward = false;
      _startRequested = false;
      ActiveHandler.Stop();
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

    // Called before each load is asked for. The handler may answer it with a
    // load under way already, so what a new load alone changes is in
    // BeforeVideoLoad.
    private void MarkLoadStarted()
    {
      _startRequested = false;
      _lastLoadTime = Time.time;
      _retryAt = 0f;
    }

    // Asks for a reload. It runs once this Controller's last load is 5.1 s
    // old, as VRChat turns away a second load within 5 s, and requests made
    // while it waits make one reload, of whatever is shared when it runs.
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
      if (_lastLoadTime >= _reloadRequestedAt || SyncedState == PlayerState.Idle) return;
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

    // Reloads the track that is shared, on the player it is shared for,
    // whatever this player had here. A local player reloads its own. A reload
    // never changes what is shared.
    private void ReloadNow()
    {
      _errorRetryCount = 0;

      if (!_isLocal && !HasSharedTrack) return;
      int handlerIndex = _isLocal ? Array.IndexOf(_videoPlayerHandlers, Handler) : SyncedHandlerIndex();
      if (!_isLocal && !IsSharedTrackHere) Track = BuildSyncedTrack(handlerIndex);
      object[] track = Track;
      if (string.IsNullOrEmpty(TrackUtils.GetUrl(track).Get())) return;

      // Marked as a reload before anything stops: the fallback player, or the
      // one switched from, reports a stop, which otherwise reads as the owner
      // stopping the video, clearing the track and the shared time.
      _reloading = true;
      SetUseFallback(false);
      if (IsValidHandlerIndex(handlerIndex) && _videoPlayerHandlers[handlerIndex] != Handler) SwitchToHandlerIndex(handlerIndex);
      LoadTrackLocal(track, true);
    }

    public bool Loop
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

        if (Networking.IsOwner(gameObject) && !_isLocal) RequestSerialization();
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
        bool share = Networking.IsOwner(gameObject) && !_isLocal;
        if (share) CloseSyncedVideoTime();
        _speed = value;
        UpdateSpeed();
        if (share) RequestSerialization();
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
      set
      {
        _repeat = value;
        CheckRepeat();
        if (Networking.IsOwner(gameObject) && !_isLocal) RequestSerialization();
        int len = _listeners.Length;
        for (int i = 0; i < len; i++)
        {
          var listener = _listeners[i];
          if (Utilities.IsValid(listener)) listener.AfterRepeatChanged(value);
        }

        if (RepeatUtils.IsOn(_repeat)) PrintLog($"Repeat on, start: {RepeatUtils.GetStartTime(_repeat)}, end: {RepeatUtils.GetEndTime(_repeat)}.");
      }
    }

    public void CheckRepeat()
    {
      if (_checkRepeatRunning) return;
      _checkRepeatRunning = true;
      SendCustomEventDelayedFrames(nameof(_CheckRepeat), 0);
    }

    public void _CheckRepeat()
    {
      if (!RepeatUtils.IsOn(_repeat) || IsLive || Stopped)
      {
        _checkRepeatRunning = false;
        return;
      }

      if (IsPlaying)
      {
        var start = RepeatUtils.GetStartTime(_repeat);
        var end = RepeatUtils.GetEndTime(_repeat);
        if (ActiveHandler.Time > end || ActiveHandler.Time < start) SetTime(start);
      }

      SendCustomEventDelayedSeconds(nameof(_CheckRepeat), 0.5f);
    }

    public void SetTime(float time)
    {
      if (!CanControl || IsLive || Time.frameCount == _lastSetTimeFrame) return;
      _lastSetTimeFrame = Time.frameCount;

      ActiveHandler.Time = time;
      if (Networking.IsOwner(gameObject) && !_isLocal)
      {
        UpdateSyncedVideoTime(time);
        RequestSerialization();
      }

      NotifyTimeChanged(time);
      PrintLog($"{ActiveHandler.Type.GetString()}: Set video time: {time}.");
    }

    // Places this player's video by the shared time, without sharing a time:
    // following the shared time is not a seek by the owner. Going through
    // SetTime made the owner send everyone the time they already had, each
    // time its own video drifted or reloaded (issue #235).
    private void SeekLocal(float time)
    {
      if (IsLive || Time.frameCount == _lastSetTimeFrame) return;
      _lastSetTimeFrame = Time.frameCount;

      ActiveHandler.Time = time;
      NotifyTimeChanged(time);
      PrintLog($"{ActiveHandler.Type.GetString()}: Follow the shared time: {time}.");
    }

    private void NotifyTimeChanged(float time)
    {
      int len = _listeners.Length;
      for (int i = 0; i < len; i++)
      {
        var listener = _listeners[i];
        if (Utilities.IsValid(listener)) listener.AfterTimeChanged(time);
      }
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
      set
      {
        _track = value;
        int len = _listeners.Length;
        for (int i = 0; i < len; i++)
        {
          var listener = _listeners[i];
          if (Utilities.IsValid(listener)) listener.AfterTrackUpdated();
        }
      }
    }

    public void PlayTrack(object[] track)
    {
      if (!Utilities.IsValid(track)) return;

      if (ResolveHandlerIndexForTrack(track) < 0)
      {
        PrintError($"Track is not playable: url={TrackUtils.GetUrl(track).Get()}, extension={TrackUtils.GetExtensionString(track)}.");
        return;
      }

      if (IsPlaying && (Networking.IsOwner(gameObject) || _isLocal))
      {
        Stop();
      }

      ClearPlaylistIndexes();

      ResolveAndLoadTrack(track);
    }

    private void ResolveAndLoadTrack(object[] track)
    {
      _reloading = false;

      int index = ResolveHandlerIndexForTrack(track);
      if (index >= 0)
      {
        // Only a switch counts: a track on the player chosen leaves it chosen.
        if (_videoPlayerHandlers[index] != Handler) SetHandlerFromTrack(true);
        SwitchToHandlerIndex(index);
      }

      // Only synced video has an owner start to wait for: a track that a
      // non-owner plays without taking ownership is its own, and images
      // loaded with LoadUrl have no OnVideoStart event.
      bool share = !_isLocal && Networking.IsOwner(gameObject);
      // Not a conditional expression: U# leaves the value of one an int, which
      // the byte field cannot hold, and the Controller stops.
      if (share && Handler.Type != VideoPlayerType.ImageViewer)
        _syncedState = (byte)PlayerState.Starting;
      else
        _syncedState = (byte)PlayerState.Playing;
      if (share)
      {
        _trackVersion = NextTrackVersion();
        ResetSyncedVideoTime();
      }
      LoadTrackLocal(track, false);
      // Not before: loading stops what played, which shares the stop.
      if (share)
      {
        ShareTrack(Track);
        RequestSerialization();
      }
    }

    private void LoadTrackLocal(object[] track, bool isReload)
    {
      _reloading = isReload;
      StopLocal();

      if (!isReload)
      {
        SetUseFallback(false);
        _errorRetryCount = 0;
        Track = track;
      }
      MarkLoadStarted();
      ActiveHandler.LoadTrack(track);

      int len = _listeners.Length;
      for (int i = 0; i < len; i++)
      {
        var listener = _listeners[i];
        if (Utilities.IsValid(listener)) listener.AfterTrackLoaded();
      }
      PrintLog($"Load url: {TrackUtils.GetUrl(track)}.");
    }
  }
}
