using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using UnityEngine;
using UnityEngine.VFX;

namespace SpaceCasino.PlanetEnvironment.HomePlanet
{
    /// <summary>
    /// ホーム惑星の砂嵐。緑化段階が低いほど強く吹く。
    ///
    /// 段階0（何も無い荒野）が最も激しく、緑化が進むにつれて弱まり、
    /// 最終段階でほぼ止む。「惑星を育てて住みやすくしていく」という
    /// 体験を、地表の色以外でも伝えるための演出。
    ///
    /// 実体は 2 本の VFX Graph で、どちらも<b>惑星に固定</b>されている。
    /// - 砂粒（<see cref="_sandstormAsset"/>）… 惑星ルートの子。VFX 側が
    ///   Cross(角速度ベクトル, 粒子の位置) で接線速度を作るので、球面を滑るように流れる。
    /// - 惑星を包む土埃（<see cref="_dustShellAsset"/>）… 同じく惑星ルートの子で、
    ///   ホスト自体をゆっくり回して流す。層は地表まで下ろしてあるので地上からも見える。
    ///
    /// C# 側は露出プロパティを流し込むだけで形は一切組まない。
    ///
    /// ⚠️ カメラ追従はしない。軌道からでも地上からでも同じものが見えるのが正しい状態。
    ///    そのため砂も土埃も滞在状態に関係なく常時出す。
    ///
    /// ⚠️ 唯一の例外がフォグ。軌道上から惑星全体が砂色に沈むのは誤りなので、
    ///    フォグだけは地表に滞在しているときにしか触らない（<see cref="IsOnPlanetSurface"/>）。
    ///
    /// 風は一定ではなく、Perlin ノイズで駆動する突風（ガスト）で揺らす。
    /// ガストは砂の流れる速さ・密度・アルファ・フォグを同時に動かすので、
    /// ピークでは遠景がほぼ見えないほど濃くなり、谷では見通せるようになる。
    ///
    /// ⚠️ Update() は使わない。強度は <see cref="HomePlanetTerrainApplier.OnGrowthStageChanged"/>
    ///    の通知と DOTween の補間で駆動し、ガスト・滞在状態の追随は UniTask の低頻度ループで見る。
    /// </summary>
    [RequireComponent(typeof(HomePlanetTerrainApplier))]
    public class HomePlanetSandstorm : MonoBehaviour
    {
        [Header("強度")]
        [Tooltip("段階ごとの砂嵐の強さ（0〜1）。要素数は緑化段階の数に合わせる。\n" +
                 "既定は 段階0=1.0 から 段階4=0.0 へ落としていく設定。")]
        [SerializeField]
        private float[] _stageIntensities = { 1.0f, 0.72f, 0.45f, 0.2f, 0.0f };

        [Tooltip("強度が切り替わるまでの秒数。緑化カットシーンの尺に合わせて調整する。")]
        [SerializeField, Min(0f)] private float _transitionSeconds = 2.5f;

        [Header("VFX")]
        [Tooltip("砂嵐の VFX Graph アセット（Assets/VFX/HomePlanetSandstorm.vfx）。")]
        [SerializeField] private VisualEffectAsset _sandstormAsset;

        [Header("砂粒（惑星を覆う筋）")]
        [Tooltip("強度1のときの毎秒放出数。砂嵐は「細かい粒を多数」でないと砂に見えない。")]
        [SerializeField, Min(0f)] private float _maxGrainRate = 26000f;

        [Tooltip("強度1のときの砂粒のアルファ。上げすぎると視界が潰れる。")]
        [SerializeField, Range(0f, 1f)] private float _maxGrainAlpha = 0.28f;

        [Tooltip("速度方向の伸び倍率。大きいほど筋が長くなり、流れの向きが絵に出る。")]
        [SerializeField, Min(1f)] private float _grainStretch = 6f;

