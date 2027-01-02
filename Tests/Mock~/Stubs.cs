#pragma warning disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

public class World
{
  [ThreadStatic]
  public static World W;
  [ThreadStatic]
  public static Client Cur;
  public double now = 100;
  public int frame = 1000;
  public List<Client> clients = new();
  public Dictionary<string, int> serverOwner = new();
  public PriorityQueue<Action, (double, long)> net = new();
  long seq;
  public double Latency = 0.05;
  public List<string> errors = new();
  public Action stepped;
  public Func<string, double> Dur = s => 200;
  public void At(double t, Action a) => net.Enqueue(a, (t, seq++));
  // Ready and a delayed event due on the same frame can arrive in either order.
  public void Step(bool delayedFirst = false, double seconds = .02)
  {
    now += seconds;
    frame++;
    if (delayedFirst)
      foreach (var c in clients)
        if (!c.gone && !c.player.isSuspended) c.In(c.RunDelayed);
    while (net.TryPeek(out _, out var k) && k.Item1 <= now)
    {
      var a = net.Dequeue();
      Run(a);
    }

    foreach (var c in clients)
      if (!c.gone && !c.player.isSuspended)
        c.Step();
    stepped?.Invoke();
  }

  public void Run(Action a)
  {
    try
    {
      a();
    }
    catch (Exception e)
    {
      var x = e is TargetInvocationException ? e.InnerException : e;
      errors.Add(x.GetType().Name + " " + x.Message + " " + x.StackTrace?.Split('\n').FirstOrDefault()?.Trim());
    }
  }
}

public class Client
{
  public int id;
  public World w;
  public VRC.SDKBase.VRCPlayerApi player;
  public Dictionary<string, int> owner = new();
  public Dictionary<string, List<UdonSharp.UdonSharpBehaviour>> objs = new();
  public List<UdonSharp.UdonSharpBehaviour> all = new();
  public List<VRC.SDK3.Video.Components.Base.BaseVRCVideoPlayer> players = new();
  public Dictionary<string, int> booked = new();
  public List<(double t, int f, UdonSharp.UdonSharpBehaviour b, string ev)> delayed = new();
  public HashSet<string> dirty = new();
  public bool Hold;
  public double Lag;
  readonly Dictionary<string, double> due = new();
  public double Due(string o, double t)
  {
    due.TryGetValue(o, out var l);
    return due[o] = Math.Max(l, t + Lag);
  }

  public bool gone;
  public bool clogged;
  public int sentEvents;
  public int ownerClaims;
  public double eventDelay;
  public bool dropHeartbeats;
  public int dropEvents;
  public Action<string> log;
  public double lastLoad = -99;
  public Func<string, double> LoadTime = s => 2;
  public double Early;
  public Func<string, bool> Fails = s => false;
  // How long a video is for this client, where that differs from World.Dur.
  public Func<string, double> Dur;
  public void In(Action a)
  {
    var p = World.Cur;
    World.Cur = this;
    try
    {
      a();
    }
    finally
    {
      World.Cur = p;
    }
  }

  public void RunDelayed()
  {
    for (int i = 0; i < delayed.Count;)
    {
      var d = delayed[i];
      if (d.t <= w.now && d.f <= w.frame)
      {
        delayed.RemoveAt(i);
        w.Run(() => d.b.SendCustomEvent(d.ev));
        i = 0;
      }
      else
        i++;
    }
  }

  public void Step() => In(() =>
  {
    RunDelayed();
    foreach (var p in players)
      w.Run(p.Tick);
    foreach (var b in all)
      if (b.UpdateM != null)
        w.Run(() => b.SendCustomEvent("Update"));
    if (!Hold && w.frame % 4 == id % 4)
      foreach (var o in dirty.ToList())
      {
        dirty.Remove(o);
        Send(o);
      }
  });
  void Send(string o)
  {
    if (owner[o] != id)
      return;
    foreach (var b in objs[o])
    {
      w.Run(() => b.OnPreSerialization());
      var data = b.Synced.Select(f => Copy(f.GetValue(b))).ToArray();
      int idx = objs[o].IndexOf(b);
      w.At(w.now + w.Latency, () =>
      {
        if (w.serverOwner[o] != id)
          return;
        foreach (var c in w.clients)
          if (c != this)
          {
            var cc = c;
            w.At(cc.Due(o, w.now + w.Latency), () => cc.Receive(o, idx, data, id));
          }
      });
    }
  }

