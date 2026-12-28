using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Yamadev.YamaStream;
using VRC.SDKBase;
using VRC.SDK3.Components.Video;
using VRC.SDK3.Video.Components.Base;
using PS = Yamadev.YamaStream.PlayerState;

// Everyone in one instance: their players, what each was told, and the random operations.
public class Probe : YamaPlayerListener
{
  public string tag;
  public Action<string, string> hit;
  void H(string n) => hit(tag, n);
  public override void AfterVideoReady() => H("Ready");
  public override void AfterVideoStarted() => H("Started");
  public override void AfterVideoErrorOccurred(VideoError e) => H("Error");
  public override void AfterVideoLooped() => H("Looped");
  public override void AfterVideoPlayed() => H("Played");
  public override void AfterVideoPaused() => H("Paused");
  public override void AfterVideoEnded() => H("Ended");
  public override void AfterVideoStopped() => H("Stopped");
  public override void AfterPlayerHandlerChanged(VideoPlayerType t) => H("Handler");
  public override void AfterTimeChanged(float t) => H("Time");
  public override void AfterLoopChanged(bool l) => H("Loop");
  public override void AfterTextureUpdated(Texture t) => H(t == null ? "TexNull" : "Tex");
  public override void AfterTrackUpdated() => H("Track");
  public override void AfterVideoRetry() => H("Retry");
  public override void AfterQueueUpdated() => H("Queue");
  public override void AfterHistoryUpdated() => H("History");
  public override void AfterTrackSynced() => H("Synced");
  public override void AfterOwnerChanged() => H("Owner");
  public override void AfterTrackLoaded() => H("Loaded");
}

public class Cl
{
  public Client c;
  public Controller k;
  public QueueList q;
  public HistoryList h;
  public Playlist pl;
  public PlayerHandler[] hs;
  public List<BaseVRCVideoPlayer> vp = new();
  public List<(double t, string tag, string ev)> ev = new();
}

public class Sc
{
  public int people = 2;
  public int seed;
  public bool local;
  public float fwd = 2;
  public int delay;
  public bool queued;
  public bool inPl;
}

public class Run
{
  public World w = new();
  public List<Cl> cl = new();
  public List<string> bad = new();
  public List<string> trace = new();
  public bool verbose;
  public bool calm;
  public Action<Cl, string> sample;
  Sc s;
  int picked;
  string fails;
  bool added, hooked;
  Action<Cl, string, string> hook;
  static VRCUrl U(string n) => new("https://v/" + n);
  static object[] T(string n) => TrackUtils.NewTrack(VideoPlayerType.AVProVideoPlayer, n, U(n));

  public Run(Sc s)
  {
    this.s = s;
    _ = new Rules(w);
    World.W = w;
    int n = s.local ? 1 : s.people;
    for (int i = 0; i < n; i++)
      Make(i);
    foreach (var x in cl)
      x.c.In(() =>
      {
        x.k.SendCustomEvent("Start");
        foreach (var h in x.hs)
          h.SendCustomEvent("Start");
        x.k.AddListener(P(x, "P1"));
        x.q.SendCustomEvent("Start");
        x.h.SendCustomEvent("Start");
        x.k.AddListener(P(x, "P2"));
        if (x.c.id == 1 || x.c.id == 2)
          x.k.LocalDelay = s.delay * x.c.id;
      });
  }

  Probe P(Cl x, string tag)
  {
    var p = new Probe
    {
      tag = tag
    };
    p.hit = (t, n) => Hit(x, t, n);
    return p;
  }

  X Mk<X>(Client c, string o)
    where X : UdonSharp.UdonSharpBehaviour, new()
  {
    var b = new X();
    b.gameObject = new GameObject
    {
      name = o
    };
    b.gameObject.comps.Add(b);
    c.all.Add(b);
    if (!c.objs.ContainsKey(o))
      c.objs[o] = new();
    c.objs[o].Add(b);
    c.owner[o] = 0;
    w.serverOwner[o] = 0;
    return b;
  }

