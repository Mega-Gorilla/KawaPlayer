using System;
using System.Collections.Generic;
using System.Linq;
using Yamadev.YamaStream;
using VRC.SDKBase;
using VRC.SDK3.Components.Video;
using VRC.SDK3.Video.Components.Base;
using PS = Yamadev.YamaStream.PlayerState;

// The findings F12 to F22, F27 and F28 of the reviews of pull request #393, each as it was found.
public partial class Case
{
  // Unity Video Player at times stands still when a video that just got ready is moved twice within a moment:
  // the owner pauses just as b's video gets ready.
  void F12()
  {
    Begin(dur: 100, avpro: false);
    double load = 1 + rnd.NextDouble();
    b.c.LoadTime = _ => load;
    Go(10);
    int k = ready[1];
    Op(b, "resync", () => b.k.Reload());
    double off = rnd.NextDouble() * .3 - .2;
    r.w.At(r.w.now + load + off, () => a.c.In(() => a.k.Pause()));
    int n = b.vp[vi].asked.Count;
    if (!Until(() => ready[1] > k, 4)) { Not(); return; }
    var at = new List<double>();
    double e = r.w.now + 3;
    do
    {
      for (; n < b.vp[vi].asked.Count; n++) at.Add(r.w.now);
      r.w.Step();
    } while (r.w.now < e);
    Add("moved twice within 0.9 s of getting ready", at.Zip(at.Skip(1), (x, y) => y - x).Any(x => x < .9), $"seed {seed}");
    Add("plays on in the pause", a.k.IsPlaying || b.k.IsPlaying, $"seed {seed}");
    Add("apart in the pause", Math.Abs(P(a) - P(b)) > .35, $"seed {seed} {P(a):0.00} {P(b):0.00}");
  }

  // Tracks are picked one over the other while they load, with ReSyncs: the end of an earlier one does not end the picked one.
  void F13()
  {
    bool local = rnd.Next(8) == 0;
    Begin(people: 2 + rnd.Next(2), local: local, play: false, fwd: rnd.Next(2) == 0 ? -1 : 2);
    double[] lengths = { 4, 9, 14, 300 };
    double da = lengths[rnd.Next(4)], db = lengths[rnd.Next(4)], dc = rnd.Next(4) == 0 ? 9 : 60;
    bool never = rnd.Next(6) == 0;
    double la = 2 + rnd.NextDouble() * 18, lb = 2 + rnd.NextDouble() * 22, lc = 5 + rnd.NextDouble() * 20;
    r.w.Dur = u => u.EndsWith("A") ? da : u.EndsWith("B") ? db : dc;
    foreach (var x in r.cl)
    {
      double j = rnd.NextDouble() * .6;
      x.c.LoadTime = u => u.EndsWith("A") ? la + j : u.EndsWith("B") ? lb + j : never ? -1 : lc + j;
    }

    var opened = new HashSet<int>();
    var seen = r.sample;
    r.sample = (x, ev) =>
    {
      seen(x, ev);
      if (ev == "Ready" && x.vp[vi].url == "https://v/C") opened.Add(x.c.id);
    };
    Op(a, "A", () => a.k.PlayTrack(T("A")));
    Go(5.3 + rnd.NextDouble() * 3);
    if (rnd.Next(4) > 0)
    {
      Op(a, "B", () => a.k.PlayTrack(T("B")));
      Go(5.3 + rnd.NextDouble() * 3);
    }

    var by = r.cl[rnd.Next(r.cl.Count)];
    Op(by, "C", () => by.k.PlayTrack(T("C")));
    double picked = r.w.now, over = -1, openedAt = -1;
    bool lost = false;
    var again = Enumerable.Range(0, 1 + rnd.Next(2)).Select(_ => picked + 5.3 + rnd.NextDouble() * 14).OrderBy(x => x).ToList();
    while (r.w.now < picked + 110)
    {
      r.w.Step();
      if (again.Count > 0 && r.w.now >= again[0])
      {
        again.RemoveAt(0);
        var x = rnd.Next(3) > 0 ? Owner() : r.cl[rnd.Next(r.cl.Count)];
        Op(x, "resync", () => x.k.Reload());
      }

      if (openedAt < 0 && opened.Contains(Owner().c.id)) openedAt = r.w.now;
      if (over < 0 && Cur() != "C")
      {
        over = r.w.now;
        lost = openedAt < 0;
      }
    }

    var o = Owner();
    // With no answer, and no earlier video that ended after the pick, the picked one goes on loading: that is known.
    if (never) Add("no answer: not over after 110 s, with short earlier ones", over < 0 && da < 20 && db < 20 && (!o.k.IsLoading || (bool)o.k.Get("_overUnlessReady")), $"seed {seed}");
    else Add("the picked one is over before it opened", lost && !r.w.errors.Contains("RATE LIMIT"), $"seed {seed}");
    // An earlier one that opens last stays on for everyone: that is known.
    if (!never && dc == 9 && (over >= 0 || o.vp[vi].url == "https://v/C"))
      Add("a short picked one is not over 30 s after it opened", openedAt > 0 && (over < 0 || over - openedAt > 30), $"seed {seed}");
    Add("states differ", r.cl.Any(x => x.k.SyncedState != a.k.SyncedState), $"seed {seed}");
  }

