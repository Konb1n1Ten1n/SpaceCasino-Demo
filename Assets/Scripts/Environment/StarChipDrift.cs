using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
using Random = UnityEngine.Random;

namespace SpaceCasino.PlanetEnvironment
{
    /// <summary>
    /// ホーム惑星の空に、たまにスターチップの塊を漂わせる。狙ってクリックすると拾える。
    ///
    /// ■ 取得はクリック。判定と表示は UI 側にある
    ///
    /// このクラスは塊の位置と額を持つだけで、入力は見ない。狙っているかの判定は
    /// <see cref="RaycastCluster"/>、取得の実行は <see cref="CollectByPlayer"/> で、
    /// どちらも <c>UIcanvasCtrl.TryHandleStarChipDriftInteraction</c> から呼ばれる。
    /// プロンプトの動詞「拾う」と対象名「スターチップ {0}」は <c>TextDataSO</c>
    /// （<c>Interact_Verb_Collect</c> / <c>StarChipDrift_PromptFormat</c>）で 5 言語ぶん持っている。
    /// 文言の権威は <c>Assets/Scripts/TextImport/CSV/HomeUIImport.csv</c> なので、
    /// 直すときは .asset ではなく CSV を直してから生成し直すこと。
    ///
    /// ⚠️ 塊が止まるのは「カメラの <see cref="m_StandoffDistance"/> だけ前」。
    ///    カメラの位置そのものへ寄せてはいけない。ホーム惑星のカメラは惑星を見下ろす向きなので、
    ///    同じ高度・同じ方角へ寄せると真後ろに止まって画面に入らない（実測で確認済み）。
    ///    クリックで拾う以上、止まる場所は必ず視界の中でなければならない。
    ///
    /// ■ セーブとの約束（ここを外すと額を引き直せてしまう）
    ///
    /// - <b>額は出現した瞬間に決めてセーブへ書く。</b>拾った瞬間に抽選すると、
    ///   タイトルへ戻って入り直すだけで 100〜2000 のランダムを引き直せる。
    /// - <b>次の出現時刻もセーブへ書く。</b>書かないとリロードのたびに待ち時間が最初からになる。
    /// - 書き込みが止まっているセッション（読めなかったセーブ・タイトル用の見せかけ・
    ///   削除済みスロット・マルチプレイのゲスト）では<b>そもそも出さない</b>。
    ///   出してしまうと「拾ったのに次の起動で戻っている」ことになる。
    ///
    /// ■ 置き場所
    ///
    /// ⚠️ 惑星ルートの子にしないこと。<see cref="PlanetDistantView"/> が遠景モード中に
    ///    惑星ルート配下の Behaviour を一括で止めるので、子にすると惑星間移動のたびに止まる。
    /// ⚠️ コライダーを付けないこと。建築配置レイ（距離無限）に当たると、その座標が
    ///    建築物のスナップ先として採用されてセーブに誤った配置が書き込まれる。
    ///    取得判定はレイではなく距離で行うので、コライダーは要らない。
    /// </summary>
    public class StarChipDrift : MonoBehaviour
    {
        [Header("参照")]
        [Tooltip("プレイヤー位置の基準。未設定なら Camera.main を使う。")]
        [SerializeField] Transform m_PlayerAnchor;

        [Tooltip("所持チップの持ち主。Assets/SOdata/SampleChara.asset を割り当てる。")]
        [SerializeField] CharaSO m_Character;

        [Tooltip("塊を組むチップのメッシュ。fbx_mdl_Chip の Mesh を割り当てる。")]
        [SerializeField] Mesh m_ChipMesh;

        [Tooltip("塊のマテリアル。発光させたいので専用のものを割り当てる。")]
        [SerializeField] Material m_ChipMaterial;

        [Header("惑星")]
        [SerializeField] Vector3 m_HomePlanetCenter = Vector3.zero;
        [Tooltip("カジノ惑星の中心。こちらのほうが近ければ『ホーム惑星に居ない』と判定する。")]
        [SerializeField] Vector3 m_CasinoPlanetCenter = new Vector3(250f, 0f, 0f);

        [Header("出現")]
        [Tooltip("出現間隔(分)。最小・最大。")]
        [SerializeField] Vector2 m_IntervalMinutes = new Vector2(15f, 30f);

        [Tooltip("出現時にプレイヤーからどれだけ離すか(度)。惑星中心から見た角度。")]
        [SerializeField] Vector2 m_SpawnAngleDeg = new Vector2(9f, 18f);

