using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using Random = UnityEngine.Random;

namespace SpaceCasino.PlanetEnvironment
{
    /// <summary>
    /// 空に「稀に起きる出来事」を出すディレクター。彗星・超新星・オーロラの 3 種を独立に回す。
    ///
    /// 描画はすべて <c>NeonSpaceSkybox.shader</c> 側の焼き込みで、ここがやるのは
    /// <see cref="Shader.SetGlobalVector"/> で強度と方向を渡すことだけ。ジオメトリを一切増やさないので
    /// ドローコールは 0 のまま増えない。
    ///
    /// ■ 4 種目の「惑星直列・月食」はここには居ない
    ///
    /// あれは <see cref="SkyCelestialBodies"/> の公転から自然に起きる。月の公転軸を
    /// 「太陽方向と親天体方向の外積」から導くようにしてあるので、軌道面が必ず太陽方向を含み、
    /// 小さい月は周期ごとにガス惑星と太陽のあいだへ入って惑星面に影の円盤を落とす。
    /// 大きい月のほうは軌道面がガス惑星の方向を含むので、こちらは手前を横切る（通過）。
    /// つまり演出コードではなく軌道そのものが出来事を作っているため、ここで駆動するものが無い。
    ///
    /// ■ グローバル値の後始末
    ///
    /// ⚠️ Editor はドメインリロードを切ってあるので、シェーダーのグローバル値は Play をまたいで残る。
    ///    <see cref="OnDisable"/> で必ず 0 に戻すこと。戻さないと、次に Play したとき前回の彗星が
    ///    空に貼り付いたまま始まる。
    /// </summary>
    public class SkyEventDirector : MonoBehaviour
    {
        static readonly int k_SkyLocalUp = Shader.PropertyToID("_SkyLocalUp");
        static readonly int k_SkyCometHead = Shader.PropertyToID("_SkyCometHead");
        static readonly int k_SkyCometTail = Shader.PropertyToID("_SkyCometTail");
        static readonly int k_SkyCometColor = Shader.PropertyToID("_SkyCometColor");
        static readonly int k_SkySupernova = Shader.PropertyToID("_SkySupernova");
        static readonly int k_SkySupernovaColor = Shader.PropertyToID("_SkySupernovaColor");
        static readonly int k_SkySupernovaParams = Shader.PropertyToID("_SkySupernovaParams");
        static readonly int k_SkyAurora = Shader.PropertyToID("_SkyAurora");
        static readonly int k_SkyAuroraColorA = Shader.PropertyToID("_SkyAuroraColorA");
        static readonly int k_SkyAuroraColorB = Shader.PropertyToID("_SkyAuroraColorB");

        [Header("参照")]
        [Tooltip("滞在中の惑星を判定する基準。未設定なら Camera.main を使う。")]
        [SerializeField] Transform m_SkyAnchor;

        [Tooltip("太陽役のディレクショナルライト。彗星の尾を太陽の反対へ向けるのに使う。")]
        [SerializeField] Light m_SunLight;

        [Tooltip("惑星の中心座標。カメラに一番近いものを『滞在中の惑星』としてオーロラの地平線を決める。")]
        [SerializeField]
        Vector3[] m_PlanetCenters =
        {
            Vector3.zero,               // ホーム惑星
            new Vector3(250f, 0f, 0f),  // カジノ惑星
        };

        [Header("彗星（長期滞在）")]
        [SerializeField] bool m_CometEnabled = true;
        [Tooltip("出現間隔(分)。最小・最大。")]
        [SerializeField] Vector2 m_CometIntervalMinutes = new Vector2(11f, 24f);
        [Tooltip("滞在時間(秒)。フェード時間は含まない。")]
        [SerializeField] Vector2 m_CometStaySeconds = new Vector2(150f, 300f);
        [SerializeField] float m_CometFadeSeconds = 14f;
        [Range(0f, 4f)] [SerializeField] float m_CometIntensity = 1f;
        [Tooltip("尾の長さ(ラジアン)。0.17 でおよそ 10 度。")]
        [SerializeField] Vector2 m_CometTailLength = new Vector2(0.10f, 0.22f);
        [SerializeField] Color m_CometColor = new Color(0.70f, 0.92f, 1f);
        [Tooltip("滞在中に空を移動する速さ(度/秒)。")]
        [SerializeField] float m_CometDriftDegPerSec = 0.055f;

