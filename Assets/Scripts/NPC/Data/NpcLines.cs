using TextImport;
using UnityEngine;

namespace SpaceCasino.NPC
{
    /// <summary>声のプールを持つ種族。キー文字列の RABBIT / SNAGON / ALIEN に対応する。</summary>
    public enum NpcLineSpecies
    {
        /// <summary>うさぎ星人（npcid_rabbit）。</summary>
        Rabbit = 0,

        /// <summary>スネーゴン（npcid_snagon）。</summary>
        Snagon = 1,

        /// <summary>卓の同席者に混じる別種族（pfb_mdl_aliens）。捕獲対象ではない。</summary>
        Alien = 2,
    }

    /// <summary>
    /// <see cref="NpcLineTableSO"/> への参照を1箇所に集める静的ファサード。
    /// <see cref="SpaceCasino.Story.StoryText"/> と同じ役割で、プール名の組み立てもここに集める。
    ///
    /// ⚠️ 静的フィールドを持つので Domain Reload OFF 対策が要る（下の RuntimeInitializeOnLoadMethod）。
    /// ⚠️ 段階は必ず <see cref="CurrentStage"/> から引くこと。捕獲累計を直読みして段階を決めない
    ///    （原稿 §9-6。銀河開拓記の検閲演出が踏んだのと同じ罠）。
    /// </summary>
    public static class NpcLines
    {
        /// <summary>スタッフルーム（採掘中の台詞）。段階ごとに 30 本。</summary>
        public const string MINE_PREFIX = "NPC_MINE_";

        /// <summary>卓のディーラー Pairuca。<b>PlayCard だけ</b>——チンチロに Pairuca はいない。</summary>
        public const string PAIRUCA_CARD_PREFIX = "NPC_TABLE_PAIRUCA_CARD_";

        /// <summary>卓の同席者。</summary>
        public const string SEAT_PREFIX = "NPC_TABLE_SEAT_";

        static NpcLineTableSO s_Table;

        /// <summary>索引を差す。UIcanvasCtrl の初期化から1回だけ呼ぶ。</summary>
        public static void SetTable(NpcLineTableSO table)
        {
            s_Table = table;
            if (s_Table != null) s_Table.ClearHistory();
        }

        public static bool IsReady => s_Table != null;

        /// <summary>索引そのもの。プール名を自分で組み立てる呼び出し側だけが触る。</summary>
        public static NpcLineTableSO Table => s_Table;

        /// <summary>
        /// いまの段階（1〜4）。権威は現在のスロットの <see cref="SaveData.StoryStageIndex"/>。
        /// セーブがまだ無い・ゲストのときは 1。
        /// </summary>
        public static int CurrentStage =>
            SaveManager.Instance != null ? SaveManager.Instance.StoryStageIndex : 1;

        // ================================================================== //
        // プール名
        // ================================================================== //

        static string SpeciesToken(NpcLineSpecies species) => species switch
        {
            NpcLineSpecies.Snagon => "SNAGON",
            NpcLineSpecies.Alien => "ALIEN",
            _ => "RABBIT",
        };

        /// <summary>npcid_rabbit / npcid_snagon から種族を引く。</summary>
        public static bool TryResolveSpecies(string npcId, out NpcLineSpecies species)
        {
            species = NpcLineSpecies.Rabbit;
            if (string.IsNullOrEmpty(npcId)) return false;

            if (npcId.IndexOf("rabbit", System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                species = NpcLineSpecies.Rabbit;
                return true;
            }

            if (npcId.IndexOf("snagon", System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                species = NpcLineSpecies.Snagon;
                return true;
            }

            return false;
        }

        /// <summary>スタッフルームのプール名。段階は 1〜4 全部ある。</summary>
        public static string MiningPoolId(NpcLineSpecies species, int stage) =>
            $"{MINE_PREFIX}{SpeciesToken(species)}_S{Mathf.Clamp(stage, 1, 4)}";

        /// <summary>
        /// PlayCard の Pairuca のプール名。
        /// <b>S4 は空文字を返す</b>——クリア後の Pairuca は黙る（A4／原稿 §9-3）。
        /// </summary>
        public static string PairucaCardPoolId(int stage)
        {
            int s = Mathf.Clamp(stage, 1, 4);
            return s >= 4 ? string.Empty : $"{PAIRUCA_CARD_PREFIX}S{s}";
        }

        /// <summary>
        /// 卓の同席者のプール名。S1・S2 は共通プール、<b>S3 は空文字</b>（沈黙＝吹き出しを出さない）、
        /// S4 は専用プール。
        /// </summary>
        public static string SeatPoolId(NpcLineSpecies species, int stage)
        {
            int s = Mathf.Clamp(stage, 1, 4);
            if (s == 3) return string.Empty;

            string suffix = s >= 4 ? "S4" : "S12";
            return $"{SEAT_PREFIX}{SpeciesToken(species)}_{suffix}";
        }

        // ================================================================== //
        // 抽選
        // ================================================================== //

        /// <summary>
        /// プールから1本引く。引けなければ false。
        /// ⚠️ false を空文字の表示に読み替えないこと（原稿 §9-3）。
        /// </summary>
        public static bool TryDraw(string poolId, LocalizationLanguage lang, out string text)
        {
            text = null;
            if (s_Table == null || string.IsNullOrEmpty(poolId)) return false;

            return s_Table.TryDrawText(poolId, lang, out text);
        }

        /// <summary>スタッフルームの台詞を1本引く（現在の段階）。</summary>
        public static bool TryDrawMining(NpcLineSpecies species, LocalizationLanguage lang, out string text) =>
            TryDraw(MiningPoolId(species, CurrentStage), lang, out text);

        /// <summary>PlayCard の Pairuca の口上を1本引く（現在の段階。S4 は常に false）。</summary>
        public static bool TryDrawPairucaCard(LocalizationLanguage lang, out string text) =>
            TryDraw(PairucaCardPoolId(CurrentStage), lang, out text);

        /// <summary>卓の同席者の地の声を1本引く（現在の段階。S3 は常に false）。</summary>
        public static bool TryDrawSeat(NpcLineSpecies species, LocalizationLanguage lang, out string text) =>
            TryDraw(SeatPoolId(species, CurrentStage), lang, out text);

#if UNITY_EDITOR
        /// <summary>Domain Reload を切っていると static が Play をまたいで残るため、毎回の再生で戻す。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetNpcLineTable() => SetTable(null);
#endif
    }
}