        [Tooltip("降りてくる高さ(m)。プレイヤーの高度からこれだけ上に湧いて降下する。")]
        [SerializeField] float m_DescendHeight = 70f;

        [Tooltip("降下にかける秒数。")]
        [SerializeField] float m_DescendSeconds = 22f;

        [Header("漂流")]
        [Tooltip("プレイヤーの方角へ寄ってくる速さ(度/秒)。速いと追いかけられているように見える。")]
        [SerializeField] float m_DriftDegPerSec = 0.32f;

        [Tooltip("上下の揺れ幅(m)と周期(秒)。")]
        [SerializeField] Vector2 m_BobAmplitudeAndPeriod = new Vector2(1.1f, 5.5f);

        [Tooltip("塊全体の回転速度(度/秒)。")]
        [SerializeField] float m_ClusterSpinDegPerSec = 14f;

        [Header("取得")]
        [Tooltip("カメラの何m前で止まってクリックを待つか。インタラクト距離(20m)より短くすること。")]
        [SerializeField] float m_StandoffDistance = 12f;

        [Tooltip("停止位置の許容半径の割合。この範囲に入ったら寄るのをやめる（視線に吸い付くのを防ぐ）。"
                 + "狙い点からの3次元距離なので、大きくすると視線の中心から横へずれた位置で止まる。"
                 + "0.22 で最大およそ12度。")]
        [Range(0.05f, 1f)] [SerializeField] float m_StandoffDeadZoneRatio = 0.22f;

        [Tooltip("停止位置をプレイヤーの高度からどれだけ下げてよいか（停止距離に対する割合）。"
                 + "0 にすると必ずプレイヤーと同じ高度以上に留まる。")]
        [Range(0f, 1f)] [SerializeField] float m_MaxDropBelowAnchorRatio = 0.25f;

        [Tooltip("狙い先の見下ろし角の上限（地平線との内積）。0.35 でおよそ 20 度。"
                 + "真下を向いたときに狙い点が足元へ落ちて、塊がカメラに張り付くのを防ぐ。")]
        [Range(0f, 1f)] [SerializeField] float m_MaxAimDownDot = 0.35f;

        [Tooltip("クリック判定に使う塊の当たり半径(m)。見た目の塊より少し大きめにして狙いやすくする。")]
        [SerializeField] float m_ClickRadius = 1.9f;

        [Header("見た目")]
        [Tooltip("塊を構成するチップの枚数。")]
        [Range(3, 40)] [SerializeField] int m_ChipCount = 11;

        [Tooltip("チップ 1 枚の差し渡し(m)。メッシュの元の大きさに関係なくこの寸法へ揃える。")]
        [SerializeField] float m_ChipSize = 0.62f;

        [Tooltip("塊の広がり(m)。")]
        [SerializeField] float m_ClusterRadius = 1.15f;

        CancellationTokenSource m_Cts;
        Transform m_Cluster;
        Transform[] m_Chips;
        float[] m_ChipPhase;
        Vector3[] m_ChipAxis;
        /// <summary>チップ 1 枚ごとの初期姿勢。毎フレームの回転はこれに掛ける。</summary>
        Quaternion[] m_ChipRest;

        /// <summary>漂流中の塊の額。0 なら塊は出ていない。</summary>
        int m_ActiveAmount;

        /// <summary>惑星中心から見た塊の方向。半径は <see cref="m_CurrentRadius"/> が持つ。</summary>
        Vector3 m_CurrentDir = Vector3.up;

        float m_CurrentRadius;

        /// <summary>降下の進み具合。1 で降下完了。</summary>
        float m_DescendT;

        float m_BobTime;

        /// <summary>
        /// 更新中の例外ログを 1 度だけに絞るための旗。
        /// ⚠️ <see cref="OnEnable"/> で必ず倒すこと。倒さないと、一度でも例外が出たあとは
        ///    有効化し直しても別原因の例外まで全部握り潰したままになる。
        /// </summary>
        bool m_TickErrorLogged;

        /// <summary>CharaSO 未設定の警告を 1 度だけに絞るための旗。取得判定は毎フレーム走るため。</summary>
        bool m_NoCharacterLogged;

