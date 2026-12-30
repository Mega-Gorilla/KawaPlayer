using System;
using System.Collections.Generic;
using System.Linq;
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

  // The scene s20 in a repeated section that ends after the place chosen: back to its start once, for everyone.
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
    // The section's end is not looked at while a place waits to be made.
    double due = 0;
    int back = 0;
    float shared = (float)b.k.Get("_syncedVideoTime");
    double e = r.w.now + 6;
    while (r.w.now < e)
    {
      if (due == 0 && P(b) >= 49.2 && (float)b.k.Get("_placeAt") == 0f) due = r.w.now;
      float now = (float)b.k.Get("_syncedVideoTime");
      if (now < shared - 5 && back++ == 0)
      {
        Add(g + "goes back later than 0.55 s after the end", due > 0 && r.w.now - due > .55, $"seed {seed} {r.w.now - due:0.00}");
        e = r.w.now + 2;
      }

      shared = now;
      r.w.Step();
    }

    Add(g + "everyone is sent back not once", back != 1, $"seed {seed} {back}");
    Add(g + "over, or someone is elsewhere", Cur() != "p0" || r.cl.Any(x => !x.k.IsPlaying || P(x) < 39 || P(x) > 46), $"seed {seed} {Cur()} {P(a):0.00} {P(b):0.00}");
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

  // A listener told before the timeline is, which picks another place as it hears of a pause.
  class Rewinds : YamaPlayerListener
  {
    public Controller k;
    public override void AfterVideoPaused() => k.SetTime(0f);
  }

  // A pause that comes while a seek is under way: the timeline stands where the video is put, not where it was before.
  void LinePaused()
  {
    Begin(play: false);
    bool other = rnd.Next(2) == 0;
    if (other) b.c.In(() => b.k.AddListener(new Rewinds { k = b.k }));
    var line = Timeline(b, "p0");
    Op(a, "p0", () => a.k.PlayTrack(a.pl, 0));
    Go(5);
    if (rnd.Next(2) == 0) Delay(b);
    Op(a, "seek 25", () => a.k.SetTime(25f));
    Go(3);
    BaseVRCVideoPlayer.SeekF = 10 + rnd.Next(20);
    if (!other)
    {
      int k = ready[1];
      Op(b, "resync", () => b.k.Reload());
      if (!Until(() => ready[1] > k, 9)) { Not(); return; }
      Go(rnd.NextDouble() * .3);
    }

    Op(a, "pause", () => a.k.Pause());
    Go(.3);
    string g = h + (other ? "another listener goes back: " : "right after a ReSync: ");
    double least = 99, e = r.w.now + 2;
    while (r.w.now < e)
    {
      r.w.Step();
      least = Math.Min(least, line.time);
    }

    if (!other) Add(g + "it jumps back", least < 20, $"seed {seed} {least:0.00}");
    Add(g + "it stands elsewhere than the video", Math.Abs(line.time - P(b)) > .02, $"seed {seed} {line.time:0.00} {P(b):0.00}");
    Op(a, "play", () => a.k.Play());
    Go(4);
    // The video stands while the seek of the play is under way.
    Add(g + "it is off the video once it plays", Math.Abs(line.time - P(b)) > .1 + BaseVRCVideoPlayer.SeekF * .02, $"seed {seed} {line.time:0.00} {P(b):0.00}");
  }

  // The video shows after its timeline went on without it, and is itself moved to its place before the two are compared.
  // Someone may seek meanwhile, or this player, at another speed, goes back to 1x.
  void LineLateVideo()
  {
    Begin(play: false);
    BaseVRCVideoPlayer.StartF = rnd.Next(30);
    BaseVRCVideoPlayer.SeekF = rnd.Next(30);
    double load = 3 + rnd.NextDouble() * 3;
    b.c.LoadTime = _ => load;
    if (rnd.Next(2) == 0) Delay(b);
    int how = rnd.Next(4);
    if (how == 2)
    {
      // Slow enough to start for the controller to move it.
      BaseVRCVideoPlayer.StartF = 40 + rnd.Next(40);
      Op(b, "speed 1.5", () => b.k.Speed = 1.5f);
      Go(1);
    }

    var line = Timeline(b, "p0", out var sync);
    int k = ready[1];
    Op(a, "p0", () => a.k.PlayTrack(a.pl, 0));
    if (!Until(() => line.on, 12) || !Until(() => ready[1] > k, 12)) { Not(); return; }
    // Compared once: a seek after that leaves the video behind for as long as it takes.
    bool compared = false;
    if (how == 1)
    {
      Go(rnd.NextDouble() * 4);
      Op(a, "seek 20", () => a.k.SetTime(20f));
      Until(() =>
      {
        if (P(b) > 19 || b.k.SharedVideoTime > 17) return true;
        compared = b.k.HasStarted && (float)sync.Get("_videoCheckSince") <= 0f;
        return false;
      }, 2);
    }
    else if (how == 2)
    {
      Go(1 + rnd.NextDouble() * 7);
      Op(b, "speed 1", () => b.k.Speed = 1f);
    }

    // The last move, by whom it may be, has been compared too. Left alone, the timeline follows the video once.
    // More than once only where the controller, which had left the video where it was, moves it after all: with that move,
    // and once more by what the seek took.
    int jumps = 0, moved = 0, asked = b.vp[vi].asked.Count;
    double was = line.time, e = r.w.now + 14;
    while (r.w.now < e)
    {
      r.w.Step();
      if (jumps == 1 && b.vp[vi].asked.Count > asked) moved++;
      asked = b.vp[vi].asked.Count;
      if (Math.Abs(line.time - was - (line.on ? .02 : 0)) > .3) jumps++;
      was = line.time;
    }

    if (how == 0 || how == 3) Add(h + "the timeline jumps twice", jumps > 1 + 2 * moved, $"seed {seed} {jumps}");
    Until(() => r.w.now > b.ev.Last(x => x.ev is "Time" or "Started").t + 9, 13);
    Add(h + (how == 2 ? "speed: " : how == 1 ? "seek: " : "") + "the timeline is off the video", !line.on || Math.Abs(line.time - P(b)) > .15 + (compared ? BaseVRCVideoPlayer.SeekF * .02 : 0), $"seed {seed} {line.time:0.00} {P(b):0.00}");
  }

  // No video here, or not yet, and a delay that has this player begin later than everyone: the opening is shown once, and
  // the timeline goes on without waiting for the video to start.
  void LineBeginning()
  {
    Begin(play: false, dur: 20);
    BaseVRCVideoPlayer.StartF = rnd.Next(2) * 125;
    float delay = -.3f - (float)rnd.NextDouble() * 2;
    // It gets ready while the timeline still stands, a little after the owner's video starts, or later.
    double starts = 1.5 + BaseVRCVideoPlayer.StartF * .02;
    double load = new[] { 900, 900, starts + 2.5, starts + .2 - rnd.NextDouble() * delay }[rnd.Next(4)];
    b.c.LoadTime = _ => load;
    Op(b, $"delay {delay:0.00}", () => b.k.LocalDelay = delay);
    var line = Timeline(b, "p0");
    // Other things at once, for one that never has a video: a loop, a section shorter than the delay, or a shorter delay.
    int how = load > 99 ? rnd.Next(4) : 0;
    string g = h + new[] { "", "loop: ", "short section: ", "delay cut: " }[how];
    if (how == 1) Op(a, "loop", () => a.k.Loop = true);
    Op(a, "p0", () => a.k.PlayTrack(a.pl, 0));
    if (!Until(() => b.k.SyncedState == PS.Playing, 9)) { Not(); return; }
    double from = r.w.now, settled = from;
    if (how == 2)
    {
      Go(.1);
      Op(a, "section", () => a.k.Repeat = RepeatUtils.GetPackedData(RepeatUtils.NewRepeatStatus(true, 0f, .8f)));
    }

    double cut = from + rnd.NextDouble() * -delay;
    int back = 0, waiting = 0;
    double was = 0, e = from + (how == 1 || how == 2 ? 30 : 12);
    bool off = false;
    while (r.w.now < e)
    {
      if (how == 3 && settled == from && r.w.now >= cut)
      {
        Op(b, "delay 0", () => b.k.LocalDelay = 0f);
        settled = r.w.now + 1.1;
      }

      r.w.Step();
      if (line.time < was - .15 && was < 10) back++;
      was = line.time;
      waiting = Math.Max(waiting, b.c.delayed.Count(x => x.ev == "_LeaveBeginning"));
      if (r.w.now < settled || b.k.HasStarted && b.k.IsPlaying && !b.k.IsLoading) continue;
      double want = b.k.SharedVideoTime;
      off |= Math.Abs(line.time - want) > .15 || want > .15 && !line.on;
    }

    if (how != 2)
    {
      Add(g + "the opening is shown again", back > 0, $"seed {seed} {delay:0.00} {back}");
      Add(g + "elsewhere than its place, or standing", off, $"seed {seed} {delay:0.00} {load:0.00}");
    }

    // Another is sent only for a sooner beginning: once here, as the delay is cut.
    Add(g + "more than two events wait", waiting > 2, $"seed {seed} {delay:0.00} {waiting}");
  }

  // The track is paused before the video here is ready, and the viewer picks a place that this player's delay puts
  // elsewhere than the shared one, and plays: the timeline starts where the video was put.
  void LinePicked()
  {
    Begin(play: false);
    double load = 4 + rnd.NextDouble();
    b.c.LoadTime = _ => load;
    Op(b, "delay", () => b.k.LocalDelay = .3f + (float)rnd.NextDouble() * .4f);
    var line = Timeline(b, "p0");
    int k = ready[1];
    Op(a, "p0", () => a.k.PlayTrack(a.pl, 0));
    if (!Until(() => a.k.IsPlaying, 9)) { Not(); return; }
    Go(.5);
    Op(a, "pause", () => a.k.Pause());
    if (!Until(() => ready[1] > k, 12)) { Not(); return; }
    Go(1);
    Op(b, "seek 0", () => b.k.SetTime(0f));
    // The check made once a second may come between the play and the start.
    Go(.5 + rnd.NextDouble());
    Op(b, "play", () => b.k.Play());
    double most = 0;
    for (double e = r.w.now + 12; r.w.now < e;)
    {
      r.w.Step();
      if (P(b) > .1) most = Math.Max(most, Math.Abs(line.time - P(b)));
    }

    Add(h + "the timeline is off the video", !line.on || most > .15, $"seed {seed} {most:0.00}");
  }

  // One that stands before the beginning, and gets a video meanwhile or not: its delay is changed, or someone seeks, and
  // it goes on from where it belongs then, once, and stands no longer than it has to.
  void LineStand()
  {
    Begin(play: false, dur: 40);
    BaseVRCVideoPlayer.StartF = rnd.Next(25);
    float delay = -.6f - (float)rnd.NextDouble() * 2;
    // Ready before the timeline begins, or never.
    double starts = 1.5 + BaseVRCVideoPlayer.StartF * .02, load = rnd.Next(2) == 0 ? 900 : starts + .2 - rnd.NextDouble() * delay;
    b.c.LoadTime = _ => load;
    Op(b, $"delay {delay:0.00}", () => b.k.LocalDelay = delay);
    var line = Timeline(b, "p0", out var sync);
    Op(a, "p0", () => a.k.PlayTrack(a.pl, 0));
    if (!Until(() => b.k.SyncedState == PS.Playing, 9)) { Not(); return; }
    int how = rnd.Next(3);
    string g = h + new[] { "delay longer: ", "delay shorter: ", "seek: " }[how];
    Go(rnd.NextDouble() * -delay * .8);
    bool early = false;
    for (int i = 1 + rnd.Next(3); i > 0 && how < 2; i--)
    {
      float to = b.k.LocalDelay + (how == 0 ? -.05f : .05f) * (1 + rnd.Next(16));
      if (to < -5 || to > -.05f) break;
      // One that has begun with its video goes with it.
      bool stood = (bool)sync.Get("_standing");
      Op(b, $"delay {to:0.00}", () => b.k.LocalDelay = to);
      for (double e = r.w.now + .02 + rnd.NextDouble() * .3; r.w.now < e;)
      {
        r.w.Step();
        early |= stood && b.k.TimeToBeginning > .1 && line.time > .02;
      }
    }

    // By as much as is left until then, whether the video here has started or not.
    Add(g + "it begins too soon", early && how == 0, $"seed {seed} {delay:0.00} {load:0.00}");

    if (how == 2) Op(a, "seek", () => a.k.SetTime((float)rnd.NextDouble() * 2));
    // What is shared takes some frames to come, and so does the timeline's word to begin.
    Go(.3);
    double was = line.time, worst = 0, first = -1;
    int back = 0;
    for (double e = r.w.now + 5; r.w.now < e;)
    {
      r.w.Step();
      if (line.time < was - .15) back++;
      if (first < 0 && line.time > 0) first = line.time;
      was = line.time;
      // One that has just got ready is moved a little later, and the timeline with it.
      if ((float)b.k.Get("_placeAt") > 0f) continue;
      // It may stand still with the video, but not where the video is going on already.
      double want = b.k.SharedVideoTime;
      if (want > .3 || line.time > .3) worst = Math.Max(worst, Math.Min(Math.Abs(line.time - want), b.k.IsLoading ? 99 : Math.Abs(line.time - P(b))));
    }

    Add(g + "the opening is shown again", back > 0 && worst > .3, $"seed {seed} {delay:0.00} {back}");
    Add(g + "elsewhere than its place", worst > .3 || !line.on, $"seed {seed} {delay:0.00} {load:0.00} {worst:0.00} {line.on}");
  }

  // A ReSync while the first load is slow, and both get ready: the timeline is compared with the later video as well.
  void LineTwice()
  {
    Begin(play: false);
    BaseVRCVideoPlayer.StartF = 5 + rnd.Next(15);
    BaseVRCVideoPlayer.SeekF = 5 + rnd.Next(20);
    double first = 16.5 + rnd.NextDouble() * 4;
    b.c.LoadTime = _ => first;
    var line = Timeline(b, "p0");
    int k = ready[1];
    Op(a, "p0", () => a.k.PlayTrack(a.pl, 0));
    Go(15.5);
    double second = first - 15.5 + .5 + rnd.NextDouble() * 12;
    b.c.LoadTime = _ => second;
    Op(b, "resync", () => b.k.Reload());
    if (!Until(() => ready[1] > k + 1, 25)) { Not(); return; }
    Go(17);
    Add(h + "the timeline is off the video", !line.on || Math.Abs(line.time - P(b)) > .15, $"seed {seed} {line.time:0.00} {P(b):0.00}");
  }

  // Issue #399, in local mode: paused in the middle of seeks, played on in the middle of one, or stood still to load, the
  // video and the timeline are together again some seconds later.
  void LineLocal()
  {
    Begin(local: true);
    var line = Timeline(a, "p0");
    Op(a, "stop", () => a.k.Stop());
    Go(6);
    Op(a, "p0", () => a.k.PlayTrack(a.pl, 0));
    if (!Until(() => line.on && P(a) > 1, 12)) { Not(); return; }
    BaseVRCVideoPlayer.SeekF = 20 + rnd.Next(60);
    int how = rnd.Next(3);
    string g = h + new[] { "paused in seeks: ", "played on in a seek: ", "stood still: " }[how];
    if (how == 1) { Op(a, "pause", () => a.k.Pause()); Go(.5); }
    for (int i = how == 2 ? 0 : 1 + rnd.Next(4); i > 0; i--)
    {
      Op(a, "seek", () => a.k.SetTime(5 + (float)rnd.NextDouble() * 30));
      Go(rnd.NextDouble() * .4);
    }

    if (how == 0) Op(a, "pause", () => a.k.Pause());
    if (how == 1) Op(a, "play", () => a.k.Play());
    if (how == 2) a.vp[vi].stall = 50 + rnd.Next(250);
    // Seeks asked for one after another take their time one after another as well.
    double jumped = r.w.now, off = r.w.now, last = P(a);
    for (double end = r.w.now + 12; r.w.now < end;)
    {
      Go(.02);
      if (Math.Abs(P(a) - last) > .1 || a.vp[vi].stall > 0) jumped = r.w.now;
      last = P(a);
      if ((how != 0 && !line.on) || Math.Abs(line.time - P(a)) > (how == 0 ? .02 : .31)) off = r.w.now;
    }

    Add(g + "the timeline follows late", off > jumped + 4.2, $"seed {seed} {off - jumped:0.00}");
    Add(g + "the timeline is off the video", (how != 0 && !line.on) || Math.Abs(line.time - P(a)) > (how == 0 ? .02 : .31), $"seed {seed} {line.time:0.00} {P(a):0.00}");
  }

  // In local mode, another video opens in place of the one that plays: a track picked while another loads, or a ReSync while
  // the first load is slow. The timeline goes on from where the new one is.
  void LineSwap()
  {
    Begin(local: true, play: false);
    var line = Timeline(a, "p1");
    bool again = rnd.Next(2) == 0;
    double first = again ? 16.5 + rnd.NextDouble() * 3 : 3 + rnd.NextDouble() * 3, second = 0;
    a.c.LoadTime = _ => first;
    int k = ready[0];
    Op(a, "first", () => a.k.PlayTrack(a.pl, again ? 1 : 0));
    Go(again ? 15.5 : .5 + rnd.NextDouble() * 2);
    second = first + 1 + rnd.NextDouble() * 6;
    a.c.LoadTime = _ => second;
    Op(a, "second", () => { if (again) a.k.Reload(); else a.k.PlayTrack(a.pl, 1); });
    if (!Until(() => ready[0] > k + 1, 30) || !Until(() => P(a) > .1, 2)) { Not(); return; }
    Add(h + (again ? "resync: " : "picked: ") + "the timeline is off the new video", !line.on || Math.Abs(line.time - P(a)) > .1, $"seed {seed} {line.time:0.00} {P(a):0.00}");
  }

  // Without a video, the smallest change of the delay that can be made on the screen moves the timeline as well, by as
  // much, also in a pause.
  void LineDelay()
  {
    Begin(play: false);
    b.c.LoadTime = _ => 900;
    var line = Timeline(b, "p0");
    Op(a, "p0", () => a.k.PlayTrack(a.pl, 0));
    if (!Until(() => b.k.SyncedState == PS.Playing, 9)) { Not(); return; }
    Go(2 + rnd.NextDouble() * 5);
    bool paused = rnd.Next(2) == 0;
    if (paused) { Op(a, "pause", () => a.k.Pause()); Go(.5); }
    for (int i = rnd.Next(1, 4); i > 0; i--)
    {
      double before = line.time - b.k.SharedVideoTime;
      Op(b, "delay", () => b.k.LocalDelay += rnd.Next(2) == 0 ? .05f : -.05f);
      Go(.04);
      Add(h + (paused ? "paused: " : "") + "off its place", Math.Abs(line.time - b.k.SharedVideoTime) > .03, $"seed {seed} {before:0.000} {line.time - b.k.SharedVideoTime:0.000}");
      Go(rnd.NextDouble());
    }
  }

  // Ready before everyone's start, its video starts later than theirs by less than is put right: the timeline runs from
  // the start on without a jump.
  void LinePrepared()
  {
    Begin(play: false);
    var line = Timeline(b, "p0");
    b.c.LoadTime = _ => 1;
    a.c.LoadTime = _ => 2;
    BaseVRCVideoPlayer.StartF = 2 + rnd.Next(42);
    Op(a, "p0", () => a.k.PlayTrack(a.pl, 0));
    if (!Until(() => line.on, 9)) { Not(); return; }
    int back = 0;
    double was = line.time;
    for (double e = r.w.now + 14; r.w.now < e;)
    {
      r.w.Step();
      if (line.time < was - .3 && !b.vp[vi].asked.Any(x => x > 1)) back++;
      was = line.time;
    }

    Add(h + "the timeline goes back", back > 0, $"seed {seed} {BaseVRCVideoPlayer.StartF} {back}");
  }

  // A timeline that goes along with that track at x.
  PlayableDirector Timeline(Cl x, string track) => Timeline(x, track, out _);

  PlayableDirector Timeline(Cl x, string track, out TimelineSync sync)
  {
    var d = new PlayableDirector { gameObject = new GameObject { name = "timeline" } };
    TimelineSync m = null;
    x.c.In(() =>
    {
      m = new TimelineSync { gameObject = new GameObject { name = "TimelineSync" }, _controller = x.k };
      x.c.owner["TimelineSync"] = 0;
      m.Set("_urls", new[] { "https://v/" + track });
      m.Set("_timelines", new[] { d });
      m.Set("_hideOnStop", new[] { false });
      m.Start();
    });
    sync = m;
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