  // The earlier video ends at the new owner while another load is unanswered, and that load fails: the picked one is tried again.
  void F13Error()
  {
    Begin(play: false, fwd: rnd.Next(2) == 0 ? 0 : 1.5f);
    double d0 = 1.35 + rnd.NextDouble() * .55;
    bool noRetry = rnd.Next(4) == 0, late = rnd.Next(2) == 0;
    r.w.Dur = u => u.EndsWith("p0") ? d0 : 200;
    a.c.LoadTime = u => u.EndsWith("p0") ? 30 : late ? .8 : 3;
    b.c.LoadTime = _ => 9;
    Op(a, "p0", () => a.k.PlayTrack(a.pl, 0));
    Go(late ? 7.5 : 5.3);
    b.c.LoadTime = u => u.EndsWith("p0") ? 9 : -1;
    Op(a, "p1", () => a.k.PlayTrack(a.pl, 1));
    if (!Until(() => ready[1] > 0, 20) || P(b) > d0 - .4) { Not(); return; }
    Go(.02);
    if (a.k.SyncedState != PS.Playing) { Not(); return; }
    Op(a, "seek back", () => a.k.SetTime(.1f + (float)rnd.NextDouble() * .4f));
    Go(.22);
    Op(b, "own", () => b.k.TakeOwnership());
    if (!Until(() => !b.vp[vi].IsPlaying, 3)) { Not(); return; }
    if (rnd.Next(3) > 0) Go(rnd.NextDouble() * .95);
    Add("over before the error", Cur() != "p1", $"seed {seed}");
    if (Cur() != "p1") return;
    b.c.LoadTime = _ => 3;
    if (noRetry) b.k.Set("_maxErrorRetry", 0);
    Op(b, "the other load fails", () => b.vp[vi].h.OnVideoError(VideoError.PlayerError));
    Go(noRetry ? 4 : 14);
    string g = h + (noRetry ? "no retry: " : late ? "the retry waits: " : "a retry at once: ");
    Add(g + "the picked one was skipped", Cur() != "p1", $"seed {seed} {Cur()}");
    if (!noRetry) Add(g + "not played again", !b.k.IsPlaying, $"seed {seed}");
  }

  // The owner seeks back just after b got ready near the end, and b becomes the owner before it has moved: not over.
  void F14()
  {
    Begin(people: 2 + rnd.Next(2), dur: 30, play: false, fwd: rnd.Next(2) == 0 ? -1 : 2);
    b = r.cl[1];
    foreach (var x in r.cl)
    {
      double t = 1 + rnd.NextDouble();
      x.c.LoadTime = _ => t;
    }

    double load = b.c.LoadTime("");
    bool loop = rnd.Next(4) == 0;
    if (loop) Op(a, "loop", () => a.k.Loop = true);
    Op(a, "A", () => a.k.PlayTrack(T("A")));
    Go(6);
    double at = 28.5 + rnd.NextDouble() * 1.45;
    Until(() => P(a) >= at - load, 40);
    int k = ready[1];
    Op(b, "resync", () => b.k.Reload());
    if (!Until(() => ready[1] > k, 4) || Cur() != "A") { Not(); return; }
    Go(rnd.NextDouble() * 1.1);
    if (Cur() != "A" || a.k.SyncedState != PS.Playing) { Not(); return; }
    // The mock sends what one frame shares twice as two messages with one server time, where VRChat sends the last only.
    if (P(a) < .05) Go(.1);
    float to = rnd.Next(3) > 0 ? 5f : 20f;
    Op(a, "seek " + to, () => a.k.SetTime(to));
    double t0 = r.w.now;
    // Before the seek has reached b, b goes by its own video: that is known, and not what this is about.
    Go(.25 + rnd.NextDouble());
    bool own = rnd.Next(4) > 0;
    if (own) Op(b, "own", () => b.k.TakeOwnership());
    Go(3);
    string g = (loop ? "loop, " : "once, ") + (own ? "the owner changes: " : "no owner change: ");
    double want = to + r.w.now - t0;
    Add(g + "over", r.cl.Any(x => x.k.SyncedState != PS.Playing), $"seed {seed}");
    if (r.cl.All(x => x.k.SyncedState == PS.Playing))
      Add(g + "off by 1.2 s", r.cl.Any(x => Math.Abs(P(x) - want) > 1.2), $"seed {seed} want {want:0.0} {string.Join(",", r.cl.Select(x => $"{P(x):0.0}"))}");
  }

