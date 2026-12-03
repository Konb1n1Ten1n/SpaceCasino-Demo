using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using TextImport;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

/// <summary>
/// タイトルで「惑星へ降り立つ」を押したあとに出す、セーブスロット選択画面。
///
/// 画面はコードで組み立てる。行数がスロット数（最大5）で決まり、サムネイル・削除ボタン・
/// 確認ダイアログまで含めてこの1枚で完結するため、プレハブに切り出しても
/// Inspector の配線が増えるだけで得が無い。
///
/// ⚠️ 文言は <see cref="SaveSlotSelectTextSet"/> 経由で <c>UIcanvasCtrl</c> から渡す。
///    ここで TextDataSO を直接持つと、シーンに置くたびに参照を張り直すことになる。
/// </summary>
[DisallowMultipleComponent]
public class SaveSlotSelectCtrl : MonoBehaviour
{
    // ---- 見た目（RetroMenuRow の配色に合わせる） ----
    static readonly Color k_ScreenDimColor = SpaceCasino.UI.RetroUiFactory.ScreenDim;
    static readonly Color k_RowNormalBg = OasHudTheme.Card;
    static readonly Color k_RowActiveBg = OasHudTheme.Selected;
    static readonly Color k_RowDisabledBg = OasHudTheme.Detail;
    static readonly Color k_TextNormal = OasHudTheme.Body;
    static readonly Color k_TextActive = OasHudTheme.SelectedText;
    static readonly Color k_TextDisabled = OasHudTheme.Muted;
    static readonly Color k_FrameColor = Color.clear;

    const int REFERENCE_WIDTH = 1920;
    const int REFERENCE_HEIGHT = 1080;

    /// <summary>
    /// タイトルUIより手前に出す。TitleCanvas（-1）と UI Canvas（0）より十分大きい値。
    /// </summary>
    const int CANVAS_SORTING_ORDER = 500;

    const float ROW_HEIGHT = 132f;
    const float ROW_SPACING = 10f;
    const float THUMBNAIL_WIDTH = 192f;

    // ---- 削除ボタン（行の右下に小さく置く） ----
    const float DELETE_WIDTH = 120f;
    const float DELETE_HEIGHT = 34f;
    const float DELETE_FONT_SIZE = 18f;

    /// <summary>行の右端・下端からの余白。サムネイルの余白（12）に合わせる。</summary>
    const float DELETE_MARGIN = 12f;

    /// <summary>詳細テキストと削除ボタンのあいだに空ける横の余白。</summary>
    const float DELETE_TEXT_GAP = 16f;

    /// <summary>見出しの右余白。削除ボタンは下に寄っているので、見出しは端まで使える。</summary>
    const float HEADING_RIGHT_MARGIN = 24f;

    /// <summary>
    /// 行の強調の抑制を解く方向入力の大きさ。スティックのわずかなドリフトで解けないようにする。
    ///
    /// ⚠️ これは Unity 側の連射判定（<c>InputSystemUIInputModule.ProcessNavigation</c> は
    ///    入力がちょうど 0 に戻るまで <c>consecutiveMoveCount</c> をリセットしない）とは
    ///    別の基準である。いま食い違いが表に出ないのは、EventSystem の move が
    ///    <c>DefaultInputActions</c> の Navigate で、2DVector コンポジットが既定の
    ///    DigitalNormalized＝出力が離散値だから（実測）。
    ///    入力アセットを Analog に変える／別の move アクションを挿す場合は、ここも一緒に見直すこと。
    /// </summary>
    const float NAVIGATION_RELEASE_THRESHOLD = 0.5f;

    /// <summary>選択結果。0 は「選ばずに閉じた」。</summary>
    int _result;
    bool _isClosed;

    Canvas _canvas;
    RectTransform _rowContainer;
    CanvasGroup _confirmGroup;
    TMP_Text _confirmMessage;

    /// <summary>「戻る」。行の明示ナビゲーションの終端に繋ぐので参照を持っておく。</summary>
    Button _backButton;

    /// <summary>削除確認の「削除する」「やめる」。確認中はフォーカスをこの2つに閉じ込める。</summary>
    Button _confirmYes;
    Button _confirmNo;

    /// <summary>削除確認を出す直前に選ばれていたもの。取り消したらここへフォーカスを戻す。</summary>
    GameObject _selectedBeforeConfirm;

    /// <summary>
    /// 行を強調してよいか。false のあいだは選択そのものを作らない。
    ///
    /// ⚠️ <see cref="SaveSlotRowView"/> は選択とホバーを同じクリーム反転で描く。
    ///    マウスで開いた直後に1行目を選ぶと「触っていない行がホバーして見える」うえ、
    ///    <see cref="SaveSlotDeleteReveal"/> 経由でその行の削除ボタンまで出てしまう。
    ///    ゲームパッドで開いたときだけ最初から立て、それ以外は方向入力が来るまで待つ。
    /// </summary>
    bool _navigationHighlightAllowed;

    /// <summary>抑制が解けたときに選ぶ行。<see cref="RebuildRows"/> が最新のものへ差し替える。</summary>
    GameObject _initialSelection;

    /// <summary>
    /// この画面が開いてから、方向入力が一度でもニュートラルに戻ったか。
    ///
    /// ⚠️ これを見ずに抑制を解かないこと。タイトルを矢印キーで送り、キーを離さないまま
    ///    決定を押してこの画面へ来ると、開いた瞬間の残留入力を「この画面への操作」と
    ///    取り違えて1行目が光る。UIcanvasCtrl 側の
    ///    <c>m_WaitForStartMenuNavigationRelease</c> と同じ考え方。
    /// </summary>
    bool _navigationInputReleased;

    SaveSlotSelectTextSet _texts;
    Func<TextDataSO, string, string> _resolveText;
    Func<TMP_FontAsset> _resolveFont;

    /// <summary>前後関係とレイヤーを合わせる相手（タイトルUIのキャンバス）を解決する。</summary>
    Func<Canvas> _resolveReferenceCanvas;

    /// <summary>この画面のオブジェクトに設定するレイヤー。<see cref="ApplyCanvasRenderMode"/> が決める。</summary>
    int _uiLayer;

    /// <summary>行の描画に使ったサムネイル。閉じるときに全部破棄する。</summary>
    readonly List<Texture2D> _thumbnailTextures = new List<Texture2D>();

    /// <summary>サムネイル用に作った Sprite。Texture と同じく明示的に破棄しないと残る。</summary>
    readonly List<Sprite> _thumbnailSprites = new List<Sprite>();

