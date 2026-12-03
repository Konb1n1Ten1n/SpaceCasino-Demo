using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.VFX;
using Random = UnityEngine.Random;

/// <summary>
/// 空の流れ星／流星群を発生させるディレクター。
///
/// 描画の実体は 4 本の VFX Graph。単発・群れ用の 3 本
/// （<c>SkyShootingStar.vfx</c> / <c>SkyFireball.vfx</c> / <c>SkyFragmentMeteor.vfx</c>）は
/// <b>Event 名も露出プロパティ名も全部同じ</b>に揃えてあるので、
/// このクラスは <see cref="MeteorPreset.Vfx"/> を見て送り先を差し替えるだけでよい。
/// 大バーストだけは専用の <c>SkyMeteorShower.vfx</c> を使う。
///
/// 発生は 3 階層:
/// - <b>単発</b>: 数秒に 1 本。空の密度の下地。
/// - <b>群れ</b>: 同じプリセット・近い放射点から 3〜5 本を連続で流す。単発のループが兼務する。
/// - <b>大バースト</b>: 30〜60 本を一度にばらまく。別ループ・別 VisualEffect。
///
/// 見た目の値は全部 <see cref="SkyMeteorSettingsSO.Presets"/> から来る。C# 側がやるのは
/// 「どこに・どちらへ・どれだけ」を露出プロパティで渡して Event を送るだけで、形は一切組まない。
///
/// ⚠️ VFX のシステム空間は World、湧く形状スロットだけ Local にしてある。
///    そのためホスト（VisualEffect の Transform）を放出のたびにドーム上へワープさせても、
///    既に飛んでいる粒は引きずられない。
///
/// ⚠️ 露出プロパティは VFX 1 本につき 1 セットしか無い。放出ごとに変える色・速度・寿命・サイズ・筋は
///    <b>Initialize</b> 側のブロックへ配線してあるので粒ごとに焼かれるが、
///    <c>MeteorAlpha</c> と <c>SparkRate</c> は Update 側なので飛行中の粒にも即座に効く。
///    そのため Alpha は SO の全体設定に、SparkRate は種別ごとに <c>.vfx</c> 側へ焼いてあり、
///    <b>どちらもプリセットには持たせていない</b>。標準種別の 5 プリセットは 1 本の
///    VisualEffect を共有しているので、ここを放出ごとに書き換えると
///    飛行中の流星の火の粉密度まで巻き添えで変わる。
///
/// ⚠️ 単発と群れを 1 本のループにまとめてあるのは、同じ VisualEffect へ同一フレーム中に
///    2 回 SendEvent すると<b>露出プロパティが後勝ちになって片方が他方の色や速度で出る</b>ため。
///    ループを分けてはいけない。
///
/// - Update() は使わず、UniTask の常時ランダムループ＋CancellationToken で制御する。
/// - HomeScene 専用（Effects.Runtime アセンブリ。CameraManager へは循環参照になるため依存しない）。
/// </summary>
public class SkyMeteorDirector : MonoBehaviour
{
    // ---- .vfx 側の Event 名 ----
    // 単発・群れ用の 3 本は全部 OnShootingStar で受ける。大バーストだけ別名。
    static readonly int k_EventShootingStar = Shader.PropertyToID("OnShootingStar");
    static readonly int k_EventMeteorShower = Shader.PropertyToID("OnMeteorShower");

    // ---- .vfx 側の露出プロパティ名。4 本とも同じ名前で揃えてある ----
    static readonly int k_BurstCount   = Shader.PropertyToID("BurstCount");
    static readonly int k_LifetimeMin  = Shader.PropertyToID("LifetimeMin");
    static readonly int k_LifetimeMax  = Shader.PropertyToID("LifetimeMax");
    static readonly int k_SpawnRadius  = Shader.PropertyToID("SpawnRadius");
    static readonly int k_VelocityMin  = Shader.PropertyToID("VelocityMin");
    static readonly int k_VelocityMax  = Shader.PropertyToID("VelocityMax");
    static readonly int k_SizeMin      = Shader.PropertyToID("SizeMin");
    static readonly int k_SizeMax      = Shader.PropertyToID("SizeMax");
    static readonly int k_StreakWidth  = Shader.PropertyToID("StreakWidth");
    static readonly int k_StreakLength = Shader.PropertyToID("StreakLength");
    static readonly int k_MeteorColor  = Shader.PropertyToID("MeteorColor");
    static readonly int k_MeteorAlpha  = Shader.PropertyToID("MeteorAlpha");
    // ⚠️ SparkRate は意図的に送らない。Update 側の値なので上書きすると飛行中の粒まで巻き添えになる。
    //    種別ごとの既定値を .vfx に焼いてある（標準 1.0 / 火球 3.0 / 分裂 0.8 / 流星群 0.6）。