  // Section repeat: b passes the section's end while a shared time waits, and becomes the owner.
  void F15()
  {
    Begin();
    double end = 48.8 + rnd.NextDouble() * .6, start = end - 2 - rnd.NextDouble() * 3, load = 1 + rnd.NextDouble();
    b.c.LoadTime = _ => load;
    Op(a, "section", () =>
    {
      a.k.SetTime((float)start);
      a.k.Repeat = RepeatUtils.GetPackedData(RepeatUtils.NewRepeatStatus(true, (float)start, (float)end));
    });
    Go(.3);
    double at = end - .05 - rnd.NextDouble() * .6 - load;
    if (at < start) at += end - start;
    if (!Until(() => P(a) >= at && P(a) < at + .06, 30)) { Not(); return; }
    int k = ready[1];
    Op(b, "resync", () => b.k.Reload());
    if (!Until(() => ready[1] > k, 9)) { Not(); return; }
    Go(rnd.NextDouble() * .4);
    float to = (float)(start + rnd.NextDouble() * (end - start));
    Op(a, "seek " + to, () => a.k.SetTime(to));
    Go(.25 + rnd.NextDouble() * .4);
    bool own = rnd.Next(4) > 0;
    if (own) Op(b, "own", () => b.k.TakeOwnership());
    Go(6);
    string g = h + (own ? "the owner changes: " : "no owner change: ");
    Add(g + "the track is over", Cur() != "p0", $"seed {seed} {Cur()}");
    if (Cur() != "p0") return;
    var o = Owner();
    Add(g + "the section is gone", !RepeatUtils.IsOn(o.k.Repeat), $"seed {seed}");
    Add(g + "outside the section after 6 s", P(o) < start - .8 || P(o) > end + .8 || !o.k.IsPlaying, $"seed {seed} {P(o):0.0} [{start:0.0},{end:0.0}]");
    // Around the turn, one can be at its end while the other has begun again.
    double apart = Math.Abs(P(a) - P(b));
    Add(g + "apart by 1.2 s", apart > 1.2 && apart < end - start - 1.2, $"seed {seed} {apart:0.0}");
  }

  // b's end is held as it becomes the owner, and its delay, a pause or a seek drops what was booked: over once all the same.
  void F16()
  {
    Begin(dur: 30, fwd: rnd.Next(2) == 0 ? 0 : 1.5f);
    double load = 1 + rnd.NextDouble();
    b.c.LoadTime = _ => load;
    Op(a, "seek 26", () => a.k.SetTime(26f));
    double at = 28.9 + rnd.NextDouble() * .6;
    Until(() => P(a) >= at - load, 9);
    int k = ready[1];
    Op(b, "resync", () => b.k.Reload());
    if (!Until(() => ready[1] > k, 4)) { Not(); return; }
    Go(rnd.NextDouble() * .2);
    if (Cur() != "p0" || !a.k.IsPlaying) { Not(); return; }
    float to = (float)(P(a) - .1 - rnd.NextDouble() * 1.2);
    Op(a, $"seek {to:0.00}", () => a.k.SetTime(to));
    double due = r.w.now + 30 - to;
    Go(.25);
    Op(b, "own", () => b.k.TakeOwnership());
    Until(() => !b.vp[vi].IsPlaying, 4);
    if (Cur() != "p0") { Not(); return; }
    Go(rnd.NextDouble() * .9);
    int how = rnd.Next(5);
    string what = new[] { "+100 ms", "-100 ms", "pause and play", "seek to the end", "+500 ms" }[how];
    Op(b, what, () =>
    {
      if (how == 2) b.k.Pause();
      else if (how == 3) b.k.SetTime(1000f);
      else b.k.LocalDelay += how == 0 ? .1f : how == 1 ? -.1f : .5f;
    });
    if (how == 2)
    {
      Go(rnd.NextDouble() * 1.5);
      Op(b, "play", () => b.k.Play());
      due += 1.5;
    }

    Go(Math.Max(due - r.w.now, 0) + 4.5);
    string g = $"{h}{what}: ";
    Add(g + "the next track did not come", Cur() == "p0", $"seed {seed}");
    Add(g + "the end was not told once", ends[1] != 1, $"seed {seed} {ends[1]}");
    Add(g + "more than one track on", Cur() == "p2", $"seed {seed}");
  }

