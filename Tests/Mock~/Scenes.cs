using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.Playables;
using Yamadev.YamaStream.Modules.TimelineSync;
using Yamadev.YamaStream;
using VRC.SDKBase;
using VRC.SDK3.Components.Video;
using VRC.SDK3.Video.Components.Base;
using PS = Yamadev.YamaStream.PlayerState;

// The scenes 1 to 20 of the plan of issue #409, by its numbers. Its scene 11 is f18.
public partial class Case
{
  // Told its end, then the track is paused and moved back: it plays on from there, and is not over.
  void S01()
  {
    Begin();
    Op(a, "delay -1.2", () => a.k.LocalDelay = -1.2f);
    Op(b, "delay -0.5", () => b.k.LocalDelay = -.5f);
    Op(a, "seek 45", () => a.k.SetTime(45f));
    if (!Until(() => ends[1] > 0, 12) || Cur() != "p0") { Not(); return; }
    Go(rnd.NextDouble() * .3);
    Op(a, "pause", () => a.k.Pause());
    Go(rnd.NextDouble() * .5);
    Op(a, "seek 49.5", () => a.k.SetTime(49.5f));
    Go(1);
    Add(h + "b is not at 49.5", Math.Abs(P(b) - 49.5) > .05, $"seed {seed} {P(b):0.00}");
    Op(b, "own and play", () => b.k.Play());
    Go(.24);
    Add(h + "over at once", Cur() != "p0" || !b.k.IsPlaying, $"seed {seed} {Cur()}");
    Add(h + "b did not go on from 49.5", b.k.IsPlaying && (P(b) < 49.5 || P(b) > 49.9), $"seed {seed} {P(b):0.00}");
  }

  // Told its end while a place waits: played from there, or over once.
  void S02()
  {
    Begin();
    if (!ReadyAtEnd(.8f, .1 + rnd.NextDouble() * .2) || !Until(() => ends[1] > 0, 2)) { Not(); return; }
    if (rnd.Next(3) > 0)
    {
      // Placed 0.7 s after it plays on: at its end by then, near it, or well before.
      float goes = new[] { 49f, 48.45f, 47f }[rnd.Next(3)];
      bool far = goes == 47, near = goes == 48.45f;
      Op(a, "pause", () => a.k.Pause());
      Go(.2);
      Op(a, "seek " + goes, () => a.k.SetTime(goes));
      if (!Until(() => (float)b.k.Get("_placeAt") > 0f, .5)) { Not(); return; }
      float at = (float)b.k.Get("_placeAt");
      if (!Until(() => r.w.now >= at - .7, 1)) { Not(); return; }
      if (P(b) < 50) { Not(); return; }
      Op(b, "own and play", () => b.k.Play());
      Go(.9);
      if (far) Add(h + "47: over", Cur() != "p0" || !b.k.IsPlaying || P(b) > 49.5, $"seed {seed} {Cur()} {P(b):0.00}");
      Go(far ? 1.2 : 5);
      if (far) Add(h + "47: end told again", ends[1] > 2, $"seed {seed} {ends[1]}");
      else Add(h + goes + ": not over once", ends[1] != (near ? 2 : 1) || Cur() != "p1", $"seed {seed} {ends[1]} {Cur()}");
      return;
    }

    // a goes back less than b is ahead, so that b stays at its end.
    if (!Until(() => P(a) > 49.35, 1)) { Not(); return; }
    Op(a, "pause", () => a.k.Pause());
    Go(.04);
    float back = (float)P(a) - .1f;
    Op(a, "seek " + back, () => a.k.SetTime(back));
    Go(.2 + rnd.NextDouble() * .6);
    Op(b, "own and play", () => b.k.Play());
    Go(6);
    Add(h + "end told not once", ends[1] != 1, $"seed {seed} {ends[1]}");
    Add(h + "not one track on", Cur() != "p1", $"seed {seed} {Cur()}");
  }

  // Another track is picked while one loads, the earlier one opens and ends: paused, moved and played, it waits on for the picked one.
  void S03()
  {
    Begin(play: false);
    bool opens = rnd.Next(2) == 0;
    r.w.Dur = u => u.EndsWith("p0") ? 4 : 50;
    double t2 = 20 + rnd.NextDouble() * 5;
    foreach (var x in r.cl) x.c.LoadTime = u => u.EndsWith("p0") ? 7 : opens ? t2 : -1;
    Op(a, "p0", () => a.k.PlayTrack(a.pl, 0));
    Go(5.3);
    double t0 = r.w.now;
    Op(a, "p1", () => a.k.PlayTrack(a.pl, 1));
    if (!Until(() => a.vp[vi].ends > 0, 12)) { Not(); return; }
    Add(h + "over with the earlier one", Cur() != "p1" || ends[0] > 0, $"seed {seed}");
    Go(rnd.NextDouble() * 2);
    Op(a, "pause", () => a.k.Pause());
    Go(.3);
    Op(a, "seek 2", () => a.k.SetTime(2f));
    Go(.3);
    Op(a, "seek 4", () => a.k.SetTime(4f));
    Go(.3);
    Op(a, "play", () => a.k.Play());
    Go(.5);
    Add(h + "over with the earlier one", Cur() != "p1" || ends[0] > 0, $"seed {seed}");
    if (opens)
    {
      Go(t0 + t2 + 3 - r.w.now);
      Add(h + "the chosen one does not play", Cur() != "p1" || !a.k.IsPlaying || a.vp[vi].url != "https://v/p1", $"seed {seed} {Cur()} {a.vp[vi].url}");
    }
    else
    {
      Go(t0 + 58 - r.w.now);
      Add(h + "over before 60 s", Cur() != "p1", $"seed {seed} {Cur()}");
      Go(7);
      Add(h + "not over after 60 s", Cur() != "p2" || ends[0] != 1, $"seed {seed} {Cur()} {ends[0]}");
    }
  }

  // The owner's first load fails while b is ready and waits: it is tried again, or the wait is over. Or b takes over.
  void Starts()
  {
    Begin(play: false);
    double load = 2 + rnd.NextDouble() * 3;
    a.c.LoadTime = _ => -1;
    b.c.LoadTime = _ => load;
    int way = rnd.Next(3);
    string g = h + (way == 0 ? "tried again: " : way == 1 ? "no retry: " : "b takes over: ");
    if (way == 1) a.k.Set("_maxErrorRetry", 0);
    Op(a, "p0", () => a.k.PlayTrack(a.pl, 0));
    if (!Until(() => ready[1] > 0, 7)) { Not(); return; }
    int before = loads[1], urls = b.vp.Sum(x => x.urlsAsked);
    Go(rnd.NextDouble() * 5);
    Add(g + "b does not wait", b.k.SyncedState != PS.Starting || b.k.IsPlaying, $"seed {seed} {b.k.SyncedState}");
    if (way == 2) Op(b, "own", () => b.k.TakeOwnership());
    else
    {
      a.c.LoadTime = _ => load;
      Op(a, "the load fails", () => a.vp[vi].h.OnVideoError(VideoError.PlayerError));
    }

    double t0 = r.w.now;
    if (way == 1)
    {
      Go(1);
      Add(g + "b waits on", b.k.SyncedState != PS.Idle || !b.k.Stopped, $"seed {seed} {b.k.SyncedState}");
      Add(g + "the owner shows no error", !a.k.IsError, $"seed {seed}");
      return;
    }

    if (!Until(() => b.k.IsPlaying, 12)) { Add(g + "b does not play", true, $"seed {seed} {b.k.SyncedState}"); return; }
    double started = r.w.now;
    Go(3);
    Add(g + "b loads again", loads[1] != before || b.vp.Sum(x => x.urlsAsked) != urls, $"seed {seed} {before} {loads[1]}");
    Add(g + "the start told not once", starts[1] != 1 || way == 0 && starts[0] != 1, $"seed {seed} {starts[0]} {starts[1]}");
    Add(g + "b does not play from the beginning", !b.k.IsPlaying || Math.Abs(b.k.VideoTime - 3) > 1, $"seed {seed} {b.k.VideoTime:0.00}");
    if (way == 2) Add(g + "b waits on", started - t0 > 1, $"seed {seed} {started - t0:0.00}");
    else Add(g + "the owner does not play along", !a.k.IsPlaying || Math.Abs(a.k.VideoTime - b.k.VideoTime) > .9, $"seed {seed} {a.k.VideoTime:0.00} {b.k.VideoTime:0.00}");
  }

  // An end that is held is dropped when the shared time goes back.
  void S04() => HeldEnd(false);

  // A held end is not told while paused, also when it comes again, and once after play.
  void S05() => HeldEnd(true);

  void HeldEnd(bool again)
  {
    Begin();
    if (!ReadyAtEnd(.8f, .3 + rnd.NextDouble() * .2)) { Not(); return; }
    Go(.1);
    float back = (float)P(a) - .1f;
    int e0 = b.vp[vi].ends;
    Op(a, "seek " + back, () => a.k.SetTime(back));
    if (!Until(() => b.vp[vi].ends > e0, 1) || ends[1] > 0) { Not(); return; }
    // a goes past where b is at its end, so that b stays there once it is placed.
    if (!Until(() => P(a) > 49.3, 1)) { Not(); return; }
    Op(a, "pause", () => a.k.Pause());
    Go(1.6);
    if (b.k.SyncedState != PS.Paused || P(b) < 49.99) { Not(); return; }
    if (!again)
    {
      Op(a, "seek 5 and play", () => { a.k.SetTime(5f); a.k.Play(); });
      Go(3);
      Add(h + "end told", ends[1] != 0, $"seed {seed} {ends[1]}");
      Add(h + "b is not where it goes on", Math.Abs(P(b) - P(a) - .8) > .4 || !b.k.IsPlaying, $"seed {seed} {P(b):0.00} a {P(a):0.00}");
    }
    else
    {
      bool own = rnd.Next(2) == 0;
      if (own) { Op(b, "own", () => b.k.TakeOwnership()); Go(.5); }
      string g = h + (own ? "owner " : "other ");
      tr.Add($"{r.w.now - 100:0.00} b's end comes again");
      b.c.In(() => b.vp[vi].h.OnVideoEnd());
      Go(4);
      Add(g + "the track is over", Cur() != "p0" || a.k.SyncedState != PS.Paused, $"seed {seed} {Cur()} {a.k.SyncedState}");
      Add(g + "end told while paused", ends[1] != 0, $"seed {seed} {ends[1]}");
      Op(b, "play", () => b.k.Play());
      Go(5);
      Add(g + "not one track on after play", Cur() != "p1" || ends[1] != 1, $"seed {seed} {Cur()} {ends[1]}");
    }
  }

  // While it waits for another video, one check a second.
  void S06()
  {
    Begin(play: false);
    r.w.Dur = u => u.EndsWith("p0") ? 4 : 50;
    foreach (var x in r.cl) x.c.LoadTime = u => u.EndsWith("p0") ? 7 : -1;
    Op(a, "p0", () => a.k.PlayTrack(a.pl, 0));
    Go(5.3);
    Op(a, "p1", () => a.k.PlayTrack(a.pl, 1));
    if (!Until(() => b.vp[vi].ends > 0, 12)) { Not(); return; }
    Go(.2 + rnd.NextDouble() * 2);
    Op(b, "own", () => b.k.TakeOwnership());
    Go(1.5);
    b.c.booked.Clear();
    Go(10);
    int most = b.c.booked.Where(x => x.Key != "_TickRetryCountdown").Select(x => x.Value).DefaultIfEmpty(0).Max();
    Add(h + "more than one check a second", most > 11, $"seed {seed} {most} in 10 s: {string.Join(",", b.c.booked)}");
    Add(h + "over while it waits", Cur() != "p1" || ends[1] > 0, $"seed {seed}");
  }

  // F19: the place chosen in a pause stays through a ReSync and a change of speed, and gives way to a later seek.
  void S07()
  {
    Begin(play: false);
    var line = Timeline(b, "p0");
    Op(a, "p0", () => a.k.PlayTrack(a.pl, 0));
    Go(4);
    float d = .5f + (float)rnd.NextDouble() * 1.5f;
    Op(b, "delay " + d, () => b.k.LocalDelay = d);
    Op(a, "pause", () => a.k.Pause());
    Go(.5);
    float to = (float)rnd.NextDouble() * d * .9f;
    Op(b, "seek " + to, () => b.k.SetTime(to));
    Go(2);
    Add(h + "not at the place chosen", Math.Abs(P(b) - to) > .02, $"seed {seed} {P(b):0.00} want {to:0.00}");
    int how = rnd.Next(av ? 3 : 2);
    int k = ready[1];
    if (how == 0)
    {
      Op(b, "resync", () => b.k.Reload());
      if (!Until(() => ready[1] > k, 9)) { Not(); return; }
      Go(2);
      Add(h + "its timeline stands elsewhere after a ReSync", Math.Abs(line.time - to) > .02, $"seed {seed} {line.time:0.00} want {to:0.00}");
      Add(h + "lost by a ReSync", Math.Abs(P(b) - to) > .02, $"seed {seed} {P(b):0.00} want {to:0.00}");
    }
    else if (how == 1)
    {
      Op(a, "seek 20", () => a.k.SetTime(20f));
      Go(2);
      Add(h + "someone else's seek is not followed", Math.Abs(P(b) - 20 - d) > .05, $"seed {seed} {P(b):0.00} want {20 + d:0.00}");
    }
    else
    {
      Op(b, "speed 1.5", () => b.k.Speed = 1.5f);
      if (!Until(() => ready[1] > k, 9)) { Not(); return; }
      Go(2);
      Add(h + "its timeline stands elsewhere after a change of speed", Math.Abs(line.time - to) > .02, $"seed {seed} {line.time:0.00} want {to:0.00}");
      Add(h + "lost by a change of speed", Math.Abs(P(b) - to) > .02, $"seed {seed} {P(b):0.00} want {to:0.00}");
    }
  }

