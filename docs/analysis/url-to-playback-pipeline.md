# YamaPlayer: YouTube URL入力からプレイヤー再生までのパイプライン解析

> この文書は、2026-03 に upstream の YamaPlayer を解析した記録です。そのあとの KawaPlayer の変更は反映していません。KawaPlayer の今の再生の同期（時計・時刻合わせ・読み込み直し）は [playback-sync.md](playback-sync.md) にあります。

## 概要

YamaPlayer は VRChat SDK3 (UdonSharp) 上で動作する高機能動画プレイヤーである。partial class による分割設計、Handler パターンによるプレイヤー抽象化、モジュールシステムによる拡張性を特徴とする。

**コアファイル群** (Controller は partial class で分割):
| ファイル | 役割 |
|---------|------|
| `Runtime/Internal/Controller.cs` | メインコントローラ・再生制御 |
| `Runtime/Internal/Controller.Sync.cs` | ネットワーク同期 |
| `Runtime/Internal/Controller.Placement.cs` | 動画の位置合わせと、動画の終わり |
| `Runtime/Internal/Controller.Events.cs` | イベントハンドリング・エラーリトライ |
| `Runtime/Internal/Controller.Playlist.cs` | プレイリスト・キュー・シャッフル |
| `Runtime/Internal/Controller.Audio.cs` | 音声制御 |
| `Runtime/Internal/Controller.Screen.cs` | スクリーン描画制御 |
| `Runtime/Internal/Handlers/PlayerHandler.cs` | プレイヤー抽象基底クラス |
| `Runtime/Internal/Handlers/BaseVideoPlayerHandler.cs` | VRC動画プレイヤー実装 |
| `Runtime/Internal/Handlers/ImageViewerHandler.cs` | 画像ビューア実装 |
| `Runtime/Internal/UI/UIController.cs` | UIコントローラ (partial class) |

---

## アーキテクチャ概観

```
┌─────────────────────────────────────────────────────────────────────────┐
│                          YamaPlayer アーキテクチャ                      │
│                                                                         │
│  ┌─────────────┐   ┌──────────────────────────────────────────────────┐ │
│  │ UIController │──>│         Controller (partial class)              │ │
│  │ (partial)    │   │  ┌────────┬────────┬──────────┬───────┬──────┐ │ │
│  │  .cs         │   │  │ .cs    │ Sync   │ Events   │Playlist│Audio │ │ │
│  │  .Playlist   │   │  │ (core) │ .cs    │ .cs      │.cs    │.cs   │ │ │
│  │  .Lock       │   │  └────────┴────────┴──────────┴───────┴──────┘ │ │
│  │  .Localization│  └───────────────────────┬────────────────────────┘ │
│  └─────────────┘                            │                          │
│                                             ▼                          │
│                              ┌──────────────────────────┐              │
│                              │     PlayerHandler         │              │
│                              │     (abstract base)       │              │
│                              └──────┬───────────┬───────┘              │
│                                     │           │                      │
│                          ┌──────────┴──┐  ┌─────┴──────────┐          │
│                          │BaseVideoPlayer│  │ImageViewer     │          │
│                          │Handler       │  │Handler         │          │
│                          │(Unity/AVPro) │  │(VRCImageDL)    │          │
│                          └──────────────┘  └────────────────┘          │
│                                                                         │
│  ┌────────────┐  ┌──────────┐  ┌──────────────┐                       │
│  │ Playlist[] │  │ QueueList │  │ HistoryList  │                       │
│  │ (静的)     │  │ (動的同期)│  │ (動的同期)   │                       │
│  └────────────┘  └──────────┘  └──────────────┘                       │
│                                                                         │
│  ┌─────────────────────────────────────────┐                           │
│  │ Modules (拡張モジュール)                 │                           │
│  │ AutoPlay / AudioLink / Persistence /    │                           │
│  │ PitchShifter / SlideShower / etc.       │                           │
│  └─────────────────────────────────────────┘                           │
└─────────────────────────────────────────────────────────────────────────┘
```

---

## データ構造

### Track (トラック)

YamaPlayer の基本データ単位。`object[]` 配列として表現される。

```csharp
// TrackUtils.cs
object[] track = new object[] {
    VideoPlayerType playerType,  // [0] プレイヤー種別
    string title,                // [1] タイトル
    VRCUrl url                   // [2] URL
};
```

**VideoPlayerType 列挙型**:
```
UnityVideoPlayer   - VRChat標準ビデオプレイヤー
AVProVideoPlayer   - AVPro ビデオプレイヤー
ImageViewer        - 画像ビューア (VRCImageDownloader)
```

### URL バリデーション

```csharp
// UrlUtils.cs
対応プロトコル: http, https, rtsp, rtmp, rtspt, rtspu, rtmps, rtsps
```

---

## パイプライン詳細

### Phase 1: URL入力 (UIController)

UIController の URL入力欄は `_urlInputField`（下の帯の URL のボタン）の 1 つ。上端にあった `_urlInputFieldTop` は #258 で消した。