  static object Copy(object v) => v is Array a ? a.Clone() : v;
  void Receive(string o, int idx, object[] data, int from)
  {
    if (gone || owner[o] != from)
      return;
    In(() =>
    {
      var b = objs[o][idx];
      for (int i = 0; i < data.Length; i++)
      {
        var f = b.Synced[i];
        var cb = f.GetCustomAttribute<UdonSharp.FieldChangeCallbackAttribute>();
        var v = Copy(data[i]);
        if (cb != null)
        {
          if (!Equals(f.GetValue(b), v))
            b.GetProp(cb.Name).SetValue(b, v);
        }
        else
          f.SetValue(b, v);
      }

      b.OnDeserialization();
    });
  }

  public void SetOwner(string o)
  {
    if (owner[o] == id)
      return;
    if (o == "C") ownerClaims++;
    owner[o] = id;
    foreach (var b in objs[o])
      b.OnOwnershipTransferred(player);
    w.At(w.now + w.Latency, () =>
    {
      if (gone)
        return;
      w.serverOwner[o] = id;
      foreach (var c in w.clients)
      {
        var cc = c;
        w.At(w.now + w.Latency, () => cc.OwnerIs(o, id));
      }
    });
  }

  public void OwnerIs(string o, int who)
  {
    if (owner[o] == who || w.serverOwner[o] != who)
      return;
    owner[o] = who;
    In(() =>
    {
      foreach (var b in objs[o])
        b.OnOwnershipTransferred(w.clients[who].player);
    });
  }
}

namespace UnityEngine
{
  public class Object
  {
    public string name = "x";
    public Client client = World.Cur;
  }

  public class GameObject : Object
  {
    public bool activeSelf = true;
    public void SetActive(bool b)
    {
      activeSelf = b;
    }

    public List<object> comps = new();
  }

  public class Component : Object
  {
    public GameObject gameObject;
    public T GetComponent<T>()
      where T : class => gameObject?.comps.OfType<T>().FirstOrDefault();
    public T[] GetComponentsInChildren<T>()
      where T : class => gameObject.comps.OfType<T>().ToArray();
  }

  public class Behaviour : Component
  {
  }

  public class MonoBehaviour : Behaviour
  {
  }

  public class Texture : Object
  {
    public int width = 16, height = 9;
    public FilterMode filterMode;
    public TextureWrapMode wrapMode;
  }

  public class Texture2D : Texture
  {
  }

  public class RenderTexture : Texture
  {
    public void Release()
    {
    }
  }

  public class Material : Object
  {
    public Texture GetTexture(string n) => null;
    public void SetTexture(string n, Texture t)
    {
    }
  }

  public class MaterialPropertyBlock
  {
    public Texture tex;
    public void SetInt(string n, int v)
    {
    }

    public void SetFloat(string n, float v)
    {
    }

    public void SetTexture(string n, Texture t)
    {
      tex = t;
    }

    public Texture GetTexture(string n) => tex;
  }

  public class Renderer : Component
  {
    public Material sharedMaterial = new();
    public VRC.SDK3.Video.Components.Base.BaseVRCVideoPlayer vp;
    public void GetPropertyBlock(MaterialPropertyBlock b)
    {
      b.tex = vp != null && vp.IsReady ? vp.tex : null;
    }

    public void SetPropertyBlock(MaterialPropertyBlock b, int i)
    {
    }
  }

  public class Animator : Behaviour
  {
    public void Rebind()
    {
    }

    public void SetFloat(string n, float v)
    {
      if (n == "Speed")
        speed = v;
    }

