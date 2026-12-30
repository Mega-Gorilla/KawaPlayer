using System;
using System.Collections.Generic;
using System.Linq;
using Yamadev.YamaStream;
using VRC.SDKBase;
using VRC.SDK3.Video.Components.Base;
using PS = Yamadev.YamaStream.PlayerState;

// What was checked, in how many runs, and in how many of them it did not hold.
public class Tally
{
  readonly SortedDictionary<string, (int n, int bad, string example)> rows = new();

  public void Add(string what, bool bad, string example)
  {
    rows.TryGetValue(what, out var q);
    rows[what] = (q.n + 1, q.bad + (bad ? 1 : 0), q.example ?? (bad ? example : null));
  }

  public int Print(string name, bool all)
  {
    foreach (var q in rows)
      if (all || q.Value.bad > 0)
        Console.WriteLine($"{name}: {q.Key}: {q.Value.bad} / {q.Value.n}   {q.Value.example}");
    return rows.Values.Sum(q => q.bad);
  }
}

// One run of a scene: two people, a who owns the playback and b, and a playlist of p0, p1 and p2.
public partial class Case
{
  readonly Tally tally;
  readonly int seed;
  readonly Random rnd;
  readonly List<string> tr = new();
  readonly int[] loops = new int[8], ends = new int[8], ready = new int[8], loads = new int[8], starts = new int[8];
  Run r;
  Cl a, b;
  bool av;
  int vi;
  string h;
  // The play and pause button of each one's screen, as last drawn (Redraws).
  readonly (bool pause, bool can)[] button = new (bool, bool)[8];
  readonly bool[] redraw = new bool[8];

  public Case(Tally tally, int seed, int salt)
  {
    this.tally = tally;
    this.seed = seed;
    rnd = new Random(seed * 31 + salt);
  }

  // dur: how long every video is. play: whether a has picked p0 and it plays.
  void Begin(int people = 2, bool local = false, float dur = 50, bool play = true, bool? avpro = null, float fwd = 1.5f)
  {
    av = avpro ?? rnd.Next(2) == 0;
    vi = av ? 0 : 1;
    h = av ? "AVPro " : "Unity ";
    BaseVRCVideoPlayer.SeekF = rnd.Next(2) * 4;
    BaseVRCVideoPlayer.StallF = BaseVRCVideoPlayer.NoticeF = 0;
    BaseVRCVideoPlayer.StartF = rnd.Next(2) * 3;
    BaseVRCVideoPlayer.StartEach = !av;
    // A scene may begin again: what went wrong before counts.
    if (r != null) wrong ??= r.w.errors.FirstOrDefault();
    r = new Run(new Sc { people = local ? 1 : people, local = local, fwd = fwd });
    a = r.cl[0];
    b = r.cl[^1];
    r.sample = (x, ev) =>
    {
      if (Redraws(ev)) redraw[x.c.id] = true;
      if (ev == "Ended") ends[x.c.id]++;
      if (ev == "Looped") loops[x.c.id]++;
      if (ev == "Ready") ready[x.c.id]++;
      if (ev == "Loaded") loads[x.c.id]++;
      if (ev == "Started") starts[x.c.id]++;
      if (ev is "Loaded" or "Ready" or "Started" or "Ended" or "Looped" or "Stopped" or "Paused" or "Played" or "Time" or "Owner" or "Error" or "Retry")
        tr.Add($"{r.w.now - 100:0.00} c{x.c.id} {ev} {x.k.SyncedState} at {P(x):0.00} {x.vp[vi].url}");
    };
    foreach (var x in r.cl)
    {
      x.c.In(() => x.pl.SetTracks("pl", new[] { T("p0"), T("p1"), T("p2") }, ""));
      x.c.LoadTime = _ => 1.5;
    }

    var look = r.w.stepped;
    r.w.stepped = () =>
    {
      look();
      foreach (var x in r.cl)
      {
        if (!redraw[x.c.id]) continue;
        redraw[x.c.id] = false;
        x.c.In(() => button[x.c.id] = (x.k.OffersPause, x.k.CanControl));
      }
    };
    r.w.Dur = _ => dur;
    Go(.5);
    if (!play) return;
    Op(a, "p0", () => a.k.PlayTrack(a.pl, 0));
    Go(4);
  }

  string wrong;

  public void End(bool show)
  {
    if (r == null) return;
    var error = wrong ?? r.w.errors.FirstOrDefault();
    Add("exceptions", error != null, $"seed {seed} {error}");
    if (show)
      foreach (var t in tr)
        Console.WriteLine(t);
  }

  object[] T(string x) => T(x, av);
  static object[] T(string x, bool avpro) => TrackUtils.NewTrack(avpro ? VideoPlayerType.AVProVideoPlayer : VideoPlayerType.UnityVideoPlayer, x, new VRCUrl("https://v/" + x));

  void Add(string what, bool bad, string example) => tally.Add(what, bad, example);

  // The run did not come to what the scene is about.
  void Not() => Add("not reached", false, "");

  void Go(double s)
  {
    double e = r.w.now + s;
    while (r.w.now < e - 1e-9) r.w.Step();
  }

  bool Until(Func<bool> f, double s)
  {
    double e = r.w.now + s;
    while (!f() && r.w.now < e) r.w.Step();
    return f();
  }

  void Op(Cl x, string name, Action f)
  {
    tr.Add($"{r.w.now - 100:0.00} c{x.c.id} OP {name} at {P(x):0.00}");
    x.c.In(f);
  }

  // What has UIController draw the button anew.
  static bool Redraws(string ev) => ev is "Ready" or "Started" or "Ended" or "Played" or "Paused" or "Stopped" or "Loaded" or "Handler" or "Loop" or "Retry" or "Error" or "Queue" or "Synced";

  // Presses the button as x's screen shows it: false when it is the other one, or takes no press.
  bool Press(Cl x, bool pause)
  {
    var shown = button[x.c.id];
    if (shown.pause != pause || !shown.can) return false;
    Op(x, pause ? "press pause" : "press play", () => { if (pause) x.k.Pause(); else x.k.Play(); });
    return true;
  }

  double P(Cl x) => x.vp[vi].At;

  bool Owns(Cl x)
  {
    bool own = false;
    x.c.In(() => own = x.k.OwnsPlayback);
    return own;
  }

  // While the ownership is on its way two people take themselves for the owner: b, who asked for it, is the later one here.
  Cl Owner() => r.cl.LastOrDefault(Owns) ?? a;

  // The track that is on for everyone: its title, or nothing once it is over with none after it.
  string Cur()
  {
    var o = Owner();
    return o.k.SyncedState == PS.Idle ? "" : TrackUtils.GetTitle(o.k.Track);
  }
}