        [Header("超新星")]
        [SerializeField] bool m_SupernovaEnabled = true;
        [SerializeField] Vector2 m_SupernovaIntervalMinutes = new Vector2(25f, 55f);
        [SerializeField] float m_SupernovaRiseSeconds = 2.5f;
        [SerializeField] float m_SupernovaHoldSeconds = 6f;
        [SerializeField] float m_SupernovaDecaySeconds = 45f;
        [Range(0f, 6f)] [SerializeField] float m_SupernovaIntensity = 1.4f;
        [SerializeField] Color m_SupernovaColor = new Color(0.85f, 0.90f, 1f);
        [Tooltip("外へ広がる殻の最終半径(ラジアン)。")]
        [SerializeField] float m_SupernovaShellMaxRad = 0.085f;

        [Header("オーロラ帯")]
        [SerializeField] bool m_AuroraEnabled = true;
        [SerializeField] Vector2 m_AuroraIntervalMinutes = new Vector2(7f, 16f);
        [SerializeField] Vector2 m_AuroraStaySeconds = new Vector2(90f, 220f);
        [SerializeField] float m_AuroraFadeSeconds = 12f;
        [Range(0f, 3f)] [SerializeField] float m_AuroraIntensity = 0.85f;
        [SerializeField] Color m_AuroraColorA = new Color(0.20f, 1f, 0.62f);
        [SerializeField] Color m_AuroraColorB = new Color(0.72f, 0.30f, 1f);
        [Tooltip("帯の下端。滞在中の惑星のローカル上方向との内積で指定する。0 が地平線。")]
        [SerializeField] float m_AuroraBandBottom = -0.02f;
        [Tooltip("帯の高さ。0.30 で地平線から約 17 度ぶん。広げすぎると天の川のような帯に見える。")]
        [SerializeField] float m_AuroraBandHeight = 0.30f;
        [SerializeField] float m_AuroraSpeed = 0.35f;

        CancellationTokenSource m_Cts;

        // ⚠️ 各イベントは同時に 1 本しか走らせない。自然発生のループと DebugTrigger が重なると、
        //    2 本が同じグローバル値を毎フレーム奪い合い、先に終わった側の後始末が
        //    まだ生きているほうを 1 フレームだけ消す（＝ちらつく）。
        bool m_CometRunning;
        bool m_SupernovaRunning;
        bool m_AuroraRunning;

        /// <summary>太陽へ向かう単位ベクトル。</summary>
        Vector3 SunDirection => m_SunLight != null ? -m_SunLight.transform.forward : Vector3.up;

        void OnEnable()
        {
            // ⚠️ 実行中フラグは必ずここで倒す。OnDisable の Cancel は同期的に効かず、
            //    前の世代の PlayXxxAsync が finally へ到達するのは次の PlayerLoop まで待つ。
            //    同じフレームで無効化→有効化されると、その1フレームだけ「まだ走っている」ことになり、
            //    新しい世代のイベントが無言で弾かれる。
            m_CometRunning = false;
            m_SupernovaRunning = false;
            m_AuroraRunning = false;

            ResolveReferences();
            ResetGlobals();
            ApplyStaticColors();

            m_Cts = CancellationTokenSource.CreateLinkedTokenSource(this.GetCancellationTokenOnDestroy());
            RunLocalUpLoopAsync(m_Cts.Token).Forget();
            RunCometLoopAsync(m_Cts.Token).Forget();
            RunSupernovaLoopAsync(m_Cts.Token).Forget();
            RunAuroraLoopAsync(m_Cts.Token).Forget();
        }

        void OnDisable()
        {
            m_Cts?.Cancel();
            m_Cts?.Dispose();
            m_Cts = null;

            ResetGlobals();
        }

        void ResolveReferences()
        {
            if (m_SunLight == null || !m_SunLight.isActiveAndEnabled)
            {
                if (RenderSettings.sun != null && RenderSettings.sun.isActiveAndEnabled)
                {
                    m_SunLight = RenderSettings.sun;
                }
                else
                {
                    foreach (Light light in FindObjectsByType<Light>(FindObjectsInactive.Exclude,
                                 FindObjectsSortMode.None))
                    {
                        if (light.type != LightType.Directional) continue;
                        m_SunLight = light;
                        break;
                    }
                }
            }

            if (m_SkyAnchor == null && Camera.main != null)
                m_SkyAnchor = Camera.main.transform;
        }

