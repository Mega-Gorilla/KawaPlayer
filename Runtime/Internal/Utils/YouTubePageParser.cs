using System.Text.RegularExpressions;
using VRC.SDK3.Data;

namespace Yamadev.YamaStream
{
  // What a YouTube video's page says of it: its title, and whether it can be
  // played at all and why not (issue #401). Both are in ytInitialPlayerResponse,
  // the data the page hands YouTube's own player.
  public static class YouTubePageParser
  {
    // Whether the page of this URL can be read. A world cannot make a VRCUrl
    // from text, so only a URL that is the page's own address as it stands:
    // VRChat's string loading follows no redirect, which every other form of
    // address gives, or a page without the data.
    public static bool CanRead(string url)
    {
      if (string.IsNullOrEmpty(url)) return false;
      return url.StartsWith("https://www.youtube.com/watch?") || url.StartsWith("https://www.youtube.com/live/");
    }

    // Null when the page has no data, or data that cannot be read.
    public static DataDictionary GetPlayerResponse(string html)
    {
      string json = GetPlayerResponseJson(html);
      if (string.IsNullOrEmpty(json)) return null;
      if (!VRCJson.TryDeserializeFromJson(json, out var token) || token.TokenType != TokenType.DataDictionary) return null;
      return token.DataDictionary;
    }

    private static string GetPlayerResponseJson(string html)
    {
      if (string.IsNullOrEmpty(html)) return string.Empty;
      var match = Regex.Match(html, @"ytInitialPlayerResponse\s*=\s*(\{[\s\S]*?\});", RegexOptions.IgnoreCase);
      return match.Success ? match.Groups[1].Value : string.Empty;
    }

    public static string GetTitle(DataDictionary response, string html)
    {
      if (response != null &&
          response.TryGetValue("videoDetails", TokenType.DataDictionary, out var details) &&
          details.DataDictionary.TryGetValue("title", TokenType.String, out var title))
      {
        return title.String;
      }
      var direct = Regex.Match(GetPlayerResponseJson(html), @"""videoDetails""[\s\S]*?""title""\s*:\s*""([^""]+)""", RegexOptions.IgnoreCase);
      return direct.Success ? direct.Groups[1].Value : string.Empty;
    }

    // Whether the page says the video plays.
    public static bool IsPlayable(DataDictionary response) => GetStatusText(response, "status") == "OK";

    // The translation key of why the video cannot be played however often it
    // is tried, or empty when the page does not say so for certain. A page
    // asking to log in may only want to know that no bot reads it, which
    // passes and says nothing of the video, so of those only one with an age
    // gate counts. The reason is in the reader's language, with the name of
    // Music Premium as it is in every one tried.
    public static string GetUnplayableReason(DataDictionary response)
    {
      string status = GetStatusText(response, "status");
      if (status == "ERROR") return "error.youtubeRemoved";
      if (status == "UNPLAYABLE" && GetStatusText(response, "reason").Contains("Music Premium")) return "error.youtubePremium";
      if (status == "LOGIN_REQUIRED" && response["playabilityStatus"].DataDictionary.ContainsKey("desktopLegacyAgeGateReason")) return "error.youtubeAgeRestricted";
      return string.Empty;
    }

    private static string GetStatusText(DataDictionary response, string key)
    {
      if (response == null) return string.Empty;
      if (!response.TryGetValue("playabilityStatus", TokenType.DataDictionary, out var status)) return string.Empty;
      return status.DataDictionary.TryGetValue(key, TokenType.String, out var text) ? text.String : string.Empty;
    }
  }
}
