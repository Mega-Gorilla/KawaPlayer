using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Components.Video;
using VRC.SDKBase;

namespace Yamadev.YamaStream.UI
{
  // The details of the last playback errors, for a viewer to send in when a
  // video will not play (issue #168). A button under the error message opens
  // them in the dialog. The fields are left untranslated, as in the image
  // app's details: they are for the developer the screenshot goes to. What
  // asks the viewer to send it, and where to, is translated.
  public partial class UIController
  {
    private const string ErrorContactUrl = "https://discord.gg/dxYEZWH66M";
    private const string VRChatLogPath = @"%USERPROFILE%\AppData\LocalLow\VRChat\VRChat\output_log_*.txt";

    [SerializeField, RegisterEvent(nameof(Button.onClick), nameof(ShowErrorDetails))] private Button _errorDetailsButton;
    [SerializeField] private Text _errorDetailsButtonLabel;

    // The Controller takes the error down before it tells the UI, so the
    // error this button is shown for is already in its log.
    private void SetErrorDetailsButtonShown(bool shown)
    {
      if (Utilities.IsValid(_errorDetailsButton)) _errorDetailsButton.gameObject.SetActive(shown);
    }

    private void UpdateErrorDetailsTranslation()
    {
      if (Utilities.IsValid(_errorDetailsButtonLabel)) _errorDetailsButtonLabel.text = GetTranslation("errorDetails.button");
    }

    // The contact address goes in the dialog's copy field, which stays in
    // view below the details however far they scroll.
    public void ShowErrorDetails()
    {
      if (!Utilities.IsValid(_modalDialog) || _controller.ErrorLogCount == 0) return;
      if (!_modalDialog.TryShow(GetTranslation("errorDetails.title"), BuildErrorDetails(), GetTranslation("button.close"), "", this, null, null)) return;
      _modalDialog.ShowCopyField(ErrorContactUrl, GetTranslation("button.copyUrl"));
    }

    // In the order a screenshot needs it: the dialog scrolls past its height,
    // so the request to send it and the latest error come first, and the
    // earlier errors and the log's place last. Where to send it is in the
    // copy field, outside the text.
    private string BuildErrorDetails()
    {
      int max = _controller.MaxErrorRetry;
      string text = GetTranslation("errorDetails.contact");

      text += $"\n\n#{_controller.GetErrorNumber(0)} · {_controller.GetErrorTime(0)} · {_controller.GetVideoError(0)}"
        + $"\nPlayer: {PlayerLabel(_controller.GetErrorPlayer(0))}, {AttemptLabel(_controller.GetErrorAttempt(0), max)} → "
        + (_controller.GetErrorWillRetry(0) ? $"next: {PlayerLabel(_controller.GetErrorNextPlayer(0))}, retry {_controller.GetErrorAttempt(0) + 1}/{max}" : "no more retries");
      string title = _controller.GetErrorTitle(0);
      if (!string.IsNullOrEmpty(title)) text += $"\nTrack: {title}";
      if (_controller.GetErrorTrackNumber(0) > 0) text += $"\nPlaylist: {_controller.GetErrorPlaylist(0)} #{_controller.GetErrorTrackNumber(0)}";
      text += $"\nURL: {_controller.GetErrorUrl(0)}";
      string detail = _controller.GetErrorDetail(0);
      if (!string.IsNullOrEmpty(detail)) text += $"\nDetail: {detail}";
      string reason = _controller.ErrorStays ? _controller.UnplayableReason : string.Empty;
      if (!string.IsNullOrEmpty(reason)) text += $"\nYouTube page: {reason}";
      text += "\n" + BuildErrorReportLine(max);
      text += BuildAccessDeniedNote();

      for (int i = 1; i < _controller.ErrorLogCount; i++)
      {
        text += (i == 1 ? "\n\n" : "\n") + $"#{_controller.GetErrorNumber(i)} · {_controller.GetErrorTime(i)} · {_controller.GetVideoError(i)} · {PlayerLabel(_controller.GetErrorPlayer(i))}, {AttemptLabel(_controller.GetErrorAttempt(i), max)}";
      }
#if !UNITY_ANDROID && !UNITY_IOS
      text += "\n\n" + GetTranslation("errorDetails.log").Replace("{0}", VRChatLogPath);
#endif
      return text;
    }

    // One line to quote when writing in, and to find the error in the log by
    // its number.
    private string BuildErrorReportLine(int max)
    {
      string players = PlayerLabel(_controller.GetErrorPlayer(0));
      if (_controller.GetErrorWillRetry(0) && _controller.GetErrorNextPlayer(0) != _controller.GetErrorPlayer(0)) players += "→" + PlayerLabel(_controller.GetErrorNextPlayer(0));
      string host = UrlUtils.GetHostFromUrl(_controller.GetErrorUrl(0));
      return $"KawaPlayer {_controller.Version} | #{_controller.GetErrorNumber(0)} {_controller.GetVideoError(0)} | {players} | retry {_controller.GetErrorAttempt(0)}/{max} | {(string.IsNullOrEmpty(host) ? "-" : host)} | {PlatformLabel()} | {_controller.MaxResolution}p";
    }

    // In Public and Group Public instances, a site VRChat does not trust
    // plays only when the world lists it in its Video Player Allowed Domains
    // (issue #225). Only the world's creator can change that list, so the
    // screen asks the viewer to turn on Allow Untrusted URLs and then to ask
    // the creator, and this tells the creator which domain to add. The list
    // is for the video players: a picture needs only Allow Untrusted URLs.
    private string BuildAccessDeniedNote()
    {
      if (_controller.GetVideoError(0) != VideoError.AccessDenied || _controller.GetErrorPlayer(0) == VideoPlayerType.ImageViewer) return string.Empty;
      string host = UrlUtils.GetHostFromUrl(_controller.GetErrorUrl(0));
      if (string.IsNullOrEmpty(host)) return string.Empty;
      return "\n\n" + GetTranslation("errorDetails.accessDenied").Replace("{0}", host);
    }

    private string AttemptLabel(int attempt, int max) => attempt == 0 ? "first try" : $"retry {attempt}/{max}";

    private string PlayerLabel(VideoPlayerType type)
    {
      switch (type)
      {
        case VideoPlayerType.UnityVideoPlayer: return "Unity";
        case VideoPlayerType.AVProVideoPlayer: return "AVPro";
        case VideoPlayerType.ImageViewer: return "Image";
        default: return type.GetString();
      }
    }

    private string PlatformLabel()
    {
      string platform;
#if UNITY_ANDROID
      platform = "Android";
#elif UNITY_IOS
      platform = "iOS";
#else
      platform = "PC";
#endif
      var player = Networking.LocalPlayer;
      return platform + (Utilities.IsValid(player) && player.IsUserInVR() ? " VR" : " Desktop");
    }
  }
}
