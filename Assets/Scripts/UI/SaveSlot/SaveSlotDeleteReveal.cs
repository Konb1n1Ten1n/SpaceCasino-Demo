using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 削除ボタンを「その行か、削除ボタン自身が選択・ホバーされている間だけ」見せる。
///
/// ⚠️ 行の状態だけを見てはいけない。ゲームパッドで削除ボタンへフォーカスを移すと
///    その瞬間に行は非選択になるので、行だけを条件にするとボタンが消える。
///    行と削除ボタンの両方を見て OR を取ること。
///
/// ⚠️ <see cref="CanvasGroup.interactable"/> は触らないこと。false にすると
///    <see cref="UnityEngine.UI.Selectable"/> がナビゲーションから外れ、
///    「行 → 右で削除ボタンへ」の明示ナビが届かなくなる。
///    見た目は alpha、マウス操作は blocksRaycasts で止めれば足りる。
/// </summary>
[DisallowMultipleComponent]
public class SaveSlotDeleteReveal : MonoBehaviour
{
    CanvasGroup _group;

    /// <summary>表示条件を出す元。どれか1つでも強調されていれば見せる。</summary>
    readonly List<SaveSlotRowView> _sources = new List<SaveSlotRowView>();

    public void Setup(CanvasGroup group, params SaveSlotRowView[] sources)
    {
        _group = group;

        if (sources != null)
        {
            foreach (SaveSlotRowView source in sources)
            {
                if (source == null) continue;
                _sources.Add(source);
                source.StateChanged += Apply;
            }
        }

        Apply();
    }

    void OnDestroy()
    {
        foreach (SaveSlotRowView source in _sources)
        {
            if (source != null) source.StateChanged -= Apply;
        }
        _sources.Clear();
    }

    void Apply()
    {
        if (_group == null) return;

        bool visible = false;
        foreach (SaveSlotRowView source in _sources)
        {
            if (source == null || !source.IsHighlighted) continue;
            visible = true;
            break;
        }

        _group.alpha = visible ? 1f : 0f;
        _group.blocksRaycasts = visible;
    }
}
