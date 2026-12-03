using System;
using System.Collections;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

/// <summary>
/// スロット選択画面に出す惑星サムネイル（プレイ画面の縮小 PNG）を撮る。
///
/// 撮るのは節目だけ:
/// ・タイトルへ戻るとき（<c>UIcanvasCtrl.ReturnToTitleCoreAsync</c> から）
/// ・アプリ終了時（Alt+F4 を含む。<see cref="Application.wantsToQuit"/> を1度だけ保留して撮る）
///
/// オートセーブ（180秒）では撮らない。代わりに同じ間隔で「縮小画像だけをメモリに持つ」
/// キャッシュを更新しておき、終了時の撮り直しが間に合わなかったときの控えにする。
///
/// ⚠️ <see cref="ScreenCapture.CaptureScreenshotAsTexture"/> はフレームの末尾でしか正しく撮れない。
///    <see cref="Application.wantsToQuit"/> や <c>OnApplicationQuit</c> の中で直接呼んでも
///    その時点のバックバッファは保証されないため、必ず WaitForEndOfFrame を挟むこと。
/// </summary>
[DisallowMultipleComponent]
public class SaveThumbnailCapture : MonoBehaviour
{
    public static SaveThumbnailCapture Instance { get; private set; }

    /// <summary>サムネイルの横幅（px）。高さは画面のアスペクト比から決める。</summary>
    const int THUMBNAIL_WIDTH = 480;

    /// <summary>控え画像を撮り直す間隔（秒）。オートセーブ間隔に合わせてある。</summary>
    const float CACHE_REFRESH_INTERVAL = 180f;

    /// <summary>終了時の撮り直しを諦めるまでの時間（秒）。ここを過ぎたら控えを書いて終了する。</summary>
    const float QUIT_CAPTURE_TIMEOUT_SECONDS = 1.5f;

    /// <summary>
    /// HUD の表示を切り替える手続き。<c>UIcanvasCtrl</c> が起動時に登録する。
    /// 未登録なら HUD が写ったまま撮る（撮れないよりまし）。
    /// </summary>
    public static Action<bool> SetHudVisible;

    /// <summary>直近に撮った縮小画像の生データ（RGBA32）。終了時に撮り直せなかったときの控え。</summary>
    byte[] _cachedRaw;
    int _cachedWidth;
    int _cachedHeight;

    /// <summary>
    /// 控え画像を撮ったときのスロット番号。
    /// ⚠️ この持ち物はシーンを跨いで生き残るので、スロットを切り替えたあとも
    ///    前のスロットの絵が残っている。番号が一致するときだけ使うこと。
    /// </summary>
    int _cachedSlot = -1;

    /// <summary>撮影が走っている最中か。二重起動と、終了保留との競合を防ぐ。</summary>
    bool _isCapturing;

    /// <summary>終了要求を既に1度保留したか。2度目はそのまま終了させる。</summary>
    bool _quitHandled;

