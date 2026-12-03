using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using SpaceCasino.Story;
using TextImport;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 物語の吹き出し（マンガ風の白い吹き出し）。
///
/// <b>わざと既存のレトロフューチャー UI から浮かせる。</b> オレンジの中抜き枠・発光と
/// 共通項を持たないことが仕様であり（Story_Setting.md §5-①）、馴染ませてはいけない。
/// 白地に黒の太枠としっぽ、という<b>ゲームの外側から来た紙のような見た目</b>で浮かせている
/// （2026-08-21 ユーザー決定。それ以前は同じ目的を「放送テロップ風の黒帯」で果たしていた）。
///
/// 枠としっぽを描くのは子の <see cref="StoryBubbleFrame"/> で、こちらは位置・幅・
/// 文面・フェードだけを持つ。
///
/// ⚠️ 押せない。<see cref="Button"/> も EventTrigger も付けず、ゲームパッドの
///    ナビゲーション対象にも加えない。表示中も操作を止めない。
/// </summary>
public class StoryBubblePanel : MonoBehaviour
{
    [SerializeField, Tooltip("フェード用の CanvasGroup。未設定ならこの GameObject から取得する")]
    CanvasGroup m_Group;

    [SerializeField, Tooltip("吹き出し本体の RectTransform。横幅は m_BubbleWidth 固定・左寄せ")]
    RectTransform m_Rect;

    [SerializeField, Tooltip("角丸としっぽを描く枠の Image（子の Frame）")]
    Image m_Background;

    [SerializeField, Tooltip("枠としっぽを描く子。しっぽの向きと突き出し高さをここから取る")]
    StoryBubbleFrame m_Frame;

    [SerializeField, Tooltip("話者ラベルの TMP。〈〉は付けない")]
    TMP_Text m_SpeakerText;

    [SerializeField, Tooltip("本文の TMP")]
    TMP_Text m_BodyText;

    [SerializeField, Tooltip("言語別フォント設定 SO。レトロ書体ではなく本文用（FontSettings.asset）を割り当てること")]
    FontSettingsSO m_FontSettings;

    [SerializeField, Tooltip("現在の言語の取得元。未設定ならシーンから探す")]
    UIcanvasCtrl m_UIcanvasCtrl;

    [SerializeField, Min(0f), Tooltip("吹き出しの横幅（キャンバス参照単位）。本文の量に依らず常にこの幅で、高さだけ伸びる")]
    float m_BubbleWidth = 720f;

    [SerializeField, Min(0f), Tooltip("画面左端から吹き出しの左辺までの余白。タイトル・ゲーム内で共通")]
    float m_SideMargin = 64f;

    // ⚠️ 下げないこと。ゲーム内の画面左下は既存 HUD が占めており、吹き出しは UI Canvas の中で
    //    それらより後ろの兄弟なので、重なるとプレイヤーが操作中の HUD を塗り潰す。
    //    <b>しかも上端の高さは画面のアスペクト比で動く。</b> CanvasScaler は幅基準（match=0）なので
    //    参照空間の高さが 1920/aspect になり、<b>画面中央アンカーの HUD は縦長の画面ほど上へせり上がる。</b>
    //    2026-08-21 にシーンの実値から算出した上端（キャンバス参照座標・左下原点）:
    //
    //      アスペクト        32:9  21:9  16:9  16:10  3:2  4:3  5:4
    //      ManualSaveButton  -138     3   132    192   232  312  360   ← 中央アンカー・動く
    //      InteractionPrompt -188   -47    82    142   182  262  310   ← 中央アンカー・動く
    //      ItemSlider         208   208   208    208   208  208  208   ← 下端アンカー・動かない
    //
    //    264 は 16:9・16:10・3:2・ウルトラワイドを覆う（アスペクト比 1.43 以上で安全）。
    //    <b>4:3 と 5:4 では ManualSaveButton に重なる</b>——本作は resizableWindow=0 で
    //    設定画面の解像度も 16:9 だけを出すが、初回起動は defaultIsNativeResolution で
    //    モニタのネイティブ比になるため、その場合だけ起き得る。ここを覆うには 328 まで上げる要があり、
    //    そこまで上げると吹き出しが画面の中ほどへ浮いてしまうので採らなかった。
    [SerializeField, Min(0f), Tooltip("ゲーム内でしっぽの先を画面下端から浮かせる量。左下のHUDを越えること（上のコメントの表を見ること）")]
    float m_InGameBottomMargin = 264f;