        void OnEnable()
        {
            // 有効化のたびに警告の抑制を解く（前回の1回で以後ずっと無言になるのを防ぐ）
            m_TickErrorLogged = false;
            m_NoCharacterLogged = false;

            ResolveReferences();
            BuildCluster();
            HideCluster();

            m_Cts = CancellationTokenSource.CreateLinkedTokenSource(this.GetCancellationTokenOnDestroy());
            RunLoopAsync(m_Cts.Token).Forget();
        }

        void OnDisable()
        {
            m_Cts?.Cancel();
            m_Cts?.Dispose();
            m_Cts = null;

            HideCluster();
            m_ActiveAmount = 0;
        }

        void ResolveReferences()
        {
            if (m_PlayerAnchor == null && Camera.main != null)
                m_PlayerAnchor = Camera.main.transform;
        }

        // ---- 塊の組み立て ----

        void BuildCluster()
        {
            if (m_Cluster != null) return;

            if (m_ChipMesh == null || m_ChipMaterial == null)
            {
                Debug.LogError("[StarChipDrift] チップのメッシュかマテリアルが未設定です。漂流チップは出ません。");
                return;
            }

            var root = new GameObject("StarChipDriftCluster");
            root.transform.SetParent(transform, false);
            root.layer = gameObject.layer;
            m_Cluster = root.transform;

            // メッシュ本来の大きさに関係なく、いちばん長い辺が m_ChipSize になるよう揃える
            Vector3 meshSize = m_ChipMesh.bounds.size;
            float sourceExtent = Mathf.Max(0.0001f, Mathf.Max(meshSize.x, Mathf.Max(meshSize.y, meshSize.z)));
            float chipScale = m_ChipSize / sourceExtent;

            m_Chips = new Transform[m_ChipCount];
            m_ChipPhase = new float[m_ChipCount];
            m_ChipAxis = new Vector3[m_ChipCount];
            m_ChipRest = new Quaternion[m_ChipCount];

            for (int i = 0; i < m_ChipCount; i++)
            {
                var chip = new GameObject($"Chip{i:00}");
                chip.transform.SetParent(root.transform, false);
                chip.layer = root.layer;

                Quaternion rest = Random.rotationUniform;
                chip.transform.localPosition = Random.insideUnitSphere * m_ClusterRadius;
                chip.transform.localRotation = rest;
                chip.transform.localScale = Vector3.one * chipScale;
                m_ChipRest[i] = rest;

                var filter = chip.AddComponent<MeshFilter>();
                filter.sharedMesh = m_ChipMesh;

                var renderer = chip.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = m_ChipMaterial;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                renderer.lightProbeUsage = LightProbeUsage.Off;
                // 金属質なので反射は残す。切るとスカイボックスの映り込みが消えて
                // ただの平らな板になり、チップに見えなくなる
                renderer.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes;
                // ⚠️ 古いオクルージョンベイクで視点によって消えるのを避ける
                renderer.allowOcclusionWhenDynamic = false;

                m_Chips[i] = chip.transform;
                m_ChipPhase[i] = Random.Range(0f, Mathf.PI * 2f);
                m_ChipAxis[i] = Random.onUnitSphere;
            }
        }

        void ShowCluster()
        {
            if (m_Cluster != null && !m_Cluster.gameObject.activeSelf)
                m_Cluster.gameObject.SetActive(true);
        }

        void HideCluster()
        {
            if (m_Cluster != null && m_Cluster.gameObject.activeSelf)
                m_Cluster.gameObject.SetActive(false);
        }

        // ---- 本体のループ ----

        async UniTaskVoid RunLoopAsync(CancellationToken token)
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    await UniTask.Yield(PlayerLoopTiming.LastPostLateUpdate, token);

                    // ⚠️ ここで例外を通すと while ごと死に、以後このセッションでは
                    //    塊が空中に固まったまま二度と動かない（しかも無言）。
                    //    握り潰さずに 1 度だけログへ出して、ループ自体は生かす。
                    try
                    {
                        Tick(Time.deltaTime);
                    }
                    catch (Exception e)
                    {
                        if (!m_TickErrorLogged)
                        {
                            m_TickErrorLogged = true;
                            Debug.LogError($"[StarChipDrift] 更新中に例外が出ました（以後このログは出しません）: {e}");
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // 破棄・無効化時の正常終了
            }
        }

