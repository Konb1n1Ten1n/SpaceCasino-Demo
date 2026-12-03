using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using SpaceCasino.NPC;
using SpaceCasino.Network;
using UnityEngine;

/// <summary>
/// カジノ惑星専用の装飾NPCスポーナー。
/// 捕獲・会話・セーブ連動を行わない徘徊専用NPC（装飾モブ）を惑星表面へ配置する。
/// 本星のワールドNPCを管理する NpcSpawnManager とは独立して動作する。
/// </summary>
public class CasinoPlanetMobSpawner : MonoBehaviour
{
    [Header("惑星参照")]
    [Tooltip("徘徊対象の惑星（静的惑星モードの PlanetCtrl を想定）")]
    [SerializeField] private PlanetCtrl _planetCtrl;
    public PlanetCtrl TargetPlanet => _planetCtrl;
    [Tooltip("惑星表面検出用のレイヤーマスク")]
    [SerializeField] private LayerMask _planetLayerMask;

    [Header("スポーン設定")]
    [Tooltip("スポーンする装飾NPCのデータリスト")]
    [SerializeField] private List<NpcDataSO> _npcDataList = new List<NpcDataSO>();
    [Tooltip("1種類あたりのスポーン体数")]
    [SerializeField, Min(1)] private int _spawnCountPerNpc = 2;

    [Header("スポーン分布の制約")]
    [Tooltip("惑星の北極（+Y）から測った極角の上限（度）。歩行可能な台地が惑星の一部しかない場合に使う。180 で従来どおり全方位")]
    [SerializeField, Range(1f, 180f)] private float _maxPolarAngleDeg = 180f;

    [Tooltip("スポーンを許可する着地点の半径下限（PlanetRadius に対する比）。崖や海など低い面を除外する。0 で無効")]
    [SerializeField, Range(0f, 1.5f)] private float _minSurfaceRadiusRatio = 0f;
    [Tooltip("スポーン位置同士の最小間隔判定半径")]
    [SerializeField] private float _npcCollisionCheckRadius = 1.5f;
    [Tooltip("スポーン位置探索の最大リトライ回数")]
    [SerializeField] private int _maxSpawnRetryCount = 30;

    [Header("装飾モブ設定")]
    [Tooltip("生成後に設定するレイヤー名。NPC会話用レイヤーから外すことで会話・捕獲プロンプトを無効化する")]
    [SerializeField] private string _decorativeMobLayerName = "Default";

    private readonly List<GameObject> _spawnedMobs = new List<GameObject>();
    private CancellationTokenSource _spawnCts;
    private bool _isSuspended;

    /// <summary>マルチプレイ同期用: モブ個体のスポーン直後に発火する。</summary>
    public event Action<NpcDataSO, GameObject> OnMobInstanceSpawned;

    /// <summary>マルチプレイ同期用: 生成済みモブを列挙する。</summary>
    public void CollectLiveInstances(List<(NpcDataSO data, GameObject instance)> results)
    {
        for (int i = 0; i < _spawnedMobs.Count; i++)
        {
            if (_spawnedMobs[i] != null && _spawnedMobs[i].TryGetComponent<RemoteNpcSourceTag>(out var tag) && tag.SourceData != null)
                results.Add((tag.SourceData, _spawnedMobs[i]));
        }
    }

    /// <summary>NpcIdから装飾モブのデータを解決する。</summary>
    public NpcDataSO FindNpcData(string npcId)
    {
        return _npcDataList.Find(data => data != null && data.NpcId == npcId);
    }

    private async UniTaskVoid Start()
    {
        if (_planetCtrl == null)
        {
            Debug.LogWarning("[CasinoPlanetMobSpawner] 惑星参照が設定されていません。");
            return;
        }

        // 惑星のメッシュキャッシュ構築・Pathfinder解決の完了を待つ
        await UniTask.WaitUntil(() => _planetCtrl.IsReady,
            cancellationToken: this.GetCancellationTokenOnDestroy());

        SpawnAllMobsAsync().Forget();
    }

