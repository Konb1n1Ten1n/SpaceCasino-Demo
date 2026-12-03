using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using SpaceCasino.Notice;
using UnityEngine;

/// <summary>
/// アップデート通知のインゲーム表示と、タイトル画面のゲーム内ニュースの取り回し。
/// ニュースの見た目は <see cref="TitleNoticePanel"/> と <see cref="TitleNewsDetailPanel"/> が受け持ち、
/// ここではゲームパッドのナビゲーション対象とキャンセル動線だけを繋ぐ。
/// </summary>
public partial class UIcanvasCtrl : MonoBehaviour
{
    [Header("タイトル画面のニュース")]
    [SerializeField, Tooltip("タイトル右下のニュースパネル")]
    TitleNoticePanel m_TitleNoticePanel;

    /// <summary>アップデート通知のトースト表示秒数。読み切れるよう通常より長めにする。</summary>
    const float UPDATE_NOTICE_TOAST_SECONDS = 7f;

    /// <summary>
    /// このプロセスでアップデートのトーストを出したか。
    /// ⚠️ static にしてあるのは、ゲスト参加やスロット選び直しでシーンを作り直しても
    ///    降りるたびに同じ通知を出さないため。
    /// </summary>
    static bool s_UpdateNoticeToastShown;

#if UNITY_EDITOR
    /// <summary>Domain Reload を切っていると static が Play をまたいで残るため、毎回の再生で戻す。</summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetUpdateNoticeToastState() => s_UpdateNoticeToastShown = false;
#endif

    /// <summary>
    /// 惑星へ降り立ったあとに、アップデートがあれば1度だけトーストで知らせる。
    /// 配信の取得が終わっていなければ終わるまで待つ（起動直後に降りると間に合わないため）。
    /// </summary>
    async UniTaskVoid ShowUpdateNoticeToastAsync()
    {
        if (s_UpdateNoticeToastShown) return;

        try
        {
            CancellationToken token = this.GetCancellationTokenOnDestroy();

            await GameNoticeService.WaitForFetchAsync().AttachExternalCancellation(token);

            if (!GameNoticeService.IsUpdateAvailable) return;
            if (s_UpdateNoticeToastShown) return;
            s_UpdateNoticeToastShown = true;

            await ShowNotificationAsync(
                $"{GameNoticeService.UpdateHeadline}。Steamで更新してください。",
                UPDATE_NOTICE_TOAST_SECONDS,
                token);
        }
        catch (OperationCanceledException)
        {
            // シーン破棄・タイトルへ戻った。通知しないだけで害は無い
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[UIcanvasCtrl] アップデート通知の表示に失敗しました: {e.Message}");
        }
    }

    /// <summary>
    /// ESCメニューのアップデート通知行を、現在の配信状況から作り直す。
    /// 表示専用（押せない）。ボタンにするとメニューのナビゲーション順に割り込むため。
    /// </summary>
    void UpdateGameMenuNoticeRow()
    {
        if (m_GameMenu == null || m_GameMenu.UpdateNoticeRow == null) return;

        bool hasUpdate = GameNoticeService.IsUpdateAvailable;
        m_GameMenu.UpdateNoticeRow.SetActive(hasUpdate);

        if (!hasUpdate || m_GameMenu.UpdateNoticeText == null) return;

        GameNoticeEntry notice = GameNoticeService.Notice;
        string suffix = string.IsNullOrWhiteSpace(notice.Title)
            ? string.Empty
            : $"　{notice.Title.Trim()}";

        m_GameMenu.UpdateNoticeText.text = $"▶ {GameNoticeService.UpdateHeadline}{suffix}";
    }

    // ---------------- タイトル画面のニュース ----------------

    /// <summary>ニュースの詳細ウィンドウが開いているか。開いているあいだは他の操作へ流さない。</summary>
    bool IsTitleNewsDetailVisible =>
        m_TitleNoticePanel != null &&
        m_TitleNoticePanel.DetailPanel != null &&
        m_TitleNoticePanel.DetailPanel.IsVisible;

    /// <summary>
    /// ニュースパネルの行が組み直されたらナビゲーション対象を作り直す。
    /// Awake / OnEnable ではなく <see cref="SetInit"/> 相当の初期化から1度だけ呼ぶこと。
    /// </summary>
    void SubscribeTitleNewsPanel()
    {
        if (m_TitleNoticePanel == null) return;

        // 二重購読を避けるため、必ず外してから足す
        m_TitleNoticePanel.OnRowsRebuilt -= HandleTitleNewsRowsRebuilt;
        m_TitleNoticePanel.OnRowsRebuilt += HandleTitleNewsRowsRebuilt;
    }

    void UnsubscribeTitleNewsPanel()
    {
        if (m_TitleNoticePanel == null) return;

        m_TitleNoticePanel.OnRowsRebuilt -= HandleTitleNewsRowsRebuilt;
    }

    void HandleTitleNewsRowsRebuilt()
    {
        InvalidateNavigationTargetCache();
    }

    /// <summary>
    /// タイトルのメインメニューが前面かどうかをニュースパネルへ伝える。
    /// 設定・言語・友達のダイアログを開くときは false、戻すときは true で呼ぶ。
    /// パネル自体はタイトル中ずっと出ているので、これをしないと設定画面の上から記事を開けてしまう。
    /// </summary>
    void SetTitleNewsMenuActive(bool active)
    {
        // 物語の吹き出しもタイトルのダイアログに追従させる（開いたら即座に消す）。
        // ⚠️ ここが設定・言語・友達・スロット選択の4経路が必ず通る唯一の合流点である
        SetStoryTitleMenuActive(active);

        if (m_TitleNoticePanel == null) return;

        m_TitleNoticePanel.SetTitleMenuActive(active);
    }

    /// <summary>
    /// ESC / キャンセルで詳細ウィンドウだけを閉じる。閉じたら true。
    /// </summary>
    public bool TryCloseTitleNewsDetail()
    {
        if (!IsTitleNewsDetailVisible) return false;

        m_TitleNoticePanel.DetailPanel.Close();
        InvalidateNavigationTargetCache();
        return true;
    }

    /// <summary>詳細ウィンドウのナビゲーション対象（閉じるボタンだけ）。</summary>
    void AddTitleNewsDetailNavigationTargets(List<GameObject> targets)
    {
        if (m_TitleNoticePanel == null || m_TitleNoticePanel.DetailPanel == null) return;

        AddButtonTarget(targets, m_TitleNoticePanel.DetailPanel.CloseButton, false);
    }

    /// <summary>
    /// タイトルメニュー表示中に、ニュースの見出し行と「すべて既読」を選択対象へ加える。
    ///
    /// ⚠️ タイトルの5項目より後ろに置くこと。先頭に入れると、既存のメニュー操作で
    ///    最初に選ばれる項目が「惑星へ降り立つ」からニュースへ変わってしまう。
    /// </summary>
    void AddTitleNewsNavigationTargets(List<GameObject> targets)
    {
        if (m_TitleNoticePanel == null) return;
        if (!m_TitleNoticePanel.isActiveAndEnabled) return;
        if (!m_TitleNoticePanel.IsInteractable) return;

        IReadOnlyList<TitleNewsRow> rows = m_TitleNoticePanel.Rows;
        for (int i = 0; i < rows.Count; i++)
        {
            TitleNewsRow row = rows[i];
            if (row == null || !row.gameObject.activeInHierarchy) continue;

            AddButtonTarget(targets, row.Button, false);
        }

        AddButtonTarget(targets, m_TitleNoticePanel.MarkAllReadButton, false);
    }
}
