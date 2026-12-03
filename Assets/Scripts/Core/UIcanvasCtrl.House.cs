using System;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using SpaceCasino.UI;
using UnityEngine;
using UnityEngine.UI;

public partial class UIcanvasCtrl : MonoBehaviour
{
    /// <summary>
    /// 家の出入りに使う暗転の前後関係。スロット選択画面（500）より手前に出す。
    /// 暗転中に他の画面が上に乗ると、暗転していない部分が残って切り替えが見えてしまう。
    /// </summary>
    const int HOUSE_FADE_SORTING_ORDER = 700;

    CanvasGroup m_HouseFadeGroup;

    /// <summary>いま家の屋内にいるか。建築の絞り込みとカジノ移動の抑止に使う。</summary>
    public bool IsInsideHouse { get; private set; }

    [Header("家（ドローンステーション）の建築")]
    [Tooltip("屋内で建築の配置レイが当たる相手のレイヤー。屋内の床とドームを置いた専用レイヤーを指定する。" +
             "⚠️ 屋外の Default を含めないこと。配置レイは距離無限なので、屋外の地形にも当たってしまう")]
    [SerializeField] LayerMask m_IndoorBuildTargetLayer;

    [Tooltip("いまいる場所に置けない建築オブジェクトのアイコンの不透明度。\n" +
             "屋内で屋外専用のものを見たときと、屋外で屋内専用のものを見たときの両方に効く")]
    [SerializeField, Range(0.05f, 1f)] float m_IconIndoorBlockedAlpha = 0.35f;

    [Tooltip("屋内に置けないものを選んだときの通知（「屋内には置けません」）")]
    [SerializeField] TextImport.TextDataSO m_IndoorNotPlaceableText;

    [Tooltip("屋外に置けないものを選んだときの通知（「家の中にしか置けません」）")]
    [SerializeField] TextImport.TextDataSO m_OutdoorNotPlaceableText;

    /// <summary>
    /// いま建築の対象になっている惑星。屋内では屋内の惑星、それ以外はホーム惑星。
    ///
    /// ⚠️ 建築まわりで惑星を参照するときは必ずこちらを使うこと。<c>m_PlanetTransform</c> は
    ///    シーンで割り当てたホーム惑星の固定参照で、タイトルの周回演出も見ている。
    /// </summary>
    public Transform ActivePlanetTransform
    {
        get
        {
            if (!IsInsideHouse) return m_PlanetTransform;

            HouseInteriorCtrl interior = HouseInteriorCtrl.Current;
            PlanetCtrl interiorPlanet = interior != null ? interior.InteriorPlanet : null;

            // 屋内のはずなのに惑星が無いときは、ホーム惑星へ落とすより「対象なし」のほうが安全。
            // ホーム惑星を返すと、屋内で置いた物が数千 m 先の屋外へ湧く。
            return interiorPlanet != null ? interiorPlanet.transform : null;
        }
    }

    /// <summary>いま建築の配置レイが当たる相手のレイヤー。</summary>
    public LayerMask ActiveBuildTargetLayer => IsInsideHouse ? m_IndoorBuildTargetLayer : m_TargetLayer;

    /// <summary>
    /// その建築オブジェクトを、いまいる場所に置けるか。
    /// 判定は <see cref="BuildObjectData.PlaceArea"/> 一本で、屋内・屋外の両方向に効く。
    ///
    /// ⚠️ 「屋外は全部置ける」ではなくなった。<see cref="BuildPlaceArea.Indoor"/> のものは
    ///    屋外で弾く。ここを緩めると家の中専用のトロフィーが惑星の地表に並ぶ。
    /// </summary>
    public bool IsBuildObjectPlaceableHere(BuildObjectData data)
    {
        if (data == null) return false;

        return IsInsideHouse
            ? data.PlaceArea != BuildPlaceArea.Outdoor
            : data.PlaceArea != BuildPlaceArea.Indoor;
    }