    public float speed = 1;
    public void Update(float f)
    {
    }
  }

  public class AudioSource : Behaviour
  {
    public float volume, pitch;
    public bool mute;
  }

  public enum FilterMode
  {
    Bilinear
  }

  public enum TextureWrapMode
  {
    Clamp
  }

  public enum RenderTextureFormat
  {
    ARGB64
  }

  public enum RenderTextureReadWrite
  {
    sRGB
  }

  public static class Time
  {
    public static float time => (float)World.W.now;
    public static float realtimeSinceStartup => time;
    public static int frameCount => World.W.frame;
  }

  public static class Mathf
  {
    public static int RoundToInt(float a) => (int)Math.Round(a);
    public static float Max(float a, float b) => Math.Max(a, b);
    public static int Max(int a, int b) => Math.Max(a, b);
    public static float Min(float a, float b) => a < b ? a : b;
    public static int Min(int a, int b) => Math.Min(a, b);
    public static float Clamp(float a, float b, float c) => a < b ? b : a > c ? c : a;
    public static float Clamp01(float a) => Clamp(a, 0, 1);
    public static float Abs(float a) => Math.Abs(a);
  }

  public static class Debug
  {
    public static void Log(object o) => L("", o);
    public static void LogWarning(object o) => L("W ", o);
    public static void LogError(object o) => L("E ", o);
    static void L(string p, object o)
    {
      World.Cur?.log?.Invoke(p + o);
    }
  }

  [AttributeUsage(AttributeTargets.All)]
  public class SerializeFieldAttribute : Attribute
  {
  }

  public class HideInInspectorAttribute : Attribute
  {
  }

  public class RangeAttribute : Attribute
  {
    public RangeAttribute(float a, float b)
    {
    }
  }

  [AttributeUsage(AttributeTargets.All, AllowMultiple = true)]
  public class RequireComponent : Attribute
  {
    public RequireComponent(Type t)
    {
    }
  }

  public class DefaultExecutionOrder : Attribute
  {
    public DefaultExecutionOrder(int i)
    {
    }
  }

  public class DisallowMultipleComponent : Attribute
  {
  }
}

namespace UnityEngine.Serialization
{
  [AttributeUsage(AttributeTargets.All, AllowMultiple = true)]
  public class FormerlySerializedAsAttribute : Attribute
  {
    public FormerlySerializedAsAttribute(string s)
    {
    }
  }
}

namespace UnityEngine.UI
{
  public class RawImage : UnityEngine.Behaviour
  {
    public UnityEngine.Texture texture;
  }
}

namespace UdonSharp
{
  public enum BehaviourSyncMode
  {
    None,
    Manual,
    NoVariableSync
  }

  public class UdonBehaviourSyncModeAttribute : Attribute
  {
    public UdonBehaviourSyncModeAttribute(BehaviourSyncMode m)
    {
    }
  }

  public class UdonSyncedAttribute : Attribute
  {
  }

  public class FieldChangeCallbackAttribute : Attribute
  {
    public string Name;
    public FieldChangeCallbackAttribute(string s)
    {
      Name = s;
    }
  }

  public abstract class UdonSharpBehaviour : UnityEngine.MonoBehaviour
  {
    const BindingFlags BF = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
    static System.Collections.Concurrent.ConcurrentDictionary<(Type, string), MethodInfo> mc = new();
    static System.Collections.Concurrent.ConcurrentDictionary<Type, FieldInfo[]> sc = new();
    public FieldInfo[] Synced;
    public MethodInfo UpdateM;
    public UdonSharpBehaviour()
    {
      Synced = sc.GetOrAdd(GetType(), k =>
      {
        var l = new List<FieldInfo>();
        for (var t = k; t != null; t = t.BaseType)
          l.AddRange(t.GetFields(BF).Where(f => f.IsDefined(typeof(UdonSyncedAttribute))));
        return l.ToArray();
      });
      UpdateM = Find("Update");
    }

