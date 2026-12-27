using NUnit.Framework;

namespace Yamadev.YamaStream.Editor.Tests
{
  // Pins which tracks count as YouTube's, and so are retried on AVPro only
  // (issue #384): by the URL, or by the provider VHub gives.
  public class YouTubeTrackTests
  {
    [TestCase("https://www.youtube.com/watch?v=x", true)]
    [TestCase("https://youtu.be/x", true)]
    [TestCase("https://www.youtube-nocookie.com/embed/x", true)]
    [TestCase("https://youtube-nocookie.com/embed/x", true)]
    [TestCase("https://WWW.YouTube-NoCookie.com/embed/x", true)]
    [TestCase("https://notyoutube-nocookie.com/embed/x", false)]
    [TestCase("https://youtube-nocookie.com.example.com/embed/x", false)]
    [TestCase("https://example.com/youtube-nocookie.com", false)]
    public void TellsYouTubeByItsHost(string url, bool expected)
    {
      Assert.AreEqual(expected, UrlUtils.IsYouTubeUrl(url));
    }

    [TestCase("youtube", TrackProviderUtils.ProviderYouTube)]
    [TestCase("niconico", TrackProviderUtils.ProviderUnknown)]
    [TestCase("", TrackProviderUtils.ProviderUnknown)]
    [TestCase(null, TrackProviderUtils.ProviderUnknown)]
    public void ReadsTheProviderVHubNames(string name, byte expected)
    {
      Assert.AreEqual(expected, TrackProviderUtils.GetProviderByName(name));
    }
  }
}
