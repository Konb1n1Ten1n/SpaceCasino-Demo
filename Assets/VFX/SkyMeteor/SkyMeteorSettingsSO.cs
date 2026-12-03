using System;
using UnityEngine;

/// <summary>
/// 流星の描画に使う VFX Graph の種別。
/// <see cref="SkyMeteorDirector"/> が種別ごとの <c>VisualEffect</c> を保持しており、
/// プリセットが指した種別へイベントを送る。
/// ⚠️ 3 本とも Event 名（<c>OnShootingStar</c>）と露出プロパティ名を同じに揃えてあるので、
///    ディレクター側は「どの VisualEffect に送るか」だけを切り替えればよい。
/// </summary>
public enum MeteorVfxKind
{
    /// <summary>標準の流れ星。<c>Assets/VFX/SkyShootingStar.vfx</c>。</summary>
    Standard = 0,

    /// <summary>終端で破裂する火球。<c>Assets/VFX/SkyFireball.vfx</c>。</summary>
    Fireball = 1,

    /// <summary>終端で 3 本に分裂する流星。<c>Assets/VFX/SkyFragmentMeteor.vfx</c>。</summary>
    Fragment = 2,
}

/// <summary>
/// プリセット抽選の用途。放出の階層ごとに選べる種類が違う。
/// </summary>
public enum MeteorPickMode
{
    /// <summary>単発の流れ星。全プリセットが対象。</summary>
    Single = 0,

    /// <summary>群れ。まとめ出しを許したプリセットだけが対象。</summary>
    Cluster = 1,

    /// <summary>
    /// 流星群バースト。まとめ出しを許し、かつ <see cref="MeteorVfxKind.Standard"/> のものだけが対象。
    /// ⚠️ バーストは専用の <c>SkyMeteorShower.vfx</c> 固定で、火球の破裂も分裂も再現できない。
    ///    そこを絞らないと「分裂プリセットなのに分裂しない流星が 30〜60 本」という
    ///    宣言と描画の食い違いが起きる。
    /// </summary>
    Shower = 2,
}

/// <summary>
/// 流星 1 種類ぶんの見た目と挙動をまとめたプリセット。
/// 放出のたびに <see cref="SkyMeteorSettingsSO.PickPreset"/> が重み付きで 1 件選び、
/// その値を VFX Graph の露出プロパティへ流し込む。
///
/// ⚠️ 明るさは <see cref="Color"/> で付ける（HDR）。不透明度をプリセットごとに持たせていないのは、
///    VFX 側の <c>MeteorAlpha</c> が Update 側にあり、放出のたびに<b>飛行中の粒まで</b>
///    塗り替わってしまうため。出力が Additive（<c>Blend SrcAlpha One</c>）なので
///    RGB を上げることと α を上げることは同じ効果になり、色で代用できる。
///
/// ⚠️ 火の粉の量（<c>SparkRate</c>）も同じ理由でここには置けない。あちらは Update 側の
///    <c>Trigger Event Over Distance</c> の Rate なので、標準種別の 5 プリセットが
///    1 本の VisualEffect を共有している以上、放出のたびに<b>飛行中の流星の火の粉密度まで</b>
///    書き換わる。そのため火の粉の量は種別ごとに <c>.vfx</c> 側へ焼いてある
///    （標準 1.0 / 火球 3.0 / 分裂 0.8 / 流星群 0.6）。
/// </summary>
[Serializable]
public class MeteorPreset
{
    [Tooltip("インスペクタ上の識別名。処理には使わない。")]
    public string Name = "流れ星";

    [Tooltip("抽選の重み。全プリセットの重みの合計に対する比率で選ばれる。0 で抽選から外れる。")]
    [Min(0f)] public float Weight = 10f;

    [Tooltip("描画に使う VFX Graph の種別。")]
    public MeteorVfxKind Vfx = MeteorVfxKind.Standard;

    [Tooltip("まとめて出してよい種類か。false にすると流星群バーストと群れの抽選から外れ、単発でしか出なくなる。"
             + "火球のような大粒を 30〜60 本まとめて出すと絵が破綻するので外しておく。"
             + "なお流星群バーストは専用 VFX 固定なので、これが true でも Vfx が Standard 以外なら選ばれない。")]
    public bool AllowMultiple = true;

    [Tooltip("粒子の色。HDR なので 1 を超える値で明るくできる（出力が Additive なので明るさ＝この値）。")]
    [ColorUsage(false, true)] public Color Color = UnityEngine.Color.white;