```
ユーザー操作: VRCUrlInputField に URL を入力して Enter
    │
    ▼
PlayUrl()                                    (UIController.cs)
    │
    ▼
PlayUrlField(urlInputField)                  (UIController.cs:263-290)
    │
    ├── URL バリデーション: UrlUtils.IsValidUrl()
    │   └── 無効 → 入力欄クリア、return
    │
    ├── 停止中 かつ ロード中でない場合:
    │   └── PlayUrlInternal() へ直接遷移 (モーダル不要)
    │
    └── 再生中の場合:
        └── モーダルダイアログ表示
            ├── [キャンセル]    → 何もしない
            ├── [キューに追加]  → AddUrlToQueueEvent()
            └── [再生]         → PlayUrlEvent()
```

**モーダルダイアログ**: 再生中に新しいURLを入力した場合、プレイヤータイプ選択 (Unity/AVPro/ImageViewer) と3つのアクション選択肢が表示される。

### Phase 2: トラック生成と再生開始

```
PlayUrlInternal(playerType, url)             (UIController.cs:368-378)
    │
    ├── InvokeBeforeEvent("BeforeUserPlayTrack")
    │   └── リスナーにキャンセル機会を提供 (PermissionManagement等)
    │       └── キャンセルされた場合 → UpdateUI(), return
    │
    └── _controller.PlayTrack(
    │       TrackUtils.NewTrack(playerType, "", url)
    │   )
    │
    ▼
Controller.PlayTrack(track)                  (Controller.cs)
    │
    └── ChooseTrack(track, -1, -1, "", false)
        │   曲の写し、プレイリストの中の位置、プレイリストキーを控える。
        │   プレイリストの曲は、PlayTrack(playlist, index) が
        │   その番号と playlist.Key を渡して、同じ処理に入る。
        │   一覧と履歴の行は、行の写しを渡す (TrackUtils.CopyRow)。
        │   写しは元の行を覚えていて、キューを通っても引き継ぐ。
        │   あとから取得した曲名は、写しと元の行の両方に入る
        │   (TrackUtils.FillTitle。URL が同じで、曲名が空のものだけ)。
        │   元の行は手元だけのもので、同期しない
        │
        └── 知らせの途中なら、すべてのリスナーに知らせ終わるまで待つ
            └── PlayChosenTrack()

PlayChosenTrack()
    │
    ├── キューの曲なら、キューから外す
    ├── ResolveHandlerIndexForTrack(track)    再生できるハンドラーを探す
    │   └── ない → PrintError(), return
    │
    ├── TakeOwnership() — オーナーになる（ローカルモードでは何もしない）
    ├── Stop() — 今の曲を終え、履歴に入れる
    │
    ├── SetPlaylistPlace(playlistIndex, trackIndex, playlistKey)
    ├── SwitchToHandlerIndex(index)           ハンドラー切替
    │   └── AfterPlayerHandlerChanged イベント発火
    │
    ├── _syncedState = PlayerState.Starting（画像とローカルモードは Playing）
    ├── ローカルモードでなければ、曲と世代の番号を共有する
    │   └── RequestSerialization()            ネットワーク同期開始
    │
    └── LoadTrackLocal(track, false)
```

### Phase 3: トラックロード (LoadTrackLocal)

自分の画面で読み込むだけの処理で、何も共有しない。受け取った側と ReSync も、同じ処理を使う。

```csharp
// Controller.cs
LoadTrackLocal(track, isReload)
    │
    ├── 止まっていなければ ActiveHandler.Stop()
    ├── リロードでなければ、曲自身のハンドラーに戻し、再試行の回数を 0 に
    ├── 共有の状態が停止なら return
    │
    ├── _track = track（リロードでは、曲を持っていないときだけ）
    ├── ActiveHandler.LoadTrack(track)     ★ ハンドラーに曲を渡す
    │
    ├── 曲が変わったなら AfterTrackUpdated イベント発火 (全リスナーに通知)
    └── AfterTrackLoaded イベント発火
```

### Phase 4: ハンドラーレベルのURL読み込み

#### BaseVideoPlayerHandler (動画再生)

```csharp
// BaseVideoPlayerHandler.cs
LoadUrl(url)                                 使うハンドラー（フォールバックを含む）は Controller が選ぶ
    │
    ├── _loadedUrl = url
    ├── _stopped = false
    ├── _loading = true
    ├── _isError = false
    │
    └── BeginLoad()                         この Controller の前の LoadURL から 5.1 秒たっていなければ (LoadsFrom。
        │                                   もう一方の動画プレイヤーの読み込みも数える)、たつまで待ってから
        │                                   呼ぶ（待つあいだに届く前の曲の結果は使わない）
        └── _baseVideoPlayer.LoadURL(url)   VRChat SDK API呼び出し。この中で断られたとき
                                            (RateLimited) は、次のフレームで知らせる

    [VRChat SDK 内部処理]
    ├── URL解決 (YouTube → ストリームURL変換)
    ├── 動画データダウンロード
    │
    ├── 成功 → OnVideoReady() コールバック
    └── 失敗 → OnVideoError() コールバック
```