    /// <summary>
    /// 各 VisualEffect の Tooltip に共通で足す注意書き。
    /// ⚠️ 露出プロパティ 13 個のうち 12 個は放出のたびに C# が塗り潰すので、
    ///    インスペクタで上書きしても効かない。ところが SparkRate だけは C# が送らないので
    ///    上書きが「効いてしまい」、.vfx に焼いた値を黙って無効化する。この非対称が罠になる。
    /// </summary>
    const string k_VfxOverrideNote =
        "\n⚠️ この VisualEffect のインスペクタで露出プロパティを上書きしないこと。"
        + "SparkRate 以外は放出のたびに C# が塗り潰すので効かず、SparkRate だけは効いてしまって"
        + ".vfx に焼いた既定値を無視する。";

    [Header("参照")]
    [SerializeField] SkyMeteorSettingsSO m_Settings;
    [Tooltip("流星群バースト用の VisualEffect。Assets/VFX/SkyMeteorShower.vfx を割り当てる。"
             + k_VfxOverrideNote)]
    [SerializeField] VisualEffect m_MeteorShower;
    [Tooltip("標準の流れ星用の VisualEffect。Assets/VFX/SkyShootingStar.vfx を割り当てる。"
             + "他の種別が未設定のときの代替にもなるので、これだけは必須。"
             + k_VfxOverrideNote)]
    [SerializeField] VisualEffect m_AmbientShootingStar;
    [Tooltip("火球用の VisualEffect。Assets/VFX/SkyFireball.vfx を割り当てる。"
             + k_VfxOverrideNote)]
    [SerializeField] VisualEffect m_Fireball;
    [Tooltip("分裂流星用の VisualEffect。Assets/VFX/SkyFragmentMeteor.vfx を割り当てる。"
             + k_VfxOverrideNote)]
    [SerializeField] VisualEffect m_FragmentMeteor;
    [Tooltip("追従するカメラ等の Transform。未設定時は Camera.main を使用。")]
    [SerializeField] Transform m_SkyAnchor;

    CancellationTokenSource m_Cts;

    /// <summary>種別の VisualEffect 未割り当て警告を 1 回だけ出すためのフラグ。</summary>
    bool m_FallbackWarned;

    /// <summary>
    /// プリセット全滅の警告を用途ごとに 1 回だけ出すためのフラグ。
    /// ⚠️ 用途ごとに持つこと。1 個で共有すると、先に警告が出た用途が
    ///    後から止まった別用途の警告を握り潰す（例: 群れの警告が出たあと、
    ///    流星群バーストが無言で止まったままになる）。
    /// </summary>
    readonly bool[] m_NoPresetWarned = new bool[Enum.GetValues(typeof(MeteorPickMode)).Length];

    void OnEnable()
    {
        m_Cts = CancellationTokenSource.CreateLinkedTokenSource(this.GetCancellationTokenOnDestroy());
        RunShowerLoopAsync(m_Cts.Token).Forget();
        RunAmbientLoopAsync(m_Cts.Token).Forget();
    }

    void OnDisable()
    {
        m_Cts?.Cancel();
        m_Cts?.Dispose();
        m_Cts = null;
    }

    // ---- 流星群バースト ----