    [Header("速度（ワールド単位/秒）")]
    [Min(0f)] public float MinSpeed = 90f;
    [Min(0f)] public float MaxSpeed = 180f;

    [Header("寿命（秒）")]
    [Min(0.01f)] public float MinLifetime = 0.8f;
    [Min(0.01f)] public float MaxLifetime = 2f;

    [Header("サイズ倍率")]
    [Min(0f)] public float MinSize = 3f;
    [Min(0f)] public float MaxSize = 6f;

    [Header("筋の見た目")]
    [Tooltip("筋の太さ倍率。粒サイズに掛かる。上げると帯のように太くなる。")]
    [Min(0f)] public float StreakWidth = 0.2f;

    [Tooltip("筋の長さ倍率。粒サイズに掛かる。進行方向（VFX の Y 軸）へ伸びる。")]
    [Min(0f)] public float StreakLength = 7f;
}

/// <summary>
/// 空の流れ星／流星群演出のパラメータを一元管理する ScriptableObject。
///
/// 発生は 3 階層ある。どれも <see cref="SkyMeteorDirector"/> が駆動する。
///
/// | 階層 | 何を出すか |
/// |---|---|
/// | 単発 | 数秒に 1 本。空の密度の下地を作る |
/// | 群れ | 十数秒〜数十秒に 1 回、同じ種類・近い放射点から 3〜5 本を連続で流す |
/// | 流星群バースト | 数十秒に 1 回、30〜60 本を一度にばらまく |
///
/// 見た目（速度・寿命・サイズ・筋・色）は全部 <see cref="Presets"/> 側に持たせてあり、
/// この SO の直下に残っているのは「いつ・どこに・何本」という発生側の設定だけ。
///
/// ⚠️ ここに無い形（筋テクスチャ・火の粉の量・破裂の火の粉の数・分裂の本数など）は
///    <c>.vfx</c> 側に焼かれている。
///    再生成の元は <c>Assets/VFX/SkyShootingStar.vfx.json</c> /
///    <c>SkyMeteorShower.vfx.json</c> / <c>SkyFireball.vfx.json</c> /
///    <c>SkyFragmentMeteor.vfx.json</c>。
/// </summary>
[CreateAssetMenu(menuName = "SpaceCasino/Sky Meteor Settings", fileName = "SkyMeteorSettings")]
public class SkyMeteorSettingsSO : ScriptableObject
{
    [Header("流星の種類（プリセット）")]
    [Tooltip("放出のたびに重み付きで 1 件選ばれる。空にすると流星が一切出なくなる。")]
    public MeteorPreset[] Presets =
    {
        new MeteorPreset
        {
            Name = "標準（青白）", Weight = 40f, Vfx = MeteorVfxKind.Standard, AllowMultiple = true,
            Color = new Color(0.80f, 0.90f, 1.00f, 1f),
            MinSpeed = 90f, MaxSpeed = 180f, MinLifetime = 0.8f, MaxLifetime = 5f,
            MinSize = 3f, MaxSize = 6f, StreakWidth = 0.20f, StreakLength = 7f,
        },
        new MeteorPreset
        {
            Name = "速い細身（白）", Weight = 20f, Vfx = MeteorVfxKind.Standard, AllowMultiple = true,
            Color = new Color(1.00f, 1.00f, 1.00f, 1f),
            MinSpeed = 200f, MaxSpeed = 320f, MinLifetime = 0.5f, MaxLifetime = 1.2f,
            MinSize = 2f, MaxSize = 3.5f, StreakWidth = 0.12f, StreakLength = 11f,
        },
        new MeteorPreset
        {
            Name = "ゆっくり長尾（暖色）", Weight = 15f, Vfx = MeteorVfxKind.Standard, AllowMultiple = true,
            Color = new Color(1.00f, 0.90f, 0.70f, 1f),
            MinSpeed = 50f, MaxSpeed = 90f, MinLifetime = 3f, MaxLifetime = 6f,
            MinSize = 4f, MaxSize = 7f, StreakWidth = 0.28f, StreakLength = 12f,
        },
        new MeteorPreset
        {
            Name = "淡い紫", Weight = 12f, Vfx = MeteorVfxKind.Standard, AllowMultiple = true,
            Color = new Color(0.90f, 0.80f, 1.00f, 1f),
            MinSpeed = 90f, MaxSpeed = 160f, MinLifetime = 1f, MaxLifetime = 3f,
            MinSize = 2.5f, MaxSize = 4.5f, StreakWidth = 0.18f, StreakLength = 6f,
        },
        new MeteorPreset
        {
            Name = "緑の閃光", Weight = 8f, Vfx = MeteorVfxKind.Standard, AllowMultiple = true,
            Color = new Color(0.70f, 1.00f, 0.80f, 1f),
            MinSpeed = 140f, MaxSpeed = 240f, MinLifetime = 0.6f, MaxLifetime = 1.5f,
            MinSize = 3f, MaxSize = 5f, StreakWidth = 0.22f, StreakLength = 9f,
        },
        new MeteorPreset
        {
            Name = "分裂", Weight = 6f, Vfx = MeteorVfxKind.Fragment, AllowMultiple = true,
            Color = new Color(0.85f, 0.92f, 1.00f, 1f),
            MinSpeed = 110f, MaxSpeed = 190f, MinLifetime = 1.5f, MaxLifetime = 3f,
            MinSize = 3f, MaxSize = 5f, StreakWidth = 0.20f, StreakLength = 8f,
        },
        new MeteorPreset
        {
            Name = "火球", Weight = 4f, Vfx = MeteorVfxKind.Fireball, AllowMultiple = false,
            Color = new Color(1.00f, 0.72f, 0.40f, 1f),
            MinSpeed = 40f, MaxSpeed = 70f, MinLifetime = 4f, MaxLifetime = 7f,
            MinSize = 7f, MaxSize = 11f, StreakWidth = 0.45f, StreakLength = 6f,
        },
    };

