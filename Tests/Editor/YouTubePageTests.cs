using NUnit.Framework;

namespace Yamadev.YamaStream.Editor.Tests
{
  // Pins what a YouTube page has to say for the retries to be given up
  // (issue #401), and that anything else leaves them alone.
  public class YouTubePageTests
  {
    private static string Page(string status, string details = "\"videoDetails\":{\"title\":\"A title\"}") =>
      "<script>var ytInitialPlayerResponse = {\"playabilityStatus\":" + status + "," + details + "};var meta = {};</script>";

    [TestCase("{\"status\":\"OK\",\"playableInEmbed\":true}", "", true)]
    [TestCase("{\"status\":\"UNPLAYABLE\",\"reason\":\"This video is only available to Music Premium members\"}", "error.youtubePremium", false)]
    [TestCase("{\"status\":\"UNPLAYABLE\",\"reason\":\"この動画を視聴できるのは、Music Premium のメンバーのみです\"}", "error.youtubePremium", false)]
    [TestCase("{\"status\":\"UNPLAYABLE\",\"reason\":\"Not available in your country\"}", "", false)]
    [TestCase("{\"status\":\"UNPLAYABLE\"}", "", false)]
    [TestCase("{\"status\":\"ERROR\",\"reason\":\"Video unavailable\"}", "error.youtubeRemoved", false)]
    [TestCase("{\"status\":\"LOGIN_REQUIRED\",\"reason\":\"Sign in to confirm your age\",\"desktopLegacyAgeGateReason\":1}", "error.youtubeAgeRestricted", false)]
    [TestCase("{\"status\":\"LOGIN_REQUIRED\",\"reason\":\"Sign in to confirm you're not a bot\"}", "", false)]
    [TestCase("{\"status\":\"LIVE_STREAM_OFFLINE\"}", "", false)]
    [TestCase("{}", "", false)]
    public void ReadsWhetherTheVideoCanBePlayed(string status, string reason, bool playable)
    {
      var response = YouTubePageParser.GetPlayerResponse(Page(status));
      Assert.AreEqual(reason, YouTubePageParser.GetUnplayableReason(response));
      Assert.AreEqual(playable, YouTubePageParser.IsPlayable(response));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("<html></html>")]
    [TestCase("<script>var ytInitialPlayerResponse = {broken};</script>")]
    [TestCase("<script>var ytInitialPlayerResponse = {\"playabilityStatus\":\"OK\"};</script>")]
    public void SaysNothingOfAPageItCannotRead(string html)
    {
      var response = YouTubePageParser.GetPlayerResponse(html);
      Assert.AreEqual(string.Empty, YouTubePageParser.GetUnplayableReason(response));
      Assert.IsFalse(YouTubePageParser.IsPlayable(response));
      Assert.AreEqual(string.Empty, YouTubePageParser.GetTitle(response, html));
    }

    [Test]
    public void ReadsTheTitle()
    {
      string html = Page("{\"status\":\"OK\"}");
      Assert.AreEqual("A title", YouTubePageParser.GetTitle(YouTubePageParser.GetPlayerResponse(html), html));
    }

    // The data ends at the first "};", so one in a description cuts it short.
    [Test]
    public void ReadsTheTitleOfDataCutShort()
    {
      string html = Page("{\"status\":\"OK\"}", "\"videoDetails\":{\"title\":\"A title\",\"shortDescription\":\"a };b\"}");
      Assert.AreEqual("A title", YouTubePageParser.GetTitle(YouTubePageParser.GetPlayerResponse(html), html));
    }

    [TestCase("https://www.youtube.com/watch?v=x", true)]
    [TestCase("https://www.youtube.com/live/x", true)]
    [TestCase("https://youtu.be/x", false)]
    [TestCase("https://youtube.com/watch?v=x", false)]
    [TestCase("https://m.youtube.com/watch?v=x", false)]
    [TestCase("http://www.youtube.com/watch?v=x", false)]
    [TestCase("https://www.youtube.com/shorts/x", false)]
    [TestCase("https://www.youtube.com/embed/x", false)]
    [TestCase("https://music.youtube.com/watch?v=x", false)]
    [TestCase("https://example.com/https://www.youtube.com/watch?v=x", false)]
    [TestCase("", false)]
    [TestCase(null, false)]
    public void ReadsOnlyThePagesOwnAddress(string url, bool expected)
    {
      Assert.AreEqual(expected, YouTubePageParser.CanRead(url));
    }
  }
}
