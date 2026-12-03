// デバッグカード指定 EditorWindow
// メニュー: Tools > Debug Card Deal
// ゲームプレイ中のみ有効。各ゲームモードで次の配布カードを指定できます。

#if UNITY_EDITOR

using UnityEditor;
using UnityEngine;

public class CasinoDebugCardDealWindow : EditorWindow
{
    private Vector2 m_PokerScrollPos;
    private int m_PokerSlotCount = 4;
    private int m_TabIndex = 0;
    private readonly string[] m_TabLabels = { "ポーカー", "バカラ", "ブラックジャック" };

    [MenuItem("Tools/Debug Card Deal (Casino)")]
    public static void Open()
    {
        var window = GetWindow<CasinoDebugCardDealWindow>("Debug Card Deal");
        window.minSize = new Vector2(360, 480);
        window.Show();
    }

    private void OnGUI()
    {
        EditorGUILayout.Space(4);

        if (!Application.isPlaying)
        {
            EditorGUILayout.HelpBox("ゲームプレイ中のみ有効です。再生してから設定してください。", MessageType.Warning);
            EditorGUILayout.Space(4);
        }

        m_TabIndex = GUILayout.Toolbar(m_TabIndex, m_TabLabels);
        EditorGUILayout.Space(4);

        switch (m_TabIndex)
        {
            case 0: DrawPokerTab(); break;
            case 1: DrawBaccaratTab(); break;
            case 2: DrawBlackjackTab(); break;
        }

        EditorGUILayout.Space(8);

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("全設定をクリア", GUILayout.Height(28)))
            {
                CasinoDebugDealSettings.Clear();
            }
        }

        EditorGUILayout.Space(4);
        EditorGUILayout.HelpBox("各設定は次のプレイ開始時に1回だけ消費されます。", MessageType.Info);
    }

    private void DrawPokerTab()
    {
        EditorGUILayout.LabelField("ポーカー手札指定", EditorStyles.boldLabel);
        EditorGUILayout.Space(2);

        m_PokerSlotCount = EditorGUILayout.IntSlider("スロット数", m_PokerSlotCount, 1, 8);

        while (CasinoDebugDealSettings.PokerHands.Count < m_PokerSlotCount)
            CasinoDebugDealSettings.PokerHands.Add(new CasinoDebugPokerHandEntry());

        EditorGUILayout.Space(4);
        m_PokerScrollPos = EditorGUILayout.BeginScrollView(m_PokerScrollPos);

        for (int i = 0; i < m_PokerSlotCount; i++)
        {
            var entry = CasinoDebugDealSettings.PokerHands[i];
            bool isLocal = (i == 0);
            string label = isLocal ? $"スロット {i} (ローカルプレイヤー)" : $"スロット {i} (NPC)";

            entry.enabled = EditorGUILayout.ToggleLeft(label, entry.enabled, EditorStyles.boldLabel);

            if (entry.enabled)
            {
                EditorGUI.indentLevel++;
                DrawCardEntry("カード 1", entry.card1);
                DrawCardEntry("カード 2", entry.card2);
                EditorGUI.indentLevel--;
            }

            EditorGUILayout.Space(2);
        }

        EditorGUILayout.EndScrollView();
    }

    private void DrawBaccaratTab()
    {
        EditorGUILayout.LabelField("バカラ カード指定", EditorStyles.boldLabel);
        EditorGUILayout.Space(4);

        EditorGUILayout.LabelField("初期配布（交互）", EditorStyles.miniBoldLabel);
        DrawCardEntry("Player 1枚目", CasinoDebugDealSettings.BaccaratPlayer1);
        DrawCardEntry("Banker 1枚目", CasinoDebugDealSettings.BaccaratBanker1);
        DrawCardEntry("Player 2枚目", CasinoDebugDealSettings.BaccaratPlayer2);
        DrawCardEntry("Banker 2枚目", CasinoDebugDealSettings.BaccaratBanker2);

        EditorGUILayout.Space(4);
        EditorGUILayout.LabelField("3枚目（ルールで引く場合のみ適用）", EditorStyles.miniBoldLabel);
        DrawCardEntry("Player 3枚目", CasinoDebugDealSettings.BaccaratPlayer3rd);
        DrawCardEntry("Banker 3枚目", CasinoDebugDealSettings.BaccaratBanker3rd);
    }

    private void DrawBlackjackTab()
    {
        EditorGUILayout.LabelField("ブラックジャック カード指定", EditorStyles.boldLabel);

        EditorGUILayout.Space(4);
        EditorGUILayout.LabelField("初期配布（Player1 → Dealer1 → Player2 → Dealer2 の順）", EditorStyles.miniBoldLabel);
        DrawCardEntry("Player 1枚目", CasinoDebugDealSettings.BlackjackInitPlayer1);
        DrawCardEntry("Dealer 1枚目", CasinoDebugDealSettings.BlackjackInitDealer1);
        DrawCardEntry("Player 2枚目", CasinoDebugDealSettings.BlackjackInitPlayer2);
        DrawCardEntry("Dealer 2枚目", CasinoDebugDealSettings.BlackjackInitDealer2);

        EditorGUILayout.Space(8);
        EditorGUILayout.LabelField("ヒット（次の1回分のみ）", EditorStyles.miniBoldLabel);
        DrawCardEntry("次のヒット", CasinoDebugDealSettings.BlackjackNextHit);
    }

    private static void DrawCardEntry(string label, CasinoDebugCardEntry entry)
    {
        using (new EditorGUILayout.HorizontalScope())
        {
            entry.enabled = EditorGUILayout.ToggleLeft(label, entry.enabled, GUILayout.Width(160));
            using (new EditorGUI.DisabledScope(!entry.enabled))
            {
                entry.suit = (CasinoDebugSuit)EditorGUILayout.EnumPopup(entry.suit, GUILayout.Width(80));
                entry.rank = (CasinoDebugRank)EditorGUILayout.EnumPopup(entry.rank, GUILayout.Width(80));
            }
        }
    }
}

#endif