  // Unity Video Player tells an ended video's end again as it is moved and played: not taken for the end.
  void F17()
  {
    Begin(dur: 40, avpro: false);
    int times = rnd.Next(3);
    b.vp[vi].againLeft = times;
    a.vp[vi].againLeft = 0;
    Op(b, "delay 3", () => b.k.LocalDelay = 3);
    Op(a, "seek 34", () => a.k.SetTime(34f));
    double from = r.w.now + 8;
    while (b.k.IsPlaying && r.w.now < from) r.w.Step();
    Go(rnd.NextDouble() * 1.5);
    if (Cur() != "p0") { Not(); return; }
    int way = rnd.Next(3);
    if (way < 2)
    {
      Op(a, "pause", () => a.k.Pause());
      Go(rnd.NextDouble());
    }

    Op(a, "seek 10", () => a.k.SetTime(10f));
    double t0 = r.w.now;
    if (way == 0) Go(rnd.NextDouble());
    if (way < 2)
    {
      Op(a, "play", () => a.k.Play());
      t0 = r.w.now;
    }

    double wait = .3 + rnd.NextDouble() * 2.2;
    Go(wait);
    int how = rnd.Next(3);
    if (how > 0) Op(b, "own", () => b.k.TakeOwnership());
    if (how == 2) Op(b, "+100 ms", () => b.k.LocalDelay += .1f);
    Go(6 - wait);
    string g = $"its end told again {times}x, {(how == 0 ? "no owner change" : "the owner changes")}: ";
    double want = 10 + r.w.now - t0 + b.k.LocalDelay;
    Add(g + "the track is over", Cur() != "p0", $"seed {seed}");
    if (Cur() != "p0") return;
    Add(g + "b stands", !b.k.IsPlaying, $"seed {seed}");
    Add(g + "b is off by 1.2 s", b.k.IsPlaying && Math.Abs(P(b) - want) > 1.2, $"seed {seed} {P(b):0.0} want {want:0.0}");
  }

  // At its last pictures, a seek back, and one to its last pictures before that is done:
  // paused, it is at the last place chosen; playing, the track ends.
  void F18()
  {
    bool local = rnd.Next(2) == 0, paused = rnd.Next(2) == 0;
    Begin(local: local);
    BaseVRCVideoPlayer.SeekF = 4 + rnd.Next(8);
    var by = rnd.Next(2) == 0 ? a : b;
    Op(a, "seek 49.3", () => a.k.SetTime(49.3f));
    if (!Until(() => P(a) >= 49.92 && P(a) < 49.97, 2)) { Not(); return; }
    if (paused)
    {
      Op(a, "pause", () => a.k.Pause());
      if (by != a || rnd.Next(2) == 0) Go(1);
    }

    float back = rnd.Next(2) == 0 ? 49.6f : 5f, to = 49.91f + (float)rnd.NextDouble() * .08f;
    Op(by, $"seek {back}", () => by.k.SetTime(back));
    Go(.02 * rnd.Next(1, BaseVRCVideoPlayer.SeekF));
    Op(by, $"seek {to:0.00}", () => by.k.SetTime(to));
    Go(paused ? 3 : .9);
    string g = h + (local ? "local, " : "synced, ");
    if (!paused)
      Add(g + "playing: not over", Cur() == "p0" && a.k.IsPlaying, $"seed {seed} {P(a):0.00}");
    else
      foreach (var x in r.cl)
        Add(g + "paused: not at the last place chosen", Math.Abs(P(x) - to) > .02, $"seed {seed} c{x.c.id} {P(x):0.00} want {to:0.00}");
  }

  // AVPro failed and Unity Video Player shows the track for some of them: its ways go with the player in use.
  void Fallback()
  {
    Begin(avpro: true, play: false, fwd: 60);
    foreach (var x in r.cl)
    {
      int fails = x == a ? 1 : rnd.Next(2);
      x.c.Fails = _ => fails-- > 0;
    }

    Op(a, "p0", () => a.k.PlayTrack(a.pl, 0));
    Go(14);
    BaseVRCVideoPlayer Shown(Cl x) => x.vp.FirstOrDefault(v => v.IsPlaying);
    if (Shown(a) != a.vp[1] || Shown(b) == null) { Not(); return; }
    var on = Shown(b);
    string g = on == b.vp[1] ? "both on Unity, " : "the other on AVPro, ";
    if (rnd.Next(2) == 0)
    {
      Op(a, "seek 49.3", () => a.k.SetTime(49.3f));
      if (!Until(() => a.vp[1].At >= 49.92 && a.vp[1].At < 49.97, 2)) { Not(); return; }
      Op(a, "seek 49.95", () => a.k.SetTime(49.95f));
      Add(g + "the move is not held", !(bool)a.k.Get("_moveHeld"), $"seed {seed}");
      Go(2);
      Add(g + "not over once", Cur() != "" && Cur() != "p0" || a.k.IsPlaying || ends[0] != 1 || ends[1] != 1, $"seed {seed} {ends[0]} {ends[1]} {Cur()}");
    }
    else
    {
      Op(b, "delay 3", () => b.k.LocalDelay = 3);
      Op(a, "seek 45", () => a.k.SetTime(45f));
      if (!Until(() => ends[1] > 0, 6)) { Not(); return; }
      Go(rnd.NextDouble());
      Op(a, "seek 10", () => a.k.SetTime(10f));
      double t0 = r.w.now;
      Go(1.5);
      Add(g + "does not go on from there", !on.IsPlaying || Math.Abs(on.At - 13 - (r.w.now - t0)) > .3, $"seed {seed} {on.At:0.00}");
    }
  }