    [SerializeField, Min(0f), Tooltip("タイトルでしっぽの先を画面上端から下げる量")]
    float m_TitleTopMargin = 32f;

    [SerializeField, Tooltip("ゲーム内での親（UI Canvas）。未設定なら親を移し替えない")]
    RectTransform m_InGameParent;

    [SerializeField, Tooltip("タイトルでの親（TitleCanvas）。ロゴより前面に出すために移し替える")]
    RectTransform m_TitleParent;

    /// <summary>フェードの秒数。StoryDirector が StoryConfigSO から渡す。</summary>
    StoryConfigSO m_Config;

    CancellationTokenSource m_ShowCts;

    /// <summary>
    /// 表示シーケンスの世代。
    /// ⚠️ 中断された古い ShowAsync の finally が、次の表示の alpha と IsShowing を
    ///    巻き戻すのを防ぐ。await の再開はキャンセルの1フレーム後に来るので、
    ///    「消して即座に次を出す」経路（保留していた捕獲）で普通に踏む。
    /// </summary>
    int m_ShowSequenceId;

    /// <summary>言語切替で引き直すためのキー。RefreshLanguage が使う。</summary>
    string m_SpeakerKey;
    string m_BodyKey;

    /// <summary>いま画面に出ているか（フェード中も含む）。</summary>
    public bool IsShowing { get; private set; }

    /// <summary>シーンで組んだときの兄弟順。ゲーム内へ戻すときにここへ戻す。</summary>
    int m_InGameSiblingIndex;

    void Awake()
    {
        if (m_Group == null) TryGetComponent(out m_Group);
        if (m_Rect == null) m_Rect = transform as RectTransform;

        // ⚠️ シーンで組んだ位置をここで採る。ゲーム内へ戻すときの戻し先であり、
        //    最後尾へ送ってはいけない（起動時の黒画面や各ダイアログより前に出てしまう）。
        m_InGameSiblingIndex = transform.GetSiblingIndex();

        if (m_Group != null)
        {
            m_Group.alpha = 0f;

            // ⚠️ 画面のかなりの面積（既定 720x140 前後）を覆う矩形なので、レイキャストを
            //    通してはいけない。通すと惑星のクリックと建築の配置レイを食う（T-4）。
            //    小さくしたあとも面積は十分大きく、この約束は生きている
            m_Group.interactable = false;
            m_Group.blocksRaycasts = false;
        }

        // 個々の Image / TMP でも落としておく（CanvasGroup を外されても効くように）
        if (m_Background != null) m_Background.raycastTarget = false;
        if (m_SpeakerText != null) m_SpeakerText.raycastTarget = false;
        if (m_BodyText != null) m_BodyText.raycastTarget = false;
    }

    /// <summary>フェード秒数の供給元を差す。StoryDirector の初期化から1回だけ呼ぶ。</summary>
    public void SetConfig(StoryConfigSO config) => m_Config = config;

