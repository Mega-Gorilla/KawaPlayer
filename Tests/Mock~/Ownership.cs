using System;
using System.Linq;
using VRC.SDKBase;
using Yamadev.YamaStream;
using PS = Yamadev.YamaStream.PlayerState;

public partial class Case
{
  void Suspend(Cl who, bool asleep)
  {
    who.c.player.isSuspended = asleep;
    foreach (var x in r.cl.Where(x => !x.c.gone))
      x.c.In(() => x.k.OnPlayerSuspendChanged(who.c.player));
  }

  // Separate lack of replies from slow media, stale state and local stalls.
  void OwnerWatch()
  {
    int mode = seed / 2 % 14;
    Begin(people: 3, play: false, avpro: seed % 2 == 0);
    var next = r.cl[1];
    string why = $"seed {seed} mode {mode}";
    // Exercise probes even when the periodic notice is lost.
    a.c.dropHeartbeats = mode == 0 || mode == 1 || mode == 5 || mode == 10;
    if (mode == 0 || mode == 1) a.c.LoadTime = _ => 40;
    Op(a, "play", () => a.k.PlayTrack(a.pl, 0));
    Go(4);
    Cl expected = a;
    switch (mode)
    {
      case 0: // Slow load but the second reply gets through.
        a.c.dropEvents = 1;
        Go(20);
        Add(h + "started without the owner", !next.k.IsStarting || next.k.IsPlaying, why);
        break;
      case 1:
        a.c.dropEvents = 2;
        Go(20);
        expected = next;
        Add(h + "start not taken over", !Plays(next, "p0") || !Plays(b, "p0"), why);
        break;
      case 2:
        Suspend(a, true);
        Go(.35);
        Suspend(a, false);
        Go(3);
        break;
      case 3:
        Op(a, "pause", () => a.k.Pause());
        Go(1);
        double position = P(next);
        Suspend(a, true);
        Go(3);
        expected = next;
        Add(h + "pause lost", next.k.SyncedState != PS.Paused || Math.Abs(P(next) - position) > .05, why);
        break;
      case 4:
        Suspend(next, true);
        Suspend(a, true);
        Go(3);
        expected = b;
        break;
      case 5:
        next.c.dropEvents = 1;
        Until(() => a.c.sentEvents == 1, 20);
        Add(h + "no reply in flight", a.c.sentEvents != 1, why);
        r.w.Step(delayedFirst: true, seconds: 5);
        Go(1);
        break;
      case 6:
      case 7:
        next.c.Lag = 28;
        if (mode == 6) Op(a, "stop", () => a.k.Stop());
        else Op(a, "change", () => a.k.PlayTrack(a.pl, 1));
        Go(30);
        Add(h + "old track came back", Cur() != (mode == 6 ? "" : "p1"), why);
        break;
      case 8:
        next.c.clogged = true;
        Go(23);
        Add(h + "probed on a clogged network", next.c.sentEvents != 0, why);
        break;
      case 9:
        Leave(a);
        Go(1);
        expected = next;
        break;
      case 10:
        Leave(next);
        b.c.In(() => b.k.OnPlayerLeft(next.c.player));
        Go(16);
        Add(h + "did not replace candidate", b.c.sentEvents == 0, why);
        break;
      case 11:
        Op(a, "stop", () => a.k.Stop());
        Go(23);
        Add(h + "idle probe", r.cl.Any(x => x.c.sentEvents != 0), why);
        break;
      case 12:
        Suspend(a, true);
        Until(() => (bool)next.k.Get("_sawSuspension"), 2);
        Go(.5);
        Suspend(a, false);
        Go(.3);
        Suspend(a, true);
        Go(.4);
        Suspend(a, false);
        Go(2);
        break;
      case 13:
        r.w.Dur = _ => 3;
        Op(a, "single", () => a.k.PlayTrack(a.pl.GetTrack(0)));
        Until(() => next.k.IsIdle && a.k.IsIdle, 12);
        Add(h + "empty deadline", (int)a.k.Get("_forwardAtMs") != 0, why);
        break;
    }
    Add(h + "wrong owner", r.w.serverOwner["C"] != expected.c.id, why);
    Add(h + "second peer probed early", mode != 10 && b.c.sentEvents != 0, why);
  }

