using UdonSharp;
using UnityEngine;
using VRC.SDK3.Data;
using VRC.SDK3.StringLoading;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

namespace Yamadev.YamaStream.Modules.PlaylistLoader
{
  [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
  public class PlaylistLoader : YamaPlayerModule
  {
    // ClassifyUrl results (issue #82); canonical values live in
    // PlaylistUrlUtils, aliased here for callers holding a loader reference.
    public const int UrlKindNotOurs = PlaylistUrlUtils.KindNotOurs;
    public const int UrlKindOwnPlaylist = PlaylistUrlUtils.KindOwnPlaylist;
    public const int UrlKindOtherPool = PlaylistUrlUtils.KindOtherPool;
    public const int UrlKindWebPage = PlaylistUrlUtils.KindWebPage;
    public const int UrlKindMalformed = PlaylistUrlUtils.KindMalformed;
    public const int UrlKindResolveSlot = PlaylistUrlUtils.KindResolveSlot;

    // OnLoadResult codes reported to PlaylistLoaderUI (issue #82).
    public const int LoadResultSuccess = 0;
    public const int LoadResultPartial = 1;
    public const int LoadResultDownloadError = 2;
    public const int LoadResultInvalidResponse = 3;
    public const int LoadResultServerError = 4;
    public const int LoadResultEmpty = 5;
    public const int LoadResultPoolMismatch = 6;
    // No dynamic playlist slot to load into at all (issue #88). Not the
    // same as every slot being in use, which asks to replace the oldest.
    public const int LoadResultNoSlot = 7;
    // The playlist the player agreed to lose is no longer the one that would
    // go (issue #125). Nothing is written; they are asked to try again.
    public const int LoadResultReplacementChanged = 8;
    // The playlist that came back is not the one asked for (issue #145): a
    // search number now points at another playlist. Nothing is written; a
    // slot being refreshed keeps what it had.
    public const int LoadResultIdentityChanged = 9;
    // The playlist to refresh was removed or replaced during the download.
    // Nothing is written.
    public const int LoadResultRefreshGone = 10;

    // What a playlist the server gave no name for is called, wherever it has
    // to be named: in PlaylistLoaderUI's load message, and in the question
    // before one is replaced (PlaylistLoaderUI's and DefaultUrlSettingsUI's).
    public const string UnnamedPlaylistName = "Playlist";

    [SerializeField] private VRCUrl[] _redirectPool = new VRCUrl[0];
    [SerializeField] private string _poolId = "default";
    [SerializeField] private string _poolBaseUrl = PlaylistUrlUtils.DefaultPoolBaseUrl;
    // Only PlaylistLoaderEditor reads this, to generate _redirectPool, so
    // the compiler sees no reader and warns (issue #43).
#pragma warning disable CS0414
    [SerializeField] private int _poolSize = 100000;
#pragma warning restore CS0414
    // The search's numbers, /vrcurl/resolve/{i} (issue #145). A string cannot
    // be made into a VRCUrl at run time, so every number the server can hand
    // out is baked in, as _redirectPool is. A search result names its number;
    // the playlist it stands for comes back from fetching it.
    [SerializeField] private VRCUrl[] _resolvePool = new VRCUrl[0];
    // Only PlaylistLoaderEditor reads this, to generate _resolvePool. The
    // server's resolve pool has the same size.
#pragma warning disable CS0414
    [SerializeField] private int _resolvePoolSize = 4096;
#pragma warning restore CS0414
    // Instance-lifetime playlist slots this loader may fill (issue #88).
    // Wired at build time by PlaylistLoaderBuildProcess from the Controller
    // hierarchy, so worlds get whatever the prefab ships with.
    [SerializeField, HideInInspector] private DynamicPlaylist[] _dynamicPlaylists = new DynamicPlaylist[0];
    // Bounds one playlist by track count. 200 tracks of VHub redirect URLs
    // plus titles is roughly 36KB, so in practice the byte budget below is
    // what usually stops a large playlist first.
    [SerializeField, Range(1, 500)] private int _maxTracks = 200;
    // Track count alone does not bound the payload: titles dominate it and
    // vary wildly. This is a KawaPlayer-side estimate for keeping bandwidth
    // and late-joiner latency reasonable, NOT a platform ceiling -- Udon's
    // hard limit is ~280,496 bytes per manual serialization. The binding
    // constraint is the ~11KB/s that all Udon in the world shares, which
    // already makes 32KB take about three seconds to go out.
    // https://creators.vrchat.com/worlds/udon/networking/network-details/
    [SerializeField, Range(4096, 65536)] private int _maxSyncBytes = 32768;
    [SerializeField] private bool _autoLoadOnStart;
    [SerializeField] private VRCUrl _autoLoadUrl;
    [SerializeField, Range(0, 60)] private float _autoLoadDelay;

    private bool _isLoading;
    private VRCUrl _pendingResolveUrl;
    // Which playlist the load in flight is meant to bring, decided before
    // the download (issue #145). The response has to be that playlist, or
    // nothing is written. Empty asks nothing of it, which only a URL that
    // names no playlist of ours gives (Auto Load set to something else).
    private string _pendingExpectedKey = string.Empty;
    // Set only by LoadPlaylistWithFeedback; notified exactly once per
    // load on every terminal path, then cleared. Null for DefaultUrl / auto
    // load, which keep the log-only behavior.
    private PlaylistLoaderUI _feedbackUi;
    // The one playlist this load may push out of the list, held from its start
    // until the slot is written. See LoadPlaylistWithFeedback.
    private DynamicPlaylist _expectedReplaced;
    private string _expectedReplacedKey = string.Empty;
    // Whether this load starts the playlist when nothing plays. Only a load
    // with feedback can turn it off (the list's "+", #335); DefaultUrl and
    // auto load always start it.
    private bool _playWhenStopped = true;
    // Whether this load only fetches a playlist of the list again.
    private bool _isRefresh;
    // Whether this load is DefaultUrl's, the one kind that can be called off.
    private bool _isDefaultUrl;
    // The URLs whose download has yet to answer. One called off still answers,
    // and nothing in an answer says which request it is for: so a URL is never
    // downloaded twice at once, and a load of one still under way starts once
    // that has answered, as what it brings may be older than the load.
    private DataDictionary _downloads = new DataDictionary();
    private bool _waitsForDownload;
    // A load nobody is told of -- Auto Load, DefaultUrl, a creator's script --
    // is nobody's to try again, so it does so by itself where the failure may
    // pass (issue #97): up to three times, whatever each one failed on. What
    // it was to load, and what it may replace, stay noted meanwhile; a newer
    // load takes their place, and that calls the retry off. It is this
    // player's own: when they leave while it waits, nobody takes it over.
    private const int MAX_RETRIES = 3;
    private int _retryCount;
    private float _retryAt;
    // How many are adding a playlist now, for which a retry waits (HoldRetry).
    private int _retryHolds;

    public VRCUrl[] RedirectPool => _redirectPool;
    public string PoolId => _poolId;
    public bool IsLoading => _isLoading;

    // Classifies a user-entered URL against this loader's pool config
    // (issue #82).
    public int ClassifyUrl(string url) => PlaylistUrlUtils.Classify(url, _poolBaseUrl, _poolId);

    public bool IsOwnPlaylistUrl(string url) => ClassifyUrl(url) == UrlKindOwnPlaylist;

    // Which playlist a URL of ours names, before anything is fetched: the
    // "{pool}/{id}" of /r/{pool}/{id}. Empty for anything else, a search
    // number included -- what one stands for is known only from the search
    // that gave it, so its caller says (issue #145).
    public string GetExpectedKey(VRCUrl url)
    {
      if (!Utilities.IsValid(url) || !IsOwnPlaylistUrl(url.Get())) return string.Empty;
      return PlaylistUrlUtils.GetSourceKey(url.Get());
    }

    // The URL of a search number, or null when the number is outside the
    // baked pool.
    public VRCUrl GetResolveUrl(int index)
    {
      if (index < 0 || index >= _resolvePool.Length) return null;
      return _resolvePool[index];
    }

    public override void Start()
    {
      base.Start();
      if (!Utilities.IsValid(_controller)) return;
      if (!_controller.OwnsPlayback) return;
      if (!_autoLoadOnStart) return;
      if (string.IsNullOrEmpty(_autoLoadUrl.Get())) return;
      if (_redirectPool.Length == 0) return;
      SendCustomEventDelayedSeconds(nameof(LoadDefaultPlaylist), _autoLoadDelay);
    }

    public void LoadDefaultPlaylist()
    {
      if (_isLoading || _controller.IsLoading) return;
      LoadPlaylistWithFeedback(_autoLoadUrl, GetExpectedKey(_autoLoadUrl), null, null, string.Empty, true);
    }

    // For a creator's own scripts, with nobody to ask or to tell: a URL of
    // ours names its playlist itself, and in a full list the oldest one makes
    // room.
    public void LoadPlaylistFromUrl(VRCUrl resolveUrl)
    {
      string expectedKey = GetExpectedKey(resolveUrl);
      var replaced = GetSlotToBeReplaced(expectedKey);
      LoadPlaylistWithFeedback(resolveUrl, expectedKey, null, replaced, Utilities.IsValid(replaced) ? replaced.SourceKey : string.Empty, true);
    }

    private void StartLoad(VRCUrl resolveUrl, string expectedKey)
    {
      // Every caller funnels through here -- the URL field, DefaultUrl, Auto
      // Load -- so this is where a URL that cannot be fetched is turned away.
      //
      // A non-https playlist URL redirects, and VRCStringDownloader has been
      // observed to report neither success nor failure for that. Those two
      // callbacks are the only things that clear _isLoading, so starting the
      // download would leave this client's loader busy until the player
      // rejoins the instance (issue #95). Refusing here means the flag is
      // never set, rather than trying to recover from it afterwards: a timer
      // cannot tell a lost callback from one still queued behind VRChat's
      // one-download-per-five-seconds limit, and would eventually cut off a
      // request that was going to succeed.
      string scheme = Utilities.IsValid(resolveUrl) ? UrlUtils.GetProtocolFromUrl(resolveUrl.Get()) : string.Empty;
      if (scheme != "https")
      {
        PrintError($"Refusing a playlist URL that is not https: {scheme}");
        NotifyResult(LoadResultDownloadError, "", 0, 0, 0, false);
        return;
      }

      // A search number with no playlist expected of it could bring
      // whichever playlist the number now points at.
      if (string.IsNullOrEmpty(expectedKey) && ClassifyUrl(resolveUrl.Get()) == UrlKindResolveSlot)
      {
        PrintError("Refusing a search number with no playlist expected of it.");
        NotifyResult(LoadResultIdentityChanged, "", 0, 0, 0, false);
        return;
      }

      _isLoading = true;
      _pendingResolveUrl = resolveUrl;
      _pendingExpectedKey = expectedKey == null ? string.Empty : expectedKey;
      PrintLog($"Downloading playlist from {resolveUrl.Get()}...");
      _waitsForDownload = _downloads.ContainsKey(resolveUrl.Get());
      if (_waitsForDownload) return;
      _downloads.SetValue(resolveUrl.Get(), true);
      VRCStringDownloader.LoadUrl(resolveUrl, (IUdonEventReceiver)this);
    }

    // Loads and reports the outcome back to the UI (issue #82). The busy case
    // is checked by the caller; guarding here too keeps a stray call from
    // leaking feedback into an unrelated load.
    //
    // expectedKey is which playlist this is meant to bring (issue #145): from
    // the URL for a URL of ours (GetExpectedKey), from the search for a
    // search number, from the slot for a refresh. The response has to be
    // that playlist, or nothing is written.
    //
    // expectedReplaced names the playlist that may be lost, the one the player
    // was shown and agreed to where there was someone to ask, with the key
    // that identified it. No other is replaced, and none at all with null.
    // Both are re-checked at the moment the slot is written, because the
    // download sits in the middle and anyone on any client can refill a slot
    // while it runs. playWhenStopped false adds the playlist without starting
    // it, even when nothing plays. feedbackUi is null for a load nobody is
    // told of.
    public void LoadPlaylistWithFeedback(VRCUrl resolveUrl, string expectedKey, PlaylistLoaderUI feedbackUi,
        DynamicPlaylist expectedReplaced, string expectedReplacedKey, bool playWhenStopped)
    {
      if (_isLoading)
      {
        PrintWarning("Already loading a playlist.");
        return;
      }
      NoteFeedback(feedbackUi, expectedReplaced, expectedReplacedKey, playWhenStopped);
      StartLoad(resolveUrl, expectedKey);
    }

    // Fetches a playlist of the list again, into the slot it has, so nothing
    // is replaced. It asks for no playback: it starts the playlist only when
    // the player is stopped for everyone, whatever this player's own screen
    // shows.
    public void RefreshWithFeedback(VRCUrl resolveUrl, string expectedKey, PlaylistLoaderUI feedbackUi)
    {
      if (_isLoading)
      {
        PrintWarning("Already loading a playlist.");
        return;
      }
      NoteFeedback(feedbackUi, null, string.Empty, true);
      _isRefresh = true;
      StartLoad(resolveUrl, expectedKey);
    }

    // For DefaultUrl, which nobody is told of either, and which can change its
    // mind (CancelDefaultUrl).
    public void LoadDefaultUrl(VRCUrl url, DynamicPlaylist expectedReplaced, string expectedReplacedKey)
    {
      if (_isLoading)
      {
        PrintWarning("Already loading a playlist.");
        return;
      }
      NoteFeedback(null, expectedReplaced, expectedReplacedKey, true);
      _isDefaultUrl = true;
      StartLoad(url, GetExpectedKey(url));
    }

    // Whether a response is the one this waits for: not one of a load that was
    // called off, whose download still comes, and for which this one may have
    // waited to start its own.
    private bool TakeAnswer(IVRCStringDownload result)
    {
      _downloads.Remove(result.Url.Get());
      if (!_isLoading || result.Url.Get() != _pendingResolveUrl.Get()) return false;
      if (_waitsForDownload)
      {
        StartLoad(_pendingResolveUrl, _pendingExpectedKey);
        return false;
      }
      _isLoading = false;
      return true;
    }

    public override void OnStringLoadSuccess(IVRCStringDownload result)
    {
      if (TakeAnswer(result)) HandleResponse(result.Result);
    }

    // Who hears of the load about to start, what it may replace, and whether
    // it may start playing: kept until its one result is reported.
    private void NoteFeedback(PlaylistLoaderUI feedbackUi, DynamicPlaylist expectedReplaced, string expectedReplacedKey, bool playWhenStopped)
    {
      _feedbackUi = feedbackUi;
      _expectedReplaced = expectedReplaced;
      _expectedReplacedKey = expectedReplacedKey == null ? string.Empty : expectedReplacedKey;
      _playWhenStopped = playWhenStopped;
      _isRefresh = false;
      _isDefaultUrl = false;
      _retryCount = 0;
      _retryAt = 0f;
    }

    // Loads a playlist from a response the caller already fetched (issue
    // #145): the search shows a playlist's tracks before it is added, from
    // one download, and adding it then needs no second one. resolveUrl is
    // what fetched it, which the slot keeps for refreshing; all else is as
    // in LoadPlaylistWithFeedback, and the response goes through the same
    // checks as one this downloaded itself.
    public void LoadFetchedWithFeedback(VRCUrl resolveUrl, string json, string expectedKey, PlaylistLoaderUI feedbackUi,
        DynamicPlaylist expectedReplaced, string expectedReplacedKey, bool playWhenStopped)
    {
      if (_isLoading)
      {
        PrintWarning("Already loading a playlist.");
        return;
      }
      NoteFeedback(feedbackUi, expectedReplaced, expectedReplacedKey, playWhenStopped);
      // Without a key nothing says which playlist the response should be,
      // and the slot needs a URL to refresh from.
      if (!Utilities.IsValid(resolveUrl) || string.IsNullOrEmpty(expectedKey))
      {
        NotifyResult(LoadResultIdentityChanged, "", 0, 0, 0, false);
        return;
      }
      _pendingResolveUrl = resolveUrl;
      _pendingExpectedKey = expectedKey;
      HandleResponse(json);
    }

    // Reads a response without loading it: the playlist's name, its key and
    // its tracks' titles, for a view that shows them first (issue #145).
    // False for a response that could not be loaded either.
    public bool ReadResponse(string json, out string playlistName, out string sourceKey, out string[] titles)
    {
      titles = new string[0];
      if (!TryParseResponse(json, out DataList tracks, out playlistName, out sourceKey, out int failCode)) return false;
      titles = new string[tracks.Count];
      for (int i = 0; i < tracks.Count; i++)
      {
        titles[i] = string.Empty;
        if (tracks[i].TokenType != TokenType.DataDictionary) continue;
        if (tracks[i].DataDictionary.TryGetValue("title", out DataToken t) && t.TokenType == TokenType.String) titles[i] = t.String;
      }
      return true;
    }

    // Whether a playlist is in one of the slots now.
    public bool HasPlaylist(string sourceKey) => Utilities.IsValid(FindSlotByKey(sourceKey));

    // What a response becomes, however it was fetched: checked, built and
    // put into a slot, with the result reported once.
    private void HandleResponse(string json)
    {
      if (!TryParseResponse(json, out DataList tracks, out string playlistName, out string sourceKey, out int failCode))
      {
        NotifyResult(failCode, "", 0, 0, 0, false);
        return;
      }

      // Before anything is built: a playlist other than the one asked for is
      // not loaded at all, however good its tracks.
      if (!string.IsNullOrEmpty(_pendingExpectedKey) && sourceKey != _pendingExpectedKey)
      {
        PrintWarning($"Expected playlist '{_pendingExpectedKey}', got '{sourceKey}'. Nothing was loaded.");
        NotifyResult(LoadResultIdentityChanged, playlistName, 0, 0, 0, false);
        return;
      }

      var builtTracks = BuildTracks(tracks, out int failedCount);
      if (builtTracks == null)
      {
        NotifyResult(LoadResultEmpty, playlistName, 0, failedCount, 0, false);
        return;
      }

      LoadIntoSlot(builtTracks, tracks.Count, failedCount, playlistName, sourceKey);
    }

    public override void OnStringLoadError(IVRCStringDownload result)
    {
      if (!TakeAnswer(result)) return;
      // Raw server error text stays in the log only; the UI shows a
      // localized message keyed off the HTTP status code.
      PrintError($"Failed to download playlist: {result.Error}");
      if (_feedbackUi == null && _retryCount < MAX_RETRIES && MayPass(result.ErrorCode))
      {
        ScheduleRetry(result.ErrorCode);
        return;
      }
      NotifyResult(LoadResultDownloadError, "", 0, 0, result.ErrorCode, false);
    }

    // A server's own trouble, too many requests, or no answer at all, which
    // has no HTTP status. Any other answer stays the same when asked again.
    private bool MayPass(int errorCode) => errorCode >= 500 || errorCode == 429 || errorCode < 100;

    // 5, 15 and 45 s; after too many requests, a minute.
    private void ScheduleRetry(int errorCode)
    {
      _retryCount++;
      float delay = errorCode == 429 ? 60f : 5f * Mathf.Pow(3f, _retryCount - 1);
      _retryAt = Time.time + delay;
      SendCustomEventDelayedSeconds(nameof(_RetryLoad), delay);
      PrintLog($"Trying again in {delay} seconds ({_retryCount}/{MAX_RETRIES}).");
    }

    // A scheduled event cannot be taken back, so one whose retry was called
    // off still comes. It finds none waiting, or one whose time is still ahead.
    public void _RetryLoad()
    {
      if (_retryHolds > 0 || _retryAt <= 0f || Time.time < _retryAt - Controller.DELAYED_EVENT_MARGIN) return;
      _retryAt = 0f;
      StartLoad(_pendingResolveUrl, _pendingExpectedKey);
    }

    // Whether a load of DefaultUrl's is under way, or waits for its retry, for
    // another URL than this one.
    public bool HasOtherDefaultUrl(VRCUrl url) => _isDefaultUrl && (_isLoading || _retryAt > 0f) && (!Utilities.IsValid(url) || url.Get() != _pendingResolveUrl.Get());

    // DefaultUrl wants that one no longer: no retry comes, and what a download
    // under way brings is dropped, so another load can start at once.
    public void CancelDefaultUrl()
    {
      if (!_isDefaultUrl) return;
      _isLoading = false;
      _retryAt = 0f;
      EndRequest();
    }

    // Someone is adding a playlist, and has a download of the search's or a
    // question to wait for first: a retry that began meanwhile would leave the
    // loader busy as they get there. Once that playlist loads, its load takes
    // the retry's place; if it does not, the retry goes on. Each hold is let
    // go of once, whatever came of it.
    public void HoldRetry() => _retryHolds++;

    // A retry that was due meanwhile comes the next frame, as the playlist may
    // be loaded, or a question be asked, after this in the same one.
    public void ReleaseRetry()
    {
      _retryHolds--;
      if (_retryHolds <= 0 && _retryAt > 0f && Time.time >= _retryAt - Controller.DELAYED_EVENT_MARGIN) SendCustomEventDelayedFrames(nameof(_RetryLoad), 1);
    }

    // Forgets what this load was to do, and returns who is to hear of it, or
    // null.
    private PlaylistLoaderUI EndRequest()
    {
      _expectedReplaced = null;
      _expectedReplacedKey = string.Empty;
      _pendingExpectedKey = string.Empty;
      _playWhenStopped = true;
      _isRefresh = false;
      _isDefaultUrl = false;
      var ui = _feedbackUi;
      _feedbackUi = null;
      return ui;
    }

    // reusedExistingSlot is meaningful only on the success paths; every
    // failure passes false because nothing was loaded anywhere.
    private void NotifyResult(int resultCode, string playlistName, int added, int skipped,
        int httpErrorCode, bool reusedExistingSlot)
    {
      var ui = EndRequest();
      if (Utilities.IsValid(ui))
        ui.OnLoadResult(resultCode, playlistName, added, skipped, httpErrorCode, reusedExistingSlot);
    }

    private bool TryParseResponse(string json, out DataList tracks, out string playlistName,
        out string sourceKey, out int failCode)
    {
      tracks = null;
      playlistName = "";
      sourceKey = "";
      failCode = 0;

      if (!VRCJson.TryDeserializeFromJson(json, out DataToken root)
          || root.TokenType != TokenType.DataDictionary)
      {
        PrintError("Failed to parse playlist response.");
        failCode = LoadResultInvalidResponse;
        return false;
      }

      var rootDict = root.DataDictionary;

      if (rootDict.TryGetValue("ok", out DataToken okToken)
          && okToken.TokenType == TokenType.Boolean
          && !okToken.Boolean)
      {
        // Raw server error text stays in the log only (issue #82).
        string error = "Playlist server returned an error.";
        if (rootDict.TryGetValue("error", out DataToken errToken)
            && errToken.TokenType == TokenType.String)
          error = errToken.String;
        PrintError(error);
        failCode = LoadResultServerError;
        return false;
      }

      // Which playlist this is comes from the response, whatever URL fetched
      // it (issue #145): a search number says nothing by itself. Without its
      // pool and id there is nothing to tell it by, so it is not loaded.
      if (!rootDict.TryGetValue("pool", out DataToken poolToken)
          || poolToken.TokenType != TokenType.String
          || string.IsNullOrEmpty(poolToken.String)
          || !rootDict.TryGetValue("id", out DataToken idToken)
          || idToken.TokenType != TokenType.String
          || string.IsNullOrEmpty(idToken.String))
      {
        PrintError("Playlist response names no pool or id.");
        failCode = LoadResultInvalidResponse;
        return false;
      }

      // A playlist resolved for a different pool would map indices into the
      // wrong redirect URLs, playing unrelated videos.
      if (poolToken.String != _poolId)
      {
        PrintError($"Playlist pool mismatch: expected '{_poolId}', got '{poolToken.String}'.");
        failCode = LoadResultPoolMismatch;
        return false;
      }
      sourceKey = PlaylistUrlUtils.MakeSourceKey(poolToken.String, idToken.String);

      if (rootDict.TryGetValue("name", out DataToken nameToken)
          && nameToken.TokenType == TokenType.String)
        playlistName = nameToken.String;

      if (!rootDict.TryGetValue("tracks", out DataToken tracksToken)
          || tracksToken.TokenType != TokenType.DataList
          || tracksToken.DataList.Count == 0)
      {
        PrintWarning("No tracks found in playlist.");
        failCode = LoadResultEmpty;
        return false;
      }

      tracks = tracksToken.DataList;
      return true;
    }

    private object[][] BuildTracks(DataList trackDicts, out int failedCount)
    {
      failedCount = 0;
      int totalCount = trackDicts.Count;
      var tempTracks = new object[totalCount][];
      int addedCount = 0;

      int estimatedBytes = 0;

      for (int i = 0; i < totalCount; i++)
      {
        // Everything past a cap is reported as skipped, which surfaces
        // through the existing partial-load message.
        if (addedCount >= _maxTracks)
        {
          failedCount += totalCount - i;
          PrintWarning($"Playlist truncated to {_maxTracks} tracks ({totalCount - i} dropped).");
          break;
        }

        if (trackDicts[i].TokenType != TokenType.DataDictionary)
        {
          failedCount++;
          continue;
        }
        var dict = trackDicts[i].DataDictionary;

        int index = TryGetInt(dict, "index", -1);
        if (index < 0 || index >= _redirectPool.Length)
        {
          failedCount++;
          continue;
        }

        // VHub names Unity Video Player (mode 0, or no mode at all) for its
        // tracks, YouTube included, but a URL in the world plays on AVPro:
        // Unity cannot play HLS and gets YouTube at 360p (issues #139, #166).
        // An image (2) stays an image.
        int mode = TryGetInt(dict, "mode", (int)VideoPlayerType.AVProVideoPlayer);
        if (mode == (int)VideoPlayerType.UnityVideoPlayer) mode = (int)VideoPlayerType.AVProVideoPlayer;
        string title = "";
        if (dict.TryGetValue("title", out DataToken t)
            && t.TokenType == TokenType.String)
          title = t.String;

        // Optional provider field (issue #72): only "youtube" is defined in
        // v1. Missing, null, non-string, or unknown values get no extension.
        string provider = "";
        if (dict.TryGetValue("provider", out DataToken pv)
            && pv.TokenType == TokenType.String)
          provider = pv.String;

        // Rough per-track sync cost. VRChat bills a networked string at
        // 2 bytes per character, so a Japanese title costs the same per
        // character as an ASCII URL; 16 covers the player type and the
        // per-element array overhead.
        int trackBytes = (_redirectPool[index].Get().Length + title.Length) * 2 + 16;
        if (estimatedBytes + trackBytes > _maxSyncBytes)
        {
          if (addedCount > 0)
          {
            failedCount += totalCount - i;
            PrintWarning($"Playlist truncated at {addedCount} tracks: ~{estimatedBytes + trackBytes} bytes exceeds the {_maxSyncBytes} byte sync budget ({totalCount - i} dropped).");
            break;
          }
          // Nothing has been added yet, so there is no partial playlist to
          // cut short: skip this one and keep looking for a track that fits.
          // Breaking here would empty an otherwise loadable playlist, and
          // taking it would put the payload over the configured budget.
          failedCount++;
          PrintWarning($"Track {i + 1} is ~{trackBytes} bytes on its own, over the {_maxSyncBytes} byte sync budget; skipping it.");
          continue;
        }
        estimatedBytes += trackBytes;

        tempTracks[addedCount] = provider == "youtube"
            ? TrackUtils.NewTrackWithExtension((VideoPlayerType)mode, title, _redirectPool[index],
                TrackProviderUtils.BuildProviderExtension(TrackProviderUtils.ProviderYouTube))
            : TrackUtils.NewTrack((VideoPlayerType)mode, title, _redirectPool[index]);
        addedCount++;
      }

      if (addedCount == 0)
      {
        string msg = failedCount > 0
            ? $"No tracks could be added ({failedCount} skipped)"
            : "No valid tracks to add.";
        PrintWarning(msg);
        return null;
      }

      var result = new object[addedCount][];
      for (int i = 0; i < addedCount; i++) result[i] = tempTracks[i];
      return result;
    }

    // Loads into an instance-lifetime playlist slot rather than the queue
    // (issue #88). The queue is destructive — playing a track removes it —
    // so a playlist loaded there vanished as it played and could not be
    // browsed or replayed. A slot behaves like any built-in playlist:
    // browsable, replayable, and looping at the end via Controller.Forward.
    //
    // Recursive, as whoever hears of the result or of the change can load one
    // fetched already, which comes back in here before this has gone on.
    [RecursiveMethod]
    private void LoadIntoSlot(object[][] tracks, int totalCount, int failedCount, string playlistName, string sourceKey)
    {
      // Reloading the same playlist reuses its slot; anything else takes a
      // fresh one. Which of the two happened is what the message the user
      // sees turns on, so it is decided here rather than guessed from which
      // button was pressed -- re-entering a URL that is already loaded is a
      // refresh too, and no button says so. The playlist is told by the key
      // the response gave, so one entered by its URL and picked from the
      // search are the same playlist, in either order (issue #145).
      var existing = FindSlotByKey(sourceKey);
      bool reusedExistingSlot = Utilities.IsValid(existing);
      // The playlist to refresh was removed or replaced during the download:
      // it takes no other one's slot, which nobody agreed to.
      if (_isRefresh && !reusedExistingSlot)
      {
        PrintWarning("The playlist to refresh is no longer in the list.");
        NotifyResult(LoadResultRefreshGone, playlistName, 0, 0, 0, false);
        return;
      }
      var slot = reusedExistingSlot ? existing : SelectFreeOrOldestSlot();
      if (!Utilities.IsValid(slot))
      {
        PrintError("No dynamic playlist slot is available.");
        NotifyResult(LoadResultNoSlot, playlistName, 0, 0, 0, false);
        return;
      }

      // This load may cost the one playlist that was named as it began, or
      // none. The slot chosen now can differ from that one -- someone else
      // refilling a slot during the download moves which is oldest, or takes
      // the last free one -- and writing anyway would take a playlist nobody
      // agreed to lose. A slot that came back empty costs nothing, so only an
      // occupied one is checked.
      if (!reusedExistingSlot && !slot.IsEmpty && (slot != _expectedReplaced || slot.SourceKey != _expectedReplacedKey))
      {
        PrintWarning("The list is full, and the playlist that would be replaced is not the one this load may replace.");
        NotifyResult(LoadResultReplacementChanged, playlistName, 0, 0, 0, false);
        return;
      }

      // Fetching the same playlist again keeps its place in the playlist
      // list; anything else is new to the list and goes to the bottom, even
      // into a slot freed in the middle or taken from the oldest playlist
      // (issue #128).
      int addedOrder = reusedExistingSlot && slot.AddedOrder > 0 ? slot.AddedOrder : NextAddedOrder();

      // The slot keeps a URL that always means this playlist when it has
      // one: a search number fetched it this time, but the number can come to
      // point at another playlist, and a refresh from it would then be
      // turned away. Fetched by its own URL, the slot takes that one.
      VRCUrl sourceUrl = _pendingResolveUrl;
      if (reusedExistingSlot && PlaylistUrlUtils.IsResolveUrl(sourceUrl.Get())
          && !PlaylistUrlUtils.IsResolveUrl(slot.SourceUrl.Get()))
        sourceUrl = slot.SourceUrl;

      // Whether it may start is asked before the slot changes and again after:
      // the change can end the wait for the next track of the playlist it
      // takes, which was still coming, and whoever hears of it can start
      // something.
      bool automatic = _feedbackUi == null;
      bool notBetweenTracks = automatic || _isRefresh;
      bool start = _playWhenStopped && MayStart(automatic, notBetweenTracks);

      PrintLog(failedCount > 0
          ? $"Loaded {tracks.Length}/{totalCount} tracks ({failedCount} skipped)"
          : $"Loaded {tracks.Length} tracks as a playlist");
      // The load ends here, with its playlist in place, and says so where it
      // was asked for. Whoever hears of that, or then of the change, can ask
      // for the next one, which would otherwise take the same slot, lose what
      // it was to do, or have this one's result told where it was asked for.
      slot.Fill(sourceUrl, sourceKey, playlistName, tracks, NextSequence(), addedOrder, false);
      // U# keeps no parameter over a call without arguments that comes back
      // in here.
      string loadedKey = sourceKey;
      NotifyResult(failedCount > 0 ? LoadResultPartial : LoadResultSuccess,
          playlistName, tracks.Length, failedCount, 0, reusedExistingSlot);
      slot.TellUpdated();

      // 自動再生仕様:
      // - 全員が停止しているときだけ自動再生する。自分の画面だけがエラーで
      //   止まっていても、ほかの人の再生は止めない (Controller.IsIdle)
      // - 再生を頼んでいない読み込み (Auto Load・DefaultUrl と、一覧の「更新」)
      //   は、曲と曲のあいだの待ち時間にも始めない。自動の読み込みは、
      //   オーナーのままの人だけが始める
      // - 停止中は読み込んだプレイリストの先頭 (シャッフル時はランダム) から再生
      // - 既に再生中・一時停止中の場合は読み込むのみ
      // - 一覧の「＋」から足したときは、停止中でも読み込むのみ (#335)
      // Queue には触れないため、ユーザーが手動で積んだキューの挙動は変わらない。
      // ただし Queue に曲がある間は Forward() が Queue を優先し、
      // Controller.PlayTrack(object[]) はプレイリストの中の場所を消すため、
      // Queue 消化後にプレイリストへは自動復帰しない (上流と同じ挙動)。
      if (start && slot.SourceKey == loadedKey && MayStart(automatic, notBetweenTracks))
      {
        if (_controller.ShufflePlay) _controller.PlayRandomTrack(slot.Playlist);
        else _controller.PlayTrack(slot.Playlist, 0);
      }
    }

    private bool MayStart(bool automatic, bool notBetweenTracks)
    {
      if (automatic && !_controller.OwnsPlayback) return false;
      return notBetweenTracks ? _controller.CanAutoStart : _controller.IsIdle;
    }

    // How many playlists can be held at once. World-configurable: the slots
    // are objects under the Controller, and the build process drops any
    // whose Playlist is inactive.
    public int UsableSlotCount
    {
      get
      {
        int count = 0;
        for (int i = 0; i < _dynamicPlaylists.Length; i++)
          if (Utilities.IsValid(_dynamicPlaylists[i])) count++;
        return count;
      }
    }

    // The slot that loading this playlist would push out, or null when
    // nothing would be lost -- the playlist is already held (a refresh) or a
    // slot is free. Answerable before the download because the caller knows
    // which playlist it means (GetExpectedKey for a URL, the search for a
    // search number); the load then refuses anything else (issue #145).
    //
    // Returns the slot rather than its name: a playlist whose name the
    // server omitted has an empty one, and a caller reading "" as "nothing
    // to lose" would replace it without asking (issue #125).
    public DynamicPlaylist GetSlotToBeReplaced(string expectedKey)
    {
      var existing = FindSlotByKey(expectedKey);
      if (Utilities.IsValid(existing)) return null;

      var slot = SelectFreeOrOldestSlot();
      if (!Utilities.IsValid(slot)) return null;
      if (slot.IsEmpty) return null;

      return slot;
    }

    // Returns the slot already holding this playlist, or null. Kept apart
    // from picking a fresh slot because the answer is also what tells the
    // user whether the list grew or the playlist they already had was
    // refreshed (issue #117).
    private DynamicPlaylist FindSlotByKey(string sourceKey)
    {
      if (string.IsNullOrEmpty(sourceKey)) return null;

      for (int i = 0; i < _dynamicPlaylists.Length; i++)
      {
        var slot = _dynamicPlaylists[i];
        if (!Utilities.IsValid(slot)) continue;
        if (slot.SourceKey == sourceKey) return slot;
      }

      return null;
    }

    // Takes an empty slot, or when every slot is full the one filled longest
    // ago, so loading never dead-ends in a world where nobody can free a
    // slot. Note this is least-recently-LOADED, not least-recently-played:
    // _sequence only moves on a load, so the slot being played right now is
    // still a candidate. Overwriting it leaves the current track playing, with
    // no place in the new playlist and so nothing to go on to
    // (Controller.ActivePlaylist).
    private DynamicPlaylist SelectFreeOrOldestSlot()
    {
      DynamicPlaylist empty = null;
      DynamicPlaylist oldest = null;
      int oldestSequence = 0;

      for (int i = 0; i < _dynamicPlaylists.Length; i++)
      {
        var slot = _dynamicPlaylists[i];
        if (!Utilities.IsValid(slot)) continue;

        if (!slot.CanRefresh && !Utilities.IsValid(empty) && slot.IsEmpty) empty = slot;

        if (!Utilities.IsValid(oldest) || slot.Sequence < oldestSequence)
        {
          oldest = slot;
          oldestSequence = slot.Sequence;
        }
      }

      return Utilities.IsValid(empty) ? empty : oldest;
    }

    private int NextSequence()
    {
      int max = 0;
      for (int i = 0; i < _dynamicPlaylists.Length; i++)
      {
        var slot = _dynamicPlaylists[i];
        if (Utilities.IsValid(slot) && slot.Sequence > max) max = slot.Sequence;
      }
      return max + 1;
    }

    private int NextAddedOrder()
    {
      int max = 0;
      for (int i = 0; i < _dynamicPlaylists.Length; i++)
      {
        var slot = _dynamicPlaylists[i];
        if (Utilities.IsValid(slot) && slot.AddedOrder > max) max = slot.AddedOrder;
      }
      return max + 1;
    }

    private int TryGetInt(DataDictionary dict, string key, int defaultValue)
    {
      if (!dict.TryGetValue(key, out DataToken token)) return defaultValue;
      if (token.TokenType == TokenType.Double) return (int)token.Double;
      if (token.TokenType == TokenType.Float) return (int)token.Float;
      if (token.TokenType == TokenType.Int) return token.Int;
      if (token.TokenType == TokenType.Long) return (int)token.Long;
      return defaultValue;
    }
  }
}