  // F19: the end of a short video chosen in a pause is its end.
  void S08()
  {
    Begin(dur: 7.9f);
    Op(b, "delay -0.25", () => b.k.LocalDelay = -.25f);
    Op(a, "pause", () => a.k.Pause());
    Op(a, "seek 3", () => a.k.SetTime(3f));
    Go(1);
    int k = ready[1];
    Op(b, "resync", () => b.k.Reload());
    if (!Until(() => ready[1] > k, 9)) { Not(); return; }
    Go(.1);
    Op(a, "seek 4", () => a.k.SetTime(4f));
    Go(.2 + rnd.NextDouble() * .5);
    Op(b, "seek 7.9", () => b.k.SetTime(7.9f));
    Go(3);
    Add(h + "not at its end", Math.Abs(P(b) - 7.9) > .01, $"seed {seed} {P(b):0.000}");
    Add(h + "over while paused", Cur() != "p0" || ends[0] + ends[1] > 0, $"seed {seed} {Cur()}");
  }

  // A place chosen in a pause near the beginning or the end, with five delays.
  void S09()
  {
    Begin(people: 5);
    var ds = new[] { 1.5f, 1.2f, 0f, -.5f, -1.2f };
    for (int i = 0; i < 5; i++)
    {
      var x = r.cl[i];
      float d = ds[i];
      Op(x, "delay " + d, () => x.k.LocalDelay = d);
    }

    Op(a, "pause", () => a.k.Pause());
    Go(1);
    int who = rnd.Next(5);
    var by = r.cl[who];
    int where = rnd.Next(3);
    float to = where == 0 ? (float)rnd.NextDouble() * 1.5f : where == 1 ? 10 + (float)rnd.NextDouble() * 20 : 50 - (float)rnd.NextDouble() * 1.5f;
    string at = where == 0 ? "beginning " : where == 1 ? "middle " : "end ";
    Op(by, "seek " + to, () => by.k.SetTime(to));
    Go(2);
    double shared = Math.Min(Math.Max(to - ds[who], 0), 50);
    for (int i = 0; i < 5; i++)
    {
      double want = i == who ? to : Math.Min(Math.Max(shared + ds[i], 0), 50);
      Add(h + at + (i == who ? "the one who chose is elsewhere" : "another is elsewhere"), Math.Abs(P(r.cl[i]) - want) > .02, $"seed {seed} c{i} {P(r.cl[i]):0.00} want {want:0.00}");
    }

    Op(by, "play", () => by.k.Play());
    Go(.4);
    Add(h + at + "the one who chose does not go on from there", by.k.IsPlaying && (P(by) < to - .02 || P(by) > to + .5), $"seed {seed} {P(by):0.00} from {to:0.00}");
  }

  // Told its end, it takes over, and the end is told once.
  void S10()
  {
    Begin();
    Op(b, "delay 0.8", () => b.k.LocalDelay = .8f);
    Op(a, "seek 45", () => a.k.SetTime(45f));
    if (!Until(() => ends[1] > 0, 12) || Cur() != "p0") { Not(); return; }
    Go(rnd.NextDouble() * .4);
    if (Cur() != "p0") { Not(); return; }
    Op(b, "own", () => b.k.TakeOwnership());
    Go(6);
    Add(h + "end told not once", ends[1] != 1, $"seed {seed} {ends[1]}");
    Add(h + "not one track on", Cur() != "p1", $"seed {seed} {Cur()}");
  }

  // F18: told its end, moved to 5 s in a pause, its end comes again: it plays on from 5 s, and its true end counts.
  void S12()
  {
    Begin();
    Op(b, "delay 0.8", () => b.k.LocalDelay = .8f);
    Op(a, "seek 45", () => a.k.SetTime(45f));
    if (!Until(() => ends[1] > 0, 12) || Cur() != "p0") { Not(); return; }
    Op(a, "pause", () => a.k.Pause());
    if (!Until(() => b.k.SyncedState == PS.Paused, 1)) { Not(); return; }
    Go(rnd.NextDouble() * .5);
    Op(b, "seek 5", () => b.k.SetTime(5f));
    Go(.02 * rnd.Next(0, 10));
    tr.Add($"{r.w.now - 100:0.00} b's end comes again");
    b.c.In(() => b.vp[vi].h.OnVideoEnd());
    Go(rnd.NextDouble() * 1.5);
    Op(b, "play", () => b.k.Play());
    Go(2);
    Add(h + "does not go on from 5", Cur() != "p0" || !b.k.IsPlaying || Math.Abs(P(b) - 7) > .15, $"seed {seed} {Cur()} {P(b):0.00}");
    Add(h + "end told again", ends[1] != 1, $"seed {seed} {ends[1]}");
    b.c.In(() => b.k.SetTime(48f));
    Go(7);
    Add(h + "its true end is lost", Cur() != "p1", $"seed {seed} {Cur()} {ends[1]}");
  }

  // Its end is held or told, with a place booked or not: over once after play.
  void S13()
  {
    Begin();
    // Its end is still to be told, or told. A place waits until so long after it plays, or none does.
    bool told = rnd.Next(2) == 0;
    int waits = rnd.Next(3);
    string g = h + (told ? "told, " : "held, ") + (waits == 0 ? "no place waits: " : waits == 1 ? "placed 0.2 s after: " : "placed 0.7 s after: ");
    Op(a, "delay -1.2", () => a.k.LocalDelay = -1.2f);
    Op(b, "delay -0.5", () => b.k.LocalDelay = -.5f);
    Op(a, "seek 45", () => a.k.SetTime(45f));
    int k = ready[1], e0 = 0;
    if (!told || waits > 0)
    {
      double before = told ? .1 + rnd.NextDouble() * .3 : .3 + rnd.NextDouble() * .2;
      Until(() => P(b) >= 50 - 1.5 - before && P(b) < 49.9, 20);
      Op(b, "resync", () => b.k.Reload());
      if (!Until(() => ready[1] > k, 4)) { Not(); return; }
      e0 = b.vp[vi].ends;
    }

    if (told)
    {
      if (!Until(() => ends[1] > 0, 12) || Cur() != "p0") { Not(); return; }
      Op(a, "pause", () => a.k.Pause());
      Go(.1);
      if (waits > 0) Op(a, "seek 49.4", () => a.k.SetTime(49.4f));
      Until(() => waits > 0 && (float)b.k.Get("_placeAt") > 0f, .5);
    }
    else
    {
      Go(.1);
      float back = (float)P(a) - .1f;
      Op(a, "seek " + back, () => a.k.SetTime(back));
      if (!Until(() => b.vp[vi].ends > e0, 1) || ends[1] > 0 || !Until(() => P(a) > 49.35, 1)) { Not(); return; }
      Op(a, "pause", () => a.k.Pause());
      Go(waits == 0 ? 1.6 : .1);
    }

    float at = (float)b.k.Get("_placeAt");
    if (Cur() != "p0" || !told && P(b) < 50 || at > 0f != waits > 0) { Not(); return; }
    Op(b, "seek 50", () => b.k.SetTime(50f));
    Go(.02);
    if (waits > 0)
    {
      double to = at - (waits == 1 ? .2 : .7);
      if (r.w.now > to + .021) { Not(); return; }
      Until(() => r.w.now >= to, 1);
    }

    Op(b, "play", () => b.k.Play());
    Go(5);
    Add(g + "not over once", Cur() != "p1" || ends[1] != 1, $"seed {seed} {Cur()} {ends[1]}");
  }

  // The place chosen belongs to the video that was on: another one that opens begins anew.
  void S14()
  {
    Begin(play: false);
    foreach (var x in r.cl) x.c.LoadTime = u => u.EndsWith("p0") ? 7 : 12;
    Op(b, "delay 1", () => b.k.LocalDelay = 1f);
    Op(a, "p0", () => a.k.PlayTrack(a.pl, 0));
    Go(5.3);
    Op(a, "p1", () => a.k.PlayTrack(a.pl, 1));
    if (!Until(() => ready[0] > 0 && P(a) > .5, 8)) { Not(); return; }
    var by = rnd.Next(2) == 0 ? a : b;
    Op(by, "pause", () => by.k.Pause());
    Go(.2);
    Op(by, "seek 15", () => by.k.SetTime(15f));
    Go(1);
    int k = ready[by.c.id];
    if (P(by) < 14.9 || !Until(() => ready[by.c.id] > k, 20)) { Not(); return; }
    Go(3);
    Add(h + "the place chosen before is used", P(a) > 5 || P(b) > 6, $"seed {seed} {a.k.SyncedState} {P(a):0.00} {P(b):0.00}");
  }

  // The slides of SlideShower turn a page at a time near the last page.
  void S15()
  {
    Begin();
    // A page a second, 50 pages, each press once the seek before it is done.
    bool fwd2 = rnd.Next(2) == 0;
    var by = rnd.Next(2) == 0 ? a : b;
    Op(b, "delay", () => b.k.LocalDelay = (float)rnd.NextDouble() * 2 - 1);
    Op(a, "pause", () => a.k.Pause());
    Go(.5);
    int Page() => Math.Min((int)Math.Floor(by.k.VideoTime) + 1, 50);
    void To(int page) => by.k.SetTime(page - .5f);
    Op(by, "page", () => To(fwd2 ? 48 : 50));
    Go(.2 + rnd.NextDouble());
    for (int i = 0; i < 2; i++)
    {
      Op(by, fwd2 ? "next" : "back", () => To(Page() + (fwd2 ? 1 : -1)));
      Go(.2 + rnd.NextDouble());
    }

    Go(2);
    Add(h + (fwd2 ? "not page 50" : "not page 48"), Page() != (fwd2 ? 50 : 48), $"seed {seed} {Page()}");
  }

  // A change of speed among its last pictures, then the owner changes.
  void S16()
  {
    Begin(avpro: false);
    Op(b, "delay 0.5", () => b.k.LocalDelay = .5f);
    Op(a, "seek 45", () => a.k.SetTime(45f));
    double on = 49.75 + rnd.NextDouble() * .2;
    if (!Until(() => P(b) >= on, 9)) { Not(); return; }
    Op(a, "speed", () => a.k.Speed = 1.05f);
    if (!Until(() => b.k.Speed > 1f, .3) || Cur() != "p0") { Not(); return; }
    string g = h + (P(b) >= 49.9 && P(b) < 50 ? "at its last pictures: " : "else: ");
    Go(.15);
    Op(b, "own", () => b.k.TakeOwnership());
    Go(4);
    Add(g + "not over once", Cur() != "p1" || ends[1] != 1, $"seed {seed} {Cur()} {ends[1]}");
  }

  // An own delay changed among its last pictures: over once.
  void S17()
  {
    Begin();
    Op(a, "seek 45", () => a.k.SetTime(45f));
    double on = 49.9 + rnd.NextDouble() * .06;
    if (!Until(() => P(a) >= on, 9) || P(a) >= 50) { Not(); return; }
    Op(a, "delay 0.1", () => a.k.LocalDelay = .1f);
    Go(4);
    Add(h + "not over once", Cur() != "p1" || ends[0] != 1, $"seed {seed} {Cur()} {ends[0]}");
  }

  // F18: a participant among its last pictures, while the owner moves twice.
  void S18()
  {
    Begin();
    BaseVRCVideoPlayer.SeekF = 4 + rnd.Next(8);
    Op(b, "delay 0.5", () => b.k.LocalDelay = .5f);
    Op(a, "seek 45", () => a.k.SetTime(45f));
    double on = 49.7 + rnd.NextDouble() * .2;
    if (!Until(() => P(b) >= on, 9)) { Not(); return; }
    Op(a, "seek 20", () => a.k.SetTime(20f));
    Go(.02 * rnd.Next(1, 6));
    Op(a, "seek 49.45", () => a.k.SetTime(49.45f));
    Go(.7);
    Add(h + "b is not at the last place", Cur() == "p0" && P(b) < 49.5, $"seed {seed} {P(b):0.00}");
    Go(4);
    Add(h + "not one track on", Cur() != "p1", $"seed {seed} {Cur()} {ends[1]}");
  }

