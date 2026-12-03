using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace SpaceCasino.PlanetEnvironment
{
    /// <summary>
    /// 滞在していない惑星を「遠景モード」で空へ残すための切替器。
    ///
    /// 従来は出発元の惑星ルートを SetActive(false) して軽量化していたが、それだと隣の惑星が
    /// 空から消えてしまう。ここが作るのは「描画される以外は SetActive(false) と同じだけ死んでいる」状態:
    ///
    ///   - 配下の <see cref="Behaviour"/> をすべて無効化する（MonoBehaviour・VisualEffect・Animator・
    ///     AudioSource・Camera・Canvas・DecalProjector などが一括で止まる）
    ///   - <see cref="Collider"/> を無効化し、<see cref="Rigidbody"/> を isKinematic にする
    ///   - 再生中の <see cref="ParticleSystem"/> を一時停止する
    ///   - Renderer の描画は残し、影を落とす機能だけ止める
    ///   - LODGroup / Transform は触らない ＝ 惑星の形と色は残る
    ///
    /// ⚠️ 「見た目がそのまま残る」わけではない。次のものは Behaviour なので止まり、遠景では消える:
    ///    VisualEffect・DecalProjector・Canvas・ReflectionProbe に加えて、
    ///    <see cref="BuildObjectBrgRenderer"/> と（keepScatter=false のとき）<see cref="EnvScatterRenderer"/>。
    ///    後ろの2つは BRG で描いているので、止めると建築物・草・樹・クリスタルが丸ごと消え、
    ///    惑星は地形の球だけになる（実体の Renderer は BRG 登録時に無効化されており、
    ///    BuildObjectBrgRenderer.Teardown は元に戻さないため）。
    ///    ホーム惑星はカジノ惑星の縁からしか見えないのでこれを受け入れている（2026-08-12 の方針）。
    ///
    /// ⚠️ Collider を止めるのは軽量化のためではない。止めないと、ホーム惑星の建築配置レイ
    ///    （UIcanvasCtrl.BuildMode の Physics.Raycast は距離無限・Layer 0）が 250m 先の
    ///    カジノ惑星に当たり、プレビューが飛んでセーブへ誤った配置が書き込まれる。
    ///
    /// ⚠️ <see cref="Light"/> だけは意図的に残している（街灯の光点を遠景でも見せるという方針）。
    ///    消し忘れではない。方針を変えるならここのコメントごと変えること。
    ///
    /// ⚠️ 止める範囲を狭めるときは「250m 先から見えるか」ではなく「止めたら何が動き続けるか」で
    ///    判断すること。MonoBehaviour だけを止めていた初版は、コライダー・剛体・パーティクルが
    ///    生き残って実害を出した。
    ///
    /// 惑星ルートへ実行時に AddComponent されるため、シーンへの手動配置は要らない。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PlanetDistantView : MonoBehaviour
    {
        // ⚠️ 復元表は [SerializeField] で持つ。Play Mode 中に再コンパイルするとドメインリロードで
        //    非シリアライズのフィールドは消えるが、シーン側の enabled = false は残る。
        //    表が消えると解除しても何も戻らず、惑星が死んだままになる。

        // ⚠️ [HideInInspector] は必須。惑星ルートを選ぶと Inspector が1万件超のオブジェクト
        //    フィールドを描画しようとしてエディタが固まる（この機能を確かめる一番自然な操作がそれ）。
        [HideInInspector, SerializeField] List<Behaviour> m_Behaviours = new List<Behaviour>();
        [HideInInspector, SerializeField] List<bool> m_BehaviourWasEnabled = new List<bool>();

        [HideInInspector, SerializeField] List<Collider> m_Colliders = new List<Collider>();
        [HideInInspector, SerializeField] List<bool> m_ColliderWasEnabled = new List<bool>();

        [HideInInspector, SerializeField] List<Rigidbody> m_Rigidbodies = new List<Rigidbody>();
        [HideInInspector, SerializeField] List<bool> m_RigidbodyWasKinematic = new List<bool>();

        [HideInInspector, SerializeField] List<ParticleSystem> m_Particles = new List<ParticleSystem>();
        [HideInInspector, SerializeField] List<bool> m_ParticleWasPlaying = new List<bool>();

        [HideInInspector, SerializeField] List<Renderer> m_Renderers = new List<Renderer>();
        [HideInInspector, SerializeField] List<ShadowCastingMode> m_ShadowWasMode = new List<ShadowCastingMode>();

        [HideInInspector, SerializeField] bool m_IsDistant;

        // 走査用の使い回しバッファ（惑星ごとに1万件規模を走るのでアロケーションを避ける）
        readonly List<Behaviour> m_BehaviourBuffer = new List<Behaviour>();
        readonly List<Collider> m_ColliderBuffer = new List<Collider>();
        readonly List<Rigidbody> m_RigidbodyBuffer = new List<Rigidbody>();
        readonly List<ParticleSystem> m_ParticleBuffer = new List<ParticleSystem>();
        readonly List<Renderer> m_RendererBuffer = new List<Renderer>();

        /// <summary>いま遠景モードか。</summary>
        public bool IsDistant => m_IsDistant;

        /// <summary>遠景モードで記録している Behaviour の数（検証用）。</summary>
        public int RecordedBehaviourCount => m_Behaviours.Count;

        /// <summary>遠景モードで記録している Collider の数（検証用）。</summary>
        public int RecordedColliderCount => m_Colliders.Count;

        /// <summary>惑星ルートの切替器を取得する。無ければ付ける。</summary>
        public static PlanetDistantView Attach(GameObject planetRoot)
        {
            if (planetRoot == null) return null;

            if (!planetRoot.TryGetComponent(out PlanetDistantView view))
                view = planetRoot.AddComponent<PlanetDistantView>();

            return view;
        }

        /// <summary>惑星が遠景モードなら解除する。切替器が付いていなければ何もしない。</summary>
        public static void ExitIfDistant(GameObject planetRoot)
        {
            if (planetRoot == null) return;

            if (planetRoot.TryGetComponent(out PlanetDistantView view))
                view.ExitDistantMode();
        }

        /// <summary>惑星が遠景モードか。切替器が付いていなければ false。</summary>
        public static bool IsInDistantMode(GameObject planetRoot)
        {
            if (planetRoot == null) return false;

            return planetRoot.TryGetComponent(out PlanetDistantView view) && view.IsDistant;
        }

        /// <summary>
        /// 遠景モードへ入る。配下の挙動と物理を止め、描画だけを残す。
        /// </summary>
        /// <param name="keepScatter">
        /// 散布物（草・樹・クリスタル）の <see cref="EnvScatterRenderer"/> を動かし続けるか。
        /// EnvScatterRenderer は OnDisable で BRG バッチを破棄するため、止めると植生が丸ごと消える。
        /// 遠景でも緑が見える惑星（カジノ惑星）では true にする。
        /// </param>
        public void EnterDistantMode(bool keepScatter)
        {
            if (m_IsDistant) return;

            // ⚠️ フラグは走査より先に立てる。途中で例外が出ても、そこまでに記録したぶんを
            //    ExitDistantMode が戻せるようにするため。後で立てると「半分止まったまま
            //    解除できない惑星」ができる。
            m_IsDistant = true;

            ClearRecords();

            try
            {
                CollectBehaviours(keepScatter);
                CollectColliders();
                CollectRigidbodies();
                CollectParticles();
                CollectRenderers();

                // ⚠️ 記録が全部終わってから止める。止めながら記録すると、先に止めた側の
                //    OnDisable が後続を無効化してしまい、それを「元から無効」と誤認して
                //    記録から漏らす。実測: ホーム惑星の HomePlanetSandstorm が子の
                //    HomePlanetSandstorm_VFX / HomePlanetDustShell_VFX を落とし、
                //    往復後に砂嵐が消えたままになった（2026-08-12）。
                ApplyDistantState();
            }
            catch (Exception e)
            {
                // 惑星間移動の途中なので、ここで投げると到着処理が丸ごと飛ぶ。
                // 記録済みのぶんは ExitDistantMode で戻せるので、記録して先へ進める。
                Debug.LogError($"[PlanetDistantView] {name} の遠景モード切替が中断した: {e}");
            }
        }

        /// <summary>遠景モードを解除し、記録しておいた状態へ厳密に戻す。</summary>
        public void ExitDistantMode()
        {
            if (!m_IsDistant) return;

            // ⚠️ 「有効化する」ではなく「記録した値を書き戻す」。元から無効だったものを
            //    有効にしてしまうと、遠景モードが状態を作り変えたことになる。
            //    破棄済みは Unity の偽 null 判定（== null）で黙って飛ばす。
            //
            // ⚠️ さらに「自分が書いた値のままなら」戻す。遠景モード中に別のコードが値を変えたなら、
            //    そちらが最新なので触らない。旧実装（SetActive での停止）は enabled を書き換え
            //    なかったので、停止中の変更はそのまま生き残っていた。無条件に書き戻すとその変更を
            //    巻き戻すことになり、たとえば掴み中の建築物のコライダーを
            //    PlanetCtrl.ClearAllGrabbedPlacedObjects が戻したぶんを潰して、
            //    すり抜けられる建築物を永久に残す。
            //
            // ⚠️ 戻す順序は「物理 → Behaviour」。behaviour.enabled = true はその場で同期的に
            //    OnEnable を呼ぶので、Behaviour を先に戻すと、その OnEnable が
            //    「コライダー全滅・剛体が全部キネマティック」の惑星を見ることになる。
            //    経路探索の障害物スキャンのように OnEnable から物理を叩くものが、
            //    何も当たらない結果を掴んで焼き込んでしまう。
            for (int i = 0; i < m_Particles.Count; i++)
            {
                ParticleSystem particles = m_Particles[i];
                if (particles == null || !m_ParticleWasPlaying[i]) continue;

                // 遠景モード中に別のコードが再生し直していたら触らない
                if (!particles.isPaused) continue;

                // 非アクティブな GameObject では Play() できない（非表示化と併用する経路がある）
                if (!particles.gameObject.activeInHierarchy) continue;

                particles.Play(withChildren: false);
            }

            for (int i = 0; i < m_Rigidbodies.Count; i++)
            {
                Rigidbody body = m_Rigidbodies[i];
                if (body == null || !body.isKinematic) continue;

                body.isKinematic = m_RigidbodyWasKinematic[i];
            }

            for (int i = 0; i < m_Colliders.Count; i++)
            {
                Collider collider = m_Colliders[i];
                if (collider == null || collider.enabled) continue;

                collider.enabled = m_ColliderWasEnabled[i];
            }

            for (int i = 0; i < m_Renderers.Count; i++)
            {
                Renderer renderer = m_Renderers[i];
                if (renderer != null && renderer.shadowCastingMode == ShadowCastingMode.Off)
                    renderer.shadowCastingMode = m_ShadowWasMode[i];
            }

            for (int i = 0; i < m_Behaviours.Count; i++)
            {
                Behaviour behaviour = m_Behaviours[i];
                if (behaviour == null || behaviour.enabled) continue;

                behaviour.enabled = m_BehaviourWasEnabled[i];
            }

            ClearRecords();
            m_IsDistant = false;
        }

        void ClearRecords()
        {
            m_Behaviours.Clear();
            m_BehaviourWasEnabled.Clear();
            m_Colliders.Clear();
            m_ColliderWasEnabled.Clear();
            m_Rigidbodies.Clear();
            m_RigidbodyWasKinematic.Clear();
            m_Particles.Clear();
            m_ParticleWasPlaying.Clear();
            m_Renderers.Clear();
            m_ShadowWasMode.Clear();
        }

        /// <summary>
        /// 止める対象の Behaviour を控える。Renderer / LODGroup は Behaviour ではないので対象外。
        /// </summary>
        void CollectBehaviours(bool keepScatter)
        {
            GetComponentsInChildren(true, m_BehaviourBuffer);

            for (int i = 0; i < m_BehaviourBuffer.Count; i++)
            {
                Behaviour behaviour = m_BehaviourBuffer[i];

                // 自分自身を止めると解除できなくなる
                if (behaviour == null || ReferenceEquals(behaviour, this)) continue;

                // 街灯の光点は遠景でも見せる方針なので Light は残す（上のクラスコメント参照）
                if (behaviour is Light) continue;

                // 両惑星を照らす制御器はホーム惑星から離れても動かし続ける。
                if (behaviour is HomePlanet.HomePlanetUniformLight) continue;

                if (keepScatter && behaviour is EnvScatterRenderer) continue;

                m_Behaviours.Add(behaviour);
                m_BehaviourWasEnabled.Add(behaviour.enabled);
            }

            m_BehaviourBuffer.Clear();
        }

        /// <summary>
        /// 止める対象の Collider を控える。これを飛ばすと、別の惑星から撃たれたレイが空の惑星に当たる。
        /// </summary>
        void CollectColliders()
        {
            GetComponentsInChildren(true, m_ColliderBuffer);

            for (int i = 0; i < m_ColliderBuffer.Count; i++)
            {
                Collider collider = m_ColliderBuffer[i];
                if (collider == null) continue;

                m_Colliders.Add(collider);
                m_ColliderWasEnabled.Add(collider.enabled);
            }

            m_ColliderBuffer.Clear();
        }

        /// <summary>
        /// 止める対象の Rigidbody を控える。Rigidbody は Behaviour ではないので Behaviour の走査に
        /// 掛からず、放置すると卓のサイコロやルーレット球が誰も見ていない惑星で落下し続ける。
        /// </summary>
        void CollectRigidbodies()
        {
            GetComponentsInChildren(true, m_RigidbodyBuffer);

            for (int i = 0; i < m_RigidbodyBuffer.Count; i++)
            {
                Rigidbody body = m_RigidbodyBuffer[i];
                if (body == null) continue;

                m_Rigidbodies.Add(body);
                m_RigidbodyWasKinematic.Add(body.isKinematic);
            }

            m_RigidbodyBuffer.Clear();
        }

        /// <summary>止める対象の ParticleSystem を控える。こちらも Behaviour ではない。</summary>
        void CollectParticles()
        {
            GetComponentsInChildren(true, m_ParticleBuffer);

            for (int i = 0; i < m_ParticleBuffer.Count; i++)
            {
                ParticleSystem particles = m_ParticleBuffer[i];
                if (particles == null) continue;

                m_Particles.Add(particles);
                m_ParticleWasPlaying.Add(particles.isPlaying);
            }

            m_ParticleBuffer.Clear();
        }

        /// <summary>遠景でも物体の描画は残し、落ち影だけ止める対象を控える。</summary>
        void CollectRenderers()
        {
            GetComponentsInChildren(true, m_RendererBuffer);

            for (int i = 0; i < m_RendererBuffer.Count; i++)
            {
                Renderer renderer = m_RendererBuffer[i];
                if (renderer == null) continue;

                // 照明制御器の非同期初期化より先に遠景へ入る場合でも、地形は恒久的に影なし。
                // 復帰表へ記録すると初回到着時に古い On を戻してしまう。
                if (HomePlanet.HomePlanetUniformLight.IsPlanetTerrain(renderer))
                {
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                    continue;
                }
                if (renderer.shadowCastingMode == ShadowCastingMode.Off) continue;

                m_Renderers.Add(renderer);
                m_ShadowWasMode.Add(renderer.shadowCastingMode);
            }

            m_RendererBuffer.Clear();
        }

        /// <summary>控えた対象を実際に止める。記録が全部終わってから呼ぶこと。</summary>
        void ApplyDistantState()
        {
            for (int i = 0; i < m_Renderers.Count; i++)
            {
                Renderer renderer = m_Renderers[i];
                if (renderer != null) renderer.shadowCastingMode = ShadowCastingMode.Off;
            }

            for (int i = 0; i < m_Behaviours.Count; i++)
            {
                Behaviour behaviour = m_Behaviours[i];
                if (behaviour != null) behaviour.enabled = false;
            }

            for (int i = 0; i < m_Colliders.Count; i++)
            {
                Collider collider = m_Colliders[i];
                if (collider != null) collider.enabled = false;
            }

            for (int i = 0; i < m_Rigidbodies.Count; i++)
            {
                Rigidbody body = m_Rigidbodies[i];
                if (body != null) body.isKinematic = true;
            }

            for (int i = 0; i < m_Particles.Count; i++)
            {
                ParticleSystem particles = m_Particles[i];
                if (particles == null || !m_ParticleWasPlaying[i]) continue;

                particles.Pause(withChildren: false);
            }
        }
    }
}