    async UniTaskVoid RunShowerLoopAsync(CancellationToken token)
    {
        if (m_Settings == null)
        {
            Debug.LogWarning("[SkyMeteorDirector] SkyMeteorSettingsSO が未設定のため停止します。");
            return;
        }

        if (m_MeteorShower == null)
        {
            Debug.LogWarning("[SkyMeteorDirector] 流星群 VisualEffect が未設定です。");
            return;
        }

        try
        {
            while (!token.IsCancellationRequested)
            {
                float wait = m_Settings.NextInterval();
                await UniTask.Delay(TimeSpan.FromSeconds(wait), cancellationToken: token);

                if (m_Settings.Enabled)
                    TriggerShower();
            }
        }
        catch (OperationCanceledException)
        {
            // 破棄・無効化時の正常終了
        }
    }

    /// <summary>デバッグ用：SO.Enabled に関係なく即座に流星群を1回発生させる。</summary>
    public void DebugTriggerShower()
    {
        TriggerShower();
    }

    /// <summary>カメラ相対ドームに放射点を配置し、流星群を1回バースト放出する。</summary>
    void TriggerShower()
    {
        if (m_MeteorShower == null || m_Settings == null) return;

        Transform anchor = ResolveAnchor();
        if (anchor == null) return;

        // 30〜60本を専用 VFX でまとめて出すので、標準の見た目のプリセットだけを対象にする
        MeteorPreset preset = m_Settings.PickPreset(MeteorPickMode.Shower);
        if (preset == null) { WarnNoPresetOnce(MeteorPickMode.Shower); return; }

        Vector3 radiantDir = RandomRadiantDir(m_Settings.DomeHeightBias);
        Vector3 travelDir = MakeTravelDir(radiantDir);
        PlaceEmitter(m_MeteorShower.transform, anchor, radiantDir, travelDir, m_Settings.DomeDistance);

        ApplyPreset(m_MeteorShower, preset, m_Settings.NextCount(),
            m_Settings.RadiantSpread, travelDir, m_Settings.RadiantConeAngle);

        m_MeteorShower.SendEvent(k_EventMeteorShower);
    }

    // ---- 単発の流れ星と群れ ----

    /// <summary>
    /// 単発の流れ星を回しつつ、一定間隔ごとに 1 回だけ群れへ差し替えるループ。
    /// ⚠️ 群れを別ループにしないこと。同じ VisualEffect へ同一フレームに 2 回送ると
    ///    露出プロパティが後勝ちになり、片方が他方の色・速度で出てしまう。
    /// </summary>
    async UniTaskVoid RunAmbientLoopAsync(CancellationToken token)
    {
        if (m_Settings == null) return;

        if (m_AmbientShootingStar == null)
        {
            Debug.LogWarning("[SkyMeteorDirector] 標準の流れ星 VisualEffect が未設定です。");
            return;
        }

        try
        {
            float untilCluster = m_Settings.NextClusterInterval();

            while (!token.IsCancellationRequested)
            {
                float wait = m_Settings.NextAmbientInterval();
                await UniTask.Delay(TimeSpan.FromSeconds(wait), cancellationToken: token);

                // 無効中もインターバル計測は継続する（既存の Enabled フラグと同じ扱い）。
                // 0 で止めているのは負の値を溜め込まないためだけで、
                // 「長く無効化したあと再有効化すると最初の1回が群れになる」のは 0 でも同じ。
                // そこまで避けたいなら、フラグの false→true を検出して張り直す実装が要る。
                untilCluster = Mathf.Max(untilCluster - wait, 0f);

                if (!m_Settings.AmbientEnabled) continue;

                if (m_Settings.ClusterEnabled && untilCluster <= 0f)
                {
                    bool emitted = await EmitClusterAsync(token);
                    untilCluster = m_Settings.NextClusterInterval();

                    // 群れを出せなかった回まで無放出にすると、設定次第で空が完全に止まる
                    if (!emitted) EmitShootingStar();
                }
                else
                {
                    EmitShootingStar();
                }
            }
        }
        catch (OperationCanceledException)
        {
            // 破棄・無効化時の正常終了
        }
    }

    /// <summary>デバッグ用：SO.AmbientEnabled に関係なく即座に流れ星を1本発生させる。</summary>
    public void DebugTriggerShootingStar()
    {
        EmitShootingStar();
    }

