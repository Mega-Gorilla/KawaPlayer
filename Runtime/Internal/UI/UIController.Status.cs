using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Components.Video;
using VRC.SDKBase;

namespace Yamadev.YamaStream.UI
{
  // What the screen shows in its middle while a video loads, is retried or
  // reloaded, or has failed (issue #384): the loading icon, a line on what is
  // done, a smaller one on why, and an error's message with its Details.
  //
  // While a retry is to come, an error is not shown as one: the screen says
  // the video is loaded again and which retry that is, and shows the error
  // only once the last retry has failed too. Before, the error and the
  // loading words took turns, up to five times, which read as failing.
  //
  // Drawn from the controller's state when the video's state changes, and
  // once a second while a retry waits, never each frame (#356).
  public partial class UIController
  {
    // The icon in its own colour, yellow while a track whose provider is
    // YouTube is retried, red while an error shows. Neither has a
    // role in the palette, so they are the same in every colour set, as the
    // global reload button's cross is.
    private const int IconOwnColor = 0;
    private const int IconRetry = 1;
    private const int IconError = 2;
    private Color _loadingIconColor;
    private bool _loadingIconColorKept;

    // The latest error, and the try it came on (0 for the first load). It
    // shows as an error once no retry is to come.
    private int _lastError = -1;
    private int _lastErrorAttempt;
    private bool _errorShown;

    // The retry's countdown, redrawn as the whole seconds left change.
    private bool _retryCountdownWaiting;
    private float _retryCountdownDue;

    private void UpdateStatusView()
    {
      if (!Utilities.IsValid(_controller)) return;
      if (_errorShown)
      {
        DrawError();
        return;
      }
      if (_controller.RetryWaiting)
      {
        // A retry due at once (its error came 5.1 s after the load) is shown
        // as loading: a countdown would flash for a frame.
        DrawRetry(_controller.RetryAt - Time.time >= 0.5f);
        return;
      }
      if (_controller.IsLoading)
      {
        if (_controller.RetryNumber > 0) DrawRetry(false);
        else DrawLoading();
        return;
      }
      HideStatus();
    }

    // A track's first load, or a reload someone asked for, which says why.
    private void DrawLoading()
    {
      string subject = LoadSubject();
      string text;
      if (_controller.IsRequestedReload)
      {
        text = AddLine(GetTranslation("msg.reloading").Replace("{0}", subject), GetTranslation(_controller.ReloadReason));
      }
      else text = GetTranslation("msg.loading").Replace("{0}", subject);
      ShowStatus(text, true, IconOwnColor, false);
    }

    // A retry waiting, with the seconds to it, or loading. The player it uses
    // is not named: that it is another way of playing is all a viewer can
    // tell apart. The Details stay for the error.
    private void DrawRetry(bool waiting)
    {
      int number = _controller.RetryNumber;
      int max = _controller.MaxErrorRetry;
      object[] track = _controller.Track;
      string count;
      if (waiting) count = GetTranslation("msg.retryCountdown").Replace("{0}", RetrySecondsLeft().ToString()).Replace("{1}", number.ToString()).Replace("{2}", max.ToString());
      else count = GetTranslation(TrackProviderUtils.IsYouTubeTrack(track) ? "msg.retrySlow" : "msg.retryCount").Replace("{0}", number.ToString()).Replace("{1}", max.ToString());

      string text;
      if (!string.IsNullOrEmpty(_siteMessage))
      {
        // A site not supported says so from its first failure (#361), as a
        // retry seldom helps, with the count under it, unless the URL to copy
        // instead takes that room.
        text = _siteMessage;
        if (string.IsNullOrEmpty(_errorCopyUrl)) text = AddLine(text, count);
      }
      else
      {
        bool otherWay = _controller.RetryOnOtherPlayer;
        string key = waiting ? (otherWay ? "msg.retryWaitOtherWay" : "msg.retryWait") : (otherWay ? "msg.retryLoadingOtherWay" : "msg.retryLoading");
        text = AddDots(AddLine(GetTranslation(key).Replace("{0}", LoadSubject()), count), number, max, false);
      }
      text = AddLine(text, GetTranslation(_controller.MergedReloadReason));

      // Yellow sets a track whose provider is YouTube, loaded again after an
      // error, apart from any other load; it says nothing of why it failed.
      ShowStatus(text, true, TrackProviderUtils.IsYouTube(track) ? IconRetry : IconOwnColor, false);
      UpdateErrorCopyField();
      if (waiting && Utilities.IsValid(_statusMessageText)) ScheduleRetryCountdown();
    }