    public PropertyInfo GetProp(string n)
    {
      for (var t = GetType(); t != null; t = t.BaseType)
      {
        var p = t.GetProperty(n, BF);
        if (p != null)
          return p;
      }

      throw new Exception(n);
    }

    public MethodInfo Find(string n) => mc.GetOrAdd((GetType(), n), k =>
    {
      for (var t = k.Item1; t != null; t = t.BaseType)
      {
        var m = t.GetMethods(BF).FirstOrDefault(x => x.Name == n && x.GetParameters().Length == 0);
        if (m != null)
          return m;
      }

      return null;
    });
    public void Set(string n, object v)
    {
      for (var t = GetType(); t != null; t = t.BaseType)
      {
        var f = t.GetField(n, BF);
        if (f != null)
        {
          f.SetValue(this, v);
          return;
        }
      }

      throw new Exception(n);
    }

    public object Get(string n)
    {
      for (var t = GetType(); t != null; t = t.BaseType)
      {
        var f = t.GetField(n, BF);
        if (f != null)
          return f.GetValue(this);
      }

      throw new Exception(n);
    }

    public void SendCustomEvent(string n)
    {
      var m = Find(n);
      if (m != null)
        m.Invoke(this, BindingFlags.DoNotWrapExceptions, null, null, null);
    }

    public void SendCustomEventDelayedSeconds(string n, float s, VRC.Udon.Common.Enums.EventTiming t = 0)
    {
      client.booked[n] = client.booked.GetValueOrDefault(n) + 1;
      client.delayed.Add((World.W.now + Math.Max(0, s - client.Early), World.W.frame + 1, this, n));
    }

    public void SendCustomEventDelayedFrames(string n, int f, VRC.Udon.Common.Enums.EventTiming t = 0) => client.delayed.Add((0, World.W.frame + Math.Max(1, f), this, n));
    public void SendCustomNetworkEvent(VRC.Udon.Common.Interfaces.NetworkEventTarget target, string name, params object[] args)
    {
      var w = client.w;
      if (client.dropHeartbeats && name == "PlaybackOwnerAlive" &&
          VRC.SDK3.UdonNetworkCalling.NetworkCalling.CallingPlayer == null) return;
      client.sentEvents++;
      if (client.dropEvents > 0) { client.dropEvents--; return; }
      string o = gameObject.name;
      int index = client.objs[o].IndexOf(this);
      foreach (var peer in w.clients)
      {
        if (target == VRC.Udon.Common.Interfaces.NetworkEventTarget.Owner ? peer.id != client.owner[o] : peer == client) continue;
        w.At(w.now + 2 * w.Latency + client.eventDelay, () =>
        {
          if (peer.gone || peer.player.isSuspended) return;
          peer.In(() =>
          {
            VRC.SDK3.UdonNetworkCalling.NetworkCalling.CallingPlayer = client.player;
            try { GetType().GetMethod(name).Invoke(peer.objs[o][index], args); }
            finally { VRC.SDK3.UdonNetworkCalling.NetworkCalling.CallingPlayer = null; }
          });
        });
      }
    }
    public void RequestSerialization()
    {
      if (client.owner[gameObject.name] == client.id)
        client.dirty.Add(gameObject.name);
    }

    public virtual void OnPreSerialization()
    {
    }

    public virtual void OnDeserialization()
    {
    }

    public virtual void OnPostSerialization(VRC.Udon.Common.SerializationResult r)
    {
    }

    public virtual void OnOwnershipTransferred(VRC.SDKBase.VRCPlayerApi p)
    {
    }
    public virtual void OnPlayerJoined(VRC.SDKBase.VRCPlayerApi p) { }
    public virtual void OnPlayerLeft(VRC.SDKBase.VRCPlayerApi p) { }
    public virtual void OnPlayerSuspendChanged(VRC.SDKBase.VRCPlayerApi p) { }

    public virtual void OnVideoReady()
    {
    }

    public virtual void OnVideoStart()
    {
    }

    public virtual void OnVideoEnd()
    {
    }

