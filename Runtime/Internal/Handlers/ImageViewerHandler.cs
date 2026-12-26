using UnityEngine;
using VRC.SDK3.Components.Video;
using VRC.SDK3.Image;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

namespace Yamadev.YamaStream
{
  public class ImageViewerHandler : PlayerHandler
  {
    private Texture _texture;
    private bool _isReady;
    private bool _isPlaying;
    private bool _loop;
    private bool _playImmediately;
    private bool _isError;
    private string _errorDetail = string.Empty;
    private VRCImageDownloader _imageDownloader;

    // The downloader holds every picture it fetched, and the copies live on
    // the graphics card. Stop lets them go; a picture still up when the world
    // closes goes with the player, as in the tablet's image app (issue #266).
    private void OnDestroy()
    {
      if (Utilities.IsValid(_imageDownloader)) _imageDownloader.Dispose();
    }

    public override bool IsLoading => _loading;

    public override bool IsPlaying => _isPlaying;

    public override bool IsPaused
    {
      get
      {
        if (!_isReady || _loading) return false;
        return !_isPlaying;
      }
    }

    public override bool IsStopped => !_isReady && !_loading;

    // A picture is there at once, and nothing tells of its start.
    public override bool HasStarted => _isReady;

    public override bool IsError => _isError;

    // The downloader's own error and message: the VideoError it maps to
    // folds several of them together (InvalidImage becomes Unknown).
    public override string ErrorDetail => _errorDetail;

    // Made when a picture is first asked for, and again after Stop.
    public VRCImageDownloader ImageDownloader
    {
      get
      {
        if (!Utilities.IsValid(_imageDownloader))
        {
          _imageDownloader = new VRCImageDownloader();
        }
        return _imageDownloader;
      }
    }

    public override bool Loop
    {
      get => _loop;
      set => _loop = value;
    }

    public override float Speed => 1f;

    public override bool IsReady => _isReady;

    public override int VideoWidth
    {
      get
      {
        if (!Utilities.IsValid(_texture)) return 0;
        return _texture.width;
      }
    }

    public override int VideoHeight
    {
      get
      {
        if (!Utilities.IsValid(_texture)) return 0;
        return _texture.height;
      }
    }

    public override void PlayUrl(VRCUrl url)
    {
      ImageDownloader.DownloadImage(url, null, (IUdonEventReceiver)this);
      _loadedUrl = url;
      _playImmediately = true;
      _loading = true;
      _isError = false;
      _errorDetail = string.Empty;
    }

    public override void LoadUrl(VRCUrl url)
    {
      if (Utilities.IsValid(_listener)) _listener.BeforeVideoLoad();
      ImageDownloader.DownloadImage(url, null, (IUdonEventReceiver)this);
      _loadedUrl = url;
      _playImmediately = false;
      _loading = true;
      _isError = false;
      _errorDetail = string.Empty;
    }

    public override void Play()
    {
      if (_isPlaying) return;
      _isPlaying = true;
      if (Utilities.IsValid(_listener)) _listener.AfterVideoPlayed();
    }

    public override void Pause()
    {
      if (!_isPlaying) return;
      _isPlaying = false;
      if (Utilities.IsValid(_listener)) _listener.AfterVideoPaused();
    }

    public override void Stop()
    {
      // Stopped already, as after an error: cleared, but not told again.
      bool stopped = IsStopped;
      _isReady = false;
      _loadedUrl = VRCUrl.Empty;
      _loading = false;
      _isPlaying = false;
      _isError = false;
      _texture = null;
      if (Utilities.IsValid(_imageDownloader))
      {
        _imageDownloader.Dispose();
        _imageDownloader = null;
      }
      if (stopped || !Utilities.IsValid(_listener)) return;
      _listener.BeforeVideoStop();
      _listener.AfterTextureUpdated(null);
      _listener.AfterVideoStopped();
    }

    public override Texture Texture => _texture;

    public override void OnImageLoadSuccess(IVRCImageDownload result)
    {
      if (!result.Url.Equals(_loadedUrl)) return;

      _texture = result.Result;
      _isReady = true;
      _loading = false;
      if (Utilities.IsValid(_listener)) _listener.AfterVideoReady();
      if (_playImmediately)
      {
        Play();
        if (Utilities.IsValid(_listener)) _listener.AfterVideoStarted();
      }
      if (Utilities.IsValid(_listener)) _listener.AfterTextureUpdated(_texture);
    }

    public override void OnImageLoadError(IVRCImageDownload result)
    {
      if (!result.Url.Equals(_loadedUrl)) return;

      _loading = false;
      _isError = true;
      _errorDetail = result.Error.ToString() + ": " + result.ErrorMessage;
      VideoError videoError;
      switch (result.Error)
      {
        case VRCImageDownloadError.AccessDenied:
          videoError = VideoError.AccessDenied;
          break;
        case VRCImageDownloadError.InvalidURL:
          videoError = VideoError.InvalidURL;
          break;
        case VRCImageDownloadError.DownloadError:
          videoError = VideoError.PlayerError;
          break;
        case VRCImageDownloadError.TooManyRequests:
          videoError = VideoError.RateLimited;
          break;
        default:
          videoError = VideoError.Unknown;
          break;
      }
      if (Utilities.IsValid(_listener)) _listener.AfterVideoErrorOccurred(videoError);
    }
  }
}