#### ImageViewerHandler (画像表示)

Controller は `LoadUrl()` 経路を使用する。`PlayUrl()` との違いに注意。

```
PlayUrl(url):                                (ImageViewerHandler.cs:81-88)
    ├── _playImmediately = true              ロード完了後に自動再生
    ├── ImageDownloader.DownloadImage(url)
    └── _loading = true

LoadUrl(url):                                (ImageViewerHandler.cs:90-97)
    ├── _playImmediately = false             ロードのみ、再生はControllerが制御
    ├── ImageDownloader.DownloadImage(url)
    └── _loading = true

    [ダウンロード完了]
    │
    ├── 成功 → OnImageLoadSuccess()          (ImageViewerHandler.cs:131-145)
    │         ├── _isReady = true, _loading = false
    │         ├── AfterVideoReady()          常に発火
    │         ├── _playImmediately の場合のみ:
    │         │   ├── Play()                 _isPlaying = true
    │         │   └── AfterVideoStarted()    ← LoadUrl経路では呼ばれない
    │         └── AfterTextureUpdated()
    │
    └── 失敗 → OnImageLoadError()            (ImageViewerHandler.cs:147-173)
              ├── エラー種別を VideoError に変換:
              │   AccessDenied → VideoError.AccessDenied
              │   InvalidURL   → VideoError.InvalidURL
              │   DownloadError → VideoError.PlayerError
              │   TooManyRequests → VideoError.RateLimited
              │   default → VideoError.Unknown
              └── AfterVideoErrorOccurred()
```

Controller が `LoadUrl()` を使う場合、`OnImageLoadSuccess` では `AfterVideoReady()` のみが発火する。その後 Controller の `AfterVideoReady()` 内で `SyncedState == Playing` なら `Handler.Play()` を呼び、そこで初めて再生が開始される。

### Phase 5: 動画準備完了 (OnVideoReady → AfterVideoReady)

```
BaseVideoPlayerHandler.OnVideoReady()        (BaseVideoPlayerHandler.cs)
    │
    ├── _stopped か、次の読み込みを待っている場合 → _baseVideoPlayer.Stop(), return
    ├── _loading = false
    └── _listener.AfterVideoReady()
            │
            ▼
Controller.AfterVideoReady()                 (Controller.Events.cs)
    │
    ├── _errorRetryCount = 0                 開始待ちでなければリセット
    │
    ├── ApplySyncedState(): SyncedState に合わせる
    │   ├── Starting → オーナーだけが Handler.Play()   ★ ほかの人は準備のまま待つ
    │   ├── Playing  → Handler.Play()
    │   ├── Paused   → Handler.Pause()
    │   └── Idle     → Handler.Stop()
    │
    ├── CheckRepeat()                        リピート区間チェック開始
    ├── PlaceVideo(0)                        共有の時刻があれば、その位置へ
    │   (オーナーでない人の動画が入れ替わったとき (TookPlace) は、
    │    PlaceVideo(今 + 1 秒) で待ってから)
    │
    └── 全リスナーに AfterVideoReady 通知
```

### Phase 6: 再生開始 (Handler.Play → AfterVideoStarted)

```
BaseVideoPlayerHandler.Play()                (BaseVideoPlayerHandler.cs:268-278)
    │
    ├── _stopped / IsPlaying の場合 → return (二重再生防止)
    ├── _baseVideoPlayer.Play()              VRChat SDK 再生開始
    └── _listener.AfterVideoPlayed()

BaseVideoPlayerHandler.OnVideoStart()        (BaseVideoPlayerHandler.cs:361-364)
    │
    └── _listener.AfterVideoStarted()
            │
            ▼
Controller.AfterVideoStarted()              (Controller.Events.cs:103-112)
    │
    └── 全リスナーに AfterVideoStarted 通知
```

### Phase 7: 再生中の Update ループ

別の UdonBehaviour のプロパティを読むと（`_controller.Stopped` など）、そのたびにごみ（GC のメモリ）が出る。毎フレーム動く処理は、それを読む回数を減らしてある（#356）。

**Controller.Update()** (Controller.cs):
```csharp
private void Update()
{
    // 1 秒ごとにだけハンドラーに聞く。再生中でなければ 1 秒後にまた聞く
    if (Time.time - _lastSync <= SYNC_INTERVAL) return;
    if (IsPlaying) CheckVideoTime();  // 時刻同期チェック
    else _lastSync = Time.time;
}
```

