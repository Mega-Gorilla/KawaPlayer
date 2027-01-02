using UnityEngine;
using VRC.SDK3.Components.Video;
using VRC.SDK3.Video.Components.Base;
using VRC.SDKBase;
using VRC.Udon.Common.Enums;

namespace Yamadev.YamaStream
{
  [RequireComponent(typeof(Renderer))]
  [RequireComponent(typeof(BaseVRCVideoPlayer))]
  [RequireComponent(typeof(Animator))]
  public sealed class BaseVideoPlayerHandler : PlayerHandler
  {
    [SerializeField] private string _textureName = "_MainTex";
    [SerializeField] private bool _useMaterial;
    [SerializeField] private Material _blitMaterial;
    [SerializeField] private BaseVRCVideoPlayer _baseVideoPlayer;
    [SerializeField] private Animator _animator;
    private Renderer _renderer;
    private MaterialPropertyBlock _properties;
    private Texture _videoTexture;
    private RenderTexture _blitTexture;
    // The texture the listener last heard of. It hears of one only when it
    // changes, or when a video becomes ready (OnVideoReady forgets it): told
    // every frame, the controller passed the same texture on to every screen
    // and listener every frame (#356). Forgotten rather than cleared, so a
    // stop before the first texture still clears the screens.
    private Texture _notifiedTexture;
    private bool _textureNotified;
    private bool _stopped = true;
    private bool _isError;
    private bool _hasStarted;
    // VRChat turns away a load within 5 s of the last one, so one asked for
    // sooner waits here. It does not wait for the last one's answer, as VizVid
    // does not: the next track is there sooner. Stop does not call off
    // VRChat's resolving of a URL, and Ready and Error do not say which one
    // they are for, so the video of the track chosen before may come first,
    // and that of this one takes its place as it gets ready (#391).
    private bool _waiting;
    private float _loadStartedAt;
    // How many loads VRChat has yet to answer. Some are never answered, so the
    // count alone does not tell whose video gets ready.
    private int _unanswered;
    // An answer not there this long after the last load began is taken for
    // lost. The latest seen in VRChat came after 47 s.
    private const float ANSWER_LIMIT = 60f;
    private float AnswersUntil => _loadStartedAt + ANSWER_LIMIT;
    // The URL asked for last, and whether it was the one before as well, as
    // for a ReSync.
    private string _askedUrl = string.Empty;
    private bool _askedAgain;
    // Whether a load for another URL was unanswered as this one was first
    // asked for. Asking again keeps that until a video has got ready for it:
    // from then on, two that get ready may both be its own.
    private bool _urlChanged;
    // Whether a load for another URL may still be unanswered, however often
    // this one was asked for since.
    private bool _otherUnanswered;
    // How many videos have got ready for this URL, and the length of the last
    // one that did, for this URL or another.
    private int _opened;
    private float _readyLength;
    private bool _tookPlace;
    private bool _mayBeAnother;
    // VRChat turns some loads away within the call that asks for them
    // (RateLimited). That error is told a frame later, as every other answer
    // comes, once those who asked have heard that the load began (#361).
    private bool _asking;
    private bool _refused;
    private int _refusal;

    // Unity Video Player stands still at times when a video that has just got
    // ready is moved twice within about 0.1 s.
    private const float SETTLE_TIME = 1f;
    // Played after its end, Unity Video Player starts from the beginning even
    // when it was moved just before, and at times tells of its end once more a
    // frame later. Once it plays, it takes the move.
    private const float RESUME_TIME = 0.1f;
    // Moved to its end while it shows its last picture, Unity Video Player
    // stands there and never tells its end: the next track does not come. This
    // is as long as a picture of 10 a second.
    private const float LAST_PICTURES = 0.1f;
    private bool _atEnd;
    private bool _movedFromEnd;
    private float _movesLostUntil;
    private float _placeAgainAt;
    private float _readyAt = -SETTLE_TIME;

    private void Start()
    {
      if (!Utilities.IsValid(_baseVideoPlayer)) _baseVideoPlayer = GetComponent<BaseVRCVideoPlayer>();
      if (!Utilities.IsValid(_animator)) _animator = GetComponent<Animator>();
      _animator.Rebind();
      if (!Utilities.IsValid(_renderer)) _renderer = GetComponent<Renderer>();
      _properties = new MaterialPropertyBlock();
    }