    private int RetrySecondsLeft() => Mathf.Max(1, Mathf.CeilToInt(_controller.RetryAt - Time.time));

    // A UI switched off misses its tick, so one long overdue is scheduled
    // again.
    private void ScheduleRetryCountdown()
    {
      if (_retryCountdownWaiting && Time.time < _retryCountdownDue + 1f) return;
      float left = _controller.RetryAt - Time.time;
      float delay = left - (Mathf.Ceil(left) - 1f) + 0.02f;
      _retryCountdownWaiting = true;
      _retryCountdownDue = Time.time + delay;
      SendCustomEventDelayedSeconds(nameof(_TickRetryCountdown), delay);
    }

    public void _TickRetryCountdown()
    {
      _retryCountdownWaiting = false;
      if (_errorShown || !Utilities.IsValid(_controller) || !_controller.RetryWaiting) return;
      UpdateStatusView();
    }

    // After the retries, the screen has room for one line under the title
    // (three over the Details, #361): what to do about it when there is a
    // hint, else what went wrong, then that the retries are over.
    private void DrawError()
    {
      VideoError videoError = (VideoError)_lastError;
      bool retried = _lastErrorAttempt > 0;
      string text;
      if (!string.IsNullOrEmpty(_siteMessage)) text = _siteMessage;
      else
      {
        string message = GetErrorMessage(videoError);
        int lineEnd = message.IndexOf('\n');
        string description = lineEnd < 0 ? string.Empty : message.Substring(lineEnd + 1);
        string hint = GetErrorHint(videoError);
        text = lineEnd < 0 ? message : message.Substring(0, lineEnd);
        if (retried) text = AddLine(text, string.IsNullOrEmpty(hint) ? description : hint);
        else text = AddLine(AddLine(text, description), hint);
      }
      if (retried && string.IsNullOrEmpty(_errorCopyUrl))
      {
        text = AddDots(AddLine(text, GetTranslation("msg.retriesExhausted").Replace("{0}", _lastErrorAttempt.ToString())), _lastErrorAttempt, _controller.MaxErrorRetry, true);
      }
      ShowStatus(text, false, IconError, true);
      UpdateErrorCopyField();
    }

    private string GetErrorMessage(VideoError videoError)
    {
      switch (videoError)
      {
        case VideoError.Unknown: return GetTranslation("error.unknown");
        case VideoError.InvalidURL: return GetTranslation("error.invalidUrl");
        case VideoError.AccessDenied: return GetTranslation("error.accessDenied");
        case VideoError.RateLimited: return GetTranslation("error.rateLimited");
        case VideoError.PlayerError: return GetTranslation("error.playerError");
        default: return string.Empty;
      }
    }

    private void ShowStatus(string text, bool loading, int icon, bool details)
    {
      if (Utilities.IsValid(_loadingIndicator)) _loadingIndicator.SetActive(true);
      if (Utilities.IsValid(_userUIAnimator)) _userUIAnimator.SetBool("Loading", loading);
      if (Utilities.IsValid(_statusMessageText)) _statusMessageText.text = text;
      SetLoadingIconColor(icon);
      SetErrorDetailsButtonShown(details);
      UpdateIdleScreenShown(true);
    }