        [Tooltip("砂粒の最小サイズ（m）。小さいほど砂が細かくなる。\n" +
                 "0 を入れると未設定とみなして既定値に戻る。")]
        [SerializeField, Min(0f)] private float _grainSizeMin = DefaultGrainSizeMin;

        [Tooltip("砂粒の最大サイズ（m）。最小より小さい値を入れても内部で入れ替えて扱う。\n" +
                 "0 を入れると未設定とみなして既定値に戻る。")]
        [SerializeField, Min(0f)] private float _grainSizeMax = DefaultGrainSizeMax;

        [Header("砂の流れ")]
        [Tooltip("砂が惑星の周りを流れる速さ（度/秒）。土埃より速くすると視差が出る。")]
        [SerializeField] private float _grainFlowSpeed = 26f;

        [Tooltip("砂が流れる回転軸（惑星のローカル空間）。")]
        [SerializeField] private Vector3 _grainFlowAxis = Vector3.up;

        [Header("ガスト（突風）")]
        [Tooltip("ガストの進む速さ。小さいほどゆったりした強弱になる。")]
        [SerializeField, Min(0.01f)] private float _gustFrequency = 0.15f;

        [Tooltip("谷での密度の下限（ピークに対する比）。")]
        [SerializeField, Range(0f, 1f)] private float _gustDensityFloor = 0.35f;

        [Tooltip("谷でのアルファの下限（ピークに対する比）。")]
        [SerializeField, Range(0f, 1f)] private float _gustAlphaFloor = 0.45f;

        [Header("フォグ")]
        [Tooltip("砂嵐に合わせてシーンのフォグを動かすか。")]
        [SerializeField] private bool _driveFog = true;

        [Tooltip("砂嵐時のフォグ色。")]
        [SerializeField] private Color _fogColor = new Color(0.72f, 0.55f, 0.38f, 1f);

        [Tooltip("フォグの開始距離（m）。ここより手前は常に素通し。視認性の担保なので下げすぎないこと。")]
        [SerializeField, Min(0f)] private float _fogStartDistance = 60f;

        [Tooltip("強度0のときのフォグ終端距離（m）。")]
        [SerializeField, Min(1f)] private float _fogEndDistanceClear = 900f;

        [Tooltip("強度1のときのフォグ終端距離（m）。小さいほど地平線が近く濁る。")]
        [SerializeField, Min(1f)] private float _fogEndDistanceStorm = 170f;

        [Header("更新間隔")]
        [Tooltip("砂嵐と土埃を更新する間隔（秒）。ガストがカクつかない程度に細かくする。")]
        [SerializeField, Min(0.05f)] private float _windRefreshSeconds = 0.05f;

        [Header("惑星を包む土埃")]
        [Tooltip("惑星を包む土埃の VFX アセット（Assets/VFX/HomePlanetDustShell.vfx）。")]
        [SerializeField] private VisualEffectAsset _dustShellAsset;

        [Tooltip("強度1のときの毎秒放出数。")]
        [SerializeField, Min(0f)] private float _maxShellRate = 60f;

        [Tooltip("強度1のときのアルファ。")]
        [SerializeField, Range(0f, 1f)] private float _maxShellAlpha = 0.30f;

        [Tooltip("土埃が惑星の周りを流れる速さ（度/秒）。")]
        [SerializeField] private float _shellRotationSpeed = 4f;

        [Tooltip("土埃が流れる回転軸（惑星のローカル空間）。")]
        [SerializeField] private Vector3 _shellRotationAxis = Vector3.up;

        // 砂粒サイズの既定値。
        // ⚠ 新設した [SerializeField] は、フィールドを持たない既存のシーン／アセットから
        //    0 として読まれることがある（緑化ポイントの新フィールドで実際に起きた）。
        //    サイズ 0 は「砂が丸ごと消える」なので、0 を未設定とみなしてここへ落とす。
        private const float DefaultGrainSizeMin = 0.06f;
        private const float DefaultGrainSizeMax = 0.16f;

