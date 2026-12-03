using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace SpaceCasino.UI.Distortion
{
    /// <summary>
    /// 歪ませたい UI へ付けるコンポーネント。付けたものだけが歪む（opt-in）。
    ///
    /// 歪みは**実行時に差し込む入れ物（ラッパー）**の回転・伸縮・ずれで表す。
    /// 対象そのものの RectTransform は一切触らない。
    /// ⚠️ 対象を直接動かすと、DOTween でスライドさせている HUD やダイアログの
    ///    移動先を上書きしてしまう。ラッパーを噛ませるのはそれを避けるため。
    ///
    /// ラッパーは親の矩形にぴったり重ね、**中心（pivot）だけを対象の中心へ寄せる**。
    /// こうすると回転・伸縮が対象自身の中心で起き、画面中心を軸に振り回されない。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RectTransform))]
    public class UiDistortionTarget : MonoBehaviour
    {
        [SerializeField, Tooltip("歪みの分類。倍率は UiDistortionProfileSO の種類ごとの重みで決まる")]
        UiDistortionKind m_Kind = UiDistortionKind.Hud;

        [SerializeField, Range(0f, 3f), Tooltip("この対象だけの追加倍率")]
        float m_Multiplier = 1f;

        public UiDistortionKind Kind => m_Kind;

        static readonly List<UiDistortionTarget> s_Active = new List<UiDistortionTarget>();

        /// <summary>有効な対象の一覧（読み取り専用）</summary>
        public static IReadOnlyList<UiDistortionTarget> Active => s_Active;

        /// <summary>
        /// ⚠️ ドメインリロードを切っていると static がプレイをまたいで残るので、起動のたびに空にする。
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => s_Active.Clear();

        RectTransform m_Self;
        RectTransform m_Wrapper;
        bool m_WrapFailed;
        float m_Seed;

        /// <summary>自分から親へ向かって並んだ CanvasGroup。F11 で隠れているかの判定に使う</summary>
        CanvasGroup[] m_CanvasGroups;

        /// <summary>配下に RectMask2D があるか。あるときは回転・伸縮を諦めてずれだけにする</summary>
        bool m_HasRectMask;

        /// <summary>いまラッパーに歪みが入っているか。入っていないときに書き戻さないための記録</summary>
        bool m_Applied;

        void Awake()
        {
            m_Self = (RectTransform)transform;

            // 対象ごとに揺れの位相をずらす。全部が同じ動きをすると画面全体が一枚板に見える
            m_Seed = Mathf.Abs(GetInstanceID() % 997) * 0.37f;

            RefreshCaches();
        }

        void OnEnable()
        {
            // 無効なあいだに親を移された・子が増えた場合に備えて取り直す
            RefreshCaches();
            s_Active.Add(this);
        }

        /// <summary>
        /// 可視判定とマスク判定に使う参照を取り直す。
        /// 毎tick 走査すると子階層を毎回歩くことになるので、有効化と休止からの復帰でだけ行う。
        ///
        /// 歪ませている最中に子へ RectMask2D を足したり、親に CanvasGroup を足したりする場合は、
        /// **足した側からこれを呼ぶこと**（そこまで自動では追わない）。
        /// </summary>
        public void RefreshCaches()
        {
            m_CanvasGroups = GetComponentsInParent<CanvasGroup>(true);

            // ⚠️ RectMask2D の切り抜きは画面軸に沿った矩形で行われ、親の回転には追従しない。
            //    回すと中身が斜めにずれた矩形で切られて欠けるので、その対象はずらすだけにする。
            m_HasRectMask = GetComponentInChildren<RectMask2D>(true) != null;
        }

        void OnDisable()
        {
            // ⚠️ 無効になると誰も解除を配れなくなる。歪めたまま隠れて、再表示で
            //    傾いたまま出てくることがあるので、ここで必ず戻しておく
            ResetWrapper();
            s_Active.Remove(this);
        }

        void OnDestroy()
        {
            // 対象が消えたら空のラッパーだけが残らないように畳む
            if (m_Wrapper != null && m_Wrapper.childCount <= 1)
                Destroy(m_Wrapper.gameObject);
        }

        /// <summary>
        /// 歪みを適用する。strength が 0 以下なら元の状態へ戻す。
        /// </summary>
        /// <param name="strength">歪みの強さ（0〜1 目安）。種類の重みは呼び出し側で掛けておく</param>
        /// <param name="time">アニメーション時刻（秒）</param>
        /// <param name="profile">最大値と速さの設定</param>
        public void Apply(float strength, float time, UiDistortionProfileSO profile)
        {
            strength *= m_Multiplier;

            // ⚠️ 設定が外れているときも「歪みを解く」だけは必ず通すこと。
            //    ここで即 return すると、適用済みの回転・伸縮が画面に残ったまま固まる
            if (profile == null || strength <= 0.0001f)
            {
                ResetWrapper();
                return;
            }

            // ラッパーを作れないと分かっている対象は、ここで打ち切る
            // （階層探索を毎tick 走らせても結果は変わらない）
            if (m_WrapFailed) return;

            // F11 の一括非表示やカジノ卓プレイ中は alpha が 0 になる。見えていないものを
            // 毎tick 動かすと、無駄に Canvas のリビルドを起こし続けることになる
            if (GetEffectiveAlpha() <= 0.01f)
            {
                ResetWrapper();
                return;
            }

            // ⚠️ 参照の取り直しは「実際に歪ませる直前」だけにする。可視判定より前に置くと、
            //    隠れているあいだも毎tick 階層を歩くことになる
            if (!m_Applied) RefreshCaches();

            if (!EnsureWrapper()) return;

            Vector2 wrapperSize = m_Wrapper.rect.size;
            if (wrapperSize.x <= 0f || wrapperSize.y <= 0f) return;

            // ラッパーの中心を対象の中心へ合わせる。
            // ⚠️ Transform を経由して測ると、ラッパー自身の回転・伸縮が測定値に混ざって
            //    毎フレーム中心がずれていく。レイアウトの値だけから求めること。
            Vector2 anchorCenter = Vector2.Scale(
                wrapperSize, (m_Self.anchorMin + m_Self.anchorMax) * 0.5f - new Vector2(0.5f, 0.5f));
            Vector2 pivotFix = Vector2.Scale(m_Self.rect.size, new Vector2(0.5f, 0.5f) - m_Self.pivot);
            Vector2 childCenter = anchorCenter + m_Self.anchoredPosition + pivotFix;

            m_Wrapper.pivot = new Vector2(
                0.5f + childCenter.x / wrapperSize.x,
                0.5f + childCenter.y / wrapperSize.y);

            float t = time * profile.NoiseSpeed;

            // RectMask2D を含む対象は回転・伸縮を入れない（切り抜きが追従せず中身が欠ける）
            float rotation = m_HasRectMask ? 0f : Noise(t, 0.0f) * profile.MaxRotationDegrees * strength;
            float scaleX = m_HasRectMask ? 1f : 1f + Noise(t, 3.1f) * profile.MaxScaleDelta * strength;
            float scaleY = m_HasRectMask ? 1f : 1f + Noise(t, 6.2f) * profile.MaxScaleDelta * strength;
            Vector2 offset = new Vector2(Noise(t, 9.3f), Noise(t, 12.4f))
                * (profile.MaxOffsetPixels * strength);

            m_Wrapper.localRotation = Quaternion.Euler(0f, 0f, rotation);
            m_Wrapper.localScale = new Vector3(scaleX, scaleY, 1f);

            // ⚠️ ずれは offsetMin/Max で入れる。anchoredPosition は pivot の取り方で
            //    意味が変わるので、pivot を毎回動かすこの実装とは相性が悪い
            m_Wrapper.offsetMin = offset;
            m_Wrapper.offsetMax = offset;
            m_Applied = true;
        }

        /// <summary>
        /// 親の CanvasGroup まで含めた実効 alpha。Unity と同じく ignoreParentGroups で打ち切る。
        /// </summary>
        float GetEffectiveAlpha()
        {
            if (m_CanvasGroups == null) return 1f;

            float alpha = 1f;
            for (int i = 0; i < m_CanvasGroups.Length; i++)
            {
                CanvasGroup group = m_CanvasGroups[i];
                if (group == null) continue;

                alpha *= group.alpha;
                if (group.ignoreParentGroups) break;
            }

            return alpha;
        }

        /// <summary>-1〜1 のなめらかな揺れ</summary>
        float Noise(float t, float channel) => Mathf.PerlinNoise(m_Seed + channel + t, channel * 0.5f) * 2f - 1f;

        /// <summary>
        /// 歪みを解いて元の見た目へ戻す。既に戻っているときは何も書かない
        /// （毎tick 書くと、それだけで Canvas のリビルドを起こし続けてしまう）。
        /// </summary>
        void ResetWrapper()
        {
            if (m_Wrapper == null || !m_Applied) return;

            m_Wrapper.localRotation = Quaternion.identity;
            m_Wrapper.localScale = Vector3.one;
            m_Wrapper.offsetMin = Vector2.zero;
            m_Wrapper.offsetMax = Vector2.zero;
            m_Wrapper.pivot = new Vector2(0.5f, 0.5f);
            m_Applied = false;
        }

        /// <summary>
        /// 実行時にラッパーを差し込む。既にあれば何もしない。
        /// 親がレイアウトグループの場合は差し込めない（レイアウトが崩れる）ので諦めて false を返す。
        /// </summary>
        bool EnsureWrapper()
        {
            if (m_Wrapper != null) return true;
            if (m_WrapFailed) return false;

            Transform parent = m_Self.parent;
            if (parent == null || !(parent is RectTransform parentRect))
            {
                m_WrapFailed = true;
                Debug.LogWarning($"[UI歪み] 親が RectTransform でないため歪ませられません: {name}", this);
                return false;
            }

            if (parent.TryGetComponent<LayoutGroup>(out _))
            {
                m_WrapFailed = true;
                Debug.LogWarning($"[UI歪み] 親がレイアウトグループなので歪ませられません: {name}", this);
                return false;
            }

            int siblingIndex = m_Self.GetSiblingIndex();

            var wrapperObject = new GameObject($"{name}_Distort", typeof(RectTransform));
            wrapperObject.layer = gameObject.layer;

            var wrapper = (RectTransform)wrapperObject.transform;
            wrapper.SetParent(parentRect, false);

            // 親の矩形へぴったり重ねる。こうしておくと、対象のアンカーと座標が
            // 親に対して指定されていたときと同じ位置に解決される
            wrapper.anchorMin = Vector2.zero;
            wrapper.anchorMax = Vector2.one;
            wrapper.offsetMin = Vector2.zero;
            wrapper.offsetMax = Vector2.zero;
            wrapper.pivot = new Vector2(0.5f, 0.5f);
            wrapper.localScale = Vector3.one;
            wrapper.localRotation = Quaternion.identity;
            wrapper.SetSiblingIndex(siblingIndex);

            // worldPositionStays を false にして、対象のローカル値（アンカー・座標）をそのまま保つ
            m_Self.SetParent(wrapper, false);

            m_Wrapper = wrapper;
            return true;
        }
    }
}
