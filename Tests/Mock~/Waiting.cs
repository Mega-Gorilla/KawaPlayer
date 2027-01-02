using System;
using System.Linq;
using Yamadev.YamaStream;
using VRC.SDK3.Video.Components.Base;
using PS = Yamadev.YamaStream.PlayerState;

// The earlier track is over and the chosen one is waited for: who is there, what each has open, and what they press
// (the review of 9c34a0c, F32 to F39).
public partial class Case
{
  // Someone leaves the world: the ownership goes to the next one who is there.
  void Leave(Cl x)
  {
    tr.Add($"{r.w.now - 100:0.00} c{x.c.id} LEAVES");
    x.c.gone = true;
    int next = r.w.clients.First(c => !c.gone).id;
    foreach (var o in r.w.serverOwner.Keys.ToList())
    {
      if (r.w.serverOwner[o] != x.c.id) continue;
      r.w.serverOwner[o] = next;
      x.c.owner[o] = next;
      foreach (var c in r.w.clients.Where(c => !c.gone)) { var cc = c; r.w.At(r.w.now + r.w.Latency, () => cc.OwnerIs(o, next)); }
    }
  }

  bool Plays(Cl x, string url) => x.k.IsPlaying && x.vp[vi].url == "https://v/" + url;

  // p0, then p1 while it loads: each one's times to open them, counted from the pick, -1 for never.
  void Two(double first, double second, params (double p0, double p1)[] opens)
  {
    r.w.Dur = u => u.EndsWith("p0") ? first : u.EndsWith("p1") ? second : 200;
    for (int i = 0; i < r.cl.Count; i++) { var o = opens[Math.Min(i, opens.Length - 1)]; r.cl[i].c.LoadTime = u => u.EndsWith("p0") ? o.p0 : u.EndsWith("p1") ? o.p1 : 3; }
    Op(a, "p0", () => a.k.PlayTrack(a.pl, 0));
    Go(5.3);
    Op(a, "p1", () => a.k.PlayTrack(a.pl, 1));
  }

  // The owner reached the end first. The other player seeks while waiting
  // for the selected video. A listener can respond to Play immediately.
  void SeekDuringStart()
  {
    Begin(play: false, avpro: seed % 2 == 0);
    BaseVRCVideoPlayer.StartF = BaseVRCVideoPlayer.SeekF = 0;
    Op(a, "delay", () => a.k.LocalDelay = 1f);
    Two(4, 30, (7, -1));
    Go(12);
    int action = seed / 2 % 6;
    string what = $"seed {seed} action {action}";
    Add(h + "not waiting", !b.k.IsStarting || !b.k.CanControl || b.k.ActiveHandler.AtEnd, what);

    bool played = false, moved = false;
    var sample = r.sample;
    r.sample = (x, ev) =>
    {
      sample(x, ev);
      if (x != b) return;
      if (ev == "Time" && !moved)
      {
        moved = true;
        if (action == 3) b.k.Pause();
      }
      if (ev != "Played" || played) return;
      played = true;
      Add(h + "seek not shared at play", !b.k.HasSharedVideoTime || Math.Abs(b.k.SharedVideoTime - 1.5) > .02, what);
      if (action == 0) b.k.Stop();
      else if (action == 1) b.k.PlayTrack(b.pl, 2);
      else if (action == 2) b.k.SetTime(3f); // A second seek in the same frame is ignored.
      else if (action == 4) b.k.Pause();
      else if (action == 5) b.k.LocalDelay = 1f;
    };
    Op(b, "seek during start", () => b.k.SetTime(1.5f));
    Add(h + "no play callback", !played, what);
    Add(h + "stale seek", r.bad.Any(x => x.Contains("STALE Time") || x.Contains("STARTING-WITH-TIME")), what);
    if (action == 5)
      Add(h + "ignored new delay", !moved || Math.Abs(P(b) - 2.5) > .02, what);
    else if (action >= 3)
      Add(h + "ignored pause during seek", !moved || b.k.SyncedState != PS.Paused || b.k.IsPlaying || Math.Abs(P(b) - 1.5) > .02, what);
    else if (action == 2)
      Add(h + "second seek replaced the first", Math.Abs(P(b) - 1.5) > .02, what);
    else
      Add(h + "seek survived stop or replacement", moved || b.k.HasSharedVideoTime, what);
  }

  // In --stands Unity may rewind if Play follows a seek into the last frame.
  void SeekDuringStartToEnd()
  {
    Begin(play: false, avpro: seed % 2 == 0);
    BaseVRCVideoPlayer.StartF = BaseVRCVideoPlayer.SeekF = 0;
    Op(a, "delay", () => a.k.LocalDelay = 1f);
    bool late = seed / 2 % 2 == 0;
    float target = seed / 4 % 2 == 0 ? 4f : 3.98f;
    Two(4, 30, (7, late ? 60.5 : -1));
    Go(late ? 59.6 : 12);
    string what = $"seed {seed} target {target} late {late}";
    Add(h + "not waiting", !b.k.IsStarting || !b.k.CanControl || b.k.ActiveHandler.AtEnd, what);
    Op(b, "seek to end", () => b.k.SetTime(target));
    if (!late)
    {
      Go(.4);
      Add(h + "earlier video restarted", !b.k.IsStarting || P(b) < 3.97 || b.k.IsPlaying, what);
      return;
    }
    Go(1.4);
    Add(h + "late answer took over", b.k.SyncedState != PS.Idle || ends[1] != 1, what);
    Go(3.5);
    Add(h + "did not advance once", Cur() != "p2" || ends[1] != 1, what);
  }

  // One unanswered load alone never starts the overlap timeout.
  void SingleLoad()
  {
    Begin(play: false, avpro: seed % 2 == 0);
    a.c.LoadTime = _ => 62;
    Op(a, "p0", () => a.k.PlayTrack(a.pl, 0));
    Go(61);
    Add(h + "single load timed out", Cur() != "p0" || b.k.IsPlaying || ends[0] != 0, $"seed {seed}");
    Go(3);
    Add(h + "single load did not play", r.cl.Any(x => !Plays(x, "p0") || x.vp[vi].urlsAsked != 1), $"seed {seed}");
  }

  // The earlier one reaches the end again while a move is due. Vary the answer,
  // early events, a dropped frame and the order of Ready and the end check (F44).
  void F44()
  {
    double load = new[] { -1.0, 59.96, 60.0, 60.02 }[seed % 4];
    bool gap = (seed & 8) != 0, delayedFirst = (seed & 16) != 0;
    Begin(play: false, avpro: false);
    BaseVRCVideoPlayer.StartF = BaseVRCVideoPlayer.SeekF = 0;
    Two(4, 30, (7, load));
    double began = a.c.lastLoad;
    foreach (var x in r.cl) x.c.Early = (seed & 4) == 0 ? 0 : .005;
    Go(30);
    Add("cannot pause", !Press(a, true), $"seed {seed}");
    Go(began + 31 - r.w.now);
    Op(a, "seek", () => a.k.SetTime(3.965f));
    Go(began + 59.94 - r.w.now);
    Add("cannot resume", !Press(a, false), $"seed {seed}");
    Until(() => Plays(a, "p1"), began + 59.98 - r.w.now);
    if (!Plays(a, "p1")) r.w.Step(delayedFirst, gap ? .04 : .02);

    // The first frame after 60 s is too late, even for a Ready due on a missed frame.
    bool chosen = load == 59.96 || load == 60 && !gap;
    Until(() => Cur() != "p1" || Plays(a, "p1"), 1);
    double at = r.w.now - began;
    string what = $"seed {seed} at {at:0.00}";
    Add("wrong decision frame", Math.Abs(at - (chosen ? load : 60.02)) > .001, what);
    Go(5);
    string expected = chosen ? "p1" : "p2";
    Add("wrong track", Cur() != expected || r.cl.Any(x => !Plays(x, expected)),
      $"{what} {Cur()} {a.vp[vi].url} {b.vp[vi].url}");
    if (chosen) Add("not from the beginning", r.cl.Any(x => Math.Abs(P(x) - 5) > .5),
      $"{what} {P(a):0.00} {P(b):0.00}");
    Add("wrong end count", ends[0] != (chosen ? 0 : 1), $"{what} {ends[0]}");
  }