        private static readonly int GrainSpawnRateId = Shader.PropertyToID("GrainSpawnRate");
        private static readonly int GrainAlphaId = Shader.PropertyToID("GrainAlpha");
        private static readonly int GrainStretchId = Shader.PropertyToID("GrainStretch");
        private static readonly int GrainSizeMinId = Shader.PropertyToID("GrainSizeMin");
        private static readonly int GrainSizeMaxId = Shader.PropertyToID("GrainSizeMax");
        private static readonly int GrainAngularVelocityId = Shader.PropertyToID("GrainAngularVelocity");
        private static readonly int ShellSpawnRateId = Shader.PropertyToID("ShellSpawnRate");
        private static readonly int ShellAlphaId = Shader.PropertyToID("ShellAlpha");

        private HomePlanetTerrainApplier _applier;
        private VisualEffect _effect;
        private Transform _effectHost;
        private Tween _intensityTween;
        private CancellationTokenSource _windCts;

        // 惑星を包む土埃（砂粒とは別系統。こちらはホスト自体を回して流す）
        private VisualEffect _shellEffect;
        private Transform _shellHost;
        private bool _missingShellAssetWarned;
        private float _lastShellRotateTime;

        // 前回ループで見た滞在状態。変化した瞬間だけ反映すれば足りる
        private bool _wasOnPlanetSurface;

        // VFX アセット未設定の警告は低頻度ループで連呼されるので一度だけに絞る
        private bool _missingAssetWarned;

        // フォグは RenderSettings というグローバル状態なので、触る前の値を必ず控えて戻す
        private bool _fogSaved;
        private bool _savedFogEnabled;
        private FogMode _savedFogMode;
        private Color _savedFogColor;
        private float _savedFogStart;
        private float _savedFogEnd;

        /// <summary>
        /// 緑化段階から引いた現在の強度（0〜1）。Play Mode 検証用。
        /// 砂も土埃も惑星固定になったので、これがそのまま両系統の実効強度になる。
        /// </summary>
        public float CurrentIntensity { get; private set; }

        /// <summary>
        /// 砂粒へ流す強度。惑星固定になったので滞在に関係なく段階由来の値をそのまま使う。
        /// </summary>
        private float EffectiveIntensity => CurrentIntensity;

        /// <summary>
        /// 惑星を包む土埃へ流す強度。層を地表まで下ろしたので、地上でも軌道でも同じものを出す。
        /// </summary>
        private float ShellEffectiveIntensity => CurrentIntensity;

        private void Awake()
        {
            TryGetComponent(out _applier);
        }

        private void OnEnable()
        {
            if (_applier == null) return;
            _applier.OnGrowthStageChanged += HandleGrowthStageChanged;

            // ループ初回で「変化した」と誤検知しないよう、開始前に現在の滞在状態を控える
            _wasOnPlanetSurface = IsOnPlanetSurface();

            _windCts = new CancellationTokenSource();
            RunWindLoopAsync(_windCts.Token).Forget();

            // 購読前に段階が確定していることがあるので、現在値で一度合わせる。
            ApplyIntensity(ResolveIntensity(_applier.CurrentGrowthStage), immediate: true);
        }

        private void OnDisable()
        {
            if (_applier != null) _applier.OnGrowthStageChanged -= HandleGrowthStageChanged;

            _intensityTween?.Kill();
            _intensityTween = null;

            _windCts?.Cancel();
            _windCts?.Dispose();
            _windCts = null;

            RestoreFog();

            if (_effectHost != null)
            {
                Destroy(_effectHost.gameObject);
                _effectHost = null;
                _effect = null;
            }

            if (_shellHost != null)
            {
                Destroy(_shellHost.gameObject);
                _shellHost = null;
                _shellEffect = null;
            }
        }

        private void HandleGrowthStageChanged(int newStage, int previousStage)
        {
            ApplyIntensity(ResolveIntensity(newStage), immediate: false);
        }