    public virtual void OnVideoLoop()
    {
    }

    public virtual void OnVideoError(VRC.SDK3.Components.Video.VideoError e)
    {
    }

    public virtual void OnImageLoadSuccess(VRC.SDK3.Image.IVRCImageDownload r)
    {
    }

    public virtual void OnImageLoadError(VRC.SDK3.Image.IVRCImageDownload r)
    {
    }
  }
}

namespace VRC.SDKBase
{
  public class VRCPlayerApi
  {
    public int playerId;
    public bool isSuspended;
    public bool isLocal => this == World.Cur.player;
    public static int GetPlayerCount() => World.W.clients.Count(c => !c.gone);
    public static VRCPlayerApi[] GetPlayers(VRCPlayerApi[] players)
    {
      int i = 0;
      foreach (var c in World.W.clients)
        if (!c.gone) players[i++] = c.player;
      return players;
    }
    public bool isInstanceOwner, isMaster;
    public bool IsUserInVR() => false;
  }

  public class VRCUrl
  {
    string u;
    public VRCUrl(string s)
    {
      u = s;
    }

    public string Get() => u;
    public static readonly VRCUrl Empty = new("");
    public override bool Equals(object o) => o is VRCUrl v && v.u == u;
    public override int GetHashCode() => u.GetHashCode();
  }

  public static class Utilities
  {
    public static bool IsValid(object o) => o != null;
  }

  public static class VRCGraphics
  {
    public static void Blit(UnityEngine.Texture a, UnityEngine.RenderTexture b, UnityEngine.Material m)
    {
    }
  }

  public static class VRCRenderTexture
  {
    public static UnityEngine.RenderTexture GetTemporary(int a, int b, int c, UnityEngine.RenderTextureFormat d, UnityEngine.RenderTextureReadWrite e, int f) => new()
    {
      width = a,
      height = b
    };
  }

  public static class Networking
  {
    public static VRCPlayerApi LocalPlayer => World.Cur.player;
    public static bool IsNetworkSettled => true;
    public static bool IsClogged => World.Cur.clogged;
    public static VRCPlayerApi GetOwner(UnityEngine.GameObject g) => World.W.clients[World.Cur.owner[g.name]].player;
    public static bool IsOwner(VRCPlayerApi p, UnityEngine.GameObject g) => GetOwner(g) == p;

    public static bool IsOwner(UnityEngine.GameObject g) => World.Cur.owner[g.name] == World.Cur.id;
    public static void SetOwner(VRCPlayerApi p, UnityEngine.GameObject g) => World.Cur.SetOwner(g.name);
    public static int GetServerTimeInMilliseconds() => (int)(World.W.now * 1000);
    public static double GetServerTimeInSeconds() => World.W.now;
    public static double CalculateServerDeltaTime(double a, double b) => a - b;
  }
}

namespace VRC.Udon.Common
{
  public struct SerializationResult
  {
    public bool success;
    public int byteCount;
  }
}

namespace VRC.Udon.Common.Enums
{
  public enum EventTiming
  {
    Update,
    LateUpdate
  }
}

namespace VRC.Udon.Common.Interfaces
{
  public enum NetworkEventTarget { Owner, Others }
  public interface IUdonEventReceiver
  {
  }
}

namespace VRC.SDK3.UdonNetworkCalling
{
  public class NetworkCallableAttribute : Attribute
  {
    public NetworkCallableAttribute(int maxEventsPerSecond) { }
  }
  public static class NetworkCalling
  {
    [ThreadStatic] public static VRC.SDKBase.VRCPlayerApi CallingPlayer;
  }
}

namespace VRC.SDK3.Components.Video
{
  public enum VideoError
  {
    Unknown,
    InvalidURL,
    AccessDenied,
    PlayerError,
    RateLimited
  }
}

namespace VRC.SDK3.Image
{
  public enum VRCImageDownloadError
  {
    Unknown,
    InvalidURL,
    AccessDenied,
    InvalidImage,
    DownloadError,
    TooManyRequests
  }