        void Tick(float deltaTime)
        {
            if (m_Cluster == null) return;

            if (!IsEligible())
            {
                // 状態（額・次回時刻）はセーブが持っているので、見た目だけ引っ込める。
                // 戻ってきたときは同じ額のまま、プレイヤーの近くへ降り直す。
                HideCluster();
                m_ActiveAmount = 0;
                return;
            }

            SaveManager save = SaveManager.Instance;

            if (m_ActiveAmount <= 0)
            {
                TryBeginDrift(save);
                if (m_ActiveAmount <= 0) return;
            }

            // 取得はプレイヤーのクリックから来る（UIcanvasCtrl.TryHandleStarChipDriftInteraction）。
            // ここでは寄せて揺らすだけで、勝手には拾わない。
            UpdateDrift(deltaTime);
        }

        /// <summary>塊を出してよい状況か。</summary>
        bool IsEligible()
        {
            SaveManager save = SaveManager.Instance;
            if (save == null || !save.CanTrackStarChipDrift) return false;

            // タイトル画面は惑星を眺めているだけの状態なので出さない
            if (UIcanvasCtrl.IsTitleScreenActive) return false;

            Transform anchor = ResolveAnchor();
            if (anchor == null) return false;

            // カジノ惑星に居るあいだは出さない
            float toHome = (anchor.position - m_HomePlanetCenter).sqrMagnitude;
            float toCasino = (anchor.position - m_CasinoPlanetCenter).sqrMagnitude;
            return toHome <= toCasino;
        }

        Transform ResolveAnchor()
        {
            if (m_PlayerAnchor != null) return m_PlayerAnchor;
            if (Camera.main != null) m_PlayerAnchor = Camera.main.transform;
            return m_PlayerAnchor;
        }

        /// <summary>セーブの状態を見て、必要なら抽選して塊を出す。</summary>
        void TryBeginDrift(SaveManager save)
        {
            long nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

            int saved = save.DriftingStarChipAmount;
            if (saved > 0)
            {
                // 前回の続き。額は引き直さない
                BeginDrift(saved);
                return;
            }

            long next = save.StarChipDriftNextSpawnUnix;
            if (next <= 0L)
            {
                save.SetStarChipDriftState(0, nowUnix + (long)NextIntervalSeconds());
                return;
            }

            if (nowUnix < next) return;

            // ⚠️ 抽選より先に「いま出せるか」を確かめる。書いてから湧かせるのに失敗すると、
            //    セーブ上は漂流中なのに画面には何も無い状態になる（次フレームで復帰はするが、
            //    「書いてから条件を検証する」順序自体が脆い）。
            if (!CanBeginDrift()) return;

            int amount = RollAmount();
            // ⚠️ 出した瞬間に書く。ここを拾うときへ後ろ倒しにすると額を引き直せる
            save.SetStarChipDriftState(amount, next);
            BeginDrift(amount);
        }

        /// <summary>いま塊を湧かせられるか（基準となるプレイヤー位置が取れているか）。</summary>
        bool CanBeginDrift()
        {
            Transform anchor = ResolveAnchor();
            if (anchor == null) return false;
            // 惑星中心と重なっていると湧かせる方角が決まらない
            return (anchor.position - m_HomePlanetCenter).sqrMagnitude >= 0.0001f;
        }

        void BeginDrift(int amount)
        {
            Transform anchor = ResolveAnchor();
            if (anchor == null) return;

            Vector3 offset = anchor.position - m_HomePlanetCenter;
            float radius = offset.magnitude;
            if (radius < 0.01f) return;

            Vector3 playerDir = offset / radius;

            // プレイヤーから少し離れた方角へ湧かせる
            Vector3 tiltAxis = Vector3.Cross(playerDir, Random.onUnitSphere);
            if (tiltAxis.sqrMagnitude < 1e-6f) tiltAxis = Vector3.Cross(playerDir, Vector3.up);
            tiltAxis.Normalize();

            float angle = Random.Range(m_SpawnAngleDeg.x, m_SpawnAngleDeg.y);
            m_CurrentDir = (Quaternion.AngleAxis(angle, tiltAxis) * playerDir).normalized;
            m_CurrentRadius = radius;
            m_DescendT = 0f;
            m_BobTime = 0f;
            m_ActiveAmount = amount;

            ShowCluster();
            ApplyClusterTransform();
        }