  void Make(int i)
  {
    var c = new Client
    {
      id = i,
      w = w,
      player = new VRCPlayerApi
      {
        playerId = i,
        isMaster = i == 0
      }
    };
    w.clients.Add(c);
    c.LoadTime = u => 1.5 + i * 0.5;
    c.Fails = u => fails != null && u.EndsWith(fails);
    var x = new Cl
    {
      c = c
    };
    cl.Add(x);
    c.In(() =>
    {
      x.k = Mk<Controller>(c, "C");
      x.q = Mk<QueueList>(c, "Q");
      x.h = Mk<HistoryList>(c, "H");
      x.pl = Mk<Playlist>(c, "PL");
      x.pl.SetTracks("pl", new[] { T("p0"), T("p1"), T("p2") }, "");
      x.k.gameObject.comps.Add(x.pl);
      var hs = new List<PlayerHandler>();
      foreach (var ty in new[]
      {
        VideoPlayerType.AVProVideoPlayer,
        VideoPlayerType.UnityVideoPlayer
      })
      {
        var h = Mk<BaseVideoPlayerHandler>(c, "H" + ty);
        var an = new Animator();
        var vp = new BaseVRCVideoPlayer
        {
          h = h,
          an = an
        };
        x.vp.Add(vp);
        c.players.Add(vp);
        h.gameObject.comps.Add(an);
        h.gameObject.comps.Add(vp);
        h.gameObject.comps.Add(new Renderer { vp = vp });
        h.Set("_type", ty);
        hs.Add(h);
      }

      hs[0].Set("_fallbackHandler", hs[1]);
      hs[1].Set("_fallbackHandler", hs[0]);
      var im = Mk<ImageViewerHandler>(c, "HI");
      im.Set("_type", VideoPlayerType.ImageViewer);
      hs.Add(im);
      x.hs = hs.ToArray();
      x.k.Set("_videoPlayerHandlers", x.hs);
      x.k.Set("_queue", x.q);
      x.k.Set("_history", x.h);
      x.k.Set("_forwardInterval", s.fwd);
      x.k.Set("_isLocal", s.local);
      x.k.Set("_screens", new UnityEngine.Object[0]);
      x.k.Set("_screenTypes", new ScreenType[0]);
      x.k.Set("_textureProperties", new string[0]);
      x.q.Set("_controller", x.k);
      x.h.Set("_controller", x.k);
    });
  }

  string St(Cl x) => $"{x.k.SyncedState}{(x.k.OwnsPlayback ? " OWN" : "")}{(x.k.Stopped ? " stop" : "")}{(x.k.IsPlaying ? " play" : "")}{(x.k.IsLoading ? " load" : "")}{(x.k.IsError ? " err" : "")} {Url(x)}|{TrackUtils.GetTitle(x.k.Track)} q={string.Join(",", x.q.Tracks.Select(TrackUtils.GetTitle))}";
  static string Url(Cl x) => x.k.IsLocal ? (x.k.SyncedState == PS.Idle ? "" : TrackUtils.GetTitle(x.k.Track)) : ((VRCUrl)x.k.Get("_url")).Get().Replace("https://v/", "");

  void Hit(Cl x, string tag, string n)
  {
    if (tag == "P2")
      sample?.Invoke(x, n);
    if (n == "Track" && x.k.IsLoading)
      x.ev.Add((w.now, "-", "Loaded"));
    x.ev.Add((w.now, tag, n));
    if (n == "Loaded" && tag != "-" && x.ev.Count > 2 && x.ev.Where(e => e.tag == tag && (e.ev == "Loaded" || e.ev == "Stopped" || e.ev == "Retry" || e.ev == "Error" || e.ev == "Handler")).Reverse().Skip(1).FirstOrDefault().ev == "Loaded")
      Bad("c" + x.c.id + " DOUBLE-LOAD");
    if (n == "Started" && !x.k.IsPlaying)
      x.ev[^1] = (w.now, tag, "StartedStill");
    if (!x.k.IsLocal && x.k.SyncedState == PS.Starting && (int)x.k.Get("_syncedServerTimeMs") != 0)
      Bad("c" + x.c.id + " STARTING-WITH-TIME");
    if ((n is "Ready" or "Started" or "Time") && (x.k.Stopped || x.k.IsLoading) || (n is "Loaded" or "Retry") && x.k.Stopped && !x.k.IsError)
      Bad("c" + x.c.id + " STALE " + n);
    if (verbose)
      trace.Add($"{w.now - 100:0.00} c{x.c.id} {tag} {n} [{St(x)}]");
    if (!hooked && hook != null)
      hook(x, tag, n);
  }

