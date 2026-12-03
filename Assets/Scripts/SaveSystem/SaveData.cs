using MessagePack;
using SpaceCasino.NPC;
using System.Collections.Generic;

/// <summary>
/// メインセーブデータ
/// </summary>
[MessagePackObject]
public class SaveData
{
    [Key(0)]
    public int Version { get; set; }

    [Key(1)]
    public long SaveTimestamp { get; set; }

    [Key(2)]
    public string CharacterName { get; set; }

    [Key(3)]
    public int StarChip { get; set; }

    [Key(4)]
    public MiningSettingsData Mining { get; set; }

    [Key(5)]
    public List<int> InventoryDataIndices { get; set; }

    [Key(6)]
    public List<PlacedObjectSaveData> PlacedObjects { get; set; }

    [Key(7)]
    public int InventorySize { get; set; }

    [Key(8)]
    public List<NpcRuntimeData> NpcRuntimeDataList { get; set; }

    [Key(9)]
    public ShopSaveData Shop { get; set; }

    [Key(10)]
    public GuestSessionData GuestSession { get; set; }

    /// <summary>
    /// ホーム惑星の地形生成シード。0 は「未確定」を意味し、
    /// SaveManager.LoadAsync が初回に非ゼロの値を割り当てる。
    /// このシードから地形が決定論的に再生成されるため、
    /// 値が変わると保存済みの建築物が地中や空中へずれる。絶対に上書きしないこと。
    /// </summary>
    [Key(11)]
    public uint PlanetSeed { get; set; }

    /// <summary>
    /// これまでに到達したホーム惑星の緑化段階の最大値。
    /// 建築物を撤去して建築ポイントが減っても緑化は後戻りさせないため、
    /// 実際に適用する段階は「建築ポイントから求めた段階」とこの値の大きい方になる。
    /// </summary>
    [Key(12)]
    public int MaxReachedGrowthStage { get; set; }

    /// <summary>
    /// 緑化段階の到達報酬を受け取り済みの段階番号。
    /// 段階が下がって上がり直したときに報酬を二重取得させないために使う。
    /// </summary>
    [Key(13)]
    public List<int> ClaimedGrowthRewardStages { get; set; }

    /// <summary>
    /// シーンに最初から置かれている建築物の緑化ポイント合計（＝「素の惑星」の値）。
    /// 新規セーブを作った時点で記録し、以後の段階判定では
    /// 「現在の合計 − この値」＝プレイヤーが自分で建てた分だけを見る。
    /// こうしておけば、シーンの初期配置を増減させてもしきい値を触らずに済む。
    /// </summary>
    [Key(14)]
    public int GreenPointBaseline { get; set; }

    /// <summary>
    /// 操作方法チュートリアルを表示する対象のセーブか。
    ///
    /// ⚠️ 既定値の false に意味がある。CBT で既に遊んでいる既存セーブにはこのキーが無く、
    ///    読み出すと false になるため、今さらチュートリアルが出ることはない。
    ///    true を立てるのは SaveManager の新規セーブ経路の 1 箇所だけ。
    ///    ここを true 始まりにすると全既存プレイヤーにチュートリアルが復活する。
    /// </summary>
    [Key(15)]
    public bool TutorialEnabled { get; set; }

    /// <summary>
    /// 達成済みチュートリアル目標のビットマスク。ビット位置は TutorialQuestId の値。
    /// </summary>
    [Key(16)]
    public int TutorialCompletedMask { get; set; }

    /// <summary>
    /// このセーブの累積プレイ時間（秒）。スロット選択画面の表示に使う。
    ///
    /// ⚠️ 既存セーブはこのキーを持たないので 0 から数え始める（過去分は復元できない）。
    ///    加算するのは「惑星に降り立ってから」だけで、タイトル周回中とマルチプレイの
    ///    ゲスト滞在中は数えない（SaveManager.SetPlaySessionActive を参照）。
    /// </summary>
    [Key(17)]
    public long PlayTimeSeconds { get; set; }

