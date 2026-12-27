using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace Yamadev.YamaStream.Editor.Tests
{
  // Pins that an edit in the Playlist Editor reaches the scene only when it is
  // saved, and that a track's provider follows its URL (issue #384): lost, a
  // YouTube track VHub gave is no longer told as one, and a retry goes over to
  // Unity Video Player.
  public class PlaylistEditTests
  {
    private const string Given = "https://playlist.example.com/vrcurl/1";
    private const string GivenSecond = "https://playlist.example.com/vrcurl/2";
    private const string Other = "https://example.com/video.mp4";

    private GameObject _root;
    private PlaylistItem _item;
    private PlaylistEditorWindow _window;

    [SetUp]
    public void SetUp()
    {
      _root = new GameObject("Player");
      var player = _root.AddComponent<YamaPlayer>();
      var manager = new GameObject("Playlists").AddComponent<PlaylistManager>();
      manager.transform.SetParent(_root.transform);
      _item = new GameObject("List").AddComponent<PlaylistItem>();
      _item.transform.SetParent(manager.transform);
      _item.playlistName = "List";
      _item.tracks = new[] { NewTrack("First", Given, "youtube"), NewTrack("Second", GivenSecond, "") };

      _window = ScriptableObject.CreateInstance<PlaylistEditorWindow>();
      _window.YamaPlayer = player;
    }

    [TearDown]
    public void TearDown()
    {
      Object.DestroyImmediate(_window);
      Object.DestroyImmediate(_root);
    }

    private static PlaylistTrack NewTrack(string title, string url, string provider) => new PlaylistTrack
    {
      playerType = VideoPlayerType.AVProVideoPlayer,
      title = title,
      url = url,
      provider = provider
    };

    // The playlist as the open window holds it now.
    private PlaylistData Edited => ((List<PlaylistData>)typeof(PlaylistEditorWindow)
      .GetField("_playlists", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(_window))[0];

    private static void AssertTrack(PlaylistTrack track, string title, string url, string provider)
    {
      Assert.AreEqual(title, track.title);
      Assert.AreEqual(url, track.url);
      Assert.AreEqual(provider, track.provider);
    }

    [Test]
    public void DiscardedEdits_LeaveNothingBehind()
    {
      var track = Edited.tracks[0];
      Edited.SetTrackUrl(track, Other);
      track.title = "Edited";
      track.playerType = VideoPlayerType.UnityVideoPlayer;

      AssertTrack(_item.tracks[0], "First", Given, "youtube");
      _window.DiscardChanges();

      AssertTrack(_item.tracks[0], "First", Given, "youtube");
      Assert.AreEqual(VideoPlayerType.AVProVideoPlayer, _item.tracks[0].playerType);
      AssertTrack(Edited.tracks[0], "First", Given, "youtube");
      Assert.AreEqual(VideoPlayerType.AVProVideoPlayer, Edited.tracks[0].playerType);
    }

    [Test]
    public void GoingBackToTheUrl_BringsTheProviderBack()
    {
      var track = Edited.tracks[0];
      Edited.SetTrackUrl(track, Given + "x");
      Assert.AreEqual("", track.provider);
      Edited.SetTrackUrl(track, Given);
      Assert.AreEqual("youtube", track.provider);
    }

    [Test]
    public void ReorderedTracks_KeepTheirOwnProvider()
    {
      Edited.SetTrackUrl(Edited.tracks[0], Other);
      Edited.SetTrackUrl(Edited.tracks[1], Other);
      Edited.tracks.Reverse();

      Edited.SetTrackUrl(Edited.tracks[0], GivenSecond);
      Edited.SetTrackUrl(Edited.tracks[1], Given);
      AssertTrack(Edited.tracks[0], "Second", GivenSecond, "");
      AssertTrack(Edited.tracks[1], "First", Given, "youtube");

      // The first track's URL does not bring its provider to the second.
      Edited.SetTrackUrl(Edited.tracks[0], Given);
      Assert.AreEqual("", Edited.tracks[0].provider);
    }

    [Test]
    public void EditsAfterASave_StayInTheWindowToo()
    {
      Edited.SetTrackUrl(Edited.tracks[0], Other);
      _window.SaveChanges();
      AssertTrack(_item.tracks[0], "First", Other, "");

      Edited.SetTrackUrl(Edited.tracks[0], Given);
      Edited.tracks[0].title = "Edited";
      AssertTrack(_item.tracks[0], "First", Other, "");
      Assert.AreEqual("youtube", Edited.tracks[0].provider);

      _window.SaveChanges();
      AssertTrack(_item.tracks[0], "Edited", Given, "youtube");
    }

    // Saved with another URL, the provider is in neither the JSON nor the
    // playlist the build bakes; with its own, it is in both.
    [TestCase(Other, "", TrackProviderUtils.ProviderUnknown)]
    [TestCase(Given, "youtube", TrackProviderUtils.ProviderYouTube)]
    public void SavedTracks_ReachTheJsonAndTheBuild(string url, string provider, byte baked)
    {
      Edited.SetTrackUrl(Edited.tracks[0], url);
      _window.SaveChanges();

      string json = PlaylistExporter.Serialize(new List<PlaylistData> { new PlaylistData(_item) });
      Assert.IsTrue(PlaylistExporter.TryParse(json, out List<PlaylistData> read, out string error), error);
      AssertTrack(read[0].tracks[0], "First", url, provider);

      // By reflection, as this assembly does not reference UdonSharp.
      var built = (IList)typeof(PlaylistBuildProcess)
        .GetMethod("CreatePlaylistComponents", BindingFlags.Static | BindingFlags.NonPublic)
        .Invoke(null, new object[] { new List<PlaylistItem> { _item } });
      Assert.AreEqual(1, built.Count);
      var providers = (byte[])built[0].GetType()
        .GetField("_providers", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(built[0]);
      Assert.AreEqual(baked, providers[0]);
    }
  }
}