  // A is over. B can still be opening at the deadline, or first become ready
  // while paused. Count from the actual load, including the time spent opening.
  void HeldAnswer()
  {
    double ready = new[] { -1.0, 59.96, 60.0, 60.02, 60.48 }[seed / 8 % 5];
    int action = seed / 40 % 11;
    // Keep playing (shared or local), then pause with no seek, seek to the
    // end, or seek back. Resume as the owner, locally or as the other person.
    bool pause = action >= 2, back = action >= 8;
    int who = pause ? (action - 2) % 3 : action;
    bool local = who == 1, checkFirst = (seed & 2) != 0;
    Begin(local: local, play: false, avpro: seed % 2 == 0);
    BaseVRCVideoPlayer.StartF = BaseVRCVideoPlayer.SeekF = 0;
    double opening = (seed & 4) != 0 ? .6 : 0;
    BaseVRCVideoPlayer.OpenT = opening;
    Two(4, 30, (7, ready < 0 ? -1 : ready - opening - .001));
    double began = a.c.lastLoad;
    var person = who == 2 ? b : a;
    int id = person.c.id;
    string what = $"seed {seed} ready {ready} opening {opening}";
    Go(30);
    if (pause) Add("cannot pause", !Press(a, true), what);
    if (action >= 5)
    {
      Go(1);
      Op(a, "seek", () => a.k.SetTime(back ? 1f : 4f));
    }
    Go(began + 59.94 - r.w.now);
    for (int j = 0; j < 4; j++) r.w.Step(checkFirst);
    if (pause)
    {
      Go(2);
      Add("advanced while paused", Cur() != "p1" || ends.Any(n => n != 0) || r.cl.Any(x => x.k.IsPlaying), what);
      Add("cannot resume", !Press(person, false), what);
    }
    bool chosen = ready > 0 && (ready <= 60 || back);
    Add("wrong end count at decision", ends[id] != (chosen || back ? 0 : 1), what);
    if (back && ready < 0)
    {
      Go(1);
      Add("lost the move back", !Plays(person, "p0") || Math.Abs(P(person) - 2) > .25, what);
    }
    Go(9);
    string expected = chosen ? "p1" : "p2";
    Add("wrong track", Cur() != expected || r.cl.Any(x => !Plays(x, expected)), what);
    Add("wrong end count", ends[id] != (chosen ? 0 : 1), what);
  }

  // A move back is on its way as b's video ends. Its show must stand with it (F45).
  void F45()
  {
    Begin(dur: 10, avpro: seed % 2 == 0, play: false);
    BaseVRCVideoPlayer.StartF = BaseVRCVideoPlayer.SeekF = 0;
    var show = Timeline(b, "p0");
    Op(a, "p0", () => a.k.PlayTrack(a.pl, 0));
    Go(6.2);
    Op(a, "seek", () => a.k.SetTime(8.35f));
    b.c.LoadTime = _ => 1.4;
    int k = ready[1];
    Op(b, "resync", () => b.k.Reload());
    if (!Until(() => ready[1] > k, 4)) { Add(h + "no Ready", true, $"seed {seed}"); return; }
    Op(a, "back", () => a.k.SetTime(2f));
    Add(h + "end not held", !Until(() => b.k.IsEndHeld, .8), $"seed {seed}");
    Go(.18);
    Add(h + "show ran past the end", show.on || Math.Abs(show.time - 10) > .02, $"seed {seed} {show.time:0.00}");
    Go(1.6);
    Add(h + "show did not follow the move", !show.on || !Plays(b, "p0") || Math.Abs(P(b) - show.time) > .1,
      $"seed {seed} {P(b):0.00} {show.time:0.00}");
  }

  // The one whose choice it was leaves while the earlier one plays, or once it is over.
  void Leaves()
  {
    Begin(people: 3, play: false);
    double load = 22 + rnd.NextDouble() * 8, len = rnd.Next(2) == 0 ? 8 : 200;
    int way = rnd.Next(4);
    var t = r.cl.Select(x => Timeline(x, "p1")).ToArray();
    bool order = rnd.Next(2) == 0;
    Two(8, len, (7, load), (7, order ? load : load + 3), (7, order ? load + 3 : load));
    double began = r.w.now;
    if (!Until(() => r.cl.All(x => x.k.IsPlaying), 5)) { Not(); return; }
    if (rnd.Next(3) == 0) Until(() => a.vp[vi].ends > 0, 12); else Go(.5 + rnd.NextDouble() * 6);
    Leave(a);
    var c = r.cl[1];
    string g = h + (way == 0 ? "left alone: " : way == 1 ? "a setting: " : way == 2 ? "another takes over: " : "paused and played: ");
    if (!Until(() => c.vp[vi].ends > 0 && b.vp[vi].ends > 0, 12)) { Not(); return; }
    Go(1);
    double[] was = t.Select(d => d.time).ToArray();
    Go(2);
    for (int i = 1; i < 3; i++) Add(g + "the show goes on with no video", t[i].on || Math.Abs(t[i].time - was[i]) > .1, $"seed {seed} c{i} {was[i]:0.0} {t[i].time:0.0}");
    var by = r.cl[1 + rnd.Next(2)];
    foreach (var x in r.cl) { double left = began + load + 2 - r.w.now; if (way > 0) x.c.LoadTime = u => u.EndsWith("p1") ? left : 3; }
    if (way == 1) Op(by, "resolution", () => by.k.MaxResolution = 720);
    if (way == 2) Op(by, "add", () => by.q.AddTrack(T("add")));
    if (way == 3) { Press(by, true); Go(1); Press(by, false); }
    if (!Until(() => Plays(by, "p1") || Cur() != "p1", began + load + 14 - r.w.now)) { Add(g + "does not play", true, $"seed {seed} {Cur()}"); return; }
    Add(g + "does not play from its beginning", Cur() != "p1" || P(by) > 3, $"seed {seed} {Cur()} {P(by):0.0}");
    Go(len < 10 ? 4.5 : 6);
    foreach (var x in r.cl.Skip(1)) Add(g + "gone or apart later", Cur() != "p1" || x.vp[vi].url == "https://v/p1" && Math.Abs(P(x) - P(by)) > 1.2, $"seed {seed} c{x.c.id} {Cur()} {P(x):0.0} {P(by):0.0}");
  }

  // b has both open, the chosen one last, and at the end by the time of the earlier one, which a still plays; then b
  // takes over (F33).
  void FirstEnd()
  {
    Begin(play: false);
    bool early = rnd.Next(3) == 0;
    Two(12, 4, (7, 40), (6, 4 + rnd.NextDouble() * 2));
    if (!Until(() => b.vp[vi].url == "https://v/p1" && b.vp[vi].ends > 0, 16)) { Not(); return; }
    if (early) Go(rnd.NextDouble()); else { if (!Until(() => a.vp[vi].ends > 0, 16)) { Not(); return; } Go(.3 + rnd.NextDouble() * 4); }
    if (Cur() != "p1") { Not(); return; }
    string g = h + (early ? "while the earlier one plays: " : "once it is over: ");
    Op(b, "add", () => b.q.AddTrack(T("add")));
    Add(g + "does not play from its beginning", !Until(() => Plays(b, "p1") && P(b) < 1, 12), $"seed {seed} {Cur()} {P(b):0.0}");
    double at = r.w.now;
    Until(() => Cur() != "p1", 10);
    Add(g + "over before its end", r.w.now - at < 3.5, $"seed {seed} {r.w.now - at:0.0}");
  }

  // The chosen one opens for the others as the earlier one is over, or is over for one who is ahead of the others, and
  // that one takes over before the news of the end gets there. The owner before may be a little ahead of the shared time.
  void News()
  {
    Begin(people: 3, play: false);
    bool ahead = rnd.Next(3) == 0;
    double own = ahead || rnd.Next(2) == 0 ? 0 : rnd.NextDouble() * .9, len = ahead ? 8 : new[] { 5.0, 8.6, 12, 90 }[rnd.Next(4)], w = ahead ? 9 : 9.6 - own + rnd.NextDouble() * .35;
    if (ahead) Op(b, "delay 2", () => b.k.LocalDelay = 2f);
    if (own > 0) Op(a, $"delay {own:0.00}", () => a.k.LocalDelay = (float)own);
    Two(ahead ? 12 : 8, len, (7, 40), (7, w), (7, w));
    bool there = ahead ? Until(() => b.vp[vi].url == "https://v/p1" && b.vp[vi].ends > 0, 20) && a.k.IsPlaying
      : Until(() => b.vp[vi].url == "https://v/p1" && b.k.ActiveHandler.IsReady && !b.k.IsLoading, 20) && a.vp[vi].ends > 0;
    if (!there || b.k.SyncedState != PS.Playing) { Not(); return; }
    Op(b, "add", () => b.q.AddTrack(T("add")));
    double from = r.w.now;
    bool midway = false;
    Until(() => { midway |= r.w.now - from > .2 && P(b) > r.w.now - from + (ahead ? 3.5 : 1.5); return Cur() != "p1"; }, 6);
    Add(h + (ahead ? "ahead: " : own > 0 ? "after one ahead: " : "") + "begins midway, or is over at once", midway || Cur() != "p1" && r.w.now - from < len - (ahead ? 2.5 : 1), $"seed {seed} {len} {r.w.now - from:0.0} {P(b):0.0}");
  }