    /// <summary>
    /// レイアウトを切り替える。<b>タイトルは画面上端、ゲーム内は画面下端。</b>
    ///
    /// ⚠️ <see cref="ShowAsync"/> の直前に必ず対で呼ぶこと。省くと前回のレイアウトが残り、
    ///    タイトルの直後に出るゲーム内の1本目が画面上端に出る（T-26）。
    ///
    /// ⚠️ タイトルで上端に置くのは、下端に全幅の空きが無いためである（2026-08-19 実測・ユーザー決定）。
    ///    タイトルの下半分はメニュー x[120..940] y[120..600] と
    ///    ニュースパネル x[1244..1864] y[56..170] が占めており、
    ///    下端に置くとメニューの最下行（言語設定）を覆う。上端は全幅が空いている。
    ///    <b>そのため設計書 §5-3 の「タイトルは右を700空ける」は不要になった</b>
    ///    （あれは下端に置く前提で TitleNoticePanel を避けるための値だった）。
    ///
    /// ⚠️ しっぽは<b>常に画面の外側</b>を向く（タイトル＝上向き／ゲーム内＝下向き）。
    ///    しっぽは本体の外へ <see cref="StoryBubbleFrame.TailHeight"/> だけはみ出すので、
    ///    画面端からの余白にその分を足す。足さないと、タイトルでしっぽの先が画面上端に
    ///    刺さって切れて見える。
    /// </summary>
    public void SetLayout(StoryBubbleLayout layout)
    {
        if (m_Rect == null) return;

        bool title = layout == StoryBubbleLayout.Title;
        float edge = title ? 1f : 0f;

        ApplyParent(title);

        // しっぽの向きは幅・位置より先に決める。はみ出し量を下で使う
        float tailHeight = 0f;
        if (m_Frame != null)
        {
            m_Frame.SetTailSide(title);
            tailHeight = m_Frame.TailHeight;
        }

        // ⚠️ アンカーとピボットを先に決めてから anchoredPosition / sizeDelta を入れること。
        //    offsetMin / offsetMax を直に書くと、高さを握っている ContentSizeFitter と食い合う。
        //    横方向は左端の 1 点に留める（0..1 に伸ばすと sizeDelta.x が「画面幅からの差」に
        //    なり、固定幅を指定できなくなる）
        m_Rect.anchorMin = new Vector2(0f, edge);
        m_Rect.anchorMax = new Vector2(0f, edge);
        m_Rect.pivot     = new Vector2(0f, edge);

        // 本文の量に依らず横幅は固定。高さだけ ContentSizeFitter が握る
        m_Rect.sizeDelta = new Vector2(m_BubbleWidth, m_Rect.sizeDelta.y);

        // 左寄せ。ピボットが左なので x は右向き（正）。
        // 上端はピボットが上なので y は下向き（負）、下端はピボットが下なので上向き（正）
        float margin = (title ? m_TitleTopMargin : m_InGameBottomMargin) + tailHeight;
        m_Rect.anchoredPosition = new Vector2(m_SideMargin, title ? -margin : margin);
    }

    /// <summary>
    /// 描画先のキャンバスを切り替える。
    ///
    /// ⚠️ タイトルロゴは <b>UI Canvas とは別の TitleCanvas</b> にあり、その参照カメラ
    ///    （Title UI Camera）は Main Camera のオーバーレイスタックで <b>UI Camera より後ろ</b>に
    ///    積まれている。オーバーレイはスタック順に描かれるので、<b>Canvas の sortingOrder では
    ///    ロゴより前に出せない</b>（TitleCanvas は order -1 なのに前に出るのはこのため）。
    ///    タイトルのあいだだけ TitleCanvas 側へ移し、その中で最後尾に置くのが唯一の解法である。
    ///
    /// ⚠️ 逆に、ゲーム内では必ず UI Canvas 側へ戻すこと。TitleCanvas は降り立つときに
    ///    <c>SetActive(false)</c> されるので（DisableTitleUiRendering）、
    ///    そのままにすると吹き出しごと非表示になる。
    ///    <b>戻す経路は2つある。</b>「次に SetLayout(InGame) が呼ばれたとき」だけに頼ってはいけない——
    ///    マルチプレイのゲストは <c>CanTrackStoryProgress</c> が恒久的に false で、
    ///    ゲーム内のトリガが一度も受理されない＝SetLayout(InGame) が一度も呼ばれない。
    ///    そのため、タイトルを離れる時点で <see cref="RestoreInGameParent"/> も呼んでいる。
    ///
    /// 両キャンバスは CanvasScaler が同一（Scale With Screen Size / 1920×1080 / 幅基準）なので、
    /// 移し替えてもレイアウトの数値は変わらない。
    /// </summary>
    void ApplyParent(bool title)
    {
        RectTransform target = title ? m_TitleParent : m_InGameParent;
        if (target == null) return;

        if (transform.parent != target)
            transform.SetParent(target, false);

        // タイトル側はロゴ（同じキャンバスの子）より後ろに描かせる。
        // ゲーム内はシーンで組んだ位置へ戻す
        if (title) transform.SetAsLastSibling();
        else transform.SetSiblingIndex(Mathf.Clamp(m_InGameSiblingIndex, 0, Mathf.Max(0, target.childCount - 1)));
    }

