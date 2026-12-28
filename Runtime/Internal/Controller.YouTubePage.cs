using VRC.SDK3.Data;
using VRC.SDK3.StringLoading;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

namespace Yamadev.YamaStream
{
  // Why a YouTube video will not play, read from its page once it has failed
  // (issue #401). Udon is told only PlayerError, so a video that no retry can
  // play -- for Music Premium's members, removed, age-restricted -- was tried
  // five more times and then failed without a reason.
  //
  // Each player reads the page for themselves, as each loads the video. The
  // retries do not wait for it, and go on as before unless the page says for
  // certain that the video cannot be played.
  public partial class Controller
  {
    // None can be a translation key.
    private const string YouTubePageAsked = "asked";
    private const string YouTubePageUnclear = "unclear";
    // Still being read, but asked for before the video got ready.
    private const string YouTubePageOutdated = "outdated";

    // What the page of a URL said: a translation key when the video cannot be
    // played, empty when it can, or one of the three above. A URL in it is not
    // read again.
    private DataDictionary _youTubePages = new DataDictionary();

    // A Player Error has come since the track was chosen or loaded again. A
    // page alone does not end the tries: another error, such as the rate
    // limit, says nothing of the video. It holds through the retries and after
    // the last, as the page may come later than either.
    private bool _hadPlayerError;

    // The URL whose video got ready since the track was chosen, or empty. It
    // plays, whatever its page says. That holds only until the next choice, as
    // the player does not say which video is ready: it may have been the one
    // chosen before.
    private string _playedUrl = string.Empty;

    // The translation key of why this video cannot be played however often it
    // is tried, or empty when that is not known. Once it is known it holds
    // whatever the error of a later try, so that the page and that error give
    // the same end in either order.
    public string UnplayableReason
    {
      get
      {
        if (!_hadPlayerError || !string.IsNullOrEmpty(_playedUrl)) return string.Empty;
        string state = GetYouTubePage(TrackUtils.GetUrl(Track).Get());
        return state == YouTubePageAsked || state == YouTubePageUnclear || state == YouTubePageOutdated ? string.Empty : state;
      }
    }

    private string GetYouTubePage(string url)
    {
      if (string.IsNullOrEmpty(url)) return string.Empty;
      return _youTubePages.TryGetValue(url, TokenType.String, out var state) ? state.String : string.Empty;
    }

    // From a module too, which reads the page for the title: the page is then
    // not read a second time. What an earlier reading said holds until then.
    public void MarkYouTubePageAsked(string url)
    {
      if (YouTubePageParser.CanRead(url) && !_youTubePages.ContainsKey(url)) _youTubePages.SetValue(url, YouTubePageAsked);
    }

    // response is null when the page could not be read. What is known for
    // certain already stays: a page read twice, by a module too, may not load
    // the second time.
    public void SetYouTubePage(string url, DataDictionary response)
    {
      if (!YouTubePageParser.CanRead(url)) return;
      string known = GetYouTubePage(url);
      bool current = TrackUtils.GetUrl(Track).Get() == url;
      if (known == YouTubePageOutdated)
      {
        _youTubePages.Remove(url);
        if (current && _hadPlayerError) ReadYouTubePage();
        return;
      }
      if (_youTubePages.ContainsKey(url) && known != YouTubePageAsked && known != YouTubePageUnclear) return;
      string reason = YouTubePageParser.GetUnplayableReason(response);
      _youTubePages.SetValue(url, string.IsNullOrEmpty(reason) && !YouTubePageParser.IsPlayable(response) ? YouTubePageUnclear : reason);
      if (!current || string.IsNullOrEmpty(UnplayableReason)) return;

      // A try already loading goes on, and is the last if it fails too.
      if (_retryWaiting)
      {
        PrintLog($"Retry cancelled: YouTube's page says the video cannot be played ({UnplayableReason}).");
        KeepError();
      }
      else if (_errorStays) SendCustomVideoEvent(RetryChangedEvent);
    }

    // Not in the editor: without AVPro every YouTube video fails there, which
    // says nothing of the video, and on the oldest SDK the package takes a
    // string download throws in Play, which would stop the Controller.
    private void ReadYouTubePage()
    {
      VRCUrl url = TrackUtils.GetUrl(Track);
#if !UNITY_EDITOR
      if (!YouTubePageParser.CanRead(url.Get()) || _youTubePages.ContainsKey(url.Get())) return;
      MarkYouTubePageAsked(url.Get());
      VRCStringDownloader.LoadUrl(url, (IUdonEventReceiver)this);
#endif
    }

    // As a track is chosen. A page that said nothing for certain -- YouTube
    // asked whether a bot reads it, or it did not load -- may do so this time.
    // One read before its video got ready is read again if it fails, and what
    // still comes of it is not taken.
    private void ForgetYouTubePages()
    {
      if (GetYouTubePage(_playedUrl) == YouTubePageAsked) _youTubePages.SetValue(_playedUrl, YouTubePageOutdated);
      else if (GetYouTubePage(_playedUrl) != YouTubePageOutdated) _youTubePages.Remove(_playedUrl);
      _playedUrl = string.Empty;
      string url = TrackUtils.GetUrl(Track).Get();
      if (GetYouTubePage(url) == YouTubePageUnclear) _youTubePages.Remove(url);
    }

    private void NoteYouTubePlayed()
    {
      string url = TrackUtils.GetUrl(Track).Get();
      if (YouTubePageParser.CanRead(url)) _playedUrl = url;
    }

    public override void OnStringLoadSuccess(IVRCStringDownload result)
    {
      SetYouTubePage(result.Url.Get(), YouTubePageParser.GetPlayerResponse(result.Result));
    }

    public override void OnStringLoadError(IVRCStringDownload result)
    {
      PrintLog($"Could not read YouTube's page: {result.ErrorCode} {result.Error}");
      SetYouTubePage(result.Url.Get(), null);
    }
  }
}