  // Someone presses play, or pause, while the chosen one is opening: the earlier one is gone, and nothing is ready.
  void Opening()
  {
    Begin(play: false);
    double load = 14 + rnd.NextDouble() * 6, open = BaseVRCVideoPlayer.OpenT = .1 + rnd.NextDouble() * .7;
    Two(30, 60, (7, load), (7, load + rnd.Next(3) - 1));
    var by = rnd.Next(2) == 0 ? a : b;
    if (!Until(() => r.cl.All(x => x.k.IsPlaying), 9)) { Not(); return; }
    int way = rnd.Next(4);
    string g = h + new[] { "paused, then played: ", "paused: ", "paused and played: ", "taken over: " }[way];
    Go(1 + rnd.NextDouble() * 2);
    if (way == 0) Press(by, true);
    if (!Until(() => by.vp[vi].url == "https://v/p1" && !by.vp[vi].IsReady, 14)) { Not(); return; }
    Go(rnd.NextDouble() * (open - .06));
    if (way == 0) Op(by, "play", () => by.k.Play());
    if (way is 1 or 2) Op(by, "pause", () => by.k.Pause());
    if (way == 2) Op(by, "play", () => by.k.Play());
    if (way == 3) Op(by, "add", () => by.q.AddTrack(T("add")));
    if (way == 1) { Go(3); Op(by, "play", () => by.k.Play()); }
    double from = r.w.now;
    Go(3.5);
    foreach (var x in r.cl)
    {
      Add(g + "does not play", !Plays(x, "p1"), $"seed {seed} c{x.c.id} {x.k.SyncedState}");
      Add(g + "does not play from its beginning", P(x) > r.w.now - from + 1.2, $"seed {seed} c{x.c.id} {P(x):0.0}");
    }
  }

  // Both loads are answered for both, close together, and b takes over around then, in one way or another: the chosen one
  // plays through, and is not played again once both saw it to its end.
  void Handover()
  {
    Begin(play: false);
    double lenB = new[] { 5.0, 8, 30 }[rnd.Next(3)], lenA = new[] { 5.0, 8, 18, 60 }[rnd.Next(4)], late = rnd.Next(4) == 0 ? 25 : 0, late2 = late == 0 && rnd.Next(4) == 0 ? 12 : 0;
    if (Math.Abs(lenA - lenB) < .6) lenA += 1.5;
    float delay = new[] { 0f, 0, 0, .5f, -.5f }[rnd.Next(5)];
    if (delay != 0) Op(b, $"delay {delay}", () => b.k.LocalDelay = delay);
    bool section = lenA > 15 && rnd.Next(4) == 0;
    Two(lenA, lenB, (6.4 + rnd.NextDouble() + late, 1.5 + rnd.NextDouble() * 9), (6.4 + rnd.NextDouble() + late2, 1.5 + rnd.NextDouble() * 9));
    double began = r.w.now;
    if (section && Until(() => Plays(a, "p0") && !a.k.IsStarting, 3)) Op(a, "section", () => a.k.Repeat = RepeatUtils.GetPackedData(RepeatUtils.NewRepeatStatus(true, 4, 9)));
    var seen = new double[2];
    void On(double s, bool stop)
    {
      double e = r.w.now + s;
      while (r.w.now < e && !(stop && Cur() != "p1"))
      {
        double t = r.w.now;
        r.w.Step();
        foreach (var x in r.cl) if (!x.c.gone && x.vp[vi].url == "https://v/p1" && x.vp[vi].IsPlaying) seen[x.c.id] += r.w.now - t;
      }
    }
    // The place may go to and fro before that.
    int first = rnd.Next(3);
    bool only = false;
    // Both watch the chosen one, at one place.
    bool Same() => r.cl.All(x => Plays(x, "p1") && P(x) > 2) && a.k.SyncedState == PS.Playing && b.k.SyncedState == PS.Playing && Math.Abs(P(a) - P(b)) < 1;
    if (first == 1)
    {
      On(.5 + rnd.NextDouble() * 6, false);
      foreach (var x in new[] { b, a })
      {
        // Long enough for x to have heard of it.
        bool watched = Same() && rnd.Next(2) == 0;
        if (watched) { On(.4, false); watched = Same(); }
        double was = P(x);
        // Over for one of them, and the other takes it before it hears of that (issue #412).
        if (r.cl.Any(y => y.k.SyncedState == PS.Idle)) { Not(); return; }
        // Only the chosen one opened for the new owner, and the other has the earlier one: it is placed by that one's
        // time, and is not begun again later (the decision of 2026-12-27 in issue #391).
        only |= x.vp[vi].url != "https://v/p0" && !x.k.ActiveHandler.TookPlace;
        Op(x, "own", () => x.k.TakeOwnership());
        On(.4, false);
        if (watched) Add(h + "to and fro: back to the beginning though both watched it", Cur() == "p1" && P(x) < was - 1, $"seed {seed} {was:0.0} {P(x):0.0}");
        if (x == b) On(rnd.NextDouble() * 8, false);
        else if (x.k.SyncedState == PS.Idle || Cur() != "p1") { Not(); return; }
      }
    }
    // Around the moment one of the videos opens or ends for b, or at any time.
    int about = rnd.Next(4);
    double limit = began + 40;
    while (r.w.now < limit && !(about == 0 ? b.vp[vi].url == "https://v/p1" && b.k.ActiveHandler.IsReady : about == 1 ? a.vp[vi].url == "https://v/p1" && a.k.ActiveHandler.IsReady : about == 2 ? b.vp[vi].url == "https://v/p1" && b.vp[vi].ends > 0 : r.w.now > began + 3 + rnd.NextDouble() * 20)) On(.02, false);
    // a may pause and play right before it.
    if (first == 0 && Press(a, true)) { On(rnd.NextDouble() * 2, false); Press(a, false); On(.1 + rnd.NextDouble() * .2, false); }
    On(rnd.NextDouble() * (rnd.Next(2) == 0 ? .1 : 2), false);
    // The earlier one opened last here, or has yet to: it is taken for the chosen one, or waited for.
    if (Cur() != "p1" || b.vp[vi].url != "https://v/p1" || b.k.IsLoading || !b.k.ActiveHandler.IsReady || b.k.ActiveHandler.GivesWayUntil > 0 || a.k.SyncedState == PS.Paused || b.k.SyncedState == PS.Paused || Owns(b)) { Not(); return; }
    double whole = lenB - 1.6 - Math.Abs(delay);
    // The earlier one opened last for a: it is the one that plays then.
    bool other = a.vp[vi].url != "https://v/p1", all = !other && seen.All(s => s > lenB - .3 - Math.Abs(delay)) && r.cl.All(x => P(x) > lenB - .6);
    // Over for a, before it played for b.
    bool done = !other && seen[0] > lenB - .3 && P(a) > lenB - .6 && a.k.IsStarting && b.k.IsStarting && !b.k.ActiveHandler.HasStarted;
    int way = rnd.Next(6);
    string g = h + new[] { "add: ", "own: ", "leave: ", "pause: ", "play: ", "speed: " }[way];
    double before = seen.Max(), at = P(b);
    bool same = !other && at > 2 && a.k.IsPlaying && b.k.IsPlaying && Math.Abs(P(a) - at - (delay < 0 ? -delay : 0)) < 1 && b.k.SyncedState == PS.Playing;
    seen[1] = 0;
    if (way == 0) Op(b, "add", () => b.q.AddTrack(T("add")));
    if (way == 1) Op(b, "own", () => b.k.TakeOwnership());
    if (way == 2) Leave(a);
    if (way == 3) { if (!Press(b, true)) { Not(); return; } On(.3 + rnd.NextDouble() * 2, false); Press(b, false); }
    if (way == 4) Op(b, "play", () => b.k.Play());
    // On AVPro it reloads the video, and may miss a short one.
    if (way == 5 && vi == 0) { Not(); return; }
    if (way == 5) Op(b, "speed", () => b.k.Speed = 1.25f);
    if (same && way != 3) Add(g + "back to the beginning though both watched it", P(b) < at - 1, $"seed {seed} {at:0.0} {P(b):0.0}");
    if (way == 2) for (int i = 0; i < 25 && !Owns(b); i++) On(.02, false);
    // It did nothing: b may not operate yet, or it plays.
    if (!Owns(b)) { Not(); return; }
    On(lenB + 8 + late, true);
    if (way == 5) whole = whole / 1.25 - .5;
    double from = b.vp[vi].url == "https://v/p1" ? seen[1] : whole;
    if (done && way != 2 && way != 3 && way != 4) Add(g + "plays again for the one who saw it, not started for b", seen[0] > before + 1.5, $"seed {seed} {before:0.0} {seen[0]:0.0}");
    if (all) Add(g + "plays again though all saw it", seen[1] > 1.5, $"seed {seed} {seen[1]:0.0}");
    else if (!only) Add(g + "passed over or cut", Cur() != "p1" && before + from < whole, $"seed {seed} {before:0.0}+{from:0.0} of {lenB}");
    Add(g + "no end in sight", Cur() == "p1" && !b.k.IsPlaying, $"seed {seed} {b.k.SyncedState}");
    if (section) Add(g + "the section of the earlier one stays", Cur() == "p1" && RepeatUtils.IsOn(b.k.Repeat), $"seed {seed}");
  }