    /// <summary>
    /// いまいる場所に置けないものを選んだことを知らせる。
    /// ⚠️ 文言は滞在場所で切り替えること。屋外で「屋内には置けません」と出ると意味が逆になる。
    /// </summary>
    void ShowNotPlaceableHereNotice()
    {
        AudioManager.Instance?.PlaySE(SeType.GetFailure);
        ShowSessionNotice(IsInsideHouse
            ? GetLocalizedCasinoText(m_IndoorNotPlaceableText, "屋内には置けません")
            : GetLocalizedCasinoText(m_OutdoorNotPlaceableText, "家の中にしか置けません"));
    }

    [Tooltip("中に人がいる家を動かそうとしたときの通知（「家の中に人がいます」）")]
    [SerializeField] TextImport.TextDataSO m_HouseOccupiedText;

    /// <summary>
    /// その配置物が「いま中に誰かがいる家」か。移動・回収・破壊を止める判定に使う。
    /// 理由は <c>PlanetNetworkSync.IsOccupiedHouse</c> の注意書きを読むこと。
    /// </summary>
    bool IsOccupiedHouse(GameObject placedObject)
    {
        return SpaceCasino.Network.PlanetNetworkSync.IsOccupiedHouse(placedObject);
    }

    /// <summary>中に人がいる家は動かせないことを知らせる。</summary>
    void ShowHouseOccupiedNotice()
    {
        AudioManager.Instance?.PlaySE(SeType.GetFailure);
        ShowSessionNotice(GetLocalizedCasinoText(m_HouseOccupiedText, "家の中に人がいます"));
    }

    /// <summary>
    /// 暗転 → <paramref name="midTransition"/> → 明転 を行う。
    ///
    /// ⚠️ <paramref name="midTransition"/> が例外を投げても必ず明転すること。
    ///    投げっぱなしにすると画面が真っ黒のまま操作不能になる。
    /// </summary>
    public async UniTask PlayHouseFadeAsync(float fadeDuration, Action midTransition)
    {
        CanvasGroup group = EnsureHouseFadeGroup();
        float duration = Mathf.Max(0.01f, fadeDuration);

        try
        {
            if (group != null)
            {
                group.gameObject.SetActive(true);
                group.blocksRaycasts = true;
                group.alpha = 0f;
                await group.DOFade(1f, duration).SetEase(Ease.OutQuad)
                    .ToUniTask(cancellationToken: this.GetCancellationTokenOnDestroy());
            }

            try
            {
                midTransition?.Invoke();
            }
            catch (Exception e)
            {
                Debug.LogError($"[UIcanvasCtrl.House] 家の出入り処理で例外: {e}");
            }
        }
        finally
        {
            if (group != null)
            {
                // ⚠️ 明転は握りつぶしてでも必ず通す。ここで例外が抜けると黒画面が残る。
                try
                {
                    await group.DOFade(0f, duration).SetEase(Ease.InQuad)
                        .ToUniTask(cancellationToken: this.GetCancellationTokenOnDestroy());
                }
                catch (OperationCanceledException)
                {
                }

                group.alpha = 0f;
                group.blocksRaycasts = false;
                group.gameObject.SetActive(false);
            }
        }
    }

    /// <summary>
    /// コード生成の画面が前後関係とレイヤーを合わせる相手（ゲーム内の UI キャンバス）。
    /// ⚠️ ScreenSpaceOverlay では手前に出ないため、必ずこれを渡すこと
    ///    （理由は RetroUiFactory.CreateScreenCanvas のコメント）。
    /// </summary>
    Canvas ResolveGameplayCanvas()
    {
        if (m_GameplayCanvas == null) TryGetComponent(out m_GameplayCanvas);
        return m_GameplayCanvas;
    }

    Canvas m_GameplayCanvas;