    [Header("全体")]
    [Tooltip("全ての流星に掛かる不透明度。飛行中の粒にも即座に効く（放出ごとの値ではない）ため、"
             + "プリセットではなくここに置いてある。")]
    [Range(0f, 1f)] public float Alpha = 1f;

    // ---- 単発の流れ星 ----
    // さりげなく 1 本ずつ流れる下地。Orient Along Velocity で速度方向へ伸ばすので、
    // 尾は必ず進行方向の後方に描かれる（画面上でも向きが破綻しない）。

    [Header("単発の流れ星：有効化")]
    [Tooltip("false の間は単発も群れも発生させない（インターバル計測は継続）。")]
    public bool AmbientEnabled = true;

    [Header("単発の流れ星：発生間隔（秒）")]
    [Min(0f)] public float AmbientMinInterval = 0.6f;
    [Min(0f)] public float AmbientMaxInterval = 2.5f;

    [Header("単発の流れ星：配置（カメラ相対ドーム）")]
    [Min(1f)] public float AmbientDomeDistance = 100f;
    [Tooltip("放射点の上方寄せ。0=全方位, 1=ほぼ真上。")]
    [Range(0f, 1f)] public float AmbientDomeHeightBias = 0.5f;
    [Tooltip("湧く球の半径（ワールド単位）。1本だけなのでごく小さくてよい。")]
    [Min(0f)] public float AmbientSpawnRadius = 5f;
    [Tooltip("進行方向の散らし角度。1本流しなので流星群より狭くする。")]
    [Range(0f, 60f)] public float AmbientConeAngle = 8f;

    // ---- 群れ（中規模）----
    // 単発と流星群バーストの中間。同じプリセット・近い放射点から数本を連続で流すので、
    // 「同じ母天体から来た一群」に見える。単発のループが兼務するので同時発火しない。

    [Header("群れ：有効化")]
    [Tooltip("false にすると単発だけになる。")]
    public bool ClusterEnabled = true;

    [Header("群れ：発生間隔（秒）")]
    [Min(0f)] public float ClusterMinInterval = 10f;
    [Min(0f)] public float ClusterMaxInterval = 25f;

    [Header("群れ：本数と間合い")]
    [Min(1)] public int ClusterMinCount = 3;
    [Min(1)] public int ClusterMaxCount = 5;
    [Tooltip("群れの中の1本ずつの間隔（秒）。")]
    [Min(0f)] public float ClusterMinGap = 0.15f;
    [Min(0f)] public float ClusterMaxGap = 0.6f;

    [Header("群れ：ばらつき（度）")]
    [Tooltip("放射点のばらつき。0 にすると全部が同じ一点から湧く。")]
    [Range(0f, 45f)] public float ClusterRadiantJitter = 12f;
    [Tooltip("進行方向のばらつき。大きくすると群れに見えなくなる。")]
    [Range(0f, 45f)] public float ClusterTravelJitter = 6f;

    // ---- 流星群バースト ----

    [Header("流星群バースト：有効化")]
    [Tooltip("false の間はバーストを発生させない（インターバル計測は継続）。")]
    public bool Enabled = true;