**UIController.Update()** (UIController.cs):
```
毎フレーム:
    ├── 曲の切り替えのイベントで予約した UpdateUI() を 1 回だけ (_uiUpdateWaiting)
    ├── 一覧の再描画の予約 (_tracksRedrawWaiting) を、曲の一覧が見えているときだけ
    ├── 音量のツールチップ (出ているときだけ)
    ├── プログレスバーと時刻 (出ていて、再生中でロード中でないときだけ。時刻は動画プレイヤーから)
    └── ReSync ボタンの押せる・押せない (出ているときだけ、1 秒に 1 回)
```
操作が隠れている間は何も読まない。出るときに `RefreshShownControls()` でそろえる。

出ているあいだも、毎フレーム Controller は読まない。止まっているか・読み込み中か・ライブか・画像か・長さと、時刻を読む動画プレイヤーは、動画の状態が変わる知らせのときだけ読んで覚えておく（`ReadPlaybackState`。`UpdateUI` と、それを通らないエラーと再試行から）。毎フレーム変わる時刻は、動画プレイヤー（`BaseVRCVideoPlayer.GetTime()`）から直接読む。Udon の外の呼び出しなので、ごみが出ない。再生バーが常に出ている Controller Bar も、これで毎フレームのごみが 0 になった。ReSync を押せるかは、知らせのときと、出ているあいだ 1 秒に 1 回だけ確かめる（読み込み中の 15 秒の待ちは知らせなしに終わるため）。シークの吹き出しの時刻は、吹き出しが出ている（指している）ときだけ読む。

エラーの文だけは、Controller の状態ではなく届いたイベント（`AfterVideoErrorOccurred` のエラーの種類）から描く。予備のプレイヤーに切り替えたあとは、使っているプレイヤーがエラーでないこともあり、描くときの状態からは決められない。そのため、エラーが届いたときは、それより前の予約をその場で済ませてからエラーを描く。Update に残すと、読み込み中の文がエラーの上に戻っていた（#357 のレビュー F1）。

**BaseVideoPlayerHandler.Update()** (BaseVideoPlayerHandler.cs):
```
毎フレーム:
    ├── テクスチャ取得 (MaterialPropertyBlock or sharedMaterial)
    ├── AVPro (Windows) の場合:
    │   └── Blit処理で色空間変換 (LateUpdate)
    └── テクスチャが変わったときだけ、リスナーに AfterTextureUpdated 通知
        (動画の準備ができたときは、同じテクスチャでももう一度)
```
準備ができたときにもう一度知らせるのは、プレイヤーがテクスチャを使い回し、エラーで止まるときは何も知らせず、そのあいだに予備のプレイヤーが自分のテクスチャを出して止まるときに消すことがあるため。`Controller` は最後に渡したテクスチャを持ち（`_shownTexture`）、あとから加わったスクリーン（`AddScreen`）とリスナー（`AddListener`）にもそれを渡す。左右反転と明るさはテクスチャと同じプロパティブロックでスクリーンに届くので、変わったときはそのテクスチャも書き直す。映像が出ているあいだ色を取り続ける LightVolumeAdaptor は、受け取ったテクスチャを持って自分の `Update` で取る。読み戻しは同時に 1 つで、前のが届くまで次を頼まない（#358）。

---

## ネットワーク同期

### 同期変数 (Controller)

```csharp
// Controller.cs + Controller.Playlist.cs + Controller.Sync.cs
[UdonSynced] byte _syncedState;           // PlayerState (Idle/Playing/Paused/Starting)
[UdonSynced] int _handlerIndex;           // 使うプレイヤーの番号
[UdonSynced] bool _handlerFromTrack;      // そのプレイヤーを曲が選んだか
[UdonSynced] string _title;               // トラックタイトル
[UdonSynced] VRCUrl _url;                 // トラックURL
[UdonSynced] byte[] _trackExtension;      // トラックの追加の情報
[UdonSynced] int _trackVersion;           // 何回目に選んだトラックか
[UdonSynced] bool _loop;                  // ループフラグ
[UdonSynced] float _speed;                // 再生速度
[UdonSynced] ulong _repeat;              // リピート区間 (ビットパック)
[UdonSynced] float _syncedVideoTime;     // 同期再生時刻
[UdonSynced] int _syncedServerTimeMs;     // その位置だったときのサーバー時刻 (0 はまだない)
[UdonSynced] float _syncedLength;         // その位置を取った動画が、前の曲のものかもしれないときの長さ (ふだんは 0)
[UdonSynced] float _ownerLength;          // その位置を別のオーナーが引き継いだときの、そのオーナーの動画の長さ (引き継いでいなければ 0)
[UdonSynced] bool _syncedLive;            // その位置が、ライブ配信の開始からの時間か
[UdonSynced] int _activePlaylistIndex;    // アクティブプレイリスト
[UdonSynced] int _playingTrackIndex;      // 再生中トラック番号
[UdonSynced] string _activePlaylistKey;   // 選んだときのプレイリストの識別
[UdonSynced] bool _autoForward;           // 次の曲までの待ち時間のあいだ
[UdonSynced] bool _shuffle;               // シャッフルフラグ
```

### 同期フロー

