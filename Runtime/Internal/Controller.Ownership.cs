using UnityEngine;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

namespace Yamadev.YamaStream
{
  public partial class Controller
  {
    // Normal deserialization is a sign of life. On a quiet track only the
    // first awake peer asks, even if everyone is waiting for the first frame.
    private const float OWNER_QUIET_SECONDS = 12f;
    private const float OWNER_REPLY_SECONDS = 4f;
    private const int OWNER_PROBES = 2;
    private const float OWNER_CHECK_SECONDS = 1f;

    private VRCPlayerApi[] _ownerCandidates;
    private float _checkScheduledAt = -1f;
    private int _watchedOwnerId = -1;
    private int _watchedTrack;
    private int _probeId;
    private int _probesSent;
    private float _nextProbeTime;
    private bool _sawSuspension;
    private bool _claimingOwnership;

    private bool NeedsOwner => !_isLocal && (SyncedState != PlayerState.Idle || HasPendingForward);

    private bool IsNextOwner(VRCPlayerApi owner)
    {
      int count = VRCPlayerApi.GetPlayerCount();
      if (count < 2 || !IsLocalPlayerValid || LocalPlayer.isSuspended || !Utilities.IsValid(owner) || owner.isLocal) return false;
      if (_ownerCandidates == null || _ownerCandidates.Length < count)
        _ownerCandidates = new VRCPlayerApi[count];
      VRCPlayerApi.GetPlayers(_ownerCandidates);
      int localId = LocalPlayer.playerId;
      for (int i = 0; i < count; i++)
      {
        var player = _ownerCandidates[i];
        if (!Utilities.IsValid(player) || player.playerId >= localId || player.playerId == owner.playerId) continue;
        if (!player.isSuspended) return false;
      }
      return true;
    }

    private void ResetProbes()
    {
      _probesSent = 0;
      _sawSuspension = false;
      _nextProbeTime = Time.realtimeSinceStartup + OWNER_QUIET_SECONDS;
    }

    private void ScheduleOwnerCheck()
    {
      if (_checkScheduledAt >= 0f || !NeedsOwner || IsObjectOwner) return;
      _checkScheduledAt = Time.realtimeSinceStartup;
      SendCustomEventDelayedSeconds(nameof(_CheckPlaybackOwner), OWNER_CHECK_SECONDS);
    }

    // Membership settles after OnPlayerLeft. Re-elect on joins, departures
    // and suspension changes even when the previous candidate is now asleep.
    public override void OnPlayerJoined(VRCPlayerApi player) => ScheduleOwnerCheck();
    public override void OnPlayerLeft(VRCPlayerApi player) => ScheduleOwnerCheck();
    public override void OnPlayerSuspendChanged(VRCPlayerApi player)
    {
      // A wake between checks separates two short sleeps.
      if (Utilities.IsValid(player) && player.playerId == _watchedOwnerId && !player.isSuspended) ResetProbes();
      ScheduleOwnerCheck();
    }

    private void ObserveOwner()
    {
      ResetProbes();
      ScheduleOwnerCheck();
    }

    public void _CheckPlaybackOwner()
    {
      float now = Time.realtimeSinceStartup;
      bool interrupted = now - _checkScheduledAt >= OWNER_REPLY_SECONDS;
      _checkScheduledAt = -1f;
      if (!NeedsOwner || IsObjectOwner || _claimingOwnership) return;
      var owner = Networking.GetOwner(gameObject);
      if (!IsNextOwner(owner))
      {
        _watchedOwnerId = -1;
        return;
      }

      if (_watchedOwnerId != owner.playerId || _watchedTrack != _trackVersion)
      {
        _watchedOwnerId = owner.playerId;
        _watchedTrack = _trackVersion;
        ResetProbes();
      }
      // After a stall a timer can run before replies already in transit.
      if (interrupted || !Networking.IsNetworkSettled || Networking.IsClogged)
      {
        ResetProbes();
      }
      else if (owner.isSuspended)
      {
        if (_sawSuspension)
        {
          TryHandover(true);
          return;
        }
        _sawSuspension = true;
      }
      else if (_sawSuspension)
      {
        ResetProbes();
      }
      else if (now >= _nextProbeTime)
      {
        if (_probesSent == OWNER_PROBES)
        {
          TryHandover(false);
          return;
        }
        if (_probesSent == 0) _probeId++;
        _probesSent++;
        _nextProbeTime = now + OWNER_REPLY_SECONDS;
        SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(ProbePlaybackOwner), _trackVersion, _probeId);
      }
      ScheduleOwnerCheck();
    }

    [NetworkCallable(maxEventsPerSecond: 1)]
    public void ProbePlaybackOwner(int version, int probe)
    {
      var caller = NetworkCalling.CallingPlayer;
      if (!SharesPlayback || !Utilities.IsValid(caller)) return;
      // A peer may still be waiting for our stop or next selection. Confirm
      // that we are alive for its request and resend our current state.
      if (version != _trackVersion || !NeedsOwner) Share();
      SendCustomNetworkEvent(NetworkEventTarget.Others, nameof(PlaybackOwnerAlive), version, probe, caller.playerId);
    }

    [NetworkCallable(maxEventsPerSecond: 1)]
    public void PlaybackOwnerAlive(int version, int probe, int recipient)
    {
      if (_probesSent == 0 || probe != _probeId || version != _trackVersion || !IsLocalPlayerValid ||
          recipient != LocalPlayer.playerId) return;
      var caller = NetworkCalling.CallingPlayer;
      if (!Utilities.IsValid(caller) || caller.playerId != _watchedOwnerId || !Networking.IsOwner(caller, gameObject)) return;
      ResetProbes();
    }

    private void TryHandover(bool suspended)
    {
      var owner = Networking.GetOwner(gameObject);
      if (!NeedsOwner || !Utilities.IsValid(owner) || owner.playerId != _watchedOwnerId ||
          _trackVersion != _watchedTrack || owner.isSuspended != suspended || !IsNextOwner(owner))
      {
        ObserveOwner();
        return;
      }

      // A short track could finish and write stale lists before their
      // updates arrive. Use the normal quiet window, never wait forever.
      if (suspended && Time.realtimeSinceStartup < _nextProbeTime &&
          ((_queueVersion != 0 && Utilities.IsValid(_queue) && _queue.TakenFromVersion != _queueVersion) ||
           (_historyVersion != 0 && Utilities.IsValid(_history) && _history.LastEndedVersion != _historyVersion)))
      {
        ScheduleOwnerCheck();
        return;
      }

      // Wait one check around the deadline for a selection in transit.
      if (HasPendingForward)
      {
        int left = ForwardRemainingMs;
        int grace = Mathf.RoundToInt(OWNER_CHECK_SECONDS * 1000f);
        if (left > -grace && left <= grace)
        {
          ScheduleOwnerCheck();
          return;
        }
      }

      // Only OnOwnershipTransferred may resume a start or consume a queue item.
      _claimingOwnership = true;
      PrintLog($"Taking over playback from player {owner.playerId} (suspended: {suspended}).");
      Networking.SetOwner(LocalPlayer, gameObject);
      if (_claimingOwnership)
        SendCustomEventDelayedSeconds(nameof(_CheckOwnershipClaim), OWNER_REPLY_SECONDS);
    }

    // A rejected request can leave the old owner in place without a transfer
    // event. Start a fresh observation period, never resume on a timeout.
    public void _CheckOwnershipClaim()
    {
      if (!_claimingOwnership || IsObjectOwner) return;
      _claimingOwnership = false;
      ObserveOwner();
    }
  }
}
