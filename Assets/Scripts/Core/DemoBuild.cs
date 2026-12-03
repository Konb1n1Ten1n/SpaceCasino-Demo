#if PORTFOLIO_DEMO && (!DEMO_BUILD || PLAYTEST_BUILD || SPACECASINO_DEBUG)
#error The portfolio demo requires DEMO_BUILD and does not support playtest or debug defines.
#endif

using UnityEngine;

/// <summary>
/// ビルド種別と、体験版だけに適用する内容制限を一元化する静的クラス。
///
/// 【不変条件】DEMO_BUILD / PLAYTEST_BUILD を直接見る #if は、プロジェクト全体で次の3箇所だけに保つ。
///   ・このクラス（ビルド種別と内容制限）
///   ・SteamBootstrap.APP_ID（接続先Steamアプリ）
///   ・SaveSystemConfig（セーブフォルダのキーと config.dat のファイル名）
/// 新しく #if を書く前に、まずこのクラスのプロパティで済まないか検討すること。
/// 保存先やSteam種別には IsDemo / IsPlaytest、内容制限には HasContentRestrictions を使う。
/// </summary>
public static class DemoBuild
{
    /// <summary>
    /// 体験版系のビルド種別かどうか。プレイテスト版も同じセーブフォルダ（固定キー demo）を使う。
    /// </summary>
    // const ではなくプロパティにする（if (IsDemo) 分岐の到達不能警告 CS0162 を避けるため）
    public static bool IsDemo
    {
#if DEMO_BUILD || PLAYTEST_BUILD
        get => true;
#else
        get => false;
#endif
    }

    /// <summary>プレイテスト版ビルドかどうか。</summary>
    public static bool IsPlaytest
    {
#if PLAYTEST_BUILD
        get => true;
#else
        get => false;
#endif
    }

    static DemoConfigSO s_Config;

    /// <summary>体験版だけに内容制限を適用する。両defineがある場合はPlaytestを優先する。</summary>
    public static bool HasContentRestrictions => IsDemo && !IsPlaytest;

    /// <summary>体験版設定（製品版ビルドでは常に null）</summary>
    public static DemoConfigSO Config
    {
        get
        {
            if (!IsDemo) return null;
            if (s_Config == null)
                s_Config = Resources.Load<DemoConfigSO>("DemoConfig");
            return s_Config;
        }
    }

    /// <summary>体験版のStarChip所持上限を適用した値を返す（製品版・上限0以下は素通し）</summary>
    public static int ClampStarChip(int value)
    {
        if (!HasContentRestrictions) return value;
        var config = Config;
        if (config == null || config.MaxStarChip <= 0) return value;
        return Mathf.Min(value, config.MaxStarChip);
    }

    /// <summary>
    /// 体験版で到達できる緑化段階の上限。製品版・設定未配置・負値のときは -1（無制限）。
    /// </summary>
    public static int MaxGrowthStageIndex
    {
        get
        {
            if (!HasContentRestrictions) return -1;
            var config = Config;
            if (config == null || config.MaxGrowthStageIndex < 0) return -1;
            return config.MaxGrowthStageIndex;
        }
    }

    /// <summary>体験版の緑化段階上限を適用した段階番号を返す（製品版・無制限は素通し）</summary>
    public static int ClampGrowthStageIndex(int stageIndex)
    {
        int max = MaxGrowthStageIndex;
        if (max < 0) return stageIndex;
        return Mathf.Min(stageIndex, max);
    }

    /// <summary>
    /// その段階が体験版の緑化上限に当たるかどうか。
    /// 段階アップのテロップに「続きは製品版」の一文を添えるかの判定に使う。
    /// </summary>
    public static bool IsGrowthStageCapped(int stageIndex)
    {
        int max = MaxGrowthStageIndex;
        return max >= 0 && stageIndex >= max;
    }

    /// <summary>プレイカード卓のゲームが解放されているかどうか</summary>
    public static bool IsPlayCardGameUnlocked(PlayCardCtrl.PlayCardType type)
    {
        if (!HasContentRestrictions) return true;
        var config = Config;
        switch (type)
        {
            case PlayCardCtrl.PlayCardType.Poker:
                return config != null && config.UnlockPoker;
            case PlayCardCtrl.PlayCardType.Baccarat:
                return config != null && config.UnlockBaccarat;
            default:
                return true; // Blackjack / FirstMenu は常時解放
        }
    }

    // チップ上限到達通知のスパム防止（精算のたびに連続表示しない）
    const float CAP_NOTICE_INTERVAL = 5f;
    static float s_LastCapNoticeTime = -999f;

    /// <summary>チップが上限でクランプされたことをトースト通知する（5秒スロットル）</summary>
    public static void NotifyStarChipCapped()
    {
        if (!HasContentRestrictions) return;
        if (Time.realtimeSinceStartup - s_LastCapNoticeTime < CAP_NOTICE_INTERVAL) return;

        var ui = CameraManager.Instance != null ? CameraManager.Instance.UICanvasCtrl : null;
        if (ui == null) return;

        s_LastCapNoticeTime = Time.realtimeSinceStartup;
        ui.ShowDemoChipCapNotice();
    }
}