        void UpdateDrift(float deltaTime)
        {
            Transform anchor = ResolveAnchor();
            if (anchor == null) return;

            // ⚠️ 目標は「アンカーの位置」ではなく「アンカーの少し前」。
            //    ホーム惑星のカメラは惑星を見下ろす向きなので、カメラと同じ高度・同じ方角へ
            //    寄せると真後ろに止まって画面に入らない（実測: 距離 7.75m で screen.z が負）。
            //    クリックで拾う以上、止まる場所は必ず視界の中でなければならない。
            float standoff = Mathf.Max(0.5f, m_StandoffDistance);

            // ⚠️ 目標が求まらない異常時でも return しないこと。降下・揺れ・位置反映まで止まると
            //    塊がその場で固まる。求まらないときは「寄せる処理だけ」を飛ばす。
            Vector3 anchorOffset = anchor.position - m_HomePlanetCenter;
            float anchorRadius = anchorOffset.magnitude;

            if (anchorRadius >= 0.01f)
            {
                // ⚠️ 見下ろし角を制限してから伸ばす。真下を向いたまま伸ばすと狙い点が足元に落ち、
                //    下の高度クランプに引っ張り上げられた結果、塊がカメラの目の前（実測 1.22m）に
                //    張り付いて視界を塞ぐ。角度を先に寝かせておけば距離が保たれる。
                Vector3 localUp = anchorOffset / anchorRadius;
                Vector3 aimForward = ClampAimBelowHorizon(anchor, localUp, Mathf.Clamp01(m_MaxAimDownDot));

                Vector3 aimOffset = anchor.position + aimForward * standoff - m_HomePlanetCenter;
                float aimRadius = aimOffset.magnitude;
                if (aimRadius >= 0.01f)
                {
                    Vector3 desiredDir = aimOffset / aimRadius;

                    // ⚠️ 高度はプレイヤーの高度を基準にクランプする。カメラ前方をそのまま伸ばすと、
                    //    足元を見下ろしたときに目標が地表より下へ落ちて塊が地面へめり込む。
                    //    取得判定はレイと球の交差だけで地形を見ないので、埋まったまま拾える状態になる。
                    //    寄せ先をプレイヤー自身の半径にしていた頃は「地表より上」が暗黙の保証だった。
                    float minRadius = anchorRadius - standoff * Mathf.Max(0f, m_MaxDropBelowAnchorRatio);
                    float maxRadius = anchorRadius + standoff;
                    float desiredRadius = Mathf.Clamp(aimRadius, minRadius, maxRadius);

                    Vector3 desired = m_HomePlanetCenter + desiredDir * desiredRadius;

                    // 目標の近くまで来たら寄るのをやめる。やめないと視線を動かすたびに追いかけてきて、
                    // 画面の真ん中に貼り付いているように見える
                    float deadZone = standoff * Mathf.Clamp01(m_StandoffDeadZoneRatio);
                    bool approaching = m_Cluster == null
                                       || Vector3.Distance(m_Cluster.position, desired) > deadZone;

                    if (approaching)
                    {
                        // ゆっくり寄る。速いと追いかけられているように見える
                        float maxStep = m_DriftDegPerSec * deltaTime;
                        m_CurrentDir = Vector3.RotateTowards(
                            m_CurrentDir, desiredDir, maxStep * Mathf.Deg2Rad, 0f).normalized;

                        // 高度も合わせていく。手の届かない高さに取り残さないため
                        m_CurrentRadius = Mathf.Lerp(
                            m_CurrentRadius, desiredRadius, 1f - Mathf.Exp(-deltaTime * 0.35f));
                    }
                }
            }

            if (m_DescendSeconds > 0.0001f)
                m_DescendT = Mathf.Clamp01(m_DescendT + deltaTime / m_DescendSeconds);
            else
                m_DescendT = 1f;

            m_BobTime += deltaTime;
            ApplyClusterTransform();
        }

