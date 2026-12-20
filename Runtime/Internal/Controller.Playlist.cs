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
    [SerializeField, UdonSynced, FieldChangeCallback(nameof(ShufflePlay))] private bool _shuffle = false;
    [UdonSynced] private int _activePlaylistIndex = -1;
    [UdonSynced] private int _playingTrackIndex = -1;
    // Zero means no automatic advance. The deadline belongs to this track
    // and survives the Idle snapshot sent between tracks.
    [UdonSynced] private int _forwardAtMs;
    private bool _endedLocally;

    public Playlist[] Playlists => _playlists;

    public int PlaylistCount => _playlists.Length;

    public Playlist ActivePlaylist
    {
      get
      {
        if (_activePlaylistIndex < 0 || _activePlaylistIndex >= PlaylistCount) return null;
        return _playlists[_activePlaylistIndex];
      }
    }

    public int ActivePlaylistIndex => _activePlaylistIndex;

    public int PlayingTrackIndex => _playingTrackIndex;

    public QueueList Queue => _queue;

    public HistoryList History => _history;

    public bool ShufflePlay
    {
      get => _shuffle;
      set
      {
        _shuffle = value;
        if (Networking.IsOwner(gameObject) && !_isLocal) RequestSerialization();
        int len = _listeners.Length;
        for (int i = 0; i < len; i++)
        {
          var listener = _listeners[i];
          if (Utilities.IsValid(listener)) listener.AfterShufflePlayChanged(_shuffle);
        }
      }
    }

    public void ClearPlaylistIndexes()
    {
      _activePlaylistIndex = -1;
      _playingTrackIndex = -1;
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
      PlayQueueTrack(NextQueueIndex());
    }

    private int NextQueueIndex() => _shuffle ? GetRandomIndex(_queue.TrackCount) : 0;

    // Plays the queue's track at index and takes it out of the queue: the
    // next one, or the one a player pressed in the queue (#354).
    public void PlayQueueTrack(int index)
    {
      if (!Utilities.IsValid(_queue) || index < 0 || index >= _queue.TrackCount) return;

      var track = _queue.GetTrack(index);
      PlayTrack(track);

      _queue.RemoveTrack(index);
    }

    public void PlayTrackFromHistory(int index)
    {
      if (!Utilities.IsValid(_history) || index < 0 || index >= _history.TrackCount) return;

      var track = _history.GetTrack(index);
      PlayTrack(track);
    }

    public void PlayTrack(Playlist playlist, int index) => SelectPlaylistTrack(playlist, index, false);

    private void SelectPlaylistTrack(Playlist playlist, int index, bool automatic)
    {
      if (!Utilities.IsValid(playlist) || index < 0 || index >= playlist.TrackCount) return;

      var track = playlist.GetTrack(index);
      if (!Utilities.IsValid(track)) return;

      var url = TrackUtils.GetUrl(track);
      if (ResolveHandlerIndexForTrack(track) < 0)
      {
        PrintError($"URL {url.Get()} is not valid.");
        return;
      }

      if (IsPlaying && (Networking.IsOwner(gameObject) || _isLocal))
      {
        Stop();
      }

      if (!automatic) ClearSkipped();
      _activePlaylistIndex = Array.IndexOf(_playlists, playlist);
      _playingTrackIndex = index;

      ResolveAndLoadTrack(track);
    }

    public void Backward()
    {
      if (!Utilities.IsValid(ActivePlaylist) || _playingTrackIndex < 0 || ActivePlaylist.TrackCount == 0) return;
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

    private void FinishTrack()
    {
      // The lists and the controller can be reassigned in either order.
      // Keep the end pending until we can write the history entry.
      if (!_isLocal && Utilities.IsValid(_history) && !Networking.IsOwner(_history.gameObject))
      {
        _history.TakeOwnership();
        SendCustomEventDelayedSeconds(nameof(_ResumePlaybackAfterTransfer), 1f);
        return;
      }
      _endedLocally = false;
      CancelSkip();
      if (_forwardInterval >= 0)
      {
        _forwardAtMs = Networking.GetServerTimeInMilliseconds() + Mathf.RoundToInt(_forwardInterval * 1000f);
        if (_forwardAtMs == 0) _forwardAtMs = 1;
        SendCustomEventDelayedSeconds(nameof(AutoForward), _forwardInterval);
      }
      else ClearPlaylistIndexes();
      _syncedState = (byte)PlayerState.Idle;
      ActiveHandler.Stop();
    }

    public void AutoForward()
    {
      if (_forwardAtMs == 0 || SyncedState != PlayerState.Idle || _claimingOwnership ||
          (!_isLocal && !IsObjectOwner)) return;

      // A delayed event cannot be cancelled. Even if it belonged to a
      // different owner or track, it may only consume the current due item.
      int remaining = _forwardAtMs - Networking.GetServerTimeInMilliseconds();
      if (remaining > 0)
      {
        SendCustomEventDelayedSeconds(nameof(AutoForward), remaining * 0.001f);
        return;
      }
      if (!_isLocal && Utilities.IsValid(_queue) && !Networking.IsOwner(_queue.gameObject))
      {
        _queue.TakeOwnership();
        SendCustomEventDelayedSeconds(nameof(AutoForward), 1f);
        return;
      }
      _forwardAtMs = 0;
      Advance(false);
      if (!_isLocal && SyncedState == PlayerState.Idle) RequestSerialization();
    }

    public void Forward()
    {
      Advance(false);
    }

    private bool Advance(bool failed)
    {
      if (Utilities.IsValid(_queue) && _queue.TrackCount > 0)
      {
        int index = NextQueueIndex();
        var track = _queue.GetTrack(index);
        if (failed && (!Utilities.IsValid(track) || ResolveHandlerIndexForTrack(track) < 0)) return false;
        PlayQueueTrack(index);
        return true;
      }

      int next = NextPlaylistIndex(failed, true);
      if (next < 0) return false;
      if (failed)
      {
        int count = ActivePlaylist.TrackCount;
        if (_skipped.Length != count) _skipped = new byte[count];
        if (_playingTrackIndex < count) _skipped[_playingTrackIndex] = 1;
      }
      SelectPlaylistTrack(ActivePlaylist, next, failed);
      return true;
    }

    private int NextPlaylistIndex(bool failed, bool choose)
    {
      var playlist = ActivePlaylist;
      if (!Utilities.IsValid(playlist) || _playingTrackIndex < 0) return -1;
      int count = playlist.TrackCount;
      if (count == 0) return -1;
      if (!failed)
        return _shuffle ? GetRandomIndex(count, _playingTrackIndex) : (_playingTrackIndex + 1 < count ? _playingTrackIndex + 1 : 0);

      // One bounded pass, including shuffle. Reservoir sampling gives each
      // remaining position an equal chance without allocating a candidate list.
      int next = -1;
      int candidates = 0;
      int index = _playingTrackIndex;
      for (int i = 0; i < count; i++)
      {
        index = index + 1 < count ? index + 1 : 0;
        if (index == _playingTrackIndex || (_skipped.Length == count && _skipped[index] != 0)) continue;
        var track = playlist.GetTrack(index);
        if (!Utilities.IsValid(track) || ResolveHandlerIndexForTrack(track) < 0) continue;
        if (!choose || !_shuffle) return index;
        candidates++;
        if (UnityEngine.Random.Range(0, candidates) == 0) next = index;
      }
      return next;
    }
  }
}
