using Cysharp.Threading.Tasks;
using DG.Tweening;
using System;
using System.Diagnostics;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace SpaceCasino.NPC
{
    /// <summary>
    /// NPC捕獲時の演出を担うコンポーネント。
    /// NPCプレハブの Root にアタッチし、子オブジェクト "CaptureSpotlight" の Light を参照する。
    /// フェードアウトには <see cref="RendererGroupAlpha"/> を使用する。
    /// </summary>
    public class NPCCaptureEffect : MonoBehaviour
    {
        // ---------------------------------------------------------------
        // インスペクター設定
        // ---------------------------------------------------------------

        [Header("スポットライト（子オブジェクト）")]
        [Tooltip("NPCプレハブの子 'CaptureSpotlight' にある Light を割り当てる")]
        [SerializeField] private SpaceCasino.Effects.PortfolioLightBeam _captureLight;

        [Header("上昇設定")]
        [Tooltip("上昇する高さ（m）")]
        [SerializeField] private float _riseHeight = 5.0f;
        [Tooltip("上昇速度（m/s）")]
        [SerializeField] private float _riseSpeed = 1.5f;

        [Header("フェードアウト設定")]
        [Tooltip("フェードアウトにかかる時間（秒）")]
        [SerializeField] private float _fadeDuration = 2.0f;
        [Tooltip("フェードを開始する上昇割合（0〜1 : 0=即開始、1=最高点で開始）")]
        [SerializeField, Range(0f, 1f)] private float _fadeStartRatio = 0.8f;
        [SerializeField] Collider _interactiveCollider;
        [Tooltip("NPCルートの body コライダー。捕獲演出中はインタラクト判定を落とすため無効化する")]
        [SerializeField] Collider _bodyCollider;

        // ---------------------------------------------------------------
        // 内部参照
        // ---------------------------------------------------------------

        [SerializeField] RendererGroupAlpha _rendererGroupAlpha;

        // ---------------------------------------------------------------
        // 初期化
        // ---------------------------------------------------------------

        private void Awake()
        {
            // 捕獲ライトは平常時は非表示
            if (_captureLight != null)
                _captureLight.gameObject.SetActive(false);
        }

        private void OnDestroy()
        {
            // 演出中に親から外したライトは、NPCが途中で破棄されたときも片付ける。
            if (_captureLight != null && _captureLight.transform.parent == null)
                Destroy(_captureLight.gameObject);
        }

        // ---------------------------------------------------------------
        // 演出エントリーポイント
        // ---------------------------------------------------------------

        /// <summary>
        /// 捕獲演出を開始する。
        /// 演出完了後に <paramref name="onComplete"/> コールバックを呼ぶ。
        /// </summary>
        public void PlayCaptureEffect(string npcId, Action<string> onComplete)
        {
            PlayCaptureEffectAsync(npcId, onComplete, this.GetCancellationTokenOnDestroy()).Forget();
        }

        // ---------------------------------------------------------------
        // 演出本体（UniTask）
        // ---------------------------------------------------------------

        private async UniTaskVoid PlayCaptureEffectAsync(
            string npcId,
            Action<string> onComplete,
            System.Threading.CancellationToken token)
        {
            _interactiveCollider?.gameObject.SetActive(false);
            // body コライダーもレイヤー18（NPC）に属しており、無効化しないと
            // 上昇中のNPCがインタラクト検出のレイキャストにヒットし続ける。
            // ルートのコライダーなので GameObject ごと落とさず enabled のみ false にする。
            if (_bodyCollider != null) _bodyCollider.enabled = false;
            var initLight = _captureLight;
            // スポットライト点灯
            if (initLight != null)
            {
                float lightOriginalIntensity = initLight.Intensity;
                initLight.Intensity = 0.0f;
                initLight.transform.SetParent(null, true);
                initLight.gameObject.SetActive(true);

                AudioManager.Instance.PlaySE(SeType.AbductionLighted);
                await DOTween.To(
                    () => initLight.Intensity,
                    x => initLight.Intensity = x,
                    lightOriginalIntensity, 0.25f
                    ).ToUniTask(tweenCancelBehaviour: TweenCancelBehaviour.Kill, cancellationToken: this.GetCancellationTokenOnDestroy());
            }

            await UniTask.Delay(TimeSpan.FromSeconds(0.5f), cancellationToken: token);

            float riseProgress = 0f;
            //float lightOriginalIntensity = initLight != null ? initLight.Intensity : 0f;
            bool fadingStarted = false;
            //float fadeElapsed  = 0f;
            Tween[] tw = new Tween[2];

            AudioManager.Instance.PlaySE(SeType.Abduction);
            while (riseProgress < 1f)
            {
                if (token.IsCancellationRequested) return;

                float dt = Time.deltaTime;

                // 上昇
                float riseThisFrame = _riseSpeed * dt;
                Vector3 up = transform.up;
                transform.position += up * riseThisFrame;
                riseProgress = Mathf.Clamp01(riseProgress + riseThisFrame / _riseHeight);

                // 指定割合を超えたらフェード開始
                if (riseProgress >= _fadeStartRatio && fadingStarted == false)
                {
                    fadingStarted = true;
                    tw[0] = DOTween.To(
                        () => _rendererGroupAlpha.Alpha,
                        x => _rendererGroupAlpha.Alpha = x,
                        0.0f, _fadeDuration
                        ).SetLink(gameObject);
                     tw[1] = DOTween.To(
                        () => initLight.Intensity,
                        x => initLight.Intensity = x,
                        0.0f, _fadeDuration
                        ).SetLink(gameObject);
                    //Tween intenTw = initLight.DOIntensity(0f, 2f);
                }

                /*
                if (fadingStarted)
                {
                    fadeElapsed += dt;
                    float fadeT = Mathf.Clamp01(fadeElapsed / _fadeDuration);
                    float alpha = 1f - fadeT;

                    if (_rendererGroupAlpha != null)
                        _rendererGroupAlpha.Alpha = alpha;

                    if (initLight != null)
                        initLight.range = lightOriginalRange * alpha;

                    // フェードが完全に終わったら上昇ループも終了
                    if (fadeT >= 1f) break;
                }
                */

                await UniTask.Yield(PlayerLoopTiming.Update, token);
            }
            /*
            // フェードが途中で終わっていない場合は完全に透明にする
            if (_rendererGroupAlpha != null)
                _rendererGroupAlpha.Alpha = 0f;
            if (initLight != null)
                initLight.Intensity = 0f;
            */
            await UniTask.WhenAll(
                tw[0].ToUniTask(tweenCancelBehaviour: TweenCancelBehaviour.Kill, cancellationToken: this.GetCancellationTokenOnDestroy()),
                tw[1].ToUniTask(tweenCancelBehaviour: TweenCancelBehaviour.Kill, cancellationToken: this.GetCancellationTokenOnDestroy()));

            Destroy(initLight.gameObject);
            onComplete?.Invoke(npcId);
        }
    }
}
