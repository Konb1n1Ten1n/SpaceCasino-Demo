using System;
using System.Collections.Generic;
using UnityEngine;
using BuiltInKeyBindingAction = UIcanvasCtrl.BuiltInKeyBindingAction;

namespace SpaceCasino.UI
{
    /// <summary>
    /// チュートリアルの目標。
    ///
    /// ⚠️ ここの数値はセーブデータのビット位置そのものなので、
    ///    既存の値を変更・削除・並べ替えしないこと。追加は末尾に限る。
    ///    （int のビットマスクで持つため、31 を超える項目は増やせない）
    /// </summary>
    public enum TutorialQuestId
    {
        /// <summary>惑星の上を歩いてみる</summary>
        Move = 0,
        /// <summary>建築オブジェクトを1つ設置する</summary>
        Build = 1,
        /// <summary>カジノ惑星へ降りる</summary>
        EnterCasino = 2,
        /// <summary>
        /// ショップで建築オブジェクトを買う。
        /// ⚠️ 新規セーブの初期所持は0個（コミット b21d988d）なので、
        ///    買う手順を挟まないと Build は達成しようがない。
        ///    表示順は Build の前だが、値は既存のビット位置を動かせないので末尾に足している。
        /// </summary>
        BuyBuildObject = 3,
        WelcomeStaff = 4,
        ReadStaffRecord = 5,
        EarnIncome = 6,
        WinCasino = 7,
        ReturnHome = 8,
        BuildAfterReturn = 9,
    }

    [Serializable]
    public class TutorialQuestEntry
    {
        [Tooltip("セーブのビット位置。重複させないこと")]
        public TutorialQuestId Id;

        [Tooltip("多言語の見出し。未設定なら FallbackLabel を使う")]
        public TextImport.TextDataSO Label;

        [Tooltip("翻訳が未設定のときに出す日本語")]
        public string FallbackLabel;

        [Tooltip("ヒント行に出す操作。実際のキーバインドから解決するのでリバインドに追従する。" +
                 "移動のように4方向を並べる場合は4つ入れる（ゲームパッドでは同じスティックに解決されるのでまとめられる）")]
        public List<BuiltInKeyBindingAction> HintActions = new List<BuiltInKeyBindingAction>();

        [Tooltip("バインドを持たない操作（UIボタンなど）に使う Kenney のグリフ名。例: mouse_left。" +
                 "HintActions が空か1つも解決できなかったときだけ使う")]
        public string HintGlyphName;
    }

    /// <summary>
    /// チュートリアルで提示する目標の一覧と、その表示順。
    /// </summary>
    [CreateAssetMenu(fileName = "TutorialQuestSet", menuName = "SpaceCasino/Tutorial Quest Set")]
    public class TutorialQuestSetSO : ScriptableObject
    {
        [Tooltip("リストの見出し。未設定ならコード内の既定語を使う")]
        [SerializeField] TextImport.TextDataSO m_HeaderLabel;

        [SerializeField] List<TutorialQuestEntry> m_Quests = new List<TutorialQuestEntry>();

        /// <summary>見出しの多言語テキスト（未設定なら null）。</summary>
        public TextImport.TextDataSO HeaderLabel => m_HeaderLabel;

        /// <summary>表示順に並んだ目標。</summary>
        public IReadOnlyList<TutorialQuestEntry> Quests => m_Quests;
    }
}