  // The chosen one opened for b in a pause, at the earlier one's place, and b takes over as a has just played on: before or
  // after it starts there, and while it is still being moved.
  void Resumed()
  {
    Begin(play: false);
    BaseVRCVideoPlayer.StartF = rnd.Next(7);
    BaseVRCVideoPlayer.SeekF = rnd.Next(12);
    double len = rnd.Next(2) == 0 ? 5 : 45;
    Two(30, len, (7, 12 + rnd.NextDouble() * 8), (7, 6.5 + rnd.NextDouble()));
    if (!Until(() => Plays(a, "p0") && Plays(b, "p0") && !a.k.IsStarting, 10)) { Not(); return; }
    Go(.2 + rnd.NextDouble() * 4);
    if (!Press(a, true) || !Until(() => b.vp[vi].url == "https://v/p1" && b.k.ActiveHandler.IsReady, 10)) { Not(); return; }
    Go(rnd.NextDouble() * 1.5);
    if (a.vp[vi].url != "https://v/p0" || !Press(a, false)) { Not(); return; }
    Go(.1 + rnd.NextDouble() * .4);
    if (a.vp[vi].url != "https://v/p0") { Not(); return; }
    if (rnd.Next(2) == 0) Op(b, "add", () => b.q.AddTrack(T("add"))); else Op(b, "own", () => b.k.TakeOwnership());
    // Placed a moment ago, it waits up to a second before it is moved once more.
    Go(.1);
    Add(h + "does not begin", !Until(() => !b.k.IsStarting, 1.1), $"seed {seed} {Cur()}");
    double from = r.w.now;
    Go(1);
    Add(h + "begins midway", Cur() != "p1" || P(b) > r.w.now - from + .3, $"seed {seed} {Cur()} {P(b):0.0}");
    Until(() => Cur() != "p1", 7);
    if (len < 6) Add(h + "over too soon", r.w.now - from < len - .3, $"seed {seed} {r.w.now - from:0.0}");
  }

  // One load each, of a video that b's player says is longer: whoever becomes the owner, it goes on, and so does its section.
  void Lengths()
  {
    Begin(play: false);
    double more = .5 + rnd.NextDouble() * 2;
    a.c.LoadTime = u => 3;
    b.c.LoadTime = u => 5;
    r.w.Dur = u => u.EndsWith("p0") ? 30 : 200;
    Op(a, "p0", () => a.k.PlayTrack(a.pl, 0));
    if (!Until(() => Plays(a, "p0"), 10)) { Not(); return; }
    r.w.Dur = u => u.EndsWith("p0") ? 30 + more : 200;
    if (!Until(() => Plays(b, "p0"), 10) || Math.Abs(b.k.Duration - a.k.Duration - more) > .1) { Not(); return; }
    Go(1);
    Op(a, "section", () => a.k.Repeat = RepeatUtils.GetPackedData(RepeatUtils.NewRepeatStatus(true, 2, 12)));
    Go(.5 + rnd.NextDouble() * 3);
    double was = P(b);
    if (rnd.Next(2) == 0) Op(b, "add", () => b.q.AddTrack(T("add"))); else Op(b, "own", () => b.k.TakeOwnership());
    Go(.5);
    Add(h + "the section is gone", !RepeatUtils.IsOn(a.k.Repeat) || !RepeatUtils.IsOn(b.k.Repeat), $"seed {seed} {more:0.0}");
    Add(h + "does not go on", !b.k.IsPlaying || Math.Abs(P(b) - was - .5) > .3 && P(b) > 2.6, $"seed {seed} {was:0.0} {P(b):0.0}");
  }

  // b stands short of the end of the earlier one, two seconds behind, and takes over in one way or another.
  void Short()
  {
    int way = rnd.Next(4);
    double load = way == 0 ? 59.965 + rnd.NextDouble() * .014 : way == 1 ? -1 : 25 + rnd.NextDouble() * 10, len = rnd.Next(2) == 0 ? 8 : 200;
    Begin(play: false);
    Op(b, "delay -2", () => b.k.LocalDelay = -2f);
    Two(8, len, (7, load), (7, load));
    double began = r.w.now;
    if (!Until(() => a.vp[vi].ends > 0, 14)) { Not(); return; }
    Go(.5 + rnd.NextDouble() * 3);
    string g = h + (way == 0 ? "at the limit: " : way == 1 ? "played on after it: " : way == 2 ? "its button: " : "takes over: ");
    if (way == 0)
    {
      foreach (var x in r.cl) x.c.Early = rnd.NextDouble() * .045;
      double left = began + load - r.w.now;
      b.c.LoadTime = u => u.EndsWith("p1") ? rnd.Next(2) == 0 ? left : 6 : 3;
      Op(b, "add", () => b.q.AddTrack(T("add")));
      Until(() => Plays(b, "p1") || Cur() != "p1", began + 62 - r.w.now);
      Add(g + "does not play", !Plays(b, "p1"), $"seed {seed} {Cur()} {r.w.now - began:0.00}");
      return;
    }
    if (way == 3) { double left = began + load - r.w.now; b.c.LoadTime = u => u.EndsWith("p1") ? left : 3; Op(b, "add", () => b.q.AddTrack(T("add"))); }
    else
    {
      bool pressed = Press(b, true);
      Add(g + "takes no pause", !pressed, $"seed {seed}");
      Go(way == 1 ? began + 62 - r.w.now : 1);
      foreach (var x in r.cl) Add(g + "offers no play in the pause", button[x.c.id] != (false, true), $"seed {seed} c{x.c.id}");
      int plays = starts[0] + starts[1];
      Add(g + "takes no play", !Press(b, false), $"seed {seed}");
      Go(1);
      if (way == 2) Add(g + "the button still offers play", button[1].can && !button[1].pause, $"seed {seed}");
      if (way == 1)
      {
        bool again = false;
        Until(() => { again |= r.cl.Any(x => Plays(x, "p0")); return false; }, 12);
        Add(g + "the earlier one plays once more", again, $"seed {seed}");
        Add(g + "does not go on to the next one", Cur() == "p1", $"seed {seed} {Cur()}");
        return;
      }
    }
    Until(() => Plays(b, "p1") || Cur() != "p1", began + load + 8 - r.w.now);
    Add(g + "does not play from its beginning", !Plays(b, "p1") || P(b) > 2.5, $"seed {seed} {Cur()} {P(b):0.0}");
  }

  // b and another see the chosen one, a the earlier one; b takes over, a's is over, and b ReSyncs: nobody who watches
  // stands still or goes back.
  void Others()
  {
    Begin(people: 3, play: false);
    bool sync = rnd.Next(4) > 0;
    Two(8, 90, (7, rnd.Next(2) == 0 ? -1 : 45), (-1, 2.5), (-1, 2.5));
    var c = r.cl[1];
    if (!Until(() => a.k.IsPlaying && Plays(b, "p1") && Plays(c, "p1"), 12)) { Not(); return; }
    Go(rnd.NextDouble() * 3);
    if (a.vp[vi].ends > 0) { Not(); return; }
    Op(b, "add", () => b.q.AddTrack(T("add")));
    if (!Until(() => a.vp[vi].ends > 0, 10)) { Not(); return; }
    Go(.6);
    double at = P(c), from = r.w.now, stood = 0;
    if (sync) Op(b, "resync", () => b.k.Reload());
    while (r.w.now < from + 12) { double t = r.w.now; r.w.Step(); if (!c.k.IsPlaying) stood += r.w.now - t; }
    string g = h + (sync ? "ReSync: " : "left alone: ");
    Add(g + "stood still or went back", stood > .7 || P(c) < at + 10, $"seed {seed} {stood:0.0} {at:0.0} {P(c):0.0}");
  }

  // The chosen one is open for the others alone, and the owner's earlier one is over: whoever takes over plays it, and
  // it is not cut at the minute (F36).
  void LongOnly()
  {
    Begin(play: false);
    double load = 20 + rnd.NextDouble() * 10;
    Two(8, 90, (7, load), (-1, 2.5));
    double began = r.w.now;
    b.c.LoadTime = u => u.EndsWith("p1") ? 2.5 : -1;
    if (!Until(() => a.vp[vi].ends > 0, 14) || !Plays(b, "p1") && P(b) < 1) { Not(); return; }
    Go(.5 + rnd.NextDouble() * 3);
    if (rnd.Next(3) > 0) Op(b, "add", () => b.q.AddTrack(T("add"))); else Op(b, "own", () => b.k.TakeOwnership());
    Add(h + "does not play within 10 s", !Until(() => Plays(b, "p1"), 10), $"seed {seed} {Cur()}");
    Go(began + 66 - r.w.now);
    Add(h + "cut at the minute", !Plays(b, "p1") || !Plays(a, "p1") || Math.Abs(P(a) - P(b)) > 1.2, $"seed {seed} {Cur()} {P(a):0.0} {P(b):0.0}");
  }

