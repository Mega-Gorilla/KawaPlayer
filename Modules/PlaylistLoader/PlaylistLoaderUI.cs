using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using Yamadev.YamaStream.UI;

namespace Yamadev.YamaStream.Modules.PlaylistLoader
{
  // Intercepts URLs entered into the main URL input (issue #82): VHub
  // playlist URLs are routed to PlaylistLoader instead of the video player.
  // Wired to UIController._urlInterceptor by PlaylistLoaderBuildProcess.
  [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
  public class PlaylistLoaderUI : YamaPlayerListener
  {
    [SerializeField] private PlaylistLoader _loader;
    // Fallback UI for feedback when no caller was passed (wired by
    // PlaylistLoaderBuildProcess). Interactions prefer interceptSource so a
    // shared interceptor answers on the panel the URL was entered on.
    [SerializeField] private UIController _uiController;

    // Contract with UIController.HandToUrlInterceptor: the caller writes these
    // variables via SetProgramVariable before sending OnUrlSubmitted, then
    // reads interceptHandled back. handled=true means the URL must not
    // continue into the video path, even when the load was refused here.
    public VRCUrl interceptUrl;
    public UIController interceptSource;
    public bool interceptHandled;
    // The list's "+" adds a playlist without playing it, even when nothing
    // plays, and says nothing unless it fails (#335); the URL field plays it
    // then and reports the result, as it always has.
    public bool interceptAddOnly;

    // Contract with UIController.RefreshPlaylist (issue #91): the caller
    // writes these before sending OnPlaylistRefreshRequested. refreshSource
    // is the panel the button was pressed on, so the result lands there.
    public VRCUrl refreshUrl;
    public string refreshKey;
    public UIController refreshSource;

    // Contract with UIController.IsUrlToHandOut (issue #145): the caller
    // writes shareUrl, sends OnShareUrlAsked, and reads shareUrlOk: whether
    // a slot's URL is one to show for copying. A playlist's own URL is; a
    // search number is not, as the server uses it again for another.
    public VRCUrl shareUrl;
    public bool shareUrlOk;

    // The UI that initiated the load currently in flight; OnLoadResult
    // reports back to it. A load from the list's "+" reports a failure only:
    // the playlist appearing in the list is what says it worked.
    private UIController _resultUi;
    private bool _resultAddOnly;
    // What is being asked about, held from the question to the answer.
    //
    // One question at a time. Every panel with a URL field is wired to this
    // same behaviour (PlaylistLoaderBuildProcess hands them all the same
    // one), so a second question would overwrite the first and let one
    // panel's confirm load the other panel's URL.
    //
    // The slot and the key that identified it travel with the request, so
    // the load can refuse to overwrite anything else -- see
    // PlaylistLoader.LoadPlaylistWithFeedback.
    private VRCUrl _pendingLoadUrl;
    // The response already fetched from that URL, when there is one (the
    // search fetches a playlist to show it before it is added); else null.
    private string _pendingFetched;
    private string _pendingExpectedKey = string.Empty;
    private DynamicPlaylist _pendingReplaced;
    private string _pendingReplacedKey = string.Empty;
    private bool _pendingAddOnly;
    private bool _awaitingConfirm;
    // Which panel is being asked. _resultUi cannot stand in for it: a
    // refresh from another panel moves that while the dialog is up, and the
    // answer would then be reported somewhere the player is not looking.
    private UIController _pendingUi;

    public void OnUrlSubmitted()
    {
      interceptHandled = false;
      if (!Utilities.IsValid(_loader) || !Utilities.IsValid(interceptUrl)) return;

      var ui = Utilities.IsValid(interceptSource) ? interceptSource : _uiController;

      // Before anything that could put a dialog on this panel. A question is
      // already on its screen, and every way of answering here -- a pool
      // mismatch, a permission refusal, a busy message, or the video path's
      // own confirmation for a URL that is not ours at all -- goes through
      // the same dialog object. Showing any of them replaces the question
      // and takes its buttons with it, leaving the wait with no way to end
      // and every later load refused as busy.
      //
      // Handled, not passed on: an ordinary video URL would otherwise reach
      // UIController.PlayUrlField and open a dialog there instead.
      if (_awaitingConfirm && ui == _pendingUi)
      {
        interceptHandled = true;
        return;
      }

      int kind = _loader.ClassifyUrl(interceptUrl.Get());
      if (kind == PlaylistLoader.UrlKindNotOurs) return;

      interceptHandled = true;

      if (kind == PlaylistLoader.UrlKindOtherPool)
      {
        ShowError(ui, "errorPoolMismatch");
        return;
      }
      if (kind != PlaylistLoader.UrlKindOwnPlaylist)
      {
        // Web-page URL (/playlists/{id}), malformed /r/ path, or a search
        // number (a number the server reuses, never a URL to give anyone):
        // guide the user to the URL VHub's "VRChat用URLをコピー" copies.
        // Rewriting to /r/... is impossible at runtime (string -> VRCUrl
        // conversion is editor-only).
        ShowError(ui, "errorSharePageUrl");
        return;
      }

      RequestLoad(ui, interceptUrl, null, _loader.GetExpectedKey(interceptUrl), interceptAddOnly);
    }

    // Loads a playlist the caller already knows (issue #145): a search
    // result, and VHub Library's list later. url is what fetches it -- a
    // search number from PlaylistLoader.GetResolveUrl -- and expectedKey
    // which playlist it is, from the same result. Goes the same way as a URL
    // typed into the field: permission, busy, and the question before a
    // playlist is replaced, with the result reported on ui. fetched is the
    // response when the caller has fetched url already, which is then not
    // fetched again; null to fetch it.
    public void LoadPlaylist(UIController ui, VRCUrl url, string fetched, string expectedKey, bool addOnly)
    {
      if (!Utilities.IsValid(_loader) || !Utilities.IsValid(url) || string.IsNullOrEmpty(expectedKey)) return;
      if (!Utilities.IsValid(ui)) ui = _uiController;
      // The panel being asked is told nothing -- see OnUrlSubmitted.
      if (_awaitingConfirm && ui == _pendingUi) return;
      RequestLoad(ui, url, fetched, expectedKey, addOnly);
    }

    private void RequestLoad(UIController ui, VRCUrl url, string fetched, string expectedKey, bool addOnly)
    {
      // Permission first so a viewer without rights sees the permission
      // modal (shown by PermissionManagementUI) rather than a busy message.
      if (Utilities.IsValid(ui) && !ui.InvokeBeforeEvent("BeforeUserLoadPlaylist"))
        return;

      if (_loader.IsLoading)
      {
        ShowError(ui, "errorBusy");
        return;
      }

      // Another panel, while someone is being asked. Their answer has to
      // come first, or it would apply to this URL instead. (The panel being
      // asked was turned away at the top.)
      if (_awaitingConfirm)
      {
        ShowError(ui, "errorBusy");
        return;
      }

      _resultUi = ui;
      _resultAddOnly = addOnly;

      // Every slot full means this load costs the player a playlist they
      // already had. Show which one before it goes (issue #125) rather than
      // reporting an addition and letting them find out later.
      var replaced = _loader.GetSlotToBeReplaced(expectedKey);
      if (Utilities.IsValid(replaced))
      {
        if (AskBeforeReplacing(ui, url, fetched, expectedKey, replaced, addOnly)) return;

        // Asking failed, and why decides what happens next. A panel with a
        // dialog could have asked and did not only because that dialog is
        // already holding a question -- one the player is about to answer.
        // Taking a playlist now would take the one they were being asked
        // about, without the answer. Nothing is shown: the question already
        // on their screen is the reason, and a message would be refused by
        // the same dialog anyway.
        if (Utilities.IsValid(ui) && ui.HasModalDialog) return;
      }

      // Either nothing is lost, or there is no modal to ask with. Loading
      // anyway is what happens today, and refusing instead would strand a
      // player whose panel has no way to delete anything either.
      StartLoad(url, fetched, expectedKey, replaced, Utilities.IsValid(replaced) ? replaced.SourceKey : string.Empty, addOnly);
    }

    // A response fetched already is loaded as it is; else the URL is fetched.
    private void StartLoad(VRCUrl url, string fetched, string expectedKey, DynamicPlaylist replaced, string replacedKey, bool addOnly)
    {
      if (string.IsNullOrEmpty(fetched)) _loader.LoadPlaylistWithFeedback(url, expectedKey, this, replaced, replacedKey, !addOnly);
      else _loader.LoadFetchedWithFeedback(url, fetched, expectedKey, this, replaced, replacedKey, !addOnly);
    }

    private bool AskBeforeReplacing(UIController ui, VRCUrl url, string fetched, string expectedKey, DynamicPlaylist replaced, bool addOnly)
    {
      if (!Utilities.IsValid(ui)) return false;

      _pendingLoadUrl = url;
      _pendingFetched = fetched;
      _pendingExpectedKey = expectedKey;
      _pendingUi = ui;
      _pendingReplaced = replaced;
      _pendingAddOnly = addOnly;
      _pendingReplacedKey = replaced.SourceKey;
      _awaitingConfirm = true;
      _loader.HoldRetry();

      // A playlist the server gave no name for still has to be named in the
      // question.
      string name = string.IsNullOrEmpty(replaced.PlaylistName) ? PlaylistLoader.UnnamedPlaylistName : replaced.PlaylistName;
      if (ui.ShowConfirm(
              ui.GetTranslation("module.playlistLoader.confirmReplaceTitle"),
              ui.GetTranslation("module.playlistLoader.confirmReplaceMessage")
                  .Replace("{0}", _loader.UsableSlotCount.ToString()).Replace("{1}", name),
              ui.GetTranslation("button.continue"),
              this,
              nameof(ConfirmReplaceOldest),
              nameof(CancelReplaceOldest)))
        return true;

      ClearPendingConfirm();
      return false;
    }

    // Answered yes. The dialog was up for as long as the player took to read
    // it, so nothing that produced the question can be assumed to still
    // hold. What they agreed to lose travels with the load, which refuses to
    // overwrite anything else.
    public void ConfirmReplaceOldest()
    {
      var url = _pendingLoadUrl;
      string fetched = _pendingFetched;
      string expectedKey = _pendingExpectedKey;
      var ui = _pendingUi;
      var replaced = _pendingReplaced;
      string replacedKey = _pendingReplacedKey;
      bool addOnly = _pendingAddOnly;
      ClearPendingConfirm();
      if (!Utilities.IsValid(_loader) || !Utilities.IsValid(url)) return;

      if (_loader.IsLoading)
      {
        // Shown straight away. Modal.ExecuteAndClose closes before it
        // answers (issue #130), so the dialog is already down by the time
        // this runs and a message put up here stays up -- it used to be
        // hidden by the line after the callback and had to wait a frame.
        //
        // _resultUi is left alone: a load someone else started is still
        // running, and its result belongs to whoever started it.
        ShowError(ui, "errorBusy");
        return;
      }

      // Only now, with a load of our own about to start: report to whoever
      // was asked, not to whatever touched the loader while they read.
      if (Utilities.IsValid(ui)) _resultUi = ui;
      _resultAddOnly = addOnly;
      StartLoad(url, fetched, expectedKey, replaced, replacedKey, addOnly);
    }

    // Answered no. Nothing happens, but the question has to be let go of or
    // no one could ask another.
    public void CancelReplaceOldest() => ClearPendingConfirm();

    private void ClearPendingConfirm()
    {
      _pendingLoadUrl = null;
      _pendingFetched = null;
      _pendingExpectedKey = string.Empty;
      _pendingUi = null;
      _pendingReplaced = null;
      _pendingReplacedKey = string.Empty;
      _pendingAddOnly = false;
      if (_awaitingConfirm) _loader.ReleaseRetry();
      _awaitingConfirm = false;
    }

    public void OnShareUrlAsked()
    {
      shareUrlOk = Utilities.IsValid(_loader) && Utilities.IsValid(shareUrl) && _loader.IsOwnPlaylistUrl(shareUrl.Get());
    }

    // Refetches a slot from the URL that filled it (issue #91). Deliberately
    // mirrors OnUrlSubmitted: same permission gate (applied by the caller),
    // same busy handling, same feedback surface.
    public void OnPlaylistRefreshRequested()
    {
      if (!Utilities.IsValid(_loader) || !Utilities.IsValid(refreshUrl)) return;

      var ui = Utilities.IsValid(refreshSource) ? refreshSource : _uiController;

      // A refresh replaces nothing, but its result would be announced
      // through the same dialog that is currently asking a question. The
      // panel being asked is told nothing -- see OnUrlSubmitted.
      if (_awaitingConfirm)
      {
        if (ui != _pendingUi) ShowError(ui, "errorBusy");
        return;
      }

      // A slot holds its playlist's own URL, or a search number when it was
      // only ever picked from the search (issue #145).
      int kind = _loader.ClassifyUrl(refreshUrl.Get());
      if (kind != PlaylistLoader.UrlKindOwnPlaylist && kind != PlaylistLoader.UrlKindResolveSlot)
      {
        ShowError(ui, "errorPoolMismatch");
        return;
      }

      // The slot's own key says which playlist it holds; the response has to
      // be that one, or the slot keeps what it has.
      string expectedKey = string.IsNullOrEmpty(refreshKey) ? _loader.GetExpectedKey(refreshUrl) : refreshKey;
      if (string.IsNullOrEmpty(expectedKey))
      {
        ShowError(ui, "errorIdentityChanged");
        return;
      }

      if (_loader.IsLoading)
      {
        ShowError(ui, "errorBusy");
        return;
      }

      // _resultUi is not cleared after a load, so leaving it alone here
      // would report this refresh on whichever panel last submitted a URL.
      _resultUi = ui;
      _resultAddOnly = false;
      // A refresh takes back the slot it already owns, so it never costs
      // anyone a playlist and makes no promise to check.
      _loader.RefreshWithFeedback(refreshUrl, expectedKey, this);
    }

    // Called by PlaylistLoader exactly once per feedback load, on every
    // terminal path. Translations are resolved at show time, so no language
    // change listener is needed.
    //
    // reusedExistingSlot says the playlist was already in the list and got
    // refreshed, rather than a new entry appearing (issue #117). It comes
    // from the loader instead of from which button was pressed, because
    // re-entering a URL that is already loaded refreshes it too and no
    // button says so.
    public void OnLoadResult(int resultCode, string playlistName, int added, int skipped,
        int httpErrorCode, bool reusedExistingSlot)
    {
      var ui = Utilities.IsValid(_resultUi) ? _resultUi : _uiController;
      if (!Utilities.IsValid(ui)) return;

      // Added from the list's "+": the new row says it worked, so only a
      // failure is reported. Some tracks skipped still added the playlist.
      if (_resultAddOnly && (resultCode == PlaylistLoader.LoadResultSuccess || resultCode == PlaylistLoader.LoadResultPartial))
        return;

      if (resultCode == PlaylistLoader.LoadResultSuccess)
      {
        string name = string.IsNullOrEmpty(playlistName) ? PlaylistLoader.UnnamedPlaylistName : playlistName;
        ui.ShowMessage(
            ui.GetTranslation(reusedExistingSlot
                ? "module.playlistLoader.updatedTitle"
                : "module.playlistLoader.loadedTitle"),
            ui.GetTranslation(reusedExistingSlot
                ? "module.playlistLoader.updatedMessage"
                : "module.playlistLoader.loadedMessage")
                .Replace("{0}", name).Replace("{1}", added.ToString()));
        return;
      }
      if (resultCode == PlaylistLoader.LoadResultPartial)
      {
        // One message for both, worded so it reads either way: the title
        // already says whether this was an addition or a refresh, and the
        // counts are what the body is for.
        ui.ShowMessage(
            ui.GetTranslation(reusedExistingSlot
                ? "module.playlistLoader.updatedTitle"
                : "module.playlistLoader.loadedTitle"),
            ui.GetTranslation("module.playlistLoader.loadedPartialMessage")
                .Replace("{0}", added.ToString()).Replace("{1}", skipped.ToString()));
        return;
      }

      if (resultCode == PlaylistLoader.LoadResultDownloadError)
      {
        ShowError(ui, httpErrorCode == 404 ? "errorNotFound" : "errorDownload");
        return;
      }
      if (resultCode == PlaylistLoader.LoadResultEmpty)
      {
        ShowError(ui, "errorEmpty");
        return;
      }
      if (resultCode == PlaylistLoader.LoadResultPoolMismatch)
      {
        ShowError(ui, "errorPoolMismatch");
        return;
      }
      if (resultCode == PlaylistLoader.LoadResultServerError)
      {
        // The raw server error text is already in the log.
        ShowError(ui, "errorServer");
        return;
      }
      if (resultCode == PlaylistLoader.LoadResultNoSlot)
      {
        ShowError(ui, "errorInternal");
        return;
      }
      if (resultCode == PlaylistLoader.LoadResultReplacementChanged)
      {
        ShowError(ui, "errorReplacementChanged");
        return;
      }
      if (resultCode == PlaylistLoader.LoadResultIdentityChanged)
      {
        ShowError(ui, "errorIdentityChanged");
        return;
      }
      if (resultCode == PlaylistLoader.LoadResultRefreshGone)
      {
        ShowError(ui, "errorRefreshGone");
        return;
      }
      ShowError(ui, "errorInvalidResponse");
    }

    private void ShowError(UIController ui, string messageKey)
    {
      if (!Utilities.IsValid(ui)) return;
      ui.ShowMessage(
          ui.GetTranslation("module.playlistLoader.errorTitle"),
          ui.GetTranslation("module.playlistLoader." + messageKey));
    }
  }
}
