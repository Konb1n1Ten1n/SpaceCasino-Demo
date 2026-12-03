using SpaceCasino.Story;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

/// <summary>
/// 物語の吹き出しの配線。<see cref="UIcanvasCtrl"/> の partial。
///
/// ここが持つのは<b>配線だけ</b>で、表示の制御はしない。
/// <see cref="StoryBubblePanel.SetLayout"/> と <see cref="StoryBubblePanel.ShowAsync"/> を
/// 呼ぶのは <see cref="StoryDirector"/> 側の2経路（タイトル／ゲーム内）である。
/// </summary>
public partial class UIcanvasCtrl : MonoBehaviour
{
    [Header("物語の吹き出し")]
    [SerializeField, Tooltip("マンガ風の白い吹き出し。押せない・浮かせる")]
    StoryBubblePanel m_StoryBubblePanel;

    [SerializeField, Tooltip("吹き出しを出す係。HomeScene のキャンバス配下に1つ")]
    StoryDirector m_StoryDirector;

    [SerializeField, Tooltip("キー→訳文の索引（StoryTextTable.asset）")]
    StoryTextTableSO m_StoryTextTable;

    [SerializeField, Tooltip("しきい値・表示時間・フェードの調整値（StoryConfig.asset）")]
    StoryConfigSO m_StoryConfig;

    [SerializeField, Tooltip("宇宙人の声のプール（NpcLineTable.asset）。吹き出しとは別系統")]
    SpaceCasino.NPC.NpcLineTableSO m_NpcLineTable;

    /// <summary>
    /// Awake の時点で TitleShown を受け取ってもらえたか。
    /// ⚠️ Awake は StoryDirector の OnEnable より先に来ることがあり、そのときは false が返る。
    ///    受け取ってもらえなかったぶんは初期化のときに通知し直す。
    /// </summary>
    bool m_StoryTitleShownNotified;

    internal bool IsStoryHudVisible => !m_IsGlobalUiHidden;

    internal bool CanPresentStoryEnding =>
        isActiveAndEnabled && !IsTitleScreenActive && !StartScene.IsAnimation &&
        !m_IsGlobalUiHidden && !m_IsMovingToPlanet && !IsCinematicInputBlocked &&
        !IsCameraControlBlockedByUi && !IsNpcDialogueActive && !IsCasinoPlaying && !IsCasinoPlazaModeActive &&
        !IsGrowthTelopShowing && !IsMultiplayerConnectionTransitionBusy && !onBuildMode &&
        !m_TerrainActive && !PaintableCanvas.IsAnyPainting && !m_IsRadialMenuVisible &&
        (m_Home_CameraMoveCtrl == null || !m_Home_CameraMoveCtrl.IsRadialMenuHoldActive);

    internal void BeginStoryEndingInputBlock() => BeginCinematicInputBlock();
    internal void EndStoryEndingInputBlock() => EndCinematicInputBlock();

    /// <summary>操作を始めたら開始時の語りを畳む。移動・視点・カーソル・リング開閉は除く。</summary>
    void DismissStartupStoryForInput()
    {
        if (m_StoryDirector == null || !m_StoryDirector.HasStartupBubblePending || IsCinematicInputBlocked) return;
        // InputAction 未登録のキー（ショートカットなど）も拾う。視点の連続値は除く。
        foreach (InputDevice device in InputSystem.devices)
        {
            foreach (InputControl control in device.allControls)
            {
                if (control.synthetic || !(control is ButtonControl button) || !button.wasPressedThisFrame) continue;
                if (TryDismissStartupStoryForControl(control)) return;
            }
        }
        var mouse = Mouse.current;
        if (mouse != null && mouse.scroll.ReadValue().sqrMagnitude > 0.01f)
            TryDismissStartupStoryForControl(mouse.scroll);
    }