  // b's screen tells whose time is shared, though its own loads did not overlap, it loaded anew, or the one before was a
  // live stream: once b takes over, the chosen one begins for everyone (F33).
  void Early()
  {
    int way = rnd.Next(5);
    bool live = way == 4;
    string g = h + new[] { "open before the pick: ", "loading as it takes over: ", "loaded anew after the swap: ", "loaded anew before the swap: ", "after a live stream: " }[way];
    Begin(play: false);
    double len = live ? 40 : rnd.Next(2) == 0 ? 6 : 90, wait = way == 1 ? 9 + rnd.NextDouble() * 6 : 6 + rnd.NextDouble() * 4;
    Two(live ? double.PositiveInfinity : 32, len, (7, 45), (way < 2 ? 3 : 6.5, way == 3 ? 14 : wait));
    if (way == 1 || way == 3)
    {
      if (!Until(() => a.k.IsPlaying && b.vp[vi].url == (way == 1 ? "https://v/p1" : "https://v/p0") && b.k.IsLoading == (way == 1) || way == 1 && a.k.IsPlaying && b.k.IsLoading, 8)) { Not(); return; }
      Go(rnd.NextDouble() * 2);
    }
    if (way == 3) Op(b, "resync", () => b.k.Reload());
    if (way != 1)
    {
      if (!Until(() => b.vp[vi].url == "https://v/p1" && !b.k.IsLoading && b.k.ActiveHandler.IsReady, 20)) { Not(); return; }
      Go(rnd.NextDouble() * 4);
    }
    if (way == 2)
    {
      b.c.LoadTime = _ => 1.5;
      int k = ready[1];
      Op(b, "resync", () => b.k.Reload());
      if (!Until(() => ready[1] > k, 8)) { Not(); return; }
      Go(rnd.NextDouble() * 2);
    }
    if (a.vp[vi].url != "https://v/p0" || !a.k.IsPlaying) { Not(); return; }
    bool was = b.k.IsLoading;
    if (way == 1 && !was) { Not(); return; }
    if (rnd.Next(2) == 0) Op(b, "add", () => b.q.AddTrack(T("add"))); else Op(b, "own", () => b.k.TakeOwnership());
    Add(g + "does not play from its beginning", !Until(() => Plays(b, "p1") && P(b) < 1, 14), $"seed {seed} {Cur()} {P(b):0.0}");
    double at = r.w.now;
    Until(() => Cur() != "p1", 8);
    Add(g + "over before its end", r.w.now - at < Math.Min(len, 8) - 1, $"seed {seed} {len} {r.w.now - at:0.0}");
    Add(g + "still taken for a live stream", live && Cur() == "p1" && b.k.HasSharedLiveTime, $"seed {seed}");
  }

  // The owner's place goes to one who has the chosen one open alone, or was theirs from the start, and then to one who
  // still watches the earlier one: once that is over there, everyone waits for the chosen one, and so does the show (F35).
  void Returns()
  {
    int way = rnd.Next(4);
    // After: the place changes hands once the earlier one is over here, as the news of someone who left comes late.
    bool two = rnd.Next(3) == 0, alone = two || rnd.Next(2) == 0, after = rnd.Next(2) == 0;
    Begin(people: two ? 2 : 3, play: false);
    string g = h + new[] { "leaves again: ", "taken back: ", "theirs from the start, leaves: ", "theirs from the start, taken: " }[way] + (after ? "after its end: " : "") + (two ? "two people: " : alone ? "" : "another has it as well: ");
    double load = 24 + rnd.NextDouble() * 8, len = rnd.Next(3) == 0 ? 40 : 90, never = rnd.Next(2) == 0 ? -1 : 40;
    var t = r.cl.Select(x => Timeline(x, "p1")).ToArray();
    (double, double) early = (7, load), chosen = (never, 2.5);
    var (mine, theirs) = way < 2 ? (early, chosen) : (chosen, early);
    if (two) Two(8, len, mine, theirs);
    else Two(8, len, mine, alone ? early : chosen, theirs);
    double began = r.w.now;
    Cl to = way < 2 ? b : a, last = way < 2 ? a : b;
    if (!Until(() => Plays(to, "p1") && Plays(last, "p0"), 12)) { Not(); return; }
    Go(rnd.NextDouble() * 2);
    if (way < 2) { Op(b, "add", () => b.q.AddTrack(T("add"))); Go(.3 + rnd.NextDouble() * 2); }
    if (last.vp[vi].ends > 0) { Not(); return; }
    if (after)
    {
      if (!Until(() => last.vp[vi].ends > 0, 12)) { Not(); return; }
      Go(rnd.NextDouble() * 3);
      if (Cur() != "p1" || Plays(last, "p1")) { Not(); return; }
    }
    if (way % 2 == 0) { Leave(to); if (way == 0) { r.w.serverOwner.Keys.ToList().ForEach(o => { r.w.serverOwner[o] = last.c.id; }); foreach (var x in r.cl.Where(x => !x.c.gone)) { var cc = x.c; foreach (var o in r.w.serverOwner.Keys.ToList()) { var oo = o; r.w.At(r.w.now + r.w.Latency, () => cc.OwnerIs(oo, last.c.id)); } } } else if (Owner() != last) Go(.2); }
    else Op(last, "add", () => last.q.AddTrack(T("add2")));
    Go(.3);
    if (!Owns(last)) Op(last, "own", () => last.k.TakeOwnership());
    if (!Until(() => last.vp[vi].ends > 0, 12)) { Not(); return; }
    Go(1);
    double was = t[last.c.id].time;
    Go(2);
    Add(g + "the show goes on with no video", t[last.c.id].on || Math.Abs(t[last.c.id].time - was) > .1, $"seed {seed} {was:0.0} {t[last.c.id].time:0.0}");
    Add(g + "the chosen one is over", Cur() != "p1", $"seed {seed} {Cur()}");
    if (!Until(() => Plays(last, "p1") || Cur() != "p1", began + load + 8 - r.w.now)) { Add(g + "does not play", true, $"seed {seed} {Cur()}"); return; }
    Add(g + "does not play from its beginning", Cur() != "p1" || P(last) > 2.5, $"seed {seed} {Cur()} {P(last):0.0}");
    Go(5);
    foreach (var x in r.cl.Where(x => !x.c.gone && Plays(x, "p1"))) Add(g + "apart later", Math.Abs(P(x) - P(last)) > 1.2, $"seed {seed} c{x.c.id} {P(x):0.0} {P(last):0.0}");
  }

  // b takes over just as the chosen one gets ready there, placed by the time of the earlier one: Unity Video Player is
  // not moved twice within a moment, and it begins at its beginning (F40).
  void JustReady()
  {
    Begin(play: false);
    bool paused = rnd.Next(2) == 0, late = rnd.Next(3) == 0;
    double len = new[] { 90.0, 90, 6 }[rnd.Next(3)], own = new[] { 0, 0, -1.5, 1.5 }[rnd.Next(4)];
    if (own != 0) Op(b, $"delay {own}", () => b.k.LocalDelay = (float)own);
    // Late: the time of the earlier one gets there as the chosen one is ready already.
    double open = late ? 7 - 5.3 : 5 + rnd.NextDouble() * 6;
    Two(32, len, (7, 45), (3, Math.Max(open, 1.2)));
    if (!late && !Until(() => a.k.IsPlaying, 5)) { Not(); return; }
    if (paused && !late) { Go(rnd.NextDouble() * 2); Op(a, "pause", () => a.k.Pause()); }
    int n = b.vp[vi].asked.Count, over = b.vp[vi].ends;
    if (!Until(() => b.vp[vi].url == "https://v/p1" && !b.k.IsLoading && b.k.ActiveHandler.IsReady, 14)) { Not(); return; }
    if (late && !Until(() => b.vp[vi].asked.Count > n || b.k.SyncedState == PS.Playing, 4)) { Not(); return; }
    var at = new System.Collections.Generic.List<double>();
    double got = r.w.now, e = got + rnd.NextDouble() * (rnd.Next(2) == 0 ? .1 : 1.1);
    bool twice = false;
    // A move before its end is done by then.
    void Watch()
    {
      for (; n < b.vp[vi].asked.Count; n++) if (r.w.now < got + .95) at.Add(r.w.now);
      if (b.vp[vi].ends > over) { over = b.vp[vi].ends; at.Clear(); }
      twice |= at.Count > 1;
    }
    Watch();
    while (r.w.now < e) { r.w.Step(); Watch(); }
    if (a.vp[vi].url != "https://v/p0" || b.k.IsStarting || paused && !late && b.k.SyncedState != PS.Paused) { Not(); return; }
    Op(b, "add", () => b.q.AddTrack(T("add")));
    double from = r.w.now;
    while (r.w.now < from + 3) { Watch(); r.w.Step(); }
    string g = h + (paused && !late ? "paused: " : "") + (late ? "the time comes late: " : "") + (own != 0 ? "with a delay: " : "");
    Add(g + "moved twice within 0.9 s of getting ready", twice, $"seed {seed} {string.Join(' ', at.Select(x => $"{x - 100:0.00}"))}");
    if (paused && !late) { Add(g + "does not stand at its beginning", b.k.IsPlaying || Math.Abs(P(b) - Math.Max(0, own)) > .3, $"seed {seed} {P(b):0.0}"); Op(b, "play", () => b.k.Play()); Go(2); }
    else Add(g + "does not play from its beginning", !Plays(b, "p1") || P(b) - Math.Max(0, own) > r.w.now - from + .5, $"seed {seed} {Cur()} {P(b):0.0}");
    Until(() => Cur() != "p1", 8);
    Add(g + "over before its end", r.w.now - from < Math.Min(len, 8) - 1 - Math.Max(0, own), $"seed {seed} {len} {r.w.now - from:0.0}");
  }