        void ApplyClusterTransform()
        {
            if (m_Cluster == null) return;

            // 降下中は上空から。SmoothStep で着地際を緩める
            float descend = Mathf.SmoothStep(m_DescendHeight, 0f, m_DescendT);

            float bobAmplitude = m_BobAmplitudeAndPeriod.x;
            float bobPeriod = Mathf.Max(0.01f, m_BobAmplitudeAndPeriod.y);
            float bob = Mathf.Sin(m_BobTime * Mathf.PI * 2f / bobPeriod) * bobAmplitude * m_DescendT;

            m_Cluster.position = m_HomePlanetCenter + m_CurrentDir * (m_CurrentRadius + descend + bob);

            // 惑星の外向きを軸にして塊ごと回す。接線が退化するのは軸が真上のときだけ
            Vector3 tangent = Vector3.Cross(m_CurrentDir, Vector3.up);
            if (tangent.sqrMagnitude < 1e-6f) tangent = Vector3.Cross(m_CurrentDir, Vector3.forward);
            tangent.Normalize();
            m_Cluster.rotation = Quaternion.AngleAxis(m_BobTime * m_ClusterSpinDegPerSec, m_CurrentDir)
                                 * Quaternion.LookRotation(tangent, m_CurrentDir);

            // チップ 1 枚ごとの回転。塊全体の回転だけだと硬く見える
            if (m_Chips == null) return;
            for (int i = 0; i < m_Chips.Length; i++)
            {
                Transform chip = m_Chips[i];
                if (chip == null) continue;
                float speed = 20f + 25f * Mathf.Abs(Mathf.Sin(m_ChipPhase[i]));
                chip.localRotation = Quaternion.AngleAxis(m_BobTime * speed, m_ChipAxis[i]) * m_ChipRest[i];
            }
        }

        /// <summary>
        /// 狙い先の向きを「地平線から下へ <paramref name="maxDownDot"/> まで」に寝かせる。
        /// 真下を向いていても、狙い点がプレイヤーの足元へ落ちないようにするための制限。
        /// </summary>
        static Vector3 ClampAimBelowHorizon(Transform anchor, Vector3 localUp, float maxDownDot)
        {
            Vector3 forward = anchor.forward;
            float downDot = Vector3.Dot(forward, -localUp);
            if (downDot <= maxDownDot) return forward;

            // 水平成分を取り出す。真下ちょうどだと潰れるので、順に別の軸へ逃がす
            Vector3 horizontal = Vector3.ProjectOnPlane(forward, localUp);
            if (horizontal.sqrMagnitude < 1e-6f) horizontal = Vector3.ProjectOnPlane(anchor.up, localUp);
            if (horizontal.sqrMagnitude < 1e-6f) horizontal = Vector3.ProjectOnPlane(anchor.right, localUp);
            if (horizontal.sqrMagnitude < 1e-6f) return forward;

            horizontal.Normalize();
            float horizontalScale = Mathf.Sqrt(Mathf.Max(0f, 1f - maxDownDot * maxDownDot));
            return (horizontal * horizontalScale - localUp * maxDownDot).normalized;
        }

        /// <summary>
        /// レイが塊に当たっているか。塊にコライダーは付いていないので、
        /// <see cref="Physics.Raycast"/> ではなくレイと球の交差で判定する。
        /// コライダーを付けてはいけない理由はクラスのコメントを参照。
        /// </summary>
        /// <param name="ray">スクリーン座標から作ったレイ。方向は正規化済みであること。</param>
        /// <param name="maxDistance">この距離より遠い塊は拾わせない。</param>
        public bool RaycastCluster(Ray ray, float maxDistance)
        {
            if (m_ActiveAmount <= 0) return false;
            if (m_Cluster == null || !m_Cluster.gameObject.activeInHierarchy) return false;

            float radius = Mathf.Max(0.05f, m_ClickRadius);
            Vector3 toCenter = m_Cluster.position - ray.origin;

            // 塊の中に居るときは無条件で当たり扱い（下の背面判定で落ちてしまうため）
            float distSqr = toCenter.sqrMagnitude;
            if (distSqr <= radius * radius) return true;

            float along = Vector3.Dot(toCenter, ray.direction);
            if (along < 0f) return false;              // 背後にある
            if (along > maxDistance) return false;     // 遠すぎる

            float perpSqr = distSqr - along * along;
            return perpSqr <= radius * radius;
        }

        /// <summary>
        /// プレイヤーのクリックで拾う。UI 側の入力処理から呼ぶ。
        /// 漂流中でない・書き込みが止まっているセッションでは何もしない。
        /// </summary>
        public void CollectByPlayer()
        {
            if (m_ActiveAmount <= 0) return;

            SaveManager save = SaveManager.Instance;
            if (save == null || !save.CanTrackStarChipDrift) return;

            Collect(save);
        }