        /// <summary>イベントの表示状態を全部消す。強度 0 が「出ていない」。</summary>
        void ResetGlobals()
        {
            Shader.SetGlobalVector(k_SkyCometHead, Vector4.zero);
            Shader.SetGlobalVector(k_SkyCometTail, Vector4.zero);
            Shader.SetGlobalVector(k_SkySupernova, Vector4.zero);
            Shader.SetGlobalVector(k_SkySupernovaParams, Vector4.zero);
            Shader.SetGlobalVector(k_SkyAurora, Vector4.zero);
            // ローカル上方向は「未設定ならワールド上」でシェーダー側が成立するので 0 に戻してよい
            Shader.SetGlobalVector(k_SkyLocalUp, Vector4.zero);
        }

        void ApplyStaticColors()
        {
            Shader.SetGlobalColor(k_SkyCometColor, m_CometColor);
            Shader.SetGlobalColor(k_SkySupernovaColor, m_SupernovaColor);
            Shader.SetGlobalColor(k_SkyAuroraColorA, m_AuroraColorA);
            Shader.SetGlobalColor(k_SkyAuroraColorB, m_AuroraColorB);
        }

        // ---- 滞在中の惑星のローカル上方向 ----

        async UniTaskVoid RunLocalUpLoopAsync(CancellationToken token)
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    await UniTask.Yield(PlayerLoopTiming.LastPostLateUpdate, token);
                    Shader.SetGlobalVector(k_SkyLocalUp, ResolveLocalUp());
                }
            }
            catch (OperationCanceledException)
            {
                // 破棄・無効化時の正常終了
            }
        }

        /// <summary>
        /// カメラに一番近い惑星の中心から見た上方向。
        /// 惑星の上を歩き回るのでワールドの Y 軸では代用できない（裏側では足元にオーロラが出る）。
        /// </summary>
        Vector3 ResolveLocalUp()
        {
            if (m_SkyAnchor == null)
            {
                if (Camera.main == null) return Vector3.up;
                m_SkyAnchor = Camera.main.transform;
            }

            Vector3 eye = m_SkyAnchor.position;
            Vector3 bestUp = Vector3.up;
            float bestSqr = float.MaxValue;

            if (m_PlanetCenters != null)
            {
                for (int i = 0; i < m_PlanetCenters.Length; i++)
                {
                    Vector3 offset = eye - m_PlanetCenters[i];
                    float sqr = offset.sqrMagnitude;
                    if (sqr >= bestSqr) continue;
                    // 中心と完全に一致していると上方向が決まらない
                    if (sqr < 1e-4f) continue;
                    bestSqr = sqr;
                    bestUp = offset.normalized;
                }
            }

            return bestUp;
        }

        // ---- 彗星 ----

        async UniTaskVoid RunCometLoopAsync(CancellationToken token)
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    await UniTask.Delay(TimeSpan.FromSeconds(NextIntervalSeconds(m_CometIntervalMinutes)),
                        cancellationToken: token);

                    if (!m_CometEnabled) continue;
                    await PlayCometAsync(token);
                }
            }
            catch (OperationCanceledException)
            {
                // 破棄・無効化時の正常終了
            }
        }

        async UniTask PlayCometAsync(CancellationToken token)
        {
            if (m_CometRunning) return;

            // 地平線より上に出す。真上すぎると見上げないと気付けないので仰角は控えめに
            Vector3 head = RandomSkyDirection(0.12f, 0.75f);
            float tailLength = Random.Range(m_CometTailLength.x, m_CometTailLength.y);
            float stay = Random.Range(m_CometStaySeconds.x, m_CometStaySeconds.y);
            float fade = Mathf.Max(0.01f, m_CometFadeSeconds);

            // 空を横切る向き。頭の位置での接線をランダムに選ぶ
            Vector3 driftAxis = Vector3.Cross(head, Random.onUnitSphere);
            if (driftAxis.sqrMagnitude < 1e-6f) driftAxis = Vector3.Cross(head, Vector3.up);
            driftAxis.Normalize();

            float total = stay + fade * 2f;
            float elapsed = 0f;

            m_CometRunning = true;
            try
            {
                while (elapsed < total && !token.IsCancellationRequested)
                {
                    await UniTask.Yield(PlayerLoopTiming.LastPostLateUpdate, token);
                    elapsed += Time.deltaTime;

                    float alpha = FadeEnvelope(elapsed, fade, stay);
                    Vector3 dir = Quaternion.AngleAxis(m_CometDriftDegPerSec * elapsed, driftAxis) * head;

                    Shader.SetGlobalVector(k_SkyCometHead,
                        new Vector4(dir.x, dir.y, dir.z, alpha * m_CometIntensity));
                    Shader.SetGlobalVector(k_SkyCometTail, BuildTailVector(dir, tailLength));
                }
            }
            finally
            {
                // 中断されても空に貼り付いたまま残さない
                Shader.SetGlobalVector(k_SkyCometHead, Vector4.zero);
                Shader.SetGlobalVector(k_SkyCometTail, Vector4.zero);
                m_CometRunning = false;
            }
        }

        /// <summary>尾は太陽の反対側へ伸びる。頭の方向に直交する成分だけを取り出して渡す。</summary>
        Vector4 BuildTailVector(Vector3 head, float length)
        {
            Vector3 antiSun = -SunDirection;
            Vector3 tail = Vector3.ProjectOnPlane(antiSun, head);

            // 彗星がちょうど太陽の正反対に居ると射影が潰れる。そのときだけ適当な接線で代用する
            if (tail.sqrMagnitude < 1e-6f)
            {
                tail = Vector3.Cross(head, Vector3.up);
                if (tail.sqrMagnitude < 1e-6f) tail = Vector3.Cross(head, Vector3.right);
            }

            tail.Normalize();
            return new Vector4(tail.x, tail.y, tail.z, length);
        }

        // ---- 超新星 ----

        async UniTaskVoid RunSupernovaLoopAsync(CancellationToken token)
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    await UniTask.Delay(TimeSpan.FromSeconds(NextIntervalSeconds(m_SupernovaIntervalMinutes)),
                        cancellationToken: token);

                    if (!m_SupernovaEnabled) continue;
                    await PlaySupernovaAsync(token);
                }
            }
            catch (OperationCanceledException)
            {
                // 破棄・無効化時の正常終了
            }
        }

        async UniTask PlaySupernovaAsync(CancellationToken token)
        {
            if (m_SupernovaRunning) return;

            Vector3 dir = RandomSkyDirection(0.05f, 0.95f);

            float rise = Mathf.Max(0.01f, m_SupernovaRiseSeconds);
            float hold = Mathf.Max(0f, m_SupernovaHoldSeconds);
            float decay = Mathf.Max(0.01f, m_SupernovaDecaySeconds);
            float total = rise + hold + decay;
            float elapsed = 0f;

            m_SupernovaRunning = true;
            try
            {
                while (elapsed < total && !token.IsCancellationRequested)
                {
                    await UniTask.Yield(PlayerLoopTiming.LastPostLateUpdate, token);
                    elapsed += Time.deltaTime;

                    float alpha;
                    if (elapsed < rise)
                    {
                        // 立ち上がりは急に。爆発なので緩やかだと違和感が出る
                        float t = elapsed / rise;
                        alpha = t * t;
                    }
                    else if (elapsed < rise + hold)
                    {
                        alpha = 1f;
                    }
                    else
                    {
                        float t = Mathf.Clamp01((elapsed - rise - hold) / decay);
                        // 減衰は尾を引かせる
                        alpha = Mathf.Pow(1f - t, 2.2f);
                    }

                    // 殻は最初は無く、時間とともに外へ広がって薄くなる
                    float shellT = Mathf.Clamp01(elapsed / total);
                    float shellRadius = m_SupernovaShellMaxRad * shellT;
                    // 太さを半径に比例させる。細いままだと輪郭がくっきりしすぎて的に見える
                    float shellWidth = Mathf.Max(0.006f, shellRadius * 0.55f);

                    Shader.SetGlobalVector(k_SkySupernova,
                        new Vector4(dir.x, dir.y, dir.z, alpha * m_SupernovaIntensity));
                    Shader.SetGlobalVector(k_SkySupernovaParams,
                        new Vector4(shellRadius, shellWidth, 0f, 0f));
                }
            }
            finally
            {
                Shader.SetGlobalVector(k_SkySupernova, Vector4.zero);
                Shader.SetGlobalVector(k_SkySupernovaParams, Vector4.zero);
                m_SupernovaRunning = false;
            }
        }

        // ---- オーロラ ----

        async UniTaskVoid RunAuroraLoopAsync(CancellationToken token)
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    await UniTask.Delay(TimeSpan.FromSeconds(NextIntervalSeconds(m_AuroraIntervalMinutes)),
                        cancellationToken: token);

                    if (!m_AuroraEnabled) continue;
                    await PlayAuroraAsync(token);
                }
            }
            catch (OperationCanceledException)
            {
                // 破棄・無効化時の正常終了
            }
        }

        async UniTask PlayAuroraAsync(CancellationToken token)
        {
            if (m_AuroraRunning) return;

            float stay = Random.Range(m_AuroraStaySeconds.x, m_AuroraStaySeconds.y);
            float fade = Mathf.Max(0.01f, m_AuroraFadeSeconds);
            float total = stay + fade * 2f;
            float elapsed = 0f;

            m_AuroraRunning = true;
            try
            {
                while (elapsed < total && !token.IsCancellationRequested)
                {
                    await UniTask.Yield(PlayerLoopTiming.LastPostLateUpdate, token);
                    elapsed += Time.deltaTime;

                    float alpha = FadeEnvelope(elapsed, fade, stay);
                    Shader.SetGlobalVector(k_SkyAurora, new Vector4(
                        alpha * m_AuroraIntensity,
                        m_AuroraBandBottom,
                        m_AuroraBandHeight,
                        m_AuroraSpeed));
                }
            }
            finally
            {
                Shader.SetGlobalVector(k_SkyAurora, Vector4.zero);
                m_AuroraRunning = false;
            }
        }

        // ---- 共通 ----

        /// <summary>フェードイン → 滞在 → フェードアウトの 0〜1 包絡。</summary>
        static float FadeEnvelope(float elapsed, float fade, float stay)
        {
            if (elapsed < fade) return Mathf.SmoothStep(0f, 1f, elapsed / fade);
            if (elapsed < fade + stay) return 1f;
            float t = Mathf.Clamp01((elapsed - fade - stay) / fade);
            return Mathf.SmoothStep(1f, 0f, t);
        }

        static float NextIntervalSeconds(Vector2 minutes)
        {
            float lo = Mathf.Max(0.05f, Mathf.Min(minutes.x, minutes.y));
            float hi = Mathf.Max(lo, Mathf.Max(minutes.x, minutes.y));
            return Random.Range(lo, hi) * 60f;
        }

        /// <summary>
        /// 空のランダムな方向。<paramref name="minY"/>〜<paramref name="maxY"/> はワールド Y 成分の範囲。
        /// 惑星のどこに立っていても「だいたい空のどこか」になればよいので、ローカル上方向は見ない。
        /// </summary>
        static Vector3 RandomSkyDirection(float minY, float maxY)
        {
            float y = Random.Range(minY, maxY);
            float horizontal = Mathf.Sqrt(Mathf.Max(0f, 1f - y * y));
            float angle = Random.Range(0f, Mathf.PI * 2f);
            return new Vector3(Mathf.Cos(angle) * horizontal, y, Mathf.Sin(angle) * horizontal).normalized;
        }

        // ---- デバッグ用 ----

        /// <summary>間隔を待たずに彗星を 1 回出す。</summary>
        public void DebugTriggerComet()
        {
            if (m_Cts == null) return;
            PlayCometAsync(m_Cts.Token).Forget();
        }

        /// <summary>間隔を待たずに超新星を 1 回出す。</summary>
        public void DebugTriggerSupernova()
        {
            if (m_Cts == null) return;
            PlaySupernovaAsync(m_Cts.Token).Forget();
        }

        /// <summary>間隔を待たずにオーロラを 1 回出す。</summary>
        public void DebugTriggerAurora()
        {
            if (m_Cts == null) return;
            PlayAuroraAsync(m_Cts.Token).Forget();
        }
    }
}