  // b takes over in that moment and goes on pressing: until its video can be moved to the beginning it neither plays nor
  // is moved again, the show stands with it, a pause stands at the beginning, and all of it plays (F40, F41, F42). A
  // place chosen in that time holds.
  void Moment()
  {
    Begin(play: false);
    var t = Timeline(b, "p1");
    bool paused = rnd.Next(2) == 0;
    double len = new[] { 90, 6, .6 }[rnd.Next(3)];
    Two(32, len, (7, 45), (3, 5 + rnd.NextDouble() * 6));
    if (!Until(() => a.k.IsPlaying, 5)) { Not(); return; }
    if (paused) { Go(rnd.NextDouble() * 4); Op(a, "pause", () => a.k.Pause()); }
    int n = b.vp[vi].asked.Count, ends = b.vp[vi].ends;
    if (!Until(() => b.vp[vi].url == "https://v/p1" && !b.k.IsLoading && b.k.ActiveHandler.IsReady, 14)) { Not(); return; }
    if (paused != (b.k.SyncedState == PS.Paused) || a.vp[vi].url != "https://v/p0") { Not(); return; }
    double got = r.w.now, seen = 0, still = 0, away = 0, stood = -1;
    int first = rnd.Next(3), more = rnd.Next(3);
    var when = new System.Collections.Generic.List<double> { got + rnd.NextDouble() * (rnd.Next(2) == 0 ? .3 : 1.1) };
    for (int i = 0; i < more; i++) when.Add(when[i] + .03 + rnd.NextDouble() * (rnd.Next(2) == 0 ? .5 : 1.5));
    var at = new System.Collections.Generic.List<double>();
    bool twice = false, midway = false, show = false, off = false, over = false;
    string g = h + (paused ? "paused: " : "") + (first == 0 ? "the button: " : first == 1 ? "a track added: " : "taken: ");
    int done = 0;
    for (double e = when[more] + 4; r.w.now < e; )
    {
      if (done <= more && r.w.now >= when[done])
      {
        if (Cur() != "p1") break;
        // The place someone chooses is where it goes on from.
        if (done > 0 && len > 10 && rnd.Next(3) == 0 && b.k.CanControl) { Op(b, "seek", () => b.k.SetTime(20)); seen = 20; at.Clear(); got = -9; stood = -1; }
        else if (done > 0 || first == 0) { if (b.k.OffersPause) Op(b, "pause", () => b.k.Pause()); else Op(b, "play", () => b.k.Play()); }
        else if (first == 1) Op(b, "add", () => b.q.AddTrack(T("add")));
        else Op(b, "own", () => b.k.TakeOwnership());
        done++;
      }
      double before = r.w.now;
      r.w.Step();
      for (; n < b.vp[vi].asked.Count; n++) if (r.w.now < got + .95) at.Add(r.w.now);
      // A move before its end is done by then.
      if (b.vp[vi].ends > ends) { ends = b.vp[vi].ends; at.Clear(); }
      twice |= at.Count > 1;
      if (done == 0) continue;
      bool plays = Plays(b, "p1");
      if (Cur() != "p1") { over |= seen < len - .3; break; }
      // Its end is told a moment after it stands.
      if (plays) { seen += r.w.now - before; still = 0; away = P(b) > seen + .3 ? away + r.w.now - before : 0; midway |= away > .15; } else still += r.w.now - before;
      show |= still > .15 && t.on;
      stood = b.k.SyncedState == PS.Paused ? stood < 0 ? r.w.now : stood : -1;
      off |= stood > 0 && r.w.now > stood + 1.2 && Math.Abs(P(b) - seen) > .4;
    }
    if (done == 0) { Not(); return; }
    Add(g + "moved twice within 0.9 s of getting ready", twice, $"seed {seed} {string.Join(' ', at.Select(x => $"{x - 100:0.00}"))}");
    Add(g + "plays from midway", midway, $"seed {seed} {len}");
    Add(g + "over before all of it was played", over, $"seed {seed} {len} {seen:0.0}");
    // One shorter than the wait for a move that a pause left may end before it, and is told of up to a second later.
    if (len > 1 || more == 0) Add(g + "the show goes on with no video", show, $"seed {seed}");
    Add(g + "stands elsewhere in the pause", off, $"seed {seed} {P(b):0.0} {seen:0.0}");
  }

  // The owner's place goes on from one to the next. The time was taken from the earlier one, and one still at that one has
  // the place again: whoever has seen the chosen one take its place then begins it for everyone, at its end as well. Or
  // it was the chosen one's from the start: it goes on, whoever takes the place (F33).
  void Chain()
  {
    bool own = rnd.Next(3) == 0, pause = rnd.Next(4) == 0;
    Begin(people: 4, play: false);
    Cl alone = r.cl[1], c = r.cl[2];
    double len = rnd.Next(2) == 0 ? 6 : 90, open = 11 + rnd.NextDouble() * 5;
    string g = h + (own ? "the chosen one's time: " : len < 10 ? "at its end: " : "");
    if (own) { len = 90; Two(60, len, (45, 2.5), (7, 40), (7, open), (45, 2.5)); }
    else Two(8, len, (7, 45), (-1, 2.5), (7, open), (7, 45));
    if (!Until(() => r.cl.All(x => x.k.IsPlaying), 12)) { Not(); return; }
    Go(.2 + rnd.NextDouble());
    // Who has the other one open takes the place, and then, where the time is the earlier one's, one who has that one.
    Op(alone, "add", () => alone.q.AddTrack(T("add")));
    Go(.3 + rnd.NextDouble());
    if (!own)
    {
      if (rnd.Next(2) == 0) Leave(alone);
      Go(.3);
      var back = rnd.Next(2) == 0 ? a : b;
      Op(back, "own", () => back.k.TakeOwnership());
    }
    if (!Until(() => Plays(c, "p1") || c.vp[vi].url == "https://v/p1" && c.k.ActiveHandler.IsReady, 14)) { Not(); return; }
    Go(.05 + rnd.NextDouble() * 3);
    if (Cur() != "p1" || a.vp[vi].url != (own ? "https://v/p1" : "https://v/p0") || c.k.IsStarting) { Not(); return; }
    double at = P(a);
    if (pause) Op(c, "pause", () => c.k.Pause()); else Op(c, "add", () => c.q.AddTrack(T("add2")));
    double from = r.w.now;
    Go(1.5);
    if (pause)
    {
      Add(g + "the pause stands elsewhere", c.k.IsPlaying || Math.Abs(P(c) - (own ? at : 0)) > .6, $"seed {seed} {P(c):0.0} {at:0.0}");
      Op(c, "play", () => c.k.Play());
      Go(.5);
      from = r.w.now - .5;
    }
    if (own) { Add(g + "begins once more", Cur() != "p1" || P(a) < at - .3 || Math.Abs(P(a) - P(c)) > 1.2, $"seed {seed} {at:0.0} {P(a):0.0} {P(c):0.0}"); return; }
    Add(g + "does not play from its beginning", !Plays(c, "p1") || P(c) > r.w.now - from + .3, $"seed {seed} {Cur()} {P(c):0.0}");
    Until(() => Cur() != "p1", 8);
    Add(g + "over before its end", r.w.now - from < Math.Min(len, 8) - .4, $"seed {seed} {len} {r.w.now - from:0.0}");
  }

