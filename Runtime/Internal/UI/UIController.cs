using System;
using UdonSharp;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using VRC.SDK3.Components;
using VRC.SDK3.Components.Video;
using VRC.SDK3.Video.Components.Base;
using VRC.SDKBase;

namespace Yamadev.YamaStream.UI
{
  [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
  public partial class UIController : YamaPlayerListener
  {
    #region Serialized Fields

    [Header("Core")]
    [SerializeField] private Controller _controller;
    // KawaPlayer's primary colour (issue #161); the build sets it from the UI's AppearanceSettings.
    [SerializeField, HideInInspector] private Color _primaryColor = new Color(0x4F / 255f, 0xC3 / 255f, 0xF7 / 255f, 1f);

    [Header("Appearance - Idle Screen")]
    [SerializeField] private Image _idleScreenImage;
    [SerializeField] private Sprite _idleScreenSprite;
    // The default idle image is only its background; the logo and the name
    // are drawn over it (_idleScreenLogo), from the logo the tablet's back
    // also uses, so the picture costs kilobytes instead of megabytes (issue
    // #189). An image the world creator chose is shown alone.
    [SerializeField] private Sprite _defaultIdleScreenSprite;
    [SerializeField] private GameObject _idleScreenLogo;

    [Header("Animator")]
    [SerializeField] private Animator _userUIAnimator;
    [SerializeField] private Animator _systemUIAnimator;
    // The press over the whole screen that shows and hides its controls.
    [SerializeField, RegisterEvent(nameof(Toggle.onValueChanged), nameof(ToggleUI))] private Toggle _uiToggle;
    // The controls hide this many seconds after the screen was last used,
    // whether a video plays or not; 0 leaves them up (#340). Set in the
    // KawaPlayer inspector.
    [SerializeField] private float _controlsHideSeconds = 10f;

    [Header("Modal Dialog")]
    [SerializeField] private Modal _modalDialog;
    [SerializeField] private ToggleGroup _modalPlayerSelectorGroup;
    [SerializeField] private Toggle _modalAVProPlayerToggle;
    [SerializeField] private Toggle _modalImageViewerToggle;

    [Header("URL Interceptor")]
    // Wired at build time by PlaylistLoaderBuildProcess when the module is
    // present; see the contract in PlayUrlField.
    [SerializeField] private UdonSharpBehaviour _urlInterceptor;
    // Line shown under the player's name in the (otherwise empty) title card
    // while nothing is loaded: what the URL input accepts. Its key is
    // supplied by an interceptor module's build process (issue #84); empty
    // means the name shows on its own.
    [SerializeField] private Text _urlHintText;
    [SerializeField, HideInInspector] private string _urlHintKey;

    [Header("Track Info Display (Top Bar)")]
    [SerializeField] private Text _trackTitleText;
    [SerializeField] private Text _trackUrlText;
    // Shown beside the player's name and version, which take the title's
    // place while nothing is loaded. A UI without it (the Controller Bar)
    // leaves its title empty then (issue #258).
    [SerializeField] private GameObject _trackInfoLogo;

    [Header("Playback Control Buttons (Left Side)")]
    [SerializeField, RegisterEvent(nameof(VRCUrlInputField.onEndEdit), nameof(PlayUrl))] private VRCUrlInputField _urlInputField;
    [SerializeField, RegisterEvent(nameof(Button.onClick), nameof(Loop))] private Button _loopOnButton;
    [SerializeField, RegisterEvent(nameof(Button.onClick), nameof(LoopOff))] private Button _loopOffButton;
    [SerializeField, RegisterEvent(nameof(Button.onClick), nameof(SetShuffle))] private Button _shufflePlayButton;
    [SerializeField, RegisterEvent(nameof(Button.onClick), nameof(SetShuffleOff))] private Button _shufflePlayOffButton;
    [SerializeField, RegisterEvent(nameof(Button.onClick), nameof(Reload))] private Button _reloadButton;
    [SerializeField, RegisterEvent(nameof(Button.onClick), nameof(LockUI))] private Button _lockButton;

    [Header("Progress Display (Bottom Bar)")]
    [SerializeField, RegisterEvent(nameof(Button.onClick), nameof(Backward))] private Button _backwardButton;
    [SerializeField, RegisterEvent(nameof(Button.onClick), nameof(Play))] private Button _playButton;
    [SerializeField, RegisterEvent(nameof(Button.onClick), nameof(Pause))] private Button _pauseButton;
    [SerializeField, RegisterEvent(nameof(Button.onClick), nameof(Stop))] private Button _stopButton;
    [SerializeField, RegisterEvent(nameof(Button.onClick), nameof(Forward))] private Button _forwardButton;
    [SerializeField, RegisterEvent(nameof(Button.onClick), nameof(Mute))] private Button _muteButton;
    [SerializeField, RegisterEvent(nameof(Button.onClick), nameof(Unmute))] private Button _unmuteButton;
    [SerializeField, RegisterEvent(nameof(Slider.onValueChanged), nameof(SetVolume))] private Slider _volumeSlider;
    [SerializeField] private SliderHelper _volumeSliderHelper;
    [SerializeField, RegisterEvent(nameof(Button.onClick), nameof(SetVolumeByHelper))] private Button _volumeTooltipButton;
    [SerializeField] private Text _volumeTooltipText;
    // The volume panel above the bar's volume button (issue #258) shows the
    // volume as a percentage, and the button shows one of its two icons by
    // whether the sound is muted.
    [SerializeField] private Text _volumePercentText;
    [SerializeField] private GameObject _volumeIcon;
    [SerializeField] private GameObject _mutedIcon;
    [SerializeField]
    [RegisterEventTrigger(EventTriggerType.BeginDrag, nameof(BeginProgressDrag))]
    [RegisterEventTrigger(EventTriggerType.EndDrag, nameof(SetTime))]
    private Slider _progressSlider;
    [SerializeField] private Text _currentTimeText;
    [SerializeField] private Text _totalDurationText;
    [SerializeField] private SliderHelper _progressSliderHelper;
    [SerializeField, RegisterEvent(nameof(Button.onClick), nameof(SetTimeByHelper))] private Button _progressTooltipButton;
    [SerializeField] private Text _progressTooltipText;

    [Header("Settings - Playback")]
    [SerializeField, RegisterEvent(nameof(Toggle.onValueChanged), nameof(SetAVProPlayer))] private Toggle _avProPlayerToggle;
    [SerializeField, RegisterEvent(nameof(Toggle.onValueChanged), nameof(SetImageViewer))] private Toggle _imageViewerToggle;
    [SerializeField, RegisterEventTrigger(EventTriggerType.EndDrag, nameof(SetSpeed))] private Slider _speedSlider;
    [SerializeField] private Text _speedValueText;
    [SerializeField] private RangeSlider _repeatRangeSlider;
    [SerializeField, RegisterEvent(nameof(Toggle.onValueChanged), nameof(RepeatOff))] private Toggle _repeatOffToggle;
    [SerializeField, RegisterEvent(nameof(Toggle.onValueChanged), nameof(Repeat))] private Toggle _repeatOnToggle;
    [SerializeField] private Text _repeatStartTimeText;
    [SerializeField] private Text _repeatEndTimeText;
    [SerializeField, RegisterEvent(nameof(Button.onClick), nameof(Subtract100ms))] private Button _localDelaySubtract100msButton;
    [SerializeField, RegisterEvent(nameof(Button.onClick), nameof(Subtract50ms))] private Button _localDelaySubtract50msButton;
    [SerializeField, RegisterEvent(nameof(Button.onClick), nameof(Add50ms))] private Button _localDelayAdd50msButton;
    [SerializeField, RegisterEvent(nameof(Button.onClick), nameof(Add100ms))] private Button _localDelayAdd100msButton;
    [SerializeField] private Text _localDelayValueText;

    [Header("Settings - Audio/Video")]
    [SerializeField, RegisterEvent(nameof(Toggle.onValueChanged), nameof(SetMirrorFlipOn))] private Toggle _mirrorFlipOnToggle;
    [SerializeField, RegisterEvent(nameof(Toggle.onValueChanged), nameof(SetMirrorFlipOff))] private Toggle _mirrorFlipOffToggle;
    [SerializeField, RegisterEvent(nameof(Toggle.onValueChanged), nameof(SetBrightness))] private Slider _brightnessSlider;
    [SerializeField] private Text _brightnessValueText;
    [SerializeField, RegisterEvent(nameof(Toggle.onValueChanged), nameof(SetMaxResolution360))] private Toggle _maxResolution360Toggle;
    [SerializeField, RegisterEvent(nameof(Toggle.onValueChanged), nameof(SetMaxResolution480))] private Toggle _maxResolution480Toggle;
    [SerializeField, RegisterEvent(nameof(Toggle.onValueChanged), nameof(SetMaxResolution720))] private Toggle _maxResolution720Toggle;
    [SerializeField, RegisterEvent(nameof(Toggle.onValueChanged), nameof(SetMaxResolution1080))] private Toggle _maxResolution1080Toggle;
    [SerializeField, RegisterEvent(nameof(Toggle.onValueChanged), nameof(SetMaxResolution2160))] private Toggle _maxResolution2160Toggle;
    [SerializeField, RegisterEvent(nameof(Toggle.onValueChanged), nameof(SetMaxResolution4320))] private Toggle _maxResolution4320Toggle;

    [Header("Loading & Message")]
    [SerializeField] private GameObject _loadingIndicator;
    [SerializeField] private Text _statusMessageText;
    [SerializeField, RegisterEvent(nameof(InputField.onValueChanged), nameof(RestoreErrorCopyUrl))] private InputField _errorCopyField;
    [SerializeField] private Text _errorCopyLabel;
    [SerializeField] private Text _soundOnlyText;

    [Header("Version Info")]
    [SerializeField] private TextAsset _updateLogTextAsset;
    [SerializeField] private Text _versionDisplayText;
    [SerializeField] private Text _updateLogText;

    #endregion

    private UdonSharpBehaviour[] _listeners = new UdonSharpBehaviour[0];
    private bool _progressDrag;
    private bool _actionCancelled;

    // What the texts that Update keeps current last showed, so a new string is
    // made only when the second or the percent changes (issue #195). A text that
    // something else wrote over since, as the slideshow does, is written again.
    // The times count in seconds only while the controller's time format shows
    // nothing finer: a custom format with no f or F. The one-letter formats are
    // the standard ones (c, g, G, t, T), which all show fractions; those, and any
    // format with fractions, are made every frame.
    private bool _timesInWholeSeconds;
    private int _shownVolumePercent = -1;
    private string _shownVolumeText;
    private int _shownVideoSecond = -1;
    private string _shownVideoTimeText;
    private int _shownDurationSecond = -1;
    private string _shownDurationText;
    private int _shownSeekSecond = -1;
    private string _shownSeekText;

    // A module that shows its own numbers in the time and length texts and on
    // the progress slider, as the slideshow does its pages, holds them while it
    // does. UpdateProgressView then leaves them, the seek tooltip with them,
    // where before the two wrote over each other every frame (issue #195).
    private bool _progressHeld;

    // What the seek row shows of the video, read from the controller when the
    // video's state changes (ReadPlaybackState), not each frame: each read of
    // another behaviour makes garbage, and the Controller Bar shows its seek
    // row all the time (#356). The time, which changes each frame, is read
    // from the video player itself, a call out of Udon that makes none.
    private bool _playbackStopped = true;
    private bool _playbackLoading;
    private bool _waitingForStart;
    private bool _playbackLive;
    private bool _playbackImage;
    private float _playbackDuration;
    private BaseVRCVideoPlayer _videoPlayer;
    private string _timeFormat;
    private float _reloadCheckedAt;

    private void Start()
    {
      if (!_controller)
      {
        PrintError($"{GetHierarchyPath()} has no player set, so it does nothing. Choose the player in the inspector of the device it is part of.");
        return;
      }
      _controller.AddListener(this);
      // Started while a video plays (the tablet's player, first opened after
      // it began), this UI heard no start.
      RequestSoundOnlyCheck();
      _timeFormat = _controller.TimeFormat;
      _timesInWholeSeconds = _timeFormat != null && _timeFormat.Length > 1 && _timeFormat.IndexOf('f') < 0 && _timeFormat.IndexOf('F') < 0;

      InitializeTranslation();
      UpdateTranslation();
      UpdateAddPlaylistButton();
      GeneratePlaylistView();

      UpdateUI();

      GenerateVersionView();
      UpdateIdleScreenView();

      if (Utilities.IsValid(_repeatRangeSlider))
      {
        _repeatRangeSlider.SetUp(this, nameof(SetRepeatStart), nameof(SetRepeatEnd));
      }
    }

    // A press on the screen shows or hides its controls, and they show with
    // the list open where _defaultPlaylistOpen is on (#335).
    public void ToggleUI()
    {
      if (!Utilities.IsValid(_userUIAnimator)) return;
      bool showing = !IsUserUIState("ToggleUI", "UIOn");
      _userUIAnimator.SetTrigger("ToggleUI");
      if (showing)
      {
        RefreshShownControls();
        SwitchOffHiddenListPage();
        OpenListWithControls();
        TouchControls();
      }
    }

    // When the controls were last shown or the screen last used, and whether
    // a check for hiding them is waiting (#340).
    private float _controlsTouchedAt;
    private bool _controlsHideCheckWaiting;

    // The controls were shown or used: they stay up _controlsHideSeconds
    // from now. A UI without controls to hide (the Playlist Panel) has no
    // animator.
    private void TouchControls()
    {
      if (_controlsHideSeconds <= 0f || !Utilities.IsValid(_userUIAnimator)) return;
      _controlsTouchedAt = Time.time;
      if (_controlsHideCheckWaiting) return;
      _controlsHideCheckWaiting = true;
      SendCustomEventDelayedSeconds(nameof(_CheckControlsHide), _controlsHideSeconds);
    }

    // Hides the controls, as a press on the screen would, once they have gone
    // unused for _controlsHideSeconds, whether a video plays, is stopped,
    // paused or loading. While a press on the screen is held, or a dialog, a
    // page or a URL field is open, they stay, and the count starts again.
    // What ends those counts the time again too (a press let go, a URL
    // entered; a dialog and a page close with a press), so the controls stay
    // a whole period after it.
    public void _CheckControlsHide()
    {
      _controlsHideCheckWaiting = false;
      if (_controlsHideSeconds <= 0f || !Utilities.IsValid(_userUIAnimator) || !IsUserUIState("ToggleUI", "UIOn")) return;
      float left = _controlsTouchedAt + _controlsHideSeconds - Time.time;
      if (left > 0f)
      {
        _controlsHideCheckWaiting = true;
        SendCustomEventDelayedSeconds(nameof(_CheckControlsHide), left);
        return;
      }
      if (CanHideControls())
      {
        _userUIAnimator.SetTrigger("ToggleUI");
        return;
      }
      TouchControls();
    }

    // The screen was used while its controls show: a press on it let go, a
    // scroll of the list that brought other lines in, or a URL entered.
    private void TouchShownControls()
    {
      if (Utilities.IsValid(_userUIAnimator) && IsUserUIState("ToggleUI", "UIOn")) TouchControls();
    }

    // A part of the list with a field of its own to type into (the search,
    // #145) names it, so that the controls stay while it is typed into, and
    // tells when its entry ended and when its lines were scrolled, as the
    // UI's own fields and lists do.
    private VRCUrlInputField _listEntryField;

    public void SetListEntryField(VRCUrlInputField field) => _listEntryField = field;

    public void ListEntryEnded() => UrlEntryEnded();

    public void TouchList() => TouchShownControls();

    private bool CanHideControls()
    {
      if (_screenPressedRight || _screenPressedLeft || _progressDrag) return false;
      if (Utilities.IsValid(_modalDialog) && _modalDialog.gameObject.activeSelf) return false;
      if (IsUserUIState("Page", "ShowPage")) return false;
      if (Utilities.IsValid(_urlInputField) && _urlInputField.isFocused) return false;
      if (Utilities.IsValid(_addPlaylistUrlInputField) && _addPlaylistUrlInputField.isFocused) return false;
      if (Utilities.IsValid(_listEntryField) && _listEntryField.isFocused) return false;
      return true;
    }

    private void OpenListWithControls()
    {
      if (!_defaultPlaylistOpen || !Utilities.IsValid(_userUIAnimator)) return;
      // A close left waiting would shut it again at once.
      _userUIAnimator.ResetTrigger("HidePlaylist");
      if (!IsUserUIState("Playlists", "PlaylistOn")) _userUIAnimator.SetTrigger("TogglePlaylist");
    }

    // The state a layer of the controls' animator is in, or is going to.
    private bool IsUserUIState(string layer, string state)
    {
      int index = _userUIAnimator.GetLayerIndex(layer);
      if (index < 0) return false;
      var info = _userUIAnimator.IsInTransition(index) ? _userUIAnimator.GetNextAnimatorStateInfo(index) : _userUIAnimator.GetCurrentAnimatorStateInfo(index);
      return info.IsName(state);
    }

    // The UI's path in the Hierarchy, so that the log names the device it is
    // part of, not only the UI inside it ("UI"). The build names the device
    // too (DeviceLinkBuildProcess, issue #294).
    private string GetHierarchyPath()
    {
      string path = name;
      for (Transform parent = transform.parent; parent != null; parent = parent.parent) path = $"{parent.name}/{path}";
      return path;
    }

    // Only what shows is kept up to date each frame. The controls are hidden
    // most of the time a video plays, and reading the controller's state for
    // them every frame, each read a call into another behaviour, made the
    // most garbage of any Udon in a world (#356). What shows again is
    // brought up to date as it shows (RefreshShownControls), or here the
    // next frame. What shows is drawn from what the UI keeps of the video
    // (ReadPlaybackState), so a UI that always shows, as the Controller Bar
    // does, makes no garbage either.
    private void Update()
    {
      if (!Utilities.IsValid(_controller)) return;
      // The events of a track change come several to a frame, and to a UI
      // that may not show: the view is brought up to date once, here.
      if (_uiUpdateWaiting) UpdateUI();
      if (_tracksRedrawWaiting && IsTracksPageVisible()) GeneratePlaylistTracks();
      if (Utilities.IsValid(_volumeTooltipText) && _volumeTooltipText.gameObject.activeInHierarchy) UpdateVolumeTooltip();
      if (IsProgressShown() && !_playbackStopped && !_playbackLoading) UpdateProgressView();
      if (Utilities.IsValid(_reloadButton) && _reloadButton.gameObject.activeInHierarchy && Time.time - _reloadCheckedAt >= 1f) UpdateReloadButton();
    }

    private bool _uiUpdateWaiting;

    private void RequestUpdateUI() => _uiUpdateWaiting = true;

    // Each part is checked by its own field, with no method taking any of
    // them: a U# method's parameter is one slot on the Udon heap, which the
    // VM makes anew whenever a value of another type is copied into it. One
    // IsShown(Component) given a Text, a Slider and a Button made 256 B of
    // garbage each frame on every UI (#356).
    private bool IsProgressShown()
    {
      if (Utilities.IsValid(_progressSlider) && _progressSlider.gameObject.activeInHierarchy) return true;
      if (Utilities.IsValid(_currentTimeText) && _currentTimeText.gameObject.activeInHierarchy) return true;
      return Utilities.IsValid(_totalDurationText) && _totalDurationText.gameObject.activeInHierarchy;
    }

    private void UpdateVolumeTooltip()
    {
      if (!Utilities.IsValid(_volumeSliderHelper)) return;
      int percent = Mathf.CeilToInt(_volumeSliderHelper.Percent * 100);
      if (percent == _shownVolumePercent && _volumeTooltipText.text == _shownVolumeText) return;
      _shownVolumePercent = percent;
      _shownVolumeText = $"{percent}%";
      _volumeTooltipText.text = _shownVolumeText;
    }

    // The controls about to show: what Update leaves alone while they are
    // hidden, brought up to date before they are drawn.
    private void RefreshShownControls()
    {
      if (!Utilities.IsValid(_controller)) return;
      ReadPlaybackState();
      if (Utilities.IsValid(_volumeTooltipText)) UpdateVolumeTooltip();
      UpdateProgressView();
      UpdateReloadButton();
    }

    // Read when the video's state changes: every track event that redraws
    // the view goes through UpdateUI, and an error and a retry, which do not,
    // read it themselves. The player in use, and so the video player read
    // for the time, changes only with these too.
    private void ReadPlaybackState()
    {
      _playbackStopped = _controller.Stopped;
      _playbackLoading = _controller.IsLoading;
      _waitingForStart = _controller.IsStarting && !_playbackLoading && !_playbackStopped;
      _playbackLoading = _playbackLoading || _waitingForStart;
      _playbackImage = _controller.Handler.Type == VideoPlayerType.ImageViewer;
      _playbackLive = _controller.IsLive;
      _playbackDuration = _playbackLive ? 0f : _controller.Duration;
      var handler = _controller.ActiveHandler;
      _videoPlayer = Utilities.IsValid(handler) ? handler.GetComponent<BaseVRCVideoPlayer>() : null;
    }

    // Pressable only when a reload would do anything: it did nothing, while
    // looking pressable, when everyone was stopped or a load was under way
    // (issue #232). Checked with the video's state, and once a second while
    // it shows, as the wait while loading ends with no event.
    private void UpdateReloadButton()
    {
      _reloadCheckedAt = Time.time;
      if (Utilities.IsValid(_reloadButton)) SetPressable(_reloadButton, _controller.CanReload);
    }

    // The bar's other buttons follow the same rule, pressable only when
    // pressing would do anything (#258 P5b): play and stop do nothing while
    // stopped (stop still clears an error, and stops the others for one whose
    // own screen has nothing), back needs a place in a playlist,
    // and next a place or a track in the queue. While stopped, the URL field
    // is the main action and shows its filled ground (its child Emphasis).
    private void UpdateControlsView()
    {
      bool stopped = _controller.Stopped;
      var playlist = _controller.ActivePlaylist;
      bool inPlaylist = Utilities.IsValid(playlist) && _controller.PlayingTrackIndex >= 0 && playlist.TrackCount > 0;
      var queue = _controller.Queue;
      bool queued = Utilities.IsValid(queue) && queue.TrackCount > 0;
      SetPressable(_playButton, _controller.CanControl);
      SetPressable(_stopButton, !stopped || _controller.IsError || _controller.SyncedState != PlayerState.Idle);
      SetPressable(_backwardButton, inPlaylist);
      SetPressable(_forwardButton, inPlaylist || queued);
      if (Utilities.IsValid(_urlInputField))
      {
        var emphasis = _urlInputField.transform.Find("Emphasis");
        if (Utilities.IsValid(emphasis)) emphasis.gameObject.SetActive(stopped);
      }
    }

    // A ring's ground is clear until pointed at, so its icon (the child
    // Image) shows that it cannot be pressed. A filled ground (play) fades
    // itself, as its icon is the Selectable's target, which its tint fades.
    private void SetPressable(Button button, bool pressable)
    {
      if (!Utilities.IsValid(button) || button.interactable == pressable) return;
      button.interactable = pressable;
      var ground = button.GetComponent<Image>();
      Graphic faded = ground;
      if (Utilities.IsValid(ground) && button.targetGraphic == ground)
      {
        var icon = button.transform.Find("Image");
        faded = Utilities.IsValid(icon) ? icon.GetComponent<Image>() : null;
      }
      if (!Utilities.IsValid(faded)) return;
      var color = faded.color;
      color.a = pressable ? 1f : 0.3f;
      faded.color = color;
    }

    public bool ProgressHeld
    {
      get => _progressHeld;
      set
      {
        if (_progressHeld == value) return;
        _progressHeld = value;
        if (!value && Utilities.IsValid(_controller)) UpdateProgressView();
      }
    }

    public void AddListener(UdonSharpBehaviour listener)
    {
      if (!Utilities.IsValid(listener) || Array.IndexOf(_listeners, listener) >= 0) return;
      _listeners = _listeners.Add(listener);
    }

    public bool InvokeBeforeEvent(string eventName)
    {
      _actionCancelled = false;
      int len = _listeners.Length;
      for (int i = 0; i < len; i++)
      {
        var listener = _listeners[i];
        if (Utilities.IsValid(listener)) listener.SendCustomEvent(eventName);
        if (_actionCancelled) break;
      }
      return !_actionCancelled;
    }

    public void CancelCurrentAction() => _actionCancelled = true;

    // The URL the open play-or-queue question is about, and the field it
    // came from. Settled when the question goes up; see PlayUrlField.
    private VRCUrl _pendingPlayUrl;
    private VRCUrlInputField _pendingPlayUrlField;

    // Whether this UI can put a dialog up at all, and whether one is
    // already waiting on an answer. A caller that falls back to acting
    // without asking has to tell those apart: doing so because a question
    // is on screen would go ahead with something nobody agreed to.
    public bool HasModalDialog => Utilities.IsValid(_modalDialog);
    public bool IsModalBusy => Utilities.IsValid(_modalDialog) && _modalDialog.IsAwaitingAnswer;

    // A message waits for no answer, so it is not shown while a question
    // is up rather than put up over it; the result says whether it was.
    public bool ShowMessage(string title, string message, string closeText = null)
    {
      if (!Utilities.IsValid(_modalDialog)) return false;
      return _modalDialog.TryShow(title, message, string.IsNullOrEmpty(closeText) ? GetTranslation("button.close") : closeText, "", this, null, null);
    }

    // Asks before switching away from something that is playing. Both
    // toggles ask the same thing and differ only in what continuing runs.
    // Refused while another question is up: the toggle has already moved to
    // the player that will not be selected after all, so put it back -- the
    // same thing cancelling does.
    private void ConfirmChangePlayer(string executeEventName)
    {
      if (!_modalDialog.TryShow(
        GetTranslation("msg.confirmChangePlayer"),
        GetTranslation("msg.confirmChangePlayerDetail"),
        GetTranslation("button.cancel"),
        GetTranslation("button.continue"),
        this,
        nameof(UpdatePlayerSelector), // close event
        executeEventName))
        UpdatePlayerSelector();
    }

    // Asks a yes/no question on behalf of a module, which cannot reach the
    // dialog itself. Returns whether the question actually went up.
    //
    // False says nothing about why, and the two reasons are not alike: a
    // panel placed without a modal can never ask, while one whose dialog is
    // already waiting on an answer can, just not yet. A caller that would
    // otherwise go ahead unasked has to tell them apart -- going ahead
    // because a question is on screen does the very thing it meant to ask
    // about. HasModalDialog is the difference (issue #130).
    //
    // Both answers are reported, because a module holding state while it
    // waits has to be told to let go of it either way.
    public bool ShowConfirm(string title, string message, string confirmText,
        UdonSharpBehaviour target, string confirmEventName, string cancelEventName)
    {
      if (!Utilities.IsValid(_modalDialog)) return false;
      if (!Utilities.IsValid(target)) return false;
      if (string.IsNullOrEmpty(confirmEventName)) return false;

      // A refused question sends no event: the false returned here is all
      // the caller hears, and it lets go of what it held for the answer.
      return _modalDialog.TryShow(title, message, GetTranslation("button.cancel"), confirmText,
          target, cancelEventName, confirmEventName);
    }

    // The settings show the player a URL entered next plays on (see
    // OfferedPlayerType), and so do these two.
    public void SetAVProPlayer()
    {
      if (OfferedPlayerType() == VideoPlayerType.AVProVideoPlayer) return;
      if (!Utilities.IsValid(_modalDialog) || (_controller.Stopped && !_controller.IsLoading))
      {
        SetAVProPlayerInternal();
        return;
      }
      ConfirmChangePlayer(nameof(SetAVProPlayerInternal));
    }

    public void SetAVProPlayerInternal()
    {
      if (!InvokeBeforeEvent("BeforeUserChangePlayerHandler"))
      {
        UpdateUI();
        return;
      }
      _controller.TakeOwnership();
      _controller.SetPlayerType(VideoPlayerType.AVProVideoPlayer);
    }

    // A picture a track put up is on the image viewer already: choosing it
    // stops nothing, so nothing is asked.
    public void SetImageViewer()
    {
      if (OfferedPlayerType() == VideoPlayerType.ImageViewer) return;
      if (!Utilities.IsValid(_modalDialog) || (_controller.Stopped && !_controller.IsLoading)
        || _controller.Handler.Type == VideoPlayerType.ImageViewer)
      {
        SetImageViewerInternal();
        return;
      }
      ConfirmChangePlayer(nameof(SetImageViewerInternal));
    }

    public void SetImageViewerInternal()
    {
      if (!InvokeBeforeEvent("BeforeUserChangePlayerHandler"))
      {
        UpdateUI();
        return;
      }
      _controller.TakeOwnership();
      _controller.SetPlayerType(VideoPlayerType.ImageViewer);
    }

    public void PlayUrl()
    {
      UrlEntryEnded();
      PlayUrlField(_urlInputField);
    }

    // Optional URL interceptor (issue #82): a module (PlaylistLoader) can
    // claim an entered URL before the video path sees it. Wired by the
    // module's build process; unassigned means the hook is inert. This is a
    // dedicated slot rather than a Before event because _actionCancelled is
    // a single shared flag — the interceptor itself invokes
    // InvokeBeforeEvent("BeforeUserLoadPlaylist"), and nesting that inside
    // another InvokeBeforeEvent would race the flag. addOnly asks it to add a
    // playlist without playing it (the list's "+", #335). Returns whether it
    // took the URL.
    private bool HandToUrlInterceptor(VRCUrl url, bool addOnly)
    {
      if (!Utilities.IsValid(_urlInterceptor)) return false;
      _urlInterceptor.SetProgramVariable("interceptUrl", url);
      // Pass the calling UIController so a shared interceptor talks back to
      // the panel the URL was entered on, not a fixed one.
      _urlInterceptor.SetProgramVariable("interceptSource", this);
      _urlInterceptor.SetProgramVariable("interceptAddOnly", addOnly);
      _urlInterceptor.SetProgramVariable("interceptHandled", false);
      _urlInterceptor.SendCustomEvent("OnUrlSubmitted");
      return (bool)_urlInterceptor.GetProgramVariable("interceptHandled");
    }

    private void PlayUrlField(VRCUrlInputField urlInputField)
    {
      if (!Utilities.IsValid(urlInputField)) return;

      // onEndEdit also fires when the keyboard is closed with cancel, with the
      // field put back to what it held before. Treating that as a submit would
      // send a URL left in the field again -- a playlist load or a question
      // nobody asked for (issue #133). Checked before the interceptor, which
      // would otherwise load a VHub URL left there.
      if (urlInputField.wasCanceled) return;

      if (HandToUrlInterceptor(urlInputField.GetUrl(), false))
      {
        urlInputField.SetUrl(VRCUrl.Empty);
        return;
      }

      if (_controller.FindHandlerIndexForUrl(urlInputField.GetUrl()) < 0)
      {
        urlInputField.SetUrl(VRCUrl.Empty);
        return;
      }

      if (!Utilities.IsValid(_modalDialog) || (_controller.Stopped && !_controller.IsLoading))
      {
        PlayUrlInternal(OfferedPlayerType(), urlInputField.GetUrl());
        urlInputField.SetUrl(VRCUrl.Empty);
        return;
      }

      // Nothing below may run while another question is up. The selector
      // lives inside the dialog, so switching it on would change what that
      // question looks like, and switching it back would hide part of it.
      if (_modalDialog.IsAwaitingAnswer) return;

      ShowVideoPlayerSelector();
      if (!_modalDialog.TryShow(
        GetTranslation("label.playUrl"),
        GetTranslation("msg.confirmPlayUrlDetail"),
        GetTranslation("button.cancel"),
        GetTranslation("button.confirmAddQueue"),
        GetTranslation("button.confirmPlayUrl"),
        this,
        nameof(CancelPlayUrl),
        nameof(AddUrlToQueueEvent),
        nameof(PlayUrlEvent)))
      {
        HideVideoPlayerSelector();
        return;
      }

      // What the question is about, settled now. The buttons used to read
      // the field when pressed, which was harmless while entering a second
      // URL replaced the dialog. It no longer does, so the field can hold
      // something else by the time an answer arrives -- and the answer would
      // have applied to that instead of to what was asked about.
      _pendingPlayUrl = urlInputField.GetUrl();
      _pendingPlayUrlField = urlInputField;
    }

    // Answered no, or closed. Nothing is played, and the question is let go
    // of so the next one is about its own URL. The field is emptied the same
    // way an answer empties it (issue #133): what was asked about is gone,
    // and a URL typed while the question was up stays for the next try.
    public void CancelPlayUrl()
    {
      ClearFieldIfStillHolding(_pendingPlayUrlField, _pendingPlayUrl);
      _pendingPlayUrl = null;
      _pendingPlayUrlField = null;
      HideVideoPlayerSelector();
    }

    // Whether this UI is pointed at a player. A tablet placed without one
    // has nothing to show a picture on.
    public bool HasController => Utilities.IsValid(_controller);

    // Shows a picture on the player at once, on the image viewer (issue
    // #182): the tablet's image app sends the picture it shows. Unlike a URL
    // entered in the field, nothing is asked, even over something playing;
    // the permissions apply as they do to playing a URL.
    public void PlayImageUrl(VRCUrl url)
    {
      if (!Utilities.IsValid(_controller) || !Utilities.IsValid(url) || string.IsNullOrEmpty(url.Get())) return;
      PlayUrlInternal(VideoPlayerType.ImageViewer, url);
    }

    public void ShowVideoPlayerSelector()
    {
      if (!Utilities.IsValid(_modalPlayerSelectorGroup)) return;

      var type = OfferedPlayerType();
      if (Utilities.IsValid(_modalAVProPlayerToggle))
      {
        _modalAVProPlayerToggle.isOn = type == VideoPlayerType.AVProVideoPlayer;
      }
      if (Utilities.IsValid(_modalImageViewerToggle))
      {
        _modalImageViewerToggle.isOn = type == VideoPlayerType.ImageViewer;
      }

      _modalPlayerSelectorGroup.gameObject.SetActive(true);
    }

    public void HideVideoPlayerSelector()
    {
      if (Utilities.IsValid(_modalPlayerSelectorGroup))
      {
        _modalPlayerSelectorGroup.gameObject.SetActive(false);
      }
    }

    public VideoPlayerType GetVideoPlayerSelectorValue()
    {
      if (Utilities.IsValid(_modalAVProPlayerToggle) && _modalAVProPlayerToggle.isOn) return VideoPlayerType.AVProVideoPlayer;
      if (Utilities.IsValid(_modalImageViewerToggle) && _modalImageViewerToggle.isOn) return VideoPlayerType.ImageViewer;
      return OfferedPlayerType();
    }

    // A URL entered in the world plays on AVPro unless someone chose the
    // image viewer: Unity Video Player is not offered (issues #139, #166). The
    // player in use can be another one a track switched to -- Unity for a
    // track baked as Unity, or the image viewer for a picture from the tablet
    // (issue #182) -- and the next URL must not inherit it.
    private VideoPlayerType OfferedPlayerType()
    {
      if (_controller.HandlerFromTrack) return VideoPlayerType.AVProVideoPlayer;
      var type = _controller.Handler.Type;
      return type == VideoPlayerType.UnityVideoPlayer ? VideoPlayerType.AVProVideoPlayer : type;
    }

    // The question carries which field it came from, so both buttons answer
    // through one handler whichever field asked.
    public void AddUrlToQueueEvent() => AnswerPendingUrl(false);

    public void AddUrlToQueueEventInternal(VideoPlayerType playerType, VRCUrl url)
    {
      if (!InvokeBeforeEvent("BeforeUserAddTrackToQueue"))
      {
        UpdateUI();
        return;
      }

      _controller.TakeOwnership();
      _controller.Queue.AddTrack(TrackUtils.NewTrack(playerType, "", url));
    }

    public void PlayUrlEvent() => AnswerPendingUrl(true);

    // Answers with what the question was asked about, not with whatever the
    // field holds by the time it is answered. Let go of first, so the next
    // question starts from nothing whichever button was pressed.
    private void AnswerPendingUrl(bool playNow)
    {
      var url = _pendingPlayUrl;
      var field = _pendingPlayUrlField;
      _pendingPlayUrl = null;
      _pendingPlayUrlField = null;
      HideVideoPlayerSelector();
      if (!Utilities.IsValid(url)) return;

      var playerType = GetVideoPlayerSelectorValue();
      if (playNow) PlayUrlInternal(playerType, url);
      else AddUrlToQueueEventInternal(playerType, url);

      ClearFieldIfStillHolding(field, url);
    }

    // The field is emptied because what it held has just been dealt with,
    // answered or cancelled. Anything typed while the question was up is the
    // next URL somebody means to enter, not the one that was asked about, so
    // that stays.
    private void ClearFieldIfStillHolding(VRCUrlInputField field, VRCUrl used)
    {
      if (!Utilities.IsValid(field) || !Utilities.IsValid(used)) return;

      var current = field.GetUrl();
      if (Utilities.IsValid(current) && current.Get() != used.Get()) return;

      field.SetUrl(VRCUrl.Empty);
    }

    private void PlayUrlInternal(VideoPlayerType playerType, VRCUrl url)
    {
      if (!InvokeBeforeEvent("BeforeUserPlayTrack"))
      {
        UpdateUI();
        return;
      }

      _controller.TakeOwnership();
      _controller.PlayTrack(TrackUtils.NewTrack(playerType, "", url));
    }

    public void Play()
    {
      if (!_controller.CanControl) return;
      if (!InvokeBeforeEvent("BeforeUserPlayTrack"))
      {
        UpdateUI();
        return;
      }

      _controller.TakeOwnership();
      _controller.Play();
    }

    public void Pause()
    {
      if (!_controller.CanControl) return;
      if (!InvokeBeforeEvent("BeforeUserPauseVideo"))
      {
        UpdateUI();
        return;
      }

      _controller.TakeOwnership();
      _controller.Pause();
    }

    public void Stop()
    {
      if (!InvokeBeforeEvent("BeforeUserStopVideo"))
      {
        UpdateUI();
        return;
      }

      _controller.TakeOwnership();
      _controller.Stop();
    }

    public void BeginProgressDrag() => _progressDrag = true;

    public void SetTime()
    {
      _progressDrag = false;
      if (!_progressSlider || !_controller.CanControl) return;
      if (!InvokeBeforeEvent("BeforeUserSetTime"))
      {
        UpdateUI();
        return;
      }

      _controller.TakeOwnership();
      _controller.SetTime(_controller.Duration * _progressSlider.value);
    }

    public void SetTimeByHelper()
    {
      if (!_progressSliderHelper || !_controller.CanControl) return;
      if (!InvokeBeforeEvent("BeforeUserSetTime"))
      {
        UpdateUI();
        return;
      }

      _controller.TakeOwnership();
      _controller.SetTime(_controller.Duration * _progressSliderHelper.Percent);
    }

    public void Loop()
    {
      if (!InvokeBeforeEvent("BeforeUserChangeLoop"))
      {
        UpdateUI();
        return;
      }

      _controller.TakeOwnership();
      _controller.Loop = true;
    }

    public void LoopOff()
    {
      if (!InvokeBeforeEvent("BeforeUserChangeLoop"))
      {
        UpdateUI();
        return;
      }

      _controller.TakeOwnership();
      _controller.Loop = false;
    }

    public void Reload()
    {
      if (!InvokeBeforeEvent("BeforeUserReloadVideo"))
      {
        UpdateUI();
        return;
      }

      _controller.Reload();
    }

    public void Repeat()
    {
      if (!Utilities.IsValid(_repeatOnToggle) || !_repeatOnToggle.isOn) return;
      SetRepeat(true);
    }

    public void RepeatOff()
    {
      if (!Utilities.IsValid(_repeatOffToggle) || !_repeatOffToggle.isOn) return;
      SetRepeat(false);
    }

    public void SetRepeat(bool on)
    {
      if (!InvokeBeforeEvent("BeforeUserChangeRepeat"))
      {
        UpdateUI();
        return;
      }

      if (!Utilities.IsValid(_repeatRangeSlider) || !_repeatRangeSlider.IsReady) return;

      var repeat = RepeatUtils.NewRepeatStatus(_controller.Repeat);
      if (!on)
      {
        _controller.TakeOwnership();
        RepeatUtils.TurnOff(repeat);
        _controller.Repeat = RepeatUtils.GetPackedData(repeat);
        return;
      }

      // A range is worked out from the video's length, which one still
      // loading does not have: 0 to 0 would hold everyone at the start.
      if (!_controller.CanControl)
      {
        UpdateUI();
        return;
      }

      var startTime = Mathf.Clamp(_controller.Duration * _repeatRangeSlider.LeftValue, 0f, _controller.Duration);
      var endTime = Mathf.Clamp(_controller.Duration * _repeatRangeSlider.RightValue, 0f, _controller.Duration);

      repeat = RepeatUtils.NewRepeatStatus(true, startTime, endTime);
      _controller.TakeOwnership();
      _controller.Repeat = RepeatUtils.GetPackedData(repeat);
    }

    public void SetRepeatStart()
    {
      if (!Utilities.IsValid(_repeatRangeSlider) || !_repeatRangeSlider.IsReady || _controller.Stopped || _controller.IsLive) return;

      if (RepeatUtils.IsOn(_controller.Repeat))
      {
        _repeatRangeSlider.SetLeftValueWithoutNotify(RepeatUtils.GetStartTime(_controller.Repeat) / _controller.Duration);
        return;
      }

      UpdateRepeatTimeTexts();
    }

    public void SetRepeatEnd()
    {
      if (!Utilities.IsValid(_repeatRangeSlider) || !_repeatRangeSlider.IsReady || _controller.Stopped || _controller.IsLive) return;

      if (RepeatUtils.IsOn(_controller.Repeat))
      {
        _repeatRangeSlider.SetRightValueWithoutNotify(RepeatUtils.GetEndTime(_controller.Repeat) / _controller.Duration);
        return;
      }

      UpdateRepeatTimeTexts();
    }

    // The repeat range's start and end as their texts show them: the shared
    // range while repeat is on, else where the handles stand, which the
    // player may still be choosing. The video's start and end, and anything
    // while repeat is on but nothing plays, read "not set"; so does all of a
    // live stream, which has no range to set and whose length (infinite or
    // NaN) would make the handles' times no time at all.
    private void UpdateRepeatTimeTexts()
    {
      if (!Utilities.IsValid(_repeatRangeSlider) || !Utilities.IsValid(_repeatStartTimeText) || !Utilities.IsValid(_repeatEndTimeText)) return;
      string notSet = GetTranslation("label.notSet");
      string startText = notSet;
      string endText = notSet;
      bool on = RepeatUtils.IsOn(_controller.Repeat);
      if (!_controller.Stopped && !_controller.IsLive && (_controller.IsPlaying || !on))
      {
        float start = on ? RepeatUtils.GetStartTime(_controller.Repeat) : _controller.Duration * _repeatRangeSlider.LeftValue;
        float end = on ? RepeatUtils.GetEndTime(_controller.Repeat) : _controller.Duration * _repeatRangeSlider.RightValue;
        if (start > 0f) startText = TimeSpan.FromSeconds(start).ToString(_controller.TimeFormat);
        if (end < _controller.Duration) endText = TimeSpan.FromSeconds(end).ToString(_controller.TimeFormat);
      }
      _repeatStartTimeText.text = $"{GetTranslation("label.start")}(A): {startText}";
      _repeatEndTimeText.text = $"{GetTranslation("label.end")}(B): {endText}";
    }

    public void SetShuffle()
    {
      if (!InvokeBeforeEvent("BeforeUserChangeShufflePlay"))
      {
        UpdateUI();
        return;
      }

      _controller.TakeOwnership();
      _controller.ShufflePlay = true;
    }

    public void SetShuffleOff()
    {
      if (!InvokeBeforeEvent("BeforeUserChangeShufflePlay"))
      {
        UpdateUI();
        return;
      }

      _controller.TakeOwnership();
      _controller.ShufflePlay = false;
    }

    public void Backward()
    {
      if (!InvokeBeforeEvent("BeforeUserBackward"))
      {
        UpdateUI();
        return;
      }

      _controller.TakeOwnership();
      _controller.Backward();
    }

    public void Forward()
    {
      if (!InvokeBeforeEvent("BeforeUserForward"))
      {
        UpdateUI();
        return;
      }

      _controller.TakeOwnership();
      _controller.Forward();
    }

    public void SetSpeed()
    {
      if (!Utilities.IsValid(_speedSlider)) return;
      if (_controller.IsStarting || (_controller.SyncedState != PlayerState.Idle && (_controller.Stopped || _controller.IsLoading)))
      {
        UpdateUI();
        return;
      }
      if (!InvokeBeforeEvent("BeforeUserChangeSpeed"))
      {
        UpdateUI();
        return;
      }

      _controller.TakeOwnership();
      _controller.Speed = _speedSlider.value / 20f;
    }

    public void Mute()
    {
      if (!InvokeBeforeEvent("BeforeUserChangeMute"))
      {
        UpdateUI();
        return;
      }
      _controller.Mute = true;
    }

    public void Unmute()
    {
      if (!InvokeBeforeEvent("BeforeUserChangeMute"))
      {
        UpdateUI();
        return;
      }
      _controller.Mute = false;
    }

    public void SetVolume()
    {
      if (!Utilities.IsValid(_volumeSlider)) return;
      if (!InvokeBeforeEvent("BeforeUserChangeVolume"))
      {
        UpdateUI();
        return;
      }

      _controller.Volume = _volumeSlider.value;
    }

    public void SetVolumeByHelper()
    {
      if (!Utilities.IsValid(_volumeSliderHelper)) return;
      if (!InvokeBeforeEvent("BeforeUserChangeVolume"))
      {
        UpdateUI();
        return;
      }

      _controller.Volume = _volumeSliderHelper.Percent;
    }

    public void Subtract50ms() => SetLocalDelay(_controller.LocalDelay - 0.05f);
    public void Subtract100ms() => SetLocalDelay(_controller.LocalDelay - 0.1f);
    public void Add50ms() => SetLocalDelay(_controller.LocalDelay + 0.05f);
    public void Add100ms() => SetLocalDelay(_controller.LocalDelay + 0.1f);

    private void SetLocalDelay(float value)
    {
      if (!InvokeBeforeEvent("BeforeUserChangeLocalDelay"))
      {
        UpdateUI();
        return;
      }
      _controller.LocalDelay = value;
    }

    public void SetBrightness()
    {
      if (!Utilities.IsValid(_brightnessSlider)) return;
      if (!InvokeBeforeEvent("BeforeUserChangeBrightness"))
      {
        UpdateUI();
        return;
      }

      _controller.Brightness = _brightnessSlider.value;
    }

    public void SetMirrorFlipOn()
    {
      if (!Utilities.IsValid(_mirrorFlipOnToggle) || !_mirrorFlipOnToggle.isOn) return;
      if (!InvokeBeforeEvent("BeforeUserChangeMirrorFlip"))
      {
        UpdateUI();
        return;
      }

      _controller.MirrorFlip = true;
    }
    public void SetMirrorFlipOff()
    {
      if (!Utilities.IsValid(_mirrorFlipOffToggle) || !_mirrorFlipOffToggle.isOn) return;
      if (!InvokeBeforeEvent("BeforeUserChangeMirrorFlip"))
      {
        UpdateUI();
        return;
      }

      _controller.MirrorFlip = false;
    }

    public void SetMaxResolution360() => SetMaxResolution(360);
    public void SetMaxResolution480() => SetMaxResolution(480);
    public void SetMaxResolution720() => SetMaxResolution(720);
    public void SetMaxResolution1080() => SetMaxResolution(1080);
    public void SetMaxResolution2160() => SetMaxResolution(2160);
    public void SetMaxResolution4320() => SetMaxResolution(4320);
    private void SetMaxResolution(int value)
    {
      if (!InvokeBeforeEvent("BeforeUserChangeMaxResolution"))
      {
        UpdateUI();
        return;
      }
      _controller.MaxResolution = value;
    }

    public void UpdateUI()
    {
      // Whatever drew it, a redraw a track change asked for is done.
      _uiUpdateWaiting = false;
      ReadPlaybackState();
      UpdatePlayerSelector();
      UpdateProgressView();
      UpdatePlaybackView();
      UpdateScreenView();
      UpdateTrackView();
      UpdateLoadingView();
      UpdateAudioView();
      UpdateReloadButton();
    }

    // Runs every frame while the seek row shows, so it reads nothing of the
    // controller: the video's state is what ReadPlaybackState kept, and the
    // time comes from the video player (#356).
    private void UpdateProgressView()
    {
      if (_progressHeld) return;

      float videoTime = Utilities.IsValid(_videoPlayer) ? _videoPlayer.GetTime() : 0f;

      if (Utilities.IsValid(_currentTimeText))
      {
        if (_playbackLive) _currentTimeText.text = string.Empty;
        else
        {
          int second = Mathf.FloorToInt(videoTime);
          if (!_timesInWholeSeconds || second != _shownVideoSecond || _currentTimeText.text != _shownVideoTimeText)
          {
            _shownVideoSecond = second;
            _shownVideoTimeText = TimeSpan.FromSeconds(videoTime).ToString(_timeFormat);
            _currentTimeText.text = _shownVideoTimeText;
          }
        }
      }

      if (Utilities.IsValid(_totalDurationText))
      {
        if (_playbackImage) _totalDurationText.text = "Image";
        else if (_playbackLive) _totalDurationText.text = "Live";
        else
        {
          int second = Mathf.FloorToInt(_playbackDuration);
          if (!_timesInWholeSeconds || second != _shownDurationSecond || _totalDurationText.text != _shownDurationText)
          {
            _shownDurationSecond = second;
            _shownDurationText = TimeSpan.FromSeconds(_playbackDuration).ToString(_timeFormat);
            _totalDurationText.text = _shownDurationText;
          }
        }
      }

      if (Utilities.IsValid(_progressSlider) && !_progressDrag)
      {
        var progressValue = _playbackLive ? 1f : Mathf.Clamp(_playbackDuration == 0f ? 0f : videoTime / _playbackDuration, 0f, 1f);
        _progressSlider.SetValueWithoutNotify(progressValue);
      }

      UpdateTooltip();
    }

    // The tooltip's time is that of the place pointed at, which the helper
    // knows: read only while the tooltip shows, as each read of the helper
    // is a call into another behaviour.
    private void UpdateTooltip()
    {
      if (!Utilities.IsValid(_progressSliderHelper) || !Utilities.IsValid(_progressTooltipText)) return;

      var showTooltip = !_playbackLive && !_playbackImage && !_playbackStopped;
      var helper = _progressSliderHelper.gameObject;
      if (helper.activeSelf != showTooltip) helper.SetActive(showTooltip);

      if (!showTooltip || !_progressTooltipText.gameObject.activeInHierarchy) return;

      var seekSeconds = _playbackDuration * _progressSliderHelper.Percent;
      if (float.IsInfinity(seekSeconds) || float.IsNaN(seekSeconds))
      {
        _progressTooltipText.text = "Live";
        return;
      }

      int second = Mathf.FloorToInt(seekSeconds);
      if (_timesInWholeSeconds && second == _shownSeekSecond && _progressTooltipText.text == _shownSeekText) return;
      _shownSeekSecond = second;
      _shownSeekText = TimeSpan.FromSeconds(seekSeconds).ToString(_timeFormat);
      _progressTooltipText.text = _shownSeekText;
    }

    private void UpdatePlaybackView()
    {
      UpdateControlsView();
      var repeat = RepeatUtils.NewRepeatStatus(_controller.Repeat);
      if (Utilities.IsValid(_playButton)) _playButton.gameObject.SetActive(!_controller.IsPlaying);
      if (Utilities.IsValid(_pauseButton)) _pauseButton.gameObject.SetActive(_controller.IsPlaying);
      if (Utilities.IsValid(_loopOnButton)) _loopOnButton.gameObject.SetActive(!_controller.Loop);
      if (Utilities.IsValid(_loopOffButton)) _loopOffButton.gameObject.SetActive(_controller.Loop);
      if (Utilities.IsValid(_speedSlider)) _speedSlider.SetValueWithoutNotify((float)Math.Round(_controller.Speed * 20));
      if (Utilities.IsValid(_speedValueText)) _speedValueText.text = $"{_controller.Speed:F2}x";
      if (Utilities.IsValid(_repeatOffToggle)) _repeatOffToggle.SetIsOnWithoutNotify(!RepeatUtils.IsOn(_controller.Repeat));
      if (Utilities.IsValid(_repeatOnToggle)) _repeatOnToggle.SetIsOnWithoutNotify(RepeatUtils.IsOn(_controller.Repeat));
      // While nothing plays, or repeat is on, the handles go back to the
      // shared range; while a video plays with repeat off, they stay where
      // the player put them.
      if (Utilities.IsValid(_repeatRangeSlider) && (!_controller.IsPlaying || RepeatUtils.IsOn(_controller.Repeat)))
      {
        _repeatRangeSlider.SetLeftValueWithoutNotify(_controller.IsLive || !_controller.IsPlaying ? 0f : Mathf.Clamp(RepeatUtils.GetStartTime(_controller.Repeat) / _controller.Duration, 0f, 1f));
        _repeatRangeSlider.SetRightValueWithoutNotify(_controller.IsLive || !_controller.IsPlaying ? 1f : Mathf.Clamp(RepeatUtils.GetEndTime(_controller.Repeat) / _controller.Duration, 0f, 1f));
      }
      UpdateRepeatTimeTexts();
      if (Utilities.IsValid(_localDelayValueText)) _localDelayValueText.text = (Mathf.Round(_controller.LocalDelay * 100) / 100).ToString();
      if (Utilities.IsValid(_shufflePlayButton)) _shufflePlayButton.gameObject.SetActive(!_controller.ShufflePlay);
      if (Utilities.IsValid(_shufflePlayOffButton)) _shufflePlayOffButton.gameObject.SetActive(_controller.ShufflePlay);
    }

    private void UpdateTrackView()
    {
      var track = _controller.Track;
      var title = TrackUtils.GetTitle(track);
      var url = TrackUtils.GetUrl(track).Get();
      if (UrlUtils.IsVimeoEmbedCode(url)) url = UrlUtils.GetVimeoEmbedUrl(url);
      bool empty = string.IsNullOrEmpty(title) && string.IsNullOrEmpty(url);
      // The name and version match the info panel's, so they never go stale.
      bool branding = empty && Utilities.IsValid(_trackInfoLogo);
      if (Utilities.IsValid(_trackInfoLogo)) _trackInfoLogo.SetActive(empty);
      if (Utilities.IsValid(_trackTitleText)) _trackTitleText.text = branding ? $"KawaPlayer v{_controller.Version}" : !string.IsNullOrEmpty(title) ? title : url;
      if (Utilities.IsValid(_trackUrlText))
      {
        // The playlist and the place in it while one of its tracks plays,
        // else the URL under a title. Hidden while empty, so the title card,
        // sized to what it shows, keeps no room for it.
        string place = empty ? string.Empty : PlaylistPlace();
        _trackUrlText.text = !string.IsNullOrEmpty(place) ? place : !string.IsNullOrEmpty(title) ? url : string.Empty;
        _trackUrlText.gameObject.SetActive(!string.IsNullOrEmpty(_trackUrlText.text));
      }
      UpdateUrlHintView(empty);
    }

    // "Playlist · 3 / 8"; empty for a URL entered or a track from the queue,
    // which leave no playlist playing.
    private string PlaylistPlace()
    {
      Playlist playlist = _controller.ActivePlaylist;
      int index = _controller.PlayingTrackIndex;
      if (!Utilities.IsValid(playlist) || index < 0 || index >= playlist.TrackCount) return string.Empty;
      return $"{playlist.PlaylistName} · {index + 1} / {playlist.TrackCount}";
    }

    private void UpdateUrlHintView(bool trackInfoEmpty)
    {
      if (!Utilities.IsValid(_urlHintText)) return;
      // A missing key resolves to an empty string, so an unwired module or a
      // stale key leaves the name on its own instead of adding a blank line.
      string hint = trackInfoEmpty && !string.IsNullOrEmpty(_urlHintKey) ? GetTranslation(_urlHintKey) : string.Empty;
      _urlHintText.text = hint;
      _urlHintText.gameObject.SetActive(!string.IsNullOrEmpty(hint));
    }

    private void UpdateAudioView()
    {
      if (Utilities.IsValid(_muteButton)) _muteButton.gameObject.SetActive(!_controller.Mute);
      if (Utilities.IsValid(_unmuteButton)) _unmuteButton.gameObject.SetActive(_controller.Mute);
      if (Utilities.IsValid(_volumeSlider)) _volumeSlider.SetValueWithoutNotify(_controller.Volume);
      if (Utilities.IsValid(_volumePercentText)) _volumePercentText.text = $"{Mathf.RoundToInt(_controller.Volume * 100)}%";
      if (Utilities.IsValid(_volumeIcon)) _volumeIcon.SetActive(!_controller.Mute);
      if (Utilities.IsValid(_mutedIcon)) _mutedIcon.SetActive(_controller.Mute);
    }

    private void UpdateScreenView()
    {
      if (Utilities.IsValid(_mirrorFlipOnToggle)) _mirrorFlipOnToggle.SetIsOnWithoutNotify(_controller.MirrorFlip);
      if (Utilities.IsValid(_mirrorFlipOffToggle)) _mirrorFlipOffToggle.SetIsOnWithoutNotify(!_controller.MirrorFlip);
      if (Utilities.IsValid(_maxResolution360Toggle)) _maxResolution360Toggle.SetIsOnWithoutNotify(_controller.MaxResolution == 360);
      if (Utilities.IsValid(_maxResolution480Toggle)) _maxResolution480Toggle.SetIsOnWithoutNotify(_controller.MaxResolution == 480);
      if (Utilities.IsValid(_maxResolution720Toggle)) _maxResolution720Toggle.SetIsOnWithoutNotify(_controller.MaxResolution == 720);
      if (Utilities.IsValid(_maxResolution1080Toggle)) _maxResolution1080Toggle.SetIsOnWithoutNotify(_controller.MaxResolution == 1080);
      if (Utilities.IsValid(_maxResolution2160Toggle)) _maxResolution2160Toggle.SetIsOnWithoutNotify(_controller.MaxResolution == 2160);
      if (Utilities.IsValid(_maxResolution4320Toggle)) _maxResolution4320Toggle.SetIsOnWithoutNotify(_controller.MaxResolution == 4320);
      if (Utilities.IsValid(_brightnessSlider)) _brightnessSlider.SetValueWithoutNotify(_controller.Brightness);
      if (Utilities.IsValid(_brightnessValueText)) _brightnessValueText.text = $"{Mathf.Ceil(_controller.Brightness * 100)}%";
    }

    // What shows behind an error's message.
    private void ShowErrorScreen()
    {
      if (Utilities.IsValid(_loadingIndicator)) _loadingIndicator.SetActive(true);
      if (Utilities.IsValid(_userUIAnimator)) _userUIAnimator.SetBool("Loading", false);
      UpdateIdleScreenShown(true);
    }

    private void UpdateErrorView(VideoError videoError)
    {
      ShowErrorScreen();
      if (!_statusMessageText) return;
      string message;
      switch (videoError)
      {
        case VideoError.Unknown:
          message = GetTranslation("error.unknown");
          break;
        case VideoError.InvalidURL:
          message = GetTranslation("error.invalidUrl");
          break;
        case VideoError.AccessDenied:
          message = GetTranslation("error.accessDenied");
          break;
        case VideoError.RateLimited:
          message = GetTranslation("error.rateLimited");
          break;
        case VideoError.PlayerError:
          message = GetTranslation("error.playerError");
          break;
        default:
          return;
      }
      if (TrySetSiteMessage(videoError))
      {
        // Says more than the message it replaces, whose kind of error is still
        // in the details. The screen has room for three lines above them.
        message = _siteMessage;
        UpdateErrorCopyField();
      }
      else
      {
        // The latest error says what is wrong now: a site's message kept from
        // an earlier try would come back with the next redraw (see below).
        ClearSiteMessage();
        string hint = GetErrorHint(videoError);
        if (!string.IsNullOrEmpty(hint)) message = $"{message}\n{hint}";
      }
      _statusMessageText.text = message;
      SetErrorDetailsButtonShown(true);
    }

    // Udon is told only PlayerError, whatever went wrong, so the viewer cannot
    // tell a fault from a site VRChat cannot play. A site that failed when
    // tried is named as not supported (issue #361). False for any other URL
    // or kind of error.
    private bool TrySetSiteMessage(VideoError videoError)
    {
      string url = TrackUtils.GetUrl(_controller.Track).Get();

      // An embed code never plays, whichever error it ends in.
      if (UrlUtils.IsVimeoEmbedCode(url))
      {
        _errorCopyUrl = UrlUtils.GetVimeoEmbedUrl(url);
        _siteMessage = GetTranslation("error.vimeoEmbedCode");
        return true;
      }

      if (videoError != VideoError.PlayerError || _playbackImage) return false;

      string siteKey = UrlUtils.GetUnsupportedSiteKey(url);
      if (string.IsNullOrEmpty(siteKey)) return false;

      _siteMessage = GetTranslation("error.siteUnsupported").Replace("{0}", GetTranslation(siteKey));
      if (siteKey != "site.vimeo") return true;

      // Vimeo's player can play a video the page's address cannot, though not
      // all of those tried, and some with no sound. The screen's text cannot be
      // copied and a world cannot make a URL from text, so the viewer copies the
      // URL from a field and enters it (issue #361).
      _errorCopyUrl = UrlUtils.GetVimeoPlayerUrl(url);
      _siteMessage += "\n" + GetTranslation(string.IsNullOrEmpty(_errorCopyUrl) ? "error.vimeoShareEmbed" : "error.vimeoShareEmbedOrCopy");
      return true;
    }

    // A named site's message stays until another video loads, this one stops or
    // gets ready, or another kind of error comes: the retries would otherwise
    // take it, and the field being copied from, away every few seconds.
    private string _siteMessage = string.Empty;
    private string _errorCopyUrl = string.Empty;

    private void ClearSiteMessage()
    {
      _siteMessage = string.Empty;
      _errorCopyUrl = string.Empty;
      UpdateErrorCopyField();
    }

    private void UpdateErrorCopyField()
    {
      if (!Utilities.IsValid(_errorCopyField)) return;
      bool shown = !string.IsNullOrEmpty(_errorCopyUrl);
      if (shown)
      {
        _errorCopyField.text = _errorCopyUrl;
        if (Utilities.IsValid(_errorCopyLabel)) _errorCopyLabel.text = GetTranslation("button.copyUrl");
      }
      _errorCopyField.gameObject.SetActive(shown);
    }

    // The field is not read-only, so that VRChat treats it as any other field;
    // what the viewer types in is undone, as in the dialog's.
    public void RestoreErrorCopyUrl()
    {
      if (Utilities.IsValid(_errorCopyField) && _errorCopyField.text != _errorCopyUrl) _errorCopyField.text = _errorCopyUrl;
    }

    // YouTube has its own line, and any other failure the same one (a track
    // from VHub comes by VHub's address, which names no site).
    private string GetErrorHint(VideoError videoError)
    {
      if (ShouldShowYouTubeHint(videoError))
      {
        // InvalidURL gets its own wording: a YouTube URL that passed the host
        // check is syntactically valid, so the failure is in resolution (video
        // missing/private, or a yt-dlp failure - the editor resolver maps
        // empty yt-dlp output to InvalidURL). Retrying is not suggested there
        // because the video may simply not exist.
        return GetTranslation(videoError == VideoError.InvalidURL ? "error.youtubeHintInvalidUrl" : "error.youtubeHint");
      }
      if (videoError != VideoError.PlayerError || _playbackImage) return string.Empty;
      return GetTranslation("error.siteMayFail");
    }

    private bool ShouldShowYouTubeHint(VideoError videoError)
    {
      // Unknown, InvalidURL and PlayerError: YouTube playback failures
      // observed on the real client arrived as PlayerError (issue #80), while
      // the editor resolver maps them to InvalidURL. PlayerError alone cannot
      // tell where the failure happened (resolver, YouTube, AVPro, network),
      // but the hint only states the observed result and a retry suggestion,
      // so it stays accurate. AccessDenied already carries an actionable
      // base message (Allow Untrusted URLs) and RateLimited is VRChat's 5s
      // limit, so those get no hint. Detection is additive: direct YouTube
      // URLs match by host, and PlaylistLoader tracks (VHub redirect URLs)
      // match by the provider carried in the track extension when the server
      // supplies one (issue #72).
      switch (videoError)
      {
        case VideoError.Unknown:
        case VideoError.InvalidURL:
        case VideoError.PlayerError:
          var track = _controller.Track;
          return UrlUtils.IsYouTubeUrl(TrackUtils.GetUrl(track).Get())
              || TrackProviderUtils.IsYouTube(track);
        default:
          return false;
      }
    }

    private void UpdateLoadingView()
    {
      if (!string.IsNullOrEmpty(_siteMessage))
      {
        ShowErrorScreen();
        _statusMessageText.text = _siteMessage;
        SetErrorDetailsButtonShown(true);
        return;
      }
      if (Utilities.IsValid(_loadingIndicator)) _loadingIndicator.SetActive(_playbackLoading);
      if (Utilities.IsValid(_userUIAnimator)) _userUIAnimator.SetBool("Loading", _playbackLoading);
      if (Utilities.IsValid(_statusMessageText))
        _statusMessageText.text = GetTranslation(_waitingForStart ? "msg.waitingForStart" : "msg.videoLoading");
      SetErrorDetailsButtonShown(false);
      // UpdateUI and a retry after an error both come here.
      UpdateIdleScreenShown(false);
    }

    // The settings' About category (issue #341). UI Text wraps only at
    // spaces, so a Japanese line of the update log with an early space
    // broke there and left a stub of a line: spaces that do not break let
    // every line run to the edge.
    private void GenerateVersionView()
    {
      if (Utilities.IsValid(_versionDisplayText)) _versionDisplayText.text = $"KawaPlayer v{_controller.Version}";
      if (Utilities.IsValid(_updateLogText) && Utilities.IsValid(_updateLogTextAsset)) _updateLogText.text = _updateLogTextAsset.text.Replace(" ", " ");
    }

    private void UpdateIdleScreenView()
    {
      if (Utilities.IsValid(_idleScreenImage) && Utilities.IsValid(_idleScreenSprite)) _idleScreenImage.sprite = _idleScreenSprite;
    }

    // A video with no picture leaves the screen black while it plays, which
    // looks broken (issue #362), as SoundCloud and Mixcloud do. A second after
    // it starts, one with no size and no texture is taken to be sound only:
    // both, as a player on another platform may not tell its size, and a video
    // must never be covered. A texture that comes later ends it. Read at that
    // moment and not every frame (#356).
    private const float SoundOnlyCheckDelay = 1f;
    private bool _soundOnly;
    private bool _hasVideoTexture;
    private float _soundOnlyCheckAt;
    private bool _soundOnlyCheckWaiting;

    // A start while a check waits moves that check, so that a video never has
    // less than its second: its texture may not have come yet.
    private void RequestSoundOnlyCheck()
    {
      if (!Utilities.IsValid(_soundOnlyText)) return;
      _soundOnlyCheckAt = Time.time + SoundOnlyCheckDelay;
      if (_soundOnlyCheckWaiting) return;
      _soundOnlyCheckWaiting = true;
      SendCustomEventDelayedSeconds(nameof(_CheckSoundOnly), SoundOnlyCheckDelay);
    }

    public void _CheckSoundOnly()
    {
      _soundOnlyCheckWaiting = false;
      float left = _soundOnlyCheckAt - Time.time;
      if (left > 0f)
      {
        _soundOnlyCheckWaiting = true;
        SendCustomEventDelayedSeconds(nameof(_CheckSoundOnly), left);
        return;
      }
      PlayerHandler handler = _controller.ActiveHandler;
      SetSoundOnly(!_hasVideoTexture && !handler.IsStopped && !handler.IsLoading && !handler.IsError
        && handler.Type != VideoPlayerType.ImageViewer && handler.VideoWidth == 0);
    }

    private void SetSoundOnly(bool soundOnly)
    {
      if (soundOnly == _soundOnly) return;
      _soundOnly = soundOnly;
      if (Utilities.IsValid(_soundOnlyText)) _soundOnlyText.gameObject.SetActive(soundOnly);
    }

    // The idle screen shows while stopped, loading or showing an error, and
    // the logo and name over the default image. The loading icon and words,
    // and an error's message, are drawn where the name is (#332), so while
    // either shows, the logo and name give way and the background stays.
    private void UpdateIdleScreenShown(bool error)
    {
      bool message = error || _playbackLoading;
      if (Utilities.IsValid(_idleScreenLogo))
        _idleScreenLogo.SetActive(Utilities.IsValid(_idleScreenSprite) && _idleScreenSprite == _defaultIdleScreenSprite && !message);
      if (Utilities.IsValid(_idleScreenImage) && Utilities.IsValid(_idleScreenSprite))
        _idleScreenImage.gameObject.SetActive(message || _controller.Stopped);
    }

    // The player a URL entered next plays on, which is not always the one in
    // use: a picture from the tablet leaves the settings on AVPro.
    public void UpdatePlayerSelector()
    {
      var type = OfferedPlayerType();
      if (Utilities.IsValid(_avProPlayerToggle)) _avProPlayerToggle.SetIsOnWithoutNotify(type == VideoPlayerType.AVProVideoPlayer);
      if (Utilities.IsValid(_imageViewerToggle)) _imageViewerToggle.SetIsOnWithoutNotify(type == VideoPlayerType.ImageViewer);
    }

    #region Event Handlers

    // A track change sends several of these in a frame (stopped and ended,
    // then ready, played and started), each of which redrew the whole view
    // at once, on every UI, shown or not (#356). They mark it to be redrawn
    // in Update, once, and not until the UI is on, unless an error or
    // another redraw comes first.
    public override void AfterVideoReady()
    {
      ClearSiteMessage();
      RequestUpdateUI();
    }
    public override void AfterVideoStarted()
    {
      RequestUpdateUI();
      RequestSoundOnlyCheck();
    }
    public override void AfterTextureUpdated(Texture texture)
    {
      _hasVideoTexture = Utilities.IsValid(texture);
      if (_hasVideoTexture) SetSoundOnly(false);
    }
    public override void AfterVideoEnded() => RequestUpdateUI();
    public override void AfterVideoPlayed() => RequestUpdateUI();
    public override void AfterVideoPaused() => RequestUpdateUI();
    public override void AfterVideoStopped()
    {
      SetSoundOnly(false);
      ClearSiteMessage();
      RequestUpdateUI();
      RequestTracksRedraw();
    }
    public override void AfterVideoErrorOccurred(VideoError videoError)
    {
      // The error is drawn from this event, not from the controller, whose
      // player in use may already be the fallback, not in error. So the
      // redraw asked for before it is done first, as each event drew at once
      // before: left for Update, it put the loading words back over the error.
      SetSoundOnly(false);
      if (_uiUpdateWaiting) UpdateUI();
      ReadPlaybackState();
      UpdateErrorView(videoError);
      // Stop clears an error, so it stays pressable after one.
      UpdateControlsView();
      UpdateReloadButton();
    }
    public override void AfterPlayerHandlerChanged(VideoPlayerType playerType) => UpdateUI();
    public override void AfterTimeChanged(float time) => UpdateProgressView();
    public override void AfterLoopChanged(bool loop) => UpdatePlaybackView();
    public override void AfterRepeatChanged(ulong repeat) => UpdatePlaybackView();
    public override void AfterSpeedChanged(float speed) => UpdatePlaybackView();
    public override void AfterLocalDelayChanged(float localDelay) => UpdatePlaybackView();
    public override void AfterShufflePlayChanged(bool shufflePlay) => UpdatePlaybackView();
    public override void AfterTrackLoaded()
    {
      SetSoundOnly(false);
      ClearSiteMessage();
      RequestUpdateUI();
      RequestTracksRedraw();
    }
    public override void AfterTrackUpdated() => UpdateTrackView();
    public override void AfterVideoRetry()
    {
      SetSoundOnly(false);
      ReadPlaybackState();
      UpdateLoadingView();
      UpdateControlsView();
      UpdateReloadButton();
    }
    public override void AfterQueueUpdated()
    {
      if (Utilities.IsValid(_queueTabToggle) && _queueTabToggle.isOn) GeneratePlaylistTracks();
      // Next plays from the queue, so a track in it makes next pressable.
      UpdateControlsView();
    }
    public override void AfterHistoryUpdated()
    {
      if (Utilities.IsValid(_historyTabToggle) && _historyTabToggle.isOn) GeneratePlaylistTracks();
    }
    public override void AfterPlaylistsUpdated()
    {
      // A dynamic slot going from empty to filled (issue #88) changes both
      // the playlist list and, when that slot is the one on screen, the
      // track list under it. Going the other way drops the selection.
      ClearSelectionIfEmptied();
      GeneratePlaylistView();
      GeneratePlaylistTracks();
      // The card names the playing playlist and the place in it, which a
      // refresh (a new name or count) or a delete changes while the track
      // stays the same; back and next follow the place in it too.
      UpdateTrackView();
      UpdateControlsView();
      // The parts of this UI that show the world's playlists themselves
      // (the search, which says whether the one it shows is added).
      int len = _listeners.Length;
      for (int i = 0; i < len; i++)
        if (Utilities.IsValid(_listeners[i])) _listeners[i].SendCustomEvent(nameof(AfterPlaylistsUpdated));
    }
    // The playlist indexes can change without the track (deleting the
    // playlist that plays drops them), and reach this player apart from the
    // playlist's own sync, so the card, back and next follow every sync too.
    public override void AfterTrackSynced()
    {
      // A paused first snapshot may not produce a local play/pause event.
      if (_waitingForStart && !_controller.IsStarting) RequestUpdateUI();
      UpdateTrackView();
      UpdateControlsView();
    }
    public override void AfterVolumeChanged(float volume) => UpdateAudioView();
    public override void AfterMuteChanged(bool mute) => UpdateAudioView();
    public override void AfterMaxResolutionChanged(int maxResolution) => UpdateScreenView();
    public override void AfterMirrorFlipChanged(bool mirrorFlip) => UpdateScreenView();
    public override void AfterBrightnessChanged(float brightness) => UpdateScreenView();

    #endregion
  }
}
