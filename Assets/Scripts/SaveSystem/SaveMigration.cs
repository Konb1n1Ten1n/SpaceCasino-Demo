using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// セーブデータを1バージョンぶんだけ新しくする変換。
///
/// 【書き方の決まり】
/// ・<see cref="FromVersion"/> のデータを受け取り、<c>FromVersion + 1</c> の形へ書き換える。
/// ・<see cref="SaveData.Version"/> は触らないこと。番号を進めるのは <see cref="SaveMigrator"/> 側の仕事で、
///   ここで進めると二重に上がって次の変換が飛ばされる。
/// ・シーンや ScriptableObject を参照しないこと。この変換はシーンが読み込まれる前に走る。
/// ・欠けたフィールドを既定値で埋めるだけなら変換は要らない（MessagePack が既定値で読む）。
///   変換が要るのは「旧フィールドの値を見て新フィールドを決める」ときだけである。
/// </summary>
public interface ISaveMigration
{
    /// <summary>この変換が受け取るセーブバージョン。</summary>
    int FromVersion { get; }

    /// <summary>データを <c>FromVersion + 1</c> の形へ書き換える。</summary>
    void Apply(SaveData data);
}

/// <summary>スロット読み込みの結果。</summary>
public enum SaveLoadStatus
{
    /// <summary>既存セーブを読み込んだ（必要なら変換済み）。</summary>
    Loaded,

    /// <summary>スロットのファイルが無い。新規セーブとして始める。</summary>
    NewSave,

    /// <summary>
    /// 読めたが、対応バージョンより古いので意図して捨てた。新規セーブとして始める。
    /// ⚠️ 「捨ててよいと確信できる」ときだけこれを使うこと。
    ///    新規扱い＝その場で上書き保存が走るので、判断を誤ると進行が消える。
    /// </summary>
    Discarded,

    /// <summary>
    /// 読めなかった（復号・展開に失敗した／変換が繋がっていない）。原因が一時的なもの
    /// （ウイルス対策ソフトやクラウド同期によるロック等）である可能性を否定できない。
    /// ⚠️ スロットへの書き込みを止めること。新規セーブとして上書きすると、
    ///    次の起動で読めたはずのデータを自分で消すことになる。
    /// </summary>
    Unreadable,

    /// <summary>
    /// このビルドより新しいバージョンで作られていて読めない。
    /// ⚠️ この場合もスロットへの書き込みを止めること。読めないまま上書きすると、
    ///    新しいビルドへ戻したときにプレイヤーの進行が失われる。
    /// </summary>
    TooNew,
}

/// <summary>スロット読み込みの結果と、その中身。</summary>
public sealed class SaveLoadResult
{
    /// <summary>
    /// 読み込んだデータ。<see cref="SaveLoadStatus.TooNew"/> と
    /// <see cref="SaveLoadStatus.Unreadable"/> のときだけ null。
    /// </summary>
    public SaveData Data;

    public SaveLoadStatus Status;

    /// <summary>変換が走ってデータを書き換えたか。true なら早めに保存し直すこと。</summary>
    public bool WasMigrated;

    /// <summary>
    /// 新規セーブとして扱うべきか（初期チップ・初期インベントリ・初期配置スキャンの対象）。
    ///
    /// ⚠️ <see cref="SaveLoadStatus.Unreadable"/> をここに含めてはいけない。
    ///    新規扱いにすると、その場の上書き保存で「読めなかっただけの正常なセーブ」を
    ///    バックアップ世代ごと潰してしまう。読めないものは書かせないのが正しい。
    /// </summary>
    public bool IsNewSave => Status == SaveLoadStatus.NewSave || Status == SaveLoadStatus.Discarded;

    /// <summary>ロードを失敗させ、このスロットへの書き込みを止めるべきか。</summary>
    public bool ShouldBlockWrites => Status == SaveLoadStatus.TooNew || Status == SaveLoadStatus.Unreadable;
}