        /// <summary>段階から強度を引く。範囲外は端の値で止める。</summary>
        private float ResolveIntensity(int stageIndex)
        {
            if (_stageIntensities == null || _stageIntensities.Length == 0) return 0f;

            // CurrentGrowthStage は未適用のとき -1 を返す。その場合は最も荒れた状態にしておく。
            if (stageIndex < 0) return _stageIntensities[0];

            int clamped = Mathf.Clamp(stageIndex, 0, _stageIntensities.Length - 1);
            return Mathf.Clamp01(_stageIntensities[clamped]);
        }

        /// <summary>強度を反映する。immediate が false なら DOTween で補間する。</summary>
        private void ApplyIntensity(float target, bool immediate)
        {
            // ここでは EnsureEffect() を呼ばない。強度 0 のときにホストを作らないよう、
            // 生成は ApplyCurrentState() の「強度 > 0」分岐に集約している。
            _intensityTween?.Kill();

            if (immediate || _transitionSeconds <= 0f)
            {
                SetIntensityImmediate(target);
                return;
            }

            float from = CurrentIntensity;
            _intensityTween = DOVirtual.Float(from, target, _transitionSeconds, SetIntensityImmediate)
                .SetEase(Ease.InOutSine)
                .SetLink(gameObject);
        }

        /// <summary>段階由来の強度だけを更新する。実際の反映は <see cref="ApplyCurrentState"/> が行う。</summary>
        private void SetIntensityImmediate(float value)
        {
            CurrentIntensity = Mathf.Clamp01(value);
            ApplyCurrentState();
        }

        /// <summary>
        /// 現在の強度を砂粒と土埃の両系統へ流し込む。
        /// 段階が変わったとき（DOTween の毎フレーム補間を含む）と、
        /// 滞在状態が切り替わったときの両方からここへ入る。
        ///
        /// 砂も土埃も惑星固定なので、滞在に関係なく同じ強度で出す。
        /// ⚠️ フォグだけは地表に居るときのみ。軌道上で惑星全体が砂色に沈むのは誤り。
        /// </summary>
        private void ApplyCurrentState()
        {
            float effective = CurrentIntensity;

            // 砂も土埃も惑星固定なので、滞在に関係なく同じ強度で出す
            if (effective <= 0.001f)
            {
                RestoreFog();
                PushEffectProperties(0f);
                PushShellProperties(0f);
                return;
            }

            EnsureEffect();
            EnsureShellEffect();
            PushEffectProperties(effective);
            PushShellProperties(effective);

            // ⚠️ フォグだけは地表に居るときだけ。軌道上で惑星が砂色に沈むのは誤り。
            if (IsOnPlanetSurface()) ApplyFog(effective);
            else RestoreFog();
        }

        /// <summary>
        /// VFX の露出プロパティへ強度を流す。ホスト生成直後にも呼ぶこと。
        /// （生成しっぱなしだとスポーン数 0 のまま無音で死ぬ）
        ///
        /// 密度とアルファにはガストを掛ける。谷でも下限（<see cref="_gustDensityFloor"/> /
        /// <see cref="_gustAlphaFloor"/>）までしか落とさないので、砂嵐が完全に途切れることはない。
        /// </summary>
        private void PushEffectProperties(float effective)
        {
            if (_effect == null) return;

            float gust = effective > 0.001f ? EvaluateGust() : 0f;
            float density = Mathf.Lerp(_gustDensityFloor, 1f, gust);
            float alphaScale = Mathf.Lerp(_gustAlphaFloor, 1f, gust);

            _effect.SetFloat(GrainSpawnRateId, _maxGrainRate * effective * density);
            _effect.SetFloat(GrainAlphaId, _maxGrainAlpha * effective * alphaScale);
            _effect.SetFloat(GrainStretchId, _grainStretch);
            PushGrainSize();
            PushGrainAngularVelocity(gust);

            bool shouldRun = effective > 0.001f;
            if (_effect.enabled != shouldRun) _effect.enabled = shouldRun;
        }