    protected override bool IsValidUrl(VRCUrl url)
    {
      if (!Utilities.IsValid(url)) return false;
      if (UrlUtils.IsVimeoEmbedCode(url.Get())) return true;
      if (_type != VideoPlayerType.AVProVideoPlayer) return base.IsValidUrl(url);
      string u = url.Get().ToLower();
      return u.StartsWith("http://") || u.StartsWith("https://")
        || u.StartsWith("rtsp://") || u.StartsWith("rtspt://") || u.StartsWith("rtspu://")
        || u.StartsWith("rtmp://") || u.StartsWith("rtmps://") || u.StartsWith("rtsps://");
    }

    private void Update()
    {
      if (!Utilities.IsValid(_renderer) || _stopped || _loading) return;
      if (_useMaterial) _videoTexture = _renderer.sharedMaterial.GetTexture(_textureName);
      else
      {
        _renderer.GetPropertyBlock(_properties);
        _videoTexture = _properties.GetTexture(_textureName);
      }

      if (!Utilities.IsValid(_videoTexture))
      {
        NotifyTexture(null);
        return;
      }

#if UNITY_STANDALONE_WIN
      if (_type == VideoPlayerType.AVProVideoPlayer)
      {
        SendCustomEventDelayedFrames(nameof(BlitLastUpdate), 0, EventTiming.LateUpdate);
        return;
      }
#endif

      NotifyTexture(_videoTexture);
    }

    private void NotifyTexture(Texture texture)
    {
      if (_textureNotified && texture == _notifiedTexture) return;
      _textureNotified = true;
      _notifiedTexture = texture;
      if (Utilities.IsValid(_listener)) _listener.AfterTextureUpdated(texture);
    }

    public override bool IsLoading => _loading;

    // A stopped player is not asked: Udon still runs for a moment after AVPro
    // has shut down as VRChat closes, and asking it then throws (issue #390).
    public override bool IsPlaying
    {
      get
      {
        if (_stopped || !Utilities.IsValid(_baseVideoPlayer)) return false;
        return _baseVideoPlayer.IsPlaying;
      }
    }

    public override bool IsPaused
    {
      get
      {
        if (_stopped || _loading) return false;
        return !IsPlaying;
      }
    }

    public override bool IsStopped => _stopped;

    public override bool HasStarted => _hasStarted;

    public override bool TookPlace => _tookPlace;
    public override bool MayBeAnother => _mayBeAnother;
    public override bool OpenedFirst => _opened == 1;

    public override float GivesWayUntil => _otherUnanswered && _unanswered > 0 ? AnswersUntil : 0f;

    public override bool AtEnd => _atEnd;

    public override bool MovedFromEnd => _movedFromEnd;

    public override float MovesLostUntil => _movesLostUntil;

    public override float PlaceAgainAt => _placeAgainAt;

    public override float LastPictures => _type == VideoPlayerType.UnityVideoPlayer ? LAST_PICTURES : 0f;

    public override void DropEnd()
    {
      _atEnd = false;
      _movedFromEnd = false;
    }

    private void ForgetPlace()
    {
      DropEnd();
      _movesLostUntil = 0f;
      _placeAgainAt = 0f;
    }

    public override bool IsError => _isError;

    public override bool Loop
    {
      get
      {
        if (!Utilities.IsValid(_baseVideoPlayer)) return false;
        return _baseVideoPlayer.Loop;
      }
      set
      {
        if (!Utilities.IsValid(_baseVideoPlayer)) return;
        _baseVideoPlayer.Loop = value;
      }
    }

    public override float Speed
    {
      get => _speed;
      set
      {
        if (!Utilities.IsValid(_animator)) return;
        _speed = value;
        _animator.SetFloat("Speed", _speed);
        _animator.Update(0f);
      }
    }

    public override bool IsReady
    {
      get
      {
        if (!Utilities.IsValid(_baseVideoPlayer)) return false;
        return _baseVideoPlayer.IsReady;
      }
    }

    public override int VideoWidth
    {
      get
      {
        if (!Utilities.IsValid(_baseVideoPlayer)) return 0;
        return _baseVideoPlayer.VideoWidth;
      }
    }

    public override int VideoHeight
    {
      get
      {
        if (!Utilities.IsValid(_baseVideoPlayer)) return 0;
        return _baseVideoPlayer.VideoHeight;
      }
    }

    public override int MaxResolution
    {
      set
      {
        if (!Utilities.IsValid(_animator)) return;
        _animator.SetFloat("Resolution", value / 4320f);
        _animator.Update(0f);
      }
    }