    /// <summary>
    /// シーンに置かずに自動生成する。DontDestroyOnLoad なので、スロット切替による
    /// シーン再ロードを跨いでも終了フックと控え画像が生き残る。
    /// </summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Bootstrap()
    {
        if (Instance != null) return;

        var go = new GameObject(nameof(SaveThumbnailCapture));
        go.hideFlags = HideFlags.HideInHierarchy;
        DontDestroyOnLoad(go);
        go.AddComponent<SaveThumbnailCapture>();
    }

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
    }

    void OnEnable()
    {
        Application.wantsToQuit += OnWantsToQuit;
    }

    void OnDisable()
    {
        Application.wantsToQuit -= OnWantsToQuit;
        if (Instance == this) Instance = null;
    }

    void Start()
    {
        // ⚠️ 毎フレームのポーリング（Update）にしないこと。やることは 180 秒に 1 回だけで、
        //    プロジェクト規約も Update の濫用を避ける方針。UniTask の待機なら
        //    破棄トークンで寿命も自動的に切れる。
        RunCacheRefreshLoopAsync(this.GetCancellationTokenOnDestroy()).Forget();
    }

    /// <summary>
    /// 控え画像を一定間隔で撮り直し続ける。プレイ中でないあいだは撮らない。
    /// </summary>
    async UniTaskVoid RunCacheRefreshLoopAsync(CancellationToken token)
    {
        try
        {
            while (true)
            {
                await UniTask.Delay(
                    TimeSpan.FromSeconds(CACHE_REFRESH_INTERVAL),
                    ignoreTimeScale: true,
                    cancellationToken: token);

                SaveManager saveManager = SaveManager.Instance;
                if (saveManager == null || !saveManager.IsPlaySessionActive) continue;
                if (!saveManager.CanWriteSlotThumbnail) continue;

                await RefreshCacheAsync();
            }
        }
        catch (OperationCanceledException)
        {
            // 破棄された。正常終了
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[SaveThumbnailCapture] 控え画像の更新ループが止まりました: {ex.Message}");
        }
    }

    // ---------------------------------------------------------------
    // 公開 API
    // ---------------------------------------------------------------

    /// <summary>
    /// いまの画面を撮って、現在のスロットのサムネイルとしてディスクへ書く。
    /// 撮影中は HUD を隠す（登録されていれば）。
    /// </summary>
    /// <returns>書けたら true。撮れない状況（ゲスト・保存停止中など）では false</returns>
    public async UniTask<bool> CaptureCurrentSlotAsync()
    {
        SaveManager saveManager = SaveManager.Instance;
        if (saveManager == null || !saveManager.CanWriteSlotThumbnail) return false;

        return await CaptureAndWriteAsync(saveManager.GetCurrentSlot(), hideHud: true);
    }

    // ---------------------------------------------------------------
    // 撮影本体
    // ---------------------------------------------------------------

    async UniTask<bool> CaptureAndWriteAsync(int slotNumber, bool hideHud)
    {
        if (_isCapturing) return false;
        _isCapturing = true;

        bool hudHidden = false;
        Texture2D screen = null;
        Texture2D thumbnail = null;

        try
        {
            if (hideHud && SetHudVisible != null)
            {
                SetHudVisible(false);
                hudHidden = true;

                // ⚠️ 1フレーム空けること。CanvasGroup のαを落としたフレームは、
                //    描画順によっては HUD が出たまま合成される。
                await UniTask.Yield(PlayerLoopTiming.Update);
            }

            screen = await CaptureScreenAtEndOfFrameAsync();
            if (screen == null) return false;

            thumbnail = Downscale(screen, THUMBNAIL_WIDTH);
            if (thumbnail == null) return false;

            CacheThumbnail(thumbnail, slotNumber);

            byte[] png = thumbnail.EncodeToPNG();
            return SaveFileManager.WriteSlotThumbnail(slotNumber, png);
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[SaveThumbnailCapture] サムネイルの撮影に失敗しました: {ex.Message}");
            return false;
        }
        finally
        {
            ReleaseTransientTexture(screen);
            ReleaseTransientTexture(thumbnail);
            if (hudHidden) SetHudVisible?.Invoke(true);
            _isCapturing = false;
        }
    }

    /// <summary>控え画像だけを撮り直す（ディスクへは書かない・HUD も隠さない）。</summary>
    async UniTask RefreshCacheAsync()
    {
        if (_isCapturing) return;
        _isCapturing = true;

        Texture2D screen = null;
        Texture2D thumbnail = null;

        // ⚠️ スロット番号は撮る前に読むこと。撮影のあいだにスロットが切り替わりうる
        //    （シーン再ロードを挟むので実際には起きにくいが、番号と絵は必ず対で持つ）。
        int slotNumber = SaveManager.Instance != null ? SaveManager.Instance.GetCurrentSlot() : -1;

        try
        {
            screen = await CaptureScreenAtEndOfFrameAsync();
            if (screen == null) return;

            thumbnail = Downscale(screen, THUMBNAIL_WIDTH);
            if (thumbnail != null) CacheThumbnail(thumbnail, slotNumber);
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[SaveThumbnailCapture] 控え画像の更新に失敗しました: {ex.Message}");
        }
        finally
        {
            ReleaseTransientTexture(screen);
            ReleaseTransientTexture(thumbnail);
            _isCapturing = false;
        }
    }

    /// <summary>
    /// フレームの末尾まで待ってから画面を撮る。
    ///
    /// ⚠️ ここだけコルーチンを使う。<see cref="WaitForEndOfFrame"/> は
    ///    「描画が終わったあと」を表す唯一の待ち合わせで、UniTask の PlayerLoop の
    ///    どの段階もこれと同じ位置には無い（PostLateUpdate は描画の前）。
    /// </summary>
    UniTask<Texture2D> CaptureScreenAtEndOfFrameAsync()
    {
        var completion = new UniTaskCompletionSource<Texture2D>();
        StartCoroutine(CaptureScreenRoutine(completion));
        return completion.Task;
    }

    IEnumerator CaptureScreenRoutine(UniTaskCompletionSource<Texture2D> completion)
    {
        yield return new WaitForEndOfFrame();

        Texture2D captured = null;
        try
        {
            captured = ScreenCapture.CaptureScreenshotAsTexture();
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[SaveThumbnailCapture] 画面の取得に失敗しました: {ex.Message}");
        }

        completion.TrySetResult(captured);
    }

    /// <summary>横幅を指定して縮小した新しいテクスチャを返す。高さは元の縦横比から決める。</summary>
    static Texture2D Downscale(Texture2D source, int width)
    {
        if (source == null || source.width <= 0 || source.height <= 0) return null;

        int height = Mathf.Max(1, Mathf.RoundToInt(width * (source.height / (float)source.width)));

        RenderTexture temp = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);
        RenderTexture previous = RenderTexture.active;

        try
        {
            Graphics.Blit(source, temp);
            RenderTexture.active = temp;

            var result = new Texture2D(width, height, TextureFormat.RGBA32, false);
            result.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            result.Apply(false);
            return result;
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[SaveThumbnailCapture] 縮小に失敗しました: {ex.Message}");
            return null;
        }
        finally
        {
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(temp);
        }
    }

    void CacheThumbnail(Texture2D thumbnail, int slotNumber)
    {
        try
        {
            _cachedRaw = thumbnail.GetRawTextureData();
            _cachedWidth = thumbnail.width;
            _cachedHeight = thumbnail.height;
            _cachedSlot = slotNumber;
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[SaveThumbnailCapture] 控え画像の保持に失敗しました: {ex.Message}");
            _cachedRaw = null;
            _cachedSlot = -1;
        }
    }

    /// <summary>控え画像をディスクへ書く。控えが無い・別スロットのものなら何もしない。</summary>
    bool WriteCachedThumbnail(int slotNumber)
    {
        if (_cachedRaw == null || _cachedWidth <= 0 || _cachedHeight <= 0) return false;

        // ⚠️ 別スロットで撮った絵を書かないこと。書くと、一度も遊んでいないスロットの一覧に
        //    別のセーブの惑星が出る。
        if (_cachedSlot != slotNumber) return false;

        Texture2D texture = null;
        try
        {
            texture = new Texture2D(_cachedWidth, _cachedHeight, TextureFormat.RGBA32, false);
            texture.LoadRawTextureData(_cachedRaw);
            texture.Apply(false);

            return SaveFileManager.WriteSlotThumbnail(slotNumber, texture.EncodeToPNG());
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[SaveThumbnailCapture] 控え画像の書き出しに失敗しました: {ex.Message}");
            return false;
        }
        finally
        {
            ReleaseTransientTexture(texture);
        }
    }

    /// <summary>Play停止後に再開した終了処理でも、一時画像を確実に解放する。</summary>
    static void ReleaseTransientTexture(Texture2D texture)
    {
        if (texture == null) return;
#if UNITY_EDITOR
        // 終了時の非同期処理は、Editorが編集モードへ戻ってから完了することがある。
        if (!Application.isPlaying)
        {
            DestroyImmediate(texture);
            return;
        }
#endif
        Destroy(texture);
    }

    // ---------------------------------------------------------------
    // 終了時
    // ---------------------------------------------------------------

    /// <summary>
    /// 終了要求を1度だけ保留し、フレームを1つ進めてから撮る。
    ///
    /// ⚠️ 必ず1度しか保留しないこと。毎回 false を返すと、撮影が失敗し続ける環境で
    ///    アプリが二度と終了できなくなる。
    /// </summary>
    bool OnWantsToQuit()
    {
        if (_quitHandled) return true;

        SaveManager saveManager = SaveManager.Instance;
        if (saveManager == null || !saveManager.CanWriteSlotThumbnail) return true;

        _quitHandled = true;
        HandleQuitAsync(saveManager.GetCurrentSlot()).Forget();
        return false;
    }

    async UniTaskVoid HandleQuitAsync(int slotNumber)
    {
        try
        {
            // ⚠️ タイムアウトを必ず付けること。撮影が返ってこない環境でも必ず終了させる。
            //    Timeout は内側の待ち合わせを打ち切るだけなので、撮影コルーチンが
            //    残っていても終了処理は進む。
            bool captured = false;
            try
            {
                captured = await CaptureAndWriteAsync(slotNumber, hideHud: true)
                    .Timeout(TimeSpan.FromSeconds(QUIT_CAPTURE_TIMEOUT_SECONDS));
            }
            catch (TimeoutException)
            {
                Debug.LogWarning("[SaveThumbnailCapture] 終了時の撮影が時間内に終わりませんでした。控え画像を使います");
            }

            if (!captured) WriteCachedThumbnail(slotNumber);
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[SaveThumbnailCapture] 終了時のサムネイル処理で例外: {ex.Message}");
        }
        finally
        {
            // ⚠️ どう転んでも必ず終了させること。ここを飛ばすと保留したまま戻らなくなる。
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
    }
}