    [Header("流星群バースト：発生間隔（秒）")]
    [Min(0f)] public float MinInterval = 20f;
    [Min(0f)] public float MaxInterval = 50f;

    [Header("流星群バースト：1回の本数")]
    [Min(1)] public int MinCount = 30;
    [Min(1)] public int MaxCount = 60;

    [Header("流星群バースト：配置（カメラ相対ドーム）")]
    [Tooltip("カメラから放射点までの距離。遠景に見せるため大きめにする。")]
    [Min(1f)] public float DomeDistance = 180f;
    [Tooltip("放射点の上方寄せ。0=全方位, 1=ほぼ真上。")]
    [Range(0f, 1f)] public float DomeHeightBias = 0.5f;
    [Tooltip("放射状の広がり角度。進行方向からどれだけ散らすか。")]
    [Range(0f, 60f)] public float RadiantConeAngle = 18f;
    [Tooltip("放射点の広がり半径（ワールド単位）。1回のバーストがこの球の中から湧く。")]
    [Min(0f)] public float RadiantSpread = 45f;

    /// <summary>次の流星群バーストまでの待機秒数をランダムに返す。</summary>
    public float NextInterval()
    {
        return RandomRange(MinInterval, MaxInterval);
    }

    /// <summary>次の単発の流れ星までの待機秒数をランダムに返す。</summary>
    public float NextAmbientInterval()
    {
        return RandomRange(AmbientMinInterval, AmbientMaxInterval);
    }

    /// <summary>次の群れまでの待機秒数をランダムに返す。</summary>
    public float NextClusterInterval()
    {
        return RandomRange(ClusterMinInterval, ClusterMaxInterval);
    }

    /// <summary>群れの中の 1 本ずつの間隔をランダムに返す。</summary>
    public float NextClusterGap()
    {
        return RandomRange(ClusterMinGap, ClusterMaxGap);
    }

    /// <summary>1回の流星群バーストで放出する粒子数をランダムに返す。</summary>
    public int NextCount()
    {
        return RandomRangeInclusive(MinCount, MaxCount);
    }

    /// <summary>1回の群れで流す本数をランダムに返す。</summary>
    public int NextClusterCount()
    {
        return RandomRangeInclusive(ClusterMinCount, ClusterMaxCount);
    }

    /// <summary>
    /// プリセットを重み付きで 1 件選ぶ。<paramref name="mode"/> で対象の絞り方が変わる
    /// （<see cref="MeteorPickMode"/> を参照）。該当が 1 件も無いときは null を返す。
    /// </summary>
    public MeteorPreset PickPreset(MeteorPickMode mode)
    {
        if (Presets == null || Presets.Length == 0)
            return null;

        float total = 0f;
        for (int i = 0; i < Presets.Length; i++)
        {
            if (!Matches(Presets[i], mode)) continue;
            total += Mathf.Max(Presets[i].Weight, 0f);
        }

        // 条件に合うものの重みが全部 0 なら、その中の先頭で出す。無音で消えるより気付ける。
        if (total <= 0f)
        {
            for (int i = 0; i < Presets.Length; i++)
            {
                if (Matches(Presets[i], mode)) return Presets[i];
            }
            return null;
        }

        float pick = UnityEngine.Random.value * total;
        MeteorPreset last = null;
        for (int i = 0; i < Presets.Length; i++)
        {
            if (!Matches(Presets[i], mode) || Presets[i].Weight <= 0f) continue;
            last = Presets[i];
            pick -= Presets[i].Weight;
            if (pick <= 0f) return last;
        }

        // Random.value が 1.0 を返したときの取りこぼし対策
        return last;
    }

    /// <summary>用途の条件に合うプリセットか（重みは見ない）。</summary>
    static bool Matches(MeteorPreset preset, MeteorPickMode mode)
    {
        if (preset == null) return false;

        switch (mode)
        {
            case MeteorPickMode.Cluster:
                return preset.AllowMultiple;

            case MeteorPickMode.Shower:
                // バーストは SkyMeteorShower.vfx 固定なので、標準の見た目のものしか選べない
                return preset.AllowMultiple && preset.Vfx == MeteorVfxKind.Standard;

            default:
                return true;
        }
    }

    static float RandomRange(float a, float b)
    {
        return UnityEngine.Random.Range(Mathf.Min(a, b), Mathf.Max(a, b));
    }

    static int RandomRangeInclusive(int a, int b)
    {
        return UnityEngine.Random.Range(Mathf.Min(a, b), Mathf.Max(a, b) + 1);
    }
}