    /// <summary>
    /// いま空を漂っているスターチップの塊の額。0 は「漂流中の塊は無い」。
    ///
    /// ⚠️ 額は<b>出現した瞬間に決めてここへ書く</b>。拾った瞬間に抽選すると、
    ///    タイトルへ戻って入り直すだけで額を引き直せてしまう（額は 100〜2000 のランダム）。
    /// </summary>
    [Key(18)]
    public int DriftingStarChipAmount { get; set; }

    /// <summary>
    /// 次にスターチップの塊を出す時刻（UTC の Unix 秒）。0 は「未定・起動時に決める」。
    ///
    /// ⚠️ これを保存しないと、リロードのたびに待ち時間が最初から数え直しになる。
    ///    実時間で持っているので、遊んでいないあいだも時間は進む。
    /// </summary>
    [Key(19)]
    public long StarChipDriftNextSpawnUnix { get; set; }

    // ⚠️ [Key(20)] と [Key(21)] は Docs/NpcIndividualModel_Instruction.md（NPC 個体単位化）が
    //    Workers / NextWorkerUid として予約済み。物語側は 22 から使う。
    //    両方を同時に着手しないこと（同じファイルでキー番号が衝突する）。

    /// <summary>
    /// いま到達している気づきの段階（1〜4）。
    ///
    /// ⚠️ <b>読み出し側で必ず 1〜4 にクランプすること</b>
    ///    （SaveManager.StoryStageIndex と StoryProgress.LoadFromSave の両方）。
    ///    0 のまま StoryBundle へキャストすると、どの行も入っていない束を引いて無音になる。
    ///
    ///    2026-08-19 実測（Editor で20要素の配列を流し込んで確認）: このキーを持たない
    ///    v6 セーブを読むと、MessagePack は引数なしコンストラクタで実体を作ってから
    ///    <b>配列に入っているインデックスだけ</b>を上書きするため、ここは 0 ではなく
    ///    コンストラクタの初期値 <b>1</b> のまま残る。つまりクランプは現状の挙動では
    ///    素通りするが、フォーマッタの生成方式が変わった場合と手で壊されたセーブに対する
    ///    防壁として残してある。<b>「0 が来るから要る」という理由づけは誤りだった。</b>
    /// ⚠️ 段階を下げてはいけない。下げると回収済みの行が未消化に戻り、伏線が二度出る。
    /// </summary>
    [Key(22)]
    public int StoryStageIndex { get; set; }

    /// <summary>
    /// すでに画面に出した行のキー。改行区切りで、並びは「出した順」。
    ///
    /// ⚠️ List&lt;string&gt; ではなく1本の文字列で持つこと。GameConfig.ReadNewsIds と
    ///    SettingsData.KeyBindingOverridesJson と同じ理由で、新しいジェネリック型を
    ///    持ち込むと IL2CPP ビルドでフォーマッタが要る。
    /// ⚠️ 上限を置かない。原稿は81本で固定であり、際限なく増えることがない
    ///    （ReadNewsIds は記事が増え続けるので上限が要った。こちらは要らない）。
    /// ⚠️ 末尾が「最後に出した行」である。PairAfterKey の強制枠がここから復元される。
    /// </summary>
    [Key(23)]
    public string StoryShownKeys { get; set; }

    /// <summary>
    /// 受け取り済みの配布イベントID（<see cref="GiftCatalogSO"/> の GiftId）。
    ///
    /// ⚠️ キーを持たない既存セーブは空リストとして読まれる。つまり「まだ何も受け取っていない」
    ///    扱いになり、既存プレイヤーにも配布物が届く。これが意図した挙動である。
    /// ⚠️ 型は List&lt;int&gt; にすること。ClaimedGrowthRewardStages と同じ型なので
    ///    IL2CPP のフォーマッタが既に生成されている（List&lt;string&gt; を持ち込まない理由は
    ///    StoryShownKeys のコメントを読むこと）。
    /// </summary>
    [Key(24)]
    public List<int> ClaimedGiftIds { get; set; }