  static bool Own(Cl x)
  {
    bool r = false;
    x.c.In(() => r = x.k.OwnsPlayback);
    return r;
  }

  void Op(Cl x, string o)
  {
    var k = x.k;
    if (verbose)
      trace.Add($"{w.now - 100:0.00} c{x.c.id} OP {o} [{St(x)}]");
    switch (o)
    {
      case "Stop":
        k.Stop();
        break;
      case "Pick":
        k.PlayTrack(T("X" + ++picked));
        break;
      case "Q0":
        k.PlayQueueTrack(0);
        break;
      case "Fwd":
        k.Forward();
        break;
      case "PL":
        k.PlayTrack(x.pl, 2);
        break;
      case "Reload":
        k.Reload();
        break;
      case "Pause":
        k.Pause();
        break;
      case "Play":
        k.Play();
        break;
      case "Seek":
        SeekTo(x, 12);
        break;
      case "SeekEnd":
        SeekTo(x, 200);
        break;
      case "DlyM":
        k.LocalDelay -= 0.1f;
        break;
      case "DlyP":
        k.LocalDelay += 0.1f;
        break;
      case "DlyMM":
        k.LocalDelay -= 1.5f;
        break;
      case "QAdd":
        x.q.AddTrack(T("add"));
        added = true;
        break;
      case "Loop":
        k.Loop = !k.Loop;
        break;
      case "Img":
        k.SetPlayerType(VideoPlayerType.ImageViewer);
        break;
      case "Own":
        k.TakeOwnership();
        break;
      case "Speed":
        k.Speed = 1.5f;
        break;
      case "End":
        k.SetTime(198.5f);
        break;
    }
  }

  void SeekTo(Cl x, float to)
  {
    var k = x.k;
    bool can = k.CanControl && (int)k.Get("_lastSetTimeFrame") != w.frame;
    var v = k.Get("_trackVersion");
    float dl = k.LocalDelay;
    k.SetTime(to);
    if (!can || s.local || !v.Equals(k.Get("_trackVersion")) || k.SyncedState == PS.Idle || k.SyncedState == PS.Starting)
      return;
    if (Math.Abs((float)k.Get("_syncedVideoTime") - Math.Clamp(to - dl, 0, 200)) > 0.7)
    {
      Bad("SEEK-LOST");
      if (verbose)
        trace.Add($"   !! want {to} delay {k.LocalDelay} got {k.Get("_syncedVideoTime")} {St(x)}");
    }
  }

  void Go(double sec)
  {
    double e = w.now + sec;
    while (w.now < e)
      w.Step();
  }

  public void Mixed()
  {
    var rnd = new Random(s.seed);
    string[] ops =
    {
      "Stop",
      "Pick",
      "Q0",
      "Fwd",
      "Reload",
      "Pause",
      "Play",
      "Seek",
      "QAdd",
      "Loop",
      "Img",
      "Own",
      "PL",
      "End",
      "Speed"
    };
    string[] evs =
    {
      "TexNull",
      "Track",
      "Stopped",
      "Ended",
      "Error",
      "Loaded",
      "Ready",
      "Started",
      "Played",
      "Paused",
      "Time",
      "Queue",
      "Owner"
    };
    var hooks = new List<(string, int, string, string)>();
    for (int i = rnd.Next(3); i > 0; i--)
      hooks.Add((evs[rnd.Next(evs.Length)], rnd.Next(cl.Count), rnd.Next(2) == 0 ? "P1" : "P2", ops[rnd.Next(12)]));
    int left = 4;
    hook = (x, tag, n) =>
    {
      if (left > 0)
        foreach (var h in hooks)
          if (h.Item1 == n && h.Item2 == x.c.id && h.Item3 == tag)
          {
            left--;
            hooked = true;
            Op(x, h.Item4);
            hooked = false;
            return;
          }
    };
    if (rnd.Next(4) == 0)
      fails = "X2";
    bool gone = false;
    int gap = calm ? 3 : rnd.Next(3);
    cl[0].c.In(() =>
    {
      if (s.queued)
        cl[0].q.AddTracks(new[] { T("Q1"), T("Q2") });
      if (s.inPl)
        cl[0].k.PlayTrack(cl[0].pl, 0);
      else
        cl[0].k.PlayTrack(T("A"));
    });
    for (int i = 0; i < 8; i++)
    {
      Go(gap == 3 ? 0.4 + rnd.NextDouble() * (rnd.Next(2) == 0 ? 1.5 : 7) : gap == 0 ? rnd.NextDouble() * 0.3 : gap == 1 ? rnd.NextDouble() * 2 : rnd.NextDouble() * 7);
      var x = cl[rnd.Next(cl.Count)];
      if (!gone && cl.Count > 2 && rnd.Next(12) == 0)
      {
        gone = true;
        Leave();
        continue;
      }

      x.c.In(() => Op(x, ops[rnd.Next(ops.Length)]));
    }

    Go(60);
    left = 0;
    Check();
  }

