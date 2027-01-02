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
    Add(h + "two candidates", mode != 10 && b.c.sentEvents != 0, why);
  }

  // Let a queue update arrive while the reply and the player's next track
  // are still missing. This must not take both q1 and q2 for the same end.
  void ForwardRace()
  {
    // 0 silent owner, 1/2 controller late with/without a gap, 3/4 queue
    // or history late, 5 bad row, 6/7 late lists and a short second track,
    // 8 same-frame choices, 9 first selection from a queue.
    int mode = seed % 10;
    r = new Run(new Sc { people = 2, fwd = mode == 0 ? 21 : mode == 1 || mode == 6 ? 1 : 0 });
    a = r.cl[0];
    b = r.cl[1];
    r.w.Dur = url => url.EndsWith("p0") || (mode == 6 || mode == 7 || mode == 9) && url.EndsWith("q1") ? 4 : 100;
    a.c.dropEvents = 2;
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
      Go(22);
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
