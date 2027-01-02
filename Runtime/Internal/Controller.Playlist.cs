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
    // Server deadline, including the wait between tracks. Zero cancels it.
    [UdonSynced] private int _forwardAtMs;
    private bool HasPendingForward => _forwardAtMs != 0;
    private int ForwardRemainingMs => _forwardAtMs - Networking.GetServerTimeInMilliseconds();
    private int _scheduledForwardMs;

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
    private bool WaitingForNextTrack => HasPendingForward && (HasNextTrack || Utilities.IsValid(TakenTrack));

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
    private void SetPlaylistPlace(int playlistIndex, int trackIndex, string playlistKey)
    {
      _forwardAtMs = 0;
      _activePlaylistIndex = playlistIndex;
      _playingTrackIndex = trackIndex;
      _activePlaylistKey = playlistKey;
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
      if (!Utilities.IsValid(_queue) || index < 0 || index >= _queue.TrackCount) return;
      ChooseTrack(_queue.GetTrack(index), -1, -1, string.Empty, true);
    }

    public void PlayTrackFromHistory(int index)
    {
      if (!Utilities.IsValid(_history) || index < 0 || index >= _history.TrackCount) return;

      PlayTrack(TrackUtils.CopyRow(_history.GetTrack(index)));
    }

    public void PlayTrack(Playlist playlist, int index)
    {
      if (!Utilities.IsValid(playlist) || index < 0 || index >= playlist.TrackCount) return;

      ChooseTrack(TrackUtils.CopyRow(playlist.GetTrack(index)), Array.IndexOf(_playlists, playlist), index, playlist.Key, false);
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

    private void ScheduleAutoForward(float seconds)
    {
      _forwardAtMs = Networking.GetServerTimeInMilliseconds() + Mathf.RoundToInt(seconds * 1000f);
      if (_forwardAtMs == 0) _forwardAtMs = 1;
      WaitForAutoForward(seconds);
    }

    private void WaitForAutoForward(float seconds)
    {
      if (_scheduledForwardMs != 0 && _scheduledForwardMs - _forwardAtMs <= 0) return;
      _scheduledForwardMs = _forwardAtMs;
      SendCustomEventDelayedSeconds(nameof(_RunAutoForward), seconds);
    }

    public void _RunAutoForward()
    {
      _scheduledForwardMs = 0;
      AutoForward();
    }

    // Called by the timer or by the new owner. Signed subtraction also works
    // across the millisecond clock's wrap for this short interval.
    public void AutoForward()
    {
      if (!HasPendingForward || SyncedState != PlayerState.Idle || !OwnsPlayback) return;
      int remaining = ForwardRemainingMs;
      if (remaining > 0)
      {
        WaitForAutoForward(remaining * 0.001f);
        return;
      }
      // Clear before any queue, history or selection callback can re-enter.
      _forwardAtMs = 0;
      Share();
      if (!ResumeTakenTrack()) Forward();
    }

    // A queue update arrived but the Controller update was lost on transfer.
    // Reuse the selection, including shuffle, without taking another row.
    private object[] TakenTrack => !_isLocal && Utilities.IsValid(_queue) ? _queue.TrackTakenFrom(_trackVersion) : null;

    private bool ResumeTakenTrack()
    {
      object[] track = TakenTrack;
      if (!Utilities.IsValid(track)) return false;
      // A subsequent owner may receive this selection before the queue.
      _queueVersion = _trackVersion;
      PlayTrack(track);
      return true;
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