    /// <summary>削除の確認待ちで押された結果を受け取る。</summary>
    UniTaskCompletionSource<bool> _confirmCompletion;

    /// <summary>
    /// 削除の一連の流れ（確認 → 削除 → 一覧の作り直し）を走らせている最中か。
    /// ⚠️ 確認を閉じた時点ではなく、作り直しが終わるまで立てたままにすること。
    ///    <see cref="DeleteFlowAsync"/> の説明を読むこと。
    /// </summary>
    bool _isDeleting;

    /// <summary>いま開いているか。二重に開かせないために UIcanvasCtrl が見る。</summary>
    public bool IsOpen { get; private set; }

    /// <summary>
    /// 画面を開き、スロットが選ばれるか閉じられるまで待つ。
    /// </summary>
    /// <returns>選ばれたスロット番号（1〜）。選ばずに閉じたときは 0</returns>
    public static async UniTask<int> ShowAsync(
        SaveSlotSelectTextSet texts,
        Func<TextDataSO, string, string> resolveText,
        Func<TMP_FontAsset> resolveFont,
        Func<Canvas> resolveReferenceCanvas,
        CancellationToken token)
    {
        var go = new GameObject(nameof(SaveSlotSelectCtrl));
        var ctrl = go.AddComponent<SaveSlotSelectCtrl>();
        ctrl._texts = texts ?? new SaveSlotSelectTextSet();
        ctrl._resolveText = resolveText;
        ctrl._resolveFont = resolveFont;
        ctrl._resolveReferenceCanvas = resolveReferenceCanvas;

        try
        {
            return await ctrl.RunAsync(token);
        }
        finally
        {
            if (ctrl != null) ctrl.Cleanup();
            if (go != null) Destroy(go);
        }
    }

    async UniTask<int> RunAsync(CancellationToken token)
    {
        IsOpen = true;
        _result = 0;
        _isClosed = false;

        SaveManager saveManager = SaveManager.Instance;
        List<SaveSlotInfo> slots = saveManager != null
            ? await saveManager.LoadAllSlotInfosAsync()
            : new List<SaveSlotInfo>();

        // 物語の進行度（タイトル用）を、いま読んだ一覧から取り直す。
        // ⚠️ null ガードの中に入れること。上は三項式で saveManager が null でも通る。
        // ⚠️ ここで RefreshStoryTitleStageAsync を呼ばないこと。同じ操作で5スロットの復号が2回走る。
        // ⚠️ allowLower は false。開いただけで下げてよいのは削除のときだけである。
        if (saveManager != null) saveManager.NoteSlotInfos(slots, allowLower: false);

        BuildUi();
        RebuildRows(slots);

        // 閉じるまで待つ。破棄トークンが飛んだら「選ばずに閉じた」として抜ける。
        // ⚠️ 単なる待機ではなく毎フレーム方向入力を見張る。Update() を足さずに済ませるため、
        //    この待機ループに相乗りさせている（プロジェクト規約: Update より UniTask フロー）。
        // ⚠️ タイミングは LastUpdate。PlayerLoopTiming.Update は Update フェーズの「先頭」に
        //    差し込まれる（UniTask の PlayerLoopHelper が injectOnFirst:true で入れている）ので、
        //    EventSystem.Update より前に走る。そこで選択を割り当てると、同じフレームに
        //    InputSystemUIInputModule が「選択あり＋方向入力あり」を見て移動イベントを飛ばし、
        //    最初の1回で1行目を飛び越して2行目が選ばれる。
        try
        {
            while (!_isClosed)
            {
                TryReleaseNavigationHighlight();
                await UniTask.Yield(PlayerLoopTiming.LastUpdate, token);
            }
        }
        catch (OperationCanceledException)
        {
            _result = 0;
        }
        catch (Exception e)
        {
            // 待機ループには入力の読み取りが同居している。黙って閉じると原因が追えないので必ず残す
            Debug.LogError($"[SaveSlotSelectCtrl] スロット選択の待機中にエラーが発生しました: {e.Message}");
            _result = 0;
        }

        IsOpen = false;
        return _result;
    }

    void Cleanup()
    {
        DisposeThumbnails();

        // 確認待ちのまま破棄されると、待っている側が永久に返らない
        _confirmCompletion?.TrySetResult(false);
        _confirmCompletion = null;
    }

    /// <summary>サムネイル用に確保した Texture と Sprite を破棄する。</summary>
    void DisposeThumbnails()
    {
        foreach (Sprite sprite in _thumbnailSprites)
        {
            if (sprite != null) Destroy(sprite);
        }
        _thumbnailSprites.Clear();

        foreach (Texture2D texture in _thumbnailTextures)
        {
            if (texture != null) Destroy(texture);
        }
        _thumbnailTextures.Clear();
    }

    void OnDestroy()
    {
        Cleanup();
    }

    string Text(TextDataSO so, string fallback)
    {
        return _resolveText != null ? _resolveText(so, fallback) : fallback;
    }

    TMP_FontAsset Font()
    {
        return _resolveFont?.Invoke();
    }

    // ---------------------------------------------------------------
    // 画面の組み立て
    // ---------------------------------------------------------------