    bool TryDismissStartupStoryForControl(InputControl control)
    {
        if (IsStartupStoryExcludedControl(control, GetMoveAction()) ||
            IsStartupStoryExcludedControl(control, GetDashAction()) ||
            IsStartupStoryExcludedControl(control, GetDisableCameraAction()) ||
            IsStartupStoryExcludedControl(control, m_Home_CameraMoveCtrl?.LookAction) ||
            IsStartupStoryExcludedControl(control, m_Home_CameraMoveCtrl?.RadialMenuAction)) return false;
        if (m_IsRadialMenuVisible && IsStartupStoryExcludedControl(control, m_CancelAction)) return false;
        DismissStartupStory();
        return true;
    }

    static bool IsStartupStoryExcludedControl(InputControl control, InputAction action)
    {
        if (action == null) return false;
        foreach (InputControl bound in action.controls)
            if (control == bound || control.parent == bound || bound.parent == control) return true;
        return false;
    }

    void DismissStartupStory() => m_StoryDirector?.DismissStartupBubble();

    /// <summary>
    /// タイトルのメインメニューが前面か（設定・言語・友達・スロット選択が開いていないか）。
    ///
    /// ⚠️ 状態の読み口はここ1本に絞ること。StoryBubblePanel の中から
    ///    IsTitleScreenActive やダイアログの状態を直接読むと、同じ状態を2箇所から
    ///    判定することになり必ずずれる。
    /// </summary>
    public bool IsTitleMenuFrontmost { get; private set; } = true;

    /// <summary>
    /// タイトル UI が実際に画面へ出そろっているか。
    ///
    /// ⚠️ <see cref="IsTitleScreenActive"/> では代用できない。あれは「タイトルへ戻ると決めた」
    ///    時点で立ち、そこから上昇演出（約3.6秒）とロゴ・メニューのフェードイン（0.5秒）が続く。
    ///    起動時も同じで、ブートの黒画面が明けるまでこの CanvasGroup は alpha 0 のままである。
    ///    吹き出しがこれを見ずに出ると、上昇中のカメラ映像の上に吹き出しがフェードインする。
    /// </summary>
    public bool IsTitleUiVisible
    {
        get
        {
            CanvasGroup group = StartScene?.StartSceneParentCanvasGroup;
            return IsTitleScreenActive
                && group != null
                && group.gameObject.activeInHierarchy
                && group.alpha >= 0.99f;
        }
    }

    /// <summary>
    /// 緑化段階アップのテロップが出ているか。
    /// ⚠️ 出ているあいだは吹き出しを重ねない。GrowthStageUp のトリガはテロップを await した後に
    ///    置いてあるが、それだけでは「テロップの最中に捕獲の演出が完了した」経路を塞げない。
    /// </summary>
    public bool IsGrowthTelopShowing =>
        Fixed?.GrowthTelopCG != null && Fixed.GrowthTelopCG.gameObject.activeInHierarchy;

    /// <summary>
    /// 索引を静的ファサードへ差し、<see cref="StoryDirector"/> へ参照を配る。
    /// セーブの読込完了は StoryDirector 側で待つので、ここで着火して構わない。
    /// </summary>
    void InitializeStory()
    {
        StoryText.SetTable(m_StoryTextTable);

        // 宇宙人の声のプール。吹き出し（StoryDirector）とは無関係で、
        // スタッフルームと卓が自分の都合で引きに来る
        SpaceCasino.NPC.NpcLines.SetTable(m_NpcLineTable);

        if (m_StoryDirector != null)
            m_StoryDirector.Initialize(this, m_StoryBubblePanel, m_StoryConfig, m_StoryTextTable);

        // Awake の通知が握り潰されていた場合の拾い直し
        if (!m_StoryTitleShownNotified && IsTitleScreenActive)
            m_StoryTitleShownNotified = StoryDirector.Notify(StoryTriggerId.TitleShown);
    }

