using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace Yamadev.YamaStream.Editor
{
  [Serializable]
  public class PlaylistData
  {
    public bool active;
    public string name;
    public List<PlaylistTrack> tracks;
    public string youtubeListId;
    public string vhubPlaylistUrl;

    [JsonIgnore] public PlaylistItem originalItem;
    [JsonIgnore] public bool isNameEditing;

    public PlaylistData()
    {
      active = true;
      tracks = new List<PlaylistTrack>();
      youtubeListId = "";
      vhubPlaylistUrl = "";
    }

    public PlaylistData(PlaylistItem item)
    {
      originalItem = item;
      active = item.gameObject.activeSelf;
      name = item.playlistName;
      // Tracks of its own: with the scene's, an edit would reach the scene
      // before it is saved, and stay there when it is discarded.
      tracks = item.tracks?.Select(Copy).ToList() ?? new List<PlaylistTrack>();
      youtubeListId = item.youtubePlaylistId ?? "";
      vhubPlaylistUrl = item.vhubPlaylistUrl ?? "";
      isNameEditing = false;
    }

    private static PlaylistTrack Copy(PlaylistTrack track) => new PlaylistTrack
    {
      playerType = track.playerType,
      title = track.title,
      url = track.url,
      provider = track.provider
    };

    // The URL each track had before it was edited, and the provider that came
    // with it. By track, so reordering the list does not mix them up.
    private readonly Dictionary<PlaylistTrack, (string url, string provider)> _givenUrls = new Dictionary<PlaylistTrack, (string, string)>();

    // A provider names the site of the URL it was given with, so another URL
    // has none, and going back to that URL brings it back.
    public void SetTrackUrl(PlaylistTrack track, string url)
    {
      if (!_givenUrls.TryGetValue(track, out var given))
      {
        given = (track.url ?? "", track.provider ?? "");
        _givenUrls.Add(track, given);
      }
      track.url = url;
      track.provider = url == given.url ? given.provider : "";
    }
  }
}