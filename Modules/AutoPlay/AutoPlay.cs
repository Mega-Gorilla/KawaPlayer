using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace Yamadev.YamaStream.Modules.AutoPlay
{
  public enum AutoPlayMode
  {
    Off,
    FromTrack,
    FromPlaylist,
  }

  [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
  public class AutoPlay : YamaPlayerModule
  {
    [SerializeField] private AutoPlayMode _autoPlayMode = AutoPlayMode.Off;
    [SerializeField, Range(0, 60)] private float _delay;
    // AVPro by default: Unity Video Player cannot play HLS and gets YouTube
    // at 360p (issues #139, #166).
    [SerializeField] private VideoPlayerType _videoPlayerType = VideoPlayerType.AVProVideoPlayer;
    [SerializeField] private string _title;
    [SerializeField] private VRCUrl _url;
    [SerializeField] private int _playlistIndex = 0;
    [SerializeField] private int _playlistTrackIndex = 0;

    public override void Start()
    {
      base.Start();
      if (!Utilities.IsValid(_controller)) return;
      // The owner's to start, as the first player in the instance is: what
      // starts by itself takes nobody's place.
      if (!_controller.OwnsPlayback) return;
      SendCustomEventDelayedSeconds(nameof(PlayDefaultTrack), _delay);
    }

    public void PlayDefaultTrack()
    {
      // After the delay, someone may have selected a track that is still
      // loading, waiting for its owner or paused, or have become the owner:
      // the player is left to them.
      if (!_controller.OwnsPlayback || !_controller.CanAutoStart) return;
      switch (_autoPlayMode)
      {
        case AutoPlayMode.FromTrack:
          PlayFromTrack();
          break;
        case AutoPlayMode.FromPlaylist:
          PlayFromPlaylist();
          break;
        case AutoPlayMode.Off:
          break;
        default:
          break;
      }
    }

    private void PlayFromTrack()
    {
      if (string.IsNullOrEmpty(_url.Get())) return;
      object[] track = TrackUtils.NewTrack(_videoPlayerType, _title, _url);
      _controller.PlayTrack(track);
    }

    private void PlayFromPlaylist()
    {
      if (_playlistIndex < 0 || _playlistIndex >= _controller.Playlists.Length) return;

      var playlist = _controller.Playlists[_playlistIndex];
      if (!Utilities.IsValid(playlist)) return;

      if (_playlistTrackIndex < 0)
      {
        _controller.PlayRandomTrack(playlist);
      }
      else
      {
        _controller.PlayTrack(playlist, _playlistTrackIndex);
      }
    }
  }
}