  // A stream that became a recording: only its owner's end finishes the track.
  void S19()
  {
    Begin(play: false);
    r.w.Dur = _ => float.PositiveInfinity;
    Op(a, "p1", () => a.k.PlayTrack(a.pl, 1));
    Go(8);
    r.w.Dur = _ => 20;
    bool own = rnd.Next(2) == 0;
    var by = own ? a : b;
    int k = ready[by.c.id];
    Op(by, "resync", () => by.k.Reload());
    if (!Until(() => ready[by.c.id] > k, 9) || !Until(() => ends[by.c.id] > 0, 30)) { Not(); return; }
    Go(.5);
    if (own)
    {
      Go(5);
      Add(h + "the next track does not play after the owner's end", Cur() != "p2" || !a.k.IsPlaying, $"seed {seed} {Cur()}");
      return;
    }

    int how = rnd.Next(4);
    if (how == 0) Op(b, "own", () => b.k.TakeOwnership());
    if (how == 1) Op(b, "pause and play", () => { b.k.Pause(); b.k.Play(); });
    if (how == 2) { Op(a, "pause", () => a.k.Pause()); Go(1); Op(b, "own and play", () => b.k.Play()); }
    Go(5);
    Add(h + "the end of one who was not the owner finishes it", Cur() != "p1" || a.k.Stopped, $"seed {seed} {how} {Cur()}");
    // Unity Video Player at times tells the same end again.
    Op(b, "the same end again", () => b.hs[vi].OnVideoEnd());
    Go(3);
    Add(h + "the same end, told again, finishes it", Cur() != "p1" || a.k.Stopped, $"seed {seed} {how} {Cur()}");
    Add(h + "told not once", ends[1] != 1, $"seed {seed} {how} {ends[1]}");
  }

  // F19: told its end, the last pictures are chosen in a pause and played: over once, and it does not go back.
  void S20()
  {
    Begin();
    Op(a, "delay -2", () => a.k.LocalDelay = -2f);
    Op(b, "delay -1.2", () => b.k.LocalDelay = -1.2f);
    Op(a, "seek 45", () => a.k.SetTime(45f));
    if (!Until(() => ends[1] > 0, 12) || Cur() != "p0") { Not(); return; }
    Op(a, "pause", () => a.k.Pause());
    Go(.2 + rnd.NextDouble());
    Op(b, "seek 49.5", () => b.k.SetTime(49.5f));
    Go(.02 * rnd.Next(0, 30));
    Op(b, "own and play", () => b.k.Play());
    double low = 99, t0 = r.w.now;
    while (r.w.now < t0 + .4) { r.w.Step(); if (r.w.now > t0 + .1 && Cur() == "p0" && P(b) < 50) low = Math.Min(low, P(b)); }
    Add(h + "goes back", low < 49.48, $"seed {seed} {low:0.00}");
    Go(3);
    Add(h + "not one track on", Cur() != "p1", $"seed {seed} {Cur()} {ends[1]}");
  }

  // The same recording, seen to its end while the video of the track chosen before may still come: its end is held
  // until that one cannot come any more, which finishes nothing either. The timeline goes on with the others.
  void S19Held()
  {
    Begin(play: false);
    foreach (var x in r.cl) x.c.LoadTime = u => u.EndsWith("p0") ? -1 : 1.5;
    r.w.Dur = _ => float.PositiveInfinity;
    var t = Timeline(b, "p1");
    Op(a, "p0", () => a.k.PlayTrack(a.pl, 0));
    Go(5.5);
    Op(a, "p1", () => a.k.PlayTrack(a.pl, 1));
    Go(8);
    r.w.Dur = _ => 10;
    int k = ready[1];
    double t0 = r.w.now;
    Op(b, "resync", () => b.k.Reload());
    if (!Until(() => ready[1] > k, 9) || !Until(() => b.vp[vi].ends > 0, 30)) { Not(); return; }
    Go(.5);
    Add(h + "told before the other video cannot come any more", ends[1] > 0, $"seed {seed}");
    if (ends[1] > 0) return;
    int how = rnd.Next(3);
    if (how == 1) Op(b, "own", () => b.k.TakeOwnership());
    if (how == 2)
    {
      Op(b, "pause", () => b.k.Pause());
      Go(1 + rnd.NextDouble() * 3);
      Add(h + "the timeline goes on in the pause", t.on, $"seed {seed}");
      Op(b, "play", () => b.k.Play());
      Go(1.5);
      Add(h + "the timeline does not go on with the others", !t.on, $"seed {seed}");
    }

    Go(t0 + 66 - r.w.now);
    Add(h + "finishes the track", Cur() != "p1" || a.k.Stopped, $"seed {seed} {how} {Cur()}");
    Add(h + "told not once", ends[1] != 1, $"seed {seed} {how} {ends[1]}");
    Add(h + "the timeline stands", !t.on, $"seed {seed} {how}");
  }

  // F18: two seeks made during the last pictures, then a pause at once. The place chosen is not made anew from the shared
  // one, which this player's delay puts past the end. AVPro is moved at once, and pauses where the shared place puts it.
  void S21()
  {
    if (!LastPictures(-1.2f, false)) { Not(); return; }
    float to = 49.92f + (float)rnd.NextDouble() * .06f;
    Op(a, "seek 5", () => a.k.SetTime(5f));
    Go(.02 * rnd.Next(1, BaseVRCVideoPlayer.SeekF));
    Op(a, $"seek {to:0.00}", () => a.k.SetTime(to));
    Go(.02 * rnd.Next(0, 4));
    bool still = a.k.IsPlaying && ends[0] == 0;
    Op(a, "pause", () => a.k.Pause());
    if (!still) { Not(); return; }
    Go(2);
    Add(h + "not at the last place chosen", Math.Abs(P(a) - to) > .02, $"seed {seed} {P(a):0.00} want {to:0.00}");
  }

  // The scene s20 in a repeated section that ends after the place chosen: back to its start once, each by itself.
  void S22()
  {
    Begin();
    Op(a, "delay -2", () => a.k.LocalDelay = -2f);
    Op(b, "delay -1.2", () => b.k.LocalDelay = -1.2f);
    Op(a, "seek 45", () => a.k.SetTime(45f));
    if (!Until(() => ends[1] > 0, 12) || Cur() != "p0") { Not(); return; }
    Op(a, "pause", () => a.k.Pause());
    Go(.5);
    Op(b, "section", () => b.k.Repeat = RepeatUtils.GetPackedData(RepeatUtils.NewRepeatStatus(true, 40f, 49.2f)));
    Go(.5);
    bool booked = rnd.Next(2) == 0;
    if (booked)
    {
      int k = ready[1];
      Op(b, "resync", () => b.k.Reload());
      if (!Until(() => ready[1] > k, 9)) { Not(); return; }
      Go(.1 + rnd.NextDouble() * .2);
      Op(a, "seek 45", () => a.k.SetTime(45f));
      Go(.2);
    }

    Op(b, "seek 49.1", () => b.k.SetTime(49.1f));
    Go(.02 * rnd.Next(1, 15));
    if (booked && (float)b.k.Get("_placeAt") == 0f) { Not(); return; }
    Op(b, "play", () => b.k.Play());
    string g = h + (booked ? "a place waits: " : "no place waits: ");
    // Each goes back by itself, with nothing sent. The section's end is not looked at while a place waits to be made.
    double due = 0;
    int back = 0, clock = (int)b.k.Get("_syncedServerTimeMs");
    double before = P(b), e = r.w.now + 6;
    while (r.w.now < e)
    {
      if (due == 0 && P(b) >= 49.2 && (float)b.k.Get("_placeAt") == 0f) due = r.w.now;
      if (P(b) < before - 5 && back++ == 0)
      {
        Add(g + "goes back later than 0.55 s after the end", due > 0 && r.w.now - due > .55, $"seed {seed} {r.w.now - due:0.00}");
        e = r.w.now + 2;
      }

      before = P(b);
      r.w.Step();
    }

    Add(g + "goes back not once", back != 1, $"seed {seed} {back}");
    Add(g + "a new time is shared", (int)b.k.Get("_syncedServerTimeMs") != clock, $"seed {seed}");
    Add(g + "over, or someone is elsewhere", Cur() != "p0" || r.cl.Any(x => !x.k.IsPlaying || P(x) < 39 || P(x) > 46), $"seed {seed} {Cur()} {P(a):0.00} {P(b):0.00}");
  }

  static ulong Section(float start, float end) => RepeatUtils.GetPackedData(RepeatUtils.NewRepeatStatus(true, start, end));