  // Unity Video Player stands still when it is moved among its last pictures: such a move waits until the video has left them.
  // The track ends whatever the moves before were, and the last place chosen is not left out.
  void F18Held()
  {
    Begin(local: rnd.Next(3) == 0, avpro: false, fwd: 60);
    BaseVRCVideoPlayer.SeekF = rnd.Next(16);
    float[] speeds = { .25f, .5f, 1f, 1.5f, 2f };
    float speed = speeds[rnd.Next(5)], other = speeds[rnd.Next(5)];
    int how = rnd.Next(6);
    string what = new[] { "the move before is done", "done, another speed since", "done, stood still since", "done, a hitch since", "the move before is under way", "under way, stands still" }[how];
    bool pending = how >= 4;
    Op(a, $"speed {speed}", () => a.k.Speed = speed);
    Go(.5);
    if (pending)
    {
      Op(a, "seek", () => a.k.SetTime(50f - .3f * speed));
      Until(() => P(a) >= 49.92, 8);
      Go(.02 * rnd.Next(2));
      float back = (float)(.3 + rnd.NextDouble() * (rnd.Next(2) == 0 ? 1.5 : 15));
      BaseVRCVideoPlayer.SeekF = rnd.Next(3) == 0 ? rnd.Next(100, 290) : rnd.Next(2, 40);
      Op(a, $"seek back {back:0.00}", () => a.k.SetTime(50f - back));
      Go(.02 * rnd.Next(1, BaseVRCVideoPlayer.SeekF));
    }
    else
    {
      double age = new[] { .3, 1, 4.9, 5.1 }[rnd.Next(4)], change = r.w.now + rnd.NextDouble() * age * .9;
      Op(a, $"seek, {age} s before", () => a.k.SetTime((float)(50 - age * speed)));
      Until(() => r.w.now >= change || P(a) >= 49.945, 12);
      if (how == 1) Op(a, $"speed {other}", () => a.k.Speed = other);
      if (how == 2)
        foreach (var x in r.cl) x.vp[vi].stall = rnd.Next(5, 100);
      double by = Math.Min(rnd.NextDouble() * 2, 49.9 - P(a));
      if (how == 3 && by > 0)
        foreach (var x in r.cl) x.vp[vi].Shift(by);
      Until(() => P(a) >= 49.945, 40);
      Go(.02 * rnd.Next(2));
    }

    if (a.k.SyncedState != PS.Playing) { Not(); return; }
    int asked = a.vp[vi].asked.Count;
    float to = 49.92f + (float)rnd.NextDouble() * .078f;
    Op(a, $"seek {to:0.000}", () => a.k.SetTime(to));
    if (!pending) Add(what + ": moved among its last pictures", a.vp[vi].asked.Count > asked, $"seed {seed}");
    bool left = false;
    Until(() =>
    {
      bool on = a.k.SyncedState == PS.Playing;
      left |= on && P(a) < 49.9;
      return !on;
    }, 7 + BaseVRCVideoPlayer.SeekF * .02);
    Add(what + ": not over", a.k.SyncedState != PS.Idle, $"seed {seed} {P(a):0.00}");
    if (pending && left) Add(what + ": the last place is left out", !a.vp[vi].asked.Skip(asked).Any(x => x > to - .02), $"seed {seed}");
  }