    /// <summary>
    /// タイトルのダイアログ（設定・言語・友達・スロット選択）の開閉を受ける。
    /// <see cref="SetTitleNewsMenuActive"/> と対で呼ばれる。
    /// </summary>
    void SetStoryTitleMenuActive(bool active)
    {
        IsTitleMenuFrontmost = active;
        if (!active) DismissStartupStory();

        // ⚠️ 開いた時点で即座に消すこと。ダイアログの上に吹き出しが残ると、
        //    押せない矩形が設定画面の下半分に被って見える
        if (!active && m_StoryBubblePanel != null)
            m_StoryBubblePanel.HideImmediate();
    }

    /// <summary>
    /// F11（UI 一括非表示）の直前に呼ぶ。
    ///
    /// ⚠️ 退避（スナップショット取得）より<b>前</b>に消すこと。F11 は CanvasGroup の
    ///    alpha をそのまま控えて復元するので、フェード途中の alpha を控えられると、
    ///    もう一度押したときに中途半端な alpha で戻る（T-5）。
    ///    先に 0 にしておけば、控えられるのも復元されるのも 0 になる。
    /// </summary>
    void HideStoryBubbleForUiToggle()
    {
        if (m_StoryBubblePanel != null)
            m_StoryBubblePanel.HideImmediate();
    }

    /// <summary>
    /// タイトルを離れるときに呼ぶ。表示中の吹き出しと、まだ出ていない待ちの両方を畳む。
    ///
    /// ⚠️ タイトルの吹き出しは最長で「フェードイン0.35＋保持6.5＋フェードアウト1.0」＝約7.9秒残る
    ///    （StoryConfig.asset の実測値。2026-08-21 に保持9秒／フェードアウト0.6秒から短縮した）。
    ///    一方タイトル UI 自体は1秒で消えるので、これを呼ばないと降下演出やゲスト参加後の
    ///    画面にまで吹き出しが居座る。<b>待ちの取り消しも要る</b>——出る前に離れた場合、
    ///    畳むべき実体がまだ無いので HideImmediate だけでは止まらない。
    /// </summary>
    void HideStoryBubbleForTitleExit()
    {
        if (m_StoryDirector != null) m_StoryDirector.CancelTitleSequence();

        if (m_StoryBubblePanel == null) return;

        m_StoryBubblePanel.HideImmediate();

        // ⚠️ 描画先も今のうちにゲーム内側へ戻す。この直後に TitleCanvas が
        //    SetActive(false) されるので、ぶら下がったままにしない。
        //    「次に SetLayout(InGame) が呼ばれたときに戻る」では足りない——
        //    ゲストはゲーム内のトリガが一度も受理されず、その呼び出しが永久に来ない。
        m_StoryBubblePanel.RestoreInGameParent();
    }

    /// <summary>
    /// タイトルへ<b>戻る</b>ときに呼ぶ。ゲーム内で出ていた吹き出しを畳む。
    ///
    /// ⚠️ <see cref="HideStoryBubbleForTitleExit"/> とは向きが逆なので分けてある。
    ///    あちらは「タイトルを離れる」側で、タイトルの待ちを取り消して親を戻す。
    ///    こちらは「ゲーム内を離れる」側で、親はこの直後のタイトル表示が自分で決める。
    /// ⚠️ タイトルの表示を始める<b>前</b>に呼ぶこと。後に呼ぶと、始めたばかりの
    ///    タイトルの1本をその場で畳んでしまう。
    /// </summary>
    void HideStoryBubbleForTitleEnter()
    {
        if (m_StoryBubblePanel != null)
            m_StoryBubblePanel.HideImmediate();
    }

    /// <summary>言語切替から呼ぶ。ApplyLanguage の列に並べること（T-3）。</summary>
    void RefreshStoryBubbleLanguage()
    {
        if (m_StoryBubblePanel != null)
            m_StoryBubblePanel.RefreshLanguage();
    }
}