    /// <summary>
    /// コード生成の全画面 UI が前後関係とレイヤーを合わせる相手。
    /// <see cref="SpaceCasino.UI.RetroUiFactory.CreateScreenCanvas"/> に渡す。
    ///
    /// ⚠️ 参照キャンバスの解決は private なので、UIcanvasCtrl の外で画面を組み立てる
    ///    クラス（家のミニゲームなど）はここを通す。言語とフォントは既にある
    ///    <see cref="CurrentLanguage"/> / <see cref="FontSettings"/> を使うこと。
    /// </summary>
    public Canvas GameplayCanvas => ResolveGameplayCanvas();

    CanvasGroup EnsureHouseFadeGroup()
    {
        if (m_HouseFadeGroup != null) return m_HouseFadeGroup;

        int uiLayer = LayerMask.NameToLayer("UI");
        if (uiLayer < 0) uiLayer = gameObject.layer;

        var root = new GameObject("HouseFadeOverlay", typeof(RectTransform));
        root.transform.SetParent(transform, false);
        RetroUiFactory.CreateNestedCanvas(root, HOUSE_FADE_SORTING_ORDER, uiLayer);

        Image black = RetroUiFactory.CreateImage(root.transform, "Black", Color.black, blockRaycast: true);
        RetroUiFactory.Stretch(black.rectTransform);

        m_HouseFadeGroup = root.AddComponent<CanvasGroup>();
        m_HouseFadeGroup.alpha = 0f;
        m_HouseFadeGroup.blocksRaycasts = false;
        m_HouseFadeGroup.interactable = false;

        RetroUiFactory.ApplyLayerRecursively(root.transform, uiLayer);
        root.SetActive(false);

        return m_HouseFadeGroup;
    }

    /// <summary>
    /// 屋内・屋外の切り替えを UI 側へ反映する。<see cref="HouseInteriorCtrl"/> が暗転中に呼ぶ。
    ///
    /// ⚠️ 建築モードは必ず畳むこと。プレビュー中の建築物は屋外の惑星の座標で追従しており、
    ///    そのまま屋内へ移ると、確定したときに惑星をまたいだ位置へ置かれる。
    /// </summary>
    public void ApplyHouseInteriorState(bool inside)
    {
        IsInsideHouse = inside;

        // ⚠️ 滞在場所の通知はフラグを立てた直後に行うこと。アバターの座標はカメラリグを
        //    そのまま送る（NetworkPlayerAvatar.LateUpdate）ので、通知が遅れたぶんだけ
        //    相手の画面で自分が惑星の外へ飛んで見える。
        SpaceCasino.Network.NetworkPlayerAvatar.PushLocalLocation();

        // ⚠️ 家のミニゲームも畳むこと。遊んでいるあいだはカメラ操作が止まっているので
        //    自分では出入りできないが、ゲスト化（ForceExitOutdoor）はここを通って
        //    屋外へ引き戻す。畳まないと全画面 UI が屋外に残る。
        //    カメラとカーソルの復元は遷移側が管理するので、ここでは行わせない。
        SpaceCasino.House.HouseMiniGameHost.CloseActive(false);

        CancelBuildPlacement();
        onBuildMode = false;
        ForceHideBuildDialogue();
        HideInteractionPrompt();

        // 屋内で置けるものが変わるので、アイコンの押せる／押せないを作り直す
        RefreshInventory();
    }

    // ---------------------------------------------------------------
    // 入口・出口のインタラクト
    // ---------------------------------------------------------------

    [Header("家（ドローンステーション）の文言")]
    [Tooltip("入口の対象名（「家」）。Interact_Format_Enter の {0} に入り「入る 家」と出る")]
    [SerializeField] TextImport.TextDataSO m_HouseEnterPromptText;

    [Tooltip("出口の対象名（「外」）。Interact_Format_Exit の {0} に入り「出る 外」と出る")]
    [SerializeField] TextImport.TextDataSO m_HouseExitPromptText;

    [Tooltip("入室の確認文（「家に入りますか？」）")]
    [SerializeField] TextImport.TextDataSO m_HouseEnterConfirmText;

