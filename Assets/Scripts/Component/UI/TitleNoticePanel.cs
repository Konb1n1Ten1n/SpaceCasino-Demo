using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using SpaceCasino.Notice;
using TextImport;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// タイトル画面の右下に出るゲーム内ニュースのパネル。
///
/// 配信（<see cref="GameNoticeService"/>）が取れて出す記事があるときだけフェードインし、
/// 見出しだけを新しい順に並べる。行を押すと <see cref="TitleNewsDetailPanel"/> が本文を開く。
///
/// ⚠️ 行は押せる＝タイトル画面のゲームパッド選択対象が増える。
///    順番は UIcanvasCtrl 側（AddTitleNewsNavigationTargets）が明示的に組み立てているので、
///    行を増減させたら必ずそちらのナビゲーション対象も合っているか確かめること。
/// </summary>
public class TitleNoticePanel : MonoBehaviour
{
    [SerializeField, Tooltip("パネル全体の CanvasGroup。未設定ならこの GameObject から取得する")]
    CanvasGroup m_Group;

    [SerializeField, Tooltip("見出しの TMP（「■ ニュース」）")]
    TMP_Text m_HeaderText;

    [SerializeField, Tooltip("見出し行を並べる親（VerticalLayoutGroup）")]
    RectTransform m_RowRoot;

    [SerializeField, Tooltip("見出し行の雛形。シーン上では非アクティブにしておくこと")]
    TitleNewsRow m_RowTemplate;

    [SerializeField, Tooltip("「すべて既読」ボタン")]
    Button m_MarkAllReadButton;

    [SerializeField, Tooltip("「すべて既読」ボタンのラベル TMP")]
    TMP_Text m_MarkAllReadText;

    [SerializeField, Tooltip("記事本文を開くモーダル")]
    TitleNewsDetailPanel m_DetailPanel;

    [SerializeField, Tooltip("言語別フォント設定 SO（レトロUI用）")]
    FontSettingsSO m_FontSettings;

    [SerializeField, Tooltip("現在の言語の取得元。未設定ならシーンから探す")]
    UIcanvasCtrl m_UIcanvasCtrl;

    [SerializeField, Min(1), Tooltip("右下に並べる見出しの最大数。超えた記事は出さない")]
    int m_MaxRows = 5;

    [SerializeField, Min(0f), Tooltip("フェードインの秒数")]
    float m_FadeDuration = 0.4f;

    [SerializeField, Min(0f), Tooltip("配信が取れてから出すまでの間（秒）。タイトルが出そろってから静かに現れる")]
    float m_ShowDelay = 0.8f;

    /// <summary>生成済みの行。表示件数が減ったぶんは非アクティブにして使い回す。</summary>
    readonly List<TitleNewsRow> m_Rows = new List<TitleNewsRow>();

    /// <summary>いま並べている記事。「すべて既読」の対象になる。</summary>
    readonly List<GameNewsEntry> m_Displayed = new List<GameNewsEntry>();

    bool m_Subscribed;
    bool m_IsShown;

    /// <summary>フェードインが済んで、行を押せる状態になったか。</summary>
    bool m_ShownInteractable;

    /// <summary>
    /// 他のタイトルダイアログ（設定・言語・友達）が開いていないか。
    /// パネル自体はタイトル中ずっと出ているので、これを見ないと設定画面の上から
    /// 記事を開けてしまう。
    /// </summary>
    bool m_TitleMenuActive = true;

    /// <summary>詳細モーダル。UIcanvasCtrl のキャンセル処理が触る。</summary>
    public TitleNewsDetailPanel DetailPanel => m_DetailPanel;

    /// <summary>ナビゲーション対象の追加順を決めるため、表示中の行を上から返す。</summary>
    public IReadOnlyList<TitleNewsRow> Rows => m_Rows;

    /// <summary>「すべて既読」ボタン。ナビゲーション対象として最後に加える。</summary>
    public Button MarkAllReadButton => m_MarkAllReadButton;

    /// <summary>
    /// 押せる状態か。フェードインが始まるまでは false で、その間はナビゲーション対象にも入れない。
    /// </summary>
    public bool IsInteractable => m_ShownInteractable && m_TitleMenuActive;