    public override float Time
    {
      get
      {
        if (!Utilities.IsValid(_baseVideoPlayer)) return 0;
        return _baseVideoPlayer.GetTime();
      }
      set
      {
        if (!Utilities.IsValid(_baseVideoPlayer)) return;
        _baseVideoPlayer.SetTime(value);
        if (_atEnd || _movedFromEnd)
        {
          _atEnd = value >= Duration;
          _movedFromEnd = !_atEnd;
        }
        if (UnityEngine.Time.time - _readyAt < SETTLE_TIME) _movesLostUntil = UnityEngine.Time.time + SETTLE_TIME;
      }
    }

    public override float Duration
    {
      get
      {
        if (!Utilities.IsValid(_baseVideoPlayer)) return 0;
        return _baseVideoPlayer.GetDuration();
      }
    }

    public override bool IsLive => float.IsInfinity(Duration);

    public override void PlayUrl(VRCUrl url)
    {
      if (!Utilities.IsValid(_baseVideoPlayer)) return;

      _baseVideoPlayer.PlayURL(url);
      _waiting = false;
      _refused = false;
      MarkLoadStarted();
      _loadedUrl = url;
      _stopped = false;
      _loading = true;
      _isError = false;
    }

    public override void LoadUrl(VRCUrl url)
    {
      if (!Utilities.IsValid(_baseVideoPlayer)) return;

      _loadedUrl = url;
      _stopped = false;
      _loading = true;
      _isError = false;
      _hasStarted = false;
      _refused = false;
      _waiting = true;
      float wait = LoadsFrom - UnityEngine.Time.time;
      // No player can play an embed code, so VRChat is not asked (#361).
      if (wait <= 0f || UrlUtils.IsVimeoEmbedCode(url.Get())) BeginLoad();
      else SendCustomEventDelayedSeconds(nameof(_BeginWaitingLoad), wait);
    }

    // An event left from an earlier wait finds none, or the time of this one
    // still ahead.
    public void _BeginWaitingLoad()
    {
      if (!_waiting || UnityEngine.Time.time < LoadsFrom - Controller.DELAYED_EVENT_MARGIN) return;
      BeginLoad();
    }

    private void BeginLoad()
    {
      _waiting = false;
      ForgetPlace();
      if (Utilities.IsValid(_listener)) _listener.BeforeVideoLoad();
      if (UrlUtils.IsVimeoEmbedCode(_loadedUrl.Get()))
      {
        Refuse(VideoError.InvalidURL);
        return;
      }
      CountAsked(_loadedUrl.Get());
      MarkLoadStarted();
      _asking = true;
      _baseVideoPlayer.LoadURL(_loadedUrl);
      _asking = false;
    }

    private void MarkLoadStarted()
    {
      _loadStartedAt = UnityEngine.Time.time;
      LoadsFrom = _loadStartedAt + Controller.SAFETY_RETRY_INTERVAL;
    }

    private void Refuse(VideoError videoError)
    {
      _refused = true;
      _refusal = (int)videoError;
      SendCustomEventDelayedFrames(nameof(_ReportRefusal), 1);
    }

    // Only if that load is still the one wanted: it may have been stopped, or
    // another asked for, in the frame it waited.
    public void _ReportRefusal()
    {
      if (!_refused) return;
      _refused = false;
      Fail((VideoError)_refusal);
    }

    private void Fail(VideoError videoError)
    {
      if (_stopped || _waiting) return;
      // The video of the track chosen before may be playing by now.
      if (IsPlaying) _baseVideoPlayer.Stop();
      _loading = false;
      _stopped = true;
      _isError = true;
      ForgetPlace();
      if (Utilities.IsValid(_listener)) _listener.AfterVideoErrorOccurred(videoError);
    }

    private void CountAsked(string url)
    {
      if (UnityEngine.Time.time >= AnswersUntil) _unanswered = 0;
      _askedAgain = url == _askedUrl;
      if (!_askedAgain)
      {
        _askedUrl = url;
        _urlChanged = _unanswered > 0;
        _opened = 0;
      }
      else if (_opened > 0) _urlChanged = false;
      _otherUnanswered = _unanswered > 0 && (!_askedAgain || _otherUnanswered);
      _unanswered++;
    }

    // Whether a load was still to be answered: AVPro can open a live stream
    // anew by itself, which answers none.
    private bool CountAnswer()
    {
      if (_unanswered == 0) return false;
      _unanswered--;
      return true;
    }