```
オーナー (操作者)                          他のクライアント
─────────────────                         ─────────────────
PlayTrack()
    │
    ├── _trackVersion を進める
    ├── ShareTrack(track)
    │   _title / _url / _trackExtension
    ├── _syncedState = Starting
    │   (画像は Playing)
    │
    ├── RequestSerialization()  ──sync──>  OnDeserialization()
    │                                          │
    └── LoadTrackLocal(track)                  ├── トラック復元:
        自分の読み込み                         │   BuildSyncedTrack(...)
                                               │
                                               ├── 版・URL・プレイヤーの
                                               │   どれかが変わった場合:
                                               │   └── LoadTrackLocal(track)
                                               │
                                               ├── ApplySyncedState()
                                               │   Starting → 準備して待つ
                                               │   Playing  → Handler.Play()
                                               │   Paused   → Handler.Pause()
                                               │   Idle     → Handler.Stop()
                                               │
                                               ├── 新しい共有の時刻が届いた場合:
                                               │   └── FollowSharedTime() (再生中
                                               │       で、区間の周の分を引いただけ
                                               │       なら、いるべき位置が変わる人だ
                                               │       けが動く: IsRoundsTaken)
                                               │       PlaceVideo(0)。動かした
                                               │       直後で、次のシークが失われるかも
                                               │       しれないあいだ (MovesLostUntil)
                                               │       なら、その時刻まで待つ
                                               │
                                               └── AfterTrackSynced イベント
```

### 時刻同期の仕組み

VRChat の **サーバーの時刻** を使う。だれが、いつ値を送り、いつ合わせるかは [再生の同期](playback-sync.md) にある。

```csharp
// Controller.Sync.cs と Controller.Placement.cs
ShareVideoTime(time):                 // 始まり・ループ: 動画の実際の位置、SetTime: time - _localDelay (区間リピート中は、区間の中へ折り返して)
    _syncedLength = 前の曲の動画かもしれないなら Duration、それ以外は 0
    _ownerLength = 0
    _syncedVideoTime = Clamp(time, 0, Duration)                      // 長さが分からないあいだは、上は切らない
    _syncedServerTimeMs = Networking.GetServerTimeInMilliseconds()   // 自分は合わせ終えたものとして覚える

SharedVideoPlace():                   // 全員にとっての今の位置
    offset = 再生中なら サーバー時刻の差 (秒) × Speed (ライブ配信では 1 倍)、それ以外は 0
    return _syncedVideoTime + offset

ShareVideoPlace():                    // 再生・一時停止・速度の変更の前
    SharedVideoPlace() を、今の時刻で共有し直す                       // 区間リピート中は、区間の中へ折り返して

OwnVideoPlace():                      // 自分の動画がいるべき位置
    一時停止中に自分で選んだ位置 (_placeChosen) があれば、それ       // 区間リピート中は、覚えず、使わない
    return SharedVideoPlace() + _localDelay                          // 区間リピート中は、区間の中へ折り返して

EnsureVideoTime(force):               // ライブ配信 (IsLive) では何もしない
    place = OwnVideoPlace()
    roundDue = 区間リピート中で、共有の位置からのずらし方が、前に動かした先と違う   // 次の周
    leavesBeginning = 前は place < 0 (_beforeBeginning) で、今は place >= 0
    targetTime = Clamp(place, 0, Duration)
    if force または leavesBeginning または roundDue または |VideoTime - targetTime| / Speed >= SYNC_MARGIN (0.9秒):
        SeekLocal(targetTime)            // Unity Video Player が最後のコマを流しているときは、
                                         // 保留する (HoldMove)
```