    void BuildUi()
    {
        _canvas = gameObject.AddComponent<Canvas>();
        ApplyCanvasRenderMode();

        CanvasScaler scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(REFERENCE_WIDTH, REFERENCE_HEIGHT);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        gameObject.AddComponent<GraphicRaycaster>();

        // 背景の暗幕。クリックを裏（タイトルのボタン）へ通さない役目も兼ねる
        Image dim = CreateImage(transform, "Dim", k_ScreenDimColor, blockRaycast: true);
        Stretch(dim.rectTransform);

        // 見出し
        TMP_Text title = CreateText(
            transform, "Title", Text(_texts.Title, "セーブデータを選ぶ"), 46f, TextAlignmentOptions.Center);
        RectTransform titleRect = title.rectTransform;
        titleRect.anchorMin = new Vector2(0.5f, 1f);
        titleRect.anchorMax = new Vector2(0.5f, 1f);
        titleRect.pivot = new Vector2(0.5f, 1f);
        titleRect.anchoredPosition = new Vector2(0f, -72f);
        titleRect.sizeDelta = new Vector2(900f, 60f);

        // 行を並べる箱
        var containerGo = new GameObject("Rows", typeof(RectTransform));
        containerGo.transform.SetParent(transform, false);
        _rowContainer = (RectTransform)containerGo.transform;
        _rowContainer.anchorMin = new Vector2(0.5f, 0.5f);
        _rowContainer.anchorMax = new Vector2(0.5f, 0.5f);
        _rowContainer.pivot = new Vector2(0.5f, 0.5f);
        _rowContainer.anchoredPosition = new Vector2(0f, -20f);
        _rowContainer.sizeDelta = new Vector2(1120f, 760f);

        VerticalLayoutGroup layout = containerGo.AddComponent<VerticalLayoutGroup>();
        layout.spacing = ROW_SPACING;
        layout.childAlignment = TextAnchor.UpperCenter;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;

        // 戻る
        Button back = CreateButton(transform, "Back", Text(_texts.Back, "戻る"), 30f, () => Close(0));
        _backButton = back;
        RectTransform backRect = (RectTransform)back.transform;
        backRect.anchorMin = new Vector2(0.5f, 0f);
        backRect.anchorMax = new Vector2(0.5f, 0f);
        backRect.pivot = new Vector2(0.5f, 0f);
        backRect.anchoredPosition = new Vector2(0f, 56f);
        backRect.sizeDelta = new Vector2(320f, 64f);

        BuildConfirmDialog();
        ApplyUiLayer();
    }

#if UNITY_EDITOR
    /// <summary>実データを読まず、製品版と同じ行・確認窓を表示する。</summary>
    public static SaveSlotSelectCtrl CreateEditorPreview(Canvas reference, TMP_FontAsset font, bool confirm)
    {
        var go = new GameObject("OasSaveSlotPreview", typeof(RectTransform));
        go.hideFlags = HideFlags.HideAndDontSave;
        var ctrl = go.AddComponent<SaveSlotSelectCtrl>();
        ctrl._texts = new SaveSlotSelectTextSet();
        ctrl._resolveFont = () => font;
        ctrl._resolveReferenceCanvas = () => reference;
        ctrl.BuildUi();
        ctrl.CreateRow(new SaveSlotInfo { SlotNumber = 1, State = SaveSlotState.Ready, CharacterName = "プレイヤー",
            StarChip = 12800, MaxReachedGrowthStage = 2, PlayTimeSeconds = 9300, SaveTimestamp = 1791072000 });
        ctrl.CreateRow(SaveSlotInfo.CreateEmpty(2));
        ctrl.CreateRow(new SaveSlotInfo { SlotNumber = 3, State = SaveSlotState.Unreadable });
        ctrl.CreateRow(new SaveSlotInfo { SlotNumber = 4, State = SaveSlotState.TooNew });
        ctrl._confirmMessage.text = "スロット1のセーブデータを削除しますか？";
        ctrl._confirmGroup.gameObject.SetActive(confirm);
        ctrl._confirmGroup.alpha = confirm ? 1 : 0;
        ctrl._confirmGroup.blocksRaycasts = false;
        ctrl.ApplyUiLayer();
        if (go.TryGetComponent(out GraphicRaycaster raycaster)) raycaster.enabled = false;
        foreach (Button button in go.GetComponentsInChildren<Button>(true)) button.onClick.RemoveAllListeners();
        ctrl.enabled = false;
        return ctrl;
    }
#endif

    /// <summary>
    /// このキャンバスの描画方法を決める。
    ///
    /// ⚠️ ScreenSpaceOverlay では手前に出ない。このプロジェクトのタイトルUIは
    ///    オーバーレイ「カメラ」（URP のカメラスタックの最後）で描かれており、
    ///    実測でそちらが Screen Space - Overlay のキャンバスより後に合成される。
    ///    sortingOrder を 32767 まで上げてもタイトルメニューが手前に出たままだった。
    ///    そのため、タイトルUIと同じカメラ・同じ距離に載せて sortingOrder で前後を決める。
    ///
    /// ⚠️ 同時にレイヤーも揃えること（<see cref="ApplyUiLayer"/>）。あのカメラの
    ///    カリングマスクは UI レイヤーだけなので、既定の Default レイヤーのままだと
    ///    画面ごと消える（実測）。
    /// </summary>
    void ApplyCanvasRenderMode()
    {
        _canvas.sortingOrder = CANVAS_SORTING_ORDER;

        Canvas reference = _resolveReferenceCanvas?.Invoke();
        if (reference == null ||
            reference.renderMode != RenderMode.ScreenSpaceCamera ||
            reference.worldCamera == null ||
            !reference.worldCamera.isActiveAndEnabled)
        {
            // 参照先が見つからない・止まっているときは素の全画面表示にする。
            // 前後関係は保証できないが、何も出ないよりはよい。
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _uiLayer = gameObject.layer;
            return;
        }

        _canvas.renderMode = RenderMode.ScreenSpaceCamera;
        _canvas.worldCamera = reference.worldCamera;
        _canvas.planeDistance = reference.planeDistance;
        _uiLayer = reference.gameObject.layer;
    }

    /// <summary>
    /// 画面を構成する全オブジェクトのレイヤーを揃える。
    /// ⚠️ 行を作り直したあとにも必ず呼ぶこと。あとから足した行だけレイヤーが違うと、
    ///    その行だけカメラのカリングで消える。
    /// </summary>
    void ApplyUiLayer()
    {
        ApplyLayerRecursively(transform, _uiLayer);
    }

    static void ApplyLayerRecursively(Transform target, int layer)
    {
        target.gameObject.layer = layer;
        for (int i = 0; i < target.childCount; i++)
            ApplyLayerRecursively(target.GetChild(i), layer);
    }