    /// <summary>
    /// タイトルのメインメニューが前面かどうかを伝える。
    /// 設定・言語・友達のダイアログが開いているあいだは false にすること。
    /// false にした時点で開いている記事も閉じる。
    /// </summary>
    public void SetTitleMenuActive(bool active)
    {
        if (m_TitleMenuActive == active) return;

        m_TitleMenuActive = active;

        if (!active && m_DetailPanel != null)
            m_DetailPanel.Close();

        ApplyInteractable();
    }

    void ApplyInteractable()
    {
        bool on = IsInteractable;

        if (m_Group != null)
        {
            m_Group.interactable = on;
            m_Group.blocksRaycasts = on;
        }

        // 押せる／押せないが変わった＝ナビゲーション対象が変わった
        OnRowsRebuilt?.Invoke();
    }

    /// <summary>行の並びが変わった（＝ナビゲーション対象を組み直す必要がある）ときに発火する。</summary>
    public event Action OnRowsRebuilt;

    void Awake()
    {
        if (m_Group == null) TryGetComponent(out m_Group);

        if (m_Group != null)
        {
            m_Group.alpha = 0f;
            m_Group.interactable = false;
            m_Group.blocksRaycasts = false;
        }

        if (m_RowTemplate != null)
            m_RowTemplate.gameObject.SetActive(false);

        if (m_MarkAllReadButton != null)
            m_MarkAllReadButton.onClick.AddListener(HandleMarkAllRead);
    }

    void OnDestroy()
    {
        if (m_MarkAllReadButton != null)
            m_MarkAllReadButton.onClick.RemoveListener(HandleMarkAllRead);
    }

    void OnEnable()
    {
        if (!m_Subscribed)
        {
            GameNoticeService.OnUpdated += HandleNoticeUpdated;
            GameNewsReadState.OnChanged += HandleReadStateChanged;
            m_Subscribed = true;
        }

        if (m_DetailPanel != null)
            m_DetailPanel.OnClosed += HandleDetailClosed;

        // 有効化より前に取得が終わっている場合（シーン再ロード後など）もここで拾う
        Refresh();
    }

    void OnDisable()
    {
        if (m_DetailPanel != null)
            m_DetailPanel.OnClosed -= HandleDetailClosed;

        if (!m_Subscribed) return;

        GameNoticeService.OnUpdated -= HandleNoticeUpdated;
        GameNewsReadState.OnChanged -= HandleReadStateChanged;
        m_Subscribed = false;
    }

    void HandleNoticeUpdated()
    {
        if (this == null) return;
        Refresh();
    }

    void HandleReadStateChanged()
    {
        if (this == null) return;
        RefreshReadBadges();
    }

    void HandleDetailClosed()
    {
        if (this == null) return;

        // ⚠️ 開くときと同じく、閉じたときもナビゲーション対象を組み直させること。
        //    ESC 経路（UIcanvasCtrl.TryCloseTitleNewsDetail）は自分で無効化しているが、
        //    「閉じる」ボタンと暗幕クリックはここしか通らない。無効化しないと
        //    「閉じるボタンだけ」のキャッシュが残り、閉じた後もタイトルの項目を選べない。
        OnRowsRebuilt?.Invoke();

        RefreshReadBadges();
    }

    /// <summary>
    /// 言語切替から呼ぶ。見出し・ボタン・行の文面を今の言語で作り直す。
    /// </summary>
    public void RefreshLanguage() => Refresh();

    /// <summary>配信内容を反映する。出すものが無ければ何もしない（隠したままにする）。</summary>
    void Refresh()
    {
        if (m_RowRoot == null || m_RowTemplate == null) return;

        IReadOnlyList<GameNewsEntry> news = GameNoticeService.News;
        if (news == null || news.Count == 0) return;

        LocalizationLanguage language = ResolveLanguage();

        if (m_HeaderText != null)
        {
            m_HeaderText.text = GameNewsUiText.Header(language);
            ApplyFont(m_HeaderText, language);
        }

        if (m_MarkAllReadText != null)
        {
            m_MarkAllReadText.text = GameNewsUiText.MarkAllRead(language);
            ApplyFont(m_MarkAllReadText, language);
        }

        BuildRows(news, language);

        if (m_IsShown)
        {
            // 既に出ている。文字と行だけ差し替えて演出は繰り返さない
            OnRowsRebuilt?.Invoke();
            return;
        }

        m_IsShown = true;
        ShowAsync(this.GetCancellationTokenOnDestroy()).Forget();
    }