    /// <summary>
    /// 装飾モブを全種スポーンする。停止中（他惑星に居る間）は何もしない。
    /// </summary>
    private async UniTaskVoid SpawnAllMobsAsync()
    {
        if (MultiplayerSession.IsGuest) return;
        if (_isSuspended) return;

        _spawnCts?.Cancel();
        _spawnCts?.Dispose();
        _spawnCts = CancellationTokenSource.CreateLinkedTokenSource(this.GetCancellationTokenOnDestroy());
        CancellationToken token = _spawnCts.Token;

        // 経路グラフの完成を待つ。カジノ惑星のグラフは「要求されるまで作らない」設定で、
        // 起動時は作られず、ワープで画面が覆われた瞬間に作られる。未構築のまま湧かせると
        // スポーン位置の通行判定が素通りし、歩き出しの経路探索も NotFound を返し続ける。
        // 停止（SuspendSpawning）はトークンを取り消すので、待ちの途中でも抜けられる。
        SphericalPathfinder pathfinder = _planetCtrl.Pathfinder;
        if (pathfinder != null && !pathfinder.IsGraphInitialized)
        {
            try
            {
                await UniTask.WaitUntil(() => pathfinder.IsGraphInitialized, cancellationToken: token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            if (_isSuspended) return;
        }

        int totalSpawned = 0;
        foreach (NpcDataSO npcData in _npcDataList)
        {
            if (_isSuspended) return;
            if (npcData == null || npcData.NpcPrefab == null) continue;

            for (int i = 0; i < _spawnCountPerNpc; i++)
            {
                if (_isSuspended) return;
                if (SpawnMobInstance(npcData)) totalSpawned++;

                // スポーン位置探索（Physicsリトライ）の負荷を分散するためフレームを跨ぐ
                try
                {
                    await UniTask.Yield(PlayerLoopTiming.Update, token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }

        Debug.Log($"[CasinoPlanetMobSpawner] 装飾モブのスポーン完了: {totalSpawned} 体");
    }

    /// <summary>
    /// 他惑星へ移動する際に呼ぶ。生成済みモブを破棄し、スポーンを停止する。
    /// </summary>
    public void SuspendSpawning()
    {
        _isSuspended = true;
        _spawnCts?.Cancel();

        for (int i = 0; i < _spawnedMobs.Count; i++)
        {
            if (_spawnedMobs[i] != null) Destroy(_spawnedMobs[i]);
        }
        _spawnedMobs.Clear();
    }

    /// <summary>
    /// カジノ惑星へ帰還した際に呼ぶ。装飾モブを再スポーンする（惑星は既に IsReady 済み）。
    /// </summary>
    public void ResumeSpawning()
    {
        if (MultiplayerSession.IsGuest) return;
        if (!_isSuspended) return;
        _isSuspended = false;
        SpawnAllMobsAsync().Forget();
    }

    private void OnDestroy()
    {
        // 破棄後に ResumeSpawning 経由で SpawnAllMobsAsync が呼ばれても
        // 破棄済みCTSに触れないよう、null を代入して切り離す
        _isSuspended = true;
        _spawnCts?.Cancel();
        _spawnCts?.Dispose();
        _spawnCts = null;
    }

    /// <summary>
    /// 装飾モブを1体スポーンする
    /// </summary>
    /// <returns>スポーンに成功したか</returns>
    private bool SpawnMobInstance(NpcDataSO npcData)
    {
        Vector3 spawnPosition = FindSpawnPosition();
        if (spawnPosition == Vector3.zero)
        {
            Debug.LogWarning($"[CasinoPlanetMobSpawner] スポーン位置が見つかりません: {npcData.NpcId}");
            return false;
        }

        GameObject instance = Instantiate(npcData.NpcPrefab, spawnPosition, GetSurfaceRotation(spawnPosition));
        SpaceCasino.PlanetEnvironment.HomePlanet.HomePlanetUniformLight.ApplyRenderingLayer(instance);

        // ⚠️ レイヤーを Default へ変える前に、既存モブとの物理衝突を切っておく。
        // SphericalMovement の IgnoreLayerCollision はレイヤー "NPC" 同士にしか効かないため、
        // Default へ移した装飾モブだけが互いに押し合い、柵などに挟まれると床をすり抜ける。
        IgnoreCollisionWithSpawnedMobs(instance);

        _spawnedMobs.Add(instance);

        // 装飾モブはNPC会話レイヤーから外し、会話・捕獲プロンプトの対象外にする
        int decorativeLayer = LayerMask.NameToLayer(_decorativeMobLayerName);
        if (decorativeLayer >= 0)
        {
            SetLayerRecursively(instance.transform, decorativeLayer);
        }

        if (instance.TryGetComponent<NPCBrain>(out NPCBrain brain))
        {
            brain.Initialize(npcData, _planetCtrl);
        }
        else
        {
            Debug.LogWarning($"[CasinoPlanetMobSpawner] NPCBrain が見つかりません: {npcData.NpcId}");
        }

        RemoteNpcSourceTag sourceTag = instance.AddComponent<RemoteNpcSourceTag>();
        sourceTag.SourceData = npcData;
        OnMobInstanceSpawned?.Invoke(npcData, instance);

        return true;
    }

    /// <summary>
    /// 惑星表面上のランダムなスポーン位置を探す（既存モブとの重複・通行不可ノードを避ける）
    /// </summary>
    private Vector3 FindSpawnPosition()
    {
        Vector3 planetCenter = _planetCtrl.transform.position;
        float planetRadius = _planetCtrl.PlanetRadius;
        SphericalPathfinder pathfinder = _planetCtrl.Pathfinder;
        bool useGraphSpawnPoint = pathfinder != null;

        for (int i = 0; i < _maxSpawnRetryCount; i++)
        {
            Vector3 candidate;
            if (useGraphSpawnPoint && pathfinder.TryGetSpawnPoint(out candidate))
            {
                // 最大連結成分かつ許可された舗装面のノードを優先する
            }
            else
            {
                // グラフが未初期化、または候補がない場合は従来のレイキャストへフォールバックする
                useGraphSpawnPoint = false;
                Vector3 randomDir = GetRandomSpawnDirection();
                Vector3 rayOrigin = planetCenter + randomDir * (planetRadius + 5f);
                Vector3 rayDir = (planetCenter - rayOrigin).normalized;

                if (!Physics.Raycast(
                        rayOrigin,
                        rayDir,
                        out RaycastHit hit,
                        planetRadius + 10f,
                        _planetLayerMask))
                {
                    continue;
                }

                candidate = hit.point;
            }

            // 崖・海など低い面を除外する（台地の上だけに湧かせる）
            if (_minSurfaceRadiusRatio > 0f &&
                Vector3.Distance(candidate, planetCenter) < planetRadius * _minSurfaceRadiusRatio)
            {
                continue;
            }

            // 既存モブとの重複チェック
            bool overlapMob = false;
            for (int n = 0; n < _spawnedMobs.Count; n++)
            {
                if (_spawnedMobs[n] == null) continue;
                if (Vector3.Distance(_spawnedMobs[n].transform.position, candidate) < _npcCollisionCheckRadius * 2f)
                {
                    overlapMob = true;
                    break;
                }
            }
            if (overlapMob) continue;

            // A*ノードグラフ上で通行可能かチェック
            if (pathfinder != null)
            {
                SphericalPathfinder.PathNode nearestNode = pathfinder.GetNearestNode(candidate);
                if (nearestNode != null && !nearestNode.Walkable)
                {
                    continue;
                }
            }

            return candidate;
        }

        return Vector3.zero;
    }

    /// <summary>
    /// スポーン方向をランダムに生成する。
    /// _maxPolarAngleDeg が 180 未満のときは北極（+Y）を中心とするキャップ内へ限定し、
    /// キャップ内で面積が一様になるよう cos の線形補間でサンプリングする。
    /// </summary>
    private Vector3 GetRandomSpawnDirection()
    {
        if (_maxPolarAngleDeg >= 180f)
        {
            return UnityEngine.Random.onUnitSphere;
        }

        // 面積一様サンプリング: cosθ を [cos(θmax), 1] の一様乱数で選ぶ
        float cosMax = Mathf.Cos(_maxPolarAngleDeg * Mathf.Deg2Rad);
        float cosTheta = Mathf.Lerp(cosMax, 1f, UnityEngine.Random.value);
        float sinTheta = Mathf.Sqrt(Mathf.Max(0f, 1f - cosTheta * cosTheta));
        float phi = UnityEngine.Random.value * Mathf.PI * 2f;

        return new Vector3(
            sinTheta * Mathf.Cos(phi),
            cosTheta,
            sinTheta * Mathf.Sin(phi));
    }

    /// <summary>
    /// 惑星表面に垂直な回転を返す
    /// </summary>
    private Quaternion GetSurfaceRotation(Vector3 surfacePosition)
    {
        Vector3 up = (surfacePosition - _planetCtrl.transform.position).normalized;
        return Quaternion.FromToRotation(Vector3.up, up);
    }

    /// <summary>
    /// 生成した装飾モブと、既に生成済みの装飾モブとの物理衝突を無効化する。
    /// 本星の世界NPC（レイヤー NPC 同士は衝突無効）と挙動を揃えるための措置。
    /// 分離力（SphericalMovement.ApplySeparation）による間隔維持はそのまま働く。
    /// </summary>
    private void IgnoreCollisionWithSpawnedMobs(GameObject instance)
    {
        Collider[] newColliders = instance.GetComponentsInChildren<Collider>(true);
        if (newColliders.Length == 0) return;

        for (int i = 0; i < _spawnedMobs.Count; i++)
        {
            if (_spawnedMobs[i] == null) continue;

            Collider[] existingColliders = _spawnedMobs[i].GetComponentsInChildren<Collider>(true);
            for (int a = 0; a < newColliders.Length; a++)
            {
                if (newColliders[a] == null) continue;

                for (int b = 0; b < existingColliders.Length; b++)
                {
                    if (existingColliders[b] == null) continue;
                    Physics.IgnoreCollision(newColliders[a], existingColliders[b], true);
                }
            }
        }
    }

    private static void SetLayerRecursively(Transform root, int layer)
    {
        root.gameObject.layer = layer;
        for (int i = 0; i < root.childCount; i++)
        {
            SetLayerRecursively(root.GetChild(i), layer);
        }
    }
}
