using UnityEngine;

// What TimelineSync needs of Unity's Timeline, and of the base class of the modules.
namespace UnityEngine.Playables
{
  public enum PlayState
  {
    Paused,
    Playing
  }

  public class PlayableDirector : Behaviour
  {
    public bool enabled = true;
    // Longer than every video here.
    public double duration => 1e6;
    double t0, since, pd;
    long pf = -1;
    public double time
    {
      get => on ? t0 + World.W.now - since : t0;
      set
      {
        double d = drawn;
        t0 = value;
        since = World.W.now;
        pd = d;
        pf = World.W.frame;
      }
    }

    public double drawn => on && World.W.frame != pf ? time : pd;

    public bool on;
    public PlayState state => on ? PlayState.Playing : PlayState.Paused;

    public void Play()
    {
      if (!on)
      {
        since = World.W.now;
        on = true;
        pf = World.W.frame;
      }
    }

    public void Pause()
    {
      double d = drawn;
      t0 = time;
      on = false;
      pd = d;
    }

    public void Stop()
    {
      t0 = time;
      on = false;
      pd = 0;
    }

    public void Evaluate()
    {
      pd = time;
      pf = World.W.frame;
    }
  }
}

namespace Yamadev.YamaStream
{
  public abstract class YamaPlayerModule : YamaPlayerListener
  {
    public Controller _controller;
    public virtual void Start()
    {
      _controller.AddListener(this);
    }
  }
}
