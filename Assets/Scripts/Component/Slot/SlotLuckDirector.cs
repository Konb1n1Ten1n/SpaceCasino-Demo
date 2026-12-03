using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// スロット台の「当たりはずれ」1段ぶんの設定。
/// ⚠️ 変えるのは揃いやすさだけで、配当倍率（<see cref="ReelIconData.Multiplier"/>）には手を触れない。
/// </summary>
[System.Serializable]
public class SlotLuckTier
{
    [Tooltip("段の名前。ログ用でプレイヤーには一切出さない")]
    public string Name = "普通";

    [Tooltip("この段に割り当てる台数の比率。全台に対する相対値（0 なら割り当てない）")]
    [Min(0)] public int Weight = 1;

    [Tooltip("1スピンごとに『中央の横1本を必ず揃える』確率")]
    [Range(0f, 1f)] public float WinAssistChance;

    [Tooltip("素の乱数で揃ってしまった回を『揃わない出目』へ差し替える確率")]
    [Range(0f, 1f)] public float WinBlockChance;
}

/// <summary>
/// スロット台の「席順」を一定時間ごとに並べ替える割り当て役。
///
/// - 返すのは並べ替え後の <b>席番号</b> だけ。席番号を段（甘い／普通／辛い）へ写すのは各台の仕事。
///   ⚠️ ここで段テーブルを受け取って写像まで行うと、最初に問い合わせた台のテーブルが
///      全台に効いてしまう（台ごとに設定を変えたときに黙って壊れる）。
/// - 並べ替えは期間番号から決定的に作るので、誰が先に聞いても同じ席順になる。
/// - セーブには残さない。ゲームを起動し直せば別の台が甘くなる。
/// </summary>
public static class SlotLuckDirector
{
    /// <summary>周期の下限（分）。0 を渡されて毎フレーム割り直すのを防ぐ。</summary>
    const float MinPeriodMinutes = 0.5f;

    // 登録順に固定される台の並び。
    // ⚠️ 破棄された台を詰めてはいけない。各台は発番された添字を持ち回っているので、
    //    途中を詰めると生きている台が別の台の席を読むようになる。
    //    詰めてよいのは「生きている台が1つも無い＝シーンを読み直した直後」だけ。
    //
    // 破棄済みの台の穴を残すと、その席に配られた段は誰にも当たらない（例: 6台中1台だけ壊れると
    // 甘い台がその期間だけ消えることがある）。詰める案と較べたときの判断基準は
    // 「プレイヤーが遊んでいる最中に、いま回している台の調子が変わってしまうのはどちらか」。
    // 詰める案はまさにそれが起きる（後ろの台の席が全部ずれる）。穴を残す案の害は
    // 「その期間だけ当たり台が居ないかもしれない」で、プレイヤーには見えない。だから穴を残す。
    static readonly List<SlotCtrl> s_Machines = new List<SlotCtrl>();

    // 現在の期間の席順（値 = 席番号）
    static readonly List<int> s_Seats = new List<int>();
    static long s_SeatsPeriodIndex = long.MinValue;
    static int s_SeatsMachineCount = -1;

    // 起動ごとに変える種。これが無いと「同じ経過時間なら毎回同じ台が甘い」になる
    static int s_SessionSalt;

    /// <summary>
    /// ドメインリロード無効設定だと static がプレイ跨ぎで残るため、起動時に必ず作り直す。
    /// </summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetOnBoot()
    {
        s_Machines.Clear();
        s_Seats.Clear();
        s_SeatsPeriodIndex = long.MinValue;
        s_SeatsMachineCount = -1;
        s_SessionSalt = System.Environment.TickCount;
    }

    /// <summary>
    /// 台を登録して、席の発番に使う添字を返す。同じ台を何度呼んでも同じ添字を返す。
    /// </summary>
    public static int Register(SlotCtrl machine)
    {
        if (machine == null) return -1;

        int index = s_Machines.IndexOf(machine);
        if (index >= 0) return index;

        // 生きている台が1つも無いなら、前のシーンの残骸しか入っていない。ここでだけ並びを捨てる
        bool anyAlive = false;
        for (int i = 0; i < s_Machines.Count; i++)
        {
            if (s_Machines[i] != null) { anyAlive = true; break; }
        }

        if (!anyAlive)
            s_Machines.Clear();

        s_Machines.Add(machine);
        return s_Machines.Count - 1;
    }

    /// <summary>
    /// いまの期間における、その台の席番号を返す。
    /// ⚠️ 台数が増えると席順は作り直される（期間の途中でも入れ替わる）。
    ///    実運用では全台が Awake で登録を済ませてから最初のスピンが来るので、
    ///    遊んでいる最中に台数が変わることはない。
    /// </summary>
    public static bool TryGetSeat(int machineIndex, float periodMinutes, out int seat, out int machineCount)
    {
        seat = 0;
        machineCount = Mathf.Max(s_Machines.Count, machineIndex + 1);

        if (machineIndex < 0) return false;

        EnsureSeats(GetPeriodIndex(periodMinutes), machineCount);

        if (machineIndex >= s_Seats.Count) return false;

        seat = s_Seats[machineIndex];
        return true;
    }

    /// <summary>
    /// 起動からの経過時間を周期で割った通し番号。これが変わった時が入れ替えのタイミング。
    /// ⚠️ 実時計（DateTime）を使わないこと。NTP 補正や休止復帰で時刻が飛ぶと、
    ///    周期を待たずに入れ替わったり、過去の割り当てへ戻ったりする。
    /// </summary>
    static long GetPeriodIndex(float periodMinutes)
    {
        double periodSeconds = Mathf.Max(MinPeriodMinutes, periodMinutes) * 60.0;
        return (long)(Time.realtimeSinceStartupAsDouble / periodSeconds);
    }

    static void EnsureSeats(long periodIndex, int machineCount)
    {
        if (periodIndex == s_SeatsPeriodIndex &&
            machineCount == s_SeatsMachineCount &&
            s_Seats.Count == machineCount)
            return;

        s_Seats.Clear();
        for (int i = 0; i < machineCount; i++)
            s_Seats.Add(i);

        // 期間番号を種にして並べ替える。同じ期間なら何度呼んでも同じ席順になる
        var random = new System.Random(unchecked((int)(periodIndex * 486187739) ^ s_SessionSalt ^ (machineCount * 31)));
        for (int i = s_Seats.Count - 1; i > 0; i--)
        {
            int swapIndex = random.Next(i + 1);
            (s_Seats[i], s_Seats[swapIndex]) = (s_Seats[swapIndex], s_Seats[i]);
        }

        s_SeatsPeriodIndex = periodIndex;
        s_SeatsMachineCount = machineCount;
    }
}