    private void HideStatus()
    {
      if (Utilities.IsValid(_loadingIndicator)) _loadingIndicator.SetActive(false);
      if (Utilities.IsValid(_userUIAnimator)) _userUIAnimator.SetBool("Loading", false);
      SetLoadingIconColor(IconOwnColor);
      SetErrorDetailsButtonShown(false);
      UpdateIdleScreenShown(false);
    }

    // Its own colour is the palette's, set when the world is built, so it is
    // taken before the icon is first coloured.
    private void SetLoadingIconColor(int icon)
    {
      if (!Utilities.IsValid(_loadingIcon)) return;
      if (!_loadingIconColorKept)
      {
        _loadingIconColor = _loadingIcon.color;
        _loadingIconColorKept = true;
      }
      // The same colour set again marks nothing to redraw.
      _loadingIcon.color = icon == IconError ? new Color(1f, 0.271f, 0.271f, 1f) : icon == IconRetry ? new Color(1f, 0.769f, 0.251f, 1f) : _loadingIconColor;
    }

    // "YouTube の動画", "動画" or "画像": what each line about a load names.
    // A track whose URL names no site may name it by its provider; the site
    // that handed it out is not named.
    private string LoadSubject()
    {
      if (_controller.Handler.Type == VideoPlayerType.ImageViewer) return GetTranslation("msg.subjectImage");
      object[] track = _controller.Track;
      string site = TrackProviderUtils.IsYouTube(track) ? "site.youtube" : UrlUtils.GetSiteKey(TrackUtils.GetUrl(track).Get());
      if (string.IsNullOrEmpty(site)) return GetTranslation("msg.subjectVideo");
      return GetTranslation("msg.subjectSite").Replace("{0}", GetTranslation(site));
    }

    // The lines under the first are smaller. A translation missing, or a
    // module's key not merged in, adds no empty line.
    private string AddLine(string text, string line)
    {
      if (string.IsNullOrEmpty(line)) return text;
      int size = Utilities.IsValid(_statusMessageText) ? Mathf.RoundToInt(_statusMessageText.fontSize * 0.8f) : 0;
      return size > 0 ? $"{text}\n<size={size}>{line}</size>" : $"{text}\n{line}";
    }

    // A dot for each retry, those used filled; grey once they are over.
    private string AddDots(string text, int used, int max, bool over)
    {
      if (max <= 0 || !Utilities.IsValid(_statusMessageText)) return text;
      string dots = string.Empty;
      for (int i = 0; i < max; i++) dots += i == 0 ? (i < used ? "●" : "○") : (i < used ? " ●" : " ○");
      if (over) dots = $"<color=#8A8F99>{dots}</color>";
      return $"{text}\n<size={Mathf.RoundToInt(_statusMessageText.fontSize * 0.7f)}>{dots}</size>";
    }

    private void ForgetError()
    {
      _lastError = -1;
      _lastErrorAttempt = 0;
      _errorShown = false;
    }

    // From the controller, when the retry changed with no event of its own: a
    // reload left to it, or a retry given up, whose error then stays.
    public void _OnRetryChanged()
    {
      if (!Utilities.IsValid(_controller)) return;
      if (_lastError >= 0 && !_controller.RetryWaiting && !_controller.IsLoading) _errorShown = true;
      ReadPlaybackState();
      UpdateStatusView();
      UpdateControlsView();
      UpdateReloadButton();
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
    // gets ready, or another kind of error comes: it shows through the
    // retries, and the field being copied from with it.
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
    // that names no site gets the common one).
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
      // limit, so those get no hint. A YouTube URL is told by its host, and
      // a track whose URL names no site by the provider in its extension,
      // when it has one (issue #72).
      switch (videoError)
      {
        case VideoError.Unknown:
        case VideoError.InvalidURL:
        case VideoError.PlayerError:
          return TrackProviderUtils.IsYouTubeTrack(_controller.Track);
        default:
          return false;
      }
    }
  }
}