    void BuildConfirmDialog()
    {
        var go = new GameObject("DeleteConfirm", typeof(RectTransform));
        go.transform.SetParent(transform, false);
        Stretch((RectTransform)go.transform);

        _confirmGroup = go.AddComponent<CanvasGroup>();
        _confirmGroup.alpha = 0f;
        _confirmGroup.interactable = false;
        _confirmGroup.blocksRaycasts = false;

        // ⚠️ 確認ダイアログの暗幕は必ずクリックを塞ぐこと。塞がないと、確認中に後ろの
        //    行や別スロットの削除ボタンを押せてしまう。
        Image dim = CreateImage(go.transform, "Dim", new Color(0f, 0f, 0f, 0.72f), blockRaycast: true);
        Stretch(dim.rectTransform);

        Image panel = CreateImage(go.transform, "Panel", k_RowNormalBg, blockRaycast: true);
        RectTransform panelRect = panel.rectTransform;
        panelRect.anchorMin = new Vector2(0.5f, 0.5f);
        panelRect.anchorMax = new Vector2(0.5f, 0.5f);
        panelRect.pivot = new Vector2(0.5f, 0.5f);
        panelRect.sizeDelta = new Vector2(820f, 320f);
        AddFrame(panelRect);

        _confirmMessage = CreateText(panel.transform, "Message", string.Empty, 30f, TextAlignmentOptions.Center);
        RectTransform messageRect = _confirmMessage.rectTransform;
        messageRect.anchorMin = new Vector2(0f, 1f);
        messageRect.anchorMax = new Vector2(1f, 1f);
        messageRect.pivot = new Vector2(0.5f, 1f);
        messageRect.offsetMin = new Vector2(40f, 0f);
        messageRect.offsetMax = new Vector2(-40f, -40f);
        messageRect.sizeDelta = new Vector2(messageRect.sizeDelta.x, 150f);

        Button yes = CreateButton(
            panel.transform, "Yes", Text(_texts.DeleteConfirmYes, "削除する"), 28f,
            () => ResolveConfirm(true));
        RectTransform yesRect = (RectTransform)yes.transform;
        yesRect.anchorMin = new Vector2(0.5f, 0f);
        yesRect.anchorMax = new Vector2(0.5f, 0f);
        yesRect.pivot = new Vector2(1f, 0f);
        yesRect.anchoredPosition = new Vector2(-20f, 44f);
        yesRect.sizeDelta = new Vector2(280f, 64f);

        Button no = CreateButton(
            panel.transform, "No", Text(_texts.DeleteConfirmNo, "やめる"), 28f,
            () => ResolveConfirm(false));
        RectTransform noRect = (RectTransform)no.transform;
        noRect.anchorMin = new Vector2(0.5f, 0f);
        noRect.anchorMax = new Vector2(0.5f, 0f);
        noRect.pivot = new Vector2(0f, 0f);
        noRect.anchoredPosition = new Vector2(20f, 44f);
        noRect.sizeDelta = new Vector2(280f, 64f);

        _confirmYes = yes;
        _confirmNo = no;

        // ⚠️ 確認中はフォーカスをこの2つの中だけで回すこと。行と削除ボタンは明示ナビゲーションで
        //    繋いでいないのでここからは出られないが、この2つを自動ナビゲーションのままにすると
        //    暗幕の裏の行や「戻る」へ抜けてしまう。
        SetNavigation(yes, null, null, null, no);
        SetNavigation(no, null, null, yes, null);

        go.SetActive(false);
    }

    // ---------------------------------------------------------------
    // 行
    // ---------------------------------------------------------------

    /// <summary>
    /// スロット一覧を並べ替えて行を作り直す。
    ///
    /// 並び順は「最後にセーブした順（新しいものが上）」。読めないスロットはその下、
    /// 空きスロットは一番下に、どちらもスロット番号の小さい順で並べる。
    /// </summary>
    void RebuildRows(List<SaveSlotInfo> slots)
    {
        // ⚠️ Destroy はフレーム末尾まで効かない。親から外してから消さないと、
        //    消えるはずの行が VerticalLayoutGroup の計算に1フレーム残って高さがずれる。
        for (int i = _rowContainer.childCount - 1; i >= 0; i--)
        {
            Transform child = _rowContainer.GetChild(i);
            child.SetParent(null, false);
            Destroy(child.gameObject);
        }

        DisposeThumbnails();

        var sorted = new List<SaveSlotInfo>(slots);
        sorted.Sort(CompareForDisplay);

        GameObject firstSelectable = null;
        var navRows = new List<RowNav>();

        foreach (SaveSlotInfo info in sorted)
        {
            RowNav row = CreateRow(info);
            navRows.Add(row);

            if (firstSelectable == null && row.RowSelectable && row.Row != null)
                firstSelectable = row.Row.gameObject;
        }

        ApplyExplicitNavigation(navRows);

        // ⚠️ 行を足したあとに必ずレイヤーを揃えること。揃え忘れると、
        //    タイトルUIカメラのカリングマスクから外れて行だけが描画されない。
        ApplyUiLayer();

        ApplyInitialSelection(firstSelectable);
    }

    /// <summary>
    /// 行を作り直した直後の選択状態を決める。
    ///
    /// ⚠️ 無条件に選ばないこと。ここで選ぶと、マウスで開いただけの画面でも1行目が
    ///    クリーム反転し、削除ボタンまで出る（<see cref="_navigationHighlightAllowed"/>）。
    /// </summary>
    void ApplyInitialSelection(GameObject firstSelectable)
    {
        // 選べる行が1つも無いときは「戻る」を受け皿にする。
        // 繋がないと、ゲームパッドではこの画面から出られなくなる。
        _initialSelection = firstSelectable != null
            ? firstSelectable
            : (_backButton != null ? _backButton.gameObject : null);

        if (EventSystem.current == null) return;

        if (!_navigationHighlightAllowed && IsGamepadActive())
            _navigationHighlightAllowed = true;

        EventSystem.current.SetSelectedGameObject(
            _navigationHighlightAllowed ? _initialSelection : null);
    }

    /// <summary>
    /// 方向入力が来ていたら抑制を解き、まだ何も選ばれていなければ最初の行を選ぶ。
    /// 閉じるまで毎フレーム呼ばれる。
    ///
    /// ⚠️ 「一度解いたら以後は何もしない」にしないこと。暗幕をクリックすると
    ///    EventSystem は選択を null に戻すので、そこで打ち切ると選択の起点を失ったまま
    ///    キーボード／ゲームパッドの行送りが二度と効かなくなる（ネイティブナビゲーションは
    ///    選択中のオブジェクトが無いと移動イベントを飛ばさない）。
    ///    毎フレーム「方向入力があって、かつ何も選ばれていなければ起点を置き直す」まで行う。
    /// </summary>
    void TryReleaseNavigationHighlight()
    {
        // ⚠️ 削除確認を出しているあいだは何もしないこと。暗幕やパネルの余白をクリックすると
        //    EventSystem は選択を null に戻すので、そこで行を選び直すと確認ダイアログの「裏」に
        //    フォーカスが乗る。決定は選択中のオブジェクトへ直接飛び、CanvasGroup.blocksRaycasts では
        //    止まらないため、確認を出したままその行で遊び始めてしまう。
        //    確認中のフォーカスは ShowConfirmAsync / ResolveConfirm の持ち物である。
        if (_confirmCompletion != null) return;

        bool actuated = ReadNavigationInput().sqrMagnitude >=
            NAVIGATION_RELEASE_THRESHOLD * NAVIGATION_RELEASE_THRESHOLD;

        // 開いた時点で倒れっぱなしの入力は、この画面への操作ではない。一度離すまで数えない
        if (!_navigationInputReleased)
        {
            if (!actuated) _navigationInputReleased = true;
            return;
        }

        if (!actuated) return;

        _navigationHighlightAllowed = true;

        if (EventSystem.current == null) return;

        // ⚠️ 既に何かが選ばれているなら奪わないこと。ここで非 null なのは
        //    「行や削除ボタンをクリックした」「削除確認が開いている」「行送りで移動した」
        //    のいずれかであり、どれもフォーカスの持ち主はそちらである。
        if (EventSystem.current.currentSelectedGameObject != null) return;

        if (_initialSelection != null)
            EventSystem.current.SetSelectedGameObject(_initialSelection);
    }