    /// <summary>
    /// 描画先をゲーム内側（UI Canvas）へ戻す。タイトルを離れる時点で呼ぶ。
    /// ⚠️ 表示の有無とは無関係に呼べること。TitleCanvas が <c>SetActive(false)</c> される前に
    ///    抜けておくのが目的で、位置やαは触らない。
    /// </summary>
    public void RestoreInGameParent() => ApplyParent(false);

    /// <summary>
    /// 言語切替から呼ぶ。表示中なら現在の行を今の言語で引き直す。
    /// ⚠️ ApplyLocalizedFont を呼ぶだけでは足りない。あれは呼んだ瞬間の言語を当てるだけで、
    ///    設定画面での言語切替に追従しない（T-3）。
    /// </summary>
    public void RefreshLanguage()
    {
        if (!IsShowing) return;

        LocalizationLanguage language = ResolveLanguage();

        if (!string.IsNullOrEmpty(m_BodyKey))
            ApplyTexts(StoryText.Get(m_SpeakerKey, language), StoryText.Get(m_BodyKey, language), language);
        else
            ApplyFonts(language);
    }

    /// <summary>
    /// 引き直し用のキーを覚えさせる。<see cref="ShowAsync"/> の直前に呼ぶ。
    /// 渡さない場合、言語切替ではフォントだけが追従する。
    /// </summary>
    public void SetSourceKeys(string speakerKey, string bodyKey)
    {
        m_SpeakerKey = speakerKey;
        m_BodyKey = bodyKey;
    }

    /// <summary>
    /// 1本出す。フェードイン → 保持 → フェードアウト。
    /// ⚠️ 位置は動かさない（既存トーストは上へ流れるが、動かすと「UI に見える」）。
    /// </summary>
    public async UniTask<bool> ShowAsync(string speaker, string body, float holdSeconds, CancellationToken token)
    {
        if (m_Group == null || string.IsNullOrEmpty(body)) return false;

        CancelShowSequence();

        m_ShowCts = CancellationTokenSource.CreateLinkedTokenSource(
            token, this.GetCancellationTokenOnDestroy());
        CancellationToken linked = m_ShowCts.Token;

        int sequenceId = ++m_ShowSequenceId;
        IsShowing = true;

        try
        {
            m_Group.alpha = 0f;
            if (!gameObject.activeSelf) gameObject.SetActive(true);
            ApplyTexts(speaker, body, ResolveLanguage());

            float fadeIn = m_Config != null ? m_Config.FadeInSeconds : 0.35f;
            float fadeOut = m_Config != null ? m_Config.FadeOutSeconds : 1f;

            // ⚠️ SetUpdate(true) を外さないこと。タイトルは timeScale を落とす経路があり、
            //    スケール時間で回すとフェードが永久に終わらない
            await m_Group.DOFade(1f, fadeIn)
                .SetUpdate(true)
                .SetLink(gameObject)
                .ToUniTask(tweenCancelBehaviour: TweenCancelBehaviour.Kill, cancellationToken: linked);

            await UniTask.Delay(
                TimeSpan.FromSeconds(Mathf.Max(0f, holdSeconds)),
                DelayType.UnscaledDeltaTime,
                cancellationToken: linked);

            await m_Group.DOFade(0f, fadeOut)
                .SetUpdate(true)
                .SetLink(gameObject)
                .ToUniTask(tweenCancelBehaviour: TweenCancelBehaviour.Kill, cancellationToken: linked);

            return !linked.IsCancellationRequested && sequenceId == m_ShowSequenceId;
        }
        catch (OperationCanceledException)
        {
            // F11・シーン遷移・タイトル復帰。消化済みの記録はそのまま維持する
            return false;
        }
        finally
        {
            // 自分がまだ現役のときだけ後始末する（世代が進んでいたら次の表示に任せる）
            if (this != null && sequenceId == m_ShowSequenceId)
            {
                if (m_Group != null) m_Group.alpha = 0f;
                IsShowing = false;
            }
        }
    }

