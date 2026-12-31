using System;
using System.Collections.Generic;
using System.Linq;
using Yamadev.YamaStream;
using PS = Yamadev.YamaStream.PlayerState;

public partial class Case
{
  // The scenes by the names they are run by.
  public static Dictionary<string, Action<Case>> All() => new()
  {
    ["f12"] = x => x.F12(),
    ["f13"] = x => x.F13(),
    ["f13-error"] = x => x.F13Error(),
    ["f14"] = x => x.F14(),
    ["f15"] = x => x.F15(),
    ["f16"] = x => x.F16(),
    ["f17"] = x => x.F17(),
    ["f18"] = x => x.F18(),
    ["f18-held"] = x => x.F18Held(),
    ["f19"] = x => x.F19(),
    ["f20"] = x => x.F20(),
    ["f21"] = x => x.F21(),
    ["f22"] = x => x.F22(),
    ["f27"] = x => x.F27(),
    ["f29"] = x => x.F29(),
    ["f29-first"] = x => x.F29First(),
    ["f33"] = x => x.F33(),
    ["f34"] = x => x.F34(),
    ["f35"] = x => x.F35(),
    ["order"] = x => x.Order(),
    ["moved"] = x => x.Moved(),
    ["waits"] = x => x.Waits(),
    ["leaves"] = x => x.Leaves(),
    ["first-end"] = x => x.FirstEnd(),
    ["news"] = x => x.News(),
    ["opening"] = x => x.Opening(),
    ["short"] = x => x.Short(),
    ["others"] = x => x.Others(),
    ["long-only"] = x => x.LongOnly(),
    ["early"] = x => x.Early(),
    ["returns"] = x => x.Returns(),
    ["just-ready"] = x => x.JustReady(),
    ["moment"] = x => x.Moment(),
    ["chain"] = x => x.Chain(),
    ["anew"] = x => x.Anew(),
    ["older"] = x => x.Older(),
    ["row"] = x => x.Row(),
    ["paused-over"] = x => x.PausedOver(),
    ["late-open"] = x => x.LateOpen(),
    ["tiny"] = x => x.Tiny(),
    ["local-end"] = x => x.LocalEnd(),
    ["storm"] = x => x.Storm(),
    ["handover"] = x => x.Handover(),
    ["resumed"] = x => x.Resumed(),
    ["lengths"] = x => x.Lengths(),
    ["limit"] = x => x.Limit(),
    ["limit-edge"] = x => x.LimitEdge(),
    ["known"] = x => x.Known(),
    ["s01"] = x => x.S01(),
    ["s02"] = x => x.S02(),
    ["s03"] = x => x.S03(),
    ["s04"] = x => x.S04(),
    ["s05"] = x => x.S05(),
    ["s06"] = x => x.S06(),
    ["s07"] = x => x.S07(),
    ["s08"] = x => x.S08(),
    ["s09"] = x => x.S09(),
    ["s10"] = x => x.S10(),
    ["s12"] = x => x.S12(),
    ["s13"] = x => x.S13(),
    ["s14"] = x => x.S14(),
    ["s15"] = x => x.S15(),
    ["s16"] = x => x.S16(),
    ["s17"] = x => x.S17(),
    ["s18"] = x => x.S18(),
    ["s19"] = x => x.S19(),
    ["s19-held"] = x => x.S19Held(),
    ["s20"] = x => x.S20(),
    ["s21"] = x => x.S21(),
    ["s22"] = x => x.S22(),
    ["s23"] = x => x.S23(),
    ["s24"] = x => x.S24(),
    ["section"] = x => x.Section(),
    ["section-late-end"] = x => x.SectionLateEnd(),
    ["section-paused"] = x => x.SectionPaused(),
    ["section-late-loop"] = x => x.SectionLateLoop(),
    ["section-put"] = x => x.SectionPut(),
    ["section-edge"] = x => x.SectionEdge(),
    ["section-left"] = x => x.SectionLeft(),
    ["section-seeks"] = x => x.SectionSeeks(),
    ["section-taken"] = x => x.SectionTaken(),
    ["section-other"] = x => x.SectionOther(),
    ["section-ahead"] = x => x.SectionAhead(),
    ["section-notice"] = x => x.SectionNotice(),
    ["section-held"] = x => x.SectionHeld(),
    ["section-off"] = x => x.SectionOff(),
    ["section-round"] = x => x.SectionRound(),
    ["section-end"] = x => x.SectionEnd(),
    ["section-slow"] = x => x.SectionSlow(),
    ["section-past"] = x => x.SectionPast(),
    ["section-again"] = x => x.SectionAgain(),
    ["section-near"] = x => x.SectionNear(),
    ["section-own"] = x => x.SectionOwn(),
    ["section-while"] = x => x.SectionWhile(),
    ["section-together"] = x => x.SectionTogether(),
    ["section-pause-off"] = x => x.SectionPauseOff(),
    ["section-loop"] = x => x.SectionLoop(),
    ["section-loop-pause"] = x => x.SectionLoopPause(),
    ["section-loop-told"] = x => x.SectionLoopTold(),
    ["section-told"] = x => x.SectionTold(),
    ["section-stood"] = x => x.SectionStood(),
    ["section-unanswered"] = x => x.SectionUnanswered(),
    ["section-limit"] = x => x.SectionLimit(),
    ["section-picked"] = x => x.SectionPicked(),
    ["section-local"] = x => x.SectionLocal(),
    ["held-then"] = x => x.HeldThen(),
    ["starts"] = x => x.Starts(),
    ["fallback"] = x => x.Fallback(),
    ["moves"] = x => x.Moves(),
    ["picks"] = x => x.Picks(),
  };