    /// <summary>
    /// ゲームパッド／キーボードの方向入力。
    ///
    /// ⚠️ 自前でキーやスティックを列挙しないこと。行そのものの移動は EventSystem の
    ///    ネイティブナビゲーション（行と削除ボタンに張った明示ナビゲーション）が担っているので、
    ///    それと同じ move アクションを読む。別の入力源を足すと「押したのに動かない」
    ///    「動いたのに強調されない」がずれて出る。
    /// </summary>
    static Vector2 ReadNavigationInput()
    {
        InputSystemUIInputModule inputModule = EventSystem.current != null
            ? EventSystem.current.currentInputModule as InputSystemUIInputModule
            : null;
        if (inputModule == null) return Vector2.zero;

        InputAction move = inputModule.move != null ? inputModule.move.action : null;
        return move != null ? move.ReadValue<Vector2>() : Vector2.zero;
    }

    /// <summary>いまの入力デバイスがゲームパッドか。判定は UIcanvasCtrl が一元管理している。</summary>
    static bool IsGamepadActive()
    {
        UIcanvasCtrl ui = CameraManager.Instance != null ? CameraManager.Instance.UICanvasCtrl : null;
        return ui != null && ui.IsGamepadActive;
    }

    /// <summary>表示順の比較。<see cref="RebuildRows"/> の説明と対で読むこと。</summary>
    static int CompareForDisplay(SaveSlotInfo a, SaveSlotInfo b)
    {
        int rankA = DisplayRank(a);
        int rankB = DisplayRank(b);
        if (rankA != rankB) return rankA.CompareTo(rankB);

        // 同じ段では、セーブがあるものは新しい順。無いものは番号順
        if (rankA == 0)
        {
            int byTime = b.SaveTimestamp.CompareTo(a.SaveTimestamp);
            if (byTime != 0) return byTime;
        }

        return a.SlotNumber.CompareTo(b.SlotNumber);
    }

    static int DisplayRank(SaveSlotInfo info)
    {
        if (info.State == SaveSlotState.Ready) return 0;
        if (info.State == SaveSlotState.Empty) return 2;
        return 1;   // Unreadable / TooNew
    }

    /// <summary>
    /// 明示ナビゲーションを張るために、行ごとの Selectable を覚えておく入れ物。
    /// MonoBehaviour ではないので入れ子にしてよい。
    /// </summary>
    struct RowNav
    {
        /// <summary>行そのもの。選べない行（読めない・新しすぎる）でも null にはならない。</summary>
        public Button Row;

        /// <summary>削除ボタン。空きスロットの行では null。</summary>
        public Button Delete;

        /// <summary>この行を選んで遊び始められるか（＝<see cref="Row"/> が interactable か）。</summary>
        public bool RowSelectable;
    }

    RowNav CreateRow(SaveSlotInfo info)
    {
        var rowGo = new GameObject($"Slot{info.SlotNumber}", typeof(RectTransform));
        rowGo.transform.SetParent(_rowContainer, false);

        LayoutElement layoutElement = rowGo.AddComponent<LayoutElement>();
        layoutElement.preferredHeight = ROW_HEIGHT;
        layoutElement.minHeight = ROW_HEIGHT;

        Image background = rowGo.AddComponent<Image>();
        background.color = info.IsSelectable ? k_RowNormalBg : k_RowDisabledBg;
        AddFrame((RectTransform)rowGo.transform);

        var texts = new List<TMP_Text>();

        // サムネイル（無いときは枠だけ残す）
        Image thumbnail = CreateImage(rowGo.transform, "Thumbnail", new Color(0f, 0f, 0f, 0.55f));
        RectTransform thumbnailRect = thumbnail.rectTransform;
        thumbnailRect.anchorMin = new Vector2(0f, 0f);
        thumbnailRect.anchorMax = new Vector2(0f, 1f);
        thumbnailRect.pivot = new Vector2(0f, 0.5f);
        thumbnailRect.offsetMin = new Vector2(12f, 12f);
        thumbnailRect.offsetMax = new Vector2(12f + THUMBNAIL_WIDTH, -12f);
        ApplyThumbnail(thumbnail, info);

        // 見出し行（スロット番号 ＋ 状態またはキャラクター名）
        TMP_Text heading = CreateText(
            rowGo.transform, "Heading", BuildHeading(info), 30f, TextAlignmentOptions.Left);
        RectTransform headingRect = heading.rectTransform;
        headingRect.anchorMin = new Vector2(0f, 1f);
        headingRect.anchorMax = new Vector2(1f, 1f);
        headingRect.pivot = new Vector2(0f, 1f);
        headingRect.offsetMin = new Vector2(THUMBNAIL_WIDTH + 32f, 0f);
        headingRect.offsetMax = new Vector2(-HEADING_RIGHT_MARGIN, -14f);
        headingRect.sizeDelta = new Vector2(headingRect.sizeDelta.x, 40f);
        texts.Add(heading);

        // 詳細行（チップ・緑化段階・プレイ時間・最終セーブ）
        TMP_Text detail = CreateText(
            rowGo.transform, "Detail", BuildDetail(info), 22f, TextAlignmentOptions.TopLeft);
        RectTransform detailRect = detail.rectTransform;
        detailRect.anchorMin = new Vector2(0f, 0f);
        detailRect.anchorMax = new Vector2(1f, 1f);
        detailRect.pivot = new Vector2(0f, 0.5f);
        detailRect.offsetMin = new Vector2(THUMBNAIL_WIDTH + 32f, 14f);

        // ⚠️ 詳細の下端は削除ボタンと同じ高さに来る。右端は必ずボタンの手前で止めること。
        detailRect.offsetMax = new Vector2(-(DELETE_MARGIN + DELETE_WIDTH + DELETE_TEXT_GAP), -58f);
        texts.Add(detail);

        // 行そのものを押すと選択
        Button selectButton = rowGo.AddComponent<Button>();
        selectButton.transition = Selectable.Transition.None;
        selectButton.targetGraphic = background;
        selectButton.interactable = info.IsSelectable;
        int slotNumber = info.SlotNumber;
        selectButton.onClick.AddListener(() => OnRowClicked(slotNumber));

        SaveSlotRowView rowView = AttachRowView(rowGo, selectButton, background, texts);

        // 削除ボタン（空きスロットには出さない）。行の右下に小さく置き、
        // その行か削除ボタン自身が選択・ホバーされている間だけ見せる。
        Button delete = null;
        if (info.CanDelete)
        {
            delete = CreateButton(
                rowGo.transform, "Delete", Text(_texts.Delete, "削除"), DELETE_FONT_SIZE,
                () => OnDeleteClicked(slotNumber));
            RectTransform deleteRect = (RectTransform)delete.transform;
            deleteRect.anchorMin = new Vector2(1f, 0f);
            deleteRect.anchorMax = new Vector2(1f, 0f);
            deleteRect.pivot = new Vector2(1f, 0f);
            deleteRect.anchoredPosition = new Vector2(-DELETE_MARGIN, DELETE_MARGIN);
            deleteRect.sizeDelta = new Vector2(DELETE_WIDTH, DELETE_HEIGHT);

            var deleteGroup = delete.gameObject.AddComponent<CanvasGroup>();
            delete.TryGetComponent(out SaveSlotRowView deleteView);

            var reveal = delete.gameObject.AddComponent<SaveSlotDeleteReveal>();
            reveal.Setup(deleteGroup, rowView, deleteView);
        }

        return new RowNav
        {
            Row = selectButton,
            Delete = delete,
            RowSelectable = info.IsSelectable,
        };
    }