  // Count requests, not just the final owner. A quick second transfer can
  // otherwise hide a race when the first peer recovers near the turn change.
  void OwnerRecovery()
  {
    int mode = seed / 2 % 14;
    Begin(people: 3, play: false, dur: 180, avpro: seed % 2 == 0);
    var first = r.cl[1];
    // 0–5: healthy owner, 6–9: first peer congested, 10–13: staggered contact.
    bool waiting = (mode >= 4 && mode <= 7) || (mode >= 10 && mode % 2 == 1);
    if (waiting) a.c.LoadTime = _ => 115;
    if (mode >= 12) Suspend(first, true);
    Op(a, "playlist", () => a.k.PlayTrack(a.pl, 0));
    Go(4);
    if (mode == 2 || mode == 3) Op(a, "pause", () => a.k.Pause());
    foreach (var x in r.cl) x.c.ownerClaims = 0;
    string why = $"seed {seed} mode {mode}";
    if (mode < 6)
    {
      if (mode % 2 == 0) first.c.eventDelay = 8.5;
      else first.c.dropEvents = 100;
      Go(100);
      Add(h + "healthy owner replaced", !Owns(a) || r.cl.Any(x => x.c.ownerClaims != 0), why);
      Add(h + "quiet owner not heard", a.c.sentEvents == 0 || first.c.sentEvents + b.c.sentEvents != 0, why);
      Add(h + "too many notices", a.c.sentEvents > 13, why);
      Add(h + "playback changed", mode < 2 ? !Plays(b, "p0") :
        mode < 4 ? b.k.SyncedState != PS.Paused : !b.k.IsStarting, why);
      return;
    }

    if (mode >= 12)
    {
      // A candidate wakes while its peer is already probing the silent owner.
      a.c.dropEvents = 100;
      // The initial playback sync shifts the first probe by one check.
      Go(waiting ? 9.42 : 10.44);
      Suspend(first, false);
      Go(35);
      Add(h + "peers disagreed after wake", Owns(a) || r.cl.Sum(x => x.c.ownerClaims) != 1, why);
      return;
    }

    if (mode >= 10)
    {
      // Lose the first notice, deliver the first reply, then lose the owner.
      // Counting the reply only on the asking peer separates the two clocks
      // by a full turn, so both peers would claim at the same time.
      a.c.dropHeartbeats = true;
      Go(13);
      Add(h + "first probe not answered", a.c.sentEvents != 1 || first.c.sentEvents != 1, why);
      a.c.dropEvents = 100;
      Go(25);
      Add(h + "peers disagreed after reply", !Owns(first) || r.cl.Sum(x => x.c.ownerClaims) != 1, why);
      return;
    }

    bool sleep = mode % 2 == 0;
    first.c.clogged = true;
    if (sleep) Suspend(a, true);
    else a.c.dropEvents = 100;
    if (mode >= 8)
    {
      // Vary congestion recovery across both turns.
      Go((sleep ? 11 : 17) + seed / 28 % 20 * .8);
      first.c.clogged = false;
    }
    Go(40);
    Add(h + "missing or duplicate claim", r.cl.Sum(x => x.c.ownerClaims) != 1, why);
    Add(h + "stalled handover", Owns(a) || (mode < 8 && (!Owns(b) || !Plays(b, "p0"))) || Cur() != "p0", why);
  }

  // Both candidates must agree on who acts first after the pair changes.
  void OwnerPair()
  {
    int mode = seed / 2 % 6;
    Begin(people: mode == 2 || mode == 3 ? 4 : 3, dur: 180, avpro: seed % 2 == 0);
    var first = r.cl[1];
    var second = r.cl[2];
    string why = $"seed {seed} mode {mode}";
    double offset = seed / 12 % 25 * .04;
    if (mode <= 1)
    {
      // A sleeps. One candidate is congested and the other wakes during
      // the second turn, just as the congestion clears.
      var sleeper = mode == 0 ? first : second;
      var busy = mode == 0 ? second : first;
      busy.c.clogged = true;
      Suspend(a, true);
      if (mode == 1) Go(1.2);
      Suspend(sleeper, true);
      Go(16 + offset);
      Suspend(sleeper, false);
      busy.c.clogged = false;
      Go(5);
    }
    else if (mode == 5)
    {
      // Both candidates can miss a brief sleep between two timer ticks.
      first.c.clogged = true;
      Suspend(a, true);
      Go(15.5 + offset);
      Suspend(first, true);
      Go(.35);
      first.c.clogged = false;
      Suspend(first, false);
      Go(5);
    }
    else if (mode == 3)
    {
      // A spectator outside the pair must not restart the waiting period.
      a.c.dropEvents = 100;
      for (int i = 0; i < 24; i++) { Suspend(b, i % 2 == 0); Go(1); }
    }
    else
    {
      // A responds once, then falls silent. Change the first or second
      // candidate while the response is in flight.
      a.c.dropHeartbeats = true;
      a.c.eventDelay = .08;
      if (mode == 4) Suspend(first, true);
      var probing = mode == 4 ? second : first;
      Add(h + "no initial probe", !Until(() => probing.c.sentEvents > 0, 20), why);
      Go(offset);
      if (mode == 2) Suspend(second, true);
      else Suspend(first, false);
      Add(h + "no initial response", !Until(() => a.c.sentEvents > 0, 1), why);
      a.c.dropEvents = 100;
      Go(32);
    }
    Add(h + "wrong candidate", !Owns(first), why);
    Add(h + "claim count", r.cl.Sum(x => x.c.ownerClaims) != 1, why);
  }

