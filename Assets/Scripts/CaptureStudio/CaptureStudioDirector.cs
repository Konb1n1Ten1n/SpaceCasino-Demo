#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;

namespace SpaceCasino.Capture
{
    /// <summary>
    /// Steam ストア素材（スクリーンショット / 予告編）撮影用のディレクター。
    ///
    /// 撮影専用シーン（CaptureStudio）に配置して使用する。
    /// Play 時に対象ゲームシーン（HomeScene / CasinoScene 等）を加算ロードし、
    /// 惑星のビルドオブジェクト復元（PlanetCtrl.IsReady）を待ってから、
    /// 撮影カメラ（CinemachineBrain 付き）以外のカメラを無効化し、Timeline を再生する。
    ///
    /// クラス全体を #if UNITY_EDITOR で囲っているため、本リリースのプレイヤービルドには
    /// 一切含まれない。撮影シーン自体も Build Settings に登録しないこと。
    /// </summary>
    [DisallowMultipleComponent]
    public class CaptureStudioDirector : MonoBehaviour
    {
        [Header("撮影対象シーン")]
        [Tooltip("加算ロードするゲームシーン名（例: HomeScene / CasinoScene）")]
        [SerializeField] private string _targetSceneName = "HomeScene";

        [Tooltip("加算ロード後、対象シーンをアクティブにしてスカイボックス／ライティングを反映する")]
        [SerializeField] private bool _setTargetSceneActive = true;

        [Header("再生対象")]
        [Tooltip("撮影カメラシーケンスの Timeline を持つ PlayableDirector")]
        [SerializeField] private PlayableDirector _director;

        [Header("待機設定")]
        [Tooltip("PlanetCtrl.IsReady を待つ最大秒数")]
        [SerializeField, Min(0f)] private float _maxWaitSeconds = 30f;

        [Tooltip("シーン準備完了後、Timeline 再生までの追加待機秒数（演出安定用）")]
        [SerializeField, Min(0f)] private float _extraDelaySeconds = 1.0f;

        [Header("カメラ制御")]
        [Tooltip("加算ロードしたシーン内の既存カメラを無効化し、撮影カメラのみ有効にする")]
        [SerializeField] private bool _disableGameplayCameras = true;

        [Tooltip("撮影に使うカメラ（CinemachineBrain 付き）。未設定なら Camera.main を使用")]
        [SerializeField] private Camera _captureCamera;

        [Header("自動再生")]
        [Tooltip("Play 開始時に自動でシーケンスを開始する")]
        [SerializeField] private bool _autoRunOnPlay = true;

        [Header("賑わい演出（建築オブジェクトのランタイム配置）")]
        [Tooltip("撮影時に惑星へ建築オブジェクトをランダム配置して賑わいを出す（ランタイムのみ・保存されない）")]
        [SerializeField] private bool _populatePlanet = true;

        [Tooltip("配置する建築オブジェクトの数")]
        [SerializeField, Min(0)] private int _populateCount = 40;

        [Tooltip("配置候補の建築オブジェクトプレハブ（未設定なら配置しない）")]
        [SerializeField] private List<GameObject> _buildPrefabs = new List<GameObject>();

        private CancellationTokenSource _cts;

        private void OnEnable()
        {
            if (!_autoRunOnPlay)
                return;

            _cts = new CancellationTokenSource();
            RunAsync(_cts.Token).Forget();
        }

        private void OnDisable()
        {
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = null;
        }

        /// <summary>
        /// 撮影シーケンス一式を実行する。Inspector のコンテキストメニューからも手動実行可能。
        /// </summary>
        [ContextMenu("撮影シーケンスを実行")]
        public void RunManually()
        {
            if (!Application.isPlaying)
            {
                Debug.LogWarning("[CaptureStudio] Play Mode でのみ実行できます");
                return;
            }

            _cts?.Cancel();
            _cts?.Dispose();
            _cts = new CancellationTokenSource();
            RunAsync(_cts.Token).Forget();
        }

        private async UniTaskVoid RunAsync(CancellationToken token)
        {
            if (!Application.isPlaying)
                return;

            if (_captureCamera == null)
                _captureCamera = Camera.main;

            // 1) 対象シーンを加算ロード（未ロードの場合のみ）
            Scene target = SceneManager.GetSceneByName(_targetSceneName);
            if (!target.isLoaded)
            {
                Debug.Log($"[CaptureStudio] '{_targetSceneName}' を加算ロードします");
                await SceneManager
                    .LoadSceneAsync(_targetSceneName, LoadSceneMode.Additive)
                    .ToUniTask(cancellationToken: token);
            }

            // 対象シーンをアクティブ化して、スカイボックス／ライティング（星空など）を反映
            if (_setTargetSceneActive)
            {
                Scene loaded = SceneManager.GetSceneByName(_targetSceneName);
                if (loaded.IsValid() && loaded.isLoaded)
                    SceneManager.SetActiveScene(loaded);
            }

            // 2) PlanetCtrl.IsReady を待機（惑星のビルドオブジェクト復元完了を待つ）
            await WaitForPlanetReadyAsync(token);

            // 2.5) 賑わい演出：建築オブジェクトをランタイム配置（保存・出荷されない）
            if (_populatePlanet)
                PopulatePlanet();

            // 3) 撮影カメラ以外のカメラを無効化
            if (_disableGameplayCameras)
                DisableForeignCameras();

            // 4) 演出安定用の追加待機
            if (_extraDelaySeconds > 0f)
                await UniTask.Delay(TimeSpan.FromSeconds(_extraDelaySeconds), cancellationToken: token);

            // 5) Timeline 再生（Recorder の録画開始と同期させる）
            if (_director != null)
            {
                Debug.Log("[CaptureStudio] Timeline を再生します（動画は Recorder、静止画は撮影キーで取得）");
                _director.time = 0d;
                _director.Play();
            }
            else
            {
                Debug.LogWarning("[CaptureStudio] PlayableDirector が未設定です。カメラ準備のみ完了しました");
            }
        }