        /// <summary>
        /// 砂粒のサイズ範囲を VFX へ流す。
        /// 低頻度ループから毎周期呼ぶので、Play Mode 中に Inspector をいじると
        /// その場で新しく生まれる砂粒に反映される（調整用）。
        ///
        /// ⚠ VFX 側の Set Size は lerp(A, B, 乱数) なので、最小・最大が逆でも壊れはしないが、
        ///    Inspector の見た目と食い違うのでここで並べ替えてから渡す。
        /// </summary>
        private void PushGrainSize()
        {
            if (_effect == null) return;

            // 0 は「既存シーンにフィールドが無くて読めなかった」ケースなので既定値へ落とす
            float min = _grainSizeMin > 0f ? _grainSizeMin : DefaultGrainSizeMin;
            float max = _grainSizeMax > 0f ? _grainSizeMax : DefaultGrainSizeMax;

            _effect.SetFloat(GrainSizeMinId, Mathf.Min(min, max));
            _effect.SetFloat(GrainSizeMaxId, Mathf.Max(min, max));
        }

        /// <summary>
        /// 砂の角速度ベクトル（軸 × rad/s）を VFX へ流す。
        /// VFX 側は Cross(角速度, 位置) で各粒子の接線速度を作るので、
        /// C# 側は「どの軸まわりに毎秒何度回すか」だけを渡せばよい。
        /// ガストで速さが変わる。
        /// </summary>
        private void PushGrainAngularVelocity(float gust)
        {
            if (_effect == null) return;

            Vector3 axis = _grainFlowAxis.sqrMagnitude < 1e-6f ? Vector3.up : _grainFlowAxis.normalized;
            float degPerSecond = _grainFlowSpeed * Mathf.Lerp(0.55f, 1f, gust);

            _effect.SetVector3(GrainAngularVelocityId, axis * (degPerSecond * Mathf.Deg2Rad));
        }

        /// <summary>
        /// 惑星を包む土埃の露出プロパティへ強度を流す。ホスト生成直後にも呼ぶこと。
        /// 砂粒と同じガストを掛けるので、両者の濃淡が揃う。
        /// </summary>
        private void PushShellProperties(float effective)
        {
            if (_shellEffect == null) return;

            float gust = effective > 0.001f ? EvaluateGust() : 0f;
            float density = Mathf.Lerp(_gustDensityFloor, 1f, gust);
            float alphaScale = Mathf.Lerp(_gustAlphaFloor, 1f, gust);

            _shellEffect.SetFloat(ShellSpawnRateId, _maxShellRate * effective * density);
            _shellEffect.SetFloat(ShellAlphaId, _maxShellAlpha * effective * alphaScale);

            bool shouldRun = effective > 0.001f;
            if (_shellEffect.enabled != shouldRun) _shellEffect.enabled = shouldRun;
        }

        /// <summary>
        /// 突風の強さ（0〜1）。Perlin ノイズを時間で進めるだけなので、
        /// 周期が規則的にならず、フレームをまたいでもなめらかにつながる。
        /// </summary>
        private float EvaluateGust()
        {
            float t = Time.time * _gustFrequency;
            float n = Mathf.PerlinNoise(t, 0.371f);

            // Perlin は 0.5 付近に寄るので、両端へ引き伸ばして強弱をはっきりさせる
            return Mathf.Clamp01(Mathf.SmoothStep(0.25f, 0.75f, n));
        }

