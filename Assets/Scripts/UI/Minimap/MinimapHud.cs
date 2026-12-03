using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using SpaceCasino.Network;
using SpaceCasino.UI.Distortion;
using SpaceCasino.PlanetEnvironment.HomePlanet;
using UnityEngine;
using UnityEngine.UI;

namespace SpaceCasino.UI.Minimap
{
    /// <summary>
    /// 自機周辺を角丸の平面地図へ写す HUD ミニマップ。
    ///
    /// - 球面距離を使う近距離表示。地表の移動に沿って方位を保持し、極でも北へ向け直さない。
    /// - 視点操作で地図は回さず、プレイヤーの向きは中央の矢印だけが表す。
    /// - 第2カメラも RenderTexture も使わず、アイコンを並べるだけで描く。
    ///   建築オブジェクトを BRG で描いている都合上、カメラを増やすと
    ///   OnPerformCulling がカメラ数ぶん走って描画が丸ごと 1 セット増えるため。
    /// - 惑星ごとに差し替えるのは <see cref="MinimapIconSetSO"/>（アイコンの色・形・大きさ・優先度）だけ。
    ///
    /// ⚠️ 表示 / 非表示に CanvasGroup.alpha を使わないこと。alpha は F11 の一括トグルが
    ///    退避・復元しており、両方が同じ値を書くと互いの退避値を上書きして復旧できなくなる
    ///    （レティクルの SetCrosshairSuppressed と同じ理由）。ここでは m_ViewRoot の
    ///    アクティブ状態だけを触る。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed partial class MinimapHud : MonoBehaviour
    {
        /// <summary>惑星と、その惑星で使うアイコン定義の組</summary>
        [Serializable]
        public class PlanetBinding
        {
            [Tooltip("対象の惑星")]
            public PlanetCtrl Planet;

            [Tooltip("その惑星で使うアイコン定義")]
            public MinimapIconSetSO IconSet;

            [Min(1f), Tooltip("周辺地図の左右・上下の表示距離（m）")]
            public float HalfRangeMeters = 20f;

            [Tooltip("全体地図では惑星に固定したメルカトル図を表示する")]
            public bool GlobalMap;

            [Tooltip("全体地図の中心XYと半幅Z。水域マスクからEditorで設定する")]
            public Vector3 GlobalMapWindow = new Vector3(0f, 0f, 1f);

            [Tooltip("固定地形の水域マスク。ホームの湖は現在の地形から実行時に生成する")]
            public Texture2D WaterMask;
        }

        [Header("惑星ごとの割り当て")]
        [SerializeField, Tooltip("滞在中の惑星は、この中でカメラに最も近いものとして選ぶ")]
        PlanetBinding[] m_Planets = Array.Empty<PlanetBinding>();
        readonly HashSet<PlanetBinding> m_RuntimePlanetBindings = new();

        [Header("参照")]
        [SerializeField, Tooltip("盤面の見た目一式。滞在惑星が決まらないときはここごと非アクティブにする")]
        GameObject m_ViewRoot;

        [SerializeField, Tooltip("アイコンを並べる親。円形マスクの内側に置くこと")]
        RectTransform m_IconRoot;

        [SerializeField, Tooltip("アイコンの雛形。非アクティブのまま複製して使う")]
        Image m_IconTemplate;

        [SerializeField, Tooltip("自機の向きを示す矢印。北固定なので地図ではなくこちらが回る")]
        RectTransform m_SelfArrow;

        [SerializeField, Tooltip("自機矢印の着色先。未設定なら自機矢印自身のImageを使う")]
        Image m_SelfArrowImage;

        [SerializeField, Tooltip("盤面を描く Image（SpaceCasino/UI/MinimapDisc マテリアル）。" +
                                 "設定すると盤面の半径をこの矩形から取り、ゆがみも同期する")]
        Image m_DiscImage;

        [Header("盤面")]
        [SerializeField, Tooltip("盤面の半径（px）。盤面 Image が設定されていればそちらの矩形が優先される")]
        float m_DiscRadiusPx = 125f;

        [SerializeField, Range(0.3f, 1f), Tooltip("盤面 Image の矩形に対する円の半径比。" +
                                                  "1 未満にしておくと、ゆがみで縁が動いても矩形に切られない")]
        float m_DiscRadiusRatio = 0.92f;

        [SerializeField, Range(0.5f, 1f), Tooltip("外周の減光を始める位置（1 が地平線）")]
        float m_EdgeFadeStart = 0.88f;

        [SerializeField, Range(0.2f, 1f), Tooltip("地平線ぎわでアイコンを縮める割合")]
        float m_EdgeShrink = 0.6f;

        [Header("更新")]
        [SerializeField, Range(0.02f, 0.5f), Tooltip("盤面を更新する間隔（秒）")]
        float m_UpdateInterval = 0.05f;

        [SerializeField, Range(0.5f, 10f), Tooltip("対象を集め直す間隔（秒）。建築の増減はここまで遅れて反映される")]
        float m_CollectInterval = 2f;

        [SerializeField, Range(16, 512), Tooltip("同時に出すアイコンの上限。溢れたぶんは優先度の低い分類から落とす")]
        int m_MaxIcons = 120;

        [SerializeField, Range(1.05f, 3f), Tooltip("惑星半径の何倍までを『その惑星の上にある』とみなすか")]
        float m_BelongRadiusScale = 1.6f;

        /// <summary>盤面へ描く 1 個ぶんの計算結果</summary>
        struct Drawable
        {
            public Vector2 Disc;
            public float Radius;

            /// <summary>外周の減光量（0＝そのまま、1＝完全に消える）。選抜のときに計算する</summary>
            public float Edge;
            public bool Locked;

            public int CategoryIndex;
            public MinimapIconSetSO.Entry Style;
            public float Heading;
            public Color Color;
            public bool HasColorOverride;
        }

        static readonly int s_BarrelId = Shader.PropertyToID("_Barrel");
        static readonly int s_WaveAmountId = Shader.PropertyToID("_WaveAmount");
        static readonly int s_WaveFrequencyId = Shader.PropertyToID("_WaveFrequency");
        static readonly int s_ScanShiftId = Shader.PropertyToID("_ScanShift");
        static readonly int s_ScanShiftLinesId = Shader.PropertyToID("_ScanShiftLines");
        static readonly int s_WarpTimeId = Shader.PropertyToID("_WarpTime");
        static readonly int s_DiscRadiusId = Shader.PropertyToID("_DiscRadius");
        static readonly int s_RingWidthId = Shader.PropertyToID("_RingWidth");
        static readonly int s_RingColorId = Shader.PropertyToID("_RingColor");
        static readonly int s_AxisColorId = Shader.PropertyToID("_AxisColor");
        static readonly int s_AxisWidthId = Shader.PropertyToID("_AxisWidth");
        static readonly int s_ScanLinesId = Shader.PropertyToID("_ScanLines");
        static readonly int s_ScanColorId = Shader.PropertyToID("_ScanColor");

        /// <summary>
        /// いま有効になっているミニマップ。全画面メニューなどの UI 側から通知を届ける先として使う。
        /// OnEnable で追加し OnDisable で外すので、ミニマップの無いシーンでは空のままになる。
        ///
        /// 単一のスロットではなくリストで持つのは、加算シーンやプレハブ複製で 2 つ目が有効になった
        /// あと片方が無効化されると、単一スロットでは残ったほうへ通知が届かなくなるため。
        /// </summary>
        static readonly List<MinimapHud> s_Active = new List<MinimapHud>(2);

        // 優先度の高い順、同じ優先度なら中心に近い順。上限で切り捨てるのは末尾側
        static readonly Comparison<Drawable> s_Compare = (a, b) =>
        {
            int byPriority = b.Style.Priority.CompareTo(a.Style.Priority);
            return byPriority != 0 ? byPriority : a.Radius.CompareTo(b.Radius);
        };

        readonly MinimapTargetCollector m_Collector = new MinimapTargetCollector();
        readonly List<Image> m_IconPool = new List<Image>(128);
        readonly List<Drawable> m_Drawables = new List<Drawable>(256);

        /// <summary>実際に描くものだけを優先度順に詰め直したもの</summary>
        readonly List<Drawable> m_Selected = new List<Drawable>(128);

        /// <summary>分類ごとの表示数。MinimapCategory の値を添字にする</summary>
        readonly int[] m_CategoryCounts = new int[Enum.GetValues(typeof(MinimapCategory)).Length];

        Camera m_Camera;
        GameObject m_HudSurface;
        Transform m_MapAnchor;
        PlanetCtrl m_CurrentPlanet;
        MinimapIconSetSO m_CurrentIconSet;
        Sprite m_TemplateSprite;
        Color m_SelfArrowSoloColor = Color.white;

        /// <summary>盤面マテリアルの複製。アセットを書き換えないために実行時に作る</summary>
        Material m_DiscMaterial;
        HomePlanetActivityArea m_ActivityArea;
        PlanetCtrl m_ActivityPlanet;

        /// <summary>自分から親へ向かって並んだ CanvasGroup。F11 などで実際に見えているかの判定に使う</summary>
        CanvasGroup[] m_CanvasGroups;

        struct Orientation { public Vector3 Up; public Vector3 North; }
        readonly Dictionary<PlanetCtrl, Orientation> m_Orientations = new Dictionary<PlanetCtrl, Orientation>();

        /// <summary>
        /// ミニマップを隠したい UI（全画面メニュー・設定画面）が出ているかどうか。
        /// UIcanvasCtrl から <see cref="SetSuppressedByUi"/> で書き込まれる。
        /// </summary>
        bool m_IsSuppressedByUi;

        /// <summary>同じ Tick 例外を出し直すまでの間隔（秒）</summary>
        const float TickExceptionLogIntervalSeconds = 10f;

        /// <summary>直近に出した Tick 例外の種類とスタック。同じものを出し続けないための控え</summary>
        string m_LastTickExceptionSignature;

        /// <summary>その例外を最後にログへ出した時刻（unscaled）</summary>
        float m_LastTickExceptionLogTime;

        float m_LastCollectTime;
        bool m_WarnedNoBinding;
        CancellationTokenSource m_Cts;
        bool m_ApplyingMockBLayout;
        Vector2Int m_LastMockBPixelSize;

        void Awake()
        {
            if (m_IconTemplate != null)
            {
                m_TemplateSprite = m_IconTemplate.sprite;
                m_IconTemplate.gameObject.SetActive(false);
            }

            if (m_SelfArrowImage == null && m_SelfArrow != null)
            {
                if (!m_SelfArrow.TryGetComponent(out m_SelfArrowImage))
                {
                    Image[] arrowImages = m_SelfArrow.GetComponentsInChildren<Image>(true);
                    if (arrowImages.Length > 0) m_SelfArrowImage = arrowImages[0];
                }
            }
            if (m_SelfArrowImage != null)
                m_SelfArrowSoloColor = m_SelfArrowImage.color;

            // ⚠️ Image.material はアセットそのもの。実行時に SetFloat するとプロジェクトの
            //    マテリアルを書き換えてしまうので、必ず複製してから差し替える
            if (m_DiscImage != null && m_DiscImage.material != null)
            {
                m_DiscMaterial = new Material(m_DiscImage.material) { name = m_DiscImage.material.name + " (Instance)" };
                m_DiscImage.material = m_DiscMaterial;
            }

            // GetComponentsInParent は自分→親の順で返る。F11 の一括非表示は
            // このミニマップ自身の CanvasGroup の alpha を 0 にするだけなので、
            // 見えているかどうかはここから読む（alpha を書くのは F11 側の役目で、こちらは読むだけ）
            m_CanvasGroups = GetComponentsInParent<CanvasGroup>(true);
            ApplyMockBPresentation();
            Transform surface = transform.Find("OasHudSurface");
            m_HudSurface = surface != null ? surface.gameObject : null;
        }

        void OnRectTransformDimensionsChange()
        {
        }

        void ApplyMockBPresentation()
        {
            if (UseSavedMockBPresentation()) return;
            if (m_ApplyingMockBLayout || !(transform is RectTransform root)) return;
            m_ApplyingMockBLayout = true;
            try
            {
                float unitsPerPixel = global::OasHudTheme.ResolveUnitsPerPixel(transform, out Vector2 pixelSize);
                m_LastMockBPixelSize = new Vector2Int(Mathf.RoundToInt(pixelSize.x), Mathf.RoundToInt(pixelSize.y));
                root.anchorMin = root.anchorMax = new Vector2(1f, 0f);
                root.pivot = new Vector2(1f, 0f);
                root.localScale = Vector3.one * unitsPerPixel;
                root.localRotation = Quaternion.identity;
                root.anchoredPosition = new Vector2(-36f, 134f) * unitsPerPixel;
                root.sizeDelta = new Vector2(270f, 164f);

                global::OasRoundedGraphic surface = global::OasHudTheme.AddSurface(
                    gameObject, global::OasHudTheme.Detail, 3f, 1f);
                surface.raycastTarget = false;
                global::DroneCameraFilterCtrl.RegisterUiExclusion(root, 3f);
                if (m_ViewRoot != null && m_ViewRoot.transform is RectTransform viewRect)
                {
                    viewRect.anchorMin = Vector2.zero;
                    viewRect.anchorMax = Vector2.one;
                    viewRect.offsetMin = Vector2.zero;
                    viewRect.offsetMax = Vector2.zero;
                    if (m_ViewRoot.TryGetComponent<RectMask2D>(out var legacyMask))
                        legacyMask.enabled = false;
                }
                if (m_DiscImage != null)
                {
                    RectTransform discRect = m_DiscImage.rectTransform;
                    discRect.anchorMin = Vector2.zero;
                    discRect.anchorMax = Vector2.one;
                    discRect.offsetMin = new Vector2(6f, 6f);
                    discRect.offsetMax = new Vector2(-6f, -6f);
                    discRect.localScale = Vector3.one;
                }
                Transform clip = m_ViewRoot != null ? m_ViewRoot.transform.Find("Clip") : null;
                if (clip is RectTransform clipRect)
                {
                    clipRect.anchorMin = Vector2.zero;
                    clipRect.anchorMax = Vector2.one;
                    clipRect.offsetMin = new Vector2(8f, 8f);
                    clipRect.offsetMax = new Vector2(-8f, -8f);
                    clipRect.localScale = Vector3.one;
                }
                if (m_IconRoot != null)
                {
                    m_IconRoot.anchorMin = Vector2.zero;
                    m_IconRoot.anchorMax = Vector2.one;
                    m_IconRoot.offsetMin = Vector2.zero;
                    m_IconRoot.offsetMax = Vector2.zero;
                    m_IconRoot.localScale = Vector3.one;
                }
                Transform north = m_ViewRoot != null ? m_ViewRoot.transform.Find("NorthLabel") : null;
                if (north is RectTransform northRect)
                {
                    northRect.anchorMin = northRect.anchorMax = new Vector2(0.5f, 1f);
                    northRect.pivot = new Vector2(0.5f, 1f);
                    northRect.anchoredPosition = new Vector2(0f, -7f);
                }

                foreach (UiDistortionTarget distortionTarget in GetComponentsInChildren<UiDistortionTarget>(true))
                {
                    if (distortionTarget == null) continue;
                    distortionTarget.Apply(0f, 0f, null);
                    distortionTarget.enabled = false;
                }

                ApplyMockBDiscMaterial();

                Graphic[] graphics = GetComponentsInChildren<Graphic>(true);
                for (int i = 0; i < graphics.Length; i++)
                {
                    Graphic graphic = graphics[i];
                    if (graphic == null || graphic == m_DiscImage || graphic is global::OasRoundedGraphic)
                        continue;
                    string objectName = graphic.name;
                    if (objectName.IndexOf("Scanline", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        objectName.IndexOf("Scratch", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        objectName.IndexOf("Corner", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        objectName.Equals("PanelFrame", StringComparison.OrdinalIgnoreCase) ||
                        objectName.Equals("Frame", StringComparison.OrdinalIgnoreCase) ||
                        objectName.Equals("Background", StringComparison.OrdinalIgnoreCase))
                    {
                        graphic.enabled = false;
                        bool containsDisc = m_DiscImage != null &&
                                            m_DiscImage.transform.IsChildOf(graphic.transform);
                        bool containsIcons = m_IconRoot != null &&
                                             m_IconRoot.IsChildOf(graphic.transform);
                        if (graphic.gameObject != gameObject && !containsDisc && !containsIcons)
                            graphic.gameObject.SetActive(false);
                    }
                }
            }
            finally
            {
                m_ApplyingMockBLayout = false;
            }
        }

        bool UseSavedMockBPresentation()
        {
            return Application.isPlaying;
        }

#if UNITY_EDITOR
        public void EditorApplySavedPresentation()
        {
            if (Application.isPlaying)
                throw new InvalidOperationException("Play中はミニマップ表示を再構築できません。");
            ApplyMockBPresentation();
        }
#endif

        /// <summary>既存のアイコン定義を使い、シーンを保存せず実行時だけ惑星を追加する。</summary>
        public bool RegisterRuntimePlanet(PlanetCtrl planet, float halfRangeMeters = 25f)
        {
            if (!Application.isPlaying || planet == null || m_Planets == null ||
                float.IsNaN(halfRangeMeters) || float.IsInfinity(halfRangeMeters) || halfRangeMeters <= 0) return false;
            MinimapIconSetSO iconSet = null;
            foreach (var binding in m_Planets)
            {
                if (binding == null) continue;
                if (ReferenceEquals(binding.Planet, planet)) return binding.IconSet != null;
                if (iconSet == null && binding.IconSet != null) iconSet = binding.IconSet;
            }
            if (iconSet == null) return false;
            var addition = new PlanetBinding { Planet = planet, IconSet = iconSet, HalfRangeMeters = halfRangeMeters, GlobalMap = false };
            Array.Resize(ref m_Planets, m_Planets.Length + 1);
            m_Planets[m_Planets.Length - 1] = addition;
            m_RuntimePlanetBindings.Add(addition);
            InvalidateRuntimePlanetBindingCache();
            return true;
        }

        /// <summary>このAPIが追加した割り当てだけを除く。既存のシーン割り当ては保持する。</summary>
        public void UnregisterRuntimePlanet(PlanetCtrl planet)
        {
            if (ReferenceEquals(planet, null) || m_RuntimePlanetBindings.Count == 0) return;
            var removed = new HashSet<PlanetBinding>();
            foreach (var binding in m_RuntimePlanetBindings)
                if (ReferenceEquals(binding.Planet, planet)) removed.Add(binding);
            if (removed.Count == 0) return;
            m_Planets = Array.FindAll(m_Planets ?? Array.Empty<PlanetBinding>(), binding => !removed.Contains(binding));
            m_RuntimePlanetBindings.ExceptWith(removed);
            InvalidateRuntimePlanetBindingCache();
        }

        void InvalidateRuntimePlanetBindingCache()
        {
            m_CurrentPlanet = null;
            m_CurrentIconSet = null;
            m_LastCollectTime = float.NegativeInfinity;
            m_WarnedNoBinding = false;
        }

        void OnEnable()
        {
            if (!s_Active.Contains(this)) s_Active.Add(this);

            m_LastCollectTime = float.NegativeInfinity;
            SetViewActive(false);

            // 隠したい UI が開いたままミニマップだけ有効になり直す経路（タイトルからの着地など）が
            // あるため、通知を待たずにここで現在の UI 状態を取り直す
            ApplyUiSuppression(ResolveUiSuppression());

            m_Cts = CancellationTokenSource.CreateLinkedTokenSource(this.GetCancellationTokenOnDestroy());
            RunAsync(m_Cts.Token).Forget();
        }

        void OnDisable()
        {
            s_Active.Remove(this);

            if (m_Cts != null)
            {
                m_Cts.Cancel();
                m_Cts.Dispose();
                m_Cts = null;
            }

            HideIconsFrom(0);
        }

        void OnDestroy()
        {
            global::DroneCameraFilterCtrl.UnregisterUiExclusion(transform as RectTransform);
            DisposeWaterMaps();
            // Awake で複製した盤面マテリアルを片付ける（放置するとシーンを跨いで漏れる）
            if (m_DiscMaterial != null)
            {
                Destroy(m_DiscMaterial);
                m_DiscMaterial = null;
            }
        }

        /// <summary>
        /// ミニマップを隠したい UI（全画面メニュー・設定画面）の開閉を受け取る。
        /// ミニマップが無いシーンでは有効なインスタンスが居ないので何もしない。
        /// </summary>
        public static void SetSuppressedByUi(bool suppressed)
        {
            for (int i = s_Active.Count - 1; i >= 0; i--)
            {
                MinimapHud hud = s_Active[i];

                // OnDisable を通らずに消えた（破棄された）ものが残っていたら、ここで掃除する
                if (hud == null)
                {
                    s_Active.RemoveAt(i);
                    continue;
                }

                hud.ApplyUiSuppression(suppressed);
            }
        }

        /// <summary>
        /// UI による抑制を反映する。
        ///
        /// ⚠️ 隠す側はここで即座に消すこと。次の <see cref="Tick"/> に任せると、
        ///    メニューが出てから最大 m_UpdateInterval のあいだ盤面が背後に残る。
        ///    戻す側は Tick に任せる（設定の「ミニマップ」トグルや滞在惑星の判定を飛ばして
        ///    出してしまうと、OFF にしているのに一瞬出る・中身が古いまま出ることになるため）。
        /// </summary>
        void ApplyUiSuppression(bool suppressed)
        {
            m_IsSuppressedByUi = suppressed;

            if (!suppressed) return;

            SetViewActive(false);
            SuspendWhileHidden();
        }

        /// <summary>
        /// いまミニマップを隠す UI が出ているかを UIcanvasCtrl から一度だけ読む。
        /// 参照が揃っていない起動直後などは「隠さない」を返す。
        /// </summary>
        static bool ResolveUiSuppression()
        {
            CameraManager cameraManager = CameraManager.Instance;
            if (cameraManager == null) return false;

            UIcanvasCtrl ui = cameraManager.UICanvasCtrl;
            if (ui == null) return false;

            return ui.IsMinimapHiddenByUi;
        }

        async UniTaskVoid RunAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                // ⚠️ 1 周ぶんの失敗でこのループを終わらせないこと。ここで抜けると盤面が
                //    最後に描いた状態で固まり、メニューを閉じても戻らなくなる（復帰は Tick が担う）。
                //    一時的な原因（建築物の破棄途中など）なら次の周期で自然に直る
                try
                {
                    Tick();
                }
                catch (Exception e)
                {
                    LogTickException(e);
                }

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

        /// <summary>
        /// Tick の例外を記録する。毎周期（既定 0.05 秒）走るループなので、同じ例外が続くあいだは
        /// <see cref="TickExceptionLogIntervalSeconds"/> に 1 回しか出さない。
        /// 種類か発生位置が変われば即座に出す。
        ///
        /// ⚠️ 「一度出したら二度と出さない」にはしないこと。同じ行で後から起きた別の不整合が
        ///    まるごと見えなくなる。間隔を空けて出し直すことで、続いているかどうかも分かる。
        /// </summary>
        void LogTickException(Exception e)
        {
            string signature = e.GetType().FullName + "\n" + e.StackTrace;
            float now = Time.unscaledTime;

            if (signature == m_LastTickExceptionSignature &&
                now - m_LastTickExceptionLogTime < TickExceptionLogIntervalSeconds)
            {
                return;
            }

            m_LastTickExceptionSignature = signature;
            m_LastTickExceptionLogTime = now;
            Debug.LogException(e, this);
        }

        void Tick()
        {
            float now = Time.unscaledTime;
            // 惑星間の飛行は地表移動ではない。演出の軌道で保存済みの方位を回さない。
            if (CameraManager.Instance?.UICanvasCtrl?.IsMovingToPlanet == true)
            {
                SetViewActive(false);
                SuspendWhileHidden();
                return;
            }

            // F11 の一括非表示やカジノ卓プレイ中は alpha が 0 になる。見えていないあいだは
            // 収集も描画もしない（見えない HUD のために FindObjectsByType と uGUI の
            // 書き換えを回し続けないため）。alpha は F11 側の持ち物なので、ここでは触らない
            if (GetEffectiveAlpha() <= 0.01f)
            {
                SuspendWhileHidden();
                return;
            }

            // 全画面メニューや設定画面が出ているあいだは隠す（UIcanvasCtrl から通知される）。
            // 消すのは alpha ではなく m_ViewRoot のアクティブ状態（上と同じ理由で alpha は触らない）
            if (m_IsSuppressedByUi)
            {
                SetViewActive(false);
                SuspendWhileHidden();
                return;
            }

            // 設定画面の「ミニマップ」トグル。SettingsData は Apply で書き換わるだけなので、
            // イベントを張らずに毎回読む（読み取りは辞書引きも配列走査も無い単なるプロパティ）
            if (SaveManager.Instance != null)
            {
                SettingsData settings = SaveManager.Instance.GetSettings();
                if (settings != null && !settings.MinimapVisible)
                {
                    SetViewActive(false);
                    SuspendWhileHidden();
                    return;
                }
            }

            if (CameraManager.Instance?.UICanvasCtrl?.IsContextMapRequested != true)
            {
                SetViewActive(false);
                SuspendWhileHidden();
                return;
            }

            if (!TryResolveCamera(out Camera camera))
            {
                SetViewActive(false);
                return;
            }

            Vector3 mapPosition = m_MapAnchor != null ? m_MapAnchor.position : camera.transform.position;
            if (!TryResolvePlanet(mapPosition, out PlanetCtrl planet, out MinimapIconSetSO iconSet))
            {
                SetViewActive(false);
                return;
            }

            // PlanetRadius は SphereCollider が解決するまで 0 を返す。0 のまま進むと
            // 「その惑星の上にある」判定の半径も 0 になり、何も拾えないまま空の盤面が出る
            float planetRadius = planet.PlanetRadius;
            if (planetRadius <= 0.01f)
            {
                SetViewActive(false);
                return;
            }

            SetViewActive(true);

            if (planet != m_CurrentPlanet || iconSet != m_CurrentIconSet)
            {
                m_CurrentPlanet = planet;
                m_CurrentIconSet = iconSet;

                // 方位は惑星ごとに保持し、対象の一覧だけを集め直す。
                m_LastCollectTime = float.NegativeInfinity;
            }

            if (now - m_LastCollectTime >= m_CollectInterval)
            {
                // ⚠️ 時刻は収集の前に進めること。Recollect が例外を投げたときに据え置かれると、
                //    次の周期も必ず条件を満たし、重い再収集（FindObjectsByType を含む）を
                //    m_CollectInterval ではなく m_UpdateInterval の間隔で回し続けることになる
                m_LastCollectTime = now;
                m_Collector.Recollect(planet, planetRadius * m_BelongRadiusScale, iconSet);
            }

            MinimapBasis basis = BuildBasis(planet, mapPosition);

            // 盤面とアイコンへ共通の無変形パラメーターを渡す。
            UiDistortion.Params warp = ResolveWarp();
            UpdateDiscMaterial(warp);
            UpdateActivityMaterial(planet, basis);
            UpdateWaterMaterial(planet, basis);

            Draw(basis, iconSet, warp);
            UpdateSelfArrow(basis, camera.transform, warp);
        }

        /// <summary>
        /// 周辺地図の位置を読み取れるよう、盤面とアイコンの変形を常に無効にする。
        /// </summary>
        UiDistortion.Params ResolveWarp()
        {
            return default;
        }

        void UpdateDiscMaterial(in UiDistortion.Params warp)
        {
            if (m_DiscMaterial == null) return;

            m_DiscMaterial.SetFloat(s_BarrelId, warp.Barrel);
            m_DiscMaterial.SetFloat(s_WaveAmountId, warp.WaveAmount);
            m_DiscMaterial.SetFloat(s_WaveFrequencyId, warp.WaveFrequency);
            m_DiscMaterial.SetFloat(s_ScanShiftId, warp.ScanShift);
            m_DiscMaterial.SetFloat(s_ScanShiftLinesId, warp.ScanLines);
            m_DiscMaterial.SetFloat(s_WarpTimeId, warp.Time);

            // 半径比は C# 側を正とする（アイコンの配置半径と必ず一致させるため）
            m_DiscMaterial.SetFloat(s_DiscRadiusId, m_DiscRadiusRatio);
        }

        void ApplyMockBDiscMaterial()
        {
            if (m_DiscMaterial == null) return;
            if (m_DiscMaterial.HasProperty(s_RingWidthId)) m_DiscMaterial.SetFloat(s_RingWidthId, 0.012f);
            if (m_DiscMaterial.HasProperty(s_RingColorId))
                m_DiscMaterial.SetColor(s_RingColorId, new Color32(237, 137, 63, 112));
            if (m_DiscMaterial.HasProperty(s_AxisColorId))
                m_DiscMaterial.SetColor(s_AxisColorId, new Color32(237, 137, 63, 24));
            if (m_DiscMaterial.HasProperty(s_AxisWidthId)) m_DiscMaterial.SetFloat(s_AxisWidthId, 0.002f);
            if (m_DiscMaterial.HasProperty(s_ScanLinesId)) m_DiscMaterial.SetFloat(s_ScanLinesId, 0f);
            if (m_DiscMaterial.HasProperty(s_ScanColorId))
                m_DiscMaterial.SetColor(s_ScanColorId, Color.clear);
            if (m_DiscMaterial.HasProperty(s_BarrelId)) m_DiscMaterial.SetFloat(s_BarrelId, 0f);
            if (m_DiscMaterial.HasProperty(s_WaveAmountId)) m_DiscMaterial.SetFloat(s_WaveAmountId, 0f);
            if (m_DiscMaterial.HasProperty(s_ScanShiftId)) m_DiscMaterial.SetFloat(s_ScanShiftId, 0f);
        }

        void UpdateActivityMaterial(PlanetCtrl planet, in MinimapBasis basis)
        {
            if (m_ActivityPlanet != planet)
            {
                m_ActivityPlanet = planet;
                m_ActivityArea = HomePlanetActivityArea.ForPlanet(planet);
            }
            bool limited = m_ActivityArea != null && m_ActivityArea.IsReady && !m_ActivityArea.Bounds.IsUnlimited;
            if (m_DiscMaterial == null) return;
            m_DiscMaterial.SetFloat("_ActivityEnabled", limited ? 1f : 0f);
            if (!limited) return;
            var bounds = m_ActivityArea.Bounds;
            Vector3 center = bounds.CenterDirection;
            // 球面上の中心方向を地図の基底へ変換し、シェーダー側で各画素を逆投影する。
            m_DiscMaterial.SetVector("_ActivityCenter", new Vector4(Vector3.Dot(center, basis.East),
                Vector3.Dot(center, basis.North), Vector3.Dot(center, basis.Up), bounds.Distance / bounds.Radius));
        }

        /// <summary>
        /// 盤面の半径（px）。盤面 Image があればその矩形から取る。
        /// ⚠️ シェーダーは「Image の幅の半分」を半径 1 として描くので、
        ///    ここを別の値にするとゆがみの大きさが盤面とアイコンでずれる。
        /// </summary>
        float ResolveDiscRadiusPx()
        {
            if (m_DiscImage != null)
            {
                float half = m_DiscImage.rectTransform.rect.width * 0.5f * m_DiscRadiusRatio;
                if (half > 1f) return half;
            }

            return m_DiscRadiusPx;
        }

        /// <summary>
        /// 地表移動に必要な最小回転だけで基底を運ぶ。惑星往復や UI 復帰でも保持する。
        /// </summary>
        MinimapBasis BuildBasis(PlanetCtrl planet, Vector3 viewerPosition)
        {
            Transform planetTransform = planet.transform;
            Vector3 center = planetTransform.position;

            // カジノの中央広場（ローカル上方向）を赤道中央へ置く。移動履歴には依存しない。
            PlanetBinding binding = FindBinding(planet);
            if (binding?.GlobalMap == true)
                return new MinimapBasis(center, planetTransform.up, planetTransform.forward,
                    binding.GlobalMapWindow);

            Vector3 up = viewerPosition - center;
            up = up.sqrMagnitude > 1e-6f ? up.normalized : planetTransform.up;

            Vector3 localUp = planetTransform.InverseTransformDirection(up);
            Vector3 north;
            if (m_Orientations.TryGetValue(planet, out Orientation previous))
                north = MinimapProjection.TransportNorth(previous.Up, localUp, previous.North);
            else if (!MinimapProjection.TryComputeNorthTangent(localUp, Vector3.up, out north))
                north = MinimapProjection.AnyTangent(localUp);
            m_Orientations[planet] = new Orientation { Up = localUp, North = north };
            return new MinimapBasis(center, up, planetTransform.TransformDirection(north),
                planet.PlanetRadius, FindBinding(planet)?.HalfRangeMeters ?? 20f);
        }

        void Draw(in MinimapBasis basis, MinimapIconSetSO iconSet, in UiDistortion.Params warp)
        {
            m_Drawables.Clear();
            bool limited = m_ActivityArea != null && m_ActivityArea.IsReady && !m_ActivityArea.Bounds.IsUnlimited;
            HomePlanetActivityBounds activityBounds = limited ? m_ActivityArea.Bounds : default;

            IReadOnlyList<MinimapTarget> targets = m_Collector.Targets;
            for (int i = 0; i < targets.Count; i++)
            {
                Transform target = targets[i].Transform;
                if (target == null) continue;

                MinimapIconSetSO.Entry style = iconSet.Find(targets[i].Category);
                if (style == null) continue;

                if (!basis.TryProject(target.position, out Vector2 disc)) continue;
                // アイコン全体が角丸枠に収まるだけの余白を取る。
                float margin = style.SizePx * 0.71f / ResolveDiscRadiusPx();
                if (MinimapProjection.RoundedEdgeDistance(disc) > -margin) continue;

                m_Drawables.Add(new Drawable
                {
                    Disc = disc,
                    Radius = Mathf.Max(Mathf.Abs(disc.x), Mathf.Abs(disc.y)),
                    Locked = limited && !activityBounds.Contains(target.position),
                    CategoryIndex = (int)targets[i].Category,
                    Style = style,
                    Color = targets[i].Category == MinimapCategory.RemotePlayer && targets[i].PlayerAvatar != null
                        ? targets[i].PlayerAvatar.PlayerColor
                        : style.Color,
                    HasColorOverride = targets[i].Category == MinimapCategory.RemotePlayer &&
                                       targets[i].PlayerAvatar != null,
                    Heading = targets[i].Category == MinimapCategory.RemotePlayer
                        ? MinimapProjection.ComputeHeadingAtPosition(basis, target.position, target.forward, target.up) : 0f
                });
            }

            m_Drawables.Sort(s_Compare);

            SelectDrawables();

            EnsurePool(m_Selected.Count);

            // 雛形や親が未設定でプールを増やせなかった場合に備えて、実際に確保できた数まで落とす
            int count = Mathf.Min(m_Selected.Count, m_IconPool.Count);
            float radiusPx = ResolveDiscRadiusPx();

            for (int i = 0; i < count; i++)
            {
                Drawable drawable = m_Selected[i];
                MinimapIconSetSO.Entry style = drawable.Style;

                // 優先度の高いものほど後ろの要素に置く。UGUI は後の兄弟ほど手前に描くため、
                // 重なったときに卓や他プレイヤーが草に隠れない
                Image icon = m_IconPool[count - 1 - i];

                icon.sprite = style.Sprite != null ? style.Sprite : m_TemplateSprite;
                float brightness = drawable.Locked ? 0.28f : 1f;
                Color baseColor = drawable.Color;
                float alpha = drawable.HasColorOverride ? baseColor.a * style.Color.a : style.Color.a;
                icon.color = new Color(
                    baseColor.r * brightness, baseColor.g * brightness, baseColor.b * brightness,
                    alpha * (1f - drawable.Edge));

                float size = style.SizePx * Mathf.Lerp(1f, m_EdgeShrink, drawable.Edge);
                icon.rectTransform.sizeDelta = new Vector2(size, size);

                // 無変形の盤面座標へ置く。
                Vector2 warped = drawable.Disc + UiDistortion.Displace(drawable.Disc, warp);
                icon.rectTransform.anchoredPosition = warped * radiusPx;
                icon.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -drawable.Heading);

                if (!icon.gameObject.activeSelf)
                    icon.gameObject.SetActive(true);
            }

            HideIconsFrom(count);
        }

        /// <summary>
        /// 並べ替え済みの候補から、実際に描くものを選ぶ。
        /// 全体の上限に達するまで優先度の高い順に取り、分類ごとの上限を超えたものは飛ばして次を見る
        /// （草が枠を食い潰して建築物や卓が消えるのを防ぐ）。
        /// </summary>
        void SelectDrawables()
        {
            m_Selected.Clear();
            Array.Clear(m_CategoryCounts, 0, m_CategoryCounts.Length);

            for (int i = 0; i < m_Drawables.Count && m_Selected.Count < m_MaxIcons; i++)
            {
                Drawable drawable = m_Drawables[i];
                MinimapIconSetSO.Entry style = drawable.Style;

                int categoryIndex = drawable.CategoryIndex;
                bool countable = categoryIndex >= 0 && categoryIndex < m_CategoryCounts.Length;

                if (style.MaxCount > 0 && countable && m_CategoryCounts[categoryIndex] >= style.MaxCount)
                    continue;

                drawable.Edge = m_EdgeFadeStart >= 1f
                    ? 0f
                    : Mathf.Clamp01(Mathf.InverseLerp(m_EdgeFadeStart, 1f, drawable.Radius));

                // 地平線に届いて完全に透明になったものは枠を使わせない
                if (style.Color.a * (1f - drawable.Edge) <= 0.004f) continue;

                if (countable) m_CategoryCounts[categoryIndex]++;
                m_Selected.Add(drawable);
            }
        }

        void UpdateSelfArrow(in MinimapBasis basis, Transform cameraTransform, in UiDistortion.Params warp)
        {
            if (m_SelfArrow == null) return;

            if (m_SelfArrowImage != null)
            {
                NetworkPlayerAvatar localAvatar = NetworkPlayerAvatar.LocalAvatar;
                m_SelfArrowImage.color = MultiplayerSession.IsActive && localAvatar != null
                    ? localAvatar.PlayerColor
                    : m_SelfArrowSoloColor;
            }

            Vector3 position = m_MapAnchor != null ? m_MapAnchor.position : cameraTransform.position;
            bool projected = basis.TryProject(position, out Vector2 point);
            float margin = m_SelfArrow.rect.width * .71f / ResolveDiscRadiusPx();
            bool visible = basis.Mode != MinimapProjectionMode.GlobalMercator ||
                (projected && MinimapProjection.RoundedEdgeDistance(point) <= -margin);
            m_SelfArrow.gameObject.SetActive(visible);
            if (!visible) return;
            float heading = MinimapProjection.ComputeHeadingAtPosition(
                basis, position, cameraTransform.forward, cameraTransform.up);

            m_SelfArrow.localRotation = Quaternion.Euler(0f, 0f, -heading);

            // ホームは自機中心、全体地図は地図上の現在地へ矢印を動かす。
            m_SelfArrow.anchoredPosition = basis.Mode == MinimapProjectionMode.GlobalMercator
                ? point * ResolveDiscRadiusPx() : Vector2.zero;
        }

        /// <summary>
        /// 見えていないあいだの休止。理由（F11 か設定トグルか）にかかわらず同じ後始末をする。
        ///
        /// 収集時刻を無効化するのは、隠れているあいだに建てた・壊した物を復帰したその場で拾い直すため。
        /// 惑星別の方位は保持し、復帰時にも北へ向け直さない。
        /// </summary>
        void SuspendWhileHidden()
        {
            m_LastCollectTime = float.NegativeInfinity;
        }

        /// <summary>
        /// 親の CanvasGroup まで含めた実効 alpha。Unity と同じく、ignoreParentGroups が立っていたら
        /// そこから上は掛けない。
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

        bool TryResolveCamera(out Camera camera)
        {
            if (m_Camera == null || !m_Camera.isActiveAndEnabled)
            {
                m_Camera = Camera.main;
                m_MapAnchor = m_Camera != null ? m_Camera.transform : null;
                // 子カメラの浮遊位置は視線方向で変わる。地図の北は移動用リグを基準にする。
                for (Transform parent = m_MapAnchor; parent != null; parent = parent.parent)
                {
                    if (!parent.TryGetComponent<Home_CameraMoveCtrl>(out _)) continue;
                    m_MapAnchor = parent;
                    break;
                }
            }

            camera = m_Camera;
            return camera != null;
        }

        /// <summary>
        /// 滞在中の惑星を、割り当ての中でカメラに最も近いものとして選ぶ。
        /// 惑星間移動の途中は行き先が近づいた時点で切り替わる。
        /// </summary>
        bool TryResolvePlanet(Vector3 viewerPosition, out PlanetCtrl planet, out MinimapIconSetSO iconSet)
        {
            planet = null;
            iconSet = null;

            float bestSqrDistance = float.MaxValue;

            for (int i = 0; i < m_Planets.Length; i++)
            {
                PlanetBinding binding = m_Planets[i];
                if (binding == null || binding.Planet == null || binding.IconSet == null) continue;

                // 滞在していない惑星は丸ごと止められていることがある（非アクティブなら候補にしない）
                if (!binding.Planet.gameObject.activeInHierarchy) continue;

                float sqrDistance = (binding.Planet.transform.position - viewerPosition).sqrMagnitude;
                if (sqrDistance >= bestSqrDistance) continue;

                bestSqrDistance = sqrDistance;
                planet = binding.Planet;
                iconSet = binding.IconSet;
            }

            if (planet != null) return true;

            if (!m_WarnedNoBinding)
            {
                m_WarnedNoBinding = true;
                Debug.LogWarning("[Minimap] 惑星の割り当てが解決できないためミニマップを表示しません。" +
                                 "MinimapHud の『惑星ごとの割り当て』に惑星とアイコン定義を設定してください。", this);
            }

            return false;
        }

        void EnsurePool(int required)
        {
            if (m_IconTemplate == null || m_IconRoot == null) return;

            while (m_IconPool.Count < required)
            {
                Image icon = Instantiate(m_IconTemplate, m_IconRoot);
                icon.name = $"Icon{m_IconPool.Count:D3}";
                icon.raycastTarget = false;
                icon.gameObject.SetActive(false);
                m_IconPool.Add(icon);
            }
        }

        void HideIconsRange(int start, int endExclusive)
        {
            for (int i = Mathf.Max(0, start); i < endExclusive && i < m_IconPool.Count; i++)
            {
                Image icon = m_IconPool[i];
                if (icon != null && icon.gameObject.activeSelf)
                    icon.gameObject.SetActive(false);
            }
        }

        void HideIconsFrom(int start) => HideIconsRange(start, m_IconPool.Count);

        void SetViewActive(bool active)
        {
            if (m_ViewRoot != null && m_ViewRoot.activeSelf != active)
                m_ViewRoot.SetActive(active);
            // 盤面の外枠は View と兄弟なので、同時に切り替えないと空のカードが残る。
            if (m_HudSurface != null && m_HudSurface.activeSelf != active)
                m_HudSurface.SetActive(active);
            // フィルターの除外矩形も非表示時に外さないと、透明な四角が画面に残る。
            if (transform is RectTransform root)
            {
                if (active) global::DroneCameraFilterCtrl.RegisterUiExclusion(root, 3f);
                else global::DroneCameraFilterCtrl.UnregisterUiExclusion(root);
            }
        }

#if DEVELOPMENT_BUILD && MP_HUD_VALIDATION
        public Color GetValidationSelfArrowColor() =>
            m_SelfArrowImage != null ? m_SelfArrowImage.color : Color.clear;

        public Color[] GetValidationRemoteIconColors()
        {
            int count = Mathf.Min(m_Selected.Count, m_IconPool.Count);
            var colors = new List<Color>();
            for (int i = 0; i < count; i++)
            {
                if (m_Selected[i].CategoryIndex != (int)MinimapCategory.RemotePlayer) continue;
                Image icon = m_IconPool[count - 1 - i];
                if (icon != null && icon.gameObject.activeInHierarchy) colors.Add(icon.color);
            }
            return colors.ToArray();
        }
#endif
    }
}