  public interface IVRCImageDownload
  {
    VRC.SDKBase.VRCUrl Url { get; }

    UnityEngine.Texture2D Result { get; }

    VRCImageDownloadError Error { get; }

    string ErrorMessage { get; }
  }

  public class Dl : IVRCImageDownload
  {
    public VRC.SDKBase.VRCUrl Url { get; set; }
    public UnityEngine.Texture2D Result { get; set; }
    public VRCImageDownloadError Error { get; set; }
    public string ErrorMessage { get; set; } = "e";
  }

  public class VRCImageDownloader
  {
    bool dead;
    public void Dispose()
    {
      dead = true;
    }

    public IVRCImageDownload DownloadImage(VRC.SDKBase.VRCUrl url, UnityEngine.Material m, object r, object i = null)
    {
      var b = (UdonSharp.UdonSharpBehaviour)r;
      var c = b.client;
      var w = World.W;
      var d = new Dl
      {
        Url = url,
        Result = new()
      };
      w.At(w.now + 1.0 + c.id * 0.3, () =>
      {
        if (dead)
          return;
        c.In(() =>
        {
          if (c.Fails(url.Get()))
          {
            d.Error = VRCImageDownloadError.DownloadError;
            b.OnImageLoadError(d);
          }
          else
            b.OnImageLoadSuccess(d);
        });
      });
      return d;
    }
  }
}

namespace VRC.SDK3.Video.Components.Base
{
  public class BaseVRCVideoPlayer : UnityEngine.Behaviour
  {
    public UdonSharp.UdonSharpBehaviour h;
    public UnityEngine.Animator an;
    public UnityEngine.Texture tex = new UnityEngine.Texture2D();
    // Another video asked for while one loads: both answer, as in VRChat. Otherwise only the last one does.
    public static bool Overlap;
    // Frames from Play until the start is told, and whether it is told at each Play, as by Unity Video Player.
    public static int StartF;
    public static bool StartEach;
    int startLeft;
    bool ip;
    public bool IsPlaying { get => ip; set => ip = value; }

    public bool IsReady, Loop;
    public int VideoWidth = 16, VideoHeight = 9;
    double pos, dur;
    bool started, startSoon, ended;
    bool atEnd;
    double movedAt = -9;
    // Unity Video Player, once it has ended: DropEnd: a seek is dropped when Play follows at once.
    // Again: the end is told again a frame after it is played, and it plays on (1) or stands (2), againLeft times.
    public static bool DropEnd;
    public static int Again;
    public int againLeft;
    int again = -1;
    public int ends;
    bool Uni => (Stands || DropEnd || Again > 0) && (Yamadev.YamaStream.VideoPlayerType)h.Get("_type") == Yamadev.YamaStream.VideoPlayerType.UnityVideoPlayer;

    int gen;
    public string url = "";
    public double At => pos;

    // Frames a seek takes, and frames the video stands still after it.
    public static int SeekF, StallF;

    // Seconds a video takes to open once its load is answered: the one before is gone, and nothing is ready yet.
    // AVPro, played meanwhile, plays it once it is open, and never tells that it is ready.
    public static double OpenT;
    bool opening, playedOpening;

    public Queue<double> todo = new();
    int seekLeft;
    public int stall;
    public void Shift(double d) => pos += d;
    public List<float> asked = new();
    public int urlsAsked;
    public float GetTime() => (float)pos;
    public float GetDuration() => IsReady ? (float)dur : 0;
    // Unity Video Player, moved among its last pictures while it shows them, stands there and tells no end.
    public static bool Stands;
    bool stands;
    public void SetTime(float t)
    {
      if (!IsReady)
        return;
      movedAt = World.W.now;
      asked.Add(t);
      stands = Stands && Uni && IsPlaying && pos >= dur - 0.034 && t >= dur - 0.034;
      if (SeekF > 0 || todo.Count > 0)
      {
        if (todo.Count == 0)
          seekLeft = SeekF;
        todo.Enqueue(Math.Min(Math.Max(0, t), dur));
        return;
      }

      pos = Math.Min(Math.Max(0, t), dur);
      ended = false;
    }