    // One that is still opening is played once it is ready: AVPro, played
    // before, never tells that it is.
    public override void Play()
    {
      if (_stopped || IsPlaying || !IsReady) return;
      bool again = _type == VideoPlayerType.UnityVideoPlayer && _movedFromEnd;
      _baseVideoPlayer.Play();
      _placeAgainAt = again ? UnityEngine.Time.time + RESUME_TIME : 0f;
      if (again) _movesLostUntil = _placeAgainAt;
      DropEnd();
      if (Utilities.IsValid(_listener)) _listener.AfterVideoPlayed();
    }

    public override void Pause()
    {
      if (_stopped || !IsPlaying || !Utilities.IsValid(_baseVideoPlayer)) return;
      _baseVideoPlayer.Pause();
      if (Utilities.IsValid(_listener)) _listener.AfterVideoPaused();
    }

    public override void Stop()
    {
      if (!Utilities.IsValid(_baseVideoPlayer)) return;
      if (_stopped)
      {
        _isError = false;
        return;
      }

      _baseVideoPlayer.Stop();
      _waiting = false;
      _refused = false;
      _loadedUrl = VRCUrl.Empty;
      _loading = false;
      _stopped = true;
      _isError = false;
      ForgetPlace();

      if (!Utilities.IsValid(_videoTexture) && Utilities.IsValid(_blitTexture))
      {
        _blitTexture.Release();
        _blitTexture = null;
      }

      if (Utilities.IsValid(_listener)) _listener.BeforeVideoStop();
      NotifyTexture(null);
      if (Utilities.IsValid(_listener)) _listener.AfterVideoStopped();
    }

    public override Texture Texture => _blitTexture ?? _videoTexture;

    public void BlitLastUpdate()
    {
      if (!Utilities.IsValid(_videoTexture))
      {
        NotifyTexture(null);
        return;
      }

      var width = _videoTexture.width;
      var height = _videoTexture.height;
      if (!Utilities.IsValid(_blitTexture) || _blitTexture.width != width || _blitTexture.height != height)
      {
        if (Utilities.IsValid(_blitTexture)) _blitTexture.Release();
        _blitTexture = VRCRenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB64, RenderTextureReadWrite.sRGB, 1);
        _blitTexture.filterMode = FilterMode.Bilinear;
        _blitTexture.wrapMode = TextureWrapMode.Clamp;
      }

      VRCGraphics.Blit(_videoTexture, _blitTexture, _blitMaterial);
      NotifyTexture(_blitTexture);
    }

    #region VRChat Video Events
    public override void OnVideoReady()
    {
      bool answers = CountAnswer();
      // A URL that was still resolving as its track was stopped, or replaced
      // by one that has yet to load.
      if (_stopped || _waiting)
      {
        _baseVideoPlayer.Stop();
        return;
      }
      // Asked for twice, one just as long as the last is the same video again.
      float length = Duration;
      _tookPlace = answers && !_loading && _urlChanged && !(_askedAgain && length == _readyLength);
      // Loaded anew once a live stream is over, its URL may give a recording,
      // which is no other video.
      _mayBeAnother = answers && _otherUnanswered && !float.IsInfinity(_readyLength);
      _opened++;
      _readyLength = length;
      _loading = false;
      _hasStarted = false;
      ForgetPlace();
      _readyAt = UnityEngine.Time.time;

      // A video just ready tells its texture even when it is the one told
      // before (a player reuses its texture): since then, an error stopped
      // this player without telling, and the fallback player may have shown
      // its own and cleared the screens as it stopped.
      _textureNotified = false;
      if (Utilities.IsValid(_listener)) _listener.AfterVideoReady();
    }

    public override void OnVideoStart()
    {
      if (_stopped || _loading) return;
      _hasStarted = true;
      if (Utilities.IsValid(_listener)) _listener.AfterVideoStarted();
    }

    public override void OnVideoEnd()
    {
      if (_stopped || _loading || IsLive || Duration == 0) return;
      // The end from before it was moved back: a video that stands ends no more.
      if (_movedFromEnd && !IsPlaying) return;
      ForgetPlace();
      _atEnd = true;
      if (Utilities.IsValid(_listener)) _listener.AfterVideoEnded();
    }

    public override void OnVideoError(VideoError videoError)
    {
      CountAnswer();
      if (_asking) Refuse(videoError);
      else Fail(videoError);
    }

    public override void OnVideoLoop()
    {
      if (_stopped || _loading) return;
      if (Utilities.IsValid(_listener)) _listener.AfterVideoLooped();
    }
    #endregion
  }
}