  // A repeated section that ends with the video (issue #398): the end finishes nothing, and everyone goes round.
  // Turned off while the end is near, the track is over once, as without it.
  void Section()
  {
    Begin(avpro: rnd.Next(2) == 0);
    foreach (var x in r.cl)
      if (rnd.Next(2) == 0) Delay(x);
    float start = 40 + (float)rnd.NextDouble() * 5;
    Op(a, "section", () => a.k.Repeat = Section(start, 50f));
    Go(.5 + rnd.NextDouble() * .5);
    int by = rnd.Next(3);
    if (by == 1) Op(b, "seek", () => b.k.SetTime(start + 1));
    var last = r.cl.Select(P).ToArray();
    var rounds = new int[r.cl.Count()];
    for (double e = r.w.now + 14; r.w.now < e;)
    {
      r.w.Step();
      for (int i = 0; i < rounds.Length; i++)
      {
        double p = P(r.cl[i]);
        if (p < last[i] - 3) rounds[i]++;
        last[i] = p;
      }
    }

    Add(h + "someone did not go round", rounds.Any(x => x == 0), $"seed {seed} {string.Join(",", rounds)}");
    Add(h + "the end of the section ends the track", Cur() != "p0" || ends.Any(x => x > 0), $"seed {seed} {Cur()} {string.Join(",", ends)}");
    if (Cur() != "p0") return;
    Add(h + "someone is outside the section", r.cl.Any(x => P(x) < start - .8 && P(x) > 1 || !x.k.IsPlaying && P(x) < 49.9), $"seed {seed} {P(a):0.00} {P(b):0.00}");
    double apart = r.cl.Max(x => Math.Abs(P(x) - x.k.SharedVideoTime));
    Add(h + "off the shared place by 1.2 s", apart > 1.2 && apart < 50 - start - 1.2 && r.cl.All(x => P(x) > start), $"seed {seed} {apart:0.00}");

    // Off just before, at or just after a round, where the end told may be the one of the place before.
    double at = 49.6 + rnd.NextDouble();
    if (!Until(() => (float)b.k.Get("_syncedVideoTime") > 0 && P(b) >= Math.Min(at, 49.95), 12)) { Not(); return; }
    Go(rnd.NextDouble() * .8);
    var o = rnd.Next(2) == 0 ? a : b;
    // Where the own delay puts it without the section, which may be past the end.
    double place = (float)typeof(Controller).GetMethod("SharedVideoPlace", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(o.k, null);
    while (place >= 49.995) place -= 50 - start;
    place += o.k.LocalDelay;
    Op(o, "off", () => o.k.Repeat = 0);
    Go(1.5);
    if (place < 48) Add(h + "off after a round ends the track", Cur() != "p0", $"seed {seed} {place:0.00} {Cur()}");
    Go(50 - Math.Min(place, 50) + 4);
    Add(h + "not one track on", Cur() != "p1", $"seed {seed} {place:0.00} {Cur()}");
  }

  // The end of the place before is told only after the video went back for the next round, with the section still on or
  // turned off by then: the track goes on.
  void SectionLateEnd()
  {
    Begin(avpro: false);
    float speed = rnd.Next(4) == 0 ? 2 : 1;
    if (speed != 1) Op(a, "speed 2", () => a.k.Speed = 2f);
    // As short as a section can be, in half of the runs. The end is told within a second of the round, and before the next one can come.
    float length = rnd.Next(2) == 0 ? 8 : 1 + (float)rnd.NextDouble() * .5f;
    // One ahead by its delay is at the end indeed once the section is off.
    if (length == 8 && rnd.Next(2) == 0) Op(b, "delay", () => b.k.LocalDelay = -(float)rnd.NextDouble() * 2);
    Op(a, "section", () => a.k.Repeat = Section(50 - length, 50f));
    Go(1);
    var o = rnd.Next(2) == 0 ? a : b;
    if (!Until(() => P(o) > 50 - length * .25, 12) || !Until(() => P(o) < 50 - length * .75, 6)) { Not(); return; }
    double late = length == 8 ? .3 : Math.Min(length / speed - .4, .8) / 2;
    Go(rnd.NextDouble() * late);
    bool off = rnd.Next(2) == 0;
    if (off) Op(o, "off", () => o.k.Repeat = 0);
    Go(rnd.NextDouble() * late);
    string g = h + (off ? "off: " : "on: ") + (length == 8 ? "" : "short: ");
    if (P(o) > 49.9 || P(o) < 50 - length) { Not(); return; }
    Op(o, "the end told late", () => ((BaseVideoPlayerHandler)o.k.Handler).OnVideoEnd());
    if (off && length != 8 && rnd.Next(2) == 0)
    {
      // A loop turned on meanwhile: the video goes round by itself.
      Go(.06);
      Op(o, "loop", () => o.k.Loop = true);
      if (speed == 1 && rnd.Next(2) == 0) Op(o, "speed 2", () => o.k.Speed = 2f);
      Go(4);
      Add(g + "does not loop", Cur() != "p0" || r.cl.Any(x => P(x) > 12 || !x.k.IsPlaying || Math.Abs(P(x) - x.k.SharedVideoTime) > .95), $"seed {seed} {Cur()} {P(a):0.00} {P(b):0.00}");
      return;
    }

    Go(.06);
    Add(g + "ends the track at once", Cur() != "p0" || ends.Any(x => x > 0), $"seed {seed} {P(o):0.00} {Cur()}");
    if (off && length != 8)
    {
      Go(6);
      Add(g + "not one track on", Cur() != "p1", $"seed {seed} {Cur()} {P(a):0.00} {P(b):0.00}");
      return;
    }

    Go(speed == 1 ? 3 : 1.5);
    Add(g + "ends the track", Cur() != "p0" || ends.Any(x => x > 0), $"seed {seed} {Cur()} {string.Join(",", ends)}");
    if (Cur() == "p0" && length == 8) Add(g + "off the shared place by 1 s", r.cl.Any(x => Math.Abs(P(x) - x.k.SharedVideoTime) > 1), $"seed {seed} {P(a):0.00} {P(b):0.00}");
    if (!off) return;
    // Its own end still counts.
    Go(10);
    Add(g + "not one track on", Cur() != "p1", $"seed {seed} {Cur()} {P(a):0.00} {P(b):0.00}");
  }

  // The video loops by itself where the section ends, which is told only once it went back for the next round and the
  // section is off: nobody goes to the beginning.
  void SectionLateLoop()
  {
    Begin();
    Op(a, "loop", () => a.k.Loop = true);
    if (rnd.Next(2) == 0)
    {
      // Its own loop, soon after the round, counts.
      float speed = rnd.Next(2) == 0 ? 2 : 1;
      if (speed != 1) Op(a, "speed 2", () => a.k.Speed = 2f);
      Op(a, "short section", () => a.k.Repeat = Section(48.8f, 50f));
      Go(1);
      if (!Until(() => P(a) > 49.7, 6) || !Until(() => P(a) < 49.2 && P(a) > 41, 2)) { Not(); return; }
      Op(a, "off", () => a.k.Repeat = 0);
      // Sooner than it was to come as the video went back.
      if (speed == 1 && rnd.Next(2) == 0)
      {
        Go(rnd.NextDouble() * .4);
        speed = 2;
        Op(a, "speed 2", () => a.k.Speed = 2f);
      }

      Go(3);
      Add(h + "the shared place does not loop", a.k.SharedVideoTime > 10, $"seed {seed} {P(a):0.00} {a.k.SharedVideoTime:0.00}");
      Add(h + "off the shared place", r.cl.Any(x => Math.Abs(P(x) - x.k.SharedVideoTime) > .95 * speed), $"seed {seed} {P(a):0.00} {P(b):0.00} {a.k.SharedVideoTime:0.00}");
      return;
    }

    Op(a, "section", () => a.k.Repeat = Section(42f, 50f));
    Go(1);
    if (!Until(() => P(a) > 48, 12) || !Until(() => P(a) < 44 && P(a) > 41, 6)) { Not(); return; }
    Op(a, "off", () => a.k.Repeat = 0);
    Go(rnd.NextDouble() * .3);
    Op(a, "the loop told late", () => ((BaseVideoPlayerHandler)a.k.Handler).OnVideoLoop());
    Go(.5);
    Add(h + "someone is at the beginning", r.cl.Any(x => P(x) < 41), $"seed {seed} {P(a):0.00} {P(b):0.00}");
    Go(9);
    Add(h + "does not loop at its own end", r.cl.Any(x => P(x) > 10), $"seed {seed} {P(a):0.00} {P(b):0.00}");
  }

  // Everyone is where the section puts them, whoever changed it: a section past the video's end that the next owner
  // mends, and a place chosen in a pause that the section takes back and gives again.
  void SectionPut()
  {
    Begin();
    Op(b, "delay 2", () => b.k.LocalDelay = 2f);
    Go(.5);
    if (rnd.Next(3) == 0)
    {
      // Changed a little in a pause, which moves the one a round ahead by as much.
      Op(a, "section", () => a.k.Repeat = Section(20f, 26f));
      Op(a, "seek", () => a.k.SetTime(24.5f + (float)rnd.NextDouble()));
      Go(1);
      Op(a, "pause", () => a.k.Pause());
      Go(1);
      Op(a, "section a little longer", () => a.k.Repeat = Section(20f, 26f + .002f * rnd.Next(1, 6)));
      Go(1.5);
      Add(h + "changed in a pause: elsewhere than its place", r.cl.Any(x => Math.Abs(P(x) - x.k.SharedVideoTime) > .001), $"seed {seed} {P(b):0.0000} {b.k.SharedVideoTime:0.0000}");
      return;
    }

    bool mend = rnd.Next(2) == 0;
    if (mend)
    {
      Op(a, "seek 49", () => a.k.SetTime(49f));
      Go(.2);
      Op(a, "pause", () => a.k.Pause());
      Go(1);
      Op(a, "resync", () => a.k.Reload());
      Go(.1);
      if (!a.k.IsLoading) { Not(); return; }
      float start = rnd.Next(2) == 0 ? 20 : 55;
      Op(a, "section", () => a.k.Repeat = Section(start, 60f));
      Go(.3);
      if (!a.k.IsLoading) { Not(); return; }
      Op(b, "pause again", () => b.k.TakeOwnership());
      Go(2);
      Add(h + "mended: elsewhere than its place", Math.Abs(P(b) - b.k.SharedVideoTime) > .05, $"seed {seed} {start} {P(b):0.00} {b.k.SharedVideoTime:0.00}");
      return;
    }

    Op(b, "pause", () => b.k.Pause());
    Go(.5);
    // Also so close to where the section puts it that only the page tells.
    float to = rnd.Next(3) == 0 ? 1.995f : (float)rnd.NextDouble();
    Op(b, $"seek {to:0.00}", () => b.k.SetTime(to));
    Go(1);
    var o = rnd.Next(2) == 0 ? a : b;
    Op(o, "section", () => o.k.Repeat = Section(0f, 6f));
    Go(1.5);
    Add(h + "on in a pause: elsewhere than its place", Math.Abs(P(b) - 2) > .001 || Math.Abs(P(b) - b.k.SharedVideoTime) > .001, $"seed {seed} {P(b):0.00} {b.k.SharedVideoTime:0.00}");
    Op(o, "off", () => o.k.Repeat = 0);
    Go(1.5);
    Add(h + "off in a pause: elsewhere than its place", Math.Abs(P(b) - to) > .001 || Math.Abs(P(b) - b.k.SharedVideoTime) > .001, $"seed {seed} {P(b):0.00} {b.k.SharedVideoTime:0.00}");
  }

  // A place picked among the section's last milliseconds, where the next round may begin before it is shared.
  void SectionEdge()
  {
    Begin();
    bool paused = rnd.Next(2) == 0;
    float end = rnd.Next(2) == 0 ? 26f : 22.003f;
    var o = rnd.Next(2) == 0 ? a : b;
    if (rnd.Next(2) == 0) Op(o, "delay", () => o.k.LocalDelay = rnd.Next(2) == 0 ? 2f : -1.3f);
    Op(a, "section", () => a.k.Repeat = Section(20f, end));
    Go(1);
    if (paused) Op(o, "pause", () => o.k.Pause());
    Go(.5);
    float to = end - .012f + (float)rnd.NextDouble() * .012f;
    Op(o, $"seek {to:0.0000}", () => o.k.SetTime(to));
    Go(1);
    if (paused)
    {
      Add(h + "paused: elsewhere than the shared place", r.cl.Any(x => Math.Abs(P(x) - x.k.SharedVideoTime) > .02), $"seed {seed} {to:0.0000} {P(o):0.000} {o.k.SharedVideoTime:0.000}");
      Op(o, "play", () => o.k.Play());
      Go(1);
    }

    Add(h + "past the section's end", r.cl.Any(x => P(x) > end + .3 || P(x) < 19.9), $"seed {seed} {to:0.0000} {P(a):0.00} {P(b):0.00}");
    Go(3);
    Add(h + "past the section's end later", r.cl.Any(x => P(x) > end + .3 || P(x) < 19.9), $"seed {seed} {to:0.0000} {P(a):0.00} {P(b):0.00}");
  }

  // Turned off, the section lets the video of one with a delay go on close to its end, or a seek past the end has just
  // gone back to the start: the end or the loop of the place the video is at counts, and none from before.
  void SectionLeft()
  {
    Begin();
    bool loop = rnd.Next(2) == 0;
    if (loop) Op(a, "loop", () => a.k.Loop = true);
    if (rnd.Next(2) == 0)
    {
      Op(a, "delay 2", () => a.k.LocalDelay = 2f);
      Op(a, "section", () => a.k.Repeat = Section(42f, 49f));
      Op(a, "seek 45", () => a.k.SetTime(45f));
      Go(1);
      if (!Until(() => P(a) < 44, 9)) { Not(); return; }
      double shared = 47.1 + rnd.NextDouble() * .85;
      if (!Until(() => P(a) + 5 >= shared, 9)) { Not(); return; }
      Op(a, "off", () => a.k.Repeat = 0);
      Go(3.5);
      string g = h + "forward: ";
      if (!loop) Add(g + "not one track on", Cur() != "p1", $"seed {seed} {Cur()} {P(a):0.00} {P(b):0.00}");
      else Add(g + "off the shared place", Cur() != "p0" || r.cl.Any(x => Math.Abs(P(x) - x.k.SharedVideoTime) > .95), $"seed {seed} {Cur()} {P(a):0.00} {P(b):0.00} {a.k.SharedVideoTime:0.00}");
      return;
    }

    Op(a, "section", () => a.k.Repeat = Section(42f, 50f));
    Op(a, "seek 47", () => a.k.SetTime(47f));
    Go(1);
    if (!Until(() => P(a) > 49.5 + rnd.NextDouble() * .45, 9)) { Not(); return; }
    BaseVRCVideoPlayer.SeekF = rnd.Next(8);
    Op(a, "seek 50", () => a.k.SetTime(50f));
    Go(.02 * rnd.Next(4));
    Op(a, "off", () => a.k.Repeat = 0);
    Go(.02 * rnd.Next(8));
    Op(a, "the end told late", () => ((BaseVideoPlayerHandler)a.k.Handler).OnVideoEnd());
    Go(3);
    Add(h + "back: the track is over", Cur() != "p0" || r.cl.Any(x => P(x) < 44 || P(x) > 48), $"seed {seed} {Cur()} {P(a):0.00} {P(b):0.00}");
  }

  // Nothing more is moved than has to be: one that has just got ready is not placed twice, and without a section what
  // is shared moves nobody anew.
  void SectionSeeks()
  {
    Begin();
    if (rnd.Next(2) == 0)
    {
      Op(b, "delay -2", () => b.k.LocalDelay = -2f);
      Go(.5);
      Op(a, "seek 0", () => a.k.SetTime(0f));
      Go(.3 + rnd.NextDouble() * 1.3);
      int asked = b.vp[vi].asked.Count;
      if (b.k.SharedVideoTime > 0) { Not(); return; }
      Op(a, "loop", () => a.k.Loop = !a.k.Loop);
      if (!Until(() => b.k.Loop == a.k.Loop, .3)) { Not(); return; }
      Go(.04);
      if (b.k.SharedVideoTime > 0) { Not(); return; }
      Add(h + "moved without a section", b.vp[vi].asked.Count > asked, $"seed {seed}");
      return;
    }

    // By the one who has just got ready, from a place outside the section.
    bool own = rnd.Next(2) == 0;
    if (!own) Op(b, "delay 2", () => b.k.LocalDelay = 2f);
    Op(b, "pause", () => b.k.Pause());
    Go(.5);
    Op(b, "seek", () => b.k.SetTime((own ? 10 : 0) + (float)rnd.NextDouble() * 4));
    Go(1);
    int k = ready[1];
    Op(b, "resync", () => b.k.Reload());
    double load = 1.5, before = rnd.NextDouble() * .2;
    if (own)
    {
      if (!Until(() => ready[1] > k, 9)) { Not(); return; }
      Go(rnd.Next(4) * .02);
    }
    else
    {
      if (Until(() => ready[1] > k, load - before)) { Not(); return; }
      Op(a, "section", () => a.k.Repeat = Section(0f, 6f));
      if (!Until(() => ready[1] > k, 9)) { Not(); return; }
    }

    double at = r.w.now;
    // Ready, it has been put at its place once already.
    int first = b.vp[vi].asked.Count;
    if (own)
    {
      Op(b, "section", () => b.k.Repeat = Section(0f, 6f));
      if (!av && r.w.now < b.k.ActiveHandler.MovesLostUntil) Add(h + "moved right after it got ready", b.vp[vi].asked.Count > first, $"seed {seed}");
    }
    var moved = new List<double>();
    int n = 0;
    while (r.w.now < at + 1.5)
    {
      if (b.vp[vi].asked.Count > n) moved.Add(r.w.now);
      n = b.vp[vi].asked.Count;
      r.w.Step();
    }

    if (av) return;
    Add(h + "moved twice in a row", moved.Zip(moved.Skip(1)).Any(x => x.Second - x.First < .1), $"seed {seed} {string.Join(" ", moved.Select(x => $"{x - at:0.00}"))}");
    Add(h + "elsewhere than its place", Math.Abs(P(b) - b.k.SharedVideoTime) > .001, $"seed {seed} {P(b):0.00} {b.k.SharedVideoTime:0.00}");
  }

  // One ahead of the others waits at the end when someone turns the section off, and takes the owner's place then: the
  // track goes on to its end.
  void SectionTaken()
  {
    Begin();
    Op(a, "section", () => a.k.Repeat = Section(42f, 50f));
    Op(a, "seek 43", () => a.k.SetTime(43f));
    Go(1.5);
    double ahead = .3 + rnd.NextDouble() * .5;
    b.vp[vi].SetTime((float)(P(b) + ahead));
    if (!Until(() => ((BaseVideoPlayerHandler)b.k.Handler).AtEnd, 9)) { Not(); return; }
    double shared = (float)a.k.SharedVideoTime;
    if (shared > 49.75 || shared < 45) { Not(); return; }
    Op(a, "off", () => a.k.Repeat = 0);
    if (!Until(() => b.k.Repeat == 0, .3)) { Not(); return; }
    Op(b, "takes the owner's place", () => b.k.TakeOwnership());
    Go(.06);
    Add(h + "ends the track early", Cur() != "p0" && P(a) < 49.9, $"seed {seed} {P(a):0.00} {Cur()}");
    Go(6);
    Add(h + "not one track on", Cur() != "p1", $"seed {seed} {Cur()}");
  }

  // The one who takes the owner's place has only the picked video open, while a section has repeated on the earlier one
  // for some rounds: the section goes, and everyone goes on from where it was, not from where the rounds add up to.
  void SectionOther()
  {
    Begin(play: false);
    Two(90, 120, (7, 60), (-1, 6));
    if (!Until(() => a.k.IsPlaying && !b.k.IsLoading && b.vp[vi].url == "https://v/p1", 12)) { Not(); return; }
    Go(1);
    Op(a, "section", () => a.k.Repeat = Section(5f, 8f));
    Go(15 + rnd.NextDouble() * 10);
    Op(b, "takes the owner's place", () => b.k.TakeOwnership());
    // A round that ends just then may leave the two in different ones until the next check.
    Go(3);
    Add(h + "the section is still on", RepeatUtils.IsOn(a.k.Repeat) || RepeatUtils.IsOn(b.k.Repeat), $"seed {seed}");
    foreach (var x in r.cl) Add(h + "goes to where the rounds add up to", !x.k.IsPlaying || P(x) > 12, $"seed {seed} c{x.c.id} {P(x):0.0}");
    Add(h + "the two are apart", Math.Abs(P(a) - P(b)) > 1, $"seed {seed} {P(a):0.0} {P(b):0.0}");
  }

  // One ahead of the others loops by itself at the section's end, and the section is turned off then: it goes back to
  // the others at once, however short the section, and also from the video's very beginning.
  void SectionAhead()
  {
    Begin();
    Op(a, "loop", () => a.k.Loop = true);
    float start = new[] { 0f, 42f, 47f }[rnd.Next(3)];
    Op(a, "section", () => a.k.Repeat = Section(start, 50f));
    Op(a, "seek 48", () => a.k.SetTime(48f));
    Go(.3);
    var o = rnd.Next(2) == 0 ? a : b;
    o.vp[vi].Shift(.3 + rnd.NextDouble() * .5);
    if (!Until(() => P(o) < 1, 3)) { Not(); return; }
    Go(rnd.NextDouble() * .25);
    if (o.k.SharedVideoTime > 49.75 || o.k.SharedVideoTime < 48) { Not(); return; }
    Op(o, "off", () => o.k.Repeat = 0);
    Go(.1);
    Add(h + "stays at the beginning", P(o) < 40 && o.k.SharedVideoTime > 40, $"seed {seed} {start} {P(o):0.00} {o.k.SharedVideoTime:0.00}");
    Go(3);
    Add(h + "does not loop with the others", r.cl.Any(x => P(x) > 5 || Math.Abs(P(x) - x.k.SharedVideoTime) > .95), $"seed {seed} {start} {P(a):0.00} {P(b):0.00} {a.k.SharedVideoTime:0.00}");
  }

  // The end, or the loop, is told some frames late each time, while someone changes the speed, turns the section off or
  // picks its end: the track goes on in the section, or from it.
  void SectionNotice()
  {
    Begin();
    BaseVRCVideoPlayer.SeekF = 0;
    BaseVRCVideoPlayer.NoticeF = 1 + rnd.Next(8);
    if (rnd.Next(2) == 0) Op(a, "loop", () => a.k.Loop = true);
    // Slowed, the video ends more than a second after the round, and sooner once it is faster again.
    float slow = new[] { 1f, 1f, .25f, .5f }[rnd.Next(4)];
    if (slow != 1) Op(a, $"speed {slow}", () => a.k.Speed = slow);
    Op(a, "section", () => a.k.Repeat = Section(42f, 50f));
    Op(a, "seek 47", () => a.k.SetTime(slow == 1 ? 47f : 49f));
    Go(1);
    var o = rnd.Next(2) == 0 ? a : b;
    if (slow == 1 && rnd.Next(3) == 0)
    {
      // Just as its video ended, or began again.
      if (!Until(() => P(o) < 1 || ((BaseVideoPlayerHandler)o.k.Handler).AtEnd || P(o) >= 49.99, 4)) { Not(); return; }
      Op(o, "seek 50", () => o.k.SetTime(50f));
    }
    else
    {
      if (!Until(() => P(o) > 49.5, 4) || !Until(() => P(o) < 44 && P(o) > 41, 3)) { Not(); return; }
      Go(rnd.Next(4) * .02);
      float speed = new[] { .5f, .75f, 1.5f, 2f }[rnd.Next(4)];
      Op(o, $"speed {speed}", () => o.k.Speed = speed);
    }

    if (rnd.Next(3) > 0)
    {
      Go(rnd.Next(4) * .02);
      Op(o, "off", () => o.k.Repeat = 0);
    }

    Go(2);
    Add(h + "the track is over", Cur() != "p0" || ends.Any(x => x > 0), $"seed {seed} {Cur()} {string.Join(",", ends)}");
    Add(h + "not where the section put it", r.cl.Any(x => P(x) < 42 || P(x) > 47.5 || Math.Abs(P(x) - x.k.SharedVideoTime) > .95), $"seed {seed} {P(a):0.00} {P(b):0.00} {a.k.SharedVideoTime:0.00}");
  }

  // A seek among the last pictures is held, not made, and the section is turned off: the video's own loop counts.
  void SectionHeld()
  {
    Begin(avpro: false);
    Op(a, "slow", () => a.k.Speed = .05f);
    Op(a, "loop", () => a.k.Loop = true);
    Op(a, "section", () => a.k.Repeat = Section(42f, 50f));
    Op(a, "seek", () => a.k.SetTime(49.85f));
    if (!Until(() => P(a) >= 49.97, 6)) { Not(); return; }
    int asked = a.vp[vi].asked.Count;
    Op(a, "seek among the last pictures", () => a.k.SetTime(49.9f + (float)rnd.NextDouble() * .06f));
    if (a.vp[vi].asked.Count > asked) { Not(); return; }
    Go(rnd.NextDouble() * .25);
    Op(a, "off", () => a.k.Repeat = 0);
    if (!Until(() => P(a) < 1, 3)) { Not(); return; }
    Go(.06);
    Add(h + "the shared place does not loop", a.k.SharedVideoTime > 1, $"seed {seed} {P(a):0.00} {a.k.SharedVideoTime:0.00}");
  }

  // The minute that the picked one is waited for is over while a section repeats up to the end of the video before (F103):
  // that ends no track until the section is off. Off before, the wait goes on from there. One turned on only as all wait
  // for the start has no round to go back for.
  void SectionLimit()
  {
    int how = rnd.Next(3);
    string g = h + new[] { "on through the limit: ", "off before: ", "on as all wait: " }[how];
    if (how == 2)
    {
      if (!Held(2, -1)) { Not(); return; }
      if (!Until(() => a.k.IsStarting && b.k.IsStarting, 2)) { Not(); return; }
      Go(rnd.NextDouble() * 20);
      if (rnd.Next(2) == 0) Op(a, "section", () => a.k.Repeat = Section(1f, 4f));
      else Op(b, "section", () => b.k.Repeat = Section(1f, 4f));
      if (rnd.Next(2) == 0)
      {
        Go(1 + rnd.NextDouble() * 5);
        if (!Press(a, true)) return;
        Go(rnd.NextDouble() * 5);
        if (!Press(a, false)) return;
      }
    }
    else
    {
      Begin(play: false);
      r.w.Dur = u => u.EndsWith("p0") ? 4 : 200;
      foreach (var x in r.cl) x.c.LoadTime = u => u.EndsWith("p0") ? 7 : -1;
      Op(a, "p0", () => a.k.PlayTrack(a.pl, 0));
      Go(5.3 + rnd.NextDouble());
      Op(a, "p1", () => a.k.PlayTrack(a.pl, 1));
      if (!Until(() => a.k.IsPlaying && b.k.IsPlaying && P(a) > .5, 9)) { Not(); return; }
      Op(a, "section", () => a.k.Repeat = Section(1f, 4f));
    }

    double limit = (float)a.k.Get("_lastLoadTime") + 60;
    if (how == 1)
    {
      Go(5 + rnd.NextDouble() * 40);
      Op(b, "off", () => b.k.Repeat = 0);
    }

    bool stood = false;
    while (r.w.now < limit - .5)
    {
      Go(.1);
      if (Cur() != "p1") break;
    }
    Add(g + "over within the minute", Cur() != "p1", $"seed {seed} {Cur()} {r.w.now - limit:0.00}");
    if (how == 0)
    {
      double to = limit + 5 + rnd.NextDouble() * 5;
      double last = r.w.now;
      while (r.w.now < to)
      {
        Go(.1);
        if (a.k.IsPlaying && b.k.IsPlaying) last = r.w.now;
        stood |= r.w.now - last > 2.5;
      }
      Add(g + "over while the section repeats", Cur() != "p1" || ends[0] + ends[1] > 0, $"seed {seed} {Cur()} {ends[0]} {ends[1]}");
      Add(g + "does not go round any more", stood, $"seed {seed} {P(a):0.00} {P(b):0.00}");
      Add(g + "the screen does not offer to pause", !a.k.OffersPause || !b.k.OffersPause, $"seed {seed}");
      Op(a, "off", () => a.k.Repeat = 0);
      if (!Until(() => Cur() != "p1", 6)) Add(g + "not over once it is off", true, $"seed {seed} {P(a):0.00}");
      else Go(3);
    }
    else Go(3);
    Add(g + "not over once", Cur() != "p2" || ends[0] > 1 || ends[1] > 1, $"seed {seed} {Cur()} {ends[0]} {ends[1]} {a.k.SyncedState}");
  }

  // A section repeats up to the end of a video that opened before the picked one, whose load is not answered: its end is
  // no end of the track, also a minute after a ReSync with no answer.
  void SectionUnanswered()
  {
    Begin(play: false);
    r.w.Dur = u => u.EndsWith("p0") ? 4 : 200;
    foreach (var x in r.cl) x.c.LoadTime = u => u.EndsWith("p0") ? 7 : -1;
    Op(a, "p0", () => a.k.PlayTrack(a.pl, 0));
    Go(5.3 + rnd.NextDouble());
    Op(a, "p1", () => a.k.PlayTrack(a.pl, 1));
    if (!Until(() => a.k.IsPlaying && P(a) > .5, 9)) { Not(); return; }
    Op(a, "section", () => a.k.Repeat = Section(1f, 4f));
    Go(2 + rnd.NextDouble() * 9);
    Add(h + "over while the section repeats", Cur() != "p1" || ends[0] > 0 || !Until(() => a.k.IsPlaying, .3), $"seed {seed} {Cur()} {ends[0]}");
    Op(a, "resync", () => a.k.Reload());
    bool off = rnd.Next(2) == 0;
    Go(75);
    Add(h + "over after a ReSync", Cur() != "p1" || ends[0] > 0, $"seed {seed} {Cur()} {ends[0]}");
    if (!off) return;
    Op(a, "off", () => a.k.Repeat = 0);
    Go(3);
    Add(h + "over as the section is turned off", Cur() != "p1" || ends[0] > 0, $"seed {seed} {Cur()} {ends[0]}");
  }

  // Turned on and off again before the first round is over, the section moves nobody's video a second time, neither one
  // whose seek takes long, nor, on Unity Video Player, one that has just got ready.
  void SectionOff()
  {
    Begin();
    var o = rnd.Next(2) == 0 ? a : b;
    bool ready = rnd.Next(2) == 0;
    if (ready)
    {
      int k = this.ready[1];
      Op(b, "resync", () => b.k.Reload());
      if (!Until(() => this.ready[1] > k, 9)) { Not(); return; }
      Go(rnd.NextDouble() * .3);
    }
    else BaseVRCVideoPlayer.SeekF = 75;
    double wait = b.k.ActiveHandler.MovesLostUntil;
    Op(o, "section", () => o.k.Repeat = Section(20f, 26f));
    Go(ready ? .1 + rnd.NextDouble() * .5 : 1.2);
    int n = b.vp[vi].asked.Count;
    Op(o, "off", () => o.k.Repeat = 0);
    if (!Until(() => b.k.Repeat == 0, 1)) { Not(); return; }
    Go(.02);
    bool again = b.vp[vi].asked.Count > n;
    if (ready) Add(h + "moved right after it got ready", again && r.w.now < wait - .02, $"seed {seed}");
    else Add(h + "moved again", again, $"seed {seed}");
    Go(3);
    Add(h + "not where the others are", ready && Math.Abs(P(b) - b.k.SharedVideoTime) > .95, $"seed {seed} {P(b):0.00} {b.k.SharedVideoTime:0.00}");
  }

  // A listener told of the section picks another track: those after it hear of no section that is over.
  class PicksOnRepeat : YamaPlayerListener
  {
    public Action act;
    public override void AfterRepeatChanged(ulong repeat)
    {
      if (RepeatUtils.IsOn(repeat)) act();
    }
  }

  class Hears : YamaPlayerListener
  {
    public Controller k;
    public int stale, told;
    public override void AfterRepeatChanged(ulong repeat)
    {
      told++;
      if (repeat != k.Repeat) stale++;
    }
  }

  // The same as the video moves for the section, and another section picked.
  class PicksOnMove : YamaPlayerListener
  {
    public Action act;
    public override void AfterTimeChanged(float time)
    {
      if (act == null) return;
      var now = act;
      act = null;
      now();
    }
  }

  void SectionPicked()
  {
    Begin();
    var o = rnd.Next(2) == 0 ? a : b;
    var hears = new Hears { k = o.k };
    if (rnd.Next(2) == 0)
    {
      var picks = new PicksOnMove();
      o.c.In(() =>
      {
        o.k.AddListener(picks);
        o.k.AddListener(hears);
      });
      bool back = rnd.Next(2) == 0;
      picks.act = () => o.k.Repeat = back ? 0 : Section(30f, 36f);
      Op(o, "section", () => o.k.Repeat = Section(20f, 26f));
      Go(3);
      if (back)
      {
        Add(h + "taken back: not everyone is at the same place", Math.Abs(P(a) - P(b)) > .5 || P(o) < 22, $"seed {seed} {P(a):0.00} {P(b):0.00}");
        return;
      }

      Add(h + "another section is not told once", hears.told != 1 || hears.stale > 0, $"seed {seed} {hears.told} {hears.stale}");
      Add(h + "not in the section picked", r.cl.Any(x => P(x) < 29.9 || P(x) > 36.1), $"seed {seed} {P(a):0.00} {P(b):0.00}");
      return;
    }

    o.c.In(() =>
    {
      o.k.AddListener(new PicksOnRepeat { act = () => o.k.PlayTrack(o.pl, 1) });
      o.k.AddListener(hears);
    });
    Op(a, "section", () => a.k.Repeat = Section(20f, 26f));
    Go(3);
    Add(h + "told of a section that is over", hears.stale > 0, $"seed {seed} {hears.stale}");
    Add(h + "not on the track picked", Cur() != "p1" || r.cl.Any(x => x.k.Repeat != 0), $"seed {seed} {Cur()}");
  }

  // Turned off just after a round, with the seek for it under way: that goes into the shared time, and no video moves for it.
  void SectionRound()
  {
    Begin();
    var o = rnd.Next(2) == 0 ? a : b;
    if (rnd.Next(3) == 0) Op(o, "speed", () => o.k.Speed = new[] { .5f, 1.5f, 2f }[rnd.Next(3)]);
    if (rnd.Next(3) == 0) Op(b, "delay", () => b.k.LocalDelay = (float)(rnd.NextDouble() * 4 - 2));
    Go(2);
    int slow = 5 + rnd.Next(70);
    BaseVRCVideoPlayer.SeekF = slow;
    Op(o, "section", () => o.k.Repeat = Section(20f, 26f));
    int k = 0;
    if (!Until(() => P(a) >= 25, 30)) { Not(); return; }
    k = a.vp[vi].asked.Count;
    int kb = b.vp[vi].asked.Count;
    if (!Until(() => a.vp[vi].asked.Count > k && b.vp[vi].asked.Count >= kb && a.k.SharedVideoTime < 23, 9)) { Not(); return; }
    Go(.05 + rnd.NextDouble() * .5);
    // A delay may have the other go back at another time: not in the same moment.
    k = a.vp[vi].asked.Count; kb = b.vp[vi].asked.Count;
    bool own = b.k.LocalDelay != 0f;
    Op(o, "off", () => o.k.Repeat = 0);
    if (!Until(() => a.k.Repeat == 0 && b.k.Repeat == 0, 1)) { Not(); return; }
    Go(.4);
    Add(h + "moved again", a.vp[vi].asked.Count > k || (!own && b.vp[vi].asked.Count > kb), $"seed {seed} {a.vp[vi].asked.Count - k} {b.vp[vi].asked.Count - kb}");
    Go(12);
    Add(h + "not where it belongs", slow <= 25 && (Math.Abs(P(a) - a.k.SharedVideoTime) > .95 * Math.Max(a.k.Speed, 1) || Math.Abs(P(b) - b.k.SharedVideoTime) > .95 * Math.Max(b.k.Speed, 1)), $"seed {seed} {P(a):0.00} {a.k.SharedVideoTime:0.00} {P(b):0.00} {b.k.SharedVideoTime:0.00}");
  }

  // A short section repeated where one player's seeks take longer than a round. Once it is off, that player is no worse off
  // than after a seek without a section: as far behind (or by less than is put right), and its picture stands no longer. The other one is where it belongs.
  void SectionSlow()
  {
    Begin();
    float slow = .5f + (float)rnd.NextDouble() * 1.5f;
    // About as long as what is put right, it may be put right or not.
    if (Math.Abs(slow - .9f) < .1f) slow += .2f;
    bool fast = rnd.Next(3) == 0;
    SlowOne(slow, fast);
    int len = rnd.Next(4) == 0 ? 6 : rnd.Next(1, 4);
    Op(a, "section", () => a.k.Repeat = Section(5f, 5f + len));
    double worst = 0;
    double to = r.w.now + 10 + rnd.NextDouble() * 20;
    while (r.w.now < to)
    {
      Go(.1);
      // At the end of a round, the two may be on either side of it.
      double far = Math.Abs(P(a) - a.k.SharedVideoTime);
      worst = Math.Max(worst, Math.Min(far, Math.Abs(len - far)));
    }

    Op(a, "off", () => a.k.Repeat = 0);
    if (!Until(() => b.k.Repeat == 0, 1)) { Not(); return; }
    double off = r.w.now;
    Until(() => b.vp[vi].todo.Count == 0, 9);
    double back = r.w.now - off;
    (double behind, double stood, double longest, int sought) = SlowFor(8 - back);
    // The same seek without a section, in a world of its own.
    Begin(avpro: av);
    SlowOne(slow, fast);
    Go(5);
    Op(a, "seek", () => a.k.SetTime(5f));
    (double plain, double plainStood, double plainLongest, int plainSought) = SlowFor(8);
    string s = $"seed {seed} slow {slow:0.00} speed {a.k.Speed} len {len} other {worst:0.00} back {back:0.00} behind {behind:0.00} {plain:0.00} stood {stood:0.00} {plainStood:0.00} longest {longest:0.00} {plainLongest:0.00} sought {sought} {plainSought}";
    Add(h + "the other one is moved", worst > .3 * a.k.Speed, s);
    Add(h + "stands long after it is off", back > slow * 2 + .3, s);
    Add(h + "further behind than after a seek", behind > Math.Max(plain + .1 * a.k.Speed, .9 * a.k.Speed), s);
    // Within the 12 s, one more correction may fall in the one than in the other.
    Add(h + "sought more often than after a seek", sought > plainSought + 1, s);
    Add(h + "stands longer than after a seek", stood > plainStood + slow + .4, s);
    Add(h + "stands longer at a time than after a seek", longest > Math.Max(plainLongest, slow) + .3, s);
  }

  void SlowOne(float slow, bool fast)
  {
    if (fast) Op(a, "speed", () => a.k.Speed = 1.5f);
    // AVPro loads the video again for that.
    Go(4);
    foreach (var v in b.vp) v.ownSeekF = (int)(slow / .02f);
  }

  // After that wait, within 12 s: how far the other one is behind at most as it plays, how long its picture stands, and at a time, and how often it is sought.
  (double, double, double, int) SlowFor(double wait)
  {
    Go(wait);
    int asked = b.vp[vi].asked.Count;
    double behind = 0, stood = 0, longest = 0, now = 0;
    for (int i = 0; i < 120; i++)
    {
      Go(.1);
      if (b.vp[vi].todo.Count > 0)
      {
        stood += .1;
        longest = Math.Max(longest, now += .1);
        continue;
      }

      now = 0;
      behind = Math.Max(behind, Math.Abs(P(b) - b.k.SharedVideoTime));
    }

    return (behind, stood, longest, b.vp[vi].asked.Count - asked);
  }

  // In local mode, paused just after the video has gone past the section's end.
  void SectionPast()
  {
    Begin(local: true);
    Op(a, "section", () => a.k.Repeat = Section(20f, 26f));
    if (rnd.Next(2) == 0) { if (!Until(() => P(a) > 25, 9)) { Not(); return; } Until(() => P(a) < 24, 9); }
    if (!Until(() => P(a) >= 25.9, 9)) { Not(); return; }
    Go(6.01 / 50 * rnd.NextDouble());
    if (P(a) < 25.9) { Not(); return; }
    // The next check comes with the end of the round: a player that jumps ahead passes it before that.
    a.vp[vi].Shift(.15);
    if (P(a) < 26) { Not(); return; }
    Op(a, "pause", () => a.k.Pause());
    int k = a.vp[vi].asked.Count;
    Go(12);
    Add(h + "not paused at the section's start", !a.k.Paused || a.vp[vi].IsPlaying || Math.Abs(P(a) - 20) > .1, $"seed {seed} {P(a):0.00}");
    Add(h + "sought more than once", a.vp[vi].asked.Count > k + 1, $"seed {seed} {a.vp[vi].asked.Count - k}");
  }

  // In local mode, loaded again and paused as soon as the video is ready, before it is brought into the section.
  void SectionAgain()
  {
    Begin(local: true);
    Op(a, "section", () => a.k.Repeat = Section(20f, 26f));
    Go(1 + rnd.NextDouble() * 8);
    Op(a, "resync", () => a.k.Reload());
    if (!Until(() => a.k.IsLoading, 6) || !Until(() => !a.k.IsLoading, 12)) { Not(); return; }
    Go(rnd.Next(4) * .02);
    Op(a, "pause", () => a.k.Pause());
    Go(12);
    Add(h + "outside the section", P(a) < 19.9 || P(a) >= 26, $"seed {seed} {P(a):0.00}");
  }

  // Paused, in local mode or not: a place within the section chosen just before it is turned on holds, although the seek is still under way.
  void SectionWhile()
  {
    bool own = rnd.Next(2) == 0;
    Begin(local: own);
    Go(1 + rnd.NextDouble() * 5);
    int f = BaseVRCVideoPlayer.SeekF = 5 + rnd.Next(70);
    Op(a, "pause", () => a.k.Pause());
    Go(3);
    Op(a, "seek", () => a.k.SetTime(24f));
    Go(.02 * rnd.Next(1, f));
    Op(a, "section", () => a.k.Repeat = Section(20f, 26f));
    Go(12);
    Add(h + "not where it was put", Math.Abs(P(a) - 24) > .02 || Math.Abs(P(b) - 24) > .02, $"seed {seed} {(own ? "local" : "")} {P(a):0.00} {P(b):0.00}");
  }

  // Paused and turned off at once, which others may get together: a video is where it belongs, and not where it was put last.
  void SectionTogether()
  {
    Begin();
    Op(a, "section", () => a.k.Repeat = Section(0f, 6f));
    Op(b, "delay", () => b.k.LocalDelay = rnd.Next(3) == 0 ? 0f : -1f);
    Go(1 + rnd.NextDouble() * 3);
    Op(b, "pause", () => b.k.Pause());
    Go(2);
    Op(b, "seek", () => b.k.SetTime(0f));
    Go(2);
    Op(b, "play", () => b.k.Play());
    Go(3.5 + rnd.NextDouble() * 4);
    Op(a, "pause", () => a.k.Pause());
    Go(.02 * rnd.Next(1, 20));
    Op(a, "off", () => a.k.Repeat = 0);
    Go(4);
    foreach (var x in r.cl)
    {
      double at = x.k.SharedVideoTime;
      Add(h + "not where it belongs", Math.Abs(P(x) - at) > .05, $"seed {seed} c{x.c.id} {P(x):0.00} {at:0.00}");
    }
  }

  // In local mode, the whole video looped since it was put into the section, and paused: turned on again, it goes there.
  void SectionLoop()
  {
    Begin(local: true);
    Op(a, "loop", () => a.k.Loop = true);
    float s = rnd.Next(2) == 0 ? 49.6f : 48.5f;
    if (rnd.Next(2) == 0)
    {
      Op(a, "seek", () => a.k.SetTime(49f));
      if (!Until(() => P(a) > 48, 2)) { Not(); return; }
    }
    else
    {
      Op(a, "section", () => a.k.Repeat = Section(s, 50f));
      Go(.2 + rnd.NextDouble() * .3);
      Op(a, "off", () => a.k.Repeat = 0);
    }

    if (!Until(() => P(a) < 40, 4)) { Not(); return; }
    Go(rnd.NextDouble());
    Op(a, "pause", () => a.k.Pause());
    Go(rnd.NextDouble() * 3);
    Op(a, "section", () => a.k.Repeat = Section(s, 50f));
    Go(.5);
    Add(h + "not there soon", P(a) < 48.4, $"seed {seed} {s} {P(a):0.00}");
    Go(8);
    Add(h + "outside the section", P(a) < 48.4, $"seed {seed} {s} {P(a):0.00}");
  }

  // In local mode, paused right after the whole video looped, before the section took it back: the first pictures do not stay.
  void SectionLoopPause()
  {
    Begin(local: true);
    BaseVRCVideoPlayer.SeekF = rnd.Next(15);
    Op(a, "loop", () => a.k.Loop = true);
    float s = 49.5f - rnd.Next(1, 4);
    Op(a, "section", () => a.k.Repeat = Section(s, 50f));
    Go(1);
    if (!Until(() => P(a) > 45, 3) || !Until(() => P(a) < 40, 5)) { Not(); return; }
    Go(.02 * rnd.Next(4));
    Op(a, "pause", () => a.k.Pause());
    int k = a.vp[vi].asked.Count;
    Go(1);
    Add(h + "outside the section", P(a) < s - .02, $"seed {seed} {s} {P(a):0.00}");
    Add(h + "plays or is sought twice", a.vp[vi].IsPlaying || a.vp[vi].asked.Count > k + 1, $"seed {seed} {a.vp[vi].asked.Count - k}");
  }

  // In local mode, a loop is told late: a place chosen meanwhile holds, and the section's start is not sought twice.
  void SectionLoopTold()
  {
    Begin(local: true);
    BaseVRCVideoPlayer.SeekF = 5 + rnd.Next(10);
    BaseVRCVideoPlayer.NoticeF = rnd.Next(9);
    Op(a, "loop", () => a.k.Loop = true);
    bool pick = rnd.Next(2) == 0;
    Op(a, "section", () => a.k.Repeat = Section(pick ? 20f : 47f, 50f));
    Go(1);
    if (pick)
    {
      Op(a, "seek", () => a.k.SetTime(49f));
      if (!Until(() => P(a) < 5, 4)) { Not(); return; }
      Op(a, "seek 24", () => a.k.SetTime(24f));
      Go(1.5);
      Add(h + "not where it was put", P(a) < 24 || P(a) > 26, $"seed {seed} notice {BaseVRCVideoPlayer.NoticeF} {P(a):0.00}");
      return;
    }

    int k = a.vp[vi].asked.Count;
    Go(12);
    Add(h + "sought twice", a.vp[vi].asked.Count - k > 4, $"seed {seed} notice {BaseVRCVideoPlayer.NoticeF} {a.vp[vi].asked.Count - k}");
  }

  // Paused by one among the video's last moments and turned off by the other, as the end of the round before is told late: it stays paused there.
  void SectionPauseOff()
  {
    Begin();
    BaseVRCVideoPlayer.NoticeF = rnd.Next(9);
    if (rnd.Next(2) == 0) Op(a, "loop", () => a.k.Loop = true);
    Op(a, "section", () => a.k.Repeat = Section(43f, 50f));
    Go(1);
    Op(a, "seek", () => a.k.SetTime(47f));
    double at = 49.8 + rnd.NextDouble() * .19;
    if (!Until(() => P(b) >= at && P(b) > 48, 5)) { Not(); return; }
    Op(b, "pause", () => b.k.Pause());
    if (!Until(() => a.k.SyncedState == PlayerState.Paused, 1)) { Not(); return; }
    int told = ends[0] + ends[1] + loops[0] + loops[1];
    Go(.02 * rnd.Next(6));
    double place = a.k.SharedVideoTime;
    // As the screen does, which keeps where the section starts and ends.
    Op(a, "off", () => a.k.Repeat = RepeatUtils.GetPackedData(RepeatUtils.NewRepeatStatus(false, 43f, 50f)));
    Go(3);
    Add(h + "an end or a loop told in the pause", ends[0] + ends[1] + loops[0] + loops[1] != told, $"seed {seed} notice {BaseVRCVideoPlayer.NoticeF} {ends[0]} {ends[1]} {loops[0]} {loops[1]} before {told}");
    Add(h + "the pause is not shared any more", a.k.SyncedState != PlayerState.Paused || b.k.SyncedState != PlayerState.Paused, $"seed {seed} {a.k.SyncedState} {b.k.SyncedState}");
    Add(h + "the shared place changed", Math.Abs(a.k.SharedVideoTime - place) > .01 || Math.Abs(b.k.SharedVideoTime - place) > .01, $"seed {seed} {place:0.000} {a.k.SharedVideoTime:0.000} {b.k.SharedVideoTime:0.000}");
    Add(h + "not paused where it was", !a.k.Paused || !b.k.Paused || Math.Abs(P(a) - place) > .05 || Math.Abs(P(b) - place) > .05, $"seed {seed} notice {BaseVRCVideoPlayer.NoticeF} {place:0.00} {a.k.SyncedState} {P(a):0.00} {P(b):0.00}");
  }

  // In local mode, a section to the video's end whose end is told late: the video does not stand at its start for long.
  void SectionTold()
  {
    Begin(local: true);
    BaseVRCVideoPlayer.SeekF = 0;
    BaseVRCVideoPlayer.NoticeF = rnd.Next(8);
    int len = rnd.Next(1, 4);
    Op(a, "section", () => a.k.Repeat = Section(50f - len, 50f));
    double stood = 0, worst = 0;
    for (int i = 0; i < 700; i++)
    {
      Go(.02);
      stood = a.vp[vi].IsPlaying ? 0 : stood + .02;
      worst = Math.Max(worst, stood);
    }

    Add(h + "stands", worst > .15 + BaseVRCVideoPlayer.NoticeF * .04 + .06, $"seed {seed} notice {BaseVRCVideoPlayer.NoticeF} {worst:0.00}");
    Add(h + "outside the section", P(a) < 49.9 - len, $"seed {seed} {P(a):0.00}");
  }

  // In local mode, whatever is done one after another: a video that plays is not outside the section for long, and one that is paused comes to be in it.
  void SectionOwn()
  {
    Begin(local: true);
    int seekF = BaseVRCVideoPlayer.SeekF = rnd.Next(16);
    float s = 20, e = 26;
    double outside = 0, worst = 0;
    string at = "";
    void Pass(double t)
    {
      for (double to = r.w.now + t; r.w.now < to;)
      {
        Go(.02);
        bool ok = a.k.IsLoading || !a.k.IsPlaying || (P(a) > s - .1 && P(a) < e + .05 * a.k.Speed);
        outside = ok ? 0 : outside + .02;
        if (outside > worst) { worst = outside; at = $"{r.w.now:0.00} at {P(a):0.00}"; }
      }
    }

    Op(a, "section", () => a.k.Repeat = Section(s, e));
    Pass(1);
    for (int i = rnd.Next(3, 9); i > 0; i--)
    {
      int what = rnd.Next(8);
      float to = (float)rnd.NextDouble() * 50;
      if (what < 2) Op(a, "seek", () => a.k.SetTime(to));
      else if (what == 2) Op(a, "seek near the end", () => a.k.SetTime(e - .05f - to / 100));
      else if (what == 3) Op(a, "speed", () => a.k.Speed = new[] { .5f, 1f, 1.5f, 2f }[rnd.Next(4)]);
      else if (what == 4) Op(a, "resync", () => a.k.Reload());
      else if (what == 5) Op(a, "another section", () => { s = 1 + (int)(to * .9f); e = Math.Min(50, s + rnd.Next(1, 8)); a.k.Repeat = Section(s, e); });
      else if (a.k.Paused) Op(a, "play", () => a.k.Play());
      else Op(a, "pause", () => a.k.Pause());
      Pass(rnd.Next(3) == 0 ? .02 * rnd.Next(1, 20) : rnd.NextDouble() * 6);
    }

    Pass(12);
    // A seek is taken to be under way for 0.5 s, and the one that brings the video back takes its time.
    Add(h + "plays outside the section", worst > .5 + .1 + seekF * .02 * 2 + .06, $"seed {seed} {worst:0.00} s, until {at}, seek {seekF * .02:0.00}");
    Add(h + "outside the section", P(a) < s - .1 || P(a) > e + .3, $"seed {seed} {s}-{e} {P(a):0.00} {(a.k.Paused ? "paused" : "")}");
  }

  // In local mode, a place just before the section's end is chosen: the video goes back from the end at once.
  void SectionNear()
  {
    Begin(local: true);
    BaseVRCVideoPlayer.SeekF = rnd.Next(16);
    float speed = new[] { 1f, 1.5f, 2f }[rnd.Next(3)];
    Op(a, "speed", () => a.k.Speed = speed);
    // AVPro loads the video again for that.
    Go(4);
    Op(a, "section", () => a.k.Repeat = Section(20f, 26f));
    Go(1 + rnd.NextDouble());
    float to = 26 - .05f - (float)rnd.NextDouble() * .4f;
    Op(a, "seek", () => a.k.SetTime(to));
    double far = 0;
    for (int i = 0; i < 80; i++) { Go(.02); far = Math.Max(far, P(a)); }
    Add(h + "past the section's end", far > 26 + .14 * speed, $"seed {seed} speed {speed} to {to:0.00} {far:0.00}");
    Add(h + "outside the section", P(a) < 19.9 || P(a) >= 26, $"seed {seed} {P(a):0.00}");
  }

  // Paused for as long as whole rounds take, played on and turned off at once: the time that stood still made no rounds.
  void SectionStood()
  {
    Begin();
    Op(a, "speed", () => a.k.Speed = new[] { .5f, 1f, 2f }[rnd.Next(3)]);
    Op(b, "delay", () => b.k.LocalDelay = (float)(rnd.NextDouble() * 1.8 - .9));
    Op(a, "section", () => a.k.Repeat = Section(20f, 22f));
    Go(2 + rnd.NextDouble() * 6);
    Op(a, "pause", () => a.k.Pause());
    double at = r.w.now;
    Go(1);
    while (r.w.now - at < 2.0 / a.k.Speed - .025) Go(.02);
    Op(a, "play and off", () => { a.k.Play(); a.k.Repeat = 0; });
    if (!Until(() => b.k.Repeat == 0, 1)) { Not(); return; }
    Go(1.5);
    Add(h + "not where it belongs", Math.Abs(P(b) - b.k.SharedVideoTime) > .4 * a.k.Speed, $"seed {seed} {P(b):0.00} {b.k.SharedVideoTime:0.00}");
  }

  // In local mode, paused where a video that ended has begun again, before the seek to the section's start has worked.
  void SectionEnd()
  {
    Begin(local: true);
    float len = a.k.Duration;
    bool loop = rnd.Next(2) == 0;
    if (loop) Op(a, "loop", () => a.k.Loop = true);
    else BaseVRCVideoPlayer.DropEnd = true;
    // Its start may be close to the video's own.
    float from = rnd.Next(2) == 0 ? len - 8f : .3f + (float)rnd.NextDouble() * 2;
    Op(a, "section", () => a.k.Repeat = Section(from, len));
    Go(1);
    // One round before, so that its start is what was asked for last already.
    for (int i = rnd.Next(1, 3); i > 0; i--)
    {
      Op(a, "seek", () => a.k.SetTime(len - 2f));
      if (!Until(() => P(a) > len - 1, 6) || !Until(() => P(a) < from + 1f, 6)) { Not(); return; }
      Go(i > 1 ? 7 : rnd.NextDouble() * .3);
    }

    bool off = !loop && rnd.Next(3) == 0;
    if (off) Op(a, "off", () => a.k.Repeat = 0);
    else Op(a, "pause", () => a.k.Pause());
    Go(off ? 3 : 8);
    Add(h + (loop ? "looped: " : "") + "outside the section" + (off ? " after it is off" : ""), P(a) < from - .01f || P(a) > len, $"seed {seed} {P(a):0.00} {from:0.00}");
    if (off) return;
    int asked = a.vp[vi].asked.Count;
    Go(8);
    Add(h + "moved again and again", a.vp[vi].asked.Count > asked, $"seed {seed}");
  }

  // On one's own, paused outside the section that is turned on.
  void SectionLocal()
  {
    Begin(local: true);
    Go(1 + rnd.NextDouble() * 3);
    bool slow = rnd.Next(2) == 0, playing = rnd.Next(2) == 0;
    if (slow)
    {
      // A seek is under way as the section is turned on, from within it to elsewhere.
      Op(a, "seek 22", () => a.k.SetTime(22f));
      Go(1);
      BaseVRCVideoPlayer.SeekF = 75;
      if (playing) Op(a, "seek 33", () => a.k.SetTime(33f));
      Go(.2);
    }

    Op(a, "pause", () => a.k.Pause());
    if (slow && !playing) Op(a, "seek 33", () => a.k.SetTime(33f));
    Go(.3);
    Op(a, "section", () => a.k.Repeat = Section(20f, 26f));
    Go(slow ? 7 : 1);
    Add(h + "outside the section", P(a) < 19.99 || P(a) > 26, $"seed {seed} {P(a):0.00}");
    int asked = a.vp[vi].asked.Count;
    if (slow) { Go(6); Add(h + "moved again and again", a.vp[vi].asked.Count > asked, $"seed {seed}"); }
    if (rnd.Next(2) == 0)
    {
      Op(a, "resync", () => a.k.Reload());
      Go(9);
      Add(h + "outside the section after a ReSync", P(a) < 19.99 || P(a) > 26, $"seed {seed} {P(a):0.00}");
    }

    Op(a, "play", () => a.k.Play());
    Go(8);
    Add(h + "outside the section once it plays", P(a) < 19.9 || P(a) > 26.6, $"seed {seed} {P(a):0.00}");
  }

  // A place chosen in a pause, that the delay puts elsewhere than the shared one, does not hold where a section repeats.
  void SectionPaused()
  {
    Begin();
    Op(b, "delay", () => b.k.LocalDelay = rnd.Next(2) == 0 ? 1.2f : -1.2f);
    Go(.5);
    Op(b, "pause", () => b.k.Pause());
    Go(.5);
    float to = 27 + (float)rnd.NextDouble() * 5;
    Op(b, $"seek {to:0.00}", () => b.k.SetTime(to));
    Go(1.5);
    Op(b, "section", () => b.k.Repeat = Section(20f, 26f));
    Go(1.5);
    bool resync = rnd.Next(2) == 0;
    if (resync) { Op(b, "resync", () => b.k.Reload()); Go(8); }
    Add(h + "outside the section", r.cl.Any(x => P(x) < 19.99 || P(x) > 26.01), $"seed {seed} {P(a):0.00} {P(b):0.00}");
    Op(b, "play", () => b.k.Play());
    Go(9 + rnd.NextDouble() * 3);
    Add(h + "outside the section once it plays", r.cl.Any(x => P(x) < 19.9 || P(x) > 26.6), $"seed {seed} {P(a):0.00} {P(b):0.00}");
    Add(h + "off the shared place by 1 s", r.cl.Any(x => Math.Abs(P(x) - x.k.SharedVideoTime) is > 1 and < 4.9), $"seed {seed}");
  }

  // One whose place waits chooses another during the last pictures, and the video ends: it ends once more from the shared
  // place, once that is made, and is over once.
  void S23()
  {
    if (!LastPicturesBooked()) { Not(); return; }
    float to = 49.92f + (float)rnd.NextDouble() * .06f;
    Op(b, $"seek {to:0.00}", () => b.k.SetTime(to));
    if ((float)b.k.Get("_placeAt") == 0f) { Not(); return; }
    int e = b.vp[vi].ends;
    if (!Until(() => b.vp[vi].ends > e, 1)) { Not(); return; }
    double at = (float)b.k.Get("_placeAt");
    if (at == 0) { Not(); return; }
    Go(Math.Max(0, at - r.w.now - .05));
    Add(h + "over before it is placed", Cur() != "p0" || ends[1] > 0, $"seed {seed} {Cur()}");
    Go(6);
    Add(h + "not over once", Cur() != "p1" || ends[1] != 1, $"seed {seed} {Cur()} {ends[1]}");
  }

  // The same, with a seek still under way that takes the video away before it ends: the place chosen is made when the
  // other one is due, or at a pause, and forgotten when someone else seeks. AVPro is moved at once, as in s21.
  void S24()
  {
    if (!LastPicturesBooked(false)) { Not(); return; }
    float to = 49.92f + (float)rnd.NextDouble() * .06f;
    int e = b.vp[vi].ends;
    Op(b, "seek 5", () => b.k.SetTime(5f));
    Go(.02);
    int asked = b.vp[vi].asked.Count;
    Op(b, $"seek {to:0.00}", () => b.k.SetTime(to));
    double at = (float)b.k.Get("_placeAt");
    if (at - r.w.now < .3 || b.vp[vi].ends > e || P(b) < 40) { Not(); return; }
    int how = rnd.Next(3);
    string g = h + new[] { "goes on: ", "paused: ", "someone else seeks: " }[how];
    if (how == 1)
    {
      Go(.02 * rnd.Next(0, 12));
      if (b.vp[vi].ends > e) { Not(); return; }
      Op(b, "pause", () => b.k.Pause());
      Go(3);
      Add(g + "not at the place chosen", Math.Abs(P(b) - to) > .02, $"seed {seed} {P(b):0.00} want {to:0.00}");
      return;
    }

    if (how == 2)
    {
      // Not within the time it takes them to hear of each other.
      Until(() => false, .25);
      if (P(b) > 40 || (float)b.k.Get("_placeAt") < r.w.now + .15) { Not(); return; }
      Op(a, "seek 10", () => a.k.SetTime(10f));
      Go(3);
      Add(g + "not where the other one is", Math.Abs(P(b) - P(a) - .8) > .5, $"seed {seed} {P(b):0.00} {P(a):0.00}");
      Add(g + "went to the place chosen", b.vp[vi].asked.Skip(asked).Any(x => Math.Abs(x - to) < .01), $"seed {seed}");
      return;
    }

    if (!Until(() => P(b) < 40, .25)) { Not(); return; }
    Go(4);
    Add(g + "the place chosen is not made", !b.vp[vi].asked.Skip(asked).Any(x => Math.Abs(x - to) < .01), $"seed {seed}");
    Add(g + "made from the shared place", b.vp[vi].asked.Skip(asked).Any(x => x > 40 && Math.Abs(x - to) > .02), $"seed {seed} {string.Join(" ", b.vp[vi].asked.Skip(asked))}");
    Add(g + "not over once", Cur() != "p1" || ends[1] != 1, $"seed {seed} {Cur()} {ends[1]}");
  }

  // A move is held during the last pictures, and then the track is stopped, another one is picked, or the video loops:
  // nothing of it comes to the video that plays then.
  void HeldThen()
  {
    if (!LastPictures(0f)) { Not(); return; }
    float to = 49.92f + (float)rnd.NextDouble() * .06f;
    int how = rnd.Next(4);
    string g = h + new[] { "stopped", "another one picked", "looped", "stopped and picked again" }[how];
    if (how == 2) a.vp[vi].Loop = b.vp[vi].Loop = true;
    Op(a, "seek 5", () => a.k.SetTime(5f));
    Go(.02 * rnd.Next(1, 3));
    Op(a, $"seek {to:0.00}", () => a.k.SetTime(to));
    if (!a.k.IsPlaying || P(a) < 49) { Not(); return; }
    int asked = a.vp[vi].asked.Count;
    int k = ready[0];
    if (how == 0) Op(a, "stop", () => a.k.Stop());
    if (how == 1) Op(a, "p1", () => a.k.PlayTrack(a.pl, 1));
    if (how == 3) Op(a, "stop and p0", () => { a.k.Stop(); a.k.PlayTrack(a.pl, 0); });
    if (how == 2)
    {
      // Its seek back is lost, as when the video had ended just then.
      a.vp[vi].todo.Clear();
      if (!Until(() => P(a) < 1, 1)) { Not(); return; }
      asked = a.vp[vi].asked.Count;
      Go(3);
      Add(g + ": moved to the place that was held", a.vp[vi].asked.Skip(asked).Any(x => x > 40), $"seed {seed}");
      return;
    }

    Go(how == 0 ? 2 : 9);
    Add(g + ": moved to the place that was held", a.vp[vi].asked.Skip(asked).Any(x => x > 40), $"seed {seed}");
    Add(g + ": a place still waits", (float)a.k.Get("_placeAt") > 0f, $"seed {seed}");
    if (how > 0) Add(g + ": it does not play from its beginning", ready[0] <= k || !a.k.IsPlaying || P(a) > 9, $"seed {seed} {P(a):0.00}");
  }

  // a, the owner with that delay, shows its last pictures, and a seek takes some frames.
  bool LastPictures(float delay, bool? avpro = null)
  {
    Begin(avpro: avpro);
    Op(a, "delay " + delay, () => a.k.LocalDelay = delay);
    Op(a, "seek 45", () => a.k.SetTime(45f));
    Go(1);
    BaseVRCVideoPlayer.SeekF = 4 + rnd.Next(8);
    return Until(() => P(a) >= 49.9, 12) && Cur() == "p0" && ends[0] == 0;
  }

  // b, 1.2 s behind, as one who has just joined, shows its last pictures while its place still waits to be made. a is
  // further behind, so that the track goes on.
  bool LastPicturesBooked(bool? avpro = null)
  {
    Begin(avpro: avpro);
    Op(a, "delay -2", () => a.k.LocalDelay = -2f);
    Op(b, "delay -1.2", () => b.k.LocalDelay = -1.2f);
    Op(a, "seek 45", () => a.k.SetTime(45f));
    double before = .3 + rnd.NextDouble() * .4;
    if (!Until(() => P(b) >= 50 - 1.5 - before, 12)) return false;
    int k = ready[1];
    Op(b, "resync", () => b.k.Reload());
    if (!Until(() => ready[1] > k, 4)) return false;
    Go(.04 + rnd.NextDouble() * .1);
    // Everyone's time is shared anew, a little later than it was.
    float to = (float)P(a) + .02f;
    Op(a, $"seek {to:0.00}", () => a.k.SetTime(to));
    if (!Until(() => (float)b.k.Get("_placeAt") > 0f, .3)) return false;
    BaseVRCVideoPlayer.SeekF = 4 + rnd.Next(8);
    return Until(() => P(b) >= 49.9, 2) && Cur() == "p0" && ends[1] == 0 && (float)b.k.Get("_placeAt") > 0f;
  }

  // A timeline that goes along with that track at x.
  PlayableDirector Timeline(Cl x, string track)
  {
    var d = new PlayableDirector { gameObject = new GameObject { name = "timeline" } };
    x.c.In(() =>
    {
      var m = new TimelineSync { gameObject = new GameObject { name = "TimelineSync" }, _controller = x.k };
      x.c.owner["TimelineSync"] = 0;
      m.Set("_urls", new[] { "https://v/" + track });
      m.Set("_timelines", new[] { d });
      m.Set("_hideOnStop", new[] { false });
      m.Start();
    });
    return d;
  }

  // b gets ready just before its end, which it then waits at.
  // back: how far a goes back, less than b is ahead, so that b stays at its end.
  bool ReadyAtEnd(float ahead, double before)
  {
    Op(b, "delay " + ahead, () => b.k.LocalDelay = ahead);
    Op(a, "seek 40", () => a.k.SetTime(40f));
    Until(() => P(a) >= 50 - ahead - before - 1.5, 20);
    int k = ready[1];
    Op(b, "resync", () => b.k.Reload());
    return Until(() => ready[1] > k, 4) && Cur() == "p0";
  }
}