    public void PlayURL(VRC.SDKBase.VRCUrl u) => LoadURL(u);
    public void LoadURL(VRC.SDKBase.VRCUrl u)
    {
      urlsAsked++;
      var w = World.W;
      if (w.now - client.lastLoad < 5.0)
      {
        w.errors.Add("RATE LIMIT");
        h.OnVideoError(VRC.SDK3.Components.Video.VideoError.RateLimited);
        return;
      }

      client.lastLoad = w.now;
      int g = ++gen;
      IsReady = IsPlaying = false;
      string s = u.Get();
      double lt = client.LoadTime(s);
      if (Overlap && lt < 0)
        return;
      w.At(w.now + lt, () => client.In(() =>
      {
        if (!Overlap && g != gen)
          return;
        IsPlaying = false;
        if (client.Fails(s))
        {
          h.OnVideoError(VRC.SDK3.Components.Video.VideoError.PlayerError);
          return;
        }

        url = s;
        IsReady = true;
        stands = false;
        pos = 0;
        atEnd = false;
        todo.Clear();
        dur = (client.Dur ?? client.w.Dur)(s);
        started = ended = startSoon = false;
        if (OpenT <= 0)
        {
          h.OnVideoReady();
          return;
        }

        IsReady = playedOpening = false;
        opening = true;
        w.At(w.now + OpenT, () => client.In(() =>
        {
          if (!opening)
            return;
          opening = false;
          IsReady = true;
          if (playedOpening && !Uni0) Play();
          else h.OnVideoReady();
        }));
      }));
    }

    bool Uni0 => (Yamadev.YamaStream.VideoPlayerType)h.Get("_type") == Yamadev.YamaStream.VideoPlayerType.UnityVideoPlayer;

    public void Play()
    {
      if (opening) playedOpening = true;
      if (!IsReady || ip)
        return;
      if (atEnd && Uni)
      {
        if (Again > 0 && againLeft > 0)
        {
          againLeft--;
          again = 1;
        }

        if (DropEnd && World.W.now - movedAt < 0.1)
        {
          todo.Clear();
          pos = 0;
          ended = false;
        }
      }

      if (Stands && Uni && started && pos >= dur - 0.034)
      {
        pos = 0;
        ended = false;
      }

      atEnd = false;
      IsPlaying = true;
      if (!started || StartEach)
      {
        startSoon = true;
        startLeft = started ? 0 : StartF;
      }
    }

    public void Pause()
    {
      IsPlaying = false;
    }

    public void Stop()
    {
      stands = opening = false;
      IsPlaying = IsReady = false;
      pos = 0;
      startSoon = false;
    }

    public void Tick()
    {
      if (!IsReady)
        return;
      if (again >= 0 && again-- == 0)
      {
        if (Again == 2)
        {
          IsPlaying = false;
          atEnd = true;
        }

        ends++;
        h.OnVideoEnd();
        return;
      }

      if (startSoon && ip)
      {
        if (startLeft-- > 0)
          return;
        startSoon = false;
        started = true;
        h.OnVideoStart();
      }

      if (todo.Count > 0)
      {
        if (--seekLeft <= 0)
        {
          pos = todo.Dequeue();
          ended = false;
          seekLeft = SeekF;
          if (todo.Count == 0)
            stall = StallF;
        }

        return;
      }

      if (stall > 0)
      {
        if (IsPlaying)
          stall--;
        return;
      }

      if (!IsPlaying || stands)
        return;
      pos += 0.02 * (an?.speed ?? 1);
      if (pos < dur)
      {
        ended = false;
        return;
      }

      if (Loop)
      {
        pos = 0;
        h.OnVideoLoop();
        return;
      }

      pos = dur;
      IsPlaying = false;
      atEnd = true;
      if (!ended)
      {
        ended = true;
        ends++;
        h.OnVideoEnd();
      }
    }
  }
}