  // b chooses a place in a pause while an earlier one waits to be made: that one does not take its place.
  void F19()
  {
    Begin();
    Op(a, "pause", () => a.k.Pause());
    Op(a, "seek 20", () => a.k.SetTime(20f));
    Go(1);
    float delay = .2f + (float)rnd.NextDouble() * 2;
    Op(b, $"delay {delay:0.00}", () => b.k.LocalDelay = delay);
    Go(3);
    int k = ready[1];
    Op(b, "resync", () => b.k.Reload());
    if (!Until(() => ready[1] > k, 8)) { Not(); return; }
    Go(.05 + rnd.NextDouble() * .6);
    Op(a, "seek 12", () => a.k.SetTime(12f));
    Go(.15 + rnd.NextDouble());
    float to = (float)rnd.NextDouble() * delay;
    Op(b, $"seek {to:0.00}", () => b.k.SetTime(to));
    Go(3);
    Add(h + "the place chosen is lost", Math.Abs(P(b) - to) > .02, $"seed {seed} {P(b):0.00} want {to:0.00}");
    Add(h + "a is not at the beginning", Math.Abs(P(a)) > .02, $"seed {seed} {P(a):0.00}");
  }

  // b has told its end, and plays in the pause while a place waits, or none does: over once.
  void F20()
  {
    Begin();
    int way = rnd.Next(3);
    string g = h + (way == 0 ? "a second seek soon: " : way == 1 ? "no second seek: " : "a second seek late: ");
    Op(b, "delay 3", () => b.k.LocalDelay = 3f);
    Op(a, "seek 40", () => a.k.SetTime(40f));
    Until(() => P(a) >= 45.3, 20);
    int k = ready[1];
    Op(b, "resync", () => b.k.Reload());
    if (!Until(() => ready[1] > k, 4) || !Until(() => ends[1] > 0, 2) || Cur() != "p0") { Not(); return; }
    Op(a, "pause", () => a.k.Pause());
    Go(.2);
    if (way == 2) Go(1.5);
    if (way != 1) Op(a, "seek 47.5", () => a.k.SetTime(47.5f));
    Go(.2 + rnd.NextDouble() * .5);
    if (P(b) < 50 || (float)b.k.Get("_placeAt") > 0f != (way == 0)) { Not(); return; }
    Op(b, "own and play", () => b.k.Play());
    Go(5);
    Add(g + "not over once", ends[1] != 1 || Cur() != "p1", $"seed {seed} {ends[1]} {Cur()}");
  }

  // A track on the other player is picked while the last load is younger than VRChat's 5 s, which count for all players together.
  void F21()
  {
    Begin(play: false);
    bool noRetry = rnd.Next(2) == 0, first = rnd.Next(2) == 0;
    string g = (first ? "AVPro to Unity, " : "Unity to AVPro, ") + (noRetry ? "no retry: " : "retries: ");
    if (noRetry)
      foreach (var x in r.cl) x.k.Set("_maxErrorRetry", 0);
    Op(a, "A", () => a.k.PlayTrack(T("A", first)));
    Go(.5 + rnd.NextDouble() * 4);
    // Waits until A's load is 5.1 s old.
    Op(a, "B", () => a.k.PlayTrack(T("B", first)));
    Go(.5 + rnd.NextDouble() * 8);
    Op(b, "C", () => b.k.PlayTrack(T("C", !first)));
    Go(9);
    int to = first ? 1 : 0;
    Add(g + "C does not play", r.cl.Any(x => !x.vp[to].IsPlaying || x.vp[to].url != "https://v/C" || x.vp[1 - to].IsPlaying), $"seed {seed} {Cur()}");
  }