    /// <summary>
    /// 即座に消す。F11・タイトルのダイアログ・シーン遷移から呼ぶ。
    /// ⚠️ 消化済みの記録は取り消さない（取り消すと同じ行が出続ける）。
    /// </summary>
    public void HideImmediate()
    {
        CancelShowSequence();
        m_ShowSequenceId++;

        if (m_Group != null)
        {
            m_Group.DOKill();
            m_Group.alpha = 0f;
        }

        IsShowing = false;
    }

    void CancelShowSequence()
    {
        if (m_ShowCts == null) return;

        m_ShowCts.Cancel();
        m_ShowCts.Dispose();
        m_ShowCts = null;
    }

    void OnDestroy()
    {
        CancelShowSequence();
    }

    void ApplyTexts(string speaker, string body, LocalizationLanguage language)
    {
        if (m_SpeakerText != null)
        {
            bool hasSpeaker = !string.IsNullOrEmpty(speaker);
            m_SpeakerText.gameObject.SetActive(hasSpeaker);
            if (hasSpeaker) m_SpeakerText.text = speaker;
        }

        ApplyFonts(language);

        if (m_BodyText != null)
        {
            if (m_Rect != null) LayoutRebuilder.ForceRebuildLayoutImmediate(m_Rect);
            float availableWidth = m_BodyText.rectTransform.rect.width - m_BodyText.margin.x - m_BodyText.margin.z;
            m_BodyText.text = NpcDialogueLineBreaker.BalanceTwoLines(
                body,
                availableWidth,
                value => m_BodyText.GetPreferredValues(value, Mathf.Infinity, Mathf.Infinity).x);
        }

        // ⚠️ ここで高さを確定させてから枠へ寸法を渡すこと。ContentSizeFitter の更新は
        //    フレーム末のレイアウト再構築まで遅れるので、待つと最初の1フレームだけ
        //    前の行数のまま枠が描かれ、フェードインの立ち上がりで枠が跳ねる。
        if (m_Rect != null) LayoutRebuilder.ForceRebuildLayoutImmediate(m_Rect);
        if (m_Frame != null) m_Frame.Refresh();
    }

    void ApplyFonts(LocalizationLanguage language)
    {
        if (m_FontSettings == null) return;

        TMP_FontAsset font = m_FontSettings.GetFont(language);
        if (font == null) return;

        if (m_SpeakerText != null) m_SpeakerText.font = font;
        if (m_BodyText != null) m_BodyText.font = font;
    }

    LocalizationLanguage ResolveLanguage()
    {
        if (m_UIcanvasCtrl == null)
            m_UIcanvasCtrl = FindAnyObjectByType<UIcanvasCtrl>();

        return m_UIcanvasCtrl != null ? m_UIcanvasCtrl.CurrentLanguage : LocalizationLanguage.JP;
    }
}

/// <summary>
/// 吹き出しの置き場所。横幅も左右の位置もどちらも同じで、変わるのは上下の位置と
/// しっぽの向きだけ（2026-08-21 に左寄せへ変更。それ以前は中央寄せだった）。
/// </summary>
public enum StoryBubbleLayout : byte
{
    /// <summary>ゲーム内。画面左下・しっぽは下向き。</summary>
    InGame = 0,

    /// <summary>タイトル。画面左上・しっぽは上向き（下端はメニューとニュースパネルが占めている）。</summary>
    Title = 1,
}
