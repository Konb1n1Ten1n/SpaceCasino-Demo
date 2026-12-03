using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// スロット選択画面の行・ボタンの反転表現（クリーム反転）。
/// <see cref="RetroMenuRow"/> と同じ役割だが、こちらは画面をコードから組み立てるため
/// 参照と配色を <see cref="Setup"/> で受け取る。
///
/// ⚠️ <see cref="SaveSlotSelectCtrl"/> の入れ子クラスにはしないこと。
///    MonoBehaviour は「ファイル名と一致する最上位クラス」であることを前提にした
///    経路（インスペクタ表示・シリアライズ）がいくつもある。
/// </summary>
[DisallowMultipleComponent]
public class SaveSlotRowView : MonoBehaviour,
    ISelectHandler, IDeselectHandler, IPointerEnterHandler, IPointerExitHandler
{
    Selectable _selectable;
    Image _background;
    List<TMP_Text> _texts;

    Color _normalBg;
    Color _activeBg;
    Color _disabledBg;
    Color _normalText;
    Color _activeText;
    Color _disabledText;

    bool _isSelected;
    bool _isHovered;

    /// <summary>選択・ホバー状態が変わったときに呼ばれる。</summary>
    public event Action StateChanged;

    /// <summary>
    /// 選択またはホバーされているか。
    ///
    /// ⚠️ 配色（<see cref="Apply"/>）と違って interactable を条件にしないこと。
    ///    読めない／新しすぎるセーブの行は interactable=false だが、
    ///    その行にも削除ボタンは出さなければならない。
    /// </summary>
    public bool IsHighlighted => _isSelected || _isHovered;

    public void Setup(
        Selectable selectable,
        Image background,
        List<TMP_Text> texts,
        Color normalBg, Color activeBg, Color disabledBg,
        Color normalText, Color activeText, Color disabledText)
    {
        _selectable = selectable;
        _background = background;
        _texts = texts;

        _normalBg = normalBg;
        _activeBg = activeBg;
        _disabledBg = disabledBg;
        _normalText = normalText;
        _activeText = activeText;
        _disabledText = disabledText;

        Apply();
    }

    /// <summary>
    /// 配色を今の状態で塗り直す。
    ///
    /// ⚠️ <c>Selectable.interactable</c> を外から変えたときは必ず呼ぶこと。
    ///    <see cref="Apply"/> は <see cref="Setup"/> と選択・ホバーの通知でしか走らないため、
    ///    呼ばないと「押せないのに押せる見た目」のまま残る
    ///    （2026-08-31 の Play Mode 実測で、家のミニゲームの全体攻撃ボタンが該当した）。
    /// </summary>
    public void Refresh() => Apply();

    public void OnSelect(BaseEventData eventData) { _isSelected = true; Apply(); }
    public void OnDeselect(BaseEventData eventData) { _isSelected = false; Apply(); }
    public void OnPointerEnter(PointerEventData eventData) { _isHovered = true; Apply(); }
    public void OnPointerExit(PointerEventData eventData) { _isHovered = false; Apply(); }

    /// <summary>
    /// 非表示になるときにホバーと選択を畳む。
    ///
    /// ⚠️ 隠している（activeInHierarchy=false）あいだは PointerExit も Deselect も届かない。
    ///    <c>ExecuteEvents</c> は非アクティブなコンポーネントへイベントを送らないので、
    ///    ホバー中・選択中に SetActive(false) されると、次に出したとき反転したまま残る
    ///    （2026-09-03 の Play Mode 実測: 家のミニゲームで「こうげき」を押すとコマンド列が
    ///    丸ごと隠れて対象選択に切り替わり、戻ってきた「こうげき」「ほきゅう」が
    ///    ホバーしていないのに反転していた）。
    ///    EventSystem 側は自動では片付かない。隠れているあいだも非アクティブなボタンを
    ///    選択したまま指し続け（実測）、あとで別の理由で null になる。ここで畳むのは
    ///    見た目のフラグだけで、EventSystem の選択には触らない。
    ///    出し直したときにカーソルが上にあれば、入力モジュールがその場で PointerEnter を送り直す。
    /// </summary>
    void OnDisable()
    {
        if (!_isSelected && !_isHovered) return;

        _isSelected = false;
        _isHovered = false;
        Apply();
    }

    void Apply()
    {
        bool interactable = _selectable == null || _selectable.interactable;
        bool active = interactable && (_isSelected || _isHovered);

        if (_background != null)
            _background.color = !interactable ? _disabledBg : (active ? _activeBg : _normalBg);

        if (_texts != null)
        {
            Color color = !interactable ? _disabledText : (active ? _activeText : _normalText);
            foreach (TMP_Text text in _texts)
            {
                if (text != null) text.color = color;
            }
        }

        // ⚠️ 配色を早期 return で飛ばさないこと。通知が止まると
        //    削除ボタンの出し入れ（SaveSlotDeleteReveal）が追従しなくなる。
        StateChanged?.Invoke();
    }
}