    /// <summary>
    /// 行と削除ボタンにゲームパッド用の明示ナビゲーションを張る。
    ///
    /// 縦は「行の列」と「削除ボタンの列」を別々に繋ぎ、横で列を行き来する。
    /// 削除ボタンが行の右下へ寄ったぶん、自動ナビゲーションでは「右」が
    /// 隣の行の削除ボタンへ流れやすくなるため、ここで固定する。
    ///
    /// ⚠️ 選べない行（読めない・新しすぎるセーブ）は縦の連結から外すこと。
    ///    Explicit の遷移先は interactable を見ずに選ばれるので、繋ぐと
    ///    操作を受け付けない行にフォーカスが居座って動かせなくなる。
    ///
    /// ⚠️ 各列の末尾から「下」で「戻る」へ抜けられるようにすること。繋ぎ忘れると
    ///    ゲームパッドだけではこの画面から出られなくなる。
    /// </summary>
    void ApplyExplicitNavigation(List<RowNav> rows)
    {
        // 行の列（選べる行だけ）と、そのペアの削除ボタン
        var rowColumn = new List<Button>();
        var rowPartner = new List<Button>();

        // 削除ボタンの列と、そのペアの行（選べない行では null）
        var deleteColumn = new List<Button>();
        var deletePartner = new List<Button>();

        foreach (RowNav nav in rows)
        {
            if (nav.RowSelectable && nav.Row != null)
            {
                rowColumn.Add(nav.Row);
                rowPartner.Add(nav.Delete);
            }

            if (nav.Delete != null)
            {
                deleteColumn.Add(nav.Delete);
                deletePartner.Add(nav.RowSelectable ? nav.Row : null);
            }
        }

        for (int i = 0; i < rowColumn.Count; i++)
        {
            SetNavigation(
                rowColumn[i],
                i > 0 ? rowColumn[i - 1] : null,
                i + 1 < rowColumn.Count ? rowColumn[i + 1] : _backButton,
                null,
                rowPartner[i]);
        }

        for (int i = 0; i < deleteColumn.Count; i++)
        {
            SetNavigation(
                deleteColumn[i],
                i > 0 ? deleteColumn[i - 1] : null,
                i + 1 < deleteColumn.Count ? deleteColumn[i + 1] : _backButton,
                deletePartner[i],
                null);
        }

        if (_backButton != null)
        {
            // 行が1つも選べないときでも、削除ボタンの列へ戻れるようにしておく
            Button backUp =
                rowColumn.Count > 0 ? rowColumn[rowColumn.Count - 1] :
                deleteColumn.Count > 0 ? deleteColumn[deleteColumn.Count - 1] : null;

            SetNavigation(_backButton, backUp, null, null, null);
        }
    }

    static void SetNavigation(Selectable target, Selectable up, Selectable down, Selectable left, Selectable right)
    {
        if (target == null) return;

        Navigation navigation = target.navigation;
        navigation.mode = Navigation.Mode.Explicit;
        navigation.selectOnUp = up;
        navigation.selectOnDown = down;
        navigation.selectOnLeft = left;
        navigation.selectOnRight = right;
        target.navigation = navigation;
    }

    void ApplyThumbnail(Image target, SaveSlotInfo info)
    {
        if (string.IsNullOrEmpty(info.ThumbnailPath)) return;

        byte[] png = SaveFileManager.ReadSlotThumbnail(info.SlotNumber);
        if (png == null || png.Length == 0) return;

        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        if (!texture.LoadImage(png))
        {
            Destroy(texture);
            return;
        }

        _thumbnailTextures.Add(texture);

        Sprite sprite = Sprite.Create(
            texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f));
        _thumbnailSprites.Add(sprite);

