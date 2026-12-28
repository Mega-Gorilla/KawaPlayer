using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using Yamadev.YamaStream.Modules.PlaylistLoader;

namespace Yamadev.YamaStream.Modules.DefaultUrl
{
  [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
  public class DefaultUrlController : YamaPlayerModule
  {
    // Here PlaylistLoader alone names the module's namespace, not its class.
    [SerializeField] private PlaylistLoader.PlaylistLoader _playlistLoader;
    [SerializeField] private VideoPlayerType _videoPlayerType = VideoPlayerType.AVProVideoPlayer;

    [UdonSynced] private VRCUrl _defaultUrl = VRCUrl.Empty;
    // The playlist that whoever saved the URL agreed to lose for it, or empty.
    // Synced, as the load runs on the player's owner, who was not asked.
    [UdonSynced] private string _replaceableKey = string.Empty;

    // The playlist last handed to the loader from here, which the loader may
    // still be trying to load, or empty.
    private VRCUrl _requestedUrl = VRCUrl.Empty;

    public VRCUrl DefaultUrl => _defaultUrl;

    // The single definition of who may change the default URL. The settings
    // UI and OwnerDefaultUrlStorage both ask here, so the button state, the
    // write guard and the persistence guard cannot drift apart.
    //
    // Instance Owner only, deliberately. The saved URL lives in each player's
    // own VRCPlayerObject and is restored only for the instance owner, so
    // letting anyone else persist one would make the world's default depend
    // on who happens to be in the instance.
    public bool CanEditDefaultUrl()
    {
      if (!Utilities.IsValid(Networking.LocalPlayer)) return false;
      return Networking.LocalPlayer.isInstanceOwner;
    }

    // The playlist that saving url right now would push out of the playlist
    // list (issue #129), or null when saving replaces nothing: url is not a
    // VHub playlist, a slot is free, the same playlist is already held and is
    // refreshed in place, or nothing would load because the player is busy.
    // The same conditions TryAutoPlay loads under, apart from who runs it:
    // the load happens on the owner, but the question belongs to whoever is
    // saving. The slots and player state it reads are synced; IsLoading is
    // not -- see below.
    public DynamicPlaylist GetSlotReplacedBySaving(VRCUrl url)
    {
      if (_controller == null || _playlistLoader == null) return null;
      if (!Utilities.IsValid(url) || string.IsNullOrEmpty(url.Get())) return null;
      if (!_controller.CanAutoStart) return null;
      if (!_playlistLoader.IsOwnPlaylistUrl(url.Get())) return null;
      // IsLoading is this player's own download. It says the save loads
      // nothing only where the load would run: on the owner, or on every
      // player when the player is local. Anyone else asks anyway, since
      // their own download says nothing about the owner's. The load of the
      // URL saved before is no reason either: saving another ends it.
      if (_playlistLoader.IsLoading && _controller.OwnsPlayback && !IsReplacingOwnLoad(url)) return null;
      return _playlistLoader.GetSlotToBeReplaced(_playlistLoader.GetExpectedKey(url));
    }

    private bool IsReplacingOwnLoad(VRCUrl url) => url.Get() != _requestedUrl.Get() && _playlistLoader.CanCancelLoad(_requestedUrl);

    public int PlaylistSlotCount => _playlistLoader == null ? 0 : _playlistLoader.UsableSlotCount;

    public void SetDefaultUrl(VRCUrl url) => SetDefaultUrl(url, string.Empty);

    // replaceableKey names the playlist that may make room in a full list
    // (DynamicPlaylist.SourceKey). Without one, none does, and a playlist that
    // needs the room is not loaded.
    public void SetDefaultUrl(VRCUrl url, string replaceableKey)
    {
      if (!CanEditDefaultUrl()) return;
      if (!Networking.IsOwner(gameObject))
        Networking.SetOwner(Networking.LocalPlayer, gameObject);
      _defaultUrl = url;
      _replaceableKey = replaceableKey;
      RequestSerialization();
      TryAutoPlay();
    }

    public override void OnDeserialization()
    {
      TryAutoPlay();
    }

    private void TryAutoPlay()
    {
      if (_controller == null) return;
      // Another URL was saved, or none.
      if (!string.IsNullOrEmpty(_requestedUrl.Get()) && (!Utilities.IsValid(_defaultUrl) || _defaultUrl.Get() != _requestedUrl.Get()))
      {
        _playlistLoader.CancelLoad(_requestedUrl);
        _requestedUrl = VRCUrl.Empty;
      }
      // The owner starts it, whoever saved it, so that nobody's place is taken
      // for what starts by itself.
      if (!_controller.OwnsPlayback) return;

      if (!Utilities.IsValid(_defaultUrl)) return;
      if (string.IsNullOrEmpty(_defaultUrl.Get())) return;
      if (!_controller.CanAutoStart) return;

      // Strict playlist-URL check (issue #82). When the loader is absent,
      // classify with the default VHub host and an empty pool: any
      // playlist-intent URL (/r/..., /playlists/...) stays a silent no-op
      // (nothing can load it), while /vrcurl/... slot URLs and lookalike
      // hosts fall through to the video path as ordinary video URLs.
      if (_playlistLoader == null)
      {
        if (PlaylistUrlUtils.Classify(_defaultUrl.Get(), PlaylistUrlUtils.DefaultPoolBaseUrl, "") != PlaylistUrlUtils.KindNotOurs)
          return;
        _controller.PlayTrack(TrackUtils.NewTrack(_videoPlayerType, "", _defaultUrl));
        return;
      }

      if (_playlistLoader.IsOwnPlaylistUrl(_defaultUrl.Get()))
      {
        if (_playlistLoader.IsLoading) return;
        // Between the save and this, the player may have stopped or the list
        // have changed, so the question was not asked, or was about another
        // playlist (issue #129).
        string expectedKey = _playlistLoader.GetExpectedKey(_defaultUrl);
        var replaced = _playlistLoader.GetSlotToBeReplaced(expectedKey);
        if (Utilities.IsValid(replaced) && (string.IsNullOrEmpty(_replaceableKey) || replaced.SourceKey != _replaceableKey))
        {
          PrintLog("The playlist list is full, and nobody agreed to replace its oldest playlist: the default playlist is not loaded.");
          return;
        }
        _requestedUrl = _defaultUrl;
        _playlistLoader.LoadPlaylistWithFeedback(_defaultUrl, expectedKey, null, replaced, _replaceableKey, true);
      }
      else
      {
        _controller.PlayTrack(TrackUtils.NewTrack(_videoPlayerType, "", _defaultUrl));
      }
    }

    // No OnValidate warning about a missing _playlistLoader (PR #56): only KawaPlayer.prefab
    // wires it, and without it TryAutoPlay leaves playlist URLs alone instead of failing.
  }
}
