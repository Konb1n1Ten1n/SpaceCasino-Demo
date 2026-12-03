using UnityEngine;

public partial class SlotCtrl
{
    ReelIconData m_TutorialIcon;

    // 実在する全リール共通の図柄だけを選ぶ。配当は通常のペイライン計算で精算する。
    bool SelectTutorialIcon()
    {
        m_TutorialIcon = null;
        for (int i = 0; i < m_ReelParents[0].childCount; i++)
        {
            var candidate = GetReelIconData(0, i);
            if (candidate == null || Mathf.FloorToInt(candidate.Multiplier * m_CurrentBetAmount) <= m_CurrentBetAmount) continue;
            bool common = true;
            for (int r = 1; r < m_ReelParents.Length; r++)
            {
                bool found = false;
                for (int n = 0; n < m_ReelParents[r].childCount; n++)
                    if (GetReelIconData(r, n)?.IconID == candidate.IconID) { found = true; break; }
                if (!found) { common = false; break; }
            }
            if (common) { m_TutorialIcon = candidate; return true; }
        }
        Debug.LogError("[チュートリアル] 収支がプラスになる共通図柄がありません。賭け金を返します。");
        return false;
    }
}
