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
    // Seeks take time, and several asked for in a row are done one after the
    // other. Until the video has come to where it was moved to last, that is
    // where it is while it stands still, whatever place it gives meanwhile, and
    // while it plays as long as it gives the place it was at before.
    private bool _moving;
    private float _movedFrom;
    private float _movedTo;
    private float _movedAt;
    // In seconds of the video: how far from the place asked for a seek may end.
    private const float SEEK_MARGIN = 1f;
    private const float MAX_SPEED = 2f;

    // Ready and Error do not say which URL they are for, and Stop does not
    // call off VRChat's resolving of one: its video still opens, even after
    // the video asked for next. So one URL is with the video player at a
    // time, and the next goes to it once that one has been answered.
    private bool _loadInFlight;
    private string _inFlightUrl = string.Empty;
    private float _loadStartedAt;
    // VRChat gives a URL up to 25 s to resolve and then opens it as it is
    // (measured 2026-12). What has no answer after this long is opening, which
    // Stop does end, so another load can no longer be mistaken for it.
    private const float ANSWER_LIMIT = 30f;
    // Between that stop and the next load: an answer the old one still gave
    // as it was stopped comes while no load is in flight, and is ignored.
    private const float SETTLE_TIME = 0.5f;
    private float _settledAt;
    // VRChat turns some loads away within the call that asks for them
    // (RateLimited). That error is told a frame later, as every other answer
    // comes, once those who asked have heard that the load began (#361).
    private bool _asking;
    private int _refusal;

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

    public override bool IsPlaying
    {
      get
      {
        if (!Utilities.IsValid(_baseVideoPlayer)) return false;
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
        float time = _baseVideoPlayer.GetTime();
        SettleMove(time);
        return _moving && (!IsPlaying || time == _movedFrom) ? _movedTo : time;
      }
      set
      {
        if (!Utilities.IsValid(_baseVideoPlayer)) return;
        _movedFrom = _baseVideoPlayer.GetTime();
        _movedTo = value;
        _movedAt = UnityEngine.Time.time;
        _moving = true;
        _baseVideoPlayer.SetTime(value);
      }
    }

    // A video that plays has come to where it was moved to once it gives a
    // place that it can have played on to from there.
    private void SettleMove(float time)
    {
      if (!_moving || !IsPlaying || time == _movedFrom) return;
      float played = time - _movedTo;
      _moving = played < -SEEK_MARGIN || played > SEEK_MARGIN + (UnityEngine.Time.time - _movedAt) * MAX_SPEED;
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
      _loadInFlight = true;
      _inFlightUrl = url.Get();
      _loadStartedAt = UnityEngine.Time.time;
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
      if (_loadInFlight) SendCustomEventDelayedSeconds(nameof(_ReplaceUnansweredLoad), Mathf.Max(0f, _loadStartedAt + ANSWER_LIMIT - UnityEngine.Time.time));
      // Until then the load that follows the stop is still to come, and takes
      // this URL.
      else if (UnityEngine.Time.time >= _settledAt) BeginLoad();
    }

    private void BeginLoad()
    {
      if (Utilities.IsValid(_listener)) _listener.BeforeVideoLoad();
      _loadInFlight = true;
      _inFlightUrl = _loadedUrl.Get();
      _loadStartedAt = UnityEngine.Time.time;
      // No player can play an embed code, so VRChat is not asked (#361).
      if (UrlUtils.IsVimeoEmbedCode(_inFlightUrl))
      {
        Refuse(VideoError.InvalidURL);
        return;
      }
      _asking = true;
      _baseVideoPlayer.LoadURL(_loadedUrl);
      _asking = false;
    }

    private void Refuse(VideoError videoError)
    {
      _refusal = (int)videoError;
      SendCustomEventDelayedFrames(nameof(_ReportRefusal), 1);
    }

    // The load is still in flight: nothing else answers it, and no other
    // begins before it is answered.
    public void _ReportRefusal() => OnVideoError((VideoError)_refusal);

    // Takes the answer to the load in flight, and says whether it is for a URL
    // no longer wanted. The one wanted then loads, 5.1 s after that one did.
    private bool IsAnswerForAnother()
    {
      // Left over from a load given up, while the one wanted has yet to begin.
      if (!_loadInFlight) return _loading;
      _loadInFlight = false;
      if (!_loading || _inFlightUrl == _loadedUrl.Get()) return false;
      _baseVideoPlayer.Stop();
      float wait = _loadStartedAt + Controller.SAFETY_RETRY_INTERVAL - UnityEngine.Time.time;
      SendCustomEventDelayedSeconds(nameof(_LoadReplacement), Mathf.Max(0f, wait));
      return true;
    }

    public void _LoadReplacement()
    {
      if (!_loading || _loadInFlight) return;
      BeginLoad();
    }

    // Asked for by a track, or a ReSync (#232), that came while a load was in
    // flight, so one that is never answered does not hold them up for good. An
    // event left from an earlier load finds the time of this one still ahead.
    public void _ReplaceUnansweredLoad()
    {
      if (!_loading || !_loadInFlight || UnityEngine.Time.time < _loadStartedAt + ANSWER_LIMIT - Controller.DELAYED_EVENT_MARGIN) return;
      _loadInFlight = false;
      _baseVideoPlayer.Stop();
      _settledAt = UnityEngine.Time.time + SETTLE_TIME;
      SendCustomEventDelayedSeconds(nameof(_LoadReplacement), SETTLE_TIME);
    }

    public override void Play()
    {
      if (_stopped || IsPlaying || !Utilities.IsValid(_baseVideoPlayer)) return;
      // It plays on from where it was moved to, not from the place it gives now.
      _movedFrom = _baseVideoPlayer.GetTime();
      _baseVideoPlayer.Play();
      if (Utilities.IsValid(_listener)) _listener.AfterVideoPlayed();
    }

    public override void Pause()
    {
      if (_stopped || !IsPlaying || !Utilities.IsValid(_baseVideoPlayer)) return;
      SettleMove(_baseVideoPlayer.GetTime());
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

      // Not while a load is in flight: once its video is opening, a stop
      // would end it without an answer. It is stopped when it answers.
      if (!_loadInFlight) _baseVideoPlayer.Stop();
      _loadedUrl = VRCUrl.Empty;
      _moving = false;
      _loading = false;
      _stopped = true;
      _isError = false;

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
      if (IsAnswerForAnother()) return;
      _loading = false;
      if (_stopped)
      {
        _baseVideoPlayer.Stop();
        return;
      }

      // A video just ready tells its texture even when it is the one told
      // before (a player reuses its texture): since then, an error stopped
      // this player without telling, and the fallback player may have shown
      // its own and cleared the screens as it stopped.
      _textureNotified = false;
      _moving = false;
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
      _moving = false;
      if (Utilities.IsValid(_listener)) _listener.AfterVideoEnded();
    }

    public override void OnVideoError(VideoError videoError)
    {
      if (_asking)
      {
        Refuse(videoError);
        return;
      }
      if (IsAnswerForAnother() || _stopped) return;
      _loading = false;
      _stopped = true;
      _isError = true;
      if (Utilities.IsValid(_listener)) _listener.AfterVideoErrorOccurred(videoError);
    }

    public override void OnVideoLoop()
    {
      if (_stopped || _loading) return;
      _moving = false;
      if (Utilities.IsValid(_listener)) _listener.AfterVideoLooped();
    }
    #endregion
  }
}
