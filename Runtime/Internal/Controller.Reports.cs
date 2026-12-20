using UnityEngine;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

namespace Yamadev.YamaStream
{
  public partial class Controller
  {
    // Only an actual error opens a round. No polling, persistent network
    // state or change in ownership is needed for this local diagnostic.
    private int[] _playingIds = new int[0];
    private int _round;
    private int _roundCounter;
    private int _roundOwner;
    private bool _pollQueued;
    private bool _publishQueued;
    private bool _reportedPlaying;

    // The owner's aggregate and the local view are separate. Removing
    // a name for display must never change the answers being collected.
    private int[] _answers = new int[0];
    public int[] PlayingIds => _playingIds;
    private bool CanReport => _skipFailedTracks && !_isLocal && SyncedState == PlayerState.Playing;
    private bool NeedsReports => CanReport && (_failedHere || WaitingToRetry);

    private void ResetReports()
    {
      _round = 0;
      if (_answers.Length > 0) _answers = new int[0];
      _reportedPlaying = false;
      if (_playingIds.Length > 0)
      {
        _playingIds = new int[0];
        NotifyRecovery();
      }
    }

    private void ParticipantsChanged()
    {
      if (!_skipFailedTracks || _isLocal) return;
      ResetReports();
      if (NeedsReports) SendCustomEventDelayedSeconds(nameof(_AskWhoIsPlaying), 1f);
    }

    public void _AskWhoIsPlaying()
    {
      if (!NeedsReports || _round != 0 || VRCPlayerApi.GetPlayerCount() < 2) return;
      SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(RequestPlayingList), _trackVersion);
    }

    [NetworkCallable(maxEventsPerSecond: 2)]
    public void RequestPlayingList(int version)
    {
      if (!CanReport || !IsObjectOwner || _pollQueued || version != _trackVersion) return;
      _pollQueued = true;
      SendCustomEventDelayedSeconds(nameof(_PollPlayingList), 0.2f);
    }

    public void _PollPlayingList()
    {
      _pollQueued = false;
      if (!CanReport || !IsObjectOwner || VRCPlayerApi.GetPlayerCount() < 2) return;
      _roundCounter++;
      SendCustomNetworkEvent(NetworkEventTarget.All, nameof(CheckPlaying), _trackVersion, _roundCounter);
    }

    private bool SentByOwner()
    {
      var caller = NetworkCalling.CallingPlayer;
      return Utilities.IsValid(caller) && Networking.IsOwner(caller, gameObject);
    }

    [NetworkCallable(maxEventsPerSecond: 3)]
    public void CheckPlaying(int version, int round)
    {
      if (!CanReport || version != _trackVersion || !SentByOwner()) return;
      ResetReports();
      _round = round;
      _roundOwner = Networking.GetOwner(gameObject).playerId;
      ReportIfChanged();
    }

    private void ReportIfChanged()
    {
      if (_round == 0 || !CanReport) return;
      bool playing = IsPlaying && !_endedLocally && !WaitingToRetry && !_failedHere;
      if (_reportedPlaying == playing) return;
      _reportedPlaying = playing;
      SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(ReportPlayback), _trackVersion, _round, _roundOwner, playing);
    }

    [NetworkCallable(maxEventsPerSecond: 5)]
    public void ReportPlayback(int version, int round, int owner, bool playing)
    {
      if (!CanReport || !IsObjectOwner || owner != LocalPlayer.playerId || version != _trackVersion ||
          round == 0 || round != _round) return;
      var caller = NetworkCalling.CallingPlayer;
      if (!Utilities.IsValid(caller) || caller.isSuspended) return;
      int id = caller.playerId;
      int index = System.Array.IndexOf(_answers, id);
      if (playing == (index >= 0)) return;
      if (playing) _answers = _answers.Add(id);
      else _answers = _answers.Remove(index);

      // Coalesce all answers into one broadcast. Only the owner can publish.
      if (_publishQueued) return;
      _publishQueued = true;
      SendCustomEventDelayedSeconds(nameof(_PublishPlayingList), 0.2f);
    }

    public void _PublishPlayingList()
    {
      _publishQueued = false;
      if (_round == 0 || !IsObjectOwner || !CanReport) return;
      SendCustomNetworkEvent(NetworkEventTarget.All, nameof(ReceivePlayingList), _trackVersion, _round, _answers);
    }

    [NetworkCallable(maxEventsPerSecond: 5)]
    public void ReceivePlayingList(int version, int round, int[] ids)
    {
      if (!CanReport || version != _trackVersion || round == 0 || round != _round ||
          !SentByOwner() || ids == null) return;
      int self = System.Array.IndexOf(ids, LocalPlayer.playerId);
      if (self < 0) _playingIds = ids;
      else
      {
        _playingIds = new int[ids.Length - 1];
        if (self > 0) System.Array.Copy(ids, 0, _playingIds, 0, self);
        if (self < ids.Length - 1) System.Array.Copy(ids, self + 1, _playingIds, self, ids.Length - self - 1);
      }
      if (!NeedsReports) return;
      if (WaitingToRetry && _playingIds.Length > 0) SetRetryDeadline();
      NotifyRecovery();
    }
  }
}