        /// <summary>
        /// 惑星の建築オブジェクト復元完了（PlanetCtrl.IsReady）を待つ。
        /// タイムアウトした場合は警告を出してそのまま続行する。
        /// </summary>
        private async UniTask WaitForPlanetReadyAsync(CancellationToken token)
        {
            float elapsed = 0f;
            while (elapsed < _maxWaitSeconds)
            {
                PlanetCtrl planet = FindAnyObjectByType<PlanetCtrl>();
                if (planet != null && planet.IsReady)
                {
                    Debug.Log("[CaptureStudio] PlanetCtrl.IsReady = true。撮影準備完了");
                    return;
                }

                await UniTask.Yield(PlayerLoopTiming.Update, token);
                elapsed += Time.unscaledDeltaTime;
            }

            Debug.LogWarning(
                $"[CaptureStudio] PlanetCtrl.IsReady を {_maxWaitSeconds} 秒待機しましたが完了しませんでした。そのまま続行します");
        }

        /// <summary>
        /// 賑わい演出用に、惑星のメッシュナビ点へ建築オブジェクトをランダム配置する。
        /// ランタイム（Play 中）にのみ生成され、セーブデータにも実シーンにも保存されない。
        /// 配置ロジックは PlanetCtrl のエディタ用ランダム配置に合わせ、オブジェクトの
        /// 下方向を惑星中心へ向けて surface に立たせる。
        /// </summary>
        private void PopulatePlanet()
        {
            PlanetCtrl planet = FindAnyObjectByType<PlanetCtrl>();
            if (planet == null)
            {
                Debug.LogWarning("[CaptureStudio] PlanetCtrl が見つからず賑わい配置をスキップしました");
                return;
            }

            List<GameObject> prefabs = new List<GameObject>();
            foreach (GameObject p in _buildPrefabs)
            {
                if (p != null)
                    prefabs.Add(p);
            }

            if (prefabs.Count == 0)
            {
                Debug.LogWarning("[CaptureStudio] 配置プレハブが未設定のため賑わい配置をスキップしました");
                return;
            }

            if (!planet.TryGetMeshNavigationGraph(out Vector3[] points, out _) || points == null || points.Length == 0)
            {
                Debug.LogWarning("[CaptureStudio] メッシュナビ点が取得できず賑わい配置をスキップしました");
                return;
            }

            // ナビ点のインデックスをシャッフル（重複しない点に散らす）
            List<int> indices = new List<int>(points.Length);
            for (int i = 0; i < points.Length; i++)
                indices.Add(i);
            for (int i = indices.Count - 1; i > 0; i--)
            {
                int j = UnityEngine.Random.Range(0, i + 1);
                (indices[i], indices[j]) = (indices[j], indices[i]);
            }

            int count = Mathf.Min(_populateCount, indices.Count);
            Vector3 center = planet.transform.position;
            int placed = 0;

            for (int k = 0; k < count; k++)
            {
                Vector3 pos = points[indices[k]];
                GameObject prefab = prefabs[UnityEngine.Random.Range(0, prefabs.Count)];
                GameObject go = Instantiate(prefab, planet.transform);
                go.transform.position = pos;

                Vector3 dirToCenter = (center - pos).normalized;
                if (dirToCenter == Vector3.zero)
                    dirToCenter = Vector3.down;

                Quaternion baseRotation = Quaternion.FromToRotation(Vector3.down, dirToCenter);
                float yaw = UnityEngine.Random.Range(0, 8) * 45f;
                go.transform.rotation = Quaternion.AngleAxis(yaw, -dirToCenter) * baseRotation;
                placed++;
            }

            Debug.Log($"[CaptureStudio] 建築オブジェクトを {placed} 個配置しました（賑わい演出）");
        }

        /// <summary>
        /// 撮影カメラ以外のすべてのカメラ・AudioListener を無効化し、
        /// 撮影カメラの CinemachineBrain 出力のみが録画されるようにする。
        /// </summary>
        private void DisableForeignCameras()
        {
            Camera[] cameras = FindObjectsByType<Camera>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            foreach (Camera cam in cameras)
            {
                if (cam == _captureCamera)
                    continue;

                cam.enabled = false;
                if (cam.TryGetComponent(out AudioListener listener))
                    listener.enabled = false;
            }

            if (_captureCamera != null && _captureCamera.TryGetComponent(out AudioListener captureListener))
                captureListener.enabled = true;
        }
    }
}
#endif