    /// <summary>
    /// ドローンステーション（家）の屋内に置かれている建築物。
    ///
    /// ⚠️ <see cref="PlacedObjects"/> とは必ず分けること。屋外の配置物は SaveManager が
    ///    ホーム惑星の PlanetCtrl から集めており、緑化ポイントの集計対象でもある。
    ///    屋内の物を同じリストに混ぜると、ホーム惑星の復元時に屋内の家具が屋外へ湧き、
    ///    緑化段階も屋内の家具で上がってしまう。
    /// </summary>
    [Key(25)]
    public List<PlacedObjectSaveData> IndoorPlacedObjects { get; set; }

    /// <summary>
    /// 家のミニゲームのハイスコア。<b>2 個で 1 組</b>の平坦な並び（ゲームID, 最高点, ゲームID, 最高点, …）。
    ///
    /// ⚠️ 専用のクラスを作って List&lt;T&gt; にしないこと。IL2CPP のフォーマッタが未生成の型を
    ///    持ち込むことになる（理由は <see cref="ClaimedGiftIds"/> と StoryShownKeys のコメント）。
    ///    List&lt;int&gt; なら既に生成されている。
    /// ⚠️ 奇数個で終わっている壊れた並びは、読む側で切り捨てること。
    /// </summary>
    [Key(26)]
    public List<int> MiniGameBestScores { get; set; }

    /// <summary>
    /// 受け取り済みのミニゲームのトロフィーID（<see cref="HouseMiniGameTrophySO"/> の TrophyId）。
    ///
    /// ⚠️ キーを持たない既存セーブは空リストとして読まれる。つまり「まだ何も取っていない」
    ///    扱いになり、既存プレイヤーも改めて狙える。これが意図した挙動である。
    /// ⚠️ 配布（<see cref="ClaimedGiftIds"/>）と同じく、受け取ったあとで捨てたトロフィーは
    ///    二度と手に入らない。配布の前例に合わせた挙動である。
    /// </summary>
    [Key(27)]
    public List<int> ClaimedMiniGameTrophyIds { get; set; }

    /// <summary>初回案内の支援・中断・未精算の取引。既存の番号と予約枠は動かさない。</summary>
    [Key(28)]
    public SpaceCasino.UI.TutorialProgressData TutorialProgress { get; set; }

    /// <summary>
    /// すでに表示したNPC会話の開始ID。改行区切りで、並びは表示順。
    /// 通常の物語進行用 <see cref="StoryShownKeys"/> とは混ぜない。
    /// </summary>
    [Key(29)]
    public string NpcDialogueShownStartIds { get; set; }

    /// <summary>ホーム惑星の整地結果。旧セーブの未設定は無編集を表す。</summary>
    [Key(30)]
    public byte[] HomePlanetTerrainEdits { get; set; }

    /// <summary>うさぎ星人の故郷の頼み事。園芸屋・灯り工房・配達道具店の順で0〜3。</summary>
    [Key(31)]
    public List<int> RabbitHomeworldQuestStates { get; set; }

    /// <summary>旅希望の住民の出現枠0が再出現できるUTCのUnix秒。</summary>
    [Key(32)]
    public long RabbitHomeworldTraveler0RespawnUnix { get; set; }

    /// <summary>旅希望の住民の出現枠1が再出現できるUTCのUnix秒。</summary>
    [Key(33)]
    public long RabbitHomeworldTraveler1RespawnUnix { get; set; }

    /// <summary>住宅の個人報酬。ホストや訪問先によらず取得済みIDを保つ。</summary>
    [Key(34)]
    public List<string> RabbitHouseClaimedRewards { get; set; }

    /// <summary>読んだ住宅の日記ID。</summary>
    [Key(35)]
    public List<int> RabbitHouseReadDiaries { get; set; }

