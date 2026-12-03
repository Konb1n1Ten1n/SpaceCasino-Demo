#if UNITY_EDITOR || SPACECASINO_DEBUG
using UnityEngine;

/// <summary>
/// デバッグツールの状態を保持する static クラス。
/// デバッグパネル（DebugToolsPanel）が書き込み、各ゲームのフックが読み取る。
/// リリースビルドではファイルごとコンパイル除外される。
/// </summary>
public static class CasinoDebugState
{
    // ---------- チンチロ ----------
    /// <summary>強制出目の適用モード</summary>
    public enum ForceMode { Off, Once, Always }

    public static ForceMode ChinchiroMode = ForceMode.Off;
    /// <summary>次のロールで上を向かせたい3つの出目（1〜6）</summary>
    public static readonly int[] ChinchiroDice = { 1, 1, 1 };

    /// <summary>
    /// 強制出目が有効なら true を返し、Once モードの場合は消費して Off に戻す。
    /// ChinchiroView（物理ロール）と ChinchiroCtrl.RollDice（スキップ経路）の両方から呼ばれるが、
    /// 1回のロールで消費されるのはどちらか一方のみ。
    /// </summary>
    public static bool TryConsumeChinchiroDice(out int[] dice)
    {
        dice = null;
        if (ChinchiroMode == ForceMode.Off) return false;
        dice = new[]
        {
            Mathf.Clamp(ChinchiroDice[0], 1, 6),
            Mathf.Clamp(ChinchiroDice[1], 1, 6),
            Mathf.Clamp(ChinchiroDice[2], 1, 6),
        };
        if (ChinchiroMode == ForceMode.Once)
            ChinchiroMode = ForceMode.Off;
        return true;
    }

    // ---------- スロット ----------
    public static bool SlotForceEnabled;
    /// <summary>リールごとの強制停止アイコン番号（-1 = ランダム）。リール数は実行時に合わせる</summary>
    public static readonly int[] SlotForcedIcons = { -1, -1, -1, -1, -1, -1, -1, -1, -1 };

    /// <summary>
    /// 強制指定があればそのアイコン番号を返す。
    /// ⚠️ 指定が無いときに乱数を返してはいけない。呼び出し側（SlotCtrl）は台の当たりはずれ補正を
    ///    掛けたうえで停止位置を決めるので、ここで出目まで決めてしまうと補正が素通りする。
    /// </summary>
    public static bool TryGetForcedSlotStopIcon(int reelIndex, int iconCount, out int iconNumber)
    {
        iconNumber = 0;

        if (!SlotForceEnabled) return false;
        if (reelIndex < 0 || reelIndex >= SlotForcedIcons.Length) return false;
        if (SlotForcedIcons[reelIndex] < 0 || SlotForcedIcons[reelIndex] >= iconCount) return false;

        iconNumber = SlotForcedIcons[reelIndex];
        return true;
    }

    // ---------- ルーレット ----------
    public static bool RouletteForceEnabled;
    /// <summary>強制インさせたいポケット番号（0〜36）</summary>
    public static int RouletteForcedPocket;

    /// <summary>
    /// 着地後の配当「+N」の出し方。
    /// Normal = 桁がスロットのように回ってから確定（通常）／
    /// Instant = 回さずに確定値を最初から静止表示（収録・スクリーンショット用）／
    /// Hidden = 配当の数字とリザルト VFX を出さない（盤だけを撮る収録用）。
    /// ⚠️ 表示だけの切り替えで、配当の加算は全モードで同じ。
    /// </summary>
    public enum RouletteResultDisplay { Normal, Instant, Hidden }

    public static RouletteResultDisplay RouletteResultMode = RouletteResultDisplay.Normal;
}
#endif