        /// <summary>
        /// 砂粒の VFX を用意する。惑星ルート（このコンポーネントが付いている GameObject）の
        /// 子に置くことで惑星中心に固定される。
        ///
        /// ⚠️ ホスト自体は回さない。砂は VFX 側が
        ///    Cross(<c>GrainAngularVelocity</c>, 粒子の位置) で作る接線速度で流れる。
        ///
        /// ⚠️ 破棄済み参照からの作り直しはこれまでどおり面倒を見る
        ///    （Unity の == は破棄済みを null 扱いするので、下の生成へ抜ける）。
        /// </summary>
        private void EnsureEffect()
        {
            if (_sandstormAsset == null)
            {
                if (!_missingAssetWarned)
                {
                    _missingAssetWarned = true;
                    Debug.LogWarning("[HomePlanetSandstorm] VFX アセットが未設定なので砂嵐を出せない。", this);
                }
                return;
            }

            if (_effect != null && _effectHost != null) return;

            var host = new GameObject("HomePlanetSandstorm_VFX")
            {
                hideFlags = HideFlags.DontSave
            };
            host.transform.SetParent(transform, false);
            host.transform.localPosition = Vector3.zero;
            host.transform.localRotation = Quaternion.identity;

            _effectHost = host.transform;
            _effect = host.AddComponent<VisualEffect>();
            _effect.visualEffectAsset = _sandstormAsset;

            _effect.SetFloat(GrainSpawnRateId, 0f);

            // 作り直した直後は現在の強度を流し直さないと、スポーン数 0 のまま復活しない。
            PushEffectProperties(EffectiveIntensity);
        }

        /// <summary>
        /// 惑星を包む土埃のホストを用意する。惑星ルート（このコンポーネントが付いている GameObject）の
        /// 子にすることで、惑星中心に固定される。
        ///
        /// ⚠️ VFX 側はシステム空間が Local。粒子はホストのローカル空間に静止しているので、
        ///    ホスト自体をゆっくり回すことで「球面に沿って流れる」絵を作る。
        ///    こうすると演算ノード（Operator）を一切使わずに済む。
        /// </summary>
        private void EnsureShellEffect()
        {
            if (_dustShellAsset == null)
            {
                if (!_missingShellAssetWarned)
                {
                    _missingShellAssetWarned = true;
                    Debug.LogWarning("[HomePlanetSandstorm] 惑星を包む土埃の VFX アセットが未設定。", this);
                }
                return;
            }

            // 破棄済みの参照は Unity の == で null 扱いになるので、下の生成へ抜ける
            if (_shellEffect != null && _shellHost != null) return;

            var host = new GameObject("HomePlanetDustShell_VFX")
            {
                hideFlags = HideFlags.DontSave
            };
            host.transform.SetParent(transform, false);
            host.transform.localPosition = Vector3.zero;
            host.transform.localRotation = Quaternion.identity;

            _shellHost = host.transform;
            _shellEffect = host.AddComponent<VisualEffect>();
            _shellEffect.visualEffectAsset = _dustShellAsset;
            _shellEffect.SetFloat(ShellSpawnRateId, 0f);

            _lastShellRotateTime = Time.time;

            PushShellProperties(ShellEffectiveIntensity);
        }

        /// <summary>
        /// 土埃の層をゆっくり回す。低頻度ループから呼ぶので、経過時間は自前で測る。
        /// </summary>
        private void RotateShell()
        {
            if (_shellHost == null) return;

            float now = Time.time;
            float delta = Mathf.Max(0f, now - _lastShellRotateTime);
            _lastShellRotateTime = now;

            // フレーム落ちで飛ばないよう上限を掛ける
            delta = Mathf.Min(delta, 0.25f);

            Vector3 axis = _shellRotationAxis.sqrMagnitude < 1e-6f ? Vector3.up : _shellRotationAxis.normalized;
            _shellHost.Rotate(axis, _shellRotationSpeed * delta, Space.Self);
        }

