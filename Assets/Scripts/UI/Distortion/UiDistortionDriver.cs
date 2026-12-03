using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace SpaceCasino.UI.Distortion
{
    /// <summary>
    /// UI の歪みの強さを、登録されている対象へ配る。シーンに1つだけ置く。
    ///
    /// 強さは常に一定で、惑星の緑化段階では変わらない。
    /// カジノ惑星に滞在しているあいだだけ歪ませない。
    /// </summary>
    [DisallowMultipleComponent]
    public class UiDistortionDriver : MonoBehaviour
    {
        [SerializeField, Tooltip("歪みの設定。Play 中に触ると即座に反映される")]
        UiDistortionProfileSO m_Profile;

        [SerializeField, Tooltip("カジノ惑星の滞在判定に使う。未設定なら実行時に探す")]
        UIcanvasCtrl m_UIcanvasCtrl;

        [SerializeField, Range(0.016f, 0.2f), Tooltip("歪みを更新する間隔（秒）")]
        float m_UpdateInterval = 0.033f;

        /// <summary>いま有効な設定。ミニマップ側が同じ値を使うために公開する</summary>
        public static UiDistortionProfileSO ActiveProfile { get; private set; }

        /// <summary>種類の重みを掛ける前の、現在の歪みの強さ</summary>
        public static float CurrentStrength { get; private set; }

        /// <summary>歪みのアニメーション時刻。ミニマップ側と揃えるために共有する</summary>
        public static float CurrentTime { get; private set; }

        /// <summary>
        /// ⚠️ ドメインリロードを切っていると static がプレイをまたいで残る。起動のたびに初期化する。
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            s_Owner = null;
            ActiveProfile = null;
            CurrentStrength = 0f;
            CurrentTime = 0f;
        }

        /// <summary>
        /// static を書き換えてよい唯一のドライバ。
        /// ⚠️ 2つ目が現れると、設定も段階もカジノ判定も tick ごとに奪い合って値が暴れる。
        ///    そのため後から有効になった方は自分を無効化する。
        /// </summary>
        static UiDistortionDriver s_Owner;

        /// <summary>指定した種類に対する実効の強さ。ミニマップ盤面の歪み量にも使う</summary>
        public static float GetKindStrength(UiDistortionKind kind)
        {
            if (ActiveProfile == null) return 0f;
            return CurrentStrength * ActiveProfile.GetWeight(kind);
        }

        float m_Strength;
        float m_LastTickTime;
        bool m_WarnedDuplicate;
        CancellationTokenSource m_Cts;

        void OnEnable()
        {
            m_LastTickTime = Time.unscaledTime;
            m_Cts = CancellationTokenSource.CreateLinkedTokenSource(this.GetCancellationTokenOnDestroy());
            RunAsync(m_Cts.Token).Forget();
        }

        void OnDisable()
        {
            // ⚠️ ループの停止は所有者かどうかに関係なく行う（所有権の判定より先に書くこと）
            if (m_Cts != null)
            {
                m_Cts.Cancel();
                m_Cts.Dispose();
                m_Cts = null;
            }

            if (s_Owner != this) return;

            // 歪ませたまま止まらないよう、対象を元へ戻してから降りる
            m_Strength = 0f;
            CurrentStrength = 0f;
            ApplyToTargets(0f);

            ActiveProfile = null;

            // 所有権を空ける。別のドライバが居れば次の tick で引き継ぐ
            s_Owner = null;
        }

        async UniTaskVoid RunAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                Tick();

                try
                {
                    await UniTask.Delay(
                        TimeSpan.FromSeconds(m_UpdateInterval),
                        DelayType.UnscaledDeltaTime,
                        PlayerLoopTiming.Update,
                        token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }

        void Tick()
        {
            // 所有者だけが static と対象を触る。空いていれば引き継ぐので、
            // 先に動いていたドライバが降りても歪みが止まったままにはならない
            if (s_Owner == null) s_Owner = this;
            if (s_Owner != this)
            {
                if (!m_WarnedDuplicate)
                {
                    m_WarnedDuplicate = true;
                    Debug.LogWarning("[UI歪み] ドライバが複数あります。先に動いている方だけが有効です: " + name, this);
                }

                return;
            }

            float now = Time.unscaledTime;
            float deltaTime = Mathf.Max(0f, now - m_LastTickTime);
            m_LastTickTime = now;

            ActiveProfile = m_Profile;
            CurrentTime = now;

            if (m_Profile == null)
            {
                // 設定が外れたら歪みを解いてから止まる（掛けっぱなしで固まらせない）
                CurrentStrength = 0f;
                m_Strength = 0f;
                ApplyToTargets(0f);
                return;
            }

            bool gated = IsAtCasinoPlanet();
            float target = gated ? 0f : m_Profile.Strength;

            // 切り替え秒数が 0 なら即座に、そうでなければその秒数をかけて移す。
            // ⚠️ カジノ惑星では秒数に関係なく即 0 にする。じわじわ戻すと
            //    「カジノ惑星では歪ませない」という約束が到着後しばらく破れる
            if (!gated && m_Profile.TransitionSeconds > 0.0001f)
            {
                float step = deltaTime / m_Profile.TransitionSeconds;
                m_Strength = Mathf.MoveTowards(m_Strength, target, step);
            }
            else
            {
                m_Strength = target;
            }

            CurrentStrength = m_Strength;
            ApplyToTargets(m_Strength);
        }

        bool IsAtCasinoPlanet()
        {
            if (m_UIcanvasCtrl == null)
                m_UIcanvasCtrl = FindFirstObjectByType<UIcanvasCtrl>(FindObjectsInactive.Include);

            return m_UIcanvasCtrl != null && m_UIcanvasCtrl.IsAtCasinoPlanet;
        }

        /// <summary>
        /// 全対象へ強さを配る。設定が無いときも「解除」を配れるよう、profile の有無で早期 return しない。
        /// </summary>
        void ApplyToTargets(float strength)
        {
            IReadOnlyList<UiDistortionTarget> targets = UiDistortionTarget.Active;
            for (int i = 0; i < targets.Count; i++)
            {
                UiDistortionTarget target = targets[i];
                if (target == null) continue;

                float weighted = m_Profile != null ? strength * m_Profile.GetWeight(target.Kind) : 0f;
                target.Apply(weighted, CurrentTime, m_Profile);
            }
        }
    }
}