  // Told its end, and an own delay: the very end is chosen in the pause while a placing waits. It is over once, and nobody goes back.
  void F22()
  {
    Begin();
    float delay = .3f + rnd.Next(28) * .1f;
    Op(b, $"delay {delay:0.0}", () => b.k.LocalDelay = delay);
    Op(a, "seek", () => a.k.SetTime(48.15f - delay));
    Go(1);
    int k = ready[1];
    Op(b, "resync", () => b.k.Reload());
    if (!Until(() => ready[1] > k, 8) || !Until(() => ends[1] > 0, 5) || Cur() != "p0") { Not(); return; }
    Op(a, "pause", () => a.k.Pause());
    Go(.1 + rnd.NextDouble() * .3);
    float to = 47 + (float)rnd.NextDouble() * 2;
    Op(a, $"seek {to:0.00}", () => a.k.SetTime(to));
    Go(.1 + rnd.NextDouble() * .3);
    Op(b, "seek 50", () => b.k.SetTime(50f));
    Go(3.5);
    Add(h + "not at its end", !b.hs[vi].AtEnd, $"seed {seed} delay {delay:0.0} {P(b):0.000000}");
    Op(b, "play", () => b.k.Play());
    bool back = false;
    Until(() => { back |= Cur() == "p0" && a.vp[vi].IsPlaying; return false; }, 5);
    Add(h + "the other one goes on", back, $"seed {seed} delay {delay:0.0}");
    Add(h + "not over once", ends[1] != 1 || Cur() != "p1", $"seed {seed} delay {delay:0.0} {ends[1]} {Cur()}");
  }
  // Another track is picked about a minute into a load that then opens after all: its end is not the picked one's.
  void F27()
  {
    Begin(play: false);
    double slow = 63 + rnd.NextDouble() * 6, pick = 57 + rnd.NextDouble() * 5.5, load = 13 + rnd.NextDouble() * 4;
    r.w.Dur = u => u.EndsWith("p0") ? 4 : 50;
    foreach (var x in r.cl) x.c.LoadTime = u => u.EndsWith("p0") ? slow : load;
    double t0 = r.w.now;
    Op(a, "p0", () => a.k.PlayTrack(a.pl, 0));
    Go(pick);
    string g = h + (pick < 60 ? "within the minute: " : "after the minute: ");
    Op(a, "p1", () => a.k.PlayTrack(a.pl, 1));
    double opens = r.w.now + load;
    if (!Until(() => a.vp[vi].ends > 0, t0 + slow + 6 - r.w.now) || r.w.now > opens - .2) { Not(); return; }
    Go(opens - r.w.now - .1);
    Add(g + "over with the earlier one", Cur() != "p1" || ends[0] > 0, $"seed {seed} {Cur()} {ends[0]}");
    Go(3);
    Add(g + "the chosen one does not play", Cur() != "p1" || !a.k.IsPlaying || a.vp[vi].url != "https://v/p1" || P(a) > 4, $"seed {seed} {Cur()} {a.vp[vi].url} {P(a):0.0}");
  }

  // The end of the earlier one is held, and the track is loaded again: with no answer it is over a minute after that load.
  void F28()
  {
    Begin(play: false);
    r.w.Dur = u => u.EndsWith("p0") ? 4 : 200;
    foreach (var x in r.cl) x.c.LoadTime = u => u.EndsWith("p0") ? 7 : -1;
    if (rnd.Next(3) == 0)
    {
      // A third load, before the two, that is never answered.
      Op(a, "A", () => a.k.PlayTrack(T("A")));
      Go(5.3);
    }

    Op(a, "p0", () => a.k.PlayTrack(a.pl, 0));
    Go(5.3 + rnd.NextDouble());
    Op(a, "p1", () => a.k.PlayTrack(a.pl, 1));
    if (!Until(() => a.vp[vi].ends > 0, 12)) { Not(); return; }
    Go(1 + rnd.NextDouble() * 40);
    if (Cur() != "p1") { Not(); return; }

    string[] ways = { "ReSync", "two ReSyncs", "an error", "ReSync, and the owner changes", "ReSync, and a pause", "ReSync, which opens" };
    int way = rnd.Next(ways.Length);
    string g = h + ways[way] + ": ";
    if (way == 5) a.c.LoadTime = _ => 20;
    if (way == 2) Op(a, "the other load fails", () => a.vp[vi].h.OnVideoError(VideoError.PlayerError));
    else Op(a, "resync", () => a.k.Reload());
    Go(6);
    if (way == 1)
    {
      Go(12 + rnd.NextDouble() * 20);
      Op(a, "resync", () => a.k.Reload());
      Go(1);
    }
    var o = way == 3 ? b : a;
    if (way == 3) Op(b, "own", () => b.k.TakeOwnership());
    if (way == 4) Op(a, "pause", () => a.k.Pause());
    float at = (float)o.k.Get("_lastLoadTime");
    Go(at + 58 - r.w.now);
    Add(g + "over within the minute", Cur() != "p1" || ends[0] > 0, $"seed {seed} {Cur()} {ends[0]}");
    Go(way == 4 ? 8 : 6);
    if (way == 5)
    {
      Add(g + "over though it opened", Cur() != "p1" || ends[0] > 0 || !a.k.IsPlaying, $"seed {seed} {Cur()} {ends[0]}");
      return;
    }

    if (way == 4)
    {
      Add(g + "over in the pause", Cur() != "p1" || ends[0] > 0, $"seed {seed} {Cur()} {ends[0]}");
      // Its own video still loads there, so that a cannot play on.
      Op(b, "play", () => b.k.Play());
      Go(5);
      o = b;
    }

    Add(g + "not over after the minute", Cur() != "p2", $"seed {seed} {Cur()}");
    Add(g + "the end told not once", ends[r.cl.IndexOf(o)] != 1, $"seed {seed} {ends[0]} {ends[1]}");
  }

