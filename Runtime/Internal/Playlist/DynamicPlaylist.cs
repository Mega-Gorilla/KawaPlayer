using System;
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon.Common;

namespace Yamadev.YamaStream
{
  // Instance-lifetime playlist slot (issue #88). Playlist itself is unsynced
  // and its tracks come from build-time serialized fields; this behaviour
  // carries the synced payload for a slot that is filled at runtime and
  // pushes the result into the child Playlist via SetTracks, so Playlist
  // stays untouched and every existing playlist code path (UI listing,
  // PlayTrack, Forward's wrap-around) works on a filled slot unchanged.
  //
  // Whoever writes a slot owns the slot, and nothing else: what plays, and
  // whose start everyone waits for, is not theirs to take for a change of the
  // list (#391).
  //
  // Deliberately generic: it knows nothing about VHub or the redirect pool.
  // A module (PlaylistLoader) decides what goes in, the same way UIController
  // holds a generic _urlInterceptor slot that a module wires up.
  //
  // The Playlist lives on a CHILD GameObject, not this one. UdonSharpGUI
  // flags any GameObject that mixes a Manual-sync behaviour with one that is
  // not NoVariableSync as a conflicting-sync error, and Playlist is
  // BehaviourSyncMode.None, so co-locating them would show a red error in
  // every world creator's inspector even though the runtime setter skips
  // None-sync behaviours.
  [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
  public class DynamicPlaylist : YamaPlayerListener
  {
    [SerializeField] private Controller _controller;
    [SerializeField] private Playlist _playlist;
    [UdonSynced] private string _playlistName = string.Empty;
    // Where the contents came from, kept so the slot can be re-fetched. Kept
    // as the URL because a string cannot be turned back into a VRCUrl at
    // runtime; which playlist the slot holds is _sourceKey, not this. Only
    // meaningful while the slot holds tracks -- see CanRefresh.
    [UdonSynced] private VRCUrl _sourceUrl = VRCUrl.Empty;
    // Which playlist the slot holds, as the module that filled it names it
    // (issue #145). Kept beside the URL because the URL alone no longer says:
    // a playlist can come in by more than one URL, and one of them can come
    // to point at another playlist later. Opaque here -- only the module
    // reads it -- and synced so that a refresh by someone who did not fill
    // the slot checks against the same playlist. Only meaningful while the
    // slot holds tracks -- see CanRefresh.
    [UdonSynced] private string _sourceKey = string.Empty;
    // Fill order, assigned by the caller. 0 means never filled, which makes
    // empty slots sort first when picking the least recently filled one.
    [UdonSynced] private int _sequence = 0;
    // When the playlist now in the slot was put in the playlist list,
    // assigned by the caller (issue #128). The list shows dynamic slots in
    // this order, so a new playlist lands at the bottom even when it fills a
    // slot freed in the middle. Unlike _sequence it stays put when the same
    // playlist is fetched again, so refreshing a row does not move it.
    // No number comes twice: an emptied slot keeps its own, and the next one
    // is above all of them. So it also tells a playlist from the same one
    // removed and added again. 0 means never filled.
    [UdonSynced] private int _addedOrder = 0;
    [UdonSynced] private VideoPlayerType[] _videoPlayerTypes = new VideoPlayerType[0];
    [UdonSynced] private string[] _titles = new string[0];
    [UdonSynced] private VRCUrl[] _urls = new VRCUrl[0];
    [UdonSynced] private byte[] _extensionsBlob = new byte[0];
    [UdonSynced] private int[] _extensionOffsets = new int[0];
    private object[][] _tracks = new object[0][];

    private void Start()
    {
      if (!Utilities.IsValid(_controller))
      {
        PrintError($"Controller is not assigned to DynamicPlaylist: {gameObject.name}");
        return;
      }
      if (!Utilities.IsValid(_playlist))
      {
        PrintError($"Playlist is not assigned to DynamicPlaylist: {gameObject.name}");
        return;
      }
      _controller.AddListener(this);
    }

    public string PlaylistName => _playlistName;

    public VRCUrl SourceUrl => _sourceUrl;

    // Empty when the slot holds nothing to name.
    public string SourceKey => CanRefresh ? _sourceKey : string.Empty;

    // An empty slot's _sourceUrl is meaningless, and reading it is actively
    // unsafe in ClientSim, where VRCUrl.Empty.Get() returns a stale URL from
    // elsewhere in the session. Gate every read of SourceUrl on this.
    public bool CanRefresh => _tracks.Length > 0 && Utilities.IsValid(_sourceUrl) && !string.IsNullOrEmpty(_sourceUrl.Get());

    public int Sequence => _sequence;

    public int AddedOrder => _addedOrder;

    public Playlist Playlist => _playlist;

    public int TrackCount => _tracks.Length;

    public bool IsEmpty => _tracks.Length == 0;

    // Replaces the slot contents. The caller owns sequencing and the added
    // order so that a single load can compare every slot before deciding
    // which one to overwrite, and whether it is new to the list. One with
    // something to do before the others hear of the change tells them itself,
    // with TellUpdated.
    public void Fill(VRCUrl sourceUrl, string sourceKey, string playlistName, object[][] tracks, int sequence, int addedOrder, bool tell = true)
    {
      if (!Utilities.IsValid(_playlist)) return;

      TakeOwnership();

      _sourceUrl = Utilities.IsValid(sourceUrl) ? sourceUrl : VRCUrl.Empty;
      _sourceKey = sourceKey == null ? string.Empty : sourceKey;
      _playlistName = playlistName == null ? string.Empty : playlistName;
      _sequence = sequence;
      _addedOrder = addedOrder;
      _tracks = tracks == null ? new object[0][] : tracks;

      if (!_controller.IsLocal) RequestSerialization();
      ApplyTracks();
      if (tell) TellUpdated();
    }

    // Empties the slot so it can be reused. Resetting _sequence matters as
    // much as clearing the tracks: a slot that keeps a high sequence would
    // sort last when the filler looks for somewhere to put a new playlist,
    // even though it is now the obvious place to use.
    public void Clear()
    {
      if (!Utilities.IsValid(_playlist)) return;

      TakeOwnership();

      _sourceUrl = VRCUrl.Empty;
      _sourceKey = string.Empty;
      _playlistName = string.Empty;
      _sequence = 0;
      _tracks = new object[0][];

      if (!_controller.IsLocal) RequestSerialization();
      ApplyLocal();
    }

    // Like the Controller, a local player shares nothing and takes nothing.
    public override void TakeOwnership()
    {
      if (!_controller.IsLocal) base.TakeOwnership();
    }

    // Pushes the current tracks into the child Playlist and lets the UI
    // know the playlist set changed. Called on the filling client directly
    // and on every other client from OnDeserialization.
    private void ApplyLocal()
    {
      ApplyTracks();
      TellUpdated();
    }

    private void ApplyTracks() => _playlist.SetTracks(_playlistName, _tracks, IsEmpty ? string.Empty : _addedOrder + ":" + _sourceKey);

    public void TellUpdated() => _controller.SendCustomVideoEvent(nameof(AfterPlaylistsUpdated));

    private void GenerateTracks()
    {
      var trackCount = _urls.Length;
      bool extensionsValid = _extensionsBlob != null && _extensionOffsets != null && _extensionOffsets.Length == trackCount + 1;
      _tracks = new object[trackCount][];
      for (int i = 0; i < trackCount; i++)
      {
        byte[] extension = null;
        if (extensionsValid)
        {
          int start = _extensionOffsets[i];
          int end = _extensionOffsets[i + 1];
          if (start >= 0 && end > start && end <= _extensionsBlob.Length)
          {
            extension = new byte[end - start];
            Buffer.BlockCopy(_extensionsBlob, start, extension, 0, extension.Length);
          }
        }
        _tracks[i] = extension == null
          ? TrackUtils.NewTrack(_videoPlayerTypes[i], _titles[i], _urls[i])
          : TrackUtils.NewTrackWithExtension(_videoPlayerTypes[i], _titles[i], _urls[i], extension);
      }
    }

    public override void OnPreSerialization()
    {
      int trackCount = _tracks.Length;
      _videoPlayerTypes = new VideoPlayerType[trackCount];
      _titles = new string[trackCount];
      _urls = new VRCUrl[trackCount];
      _extensionOffsets = new int[trackCount + 1];

      int totalLength = 0;
      for (int i = 0; i < trackCount; i++)
      {
        object[] track = _tracks[i];
        _videoPlayerTypes[i] = TrackUtils.GetPlayerType(track);
        _titles[i] = TrackUtils.GetTitle(track);
        _urls[i] = TrackUtils.GetUrl(track);
        totalLength += TrackUtils.GetExtension(track).Length;
      }

      _extensionsBlob = new byte[totalLength];
      int cursor = 0;
      for (int i = 0; i < trackCount; i++)
      {
        _extensionOffsets[i] = cursor;
        byte[] extension = TrackUtils.GetExtension(_tracks[i]);
        Buffer.BlockCopy(extension, 0, _extensionsBlob, cursor, extension.Length);
        cursor += extension.Length;
      }
      _extensionOffsets[trackCount] = cursor;
    }

    public override void OnDeserialization()
    {
      GenerateTracks();
      ApplyLocal();
    }

    // A playlist is by far the largest thing this player syncs, and Udon's
    // world-wide bandwidth is shared, so record what each send actually cost
    // and make a rejected payload visible instead of silently leaving remote
    // clients with the previous contents.
    public override void OnPostSerialization(SerializationResult result)
    {
      if (!result.success)
      {
        PrintError($"Failed to sync playlist '{_playlistName}' ({_tracks.Length} tracks, {result.byteCount} bytes).");
        return;
      }
      PrintLog($"Synced playlist '{_playlistName}': {_tracks.Length} tracks, {result.byteCount} bytes.");
    }
  }
}
