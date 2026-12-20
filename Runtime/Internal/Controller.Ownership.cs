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
    private const float SUSPEND_CONFIRM_SECONDS = 1f;

    private VRCPlayerApi[] _ownerCandidates;
    private bool _ownerCheckScheduled;
    private int _watchedOwnerId = -1;
    private int _watchedTrack;
    private int _probeId;
    private int _probesSent;
    private float _nextProbeTime;
    private bool _sawSuspension;
    private bool _claimingOwnership;

    private bool NeedsOwner => !_isLocal && (SyncedState != PlayerState.Idle || _forwardAtMs != 0);

    private bool IsNextOwner(VRCPlayerApi owner)
    {
      int count = VRCPlayerApi.GetPlayerCount();
      if (count < 2 || !IsLocalPlayerValid || !Utilities.IsValid(owner) || owner.isLocal) return false;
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
      if (_ownerCheckScheduled || !NeedsOwner || IsObjectOwner) return;
      _ownerCheckScheduled = true;
      SendCustomEventDelayedSeconds(nameof(_CheckPlaybackOwner), SUSPEND_CONFIRM_SECONDS);
    }

    // Membership settles after OnPlayerLeft. Re-elect on joins, departures
    // and suspension changes even when the previous candidate is now asleep.
    public override void OnPlayerJoined(VRCPlayerApi player) => MembershipChanged();
    public override void OnPlayerLeft(VRCPlayerApi player) => MembershipChanged();
    public override void OnPlayerSuspendChanged(VRCPlayerApi player) => MembershipChanged();

    private void MembershipChanged()
    {
      ScheduleOwnerCheck();
      ParticipantsChanged();
    }

    private void ObserveOwner()
    {
      ResetProbes();
      ScheduleOwnerCheck();
    }

    public void _CheckPlaybackOwner()
    {
      _ownerCheckScheduled = false;
      if (!NeedsOwner || IsObjectOwner || _claimingOwnership) return;
      var owner = Networking.GetOwner(gameObject);
      if (!IsNextOwner(owner))
      {
        _watchedOwnerId = -1;
        return;
      }

      float now = Time.realtimeSinceStartup;
      if (_watchedOwnerId != owner.playerId || _watchedTrack != _trackVersion)
      {
        _watchedOwnerId = owner.playerId;
        _watchedTrack = _trackVersion;
        ResetProbes();
      }
      if (!Networking.IsNetworkSettled || Networking.IsClogged)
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
      else if (_sawSuspension || now - _nextProbeTime > OWNER_REPLY_SECONDS)
      {
        // Waking up or resuming our own delayed Udon execution cannot be
        // treated as a missed response from the remote owner.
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
      if (!NeedsOwner || !IsObjectOwner || version != _trackVersion || !Utilities.IsValid(caller)) return;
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
