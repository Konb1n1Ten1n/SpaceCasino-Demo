using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.VFX;

namespace SpaceCasino.Casino.Result
{
    /// <summary>
    /// カジノ各ゲーム共通のリザルトVFX演出を再生する。
    /// 専用カメラとRenderTextureを所有し、演出中のみ有効化してGPU負荷をゼロに保つ。
    /// スロットだけはペイライン追従が必要なため、この基盤を経由せず SlotResultVfx が担当する。
    /// </summary>
    public class CasinoResultVfxDirector : MonoBehaviour
    {
        static CasinoResultVfxDirector s_Instance;

        /// <summary>シーンに存在すれば返す。無ければ null。</summary>
        public static CasinoResultVfxDirector Instance
        {
            get
            {
                if (s_Instance == null)
                    s_Instance = FindAnyObjectByType<CasinoResultVfxDirector>(FindObjectsInactive.Include);
                return s_Instance;
            }
        }

        [SerializeField, Tooltip("演出パラメータのプロファイル")]
        CasinoResultVfxProfileSO m_Profile;

        [SerializeField, Tooltip("VFXだけを映す専用カメラ。演出中のみ有効化する")]
        Camera m_VfxCamera;

        [SerializeField, Tooltip("VFXを再生するVisualEffectコンポーネント")]
        VisualEffect m_VisualEffect;

        [Header("VFX Graph の Exposed Property 名")]
        [SerializeField, Tooltip("基調色を差すExposed Property名")]
        string m_BaseColorProperty = "BaseColor";

        RenderTexture m_RenderTexture;
        bool m_IsPlaying;
        bool m_SkipRequested;

        // 演出中だけ有効化するスキップ入力。
        // InputAction は入力を消費しないので、有効な間も他UIの決定処理はそのまま動く。
        // 演出していない間は無効化しておき、他画面の決定を誤って拾わないようにする。
        InputAction m_SkipAction;

        // 現在有効な再生が使っている表示面。古い再生の後始末が
        // これと同じ面を隠してしまわないよう突き合わせに使う。
        ICasinoResultVfxSurface m_ActiveSurface;

        // 再生ごとに増える世代番号。前の再生が次フレームに finally へ到達したとき、
        // 後から始まった再生の状態を壊さないための識別子。
        int m_PlaybackGeneration;

        /// <summary>演出を再生中かどうか。</summary>
        public bool IsPlaying => m_IsPlaying;

        void Awake()
        {
            s_Instance = this;

            if (m_Profile == null)
            {
                Debug.LogError("[CasinoResultVfx] Profile が未設定です。", this);
                return;
            }

            m_RenderTexture = new RenderTexture(
                m_Profile.RenderTextureWidth,
                m_Profile.RenderTextureHeight,
                0,
                RenderTextureFormat.ARGB32)
            {
                name = "CasinoResultVfxRT",
            };
            m_RenderTexture.Create();

            if (m_VfxCamera != null)
            {
                m_VfxCamera.targetTexture = m_RenderTexture;
                m_VfxCamera.enabled = false;
            }

            if (m_VisualEffect != null)
                m_VisualEffect.Stop();
        }

        void OnEnable()
        {
            // 演出中に無効化→再有効化された場合、その再生の残りをスキップできなくなるため戻す。
            if (m_IsPlaying)
                EnableSkipInput();
        }

        void OnDisable()
        {
            // 演出中にオブジェクトごと止められた場合、スキップ入力が有効なまま残らないようにする。
            if (m_SkipAction != null)
                m_SkipAction.Disable();
        }

        void OnDestroy()
        {
            if (m_SkipAction != null)
            {
                m_SkipAction.performed -= OnSkipPerformed;
                m_SkipAction.Disable();
                m_SkipAction.Dispose();
                m_SkipAction = null;
            }

            if (m_VfxCamera != null)
                m_VfxCamera.targetTexture = null;

            if (m_RenderTexture != null)
            {
                m_RenderTexture.Release();
                Destroy(m_RenderTexture);
                m_RenderTexture = null;
            }

            if (s_Instance == this)
                s_Instance = null;
        }

        /// <summary>
        /// 再生中の演出を即時終了させる。スキップ入力から呼ぶ。
        /// </summary>
        public void Skip()
        {
            if (m_IsPlaying)
                m_SkipRequested = true;
        }

        /// <summary>
        /// スキップ入力を受け付け始める。演出の開始時にだけ呼ぶ。
        /// バインドは UIcanvasCtrl の「Interact / Confirm」の決定系に揃えてある。
        ///
        /// ⚠️ スペースキーは足さないこと。カジノでは Casino_CameraMoveCtrl の
        /// DisableCameraAction（カメラ操作の抑止）に割り当て済みで、
        /// 各ゲームの終了処理が再有効化するため演出中に競合する。
        /// </summary>
        void EnableSkipInput()
        {
            if (m_SkipAction == null)
            {
                m_SkipAction = new InputAction("Casino Result Vfx Skip", InputActionType.Button);
                m_SkipAction.AddBinding("<Mouse>/leftButton");
                m_SkipAction.AddBinding("<Keyboard>/enter");
                m_SkipAction.AddBinding("<Keyboard>/numpadEnter");
                m_SkipAction.AddBinding("<Gamepad>/buttonSouth");
                m_SkipAction.AddBinding("<Joystick>/trigger");
                m_SkipAction.AddBinding("<Joystick>/button1");
                m_SkipAction.AddBinding("*/{Submit}");
                m_SkipAction.AddBinding("*/{PrimaryAction}");
                m_SkipAction.performed += OnSkipPerformed;
            }

            // 既に有効なら Enable() は何もしない。
            // ボタン型なので、押しっぱなしのまま有効化しても performed は発火しない
            // （演出を出した当のクリックがそのまま演出を消してしまうことは無い）。
            m_SkipAction.Enable();
        }