    void BuildRows(IReadOnlyList<GameNewsEntry> news, LocalizationLanguage language)
    {
        m_Displayed.Clear();

        int count = Mathf.Min(news.Count, Mathf.Max(1, m_MaxRows));

        for (int i = 0; i < count; i++)
        {
            GameNewsEntry entry = news[i];
            if (entry == null) continue;

            TitleNewsRow row = GetOrCreateRow(m_Displayed.Count);
            if (row == null) break;

            row.gameObject.SetActive(true);
            row.Bind(entry, language, m_FontSettings, HandleRowClicked);
            m_Displayed.Add(entry);
        }

        // 前回より減ったぶんを畳む
        for (int i = m_Displayed.Count; i < m_Rows.Count; i++)
        {
            if (m_Rows[i] != null)
                m_Rows[i].gameObject.SetActive(false);
        }

        if (m_MarkAllReadButton != null)
            m_MarkAllReadButton.gameObject.SetActive(m_Displayed.Count > 0);
    }

    TitleNewsRow GetOrCreateRow(int index)
    {
        if (index < m_Rows.Count) return m_Rows[index];

        TitleNewsRow row = Instantiate(m_RowTemplate, m_RowRoot);
        row.name = $"NewsRow{index:00}";
        m_Rows.Add(row);
        return row;
    }

    void RefreshReadBadges()
    {
        for (int i = 0; i < m_Rows.Count; i++)
        {
            if (m_Rows[i] != null && m_Rows[i].gameObject.activeSelf)
                m_Rows[i].RefreshReadState();
        }
    }

    void HandleRowClicked(GameNewsEntry entry)
    {
        if (entry == null || m_DetailPanel == null) return;

        m_DetailPanel.Open(entry, ResolveLanguage(), m_FontSettings);

        // ⚠️ 開いた瞬間にナビゲーション対象を組み直させること。
        //    UIcanvasCtrl は「モーダルが開いていれば閉じるボタンだけ」を返すが、その判定は
        //    キャッシュが dirty のときしか走らない。ここで無効化しないと、開く直前に確定した
        //    「タイトル5項目＋ニュース行」のままになり、モーダルを見ているのに背後へ選択が動く。
        OnRowsRebuilt?.Invoke();

        // 開いた時点で既読になるので、背後の行のバッジもその場で落とす
        RefreshReadBadges();
    }

    void HandleMarkAllRead()
    {
        GameNewsReadState.MarkAllRead(m_Displayed);
        RefreshReadBadges();
    }

    LocalizationLanguage ResolveLanguage()
    {
        if (m_UIcanvasCtrl == null)
            m_UIcanvasCtrl = FindAnyObjectByType<UIcanvasCtrl>();

        return m_UIcanvasCtrl != null ? m_UIcanvasCtrl.CurrentLanguage : LocalizationLanguage.JP;
    }

    void ApplyFont(TMP_Text target, LocalizationLanguage language)
    {
        if (target == null || m_FontSettings == null) return;

        TMP_FontAsset font = m_FontSettings.GetFont(language);
        if (font != null) target.font = font;
    }

    async UniTaskVoid ShowAsync(CancellationToken token)
    {
        try
        {
            if (m_ShowDelay > 0f)
                await UniTask.Delay(TimeSpan.FromSeconds(m_ShowDelay), true, cancellationToken: token);

            if (m_Group == null) return;

            // ⚠️ SetUpdate(true) を外さないこと。タイトルは timeScale を落とす経路があり、
            //    スケール時間で回すとフェードが永久に終わらない。
            await m_Group.DOFade(1f, m_FadeDuration)
                .SetUpdate(true)
                .SetLink(gameObject)
                .ToUniTask(tweenCancelBehaviour: TweenCancelBehaviour.Kill, cancellationToken: token);
        }
        catch (OperationCanceledException)
        {
            // シーン破棄・タイトル終了。何もしない
        }
        finally
        {
            // ⚠️ 押せるようにするのはフェードが終わってから。CanvasGroup の alpha 0 は
            //    レイキャストを止めないので、フェード中に立てると「まだ見えていない行」を
            //    クリック・決定できてしまう。
            // ⚠️ finally に置くこと。m_IsShown は開始前に立つので、tween を外から
            //    Kill された経路で try の中に置くと、行が永久に押せないまま残る。
            if (this != null)
            {
                m_ShownInteractable = true;
                ApplyInteractable();

                // config.dat の読込がニュース取得より遅れていた場合に備えて、ここで既読を取り直す
                RefreshReadBadges();
            }
        }
    }
}