  // The same, where b's video of the chosen track is loaded anew and comes out a little longer, or fails at first and is
  // tried again, also on the other video player, or where the one before was a live stream that b had open first.
  void Anew()
  {
    int way = rnd.Next(5);
    bool live = way > 2;
    string g = h + new[] { "a little longer: ", "a retry waits: ", "a retry on the other player: ", "a live stream first: ", "a live stream loaded anew: " }[way];
    Begin(play: false);
    double len = live ? 90 : rnd.Next(2) == 0 ? 6 : 90, more = 0;
    bool fails = way == 1 || way == 2;
    if (way == 1) b.k.Set("_useFallbackAfterErrors", 99);
    bool Waits() => !fails && !b.k.IsLoading && !b.k.ActiveHandler.IsReady;
    b.c.Fails = u => u.EndsWith("p1") && fails && !(fails = false);
    double first = live ? double.PositiveInfinity : 32;
    Two(first, len, (7, 45), (3, way == 4 ? 12 : way == 1 ? 2.2 : 6));
    r.w.Dur = u => u.EndsWith("p0") ? first : u.EndsWith("p1") ? len + more : 200;
    if (way == 1 || way == 2)
    {
      if (!Until(() => a.k.IsPlaying && (way == 1 ? Waits() : !fails && b.k.IsLoading), 14)) { Not(); return; }
      Go(rnd.NextDouble() * (way == 1 ? 1 : 3));
      if (way == 1 ? !Waits() : !b.k.IsLoading) { Not(); return; }
    }
    else
    {
      if (!Until(() => b.vp[vi].url == "https://v/p1" && !b.k.IsLoading && b.k.ActiveHandler.IsReady, 20)) { Not(); return; }
      Go(rnd.NextDouble() * 4);
    }
    if (way == 0)
    {
      more = .02 + rnd.NextDouble() * .1;
      b.c.LoadTime = _ => 1.5;
      int k = ready[1];
      if (rnd.Next(2) == 0) Op(b, "resync", () => b.k.Reload()); else Op(b, "resolution", () => b.k.MaxResolution = 720);
      if (!Until(() => ready[1] > k, 8)) { Not(); return; }
      Go(rnd.NextDouble() * 2);
    }
    if (a.vp[vi].url != "https://v/p0" || !a.k.IsPlaying) { Not(); return; }
    if (rnd.Next(2) == 0) Op(b, "add", () => b.q.AddTrack(T("add"))); else Leave(a);
    bool Shows() => b.vp.Any(v => v.url == "https://v/p1" && v.IsPlaying) && b.k.IsPlaying;
    Add(g + "does not play from its beginning", !Until(() => Shows() && b.k.VideoTime < 1, 16), $"seed {seed} {Cur()} {b.k.VideoTime:0.0}");
    double at = r.w.now;
    Until(() => Cur() != "p1", 8);
    Add(g + "over before its end", r.w.now - at < Math.Min(len, 8) - 1, $"seed {seed} {len} {r.w.now - at:0.0}");
    Add(g + "still taken for a live stream", live && Cur() == "p1" && b.k.HasSharedLiveTime, $"seed {seed}");
  }

  // Tracks as long as one another with no loads that overlap, each a little longer for b: a new owner takes nobody back.
  void Row()
  {
    Begin(play: false);
    double more = rnd.NextDouble() * 1.5;
    foreach (var x in r.cl) x.c.LoadTime = _ => 2;
    r.w.Dur = _ => 14;
    if (rnd.Next(2) == 0) b.c.Dur = u => u.EndsWith("p0") ? 14 : 14 + more;
    Op(a, "p0", () => a.k.PlayTrack(a.pl, 0));
    if (!Until(() => r.cl.All(x => Plays(x, "p0")), 8)) { Not(); return; }
    int way = rnd.Next(4);
    string g = h + new[] { "picked: ", "stopped and picked: ", "over: ", "loaded anew: " }[way];
    Go(way == 2 ? 0 : 5.5);
    if (way == 1) { Op(a, "stop", () => a.k.Stop()); Go(1); }
    if (way != 2) Op(a, "p1", () => a.k.PlayTrack(a.pl, 1));
    if (!Until(() => r.cl.All(x => Plays(x, "p1")), 30)) { Not(); return; }
    Go(4);
    Op(a, "section", () => a.k.Repeat = RepeatUtils.GetPackedData(RepeatUtils.NewRepeatStatus(true, 1, 12)));
    if (way == 3) { Op(b, "resync", () => b.k.Reload()); if (!Until(() => b.k.IsLoading, 6) || !Until(() => Plays(b, "p1"), 6)) { Not(); return; } }
    Go(1);
    if (rnd.Next(2) == 0) Op(b, "add", () => b.q.AddTrack(T("add"))); else Op(b, "own", () => b.k.TakeOwnership());
    int was = r.cl.Sum(x => starts[x.c.id]);
    Go(1);
    Add(g + "taken back to the beginning", r.cl.Any(x => !Plays(x, "p1")) || r.cl.Sum(x => starts[x.c.id]) != was, $"seed {seed} {more:0.0}");
    Add(g + "the section is gone", !RepeatUtils.IsOn(b.k.Repeat), $"seed {seed} {more:0.0}");
  }

  // The other video player showed a track before the two whose loads overlap, as long as the chosen one, or the chosen one
  // itself: it is neither taken for the earlier of the two, nor hides that one.
  void Older()
  {
    bool again = rnd.Next(2) == 0;
    Begin(play: false);
    double len = again ? 6 : 90;
    r.w.Dur = _ => len;
    foreach (var x in r.cl) x.c.LoadTime = _ => 1.5;
    Op(a, "older", () => a.k.PlayTrack(T(again ? "p1" : "p2", !av)));
    if (!Until(() => r.cl.All(x => x.k.IsPlaying), 6)) { Not(); return; }
    Go(5);
    bool fails = again;
    b.c.Fails = u => u.EndsWith("p1") && fails && !(fails = false);
    if (again) Two(32, len, (7, 45), (3, 7)); else Two(32, len, (45, 3), (7, 45));
    if (again)
    {
      if (!Until(() => a.k.IsPlaying && !fails && b.k.IsLoading && b.vp[1 - vi].url != "" && !b.vp[vi].IsPlaying, 16)) { Not(); return; }
      Go(rnd.NextDouble() * 4);
      if (!b.k.IsLoading || a.vp[vi].url != "https://v/p0" || !a.k.IsPlaying) { Not(); return; }
      if (rnd.Next(2) == 0) Op(b, "add", () => b.q.AddTrack(T("add"))); else Leave(a);
      Add(h + "the chosen one again: does not play from its beginning", !Until(() => b.vp.Any(v => v.url == "https://v/p1" && v.IsPlaying) && b.k.IsPlaying && b.k.VideoTime < 1, 16), $"seed {seed} {Cur()} {b.k.VideoTime:0.0}");
      double at = r.w.now;
      Until(() => Cur() != "p1", 8);
      Add(h + "the chosen one again: over before its end", r.w.now - at < len - 1, $"seed {seed} {r.w.now - at:0.0}");
      return;
    }
    if (!Until(() => Plays(a, "p1") && Plays(b, "p0"), 10)) { Not(); return; }
    Go(3 + rnd.NextDouble() * 6);
    double was = P(a);
    if (rnd.Next(2) == 0) Op(b, "add", () => b.q.AddTrack(T("add"))); else Op(b, "own", () => b.k.TakeOwnership());
    Go(1);
    Add(h + "as long as the chosen one: taken back to the beginning", !Plays(a, "p1") || P(a) < was, $"seed {seed} {was:0.0} {P(a):0.0}");
  }

  // The earlier one is paused as b, whose chosen one still loads, takes over: b's is moved to its beginning once. So is it
  // to the place b seeks to, which takes over as well. When b takes over by playing, it plays from its beginning.
  void PausedOver()
  {
    int way = rnd.Next(3);
    bool seeks = way == 1, plays = way == 2;
    double len = plays && rnd.Next(2) == 0 ? 5 : 90;
    Begin(play: false);
    float delay = new[] { 0f, 2, -2 }[rnd.Next(3)];
    if (delay != 0) Op(b, $"delay {delay}", () => b.k.LocalDelay = delay);
    Two(32, len, (7, 45), (3, 12));
    if (!Until(() => a.k.IsPlaying, 8)) { Not(); return; }
    Go(plays ? 1 + rnd.NextDouble() * 4 : 1);
    Op(a, "pause", () => a.k.Pause());
    Go(.5);
    if (!b.k.IsLoading) { Not(); return; }
    int was = b.vp[vi].asked.Count;
    if (seeks || plays)
    {
      if (!Until(() => b.vp[vi].url == "https://v/p1" && !b.k.IsLoading, 16)) { Not(); return; }
      Go(1.5);
    }
    if (plays)
    {
      Op(b, "play", () => b.k.Play());
      double from = 99, on = 0;
      for (double until = r.w.now + 6; r.w.now < until && Cur() == "p1"; r.w.Step())
        if (b.vp[vi].IsPlaying) { from = Math.Min(from, b.vp[vi].At); on = Math.Max(on, b.vp[vi].At); }
      Add(h + "played: not from its beginning, or not on", from > Math.Max(0, delay) + .2 || on < 3, $"seed {seed} {delay} {len} {from:0.0} {on:0.0}");
      return;
    }
    if (seeks)
    {
      float to = rnd.Next(2) * 11;
      was = b.vp[vi].asked.Count;
      Op(b, $"seek {to}", () => b.k.SetTime(to));
      Go(1.5);
      Add(h + "sought: moved more than once", b.vp[vi].asked.Count - was > 1, $"seed {seed} {delay} {b.vp[vi].asked.Count - was}");
      Add(h + "sought: not there", b.k.SyncedState != PS.Paused || Math.Abs(b.vp[vi].At - to) > .1, $"seed {seed} {delay} {b.vp[vi].At:0.0}");
      return;
    }
    Op(b, "own", () => b.k.TakeOwnership());
    was = b.vp[vi].asked.Count;
    if (!Until(() => b.vp[vi].url == "https://v/p1" && !b.k.IsLoading, 16)) { Not(); return; }
    Go(.2);
    Add(h + "moved more than once", b.vp[vi].asked.Count - was > 1, $"seed {seed} {delay} {b.vp[vi].asked.Count - was}");
    Add(h + "not at its beginning", b.k.SyncedState != PS.Paused || (float)b.k.Get("_syncedVideoTime") > .1f, $"seed {seed} {delay}");
  }