  public void NearEnd()
  {
    var rnd = new Random(s.seed);
    string[] ops =
    {
      "Stop",
      "Pick",
      "Q0",
      "Fwd",
      "Reload",
      "Pause",
      "Play",
      "Seek",
      "QAdd",
      "Own",
      "PL",
      "SeekEnd",
      "DlyM",
      "DlyP",
      "DlyMM",
      "Seek",
      "Play",
      "Pause",
      "DlyM"
    };
    string[] evs =
    {
      "Ended",
      "Played",
      "Paused",
      "Time",
      "Owner",
      "Stopped",
      "Started",
      "Ready"
    };
    var hooks = new List<(string, int, string, string)>();
    for (int i = rnd.Next(3); i > 0; i--)
      hooks.Add((evs[rnd.Next(evs.Length)], rnd.Next(cl.Count), rnd.Next(2) == 0 ? "P1" : "P2", ops[rnd.Next(ops.Length)]));
    int left = 3;
    cl[0].c.In(() =>
    {
      if (s.queued)
        cl[0].q.AddTracks(new[] { T("Q1"), T("Q2") });
      if (s.inPl)
        cl[0].k.PlayTrack(cl[0].pl, 0);
      else
        cl[0].k.PlayTrack(T("A"));
    });
    Go(8);
    cl[0].c.In(() => cl[0].k.SetTime(197.5f));
    Go(0.6);
    hook = (x, tag, n) =>
    {
      if (left > 0)
        foreach (var h in hooks)
          if (h.Item1 == n && h.Item2 == x.c.id && h.Item3 == tag)
          {
            left--;
            hooked = true;
            Op(x, h.Item4);
            hooked = false;
            return;
          }
    };
    for (int i = 0; i < 4; i++)
    {
      Go(0.3 + rnd.NextDouble() * 1.2);
      var x = cl[rnd.Next(cl.Count)];
      x.c.In(() => Op(x, ops[rnd.Next(ops.Length)]));
    }

    Go(60);
    left = 0;
    Check();
  }

  void Leave()
  {
    var o = cl.FirstOrDefault(Own);
    if (o == null)
      return;
    if (verbose)
      trace.Add($"{w.now - 100:0.00} c{o.c.id} LEAVES");
    cl.Remove(o);
    w.clients[o.c.id] = o.c;
    o.c.gone = true;
    var next = cl[0].c.id;
    w.At(w.now + 0.05, () =>
    {
      foreach (var kv in w.serverOwner.ToList())
        if (kv.Value == o.c.id)
        {
          w.serverOwner[kv.Key] = next;
          foreach (var c in w.clients)
            if (!c.gone)
            {
              var cc = c;
              w.At(w.now + 0.05, () => cc.OwnerIs(kv.Key, next));
            }
        }
    });
  }

  void Bad(string m) => bad.Add(m);

  // What each was told, which seeks their players were asked for, and what was shared, to compare two versions.
  public string Recorded() => string.Join("\t", cl.Select(x =>
    string.Join(" ", x.ev.Where(e => e.tag != "P1").Select(e => $"{e.t:0.00}:{e.ev}"))
    + "\tseeks " + string.Join(" ", x.vp.Select(v => "[" + string.Join(",", v.asked.Select(t => $"{t:0.00}")) + "]"))
    + $"\tshared {x.k.Get("_syncedVideoTime"):0.00} {x.k.SyncedState} {x.k.Get("_trackVersion")} history {x.h.TrackCount} queue {x.q.TrackCount}"));