        target.sprite = sprite;
        target.color = Color.white;
        target.preserveAspect = true;
    }

    string BuildHeading(SaveSlotInfo info)
    {
        switch (info.State)
        {
            case SaveSlotState.Empty:
                return $"{info.SlotNumber}.  {Text(_texts.EmptySlot, "新規ゲーム")}";
            case SaveSlotState.TooNew:
                return $"{info.SlotNumber}.  {Text(_texts.TooNewSlot, "新しいバージョンのセーブ")}";
            case SaveSlotState.Unreadable:
                return $"{info.SlotNumber}.  {Text(_texts.UnreadableSlot, "読み込めません")}";
            default:
                string name = string.IsNullOrEmpty(info.CharacterName) ? "-" : info.CharacterName;
                return $"{info.SlotNumber}.  {name}";
        }
    }

    string BuildDetail(SaveSlotInfo info)
    {
        if (info.State != SaveSlotState.Ready) return string.Empty;

        string chips = string.Format(
            Text(_texts.ChipFormat, "所持チップ {0}"), info.StarChip.ToString("N0"));
        string stage = string.Format(
            Text(_texts.GrowthStageFormat, "緑化段階 {0}"), info.MaxReachedGrowthStage);
        string playTime = string.Format(
            Text(_texts.PlayTimeFormat, "プレイ時間 {0}時間{1}分"),
            info.PlayTimeSeconds / 3600L,
            (info.PlayTimeSeconds % 3600L) / 60L);
        string lastSaved = string.Format(
            Text(_texts.LastSavedFormat, "最終セーブ {0}"), FormatTimestamp(info.SaveTimestamp));

        return $"{chips}    {stage}    {playTime}\n{lastSaved}";
    }

    static string FormatTimestamp(long unixSeconds)
    {
        if (unixSeconds <= 0L) return "-";

        try
        {
            return DateTimeOffset.FromUnixTimeSeconds(unixSeconds).LocalDateTime
                .ToString("yyyy/MM/dd HH:mm");
        }
        catch (ArgumentOutOfRangeException)
        {
            // 壊れた値でも一覧ごと落とさない
            return "-";
        }
    }

    // ---------------------------------------------------------------
    // 操作
    // ---------------------------------------------------------------

    void OnRowClicked(int slotNumber)
    {
        if (_isClosed) return;
        AudioManager.Instance?.PlaySE(SeType.ButtonClick);
        Close(slotNumber);
    }

    void OnDeleteClicked(int slotNumber)
    {
        if (_isClosed || _isDeleting) return;
        AudioManager.Instance?.PlaySE(SeType.ButtonClick);
        DeleteFlowAsync(slotNumber).Forget();
    }

    /// <summary>
    /// 確認 → 削除 → 一覧の作り直しまでを通す。
    ///
    /// ⚠️ 作り直しが終わるまで <see cref="_isDeleting"/> を下ろさないこと。
    ///    「削除する」を押した直後は削除ボタンへフォーカスが戻るので、そこで決定を連打されると
    ///    読み直しの待ち時間のあいだに2枚目の確認が開く。その状態で先行分の
    ///    <see cref="RebuildRows"/> が来ると、確認を出したまま裏の行へフォーカスが移り、
    ///    次の決定で（削除のつもりが）そのスロットで遊び始めてしまう。
    /// </summary>
    async UniTaskVoid DeleteFlowAsync(int slotNumber)
    {
        _isDeleting = true;

        try
        {
            bool confirmed = await ShowConfirmAsync(slotNumber);
            if (!confirmed || _isClosed) return;

            SaveManager saveManager = SaveManager.Instance;
            if (saveManager == null) return;

            saveManager.DeleteSlot(slotNumber);

            // 削除後は必ず読み直す。手元のリストを書き換えて済ませると、
            // 削除に失敗していた場合に「消えたように見えるのに残っている」状態になる。
            List<SaveSlotInfo> slots = await saveManager.LoadAllSlotInfosAsync();

            // 物語の進行度を取り直す。「一番進んでいたセーブを消したら下がる」という
            // この方式の中核であり、下げてよい唯一の経路でもある。
            // ⚠️ 下の早期 return より「前」に置くこと。後ろに置くと、走査を待っている間に
            //    画面を閉じた／別スロットで遊び始めたときに呼ばれず、
            //    タイトルの進行度が消したスロットの段階のまま残る。
            saveManager.NoteSlotInfos(slots, allowLower: true);

            if (_isClosed || this == null) return;

            RebuildRows(slots);
        }
        finally
        {
            _isDeleting = false;
        }
    }

    UniTask<bool> ShowConfirmAsync(int slotNumber)
    {
        // ⚠️ 確認待ちが既にあるときは、その結果に相乗りさせてはいけない。
        //    相乗りさせると「スロット1の削除を確認中にスロット2の削除を押す」→「削除する」で、
        //    確認文に出ていないスロット2まで一緒に消える（実際に起きた）。
        //    2件目は黙って却下する。暗幕が後ろのボタンを塞ぐので普通は届かないが、
        //    ゲームパッドのナビゲーションなど別経路が残るため、ここでも必ず弾く。
        if (_confirmCompletion != null) return UniTask.FromResult(false);

        _confirmMessage.text = string.Format(
            Text(_texts.DeleteConfirmFormat,
                "スロット {0} のセーブデータを削除します。元に戻せません。よろしいですか？"),
            slotNumber);

        _confirmGroup.gameObject.SetActive(true);
        _confirmGroup.alpha = 1f;
        _confirmGroup.interactable = true;
        _confirmGroup.blocksRaycasts = true;

        // ⚠️ 確認を出したらフォーカスも移すこと。暗幕はレイキャストを塞ぐだけで選択対象は動かさないので、
        //    移さないとゲームパッドでは「削除する」「やめる」のどちらにも到達できない
        //    （行と削除ボタンは明示ナビゲーションなので、自動で流れ込むこともない）。
        //    最初に選ぶのは取り消し側。削除は元に戻せないので、決定の連打で消えないようにする。
        if (EventSystem.current != null)
        {
            _selectedBeforeConfirm = EventSystem.current.currentSelectedGameObject;

            Button initial = _confirmNo != null ? _confirmNo : _confirmYes;
            if (initial != null) EventSystem.current.SetSelectedGameObject(initial.gameObject);
        }

        _confirmCompletion = new UniTaskCompletionSource<bool>();
        return _confirmCompletion.Task;
    }

    void ResolveConfirm(bool confirmed)
    {
        AudioManager.Instance?.PlaySE(SeType.ButtonClick);

        _confirmGroup.alpha = 0f;
        _confirmGroup.interactable = false;
        _confirmGroup.blocksRaycasts = false;
        _confirmGroup.gameObject.SetActive(false);

        // 開く前に選んでいたものへ戻す。削除を実行した場合は、このあとの RebuildRows が選び直す。
        // ⚠️ 非アクティブにした「削除する」「やめる」を選んだままにしないこと。
        GameObject restore = _selectedBeforeConfirm;
        _selectedBeforeConfirm = null;
        if (EventSystem.current != null)
        {
            EventSystem.current.SetSelectedGameObject(
                restore != null && restore.activeInHierarchy ? restore : null);
        }

        UniTaskCompletionSource<bool> completion = _confirmCompletion;
        _confirmCompletion = null;
        completion?.TrySetResult(confirmed);
    }

    void Close(int slotNumber)
    {
        if (_isClosed) return;
        _result = slotNumber;
        _isClosed = true;
    }

    // ---------------------------------------------------------------
    // 部品づくり
    // ---------------------------------------------------------------

    static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    /// <param name="blockRaycast">
    /// true にすると、この Image が後ろのボタンへのクリックを塞ぐ。
    /// ⚠️ 暗幕には必ず true を渡すこと。CanvasGroup.blocksRaycasts は
    /// 「そのグループの中に raycastTarget を持つ Graphic があること」が前提で、
    /// 透過させたままだと確認ダイアログの後ろの行や削除ボタンを押せてしまう。
    /// </param>
    static Image CreateImage(Transform parent, string name, Color color, bool blockRaycast = false)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        Image image = go.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = blockRaycast;
        if (color == k_RowNormalBg || color == k_RowDisabledBg)
            SpaceCasino.UI.OasPixelFrameGraphic.Attach(image);
        return image;
    }

    /// <summary>
    /// 中抜きの枠線を重ねる。レトロUIの共通表現（HUDアウトライン枠色）に合わせた飾り。
    ///
    /// ⚠️ <see cref="Outline"/> は使えない。あれは元のグラフィックのメッシュを複製してずらす
    ///    効果なので、中身が透明な Image に付けても何も描かれない。
    ///    辺ごとに細い Image を4枚置くのが、コード生成では確実で軽い。
    /// </summary>
    static void AddFrame(RectTransform target)
    {
        const float thickness = 2f;

        var frameGo = new GameObject("Frame", typeof(RectTransform));
        frameGo.transform.SetParent(target, false);
        Stretch((RectTransform)frameGo.transform);

        CreateFrameEdge(frameGo.transform, "Top", new Vector2(0f, 1f), new Vector2(1f, 1f), thickness, true);
        CreateFrameEdge(frameGo.transform, "Bottom", new Vector2(0f, 0f), new Vector2(1f, 0f), thickness, true);
        CreateFrameEdge(frameGo.transform, "Left", new Vector2(0f, 0f), new Vector2(0f, 1f), thickness, false);
        CreateFrameEdge(frameGo.transform, "Right", new Vector2(1f, 0f), new Vector2(1f, 1f), thickness, false);
    }

    static void CreateFrameEdge(
        Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax, float thickness, bool horizontal)
    {
        Image edge = CreateImage(parent, name, k_FrameColor);
        RectTransform rect = edge.rectTransform;
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = horizontal ? new Vector2(0f, thickness) : new Vector2(thickness, 0f);
    }

    TMP_Text CreateText(Transform parent, string name, string content, float size, TextAlignmentOptions alignment)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);

        TextMeshProUGUI text = go.AddComponent<TextMeshProUGUI>();
        text.text = content;
        text.fontSize = size;
        text.alignment = alignment;
        text.color = k_TextNormal;
        text.raycastTarget = false;

        TMP_FontAsset font = Font();
        if (font != null) text.font = font;

        return text;
    }

    Button CreateButton(Transform parent, string name, string label, float size, UnityEngine.Events.UnityAction onClick)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);

        Image background = go.AddComponent<Image>();
        background.color = k_RowNormalBg;
        AddFrame((RectTransform)go.transform);

        TMP_Text text = CreateText(go.transform, "Label", label, size, TextAlignmentOptions.Center);
        Stretch(text.rectTransform);

        Button button = go.AddComponent<Button>();
        button.transition = Selectable.Transition.None;
        button.targetGraphic = background;
        button.onClick.AddListener(onClick);

        AttachRowView(go, button, background, new List<TMP_Text> { text });

        return button;
    }

    /// <summary>反転表現を付ける。配色はこの画面で一元管理し、行とボタンで共通にする。</summary>
    static SaveSlotRowView AttachRowView(
        GameObject target, Selectable selectable, Image background, List<TMP_Text> texts)
    {
        SaveSlotRowView view = target.AddComponent<SaveSlotRowView>();
        view.Setup(
            selectable, background, texts,
            k_RowNormalBg, k_RowActiveBg, k_RowDisabledBg,
            k_TextNormal, k_TextActive, k_TextDisabled);
        SpaceCasino.UI.OasPixelFrameGraphic.Attach(background);
        return view;
    }
}

