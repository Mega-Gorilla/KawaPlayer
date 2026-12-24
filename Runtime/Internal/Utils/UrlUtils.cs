using VRC.SDKBase;

namespace Yamadev.YamaStream
{
  public static class UrlUtils
  {
    private const string VimeoPlayerUrl = "https://player.vimeo.com/video/";

    public static string GetProtocolFromUrl(string url)
    {
      if (string.IsNullOrEmpty(url)) return string.Empty;
      int index = url.IndexOf("://");
      if (index == -1) return string.Empty;
      return url.Substring(0, index).ToLower();
    }

    public static string GetProtocol(this VRCUrl url) => GetProtocolFromUrl(url.Get());

    public static string GetHostFromUrl(string url)
    {
      if (string.IsNullOrEmpty(url)) return string.Empty;
      int schemeEnd = url.IndexOf("://");
      if (schemeEnd == -1) return string.Empty;
      string authority = url.Substring(schemeEnd + 3);
      int cut = authority.Length;
      int slashIndex = authority.IndexOf('/');
      if (slashIndex != -1 && slashIndex < cut) cut = slashIndex;
      int queryIndex = authority.IndexOf('?');
      if (queryIndex != -1 && queryIndex < cut) cut = queryIndex;
      int fragmentIndex = authority.IndexOf('#');
      if (fragmentIndex != -1 && fragmentIndex < cut) cut = fragmentIndex;
      authority = authority.Substring(0, cut);
      // Userinfo (`user:pass@host`) ends at the last `@` of the authority.
      int atIndex = authority.LastIndexOf('@');
      if (atIndex != -1) authority = authority.Substring(atIndex + 1);
      int portIndex = authority.IndexOf(':');
      if (portIndex != -1) authority = authority.Substring(0, portIndex);
      while (authority.EndsWith(".")) authority = authority.Substring(0, authority.Length - 1);
      return authority.ToLower();
    }

    public static string GetHost(this VRCUrl url) => GetHostFromUrl(url.Get());

    public static string GetPathFromUrl(string url)
    {
      if (string.IsNullOrEmpty(url)) return string.Empty;
      int schemeEnd = url.IndexOf("://");
      if (schemeEnd == -1) return string.Empty;
      string rest = url.Substring(schemeEnd + 3);
      // The path ends at the first `?` or `#`; a `?`/`#` before any `/`
      // means the authority has no path component at all.
      int cut = rest.Length;
      int queryIndex = rest.IndexOf('?');
      if (queryIndex != -1 && queryIndex < cut) cut = queryIndex;
      int fragmentIndex = rest.IndexOf('#');
      if (fragmentIndex != -1 && fragmentIndex < cut) cut = fragmentIndex;
      rest = rest.Substring(0, cut);
      int slashIndex = rest.IndexOf('/');
      if (slashIndex == -1) return "/";
      return rest.Substring(slashIndex);
    }

    // The translation key of the name of a site, which the screen names while
    // it loads one (issue #384), or empty for any other URL. The sites are
    // those tried on VRChat, whether their videos played (the guide's list)
    // or not (GetUnsupportedSiteKey).
    public static string GetSiteKey(string url)
    {
      if (IsYouTubeUrl(url)) return "site.youtube";
      string host = GetHostFromUrl(url);
      if (string.IsNullOrEmpty(host)) return string.Empty;
      if (host.StartsWith("www.") || host.StartsWith("m.")) host = host.Substring(host.IndexOf('.') + 1);
      if (host == "twitch.tv" || host == "clips.twitch.tv") return "site.twitch";
      if (host == "twitcasting.tv") return "site.twitcasting";
      if (host == "facebook.com" || host == "fb.watch") return "site.facebook";
      if (host == "x.com" || host == "twitter.com" || host == "mobile.twitter.com") return "site.x";
      if (host == "soundcloud.com" || host == "on.soundcloud.com") return "site.soundcloud";
      if (host == "mixcloud.com") return "site.mixcloud";
      if (host == "nicovideo.jp") return "site.niconico";
      if (host == "vimeo.com" || host == "player.vimeo.com") return "site.vimeoName";
      if (host == "tiktok.com") return "site.tiktok";
      if (host == "dailymotion.com") return "site.dailymotion";
      if (host == "v.youku.com") return "site.youku";
      return string.Empty;
    }

    // The translation key of the name of a site not supported, as its videos
    // failed when tried on VRChat (issue #361), or empty for any other URL. Only
    // the forms of URL that were tried: it is read after a video has failed, so
    // a site that later plays simply never gets here, and a world keeps the list
    // it was built with.
    public static string GetUnsupportedSiteKey(string url)
    {
      string host = GetHostFromUrl(url);
      if (host == "www.nicovideo.jp") return "site.niconico";
      if (host == "vimeo.com" || host == "www.vimeo.com") return "site.vimeo";
      if (host == "www.tiktok.com") return "site.tiktok";
      if (host == "www.dailymotion.com") return "site.dailymotion";
      if (host == "v.youku.com") return "site.youku";
      if (host == "twitcasting.tv" && GetPathFromUrl(url).Contains("/movie/")) return "site.twitcastingRecording";
      return string.Empty;
    }

    // What a Vimeo video's address, vimeo.com/<number>, is on Vimeo's player,
    // which skips the login VRChat's yt-dlp asks for on vimeo.com, though not
    // every video plays (issue #361). Empty when the URL names no video by its
    // number alone, as a channel's does.
    public static string GetVimeoPlayerUrl(string url)
    {
      string id = GetPathFromUrl(url);
      if (id.EndsWith("/")) id = id.Substring(0, id.Length - 1);
      if (id.Length < 2) return string.Empty;
      id = id.Substring(1);
      for (int i = 0; i < id.Length; i++)
      {
        if (id[i] < '0' || id[i] > '9') return string.Empty;
      }
      return VimeoPlayerUrl + id;
    }

    // Whether the text is an embed code from Vimeo's Share, not a URL. No player
    // can play one, but it goes out as a track all the same, so that everyone is
    // told what to enter instead, as with any other URL that fails (issue #361).
    public static bool IsVimeoEmbedCode(string text)
    {
      if (string.IsNullOrEmpty(text)) return false;
      string lower = text.ToLower();
      return !lower.StartsWith("http://") && !lower.StartsWith("https://") && !string.IsNullOrEmpty(GetVimeoEmbedUrl(text));
    }

    // The player's URL in an embed code from Vimeo's Share, its &amp; undone, or
    // empty when the text holds none (issue #361).
    public static string GetVimeoEmbedUrl(string text)
    {
      if (string.IsNullOrEmpty(text)) return string.Empty;
      int start = text.IndexOf(VimeoPlayerUrl);
      if (start < 0) return string.Empty;
      int end = start + VimeoPlayerUrl.Length;
      while (end < text.Length && text[end] != '"' && text[end] != '\'' && text[end] != ' ' && text[end] != '<' && text[end] != '>') end++;
      if (end == start + VimeoPlayerUrl.Length) return string.Empty;
      return text.Substring(start, end - start).Replace("&amp;", "&");
    }

    // youtube-nocookie.com is YouTube's own, for its embeds that track less.
    public static bool IsYouTubeUrl(string url)
    {
      string host = GetHostFromUrl(url);
      if (string.IsNullOrEmpty(host)) return false;
      return host == "youtube.com" || host.EndsWith(".youtube.com") || host == "youtu.be"
        || host == "youtube-nocookie.com" || host.EndsWith(".youtube-nocookie.com");
    }
  }
}