  public string Recorded() => r?.Recorded() ?? "";

  // Seeks, pauses, plays and own delays one after the other, from the moment a video is ready:
  // everyone is where the last seek puts them, and plays or stands as the last play or pause says.
  void Moves()
  {
    const float dur = 50;
    Begin(local: rnd.Next(3) == 0, dur: dur, avpro: rnd.Next(3) == 0, fwd: 60);
    VRC.SDK3.Video.Components.Base.BaseVRCVideoPlayer.SeekF = rnd.Next(16);
    double load = 1 + rnd.NextDouble();
    foreach (var x in r.cl)
    {
      x.c.LoadTime = _ => load;
      if (rnd.Next(2) == 0) Delay(x);
    }

    int k = ready[b.c.id];
    if (rnd.Next(2) == 0) Op(b, "resync", () => b.k.Reload());
    else Op(a, "p1", () => a.k.PlayTrack(a.pl, 1));
    if (!Until(() => ready[b.c.id] > k, 9)) { Not(); return; }
    Go(rnd.NextDouble() * .5);
    Cl last = null;
    for (int i = rnd.Next(1, 7); i > 0; i--)
    {
      var x = r.cl[rnd.Next(r.cl.Count)];
      // Two people who choose within the time it takes to reach each other each see their own choice for a while.
      if (last != null && last != x) Go(.5);
      last = x;
      float near = (float)(rnd.Next(3) switch { 0 => rnd.NextDouble() * 2, 1 => 20 + rnd.NextDouble() * 10, _ => dur - rnd.NextDouble() * 3 });
      if (rnd.Next(12) == 0) near = dur;
      switch (rnd.Next(5))
      {
        case 0: Op(x, "pause", () => x.k.Pause()); break;
        case 1: Op(x, "play", () => x.k.Play()); break;
        case 2: if (rnd.Next(2) == 0) Delay(x); break;
        default: Op(x, $"seek {near:0.00}", () => x.k.SetTime(near)); break;
      }

      Go(rnd.Next(3) == 0 ? .02 : rnd.NextDouble() * 1.2);
    }

    var by = r.cl[rnd.Next(r.cl.Count)];
    if (last != by) Go(.5);
    if (r.cl.Any(x => x.k.SyncedState != PS.Playing && x.k.SyncedState != PS.Paused || !x.vp[vi].IsReady)) { Not(); return; }
    float delay = by.k.LocalDelay, to = rnd.Next(3) == 0 ? (float)rnd.NextDouble() * 2 : 5 + (float)rnd.NextDouble() * 30;
    Op(by, $"last seek {to:0.00}", () => by.k.SetTime(to));
    double t0 = r.w.now;
    bool local = by.k.IsLocal, playing = by.k.SyncedState == PS.Playing;
    // A place that comes to be off is put right 5 s after the last move.
    Go(7);
    string g = h + (local ? "local, " : "synced, ") + (playing ? "playing: " : "paused: ");
    double gone = playing ? r.w.now - t0 : 0, shared = local ? to : Math.Clamp(to - delay, 0, dur);
    // Before the beginning by the own delay, the shared time is the beginning, and the one who chose may stay ahead of it.
    double off = !playing ? .05 : !local && to < delay ? 9 : 1;
    foreach (var x in r.cl)
    {
      double want = x == by && !playing ? to : Math.Clamp(shared + gone + (local ? 0 : x.k.LocalDelay), 0, dur);
      Add(g + (x == by ? "the one who chose is elsewhere" : "the other one is elsewhere"), Math.Abs(P(x) - want) > off, $"seed {seed} {P(x):0.00} want {want:0.00}");
      // Slides take their page from it (issue #398).
      if (!playing) Add(g + "the place told is not the video's", Math.Abs(P(x) - x.k.SharedVideoTime) > .05, $"seed {seed} {P(x):0.00} {x.k.SharedVideoTime:0.00}");
      Add(g + "plays or stands otherwise", x.vp[vi].IsPlaying != playing, $"seed {seed} c{x.c.id}");
    }
  }