    [Tooltip("入室の確認の肯定ボタン（「入る」）")]
    [SerializeField] TextImport.TextDataSO m_HouseEnterConfirmYesText;

    [Tooltip("入室の確認の否定ボタン（「やめる」）")]
    [SerializeField] TextImport.TextDataSO m_HouseEnterConfirmNoText;

    /// <summary>入室の確認ダイアログを開いているあいだ true。二重に開かせない。</summary>
    bool m_IsHouseConfirmOpen;

    /// <summary>
    /// 家の入口・出口を狙っているかを判定し、狙っていればプロンプトを出す。
    /// インタラクト入力で入室（確認あり）／退室（確認なし）する。狙っているあいだ true を返す。
    /// <c>DetectNpcInteraction</c> の未ヒット分岐からのみ呼ぶ。
    /// </summary>
    bool TryHandleHouseInteraction()
    {
        if (IsInsideVisitHouse || IsVisitHouseTransitioning) return false;
        if (m_IsHouseConfirmOpen) return false;
        // ⚠️ 配布一覧が開いているあいだは拾わないこと。あちらは UI の暗幕でクリックは
        //    塞ぐが、ワールドへの Physics レイは別経路なので素通りする。放置すると
        //    配布一覧の上に入室確認が積まれ、先に閉じたほうがカメラ操作を戻してしまう。
        if (m_IsGiftPanelOpen) return false;
        if (PaintableCanvas.IsAnyPainting) return false;
        if (onBuildMode) return false;
        if (IsCameraControlBlockedByUi) return false;
        if (m_IsMovingToPlanet) return false;
        if (IsGrowthCutscenePlaying) return false;
        if (m_MainCamera == null) return false;

        // マルチプレイ中もホストの家へ入れる（屋内はホストの家具が同期された共有空間になる）。
        // ⚠️ 相手の画面で自分のアバターが惑星の外へ飛ばないよう、入退室のたびに滞在場所を
        //    送り直すこと。それを行うのは ApplyHouseInteriorState。
        HouseInteriorCtrl interior = HouseInteriorCtrl.Current;
        if (interior == null || interior.IsTransitioning) return false;

        Vector2 mousePos = ReadWorldInteractionScreenPosition();
        Ray ray = m_MainCamera.ScreenPointToRay(mousePos);
        float interactionDistance = Mathf.Max(0.1f, m_NpcInteractionDistance);

        int buildLayerMask = LayerMask.GetMask("BuildObject");
        if (!Physics.Raycast(ray, out RaycastHit hit, interactionDistance, buildLayerMask,
                QueryTriggerInteraction.Collide))
        {
            return false;
        }

        HouseEntrance entrance = null;
        HouseExit exit = null;
        for (Transform current = hit.collider.transform; current != null; current = current.parent)
        {
            if (!IsInsideHouse && current.TryGetComponent(out entrance)) break;
            if (IsInsideHouse && current.TryGetComponent(out exit)) break;
        }

        if (entrance == null && exit == null) return false;

        // ⚠️ 入口と出口で種別を分けること。書式が「入る {0}」と「出る {0}」で別なので、
        //    ひとまとめにするとロシア語で出口が「〜へ入る」と出る。
        string prompt = entrance != null
            ? GetLocalizedCasinoText(m_HouseEnterPromptText, entrance.InteractionPrompt)
            : GetLocalizedCasinoText(m_HouseExitPromptText, exit.InteractionPrompt);
        DisplayInteractionPrompt(prompt,
            entrance != null ? InteractPromptKind.DoorEnter : InteractPromptKind.DoorExit,
            entrance != null ? entrance.gameObject : exit.gameObject);

        if (!WasInteractPressedThisFrame()) return true;

        // ワールド上のクリックのみ（インタラクティブUI上のクリックは無視）。
        // 判定は TryHandleCanvasInteraction と同じ。
        var pointerData = new UnityEngine.EventSystems.PointerEventData(
            UnityEngine.EventSystems.EventSystem.current) { position = mousePos };
        var results = new System.Collections.Generic.List<UnityEngine.EventSystems.RaycastResult>();
        UnityEngine.EventSystems.EventSystem.current.RaycastAll(pointerData, results);
        bool hitInteractableUI = results.Exists(r =>
            r.gameObject.TryGetComponent<UnityEngine.UI.Button>(out _) ||
            r.gameObject.TryGetComponent<UnityEngine.UI.Toggle>(out _) ||
            r.gameObject.TryGetComponent<UnityEngine.UI.InputField>(out _) ||
            r.gameObject.TryGetComponent<TMPro.TMP_InputField>(out _));
        if (hitInteractableUI) return true;

        HideInteractionPrompt();

        if (entrance != null)
        {
            // ⚠️ どの家かの解決は確認ダイアログより前に済ませること。確認を待っている
            //    あいだにホストがその家を回収すると実体が破棄され、あとから解決しても
            //    「どの家か不明」になる（＝在室中は全部の家がロックされる）。
            ConfirmAndEnterHouseAsync(interior, entrance, ResolveHouseEntranceUniqueId(entrance)).Forget();
        }
        else
        {
            interior.ExitAsync().Forget();
        }

        return true;
    }