  // B recovers q1 from the queue before A's selection arrives. C receives
  // B's selection before the queue, then takes over the same short track.
  void QueueHandover()
  {
    Begin(people: 3, play: false, fwd: 0, avpro: seed % 2 == 0);
    var mid = r.cl[1];
    r.w.Dur = url => url.EndsWith("p0") ? 4 : url.EndsWith("q1") ? 3 : 100;
    Op(a, "play", () => {
      a.k.PlayTrack(a.pl, 0);
      a.q.AddTracks(new[] { T("q1"), T("q2") });
    });
    Go(4);
    if (seed / 2 % 2 == 0) mid.c.Due("C", r.w.now + 8);
    b.c.Due("Q", r.w.now + 10 + seed / 4 % 6 * .5);
    string why = $"seed {seed}";
    Add(h + "no first track", !Until(() => Cur() == "q1", 4), why);
    Go(.25);
    Suspend(a, true);
    Add(h + "no first handover", !Until(() => Owns(mid), 5), why);
    Go(.4);
    Add(h + "wrong ordering", TrackUtils.GetTitle(b.k.Track) != "q1" || b.q.TrackCount != 2, why);
    Suspend(mid, true);
    Go(20);
    Add(h + "wrong final track", !Owns(b) || Cur() != "q2" || b.q.TrackCount != 0, why);
    Add(h + "duplicate history", string.Join(",", b.h.Tracks.Select(TrackUtils.GetTitle)) != "p0,q1", why);
  }

  // The last visible row is gone, but the previous owner already chose it.
  // Vary local delay so the old video ends around the frame of the handover.
  void QueueLast()
  {
    Begin(play: false, fwd: 0, avpro: seed % 2 == 0);
    r.w.Dur = url => url.EndsWith("p0") ? 4 : 100;
    Op(a, "single", () => {
      a.k.PlayTrack(a.pl.GetTrack(0));
      a.q.AddTrack(T("q1"));
    });
    Go(4);
    b.c.In(() => b.k.LocalDelay = -(1f + seed / 2 % 65 * .02f));
    b.c.Due("C", r.w.now + 8);
    string why = $"seed {seed}";
    Add(h + "no first track", !Until(() => Cur() == "q1", 4), why);
    Go(.25);
    Add(h + "queue did not arrive first", b.q.TrackCount != 0 || TrackUtils.GetTitle(b.k.Track) != "p0", why);
    Suspend(a, true);
    Go(17);
    Add(h + "lost last item", !Owns(b) || !Plays(b, "q1") || b.q.TrackCount != 0 || b.h.TrackCount != 1, why);
  }

