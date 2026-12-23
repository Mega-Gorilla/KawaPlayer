using System;
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace Yamadev.YamaStream
{
  public partial class Controller
  {
    [SerializeField] private QueueList _queue;
    [SerializeField] private HistoryList _history;
    [SerializeField] private Playlist[] _playlists = new Playlist[0];
    [SerializeField, Range(0, 60)] private float _forwardInterval = 0;
    [SerializeField, UdonSynced, FieldChangeCallback(nameof(SyncedShuffle))] private bool _shuffle = false;
    [UdonSynced] private int _activePlaylistIndex = -1;
    [UdonSynced] private int _playingTrackIndex = -1;
    // Which playlist the track was chosen from, where the index names only a
    // slot that another playlist can take (Playlist.Key).
    [UdonSynced] private string _activePlaylistKey = string.Empty;
    // The video ended, and the next track starts after the interval. Synced,
    // so that a new owner goes on with it and nothing starts by itself
    // meanwhile.
    [UdonSynced] private bool _autoForward = false;
    // When this player, as the owner, starts the next track.
    private float _autoForwardAt;

    public Playlist[] Playlists => _playlists;

    public int PlaylistCount => _playlists.Length;

    // The playlist the track was chosen from, or null when there is none any
    // more: it was removed, or another took its slot. The video goes on, but
    // has no place in the new one, even where the same video stands in both.
    // A track of a new playlist can arrive before the playlist itself: its
    // place counts once that is there.
    public Playlist ActivePlaylist
    {
      get
      {
        if (_activePlaylistIndex < 0 || _activePlaylistIndex >= PlaylistCount) return null;
        var playlist = _playlists[_activePlaylistIndex];
        return playlist.Key == _activePlaylistKey ? playlist : null;
      }
    }

    public int ActivePlaylistIndex => Utilities.IsValid(ActivePlaylist) ? _activePlaylistIndex : -1;

    public int PlayingTrackIndex => Utilities.IsValid(ActivePlaylist) ? _playingTrackIndex : -1;

    // Whether the track has a place in a playlist, to go on or back from.
    public bool HasPlaylistPlace => PlayingTrackIndex >= 0 && ActivePlaylist.TrackCount > 0;

    public bool HasNextTrack => (Utilities.IsValid(_queue) && _queue.TrackCount > 0) || HasPlaylistPlace;

    // Between two tracks. With no track to come, nothing is waited for.
    private bool WaitingForNextTrack => _autoForward && HasNextTrack;

    public QueueList Queue => _queue;

    public HistoryList History => _history;

    public bool ShufflePlay
    {
      get => _shuffle;
      set
      {
        if (_shuffle == value) return;
        TakeOwnership();
        SyncedShuffle = value;
        Share();
      }
    }

    private bool SyncedShuffle
    {
      get => _shuffle;
      set
      {
        _shuffle = value;
        int len = _listeners.Length;
        for (int i = 0; i < len; i++)
        {
          var listener = _listeners[i];
          if (Utilities.IsValid(listener)) listener.AfterShufflePlayChanged(_shuffle);
        }
      }
    }

    // Whatever changes the place, a track chosen or a stop, also ends the wait
    // for the next track after the old one.
    private void SetPlaylistPlace(int playlistIndex, int trackIndex)
    {
      _autoForward = false;
      _activePlaylistIndex = playlistIndex;
      _playingTrackIndex = trackIndex;
      _activePlaylistKey = playlistIndex < 0 ? string.Empty : _playlists[playlistIndex].Key;
    }

    // Puts a playlist into a slot of the list, or empties it (DynamicPlaylist).
    // The track chosen from the one that leaves loses its place for good, also
    // when that playlist is added again; the same one fetched anew keeps it. A
    // wait for the next track goes on: one may still come into the queue.
    public void FillPlaylist(Playlist playlist, string playlistName, object[][] tracks, string key)
    {
      bool placeLost = playlist == ActivePlaylist && (key != playlist.Key || tracks.Length == 0);
      playlist.SetTracks(playlistName, tracks, key);
      if (placeLost)
      {
        bool waiting = _autoForward;
        SetPlaylistPlace(-1, -1);
        _autoForward = waiting;
        Share();
      }
      SendCustomVideoEvent(nameof(AfterPlaylistsUpdated));
    }

    private void ReadPlaylists()
    {
      _playlists = GetComponentsInChildren<Playlist>();
    }

    public void AddPlaylist(Playlist playlist)
    {
      _playlists = _playlists.Add(playlist);
      int len = _listeners.Length;
      for (int i = 0; i < len; i++)
      {
        var listener = _listeners[i];
        if (Utilities.IsValid(listener)) listener.AfterPlaylistsUpdated();
      }
    }

    public void PlayTrackFromQueue()
    {
      if (!Utilities.IsValid(_queue) || _queue.TrackCount == 0) return;
      PlayQueueTrack(_shuffle ? GetRandomIndex(_queue.TrackCount) : 0);
    }

    // Plays the queue's track at index and takes it out of the queue: the
    // next one, or the one a player pressed in the queue (#354).
    public void PlayQueueTrack(int index)
    {
      if (_replacing || !Utilities.IsValid(_queue) || index < 0 || index >= _queue.TrackCount) return;

      // Taken out first: a listener told that the track loads may change the
      // queue, or play another track of it.
      var track = _queue.GetTrack(index);
      _replacing = true;
      _queue.RemoveTrack(index);
      _replacing = false;
      PlayTrack(track);
    }

    public void PlayTrackFromHistory(int index)
    {
      if (!Utilities.IsValid(_history) || index < 0 || index >= _history.TrackCount) return;

      var track = _history.GetTrack(index);
      PlayTrack(track);
    }

    public void PlayTrack(Playlist playlist, int index)
    {
      if (_replacing || !Utilities.IsValid(playlist) || index < 0 || index >= playlist.TrackCount) return;

      SelectTrack(playlist.GetTrack(index), Array.IndexOf(_playlists, playlist), index);
    }

    public void Backward()
    {
      if (!HasPlaylistPlace) return;
      int next = _playingTrackIndex - 1 < 0 ? ActivePlaylist.TrackCount - 1 : _playingTrackIndex - 1;
      PlayTrack(ActivePlaylist, next);
    }

    public int GetRandomIndex(int trackCount, int exclude = -1)
    {
      if (trackCount == 0) return -1;
      if (trackCount == 1) return 0;

      var r = new System.Random();
      bool hasExclude = exclude != -1;
      int next = r.Next(0, hasExclude ? trackCount - 1 : trackCount);
      if (hasExclude)
      {
        return next < exclude ? next : next + 1;
      }
      return next;
    }

    public void PlayRandomTrack(Playlist playlist)
    {
      if (!Utilities.IsValid(playlist) || playlist.TrackCount == 0) return;
      var index = GetRandomIndex(playlist.TrackCount);
      PlayTrack(playlist, index);
    }

    private void WaitForAutoForward()
    {
      _autoForwardAt = Time.time + _forwardInterval;
      SendCustomEventDelayedSeconds(nameof(AutoForward), _forwardInterval);
    }

    // Someone else may have become the owner since the video ended: the wait
    // is theirs then (OnOwnershipTransferred). An event left from an earlier
    // wait finds the time of this one still ahead.
    public void AutoForward()
    {
      if (!_autoForward || !OwnsPlayback || Time.time < _autoForwardAt - DELAYED_EVENT_MARGIN) return;
      _autoForward = false;
      Share();
      Forward();
    }

    public void Forward()
    {
      if (Utilities.IsValid(_queue) && _queue.TrackCount > 0)
      {
        PlayTrackFromQueue();
        return;
      }

      if (!HasPlaylistPlace) return;

      int next;
      if (_shuffle)
      {
        next = GetRandomIndex(ActivePlaylist.TrackCount, _playingTrackIndex);
      }
      else
      {
        next = _playingTrackIndex + 1 < ActivePlaylist.TrackCount ? _playingTrackIndex + 1 : 0;
      }
      PlayTrack(ActivePlaylist, next);
    }
  }
}