using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace Yamadev.YamaStream
{
  [DefaultExecutionOrder(-1200)]
  [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
  [DisallowMultipleComponent]
  public abstract class PlayerHandler : YamaPlayerBehaviour
  {
    [SerializeField] protected VideoPlayerType _type;
    [SerializeField] protected PlayerHandler _fallbackHandler;
    protected VRCUrl _loadedUrl = VRCUrl.Empty;
    protected float _speed = 1f;
    protected bool _loading;
    protected YamaPlayerListener _listener;

    public void SetListener(YamaPlayerListener listener)
    {
      _listener = listener;
    }

    public VideoPlayerType Type => _type;

    public PlayerHandler FallbackHandler => _fallbackHandler;

    public virtual VRCUrl LoadedUrl => _loadedUrl;

    public virtual bool IsValidTrack(object[] track)
    {
      return IsValidUrl(TrackUtils.GetUrl(track));
    }

    protected virtual bool IsValidUrl(VRCUrl url)
    {
      if (!Utilities.IsValid(url)) return false;
      string u = url.Get().ToLower();
      return u.StartsWith("http://") || u.StartsWith("https://");
    }

    public virtual bool IsLoading { get; }

    public virtual bool IsPlaying { get; }

    public virtual bool IsPaused { get; }

    // Whether the video loaded has started before. AVPro tells of it once.
    public virtual bool HasStarted { get; }
    // The video just ready took the place of one that got ready before it,
    // both for the last load: the track chosen before had yet to be ready then.
    public virtual bool TookPlace => false;
    // The length of the video that was here before this one, also when it was
    // the one of the track before, or 0 when nothing is known of it. The same
    // video loaded again leaves it as it is.
    public virtual float ReplacedLength => 0f;
    // No video had got ready for this URL before this one.
    public virtual bool OpenedFirst => true;
    // The video here may be the one of the track chosen before: a load has yet
    // to be answered, and its video would take the place of this one. Such an
    // answer is waited for until this time; 0 when none is to come.
    public virtual float GivesWayUntil => 0f;

    // The video is at its end, and plays no further until it is moved from there.
    public virtual bool AtEnd => false;
    // It was moved back from its end, and has not played since.
    public virtual bool MovedFromEnd => false;
    // Until then a move may be lost, and one by the shared time waits.
    public virtual float MovesLostUntil => 0f;
    // When a video that has just begun to play has to be placed once more, or
    // 0 for never.
    public virtual float PlaceAgainAt => 0f;
    // How long before its end a playing video is left to end by itself.
    public virtual float LastPictures => 0f;
    // The end just told was not taken: the video goes on as if it had none.
    public virtual void DropEnd() { }

    public virtual bool IsStopped { get; }

    public virtual bool IsError { get; }

    // What the last error was, beyond its VideoError, for the error details
    // a viewer can send in (issue #168). Empty when the backend says no more.
    public virtual string ErrorDetail => string.Empty;

    public virtual bool Loop { get; set; }

    public virtual float Speed { get; set; }

    public virtual bool IsReady { get; }

    public virtual int VideoWidth { get; }

    public virtual int VideoHeight { get; }

    public virtual float Time { get; set; }

    public virtual float Duration { get; }

    public virtual bool IsLive { get; }

    // The earliest time VRChat takes the next load of a video. It counts the
    // loads of all video players together, so the controller brings the time of
    // the one used before along to the one it loads on.
    public float LoadsFrom { get; set; }

    public virtual void PlayUrl(VRCUrl url) { }

    public virtual void LoadUrl(VRCUrl url) { }

    public virtual void LoadTrack(object[] track)
    {
      LoadUrl(TrackUtils.GetUrl(track));
    }

    public virtual void Play() { }

    public virtual void Pause() { }

    public virtual void Stop() { }

    public virtual Texture Texture { get; }

    public virtual int MaxResolution { get; set; }
  }
}