  // The earlier one opens for b once it is over for a, and the chosen one never does: nobody sees the earlier one again,
  // whoever takes over, before the minute or after it (F38).
  void LateOpen()
  {
    Begin(people: 3, play: false);
    int way = rnd.Next(4);
    bool after = way != 3 && rnd.Next(2) == 0;
    Two(8, 200, (7, -1), (17 + rnd.NextDouble() * 4, -1), (17 + rnd.NextDouble() * 4, -1));
    double began = r.w.now;
    if (!Until(() => a.vp[vi].ends > 0, 14)) { Not(); return; }
    Go(.5);
    if (way == 0 && !Press(a, true)) { Not(); return; }
    if (!Until(() => b.vp[vi].url == "https://v/p0" && !b.k.IsLoading && b.k.ActiveHandler.IsReady, 12)) { Not(); return; }
    Go(after ? began + 61 - r.w.now : rnd.NextDouble() * 10);
    string g = h + new[] { "played on: ", "takes over: ", "left alone: ", "chosen after all: " }[way] + (after ? "after the minute: " : "");
    if (Cur() != "p1") { Add(g + "over", false, ""); return; }
    if (way == 0) { if (!Press(b, false)) { Add(g + "takes no play", true, $"seed {seed}"); return; } }
    if (way == 1 || way == 3) Op(b, "add", () => b.q.AddTrack(T("add")));
    if (way == 2) Leave(a);
    if (way == 3)
    {
      foreach (var x in r.cl) x.c.LoadTime = u => 2;
      Op(b, "pick", () => b.k.PlayTrack(b.pl, 1));
      Add(g + "does not play", !Until(() => Plays(b, "p1"), 14), $"seed {seed}");
      return;
    }
    bool again = false;
    Until(() => { again |= r.cl.Any(x => !x.c.gone && Plays(x, "p0")); return Cur() != "p1"; }, began + 66 - r.w.now + 10);
    Add(g + "the earlier one plays once more", again, $"seed {seed}");
    Add(g + "no end in sight", Cur() == "p1", $"seed {seed}");
  }

  // The chosen one is shorter than what tells two videos apart: it is played all the same.
  void Tiny()
  {
    Begin(play: false);
    Two(15, .4, (7, 5 + rnd.NextDouble() * 6), (7, 5 + rnd.NextDouble() * 6));
    if (!Until(() => starts[0] > 0, 9) || !Until(() => a.vp[vi].url == "https://v/p1", 14)) { Not(); return; }
    Add(h + "passed over without being played", !Until(() => starts[0] > 1 && a.vp[vi].url == "https://v/p1", 1), $"seed {seed}");
  }

  // Nobody else goes on in local mode: the show of the earlier one stops with it, and begins with the chosen one.
  void LocalEnd()
  {
    Begin(local: true, play: false);
    var t = Timeline(a, "p1");
    Two(6, 60, (7, 20 + rnd.NextDouble() * 5));
    if (!Until(() => a.vp[vi].ends > 0, 14)) { Not(); return; }
    Go(.5);
    double at = t.time;
    Go(2);
    Add(h + "the show goes on with no video", Math.Abs(t.time - at) > .1, $"seed {seed} {at:0.0} {t.time:0.0}");
    if (!Until(() => Plays(a, "p1"), 20)) { Not(); return; }
    Go(3);
    Add(h + "the show is apart from the video", Math.Abs(t.time - P(a)) > .5, $"seed {seed} {t.time:0.0} {P(a):0.0}");
  }

  // Two loads that overlap, in any order for each one, and what people do meanwhile: the picked one is neither passed
  // over nor cut, and starts once it is open for the owner.
  void Storm()
  {
    int people = 2 + rnd.Next(2);
    Begin(people: people, play: false);
    double lenA = 4 + rnd.NextDouble() * 8, lenB = new[] { 5.0, 8, 90 }[rnd.Next(3)];
    // Two of the same length cannot be told from each other.
    if (Math.Abs(lenA - lenB) < .6) lenA += 1.2;
    bool never = rnd.Next(8) == 0;
    if (rnd.Next(4) == 0) Op(b, "delay", () => b.k.LocalDelay = (float)(rnd.NextDouble() * 5 - 2.5));
    Two(lenA, lenB, r.cl.Select(x => (rnd.Next(4) == 0 && x != a ? -1 : 6 + rnd.NextDouble() * 4, never ? -1 : 1 + rnd.NextDouble() * 30)).ToArray());
    double began = r.w.now, waits = 0;
    var ops = Enumerable.Range(0, 1 + rnd.Next(3)).Select(_ => began + .5 + rnd.NextDouble() * 35).OrderBy(t => t).ToList();
    var seen = new double[people];
    string did = "", g = h;
    bool over = false, loaded = false, full = false, placed = false;
    var first = new bool[people];
    double last = began;
    while (r.w.now < began + 160 && !over)
    {
      if (ops.Count > 0 && r.w.now >= ops[0])
      {
        ops.RemoveAt(0);
        var here = r.cl.Where(x => !x.c.gone).ToArray();
        var by = here[rnd.Next(here.Length)];
        int way = rnd.Next(6);
        did += " " + new[] { "add", "own", "leave", "resolution", "resync", "pause" }[way];
        if (way == 0) Op(by, "add", () => by.q.AddTrack(T("add")));
        if (way == 1) Op(by, "own", () => by.k.TakeOwnership());
        if (way == 2 && here.Length > 1) Leave(here.First(Owns));
        if (way == 3) { loaded = true; Op(by, "resolution", () => by.k.MaxResolution = by.k.MaxResolution == 720 ? 1080 : 720); }
        if (way == 4) { loaded = true; Op(by, "resync", () => by.k.Reload()); }
        if (way == 5 && Press(by, true)) { double t = r.w.now; Go(1 + rnd.NextDouble() * 2); if (!Press(by, false)) { Until(() => button[by.c.id] == (false, true), 40); Press(by, false); } }
      }
      var there = r.cl.Where(x => !x.c.gone).ToArray();
      var o = there.LastOrDefault(Owns);
      double was = r.w.now;
      bool loading = o != null && o.k.IsLoading;
      bool open = o != null && o.vp[vi].url == "https://v/p1" && !o.k.IsLoading && o.k.ActiveHandler.IsReady;
      if (o != null) last = (float)o.k.Get("_lastLoadTime");
      bool lost = o != null && o.vp[vi].url == "https://v/p0" && !o.k.IsLoading && o.k.ActiveHandler.GivesWayUntil == 0; // the earlier one opened last: it is taken for the picked one
      foreach (var x in there) first[x.c.id] |= x.vp[vi].url == "https://v/p0";
      full |= loaded && seen.Any(s => s > .1) || there.Any(x => seen[x.c.id] >= lenB - 1.2 || x.vp[vi].url == "https://v/p1" && seen[x.c.id] > .1 && P(x) >= lenB - 1.2);
      // The owner changed, and the earlier one never opened there: known (the table in issue #406).
      bool known = o != null && o != a && !first[o.c.id], cut = open && o.k.IsPlaying && P(o) < lenB - 1.2;
      placed |= open && known;
      r.w.Step();
      foreach (var x in there) if (x.vp[vi].url == "https://v/p1" && x.vp[vi].IsPlaying) seen[x.c.id] += r.w.now - was;
      // A video that opens where another one's time goes on is only placed by it (issue #391).
      full |= loading && !o.k.IsLoading && o.vp[vi].url == "https://v/p1" && o.k.SyncedState != PS.Starting && P(o) >= lenB - 1.2;
      if (o == null || !Owns(o)) { waits = 0; continue; }
      if (open && o.k.IsStarting && !full && !known) waits += r.w.now - was; else waits = 0;
      if (waits > 1.5 && !r.cl.Any(x => x.c.gone && x.vp[vi].url == "https://v/p1")) { Add(g + "open for the owner, but not started", true, $"seed {seed}{did}"); return; }
      if (Cur() == "p1") continue;
      over = true;
      if (cut && !placed) Add(g + "cut in the middle", true, $"seed {seed}{did} at {r.w.now - began:0.0}");
      else if (!full && !lost && !known) Add(g + (r.w.now - last < 59.9 ? "passed over before the minute" : never || loaded ? "over at the minute" : "passed over at the minute, though all were answered"), r.w.now - last < 59.9 || !never && !loaded, $"seed {seed}{did} at {r.w.now - began:0.0}");
    }
    Add(g + (over ? "ok over" : "ok still on"), false, "");
    if (over || never) return;
    var left = r.cl.Where(x => !x.c.gone && !x.k.IsLoading).ToArray();
    Add(g + "no end in sight", left.All(x => !x.k.IsPlaying) && left.All(x => x.k.SyncedState != PS.Paused), $"seed {seed}{did} {left.FirstOrDefault()?.k.SyncedState}");
  }
}