    /// <summary>
    /// 「入る / やめる」を確認してから入室する。
    ///
    /// ⚠️ 確認中はカメラ操作を止めてカーソルを出すこと。止めないと、ダイアログの裏で
    ///    プレイヤーが動き、戻る位置として控える立ち位置がボタンを押した瞬間の位置になる。
    /// </summary>
    /// <summary>入口の建築物の UniqueId を取る。取れなければ null（＝どの家か不明）。</summary>
    static string ResolveHouseEntranceUniqueId(HouseEntrance entrance)
    {
        if (entrance == null) return null;
        if (!entrance.TryGetComponent(out PlacedObjectMarker marker)) return null;

        return string.IsNullOrEmpty(marker.UniqueId) ? null : marker.UniqueId;
    }

    async UniTaskVoid ConfirmAndEnterHouseAsync(
        HouseInteriorCtrl interior, HouseEntrance entrance, string entranceUniqueId)
    {
        if (m_IsHouseConfirmOpen) return;
        m_IsHouseConfirmOpen = true;

        CursorLockMode previousLockState = Cursor.lockState;
        bool previousCursorVisible = Cursor.visible;

        // ⚠️ カーソルの表示はゲームパッドかどうかで分けること。既存の呼び出し
        //    （PaintableCanvas 等）と揃えないと、パッド操作中に不要なカーソルが出続ける。
        m_Home_CameraMoveCtrl?.DisableCameraControlForGameplayUi(!IsGamepadActive);

        try
        {
            bool confirmed = await SpaceCasino.UI.RetroConfirmDialog.ShowAsync(
                GetLocalizedCasinoText(m_HouseEnterConfirmText, "家に入りますか？"),
                GetLocalizedCasinoText(m_HouseEnterConfirmYesText, "入る"),
                GetLocalizedCasinoText(m_HouseEnterConfirmNoText, "やめる"),
                m_FontSettings != null ? m_FontSettings.GetFont(m_CurrentLanguage) : null,
                ResolveGameplayCanvas(),
                this.GetCancellationTokenOnDestroy());

            if (confirmed) await interior.EnterAsync(entrance, entranceUniqueId);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            Debug.LogError($"[UIcanvasCtrl.House] 入室の確認でエラー: {e}");
        }
        finally
        {
            m_IsHouseConfirmOpen = false;

            // ⚠️ カメラ操作の復帰は必ず通すこと。ここを抜かすと、やめたときに
            //    カメラが二度と動かせなくなる。
            Cursor.lockState = previousLockState;
            Cursor.visible = previousCursorVisible;
            m_Home_CameraMoveCtrl?.EnableCameraControlForGameplay();
        }
    }
}
