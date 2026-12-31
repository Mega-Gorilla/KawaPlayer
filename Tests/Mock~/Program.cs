using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using VRC.SDK3.Video.Components.Base;

// Runs the scenes and the random runs. README.md says how, and what each one checks.
class Program
{
  static readonly Dictionary<string, Action<Case>> Scenes = Case.All();
  static readonly string[] Mixes = { "calm", "late", "mixed" };

  static bool stands;
  static int show = -1;
  static string record;

  static int Main(string[] args)
  {
    var words = new List<string>();
    for (int i = 0; i < args.Length; i++)
      switch (args[i])
      {
        case "--stands": stands = true; break;
        case "--show": show = int.Parse(args[++i]); break;
        case "--record": record = args[++i]; break;
        default: words.Add(args[i]); break;
      }

    var known = Scenes.Keys.Concat(Mixes).ToArray();
    string name = words.FirstOrDefault() ?? "all";
    if (name != "all" && !known.Contains(name))
    {
      Console.WriteLine("Mock [all|<name>] [<runs>] [<first>] [--stands] [--show <run>] [--record <folder>]");
      Console.WriteLine("Names: " + string.Join(" ", known));
      return 2;
    }

    int n = words.Count > 1 ? int.Parse(words[1]) : 300, from = words.Count > 2 ? int.Parse(words[2]) : 0;
    if (show >= 0) (from, n) = (show, 1);
    int bad = 0;
    foreach (string x in name == "all" ? known : new[] { name })
      bad += Mixes.Contains(x) ? Mix(x, from, n) : Scene(x, from, n);
    Console.WriteLine(bad == 0 ? "ok" : $"{bad} checks failed");
    return bad == 0 ? 0 : 1;
  }

  static int Scene(string name, int from, int n)
  {
    var tally = new Tally();
    var lines = new List<string>();
    int salt = name.Aggregate(0, (x, c) => (x * 31 + c) % 9973);
    for (int seed = from; seed < from + n; seed++)
    {
      BaseVRCVideoPlayer.Overlap = true;
      BaseVRCVideoPlayer.Stands = stands;
      BaseVRCVideoPlayer.OpenT = 0;
      BaseVRCVideoPlayer.DropEnd = name is "f16" or "f17";
      BaseVRCVideoPlayer.Again = name == "f17" ? 1 + seed % 2 : 0;
      var c = new Case(tally, seed, salt);
      Scenes[name](c);
      c.End(seed == show);
      lines.Add($"{seed}\t{c.Recorded()}");
    }

    Save(name, lines);
    return tally.Print(name, show < 0);
  }

  // Random operations of two or three people. A player that is asked for another video answers for the last one only.
  static int Mix(string name, int from, int n)
  {
    BaseVRCVideoPlayer.Overlap = BaseVRCVideoPlayer.DropEnd = false;
    BaseVRCVideoPlayer.Stands = stands;
    BaseVRCVideoPlayer.Again = BaseVRCVideoPlayer.SeekF = BaseVRCVideoPlayer.StallF = BaseVRCVideoPlayer.StartF = BaseVRCVideoPlayer.NoticeF = 0;
    BaseVRCVideoPlayer.OpenT = 0;
    BaseVRCVideoPlayer.StartEach = false;
    var bad = new ConcurrentBag<(int seed, string what)>();
    var lines = new ConcurrentDictionary<int, string>();
    Parallel.For(from, from + n, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2) }, i =>
    {
      var r = new Run(new Sc
      {
        seed = i,
        people = i % 5 == 0 ? 1 : 2 + i % 2,
        local = i % 10 == 0,
        delay = i % 7 == 0 ? 1 : i % 7 == 1 ? -1 : 0,
        queued = i % 3 != 0,
        inPl = i % 4 == 0,
        fwd = i % 6 == 0 ? -1 : i % 6 == 1 ? 0 : 2
      })
      {
        verbose = i == show,
        calm = name == "calm"
      };
      try
      {
        if (name == "late") r.NearEnd();
        else r.Mixed();
      }
      catch (Exception e)
      {
        r.bad.Add($"HARNESS {e.GetType().Name} {e.StackTrace?.Split('\n')[0]}");
      }

      foreach (var x in r.trace) Console.WriteLine(x);
      foreach (var x in r.bad.Distinct()) bad.Add((i, x));
      lines[i] = r.Recorded();
    });
    Save(name, lines.OrderBy(x => x.Key).Select(x => $"{x.Key}\t{x.Value}"));
    foreach (var g in bad.GroupBy(x => Regex.Replace(x.what, "^c[0-9] (P[12] )?|(?<=QUEUE-LOST).*", "")).OrderBy(x => x.Key))
    {
      var seeds = g.Select(x => x.seed).Distinct().OrderBy(x => x).ToList();
      Console.WriteLine($"{name}: {g.Key}: {seeds.Count} / {n}   seed {string.Join(",", seeds.Take(6))}");
    }

    // Two people who operate within the time it takes to reach each other can end up with other lists: that is known.
    return bad.Where(x => !Regex.IsMatch(x.what, "^(HIST-DIFF|QUEUE-LOST)")).Select(x => x.seed).Distinct().Count();
  }

  static void Save(string name, IEnumerable<string> lines)
  {
    if (record == null) return;
    Directory.CreateDirectory(record);
    File.WriteAllLines(Path.Combine(record, name + ".txt"), lines);
  }
}