/// <summary>
/// 古いセーブデータを現行バージョンへ引き上げる。
///
/// <see cref="Migrations"/> に v{N} → v{N+1} の変換を並べておくと、
/// 何世代前のセーブでも1段ずつ順に適用して現行まで登ってくる。
/// </summary>
public static class SaveMigrator
{
    /// <summary>
    /// バージョンごとの変換。
    ///
    /// ⚠️ <see cref="SaveSystemConfig.MINIMUM_COMPATIBLE_SAVE_VERSION"/> から
    ///    <see cref="SaveSystemConfig.SAVE_VERSION"/> - 1 までを、1つも欠けずに並べること。
    ///    欠けていると該当バージョンのセーブが変換できず破棄される。
    ///    並びの検査は <see cref="Validate"/> が起動時に行う。
    ///
    /// 現在は空（v6 が現行かつ最古の対応バージョンで、変換すべき間隔が存在しない）。
    /// SAVE_VERSION を 7 に上げるときは、ここへ FromVersion = 6 の変換を足す。
    /// </summary>
    private static readonly ISaveMigration[] Migrations =
    {
    };

    /// <summary>
    /// データを現行バージョンまで引き上げる。
    /// 途中の変換が欠けている場合は、そこで止めて false のまま返す
    /// （呼び出し側は <see cref="SaveData.Version"/> が現行に届いたかで成否を判定すること）。
    /// </summary>
    /// <returns>1つでも変換を適用したら true</returns>
    public static bool Migrate(SaveData data)
    {
        if (data == null) return false;

        bool applied = false;

        while (data.Version < SaveSystemConfig.SAVE_VERSION)
        {
            ISaveMigration step = FindStep(data.Version);
            if (step == null)
            {
                Debug.LogError(
                    $"[SaveMigrator] v{data.Version} → v{data.Version + 1} の変換が定義されていません。" +
                    "変換を中止します");
                return applied;
            }

            step.Apply(data);

            // 番号を進めるのはここだけ。ISaveMigration.Apply 側では触らない決まりになっている。
            data.Version++;
            applied = true;

            Debug.Log($"[SaveMigrator] セーブを v{data.Version - 1} から v{data.Version} へ変換しました");
        }

        return applied;
    }

    private static ISaveMigration FindStep(int fromVersion)
    {
        foreach (ISaveMigration migration in Migrations)
        {
            if (migration != null && migration.FromVersion == fromVersion)
                return migration;
        }
        return null;
    }

    /// <summary>
    /// 変換の並びが MINIMUM_COMPATIBLE_SAVE_VERSION から SAVE_VERSION まで隙間なく繋がっているか検査する。
    /// 起動時に1回呼ぶこと。ここで落としておかないと、実際に古いセーブを持っている
    /// プレイヤーの環境でだけ「セーブが消える」形で露見する。
    /// </summary>
    public static bool Validate(out string error)
    {
        if (SaveSystemConfig.MINIMUM_COMPATIBLE_SAVE_VERSION > SaveSystemConfig.SAVE_VERSION)
        {
            // 逆転していると、現行バージョンで保存したセーブすら「古すぎる」と判定されて
            // 全部破棄される。数字の打ち間違い1つで全プレイヤーの進行が消えるので必ず検査する。
            error = $"MINIMUM_COMPATIBLE_SAVE_VERSION ({SaveSystemConfig.MINIMUM_COMPATIBLE_SAVE_VERSION}) が " +
                    $"SAVE_VERSION ({SaveSystemConfig.SAVE_VERSION}) を超えています";
            return false;
        }

        var seen = new HashSet<int>();

        foreach (ISaveMigration migration in Migrations)
        {
            if (migration == null)
            {
                error = "Migrations に null が含まれています";
                return false;
            }

            if (!seen.Add(migration.FromVersion))
            {
                error = $"FromVersion = {migration.FromVersion} の変換が重複しています";
                return false;
            }

            if (migration.FromVersion >= SaveSystemConfig.SAVE_VERSION)
            {
                error = $"FromVersion = {migration.FromVersion} は現行の SAVE_VERSION " +
                        $"({SaveSystemConfig.SAVE_VERSION}) 以上です";
                return false;
            }
        }

        for (int v = SaveSystemConfig.MINIMUM_COMPATIBLE_SAVE_VERSION; v < SaveSystemConfig.SAVE_VERSION; v++)
        {
            if (!seen.Contains(v))
            {
                error = $"v{v} → v{v + 1} の変換がありません";
                return false;
            }
        }

        error = null;
        return true;
    }
}
