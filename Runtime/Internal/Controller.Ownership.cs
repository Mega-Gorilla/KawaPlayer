using UnityEngine;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

namespace Yamadev.YamaStream
{
  public partial class Controller
  {
    // During quiet playback a healthy owner can be heard even when the
    // candidate cannot send a probe. Normal synchronization takes precedence.
    private const float OWNER_HEARTBEAT_SECONDS = 8f;
    private const float OWNER_QUIET_SECONDS = 12f;
    private const float OWNER_REPLY_SECONDS = 4f;
    private const int OWNER_PROBES = 2;
    private const float OWNER_CHECK_SECONDS = 1f;

    // Two reply waits and a margin for the transfer before the next turn.
    private const float OWNER_TURN_SECONDS = (OWNER_PROBES + 1) * OWNER_REPLY_SECONDS;

    private VRCPlayerApi[] _ownerCandidates;
    private float _lastOwnerContact;
    private float _firstTurnAt;
    private bool _watchingSleep;
    private int _otherCandidateId = -1;
    private float _checkScheduledAt = -1f;
    private int _watchedOwnerId = -1;
    private int _watchedTrack;
    private int _probesSent;
    private float _nextProbeTime;
    private bool _sawSuspension;
    private bool _claimingOwnership;

    private bool NeedsOwner => !_isLocal && (SyncedState != PlayerState.Idle || HasPendingForward);

    // For either of the first two awake peers, the other is the smallest
    // eligible ID apart from its own. Changes further down do not affect us.
    private bool IsOwnerCandidate(VRCPlayerApi owner, out int otherId)
    {
      otherId = -1;
      int count = VRCPlayerApi.GetPlayerCount();
      if (count < 2 || !IsLocalPlayerValid || !Utilities.IsValid(owner) || owner.isLocal) return false;
      if (_ownerCandidates == null || _ownerCandidates.Length < count)
        _ownerCandidates = new VRCPlayerApi[count];
      VRCPlayerApi.GetPlayers(_ownerCandidates);
      int localId = LocalPlayer.playerId;
      for (int i = 0; i < count; i++)
      {
        var player = _ownerCandidates[i];
        if (!Utilities.IsValid(player) || player.isLocal || player.playerId == owner.playerId || player.isSuspended) continue;
        int id = player.playerId;
        if (id < localId && otherId >= 0 && otherId < localId) return false;
        if (otherId < 0 || id < otherId) otherId = id;
      }
      return true;
    }

    private bool HasOwnerTurn()
    {
      if (_otherCandidateId < 0) return true;
      float elapsed = Mathf.Max(0f, Time.realtimeSinceStartup - _firstTurnAt);
      bool first = (int)(elapsed / OWNER_TURN_SECONDS) % 2 == 0;
      if (first != (LocalPlayer.playerId < _otherCandidateId)) return false;
      // Leave two checks clear before switching peers during sleep.
      return !_watchingSleep || elapsed % OWNER_TURN_SECONDS < OWNER_TURN_SECONDS - 2f * OWNER_CHECK_SECONDS;
    }

    // Replacing either candidate starts a fresh first turn. It does not
    // count as a response or extend the wait for outstanding list data.
    private void RestartTurns(bool sleeping)
    {
      _watchingSleep = sleeping;
      _firstTurnAt = Time.realtimeSinceStartup + (sleeping ? OWNER_REPLY_SECONDS : OWNER_QUIET_SECONDS);
      ResetProbes();
    }

    private void ResetProbes()
    {
      _probesSent = 0;
      _sawSuspension = false;
      _nextProbeTime = Time.realtimeSinceStartup + OWNER_QUIET_SECONDS;
    }

    private void ScheduleOwnerCheck()
    {
      if (_checkScheduledAt >= 0f || !NeedsOwner || VRCPlayerApi.GetPlayerCount() < 2) return;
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
      if (Utilities.IsValid(player) && !player.isSuspended)
      {
        // A candidate can sleep and wake between ticks. Both peers must
        // restart together even when they still see the same pair.
        if (player.playerId == _watchedOwnerId) ObserveOwner();
        else if (player.isLocal || player.playerId == _otherCandidateId) _watchedOwnerId = -1;
      }
      ScheduleOwnerCheck();
    }