/// <summary>
/// スロット選択画面の文言。<c>UIcanvasCtrl</c> が Inspector で持ち、開くときに渡す。
/// 未設定のフィールドは呼び出し側の日本語フォールバックが使われる。
/// </summary>
[Serializable]
public class SaveSlotSelectTextSet
{
    [Tooltip("見出し（「セーブデータを選ぶ」）")]
    public TextDataSO Title;

    [Tooltip("空きスロットの表示（「新規ゲーム」）")]
    public TextDataSO EmptySlot;

    [Tooltip("読めないセーブの表示（「読み込めません」）")]
    public TextDataSO UnreadableSlot;

    [Tooltip("このビルドより新しいセーブの表示（「新しいバージョンのセーブ」）")]
    public TextDataSO TooNewSlot;

    [Tooltip("削除ボタン（「削除」）")]
    public TextDataSO Delete;

    [Tooltip("戻るボタン（「戻る」）")]
    public TextDataSO Back;

    [Tooltip("所持チップの書式。{0} に枚数が入る")]
    public TextDataSO ChipFormat;

    [Tooltip("緑化段階の書式。{0} に段階が入る")]
    public TextDataSO GrowthStageFormat;

    [Tooltip("プレイ時間の書式。{0} に時間、{1} に分が入る")]
    public TextDataSO PlayTimeFormat;

    [Tooltip("最終セーブ日時の書式。{0} に日時が入る")]
    public TextDataSO LastSavedFormat;

    [Tooltip("削除確認の書式。{0} にスロット番号が入る")]
    public TextDataSO DeleteConfirmFormat;

    [Tooltip("削除確認の実行ボタン（「削除する」）")]
    public TextDataSO DeleteConfirmYes;

    [Tooltip("削除確認の取消ボタン（「やめる」）")]
    public TextDataSO DeleteConfirmNo;
}