  void Check()
  {
    foreach (var e in w.errors.Where(e => e != "RATE LIMIT").Distinct())
      Bad("EXC " + e);
    var own = cl.Where(Own).ToList();
    if (own.Count != 1)
      Bad("OWNERS " + own.Count);
    var ow = own.Count > 0 ? own[0] : cl[0];
    if (cl.Count > 1 && cl.Any(y => y.k.SyncedState != cl[0].k.SyncedState || Url(y) != Url(cl[0])))
      Bad("DIVERGED");
    foreach (var x in cl)
    {
      var k = x.k;
      string c = "c" + x.c.id + " ";
      bool err = k.IsError;
      if (k.SyncedState == PS.Idle)
      {
        if (!k.Stopped || k.IsLoading)
          Bad(c + "IDLE-BUT-RUNS");
        if (x.vp.Any(v => v.IsPlaying))
          Bad(c + "IDLE-BUT-VIDEO");
      }
      else if (!err)
      {
        if (k.IsLoading || k.Stopped)
          Bad(c + $"STUCK {k.SyncedState}" + (k.IsLoading ? " load" : " stop"));
        else if (k.SyncedState == PS.Starting)
          Bad(c + "STARTING");
        else if (k.SyncedState == PS.Playing && !k.IsPlaying)
          Bad(c + "PLAYING-BUT-STILL");
        else if (k.SyncedState == PS.Paused && k.IsPlaying)
          Bad(c + "PAUSED-BUT-PLAYS");
      }

      if (cl.Count > 1 && k.SyncedState == PS.Playing && cl.All(y => y.k.IsPlaying && y.k.Handler.Type != VideoPlayerType.ImageViewer) && cl.Any(y => Math.Abs((y.k.VideoTime - y.k.LocalDelay) - (cl[0].k.VideoTime - cl[0].k.LocalDelay)) > 1.2))
        Bad("TIME");
      foreach (var tg in new[]
      {
        "P1",
        "P2"
      })
      {
        bool pit = false;
        foreach (var e in x.ev.Where(e => e.tag == tg))
        {
          if (e.ev.StartsWith("Started") || e.ev == "Played")
            pit = true;
          if (e.ev is "Stopped" or "Ended")
            pit = false;
        }

        if (!err && k.SyncedState == PS.Playing && k.IsPlaying && !pit && k.Handler.Type != VideoPlayerType.ImageViewer)
          Bad(c + tg + " PITCH-OFF");
        string last = null, bel = "stop";
        foreach (var e in x.ev.Where(e => e.tag == tg || e.ev is "Loaded" or "Retry" or "Error" or "Ready"))
        {
          if (e.ev == "Stopped")
          {
            if (last == "Stopped")
              Bad(c + tg + " DOUBLE-STOP");
            last = "Stopped";
            bel = "stop";
          }
          else if (e.ev is "Loaded" or "Retry" or "Error" or "Started" or "Ready")
            last = e.ev;
          if (e.tag == tg && e.ev is "Played" or "Started")
            bel = "play";
          if (e.tag != tg)
            continue;
          if (e.ev == "Paused")
            bel = "pause";
          if (e.ev == "Ended")
            bel = "stop";
          if (e.ev == "Loaded")
            bel = "load";
        }

        if (!err)
        {
          if (k.SyncedState == PS.Playing && k.IsPlaying && bel != "play")
            Bad(c + tg + " BELIEVES " + bel);
          if (k.SyncedState == PS.Idle && bel != "stop")
            Bad(c + tg + " BELIEVES " + bel);
          if (k.SyncedState == PS.Paused && bel == "play")
            Bad(c + tg + " BELIEVES play");
        }
      }

      var hist = x.h.Tracks.Select(TrackUtils.GetTitle).ToList();
      if (cl.Count > 1 && !hist.SequenceEqual(cl[0].h.Tracks.Select(TrackUtils.GetTitle)))
        Bad("HIST-DIFF");
    }

    if (s.queued)
    {
      var seen = ow.q.Tracks.Select(TrackUtils.GetTitle).Concat(ow.h.Tracks.Select(TrackUtils.GetTitle)).Append(Url(ow)).ToList();
      foreach (var q in new[]
      {
        "Q1",
        "Q2"
      })
        if (!s.local && !seen.Contains(q))
          Bad("QUEUE-LOST " + q);
    }

    if (added && !s.local && !ow.q.Tracks.Select(TrackUtils.GetTitle).Concat(ow.h.Tracks.Select(TrackUtils.GetTitle)).Append(Url(ow)).Contains("add"))
      Bad("QUEUE-LOST add");
  }
}