        /// <summary>
        /// 塊を拾う。
        ///
        /// ⚠️ 順序に意味がある。「セーブの消し込み → チップ加算 → 演出」の順で、逆にしてはいけない。
        ///    先にチップを足してからセーブを消しに行くと、そのあいだで例外が飛んだときに
        ///    <b>チップだけ増えてセーブには漂流中のまま残る</b>。次の起動で同じ塊がもう一度出て、
        ///    同じ額をいくらでも複製できる。
        ///
        ///    逆順にすると「消し込みは済んだのに加算前に落ちる」＝取りこぼしになるが、
        ///    通貨では<b>複製のほうが取りこぼしより悪い</b>。複製は再現手順が立つと残高が
        ///    恒久的に壊れるのに対し、取りこぼしは一度きりの損で済む。だからこの順にしてある。
        ///    消し込みと加算のあいだに挟まっているのは <see cref="CharaSO.StarChip"/> への代入だけで、
        ///    例外を投げうる呼び出しは演出（SE・HUD）として全部あとへ寄せてある。
        /// </summary>
        void Collect(SaveManager save)
        {
            int amount = m_ActiveAmount;
            if (amount <= 0) return;

            if (m_Character == null)
            {
                // 加算先が無いのに消し込むと、拾った額が無言で消える。塊は残したまま止める。
                // 取得判定は毎フレーム走るのでログは 1 度だけにする
                if (!m_NoCharacterLogged)
                {
                    m_NoCharacterLogged = true;
                    Debug.LogError("[StarChipDrift] チップの持ち主(CharaSO)が未設定のため取得できません。"
                                   + "塊はそのまま残します。（以後このログは出しません）");
                }
                return;
            }

            long nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

            // 1) 先に「もう漂流していない」を確定させる。額の 0 と次回時刻は同時に書く
            //    （片方だけだと拾った直後に同じ塊が出直す）
            m_ActiveAmount = 0;
            HideCluster();
            save.SetStarChipDriftState(0, nowUnix + (long)NextIntervalSeconds());

            // 2) チップを足す。CharaSO のセッターがダーティ化まで済ませる
            m_Character.StarChip += amount;

            // 3) 演出。ここで何が起きても 1) と 2) は確定済み
            AudioManager.Instance?.PlaySE(SeType.MiningComplete);
            // HUD のカウントアップと「+N」ポップアップはここから出る
            CameraManager.Instance?.UICanvasCtrl?.ApplyChipsHeldUI();
        }

        float NextIntervalSeconds()
        {
            float lo = Mathf.Max(0.1f, Mathf.Min(m_IntervalMinutes.x, m_IntervalMinutes.y));
            float hi = Mathf.Max(lo, Mathf.Max(m_IntervalMinutes.x, m_IntervalMinutes.y));
            return Random.Range(lo, hi) * 60f;
        }

        /// <summary>
        /// 塊の額。100〜2000 のランダムだが低額寄りに重みを付ける。
        /// 一様乱数だと平均 1050 になり「拾うだけで稼げる」印象が出るため。
        /// 期待値はおよそ 480。
        /// </summary>
        static int RollAmount()
        {
            float u = Random.value;
            int raw;
            if (u < 0.70f) raw = Random.Range(100, 501);
            else if (u < 0.93f) raw = Random.Range(500, 1001);
            else if (u < 0.985f) raw = Random.Range(1000, 1501);
            else raw = Random.Range(1500, 2001);

            // 端数があると拾った実感が薄いので 50 刻みに丸める
            int rounded = Mathf.RoundToInt(raw / 50f) * 50;
            return Mathf.Clamp(rounded, 100, 2000);
        }

        // ---- デバッグ用 ----

        /// <summary>待ち時間を無視して今すぐ塊を出す。既に出ているときは何もしない。</summary>
        public void DebugSpawnNow()
        {
            SaveManager save = SaveManager.Instance;
            if (save == null || !save.CanTrackStarChipDrift) return;
            if (m_ActiveAmount > 0) return;

            int amount = save.DriftingStarChipAmount;
            if (amount <= 0)
            {
                amount = RollAmount();
                save.SetStarChipDriftState(amount, save.StarChipDriftNextSpawnUnix);
            }
            BeginDrift(amount);
        }

        /// <summary>いま漂流中の額。0 なら出ていない。プロンプトの表示額にも使う。</summary>
        public int ActiveAmount => m_ActiveAmount;

        /// <summary>いま漂流中の塊のワールド座標（デバッグ・検証用）。</summary>
        public Vector3 ClusterPosition => m_Cluster != null ? m_Cluster.position : Vector3.zero;
    }
}
