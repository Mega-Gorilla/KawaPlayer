using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;

namespace Yamadev.YamaStream.UI
{
  public partial class UIController
  {
    [SerializeField, HideInInspector] private GameObject _recoveryPanel;
    [SerializeField, HideInInspector] private Text _recoveryMessage;
    [SerializeField, HideInInspector] private RectTransform _recoveryFill;
    [SerializeField, HideInInspector, RegisterEvent(nameof(Button.onClick), nameof(_RecoveryAction))]
    private Button _recoveryAction;
    [SerializeField, HideInInspector] private Text _recoveryActionLabel;
    [SerializeField, HideInInspector, RegisterEvent(nameof(Button.onClick), nameof(ShowErrorDetails))]
    private Button _recoveryDetails;
    [SerializeField, HideInInspector] private Text _recoveryDetailsLabel;
    [SerializeField, HideInInspector, RegisterEvent(nameof(Button.onClick), nameof(_MorePlayingNames))]
    private Button _recoveryRoster;
    [SerializeField, HideInInspector] private Text _recoveryRosterLabel;
    private bool _showingSkip;
    private bool _countingDown;
    private int _rosterPage;
    private int _shownSeconds;
    private float _nextRecoveryTick;

    public void _RefreshRecovery()
    {
      if (Utilities.IsValid(_recoveryPanel)) RequestUpdateUI();
    }

    public void _RecoveryAction()
    {
      if (_showingSkip)
      {
        if (_controller.SkipAnnounced) Forward();
      }
      else if (_controller.WaitingToRetry || _controller.FailedHere) Reload();
    }

    public void _MorePlayingNames()
    {
      _rosterPage++;
      ShowPlayingNames();
    }

    private void ShowPlayingNames()
    {
      int[] ids = _controller.PlayingIds;
      if (_rosterPage * 3 >= ids.Length) _rosterPage = 0;
      int start = _rosterPage * 3;
      string names = GetTranslation("recovery.playing").Replace("{0}", ids.Length.ToString());
      for (int i = start; i < Mathf.Min(start + 3, ids.Length); i++)
      {
        var player = VRCPlayerApi.GetPlayerById(ids[i]);
        if (Utilities.IsValid(player)) names += "    " + player.displayName;
      }
      _recoveryRoster.interactable = ids.Length > 3;
      if (ids.Length > 3) names += $"    ›  {_rosterPage + 1}/{(ids.Length + 2) / 3}";
      _recoveryRosterLabel.text = names;
    }

    // Used by both the immediate error callback and the normal UI redraw.
    private bool ShowRecovery()
    {
      if (!Utilities.IsValid(_recoveryPanel)) return false;
      _showingSkip = _controller.SkipAnnounced;
      bool retry = _controller.WaitingToRetry;
      bool failed = _controller.FailedHere;
      _countingDown = _showingSkip || retry;
      bool show = _countingDown || (failed && _controller.CanReload);
      _recoveryPanel.SetActive(show);
      if (!show)
      {
        _rosterPage = 0;
        return false;
      }

      ClearSiteMessage();
      _loadingIndicator.SetActive(false);
      SetErrorDetailsButtonShown(false);
      if (Utilities.IsValid(_userUIAnimator)) _userUIAnimator.SetBool("Loading", false);
      UpdateIdleScreenShown(_playbackStopped || _playbackLoading);
      bool actions = !_showingSkip || failed;
      bool roster = !_showingSkip && _controller.PlayingIds.Length > 0;
      _recoveryRoster.gameObject.SetActive(roster);
      if (roster) ShowPlayingNames();
      _recoveryAction.gameObject.SetActive(actions);
      _recoveryDetails.gameObject.SetActive(actions);
      _recoveryActionLabel.text = GetTranslation(_showingSkip ? "recovery.next" : "recovery.reload");
      _recoveryDetailsLabel.text = GetTranslation("recovery.details");
      _recoveryFill.parent.gameObject.SetActive(_countingDown);
      var panel = (RectTransform)_recoveryPanel.transform;
      panel.sizeDelta = new Vector2(860f, roster ? 294f : actions ? 230f : 154f);
      panel.anchoredPosition = new Vector2(0f, actions ? 0f : -206f);
      _recoveryMessage.rectTransform.anchoredPosition = new Vector2(0f, roster ? 33f : actions ? 42f : 9f);
      _recoveryFill.parent.GetComponent<RectTransform>().anchoredPosition = new Vector2(0f, actions ? -19f : -52f);
      _shownSeconds = -1;
      if (_countingDown) UpdateRecoveryTime();
      else _recoveryMessage.text = GetTranslation("recovery.failed") + "\n" + GetTranslation("recovery.manual");
      return true;
    }

    private void UpdateRecoveryTime()
    {
      _nextRecoveryTick = Time.time + 0.1f;
      float left = _showingSkip ? _controller.SkipRemaining : _controller.RetryRemaining;
      float duration = _showingSkip ? 3f : _controller.RetryDelay;
      float ratio = duration > 0f ? Mathf.Clamp01(left / duration) : 0f;
      _recoveryFill.sizeDelta = new Vector2(780f * ratio, 5f);
      int seconds = Mathf.Max(_showingSkip ? 1 : 0, Mathf.CeilToInt(left));
      if (seconds == _shownSeconds) return;
      _shownSeconds = seconds;
      if (seconds == 0) _recoveryMessage.text = GetTranslation("msg.videoLoading");
      else if (_showingSkip)
      {
        string reason = GetTranslation(_controller.FailedHere ? "recovery.failed" : "recovery.owner");
        _recoveryMessage.text = reason + "\n" + GetTranslation("recovery.advance").Replace("{0}", seconds.ToString());
      }
      else
      {
        _recoveryMessage.text = GetTranslation("recovery.retry").Replace("{0}", seconds.ToString())
          .Replace("{1}", _controller.RetryNumber.ToString()).Replace("{2}", _controller.MaxErrorRetry.ToString());
      }
    }
  }
}
