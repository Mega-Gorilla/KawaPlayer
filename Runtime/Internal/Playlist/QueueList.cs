using System;
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace Yamadev.YamaStream
{
  [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
  public class QueueList : YamaPlayerListener
  {
    [SerializeField] private Controller _controller;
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
        PrintError($"Controller is not assigned to QueueList: {gameObject.name}");
        return;
      }
      _controller.AddListener(this);
    }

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
      _controller.SendCustomVideoEvent(nameof(AfterQueueUpdated));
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

    public void RemoveTrack(int index)
    {
      if (index < 0 || index >= _tracks.Length) return;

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
      _controller.SendCustomVideoEvent(nameof(AfterQueueUpdated));
    }

    // With the Controller, and like it, not in local mode.
    public override void TakeOwnership()
    {
      if (!Utilities.IsValid(_controller) || _controller.IsLocal) return;
      base.TakeOwnership();
      _controller.TakeOwnership();
    }

    public override void AfterOwnerChanged()
    {
      if (Utilities.IsValid(_controller) && Networking.IsOwner(_controller.gameObject))
      {
        TakeOwnership();
      }
    }
  }
}