    /// <summary>カメラ相対ドームに流れ星を1本だけ流す。</summary>
    void EmitShootingStar()
    {
        if (m_Settings == null) return;

        Transform anchor = ResolveAnchor();
        if (anchor == null) return;

        MeteorPreset preset = m_Settings.PickPreset(MeteorPickMode.Single);
        if (preset == null) { WarnNoPresetOnce(MeteorPickMode.Single); return; }

        VisualEffect vfx = ResolveVfx(preset.Vfx);
        if (vfx == null) return;

        Vector3 radiantDir = RandomRadiantDir(m_Settings.AmbientDomeHeightBias);
        Vector3 travelDir = MakeTravelDir(radiantDir);
        PlaceEmitter(vfx.transform, anchor, radiantDir, travelDir, m_Settings.AmbientDomeDistance);

        ApplyPreset(vfx, preset, 1f, m_Settings.AmbientSpawnRadius, travelDir, m_Settings.AmbientConeAngle);
        vfx.SendEvent(k_EventShootingStar);
    }

    /// <summary>
    /// 同じプリセット・近い放射点・近い進行方向で数本を連続で流す。
    /// 1 本ずつ間合いを空けるので、この UniTask が終わるまで単発の放出は走らない。
    /// 戻り値は 1 本でも放出したか。false のとき呼び出し元は単発で埋める。
    /// </summary>
    async UniTask<bool> EmitClusterAsync(CancellationToken token)
    {
        if (m_Settings == null) return false;

        Transform anchor = ResolveAnchor();
        if (anchor == null) return false;

        // 群れは同じ種類が続けて流れるので、まとめ出しを許したプリセットだけを対象にする
        MeteorPreset preset = m_Settings.PickPreset(MeteorPickMode.Cluster);
        if (preset == null) { WarnNoPresetOnce(MeteorPickMode.Cluster); return false; }

        VisualEffect vfx = ResolveVfx(preset.Vfx);
        if (vfx == null) return false;

        Vector3 baseRadiant = RandomRadiantDir(m_Settings.AmbientDomeHeightBias);
        Vector3 baseTravel = MakeTravelDir(baseRadiant);
        int count = m_Settings.NextClusterCount();

        try
        {
            for (int i = 0; i < count; i++)
            {
                Vector3 radiantDir = JitterDir(baseRadiant, m_Settings.ClusterRadiantJitter);
                Vector3 travelDir = JitterDir(baseTravel, m_Settings.ClusterTravelJitter);

                PlaceEmitter(vfx.transform, anchor, radiantDir, travelDir, m_Settings.AmbientDomeDistance);
                ApplyPreset(vfx, preset, 1f, m_Settings.AmbientSpawnRadius, travelDir, m_Settings.AmbientConeAngle);
                vfx.SendEvent(k_EventShootingStar);

                if (i < count - 1)
                {
                    await UniTask.Delay(TimeSpan.FromSeconds(m_Settings.NextClusterGap()),
                        cancellationToken: token);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // 破棄・無効化時の正常終了。呼び出し元のループも同じ token で畳まれる。
        }

        return true;
    }

    // ---- 共通処理 ----

    /// <summary>プリセットの値を VFX の露出プロパティへ流し込む。Event 送信の直前に呼ぶこと。</summary>
    void ApplyPreset(VisualEffect vfx, MeteorPreset preset, float count,
                     float spawnRadius, Vector3 travelDir, float coneAngleDeg)
    {
        vfx.SetFloat(k_BurstCount, count);
        vfx.SetFloat(k_LifetimeMin, Mathf.Min(preset.MinLifetime, preset.MaxLifetime));
        vfx.SetFloat(k_LifetimeMax, Mathf.Max(preset.MinLifetime, preset.MaxLifetime));
        ApplySpawnRadius(vfx, spawnRadius);
        vfx.SetFloat(k_SizeMin, Mathf.Min(preset.MinSize, preset.MaxSize));
        vfx.SetFloat(k_SizeMax, Mathf.Max(preset.MinSize, preset.MaxSize));
        vfx.SetFloat(k_StreakWidth, preset.StreakWidth);
        vfx.SetFloat(k_StreakLength, preset.StreakLength);
        vfx.SetFloat(k_MeteorAlpha, m_Settings.Alpha);
        vfx.SetVector3(k_MeteorColor, ToRgb(preset.Color));
        ApplyVelocityRange(vfx, travelDir, preset.MinSpeed, preset.MaxSpeed, coneAngleDeg);
    }

    /// <summary>
    /// プリセットの種別に対応する VisualEffect を返す。
    /// 未割り当ての種別は標準の流れ星で代替する（何も出ないより気付けるため）。
    /// </summary>
    VisualEffect ResolveVfx(MeteorVfxKind kind)
    {
        VisualEffect vfx;
        switch (kind)
        {
            case MeteorVfxKind.Fireball:
                vfx = m_Fireball;
                break;
            case MeteorVfxKind.Fragment:
                vfx = m_FragmentMeteor;
                break;
            default:
                vfx = m_AmbientShootingStar;
                break;
        }

        if (vfx != null) return vfx;

        if (!m_FallbackWarned)
        {
            m_FallbackWarned = true;
            Debug.LogWarning(m_AmbientShootingStar != null
                ? $"[SkyMeteorDirector] 種別 {kind} の VisualEffect が未設定のため、標準の流れ星で代替します。"
                : $"[SkyMeteorDirector] 種別 {kind} の VisualEffect が未設定で、代替先の標準の流れ星も未設定です。この種別は描画されません。");
        }

        return m_AmbientShootingStar;
    }

    /// <summary>
    /// 用途に合うプリセットが 1 件も無かったことを 1 回だけ警告する。
    /// ⚠️ 無音で「流星が出ない」状態になると原因を追えないので、必ずここを通すこと。
    /// </summary>
    void WarnNoPresetOnce(MeteorPickMode mode)
    {
        int index = (int)mode;
        if (index < 0 || index >= m_NoPresetWarned.Length || m_NoPresetWarned[index]) return;

        m_NoPresetWarned[index] = true;
        Debug.LogWarning($"[SkyMeteorDirector] 用途 {mode} に合うプリセットが 1 件もありません。"
                         + "SkyMeteorSettings の Presets と、AllowMultiple / Vfx の組み合わせを確認してください。");
    }

    /// <summary>
    /// 進行方向と速度域から、VFX の <c>Set Velocity（Random Uniform）</c> へ渡す
    /// ワールド空間の 2 頂点（A / B）を作って流し込む。
    ///
    /// ⚠️⚠️ VFX の <c>RandomMode.Uniform</c> は「成分ごと」ではない。実体は
    /// <c>lerp(A, B, RAND)</c> で <b>RAND はスカラー 1 個</b>（成分ごとが要るなら
    /// <c>PerComponent</c>＝<c>lerp(A, B, RAND3)</c>）。つまり得られる速度は
    /// A/B が張る箱ではなく <b>A→B を結ぶ線分の上だけ</b>である。
    /// 出典: <c>Editor/Models/Blocks/Implementations/VFXBlockUtility.cs</c> の
    /// <c>GetRandomMacroString</c>。
    ///
    /// そこで A/B には「軸並行の揺らぎを足したもの」ではなく、
    /// <b>進行方向を ±<paramref name="coneAngleDeg"/>/2 だけ振った 2 本の向き</b>に
    /// それぞれ最小速度・最大速度を掛けたものを渡す。線分は dirA*lo → dirB*hi を結ぶので、
    /// 粒は扇状に開きながら速度も lo〜hi に散る。
    ///
    /// ⚠️ こうしないと <c>Orient Along Velocity</c> が壊れる。
    /// <c>Orient.cs</c> の AlongVelocity は <c>axisY = normalize(velocity)</c> と
    /// <b>素の normalize</b>（Safe 版ではない）なので、速度が 0 に落ちると向きが破綻する。
    /// この方式なら線分上の最小の大きさが <c>lo * cos(coneAngle/2)</c> 以上に保たれ、
    /// 0 にも逆向きにもならない。
    /// ⚠️ ただしこの保証は <c>lo &gt; 0</c> が前提。プリセットの速度は
    /// <c>[Min(0f)]</c> なのでインスペクタから 0 を入れられるため、下限を噛ませてある
    /// （<see cref="ApplySpawnRadius"/> が半径 0 を塞いでいるのと同じ理由）。
    /// </summary>
    static void ApplyVelocityRange(VisualEffect vfx, Vector3 dir, float minSpeed, float maxSpeed, float coneAngleDeg)
    {
        const float k_MinMagnitude = 0.01f;
        float lo = Mathf.Max(Mathf.Min(minSpeed, maxSpeed), k_MinMagnitude);
        float hi = Mathf.Max(Mathf.Max(minSpeed, maxSpeed), lo);
        float half = Mathf.Clamp(coneAngleDeg, 0f, 60f) * 0.5f;

        // 進行方向に直交する軸を放出ごとにランダムに選び、その軸まわりに ± で振る
        Vector3 axis = Vector3.Cross(dir, Random.onUnitSphere);
        if (axis.sqrMagnitude < 1e-4f) axis = Vector3.Cross(dir, Vector3.right);
        if (axis.sqrMagnitude < 1e-4f) axis = Vector3.up;
        axis.Normalize();

        Vector3 dirA = Quaternion.AngleAxis(-half, axis) * dir;
        Vector3 dirB = Quaternion.AngleAxis(half, axis) * dir;

        vfx.SetVector3(k_VelocityMin, dirA * lo);
        vfx.SetVector3(k_VelocityMax, dirB * hi);
    }

    /// <summary>
    /// 湧く球の半径を VFX へ渡す。
    /// ⚠️ 0 を渡すと <c>PositionShape</c> の ThicknessAbsolute が
    /// <c>thickness / radius</c> でゼロ除算するので、下限を噛ませる。
    /// </summary>
    static void ApplySpawnRadius(VisualEffect vfx, float radius)
    {
        vfx.SetFloat(k_SpawnRadius, Mathf.Max(radius, 0.01f));
    }

    /// <summary>Color を VFX の Vector3 露出プロパティ（RGB）へ落とす。アルファは別プロパティで扱う。</summary>
    static Vector3 ToRgb(Color c)
    {
        return new Vector3(c.r, c.g, c.b);
    }

    /// <summary>ドーム上のランダムな放射点方向を返す。<paramref name="heightBias"/> で上方へ寄せる。</summary>
    static Vector3 RandomRadiantDir(float heightBias)
    {
        Vector3 horiz = Random.insideUnitSphere;
        horiz.y = 0f;
        if (horiz.sqrMagnitude < 1e-4f) horiz = Vector3.forward;
        horiz.Normalize();

        return Vector3.Slerp(horiz, Vector3.up, Mathf.Clamp01(heightBias)).normalized;
    }

    /// <summary>
    /// 放射点方向から進行方向を作る。空に沿う接線方向へ流し、やや内向きに寄せて流れる印象にする。
    /// </summary>
    static Vector3 MakeTravelDir(Vector3 radiantDir)
    {
        Vector3 tangent = Vector3.Cross(radiantDir, Random.onUnitSphere);
        if (tangent.sqrMagnitude < 1e-4f) tangent = Vector3.Cross(radiantDir, Vector3.right);
        tangent.Normalize();

        return (tangent - radiantDir * 0.35f).normalized;
    }

    /// <summary>向きを最大 <paramref name="maxAngleDeg"/> 度だけランダムに傾ける。群れのばらつき用。</summary>
    static Vector3 JitterDir(Vector3 dir, float maxAngleDeg)
    {
        if (maxAngleDeg <= 0f) return dir;

        Vector3 axis = Vector3.Cross(dir, Random.onUnitSphere);
        if (axis.sqrMagnitude < 1e-4f) axis = Vector3.Cross(dir, Vector3.right);
        if (axis.sqrMagnitude < 1e-4f) axis = Vector3.up;
        axis.Normalize();

        return (Quaternion.AngleAxis(Random.Range(-maxAngleDeg, maxAngleDeg), axis) * dir).normalized;
    }

    /// <summary>VFX ホストをカメラ相対ドーム上の放射点へ配置する。</summary>
    static void PlaceEmitter(Transform t, Transform anchor, Vector3 radiantDir, Vector3 travelDir, float domeDistance)
    {
        t.SetPositionAndRotation(
            anchor.position + radiantDir * domeDistance,
            Quaternion.LookRotation(travelDir, radiantDir));
    }

    Transform ResolveAnchor()
    {
        if (m_SkyAnchor != null) return m_SkyAnchor;
        var cam = Camera.main;
        return cam != null ? cam.transform : null;
    }
}