    private void ObserveOwner()
    {
      _lastOwnerContact = Time.realtimeSinceStartup;
      RestartTurns(false);
      ScheduleOwnerCheck();
    }

    public void _CheckPlaybackOwner()
    {
      float now = Time.realtimeSinceStartup;
      bool interrupted = now - _checkScheduledAt >= OWNER_REPLY_SECONDS;
      _checkScheduledAt = -1f;
      if (!NeedsOwner || _claimingOwnership || VRCPlayerApi.GetPlayerCount() < 2) return;
      if (IsObjectOwner)
      {
        if (!Networking.IsClogged && now - _lastOwnerContact >= OWNER_HEARTBEAT_SECONDS)
          AnnounceOwner(_trackVersion);
        ScheduleOwnerCheck();
        return;
      }

      var owner = Networking.GetOwner(gameObject);
      if (!IsOwnerCandidate(owner, out int otherId))
      {
        _watchedOwnerId = -1;
        return;
      }
      if (_watchedOwnerId != owner.playerId || _watchedTrack != _trackVersion ||
          _otherCandidateId != otherId || _watchingSleep != owner.isSuspended)
      {
        _watchedOwnerId = owner.playerId;
        _watchedTrack = _trackVersion;
        _otherCandidateId = otherId;
        RestartTurns(owner.isSuspended);
      }
      // After a stall a timer can run before replies already in transit.
      if (interrupted || !Networking.IsNetworkSettled || Networking.IsClogged)
      {
        ResetProbes();
      }
      else if (!HasOwnerTurn())
      {
        _probesSent = 0;
        _sawSuspension = false;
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
      else if (now >= _nextProbeTime)
      {
        if (_probesSent == OWNER_PROBES)
        {
          TryHandover(false);
          return;
        }
        _probesSent++;
        _nextProbeTime = now + OWNER_REPLY_SECONDS;
        SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(ProbePlaybackOwner), _trackVersion);
      }
      ScheduleOwnerCheck();
    }

    // An answer is also a sign of life for the other candidate. Both must
    // restart their turns together even if the periodic notice was lost.
    private void AnnounceOwner(int version)
    {
      _lastOwnerContact = Time.realtimeSinceStartup;
      SendCustomNetworkEvent(NetworkEventTarget.Others, nameof(PlaybackOwnerAlive), version);
    }

    [NetworkCallable(maxEventsPerSecond: 1)]
    public void ProbePlaybackOwner(int version)
    {
      if (!SharesPlayback || !Utilities.IsValid(NetworkCalling.CallingPlayer)) return;
      // Answer for the requested version while the stop or new track is in transit.
      if (version != _trackVersion || !NeedsOwner) Share();
      AnnounceOwner(version);
    }

    [NetworkCallable(maxEventsPerSecond: 1)]
    public void PlaybackOwnerAlive(int version)
    {
      if (version != _trackVersion) return;
      var caller = NetworkCalling.CallingPlayer;
      if (!Utilities.IsValid(caller) || caller.isSuspended || caller.playerId != _watchedOwnerId || !Networking.IsOwner(caller, gameObject)) return;
      ObserveOwner();
    }

    private void TryHandover(bool suspended)
    {
      var owner = Networking.GetOwner(gameObject);
      if (!NeedsOwner || !Utilities.IsValid(owner) || owner.playerId != _watchedOwnerId ||
          _trackVersion != _watchedTrack || owner.isSuspended != suspended ||
          !IsOwnerCandidate(owner, out int otherId) || otherId != _otherCandidateId || !HasOwnerTurn())
      {
        ResetProbes();
        ScheduleOwnerCheck();
        return;
      }

      // A short track could finish and write stale lists before their
      // updates arrive. Use the normal quiet window, never wait forever.
      if (suspended && Time.realtimeSinceStartup - _lastOwnerContact < OWNER_QUIET_SECONDS &&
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
      ResetProbes();
      ScheduleOwnerCheck();
    }
  }
}