**特徴**:
- 1 秒ごとに確かめる。動画が進んでいないとき (バッファ中) と、動かしてから 5 秒間は、何もしない。理由は [再生の同期](playback-sync.md#時刻合わせずれの補正) にある
- 速度倍率 (`_speed`) を考慮した時刻計算
- ローカルディレイ (`_localDelay`) によるリップシンク補正。自分の動画だけを動かし、共有の位置には入れない
- 一時停止中は offset = 0 (時刻ドリフトなし)

---

## エラーハンドリングとリトライ

```
OnVideoError(videoError)
    │
    ▼
Controller.AfterVideoErrorOccurred()         (Controller.Events.cs:157-168)
    │
    └── HandleErrorRetry(videoError)         (Controller.Events.cs:170-216)
        │
        ├── AccessDenied → リトライなし、即終了 (return)
        ├── InvalidURL   → リトライなし、即終了 (return)
        │
        ├── PlayerError:
        │   └── フォールバック判定:
        │       _useFallbackAfterErrors > 0 かつ
        │       _errorRetryCount == _useFallbackAfterErrors - 1 の場合:
        │         → Handler.UseFallbackHandler = true
        │           (例: AVPro → Unity に自動切替)
        │       それ以外:
        │         → Handler.UseFallbackHandler = false
        │   └── (break → 下のリトライ処理へ進む)
        │
        ├── RateLimited / Unknown / その他:
        │   └── フォールバック判定なし、直接リトライ処理へ
        │       (switch文の default: break で通過)
        │
        └── [共通リトライ処理] (AccessDenied/InvalidURL以外が到達)
            │
            ├── _errorRetryCount < _maxErrorRetry (デフォルト5):
            │   ├── カウンタ増加
            │   ├── 安全間隔: SAFETY_RETRY_INTERVAL = 5.1秒
            │   └── ErrorRetry() をスケジュール
            │
            └── 最大リトライ超過:
                └── リトライ停止、エラーログ出力
```

**注意**: フォールバックハンドラーへの切替は `PlayerError` のときのみ発生する。`RateLimited` や `Unknown` ではフォールバック無しでリトライのみが行われる。

**ErrorRetry()** (Controller.Events.cs:218-245):
```
ErrorRetry()
    ├── トラックが変更されていたら → キャンセル
    ├── 既に再生中 or URL無効 → キャンセル
    └── Handler.LoadUrl(currentUrl) で再ロード
        └── AfterVideoRetry イベント発火
```

---

## 動画終了とAutoForward

```
OnVideoEnd()
    │
    ▼
Controller.AfterVideoEnded()                 (Controller.Placement.cs)
    │
    ├── 位置を合わせるのを待っているとき (PlaceBooked) と、
    │   区間リピートで戻す前の終わりの知らせ (NoticeIsLate):
    │   └── 知らせずに (EndNews.Held)、1 秒 (後のほうは最大 0.1 秒) 待ってから合わせる。そこも終わりなら、
    │       SettleEnd() が続きを決める → return
    │
    ├── 別の URL の答えが残っているとき (GivesWayUntil):
    │   └── 知らせずに待つ (EndNews.Held)。最後の読み込みから 60 秒の時刻に
    │       確かめ直す。オーナーなら、全員を開始待ちに戻す (HasSharedVideo) → return
    │
    ├── 区間リピート中 (RepeatsSection):
    │   └── 知らせずに (EndNews.Held) 終わりで待ち、次の周で戻る (_CheckRepeat) → return
    │
    ├── オーナー or ローカル:
    │   ├── _forwardInterval >= 0:
    │   │   ├── _autoForward = true
    │   │   └── AutoForward() を _forwardInterval秒後にスケジュール
    │   │       │
    │   │       └── Forward() を呼び出し
    │   │           ├── キューにトラックあり → PlayTrackFromQueue()
    │   │           ├── プレイリスト内 + シャッフル → ランダム選択
    │   │           └── プレイリスト内 → 次のトラック (循環)
    │   │
    │   └── _forwardInterval < 0:
    │       └── SetPlaylistPlace(-1, -1) (自動進行なし)
    │
    ├── _syncedState = Idle
    ├── Handler.Stop()
    └── 全リスナーに AfterVideoEnded 通知
```

---

## 完全なパイプライン図

```
┌────────────────────────────────────────────────────────────────────────────┐
│                  YouTube URL → 再生 パイプライン (YamaPlayer)              │
└────────────────────────────────────────────────────────────────────────────┘

[Phase 1] URL入力
    ユーザー → VRCUrlInputField に URL 入力 → Enter
                    │
                    ▼
            PlayUrl()
            PlayUrlField(inputField)
                    │
            ┌───────┴───────────────────────┐
            │ UrlUtils.IsValidUrl() 検証     │
            │ プロトコル: http(s)/rtsp/rtmp  │
            └───────┬───────────────────────┘
                    │
            ┌───────┴───────┐
            │               │
        (停止中)       (再生中)
            │          モーダルダイアログ
            │            ┌─────┬──────┐
            │          [Cancel][Queue][Play]
            │               │         │
            │     AddUrlToQueue  PlayUrlInternal
            │                        │
            ▼────────────────────────▼
[Phase 2] トラック生成
        PlayUrlInternal(playerType, url)
            │
            ├── InvokeBeforeEvent("BeforeUserPlayTrack")
            │   └── キャンセル可能 (権限チェック等)
            │
            └── PlayTrack(NewTrack(type, "", url))
                    │
[Phase 3] ロード開始
            ChooseTrack(track)
                    │
            ┌───────┴───────────────────────┐
            │ TakeOwnership()               │
            │ Stop()  前の曲は履歴へ        │
            │ SwitchToHandlerIndex(index)   │
            │ 状態 = Starting               │
            │ ShareTrack(track)             │
            │ RequestSerialization()        │
            │ Handler.LoadTrack(track)  ★   │
            │ AfterTrackLoaded イベント     │
            └───────┬───────────────────────┘
                    │
[Phase 4] SDK処理
        ┌───────────┴───────────────┐
        │                           │
   BaseVideoPlayer            ImageViewer
   Handler                    Handler
        │                           │
   _baseVideoPlayer           VRCImageDownloader
   .LoadURL(url)              .DownloadImage(url)
        │                           │
   [VRChat SDK内部]           [VRChat SDK内部]
   URL解決・DL               画像DL
        │                           │
   ┌────┴────┐               ┌─────┴─────┐
   │         │               │           │
 Ready    Error           Success     Error
   │         │               │           │
   ▼         ▼               ▼           ▼
[Phase 5] コールバック
   OnVideoReady()          OnImageLoadSuccess()
        │                        │
        └────────┬───────────────┘
                 ▼
    Controller.AfterVideoReady()
                 │
         ┌───────┴───────────────────────┐
         │ Starting でオーナー           │
         │   → Handler.Play() ★再生開始  │
         │ Starting でほかの人           │
         │   → オーナーの開始を待つ      │
         │ Playing (途中から入った人など)│
         │   → Handler.Play()、共有の    │
         │     時刻の位置へシーク        │
         │ CheckRepeat() 開始            │
         └───────┬───────────────────────┘
                 │
[Phase 6] 再生開始
    Handler.Play() → _baseVideoPlayer.Play()
                 │
    OnVideoStart() → AfterVideoStarted()
         └── Starting のオーナーが Playing と
             位置・時刻を共有 → 全員が再生
                 │
[Phase 7] 再生中
    Controller.Update() 毎フレーム
         └── CheckVideoTime() 1秒毎に時刻同期
    UIController.Update() 毎フレーム
         └── UpdateProgressView() プログレスバー更新 (出ているときだけ)

    BaseVideoPlayerHandler.Update() 毎フレーム
         └── テクスチャ取得 → 変わったときだけ AfterTextureUpdated()
              └── スクリーンに描画

[動画終了時]
    OnVideoEnd() → AfterVideoEnded()
         ├── AutoForward → Forward()
         │   ├── Queue → PlayTrackFromQueue()
         │   ├── Shuffle → ランダム選択
         │   └── Sequential → 次トラック
         └── Stop()
```

---

## Handler パターンの設計

### クラス階層

```
PlayerHandler (abstract)                     PlayerHandler.cs
├── PlayUrl(url)  / LoadUrl(url)             Play即時 / Load後Play
├── Play() / Pause() / Stop()
├── Time, Duration, IsPlaying, IsLive...
├── FallbackHandler                          フォールバック先
└── UseFallbackHandler                       フォールバック有効フラグ
    │
    ├── BaseVideoPlayerHandler (sealed)      BaseVideoPlayerHandler.cs
    │   ├── _baseVideoPlayer (BaseVRCVideoPlayer)
    │   ├── _animator (速度・解像度制御)
    │   ├── Blit処理 (AVPro色空間変換)
    │   └── VRCビデオイベント受信
    │
    └── ImageViewerHandler                   ImageViewerHandler.cs
        ├── VRCImageDownloader
        └── 静的画像表示 (Duration/Time なし)
```

### PlayUrl vs LoadUrl の違い

```
PlayUrl(url):  ロード完了後に自動再生 (_playImmediately = true)
LoadUrl(url):  ロードのみ、再生は Controller が制御
               → AfterVideoReady で SyncedState に応じて Play/Stop
```

YamaPlayer は `LoadUrl` を使い、再生制御を Controller に集約している。

### フォールバックハンドラー

```
例: AVPro → Unity へのフォールバック

AVProHandler (primary)
    │
    ├── _fallbackHandler = UnityHandler
    │
    ├── PlayerError発生 (1回目, _useFallbackAfterErrors=1):
    │   └── UseFallbackHandler = true
    │       └── 以後全操作が _fallbackHandler に委譲
    │
    └── リトライ → UnityHandler.LoadUrl(url)
```

---

## 状態管理

### PlayerState

```csharp
public enum PlayerState
{
    Idle,      // 停止中 (何も再生していない)
    Playing,   // 再生中
    Paused,    // 一時停止中
    Starting,  // 開始待ち (オーナーが再生を始めるまで、準備して待つ)
}
```

iwaSync3 のビットフラグ方式と異なり、YamaPlayer は enum + Handler の実状態の2層管理:

```
SyncedState: ネットワーク同期される意図された状態 (byte)
State:       Handler から導出される実際の状態
             Handler.IsStopped → Idle
             Handler.IsPaused  → Paused
             Handler.IsPlaying → Playing
```

### 状態遷移図

```
        PlayTrack()          AfterVideoReady()
Idle ──────────────→ [Loading] ──────────────→ Playing
  ▲                                              │ │
  │                                              │ │
  │     Stop()              Pause()              │ │
  ├──────────────────────────────────── Playing ◄─┘ │
  │                                     │           │
  │                                     ▼           │
  │                                   Paused        │
  │                                     │           │
  │                         Play()      │           │
  │                    ◄────────────────┘           │
  │                                                  │
  │                    OnVideoEnd()                  │
  ├──────────────────────────────────────────────────┘
  │
  │  Forward() / AutoForward
  └────→ 次のトラック → PlayTrack() → [Loading] → ...
```

---

## イベントシステム

YamaPlayer には **2つの独立したリスナー配列** が存在する。これらは別々のクラスに属し、別々の用途を持つ。

### 1. Controller._listeners[] — After系イベント (Controller.cs)

`YamaPlayerListener[]` 型。Controller が管理し、再生状態変化を通知する。

```
Controller._listeners[] に登録されるもの:
    ├── UIController        (UI更新)
    ├── QueueList          (キュー同期)
    ├── HistoryList        (履歴同期)
    ├── YamaPlayerModule[] (各種モジュール)
    └── 外部カスタムリスナー

登録: Controller.AddListener(listener)
通知: Controller.SendCustomVideoEvent(eventName)
      → 全リスナーに SendCustomEvent() でブロードキャスト
```

**主要イベント一覧**:

| イベント | 発火タイミング |
|---------|--------------|
| `AfterVideoReady` | 動画ロード完了 |
| `AfterVideoStarted` | 再生開始 |
| `AfterVideoPlayed` | 一時停止からの復帰 |
| `AfterVideoPaused` | 一時停止 |
| `AfterVideoStopped` | 停止 (履歴追加) |
| `AfterVideoEnded` | 動画終了 (AutoForward) |
| `AfterVideoErrorOccurred` | エラー発生 |
| `AfterVideoLooped` | ループ再生 |
| `AfterVideoRetry` | エラーリトライ |
| `AfterTrackUpdated` | トラック変更 |
| `AfterTrackLoaded` | トラックロード |
| `AfterTrackSynced` | ネットワーク同期受信 |
| `AfterQueueUpdated` | キュー変更 |
| `AfterHistoryUpdated` | 履歴変更 |
| `AfterPlayerHandlerChanged` | ハンドラー切替 |
| `AfterTextureUpdated` | テクスチャが変わったとき (加わったときにも今のものを 1 回) |
| `AfterTimeChanged` | シーク |
| `AfterSpeedChanged` | 速度変更 |
| `AfterLoopChanged` | ループ切替 |
| `AfterShufflePlayChanged` | シャッフル切替 |
| `AfterVolumeChanged` | 音量変更 |
| `AfterMuteChanged` | ミュート切替 |

### 2. UIController._listeners[] — Before系イベント (UIController.cs:109)

`UdonSharpBehaviour[]` 型。UIController が独自に管理する **別の配列**。ユーザー操作をキャンセルする権限チェック等に使われる。

```
UIController._listeners[] に登録されるもの:
    └── PermissionManagement 等の UI拡張モジュール

登録: UIController.AddListener(listener)
通知: UIController.InvokeBeforeEvent(eventName)
      → 各リスナーに SendCustomEvent()
      → いずれかが CancelCurrentAction() を呼ぶと操作中止
```

```csharp
// UIController.cs:154-165
public bool InvokeBeforeEvent(string eventName)
{
    _actionCancelled = false;
    for (int i = 0; i < _listeners.Length; i++)
    {
        _listeners[i].SendCustomEvent(eventName);
        if (_actionCancelled) break;
    }
    return !_actionCancelled;  // false = 操作キャンセル
}

// 使用例: 権限管理モジュールがキャンセル可能
if (!InvokeBeforeEvent("BeforeUserPlayTrack"))
{
    UpdateUI();
    return;  // 操作キャンセル
}
```

**重要**: この2つのリスナー配列は完全に独立している。Controller の After系イベントと UIController の Before系イベントは異なるイベント基盤で動作する。

---

## 音声制御

```csharp
// Controller.Audio.cs
Volume: 0.0 ~ 1.0 (全AudioSourceに適用)
Mute: true/false
Pitch:
    - ライブ配信 → 常に 1.0
    - UnityVideoPlayer → 常に 1.0
    - AVProVideoPlayer → _speed に追従
```

---

## iwaSync3 との比較

| 項目 | iwaSync3 | YamaPlayer |
|------|----------|------------|
| ファイル数 | 2 (579行 + 179行) | 130+ ファイル |
| 設計パターン | 単一クラス | partial class + Handler + Observer |
| プレイヤー切替 | 手動 (Video/Live ボタン) | トラック単位で自動 |
| プレイリスト | なし (計画中) | 静的Playlist + 動的Queue + History |
| エラー処理 | フラグ表示のみ | 自動リトライ + フォールバック |
| 画像表示 | なし | ImageViewerHandler |
| 時刻同期方式 | ServerTimeInSeconds | NetworkDateTime.Ticks |
| 時刻同期間隔 | 毎フレーム (ドリフトチェック) | 5秒間隔 |
| モジュール拡張 | なし | 10種類のモジュール |
| 多言語対応 | なし | 10言語 |
| 速度制御 | なし | 可変速度 (Animator経由) |
| リピート機能 | なし | 区間リピート (ビットパック) |
| シャッフル | なし | あり |
| 権限管理 | masterOnly フラグ | PermissionManagement モジュール |