    /// <summary>発見した住宅の秘密ID。</summary>
    [Key(36)]
    public List<int> RabbitHouseRevealedSecrets { get; set; }

    [Key(37)]
    public List<int> SnagonHomeworldQuestStates { get; set; }

    [Key(38)]
    public long[] SnagonHomeworldTravelerRespawnUnix { get; set; }

    [Key(39)]
    public double? LastStoryCapturePlayTime { get; set; }

    [Key(40)]
    public int? EndingBroadcastLinesShown { get; set; }

    [Key(41)]
    public double? StoryStage3CompletedPlayTime { get; set; }

    public SaveData()
    {
        Version = SaveSystemConfig.SAVE_VERSION;
        SaveTimestamp = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        CharacterName = "New Chara";
        StarChip = 0;
        Mining = new MiningSettingsData();
        InventoryDataIndices = new List<int>();
        PlacedObjects = new List<PlacedObjectSaveData>();
        InventorySize = 0;
        NpcRuntimeDataList = new List<NpcRuntimeData>();
        Shop = new ShopSaveData();
        GuestSession = new GuestSessionData();
        PlanetSeed = 0u;
        MaxReachedGrowthStage = 0;
        ClaimedGrowthRewardStages = new List<int>();
        GreenPointBaseline = 0;
        // ⚠️ false のまま置くこと。上のコメント参照（既存セーブと同じ値でなければ判別できなくなる）
        TutorialEnabled = false;
        TutorialCompletedMask = 0;
        PlayTimeSeconds = 0L;
        DriftingStarChipAmount = 0;
        StarChipDriftNextSpawnUnix = 0L;
        // ⚠️ 新規セーブは段階1から。既存セーブ（CBT からの継続）も 0 → クランプで 1 になる。
        //    新規と継続を区別しない、が決定である（繰り上げると回収行が永久に出なくなる）
        StoryStageIndex = 1;
        StoryShownKeys = string.Empty;
        ClaimedGiftIds = new List<int>();
        IndoorPlacedObjects = new List<PlacedObjectSaveData>();
        MiniGameBestScores = new List<int>();
        ClaimedMiniGameTrophyIds = new List<int>();
        NpcDialogueShownStartIds = string.Empty;
        RabbitHomeworldQuestStates = new List<int> { 0, 0, 0 };
    }
}

/// <summary>
/// 採掘グローバル設定データ（速度アップ・自動採掘などプレイヤー購入済みアップグレード）
/// </summary>
[MessagePackObject]
public class MiningSettingsData
{
    /// <summary>
    /// 旧「自動採掘」を購入済みかどうか。購入制を廃止したので遊びには一切効かず、
    /// 返金対象を見分けるためだけに残してある。**保存時に上書きしないこと**
    /// （上書きすると全セーブが true になり、返金済みフラグが無い環境で二重返金になる）。
    /// </summary>
    [Key(0)]
    public bool Automatic { get; set; }

    [Key(1)]
    public int SpeedLevel { get; set; }

    /// <summary>
    /// 自動採掘の購入制廃止に伴う返金を済ませたか。二重返金を止めるのはこの旗である。
    /// 返金した場合だけでなく「返金対象ではなかった」と判定した場合も true を立てるが、
    /// 即時保存を伴うのは実際に返金した場合だけで、対象外だった側は次の保存に相乗りする。
    /// 保存されないまま終了しても、<see cref="Automatic"/> は保存時に書き戻されないので
    /// 次の起動でも同じ「対象外」という結論になり、返金が湧くことはない。
    /// </summary>
    [Key(2)]
    public bool AutoMiningRefunded { get; set; }

    public MiningSettingsData()
    {
        Automatic = false;
        SpeedLevel = 0;
        // ⚠️ false のまま置くこと。既存セーブは Key(2) を持たず false として読まれるので、
        //    ここを true にすると新規セーブと既存セーブが区別できなくなる。
        AutoMiningRefunded = false;
    }
}