        /// <summary>
        /// プレイヤーが惑星地表に滞在しているか。
        /// タイトル画面（惑星を周回する俯瞰カメラ）でも俯瞰モードでもないときだけ true。
        /// ⚠️ 今はフォグの出し分けにだけ使う。砂と土埃は滞在に関係なく出す。
        /// </summary>
        private bool IsOnPlanetSurface()
        {
            if (UIcanvasCtrl.IsTitleScreenActive) return false;

            var manager = CameraManager.Instance;
            if (manager == null || manager.UICanvasCtrl == null) return false;

            return !manager.UICanvasCtrl.onOverviewMode;
        }

        // ------------------------------------------------------------------
        // 低頻度ループ（ガストの追随 ＋ 滞在状態の追随）
        // ------------------------------------------------------------------

        /// <summary>
        /// ガストと滞在状態を低頻度で見直す。ガストがカクつかない程度に細かく回すが、
        /// それでも毎フレームではない（Update() を持たないための作り）。
        ///
        /// ここで VFX ホストの生存も見る。ホストは惑星ルートの子なので通常は消えないが、
        /// 何かの拍子に破棄されても段階変化を待たずに作り直せるようにしておく。
        /// </summary>
        private async UniTaskVoid RunWindLoopAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                bool onSurface = IsOnPlanetSurface();
                if (onSurface != _wasOnPlanetSurface)
                {
                    _wasOnPlanetSurface = onSurface;
                    ApplyCurrentState();
                }

                // 砂も土埃も常時回す。ガストが動き続けるので毎周期流し直す
                EnsureEffect();
                EnsureShellEffect();
                RotateShell();
                PushEffectProperties(CurrentIntensity);
                PushShellProperties(CurrentIntensity);

                // フォグは地表に居るときだけ
                if (onSurface) ApplyFog(CurrentIntensity);
                else RestoreFog();

                bool canceled = await UniTask
                    .Delay(TimeSpan.FromSeconds(_windRefreshSeconds), DelayType.DeltaTime,
                           PlayerLoopTiming.Update, token)
                    .SuppressCancellationThrow();

                if (canceled) return;
            }
        }

        // ------------------------------------------------------------------
        // フォグ
        // ------------------------------------------------------------------

        /// <summary>
        /// 遠距離だけを砂色に沈める。開始距離は固定なので、手前の視認性は強度によらず保たれる。
        /// 終端距離にはガストを掛け、ピークで視界が狭まり谷で開けるようにする。
        /// </summary>
        private void ApplyFog(float intensity)
        {
            if (!_driveFog) return;

            if (intensity <= 0.001f)
            {
                RestoreFog();
                return;
            }

            SaveFogOnce();

            float gust = EvaluateGust();
            float stormEnd = Mathf.Lerp(_fogEndDistanceStorm * 2.2f, _fogEndDistanceStorm, gust);

            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = Color.Lerp(_savedFogColor, _fogColor, intensity);
            RenderSettings.fogStartDistance = _fogStartDistance;
            RenderSettings.fogEndDistance = Mathf.Lerp(_fogEndDistanceClear, stormEnd, intensity);
        }

        private void SaveFogOnce()
        {
            if (_fogSaved) return;

            _savedFogEnabled = RenderSettings.fog;
            _savedFogMode = RenderSettings.fogMode;
            _savedFogColor = RenderSettings.fogColor;
            _savedFogStart = RenderSettings.fogStartDistance;
            _savedFogEnd = RenderSettings.fogEndDistance;
            _fogSaved = true;
        }

        /// <summary>
        /// フォグを触る前の状態へ戻す。RenderSettings はシーン共有のグローバル状態なので、
        /// カジノへ移動して惑星が非アクティブになったときも必ずここを通す。
        /// </summary>
        private void RestoreFog()
        {
            if (!_fogSaved) return;

            RenderSettings.fog = _savedFogEnabled;
            RenderSettings.fogMode = _savedFogMode;
            RenderSettings.fogColor = _savedFogColor;
            RenderSettings.fogStartDistance = _savedFogStart;
            RenderSettings.fogEndDistance = _savedFogEnd;
            _fogSaved = false;
        }
    }
}