  // Tracks for either player, one that fails, reloads and stops one after the other: the last pick plays for everyone.
  void Picks()
  {
    Begin(local: rnd.Next(4) == 0, dur: 300, play: false);
    int retries = rnd.Next(3) == 0 ? 0 : 5;
    double load = .5 + rnd.NextDouble() * 2.5;
    foreach (var x in r.cl)
    {
      x.k.Set("_maxErrorRetry", retries);
      x.c.LoadTime = _ => load;
      x.c.Fails = u => u.EndsWith("bad");
    }

    Cl last = null;
    for (int i = rnd.Next(2, 7); i > 0; i--)
    {
      var x = r.cl[rnd.Next(r.cl.Count)];
      if (last != null && last != x) Go(.5);
      last = x;
      string name = rnd.Next(4) == 0 ? "bad" : "X" + i;
      bool on = rnd.Next(2) == 0;
      switch (rnd.Next(6))
      {
        case 0: Op(x, "resync", () => x.k.Reload()); break;
        case 1: Op(x, "stop", () => x.k.Stop()); break;
        default: Op(x, $"{name} on {(on ? "AVPro" : "Unity")}", () => x.k.PlayTrack(T(name, on))); break;
      }

      Go(rnd.Next(3) == 0 ? .02 : rnd.NextDouble() * 8);
    }

    var by = r.cl[rnd.Next(r.cl.Count)];
    if (last != by) Go(.5);
    bool av1 = rnd.Next(2) == 0;
    int to = av1 ? 0 : 1;
    Op(by, "last on " + (av1 ? "AVPro" : "Unity"), () => by.k.PlayTrack(T("last", av1)));
    Go(12);
    foreach (var x in r.cl)
    {
      Add("the last pick does not play", !x.vp[to].IsPlaying || x.vp[to].url != "https://v/last", $"seed {seed} c{x.c.id}");
      Add("the other player plays too", x.vp[1 - to].IsPlaying, $"seed {seed} c{x.c.id}");
    }
  }

  void Delay(Cl x)
  {
    float to = (float)rnd.NextDouble() * 4 - 2;
    Op(x, $"delay {to:0.00}", () => x.k.LocalDelay = to);
  }
}