  // The same with the end told while the video waits to be placed, and the load anew before it was: b's video, near its
  // end as it gets ready, is moved by a's pause and play.
  void F28Booked()
  {
    Begin(play: false);
    // Or the chosen one is unanswered for more than a minute by then.
    bool old = rnd.Next(2) == 0;
    double load = (old ? 59 : 1) + rnd.NextDouble(), late = 5.3 + load + 2.9 + rnd.NextDouble() * .8;
    r.w.Dur = u => u.EndsWith("p0") ? 4 : 200;
    a.c.LoadTime = u => u.EndsWith("p0") ? -1 : load;
    b.c.LoadTime = u => u.EndsWith("p0") ? late : -1;
    Op(a, "p0", () => a.k.PlayTrack(a.pl, 0));
    Go(5.3);
    Op(a, "p1", () => a.k.PlayTrack(a.pl, 1));
    if (!Until(() => ready[1] > 0, 80)) { Not(); return; }
    Go(rnd.NextDouble() * .1);
    Op(a, "pause", () => a.k.Pause());
    Go(.05 + rnd.NextDouble() * .1);
    Op(a, "play", () => a.k.Play());
    Go(.05);
    Until(() => b.k.SyncedState == PS.Playing, 1);
    Go(rnd.NextDouble() * .3);
    Op(b, "own", () => b.k.TakeOwnership());
    bool Booked() => (float)b.k.Get("_placeAt") > 0 && !(bool)b.k.Get("_placeHeld");
    if (!Until(() => b.vp[vi].ends > 0, 3) || !Booked()) { Not(); return; }
    Go(rnd.NextDouble() * .7);
    // Told already where a's pause came after it.
    if (!Booked() || Cur() != "p1" || ends[1] > 0) { Not(); return; }

    string[] ways = { "ReSync", "an error", "ReSync, which opens", "moved back, and ReSync" };
    int way = rnd.Next(ways.Length);
    string g = h + (old ? "after the minute, " : "within the minute, ") + ways[way] + ": ";
    if (way == 3)
    {
      Op(b, "seek 1", () => b.k.SetTime(1f));
      Go(1.5);
      if (!b.vp[vi].IsPlaying || b.vp[vi].url != "https://v/p0") { Not(); return; }
    }

    if (way == 2) b.c.LoadTime = _ => 20;
    if (way == 1) Op(b, "the other load fails", () => b.vp[vi].h.OnVideoError(VideoError.PlayerError));
    else Op(b, "resync", () => b.k.Reload());
    Go(7);
    float at = (float)b.k.Get("_lastLoadTime");
    Go(at + 58 - r.w.now);
    Add(g + "over within the minute", Cur() != "p1" || ends[1] > 0, $"seed {seed} {Cur()} {ends[1]}");
    Go(6);
    if (way >= 2) Add(g + "over though it opened or went on", Cur() != "p1" || ends[1] > 0, $"seed {seed} {Cur()} {ends[1]}");
    else
    {
      Add(g + "not over after the minute", Cur() != "p2", $"seed {seed} {Cur()}");
      Add(g + "the end told not once", ends[1] != 1, $"seed {seed} {ends[1]}");
    }
  }

  // F28 once more: held, paused, moved back and to its end again, and loaded anew.
  void F28Moved()
  {
    Begin(play: false);
    r.w.Dur = u => u.EndsWith("p0") ? 4 : 200;
    foreach (var x in r.cl) x.c.LoadTime = u => u.EndsWith("p0") ? 7 : -1;
    Op(a, "p0", () => a.k.PlayTrack(a.pl, 0));
    Go(5.3);
    Op(a, "p1", () => a.k.PlayTrack(a.pl, 1));
    if (!Until(() => a.vp[vi].ends > 0 && b.vp[vi].ends > 0, 12)) { Not(); return; }
    Go(rnd.NextDouble() * 2);
    Op(a, "pause", () => a.k.Pause());
    Go(.3);
    Op(a, "seek 2", () => a.k.SetTime(2f));
    Go(.3);
    bool toEnd = rnd.Next(4) != 0;
    if (toEnd) Op(a, "seek 4", () => a.k.SetTime(4f));
    Go(.3);
    if (!toEnd)
    {
      Op(a, "play", () => a.k.Play());
      Go(.5);
      Add(h + "moved back: does not play on", Cur() != "p1" || !a.vp[vi].IsPlaying, $"seed {seed}");
      return;
    }
    Op(a, "resync", () => a.k.Reload());
    Go(.3);
    Op(b, "play", () => b.k.Play());
    Go(.5);
    Op(a, "own", () => a.k.TakeOwnership());
    Go(6);
    float at = (float)a.k.Get("_lastLoadTime");
    Go(at + 58 - r.w.now);
    Add(h + "over within the minute", Cur() != "p1", $"seed {seed} {Cur()}");
    Go(6);
    Add(h + "not over after the minute", Cur() != "p2", $"seed {seed} {Cur()}");
  }
}