        /// <summary>スキップ入力の受付を止める。演出の終了時にだけ呼ぶ。</summary>
        void DisableSkipInput()
        {
            if (m_SkipAction != null)
                m_SkipAction.Disable();
        }

        void OnSkipPerformed(InputAction.CallbackContext _)
        {
            Skip();
        }

        /// <summary>
        /// リザルト演出を再生する。呼び出し側は完了を待っても待たなくてもよい。
        /// 再生中に再度呼ばれた場合は、前の演出を打ち切ってから新しい演出を始める。
        /// </summary>
        public async UniTask PlayAsync(
            CasinoResultContext context,
            ICasinoResultVfxSurface surface,
            CancellationToken cancellationToken = default)
        {
            if (m_Profile == null || m_VisualEffect == null || m_VfxCamera == null)
            {
                Debug.LogWarning("[CasinoResultVfx] 参照が未設定のため演出をスキップします。", this);
                return;
            }
            if (surface == null || !surface.IsValid)
            {
                Debug.LogWarning("[CasinoResultVfx] 表示面が無効なため演出をスキップします。", this);
                return;
            }

            // 前の演出が残っていれば打ち切る。前の再生は次フレームまで finally に到達しないため、
            // 世代番号で「自分がまだ現役か」を判定させ、後始末で今回の状態を壊さないようにする。
            int generation = ++m_PlaybackGeneration;
            m_IsPlaying = true;
            m_SkipRequested = false;
            m_ActiveSurface = surface;
            EnableSkipInput();

            try
            {
                VisualEffectAsset asset = m_Profile.GetVfxAsset(context.Outcome);
                if (asset != null)
                    m_VisualEffect.visualEffectAsset = asset;

                if (m_VisualEffect.HasVector4(m_BaseColorProperty))
                    m_VisualEffect.SetVector4(m_BaseColorProperty, m_Profile.GetBaseColor(context.Outcome));

                surface.Bind(m_RenderTexture);
                surface.SetAlpha(0f);
                surface.SetVisible(true);

                m_VfxCamera.enabled = true;
                m_VisualEffect.Reinit();
                m_VisualEffect.Play();

                await FadeAsync(surface, 0f, 1f, m_Profile.FadeInDuration, generation, cancellationToken);
                await WaitOrSkipAsync(m_Profile.HoldDuration, generation, cancellationToken);
                await FadeAsync(surface, 1f, 0f, m_Profile.FadeOutDuration, generation, cancellationToken);
            }
            finally
            {
                if (generation == m_PlaybackGeneration)
                {
                    // 自分が最新の再生。カメラを止めて表示面を隠す。
                    // スキップ入力の停止もここでだけ行う（打ち切られた古い再生が
                    // 後始末で止めてしまうと、新しい再生をスキップできなくなる）
                    DisableSkipInput();

                    m_VisualEffect.Stop();
                    m_VfxCamera.enabled = false;
                    surface.SetAlpha(0f);
                    surface.SetVisible(false);

                    m_SkipRequested = false;
                    m_IsPlaying = false;
                    m_ActiveSurface = null;
                }
                else if (!ReferenceEquals(surface, m_ActiveSurface))
                {
                    // 自分は打ち切られた古い再生。新しい再生が別の面を使っているときだけ、
                    // 自分の担当面を隠す。同じ面なら触らない（新しい再生を消してしまうため）
                    surface.SetAlpha(0f);
                    surface.SetVisible(false);
                }
            }
        }

        /// <summary>
        /// 表示面のアルファを時間で補間する。
        /// スキップされたか、後から別の再生が始まったら即座に打ち切る。
        /// </summary>
        async UniTask FadeAsync(
            ICasinoResultVfxSurface surface,
            float from,
            float to,
            float duration,
            int generation,
            CancellationToken cancellationToken)
        {
            float elapsed = 0f;
            while (elapsed < duration)
            {
                if (m_SkipRequested || generation != m_PlaybackGeneration)
                    break;

                elapsed += Time.deltaTime;
                surface.SetAlpha(Mathf.Lerp(from, to, Mathf.Clamp01(elapsed / duration)));
                await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
            }

            // 打ち切られた場合、新しい再生が同じ面を使っているならアルファを触らない
            if (generation == m_PlaybackGeneration)
                surface.SetAlpha(to);
        }

        /// <summary>
        /// 指定秒数待つ。スキップされたか、後から別の再生が始まったら即座に返る。
        /// </summary>
        async UniTask WaitOrSkipAsync(float duration, int generation, CancellationToken cancellationToken)
        {
            float elapsed = 0f;
            while (elapsed < duration)
            {
                if (m_SkipRequested || generation != m_PlaybackGeneration)
                    return;

                elapsed += Time.deltaTime;
                await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
            }
        }
    }
}
