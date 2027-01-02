using System;
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace Yamadev.YamaStream
{
  [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
  public class QueueList : YamaPlayerBehaviour
  {
    [SerializeField] private Controller _controller;
    [UdonSynced] private VideoPlayerType[] _videoPlayerTypes = new VideoPlayerType[0];
    [UdonSynced] private string[] _titles = new string[0];
    [UdonSynced] private VRCUrl[] _urls = new VRCUrl[0];
    [UdonSynced] private byte[] _extensionsBlob = new byte[0];
    [UdonSynced] private int[] _extensionOffsets = new int[0];
    // The queue can arrive before the player's new selection. Keep the one
    // row taken for playback at the end of the wire data, outside Tracks.
    [UdonSynced] private int _takenFromVersion;
    public int TakenFromVersion => _takenFromVersion;
    private object[] _takenTrack;
    private object[][] _tracks = new object[0][];

    public object[] TrackTakenFrom(int version)
    {
      return version != 0 && version == _takenFromVersion ? _takenTrack : null;
    }

    private void Start()
    {
      if (!Utilities.IsValid(_controller))
        PrintError($"Controller is not assigned to QueueList: {gameObject.name}");
    }

    private void GenerateTracks()
    {
      var trackCount = _urls.Length;
      bool extensionsValid = _extensionsBlob != null && _extensionOffsets != null && _extensionOffsets.Length == trackCount + 1;
      _takenTrack = null;
      int visible = _takenFromVersion != 0 && trackCount > 0 ? trackCount - 1 : trackCount;
      _tracks = new object[visible][];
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
        object[] track = extension == null
          ? TrackUtils.NewTrack(_videoPlayerTypes[i], _titles[i], _urls[i])
          : TrackUtils.NewTrackWithExtension(_videoPlayerTypes[i], _titles[i], _urls[i], extension);
        if (i == visible) _takenTrack = track;
        else _tracks[i] = track;
      }
    }

    public object[][] Tracks => _tracks;

    public int TrackCount => _tracks.Length;

    public object[] GetTrack(int index)
    {
      if (index < 0 || index >= TrackCount) return TrackUtils.CreateEmptyTrack();
      return _tracks[index];
    }

    // The queue is everyone's: whoever changes it becomes the owner first.
    private void ChangeTracks(object[][] tracks)
    {
      TakeOwnership();
      _tracks = tracks;
      if (!_controller.IsLocal) RequestSerialization();
      _controller.SendCustomVideoEvent(nameof(YamaPlayerListener.AfterQueueUpdated));
    }

    public void AddTrack(object[] track)
    {
      var tracks = new object[1][];
      tracks[0] = track;
      AddTracks(tracks);
    }

    public void AddTracks(object[][] tracks)
    {
      if (!Utilities.IsValid(tracks) || tracks.Length == 0) return;

      int currentLength = _tracks.Length;
      int addLength = tracks.Length;
      object[][] newTracks = new object[currentLength + addLength][];
      for (int i = 0; i < currentLength; i++)
      {
        newTracks[i] = _tracks[i];
      }
      // Copies, so that a track added twice is two: the one played is found by
      // its array and leaves (PlayChosenTrack).
      for (int i = 0; i < addLength; i++)
      {
        newTracks[currentLength + i] = TrackUtils.Copy(tracks[i]);
      }
      ChangeTracks(newTracks);
    }

    public void RemoveTrack(int index) => RemoveAt(index, 0);

    public void RemovePlayedTrack(int index, int version) => RemoveAt(index, version);

    private void RemoveAt(int index, int version)
    {
      if (index < 0 || index >= _tracks.Length) return;
      if (version != 0)
      {
        _takenFromVersion = version;
        _takenTrack = _tracks[index];
      }

      object[][] newTracks = new object[_tracks.Length - 1][];
      for (int i = 0, j = 0; i < _tracks.Length; i++)
      {
        if (i != index)
        {
          newTracks[j] = _tracks[i];
          j++;
        }
      }
      ChangeTracks(newTracks);
    }

    public void MoveUp(int index) => SwapWithNext(index - 1);

    public void MoveDown(int index) => SwapWithNext(index);

    private void SwapWithNext(int index)
    {
      if (index < 0 || index >= _tracks.Length - 1) return;

      object[][] newTracks = new object[_tracks.Length][];
      for (int i = 0; i < _tracks.Length; i++)
      {
        newTracks[i] = _tracks[i];
      }
      newTracks[index] = _tracks[index + 1];
      newTracks[index + 1] = _tracks[index];
      ChangeTracks(newTracks);
    }

    private object[] RowToSend(int index) => index == _tracks.Length ? _takenTrack : _tracks[index];

    public override void OnPreSerialization()
    {
      int trackCount = _tracks.Length + (_takenFromVersion != 0 ? 1 : 0);
      _videoPlayerTypes = new VideoPlayerType[trackCount];
      _titles = new string[trackCount];
      _urls = new VRCUrl[trackCount];
      _extensionOffsets = new int[trackCount + 1];

      int totalLength = 0;
      for (int i = 0; i < trackCount; i++)
      {
        object[] track = RowToSend(i);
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
        byte[] extension = TrackUtils.GetExtension(RowToSend(i));
        Buffer.BlockCopy(extension, 0, _extensionsBlob, cursor, extension.Length);
        cursor += extension.Length;
      }
      _extensionOffsets[trackCount] = cursor;
    }

    public override void OnDeserialization()
    {
      GenerateTracks();
      _controller.SendCustomVideoEvent(nameof(YamaPlayerListener.AfterQueueUpdated));
    }

    // Take only on a write. Taking the queue with the Controller would
    // discard a queued update still on its way from the former owner.
    public override void TakeOwnership()
    {
      if (!Utilities.IsValid(_controller) || _controller.IsLocal) return;
      base.TakeOwnership();
      _controller.TakeOwnership();
    }
  }
}
