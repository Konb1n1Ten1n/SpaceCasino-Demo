/// <summary>
/// スロット選択画面に出すための、1スロットぶんの概要。
///
/// ⚠️ これは「表示用の写し」であって権威ではない。作った瞬間のディスクの状態を写しただけなので、
///    実際に遊ぶときは必ず <see cref="SaveManager.LoadAsync"/> を通すこと。
/// </summary>
public sealed class SaveSlotInfo
{
    /// <summary>スロット番号（1〜<see cref="SaveSystemConfig.MAX_SAVE_SLOTS"/>）。</summary>
    public int SlotNumber;

    /// <summary>このスロットの状態。</summary>
    public SaveSlotState State;

    /// <summary>最終セーブ日時（Unix 秒・UTC）。空きスロットでは 0。</summary>
    public long SaveTimestamp;

    public string CharacterName;

    public int StarChip;

    /// <summary>これまでに到達した緑化段階の最大値。</summary>
    public int MaxReachedGrowthStage;

    /// <summary>累積プレイ時間（秒）。旧セーブは 0 のまま。</summary>
    public long PlayTimeSeconds;

    /// <summary>
    /// このスロットの気づきの段階（1〜4）。空き・読めないスロットでは 0。
    /// タイトル画面はこの値の<b>全スロット最大</b>で束を選ぶ。
    ///
    /// ⚠️ <see cref="MaxReachedGrowthStage"/> と同じ「表示用の写し」であって権威ではない。
    ///    進行の判定は必ず現在のスロットの SaveData を通すこと。
    /// </summary>
    public int StoryStageIndex;

    /// <summary>惑星シード（表示はしないが、同一セーブかの照合に使える）。</summary>
    public uint PlanetSeed;

    /// <summary>サムネイル画像（PNG）のパス。存在しないときは null。</summary>
    public string ThumbnailPath;

    /// <summary>このスロットを選んで遊び始められるか。</summary>
    public bool IsSelectable => State == SaveSlotState.Empty || State == SaveSlotState.Ready;

    /// <summary>削除ボタンを出す対象か（空きスロットには出さない）。</summary>
    public bool CanDelete => State != SaveSlotState.Empty;

    public static SaveSlotInfo CreateEmpty(int slotNumber)
    {
        return new SaveSlotInfo
        {
            SlotNumber = slotNumber,
            State = SaveSlotState.Empty,
        };
    }
}

/// <summary>スロットの状態。</summary>
public enum SaveSlotState
{
    /// <summary>ファイルもバックアップも無い。ここを選ぶと新規ゲームが始まる。</summary>
    Empty,

    /// <summary>読めるセーブがある。</summary>
    Ready,

    /// <summary>
    /// ファイルはあるが読めない（破損・一時的なロック・変換不能）。
    /// ⚠️ 選ばせてはいけない。ロードは通るが書き込みが止まった状態になり、
    ///    プレイヤーからは「遊べるのに保存されない」に見える。
    /// </summary>
    Unreadable,

    /// <summary>このビルドより新しいバージョンで作られている。選ばせてはいけない。</summary>
    TooNew,
}