  // Let a queue update arrive while the reply and the player's next track
  // are still missing. This must not take both q1 and q2 for the same end.
  void ForwardRace()
  {
    // 0 silent owner, 1/2 controller late with/without a gap, 3/4 queue
    // or history late, 5 bad row, 6/7 late lists and a short second track,
    // 8 same-frame choices, 9 first selection from a queue.
    int mode = seed % 10;
    r = new Run(new Sc { people = 2, fwd = mode == 0 ? 24 : mode == 1 || mode == 6 ? 1 : 0 });
    a = r.cl[0];
    b = r.cl[1];
    r.w.Dur = url => url.EndsWith("p0") || (mode == 6 || mode == 7 || mode == 9) && url.EndsWith("q1") ? 4 : 100;
    if (mode == 0) a.c.dropEvents = 100;
    a.c.In(() => {
      if (mode == 5) a.q.AddTrack(TrackUtils.NewTrack(VideoPlayerType.AVProVideoPlayer, "bad", new VRCUrl("bad://foo")));
      a.q.AddTracks(new[] { T("q1", true), T("q2", true) });
      if (mode != 9) a.k.PlayTrack(a.pl, 0);
      if (mode == 8)
      {
        a.k.PlayQueueTrack(0);
        a.k.PlayTrack(a.pl, 2);
      }
    });
    if (mode == 9)
    {
      Go(1);
      b.c.Due("Q", r.w.now + 8);
      Op(a, "first from queue", () => a.k.PlayQueueTrack(0));
      bool seen = Until(() => TrackUtils.GetTitle(b.k.Track) == "q1", 1);
      Add("initial queue did not lag", !seen || b.q.TrackCount != 2, $"seed {seed}");
      Suspend(a, true);
      Go(16);
      Add("first track taken twice", !Owns(b) || Cur() != "q2" || b.q.TrackCount != 0 || b.h.TrackCount != 1, $"seed {seed}");
      return;
    }
    if (mode == 8)
    {
      Go(3);
      Suspend(a, true);
      Go(4);
      Add("same-frame selection undone", !Owns(b) || Cur() != "p2" || b.q.TrackCount != 1, $"seed {seed}");
      return;
    }
    Go(mode < 2 || mode == 6 ? 6 : 4);
    if (mode == 0)
    {
      b.c.Lag = .06;
      Go(26);
      Add("silent owner kept deadline", !Owns(b), $"seed {seed}");
    }
    else if (mode == 5)
    {
      Add("bad track already gone", a.q.TrackCount != 3 || Cur() != "p0", $"seed {seed}");
      Op(a, "bad", () => a.k.PlayQueueTrack(0));
      Add("bad track counted as playback", a.q.TrackCount != 2 || Cur() != "p0", $"seed {seed}");
      Go(7);
    }
    else
    {
      if (mode == 1) Until(() => (int)b.k.Get("_forwardAtMs") != 0, 2);
      bool delayQueue = mode == 3 || mode == 6;
      b.c.Due(delayQueue ? "Q" : mode < 3 ? "C" : "H", r.w.now + 8);
      bool arrived = Until(() => mode < 3 ? b.q.TrackCount == 1 : TrackUtils.GetTitle(b.k.Track) == "q1", 2);
      Add("first part did not arrive", !arrived, $"seed {seed}");
      bool late = mode < 3 ? TrackUtils.GetTitle(b.k.Track) != "q1" :
        delayQueue ? b.q.TrackCount == 2 : b.h.TrackCount == 0;
      Add("delayed part already arrived", !late, $"seed {seed}");
      Suspend(a, true);
      Go(16);
      Add("did not take over", !Owns(b), $"seed {seed}");
    }
    string why = $"seed {seed} mode {mode} now {r.w.now} song {Cur()} queue {b.q.TrackCount} history {b.h.TrackCount}";
    if (mode == 6 || mode == 7)
      Add("short track ended during transfer", Cur() != "q2" || b.q.TrackCount != 0 || b.h.TrackCount != 2, why);
    else
      Add("one track after missed replies", Cur() != "q1" || b.q.TrackCount != 1 || b.h.TrackCount != 1, why);
  }

  // The end of p0 sets a nine-second deadline. Transfer four seconds later.
  void ForwardDeadline()
  {
    int mode = seed / 2 % 5;
    Begin(people: 3, dur: 6, fwd: 9, avpro: seed % 2 == 0);
    var next = r.cl[1];
    Op(a, "queue", () => a.q.AddTracks(new[] { T("q1"), T("q2") }));
    string why = $"seed {seed} mode {mode}";
    if (!Until(() => (int)a.k.Get("_forwardAtMs") != 0, 6))
    {
      Add(h + "no deadline", true, why);
      return;
    }
    int deadline = (int)a.k.Get("_forwardAtMs");
    Go(4);
    if (mode == 0) Leave(a);
    else if (mode == 1) Suspend(a, true);
    else Op(next, "take over", () => next.k.TakeOwnership());
    Go(2.5);
    Add(h + "deadline changed", !Owns(next) || (int)next.k.Get("_forwardAtMs") != deadline, why);
    if (mode == 2) Op(next, "cancel", () => next.k.Stop());
    if (mode == 3) Op(next, "replace", () => next.k.PlayTrack(next.pl, 2));
    if (mode == 4) Op(a, "take back", () => a.k.TakeOwnership());
    Go(2.3);
    Add(h + "advanced early", next.q.TrackCount != 2, why);
    Go(.6);
    bool cancelled = mode == 2 || mode == 3;
    string expected = mode == 2 ? "" : mode == 3 ? "p2" : "q1";
    Add(h + "wrong track after deadline", Cur() != expected || (int)next.k.Get("_forwardAtMs") != 0, why);
    Add(h + "lost or repeated queue entry", next.q.TrackCount != (cancelled ? 2 : 1) || next.h.TrackCount != 1, why);
  }
}
