using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using SpaceCasino.Network;
using SpaceCasino.NPC;
using Unity.Mathematics;
using UnityEngine;

namespace SpaceCasino.PlanetEnvironment.HomePlanet
{
    public sealed partial class HomePlanetTerrainApplier
    {
        public HomePlanetTerrainDeformation TerrainDeformation { get; private set; }
        public bool IsTerrainEditingBusy { get; private set; }
        public string TerrainEditingError { get; private set; }
        public event Action OnTerrainEdited;
        public int TerrainRevision => TerrainDeformation?.Revision ?? 0;
        public double LastTerrainEditMilliseconds { get; private set; }
        bool _invalidTerrainSave;
        HomePlanetTerrainResult _localTerrainForReturn;
        HomePlanetTerrainDeformation _localDeformationForReturn;
        HomePlanetGrowthState _localGrowthForReturn;
        uint _localSeedForReturn;
        bool _localInvalidSaveForReturn;
        bool _restoringLocalTerrain;
        bool _applyingHostTerrain;

        // 草むら小の5株が根元から広がる分と、境界の三角形で変わる法線を含める。
        const float GrassGroundingBrushMargin = 1.5f;

        // 参加前のメッシュと編集モデルを保持し、切断時は再生成を待たず同じ保存状態へ戻す。
        void PreserveLocalTerrainForReturn()
        {
            if (_localTerrainForReturn != null || _isHostTerrainApplied) return;
            _localTerrainForReturn = _terrainResult;
            _localTerrainForReturn.LakeSurfaceMesh = _generatedLakeSurfaceMesh;
            _localTerrainForReturn.LakeSurfaceFillRatio = _appliedLakeFillRatio;
            _localDeformationForReturn = TerrainDeformation;
            _localSeedForReturn = _terrainSeed;
            _localGrowthForReturn = _hasAppliedGrowthState ? _appliedGrowthState :
                HomePlanetGrowth.Evaluate(0, _profile, SaveManager.Instance?.MaxReachedGrowthStage ?? 0);
            _localInvalidSaveForReturn = _invalidTerrainSave;
        }

        /// <summary>ゲストの保存抑止を解除する前に、自分の地形へ同期的に戻す。配置物の上下補正はしない。</summary>
        public bool RestoreLocalTerrainFromVisit()
        {
            if (_localTerrainForReturn == null) return false;
            var localResult = _localTerrainForReturn;
            float[] remoteRadii = TerrainDeformation?.CopyRadii();
            var actors = new List<SphericalMovement>();
            if (TryGetComponent<PlanetCtrl>(out var planet))
                foreach (var actor in FindObjectsByType<SphericalMovement>(FindObjectsSortMode.None))
                    if (actor.Planet == planet) { actor.BeginTerrainEdit(); actors.Add(actor); }
            _localTerrainForReturn = null;
            DisposeGeneratedTerrain();
            _hasHostGrowth = false;
            _restoringLocalTerrain = true;
            try
            {
                if (!ApplyGeneratedResult(localResult, _localSeedForReturn))
                    throw new InvalidOperationException("自分の地形を復元できませんでした。");
                ApplyGrowthStateImmediate(_localGrowthForReturn, CurrentGrowthStage, false);
                if (remoteRadii != null)
                    foreach (var actor in actors) actor.FollowEditedTerrain(transform, TerrainDeformation, remoteRadii);
                Physics.SyncTransforms();
                FindFirstObjectByType<Home_CameraMoveCtrl>()?.RefreshAfterTerrainEdit(transform);
                return true;
            }
            catch (Exception ex)
            {
                SaveManager.Instance?.BlockInvalidTerrainSave(ex.Message);
                throw;
            }
            finally
            {
                _restoringLocalTerrain = false;
                _localDeformationForReturn = null;
                foreach (var actor in actors) if (actor != null) actor.EndTerrainEdit();
            }
        }

        void InitializeTerrainEditing(HomePlanetTerrainResult result, uint seed)
        {
            if (_restoringLocalTerrain)
            {
                TerrainDeformation = _localDeformationForReturn;
                _invalidTerrainSave = _localInvalidSaveForReturn;
                TerrainEditingError = null;
                return;
            }
            TerrainEditingError = null;
            _invalidTerrainSave = false;
            TerrainDeformation = new HomePlanetTerrainDeformation(seed, _profile, result.Mesh);
            if (_applyingHostTerrain) return;
            byte[] data = SaveManager.Instance?.HomePlanetTerrainEdits;
            if (data == null || data.Length == 0) return;
            try
            {
                TerrainDeformation.Decode(data);
                WriteEditedMeshData(result);
                if (result.LakeSurfaceMesh != null) Destroy(result.LakeSurfaceMesh);
                result.LakeSurfaceMesh = HomePlanetTerrainGenerator.RebuildLakeSurfaceMesh(result, _profile, result.LakeSurfaceFillRatio);
                _generatedLakeSurfaceMesh = result.LakeSurfaceMesh;
            }
            catch (Exception ex)
            {
                _invalidTerrainSave = true;
                TerrainEditingError = ex.Message;
                SaveManager.Instance?.BlockInvalidTerrainSave(ex.Message);
            }
        }

        public TerrainFlattenQuote QuoteFlatten(Vector3 worldPoint, float radius, float height)
        {
            if (TerrainDeformation == null) return new TerrainFlattenQuote { Error = "地形の準備ができていません。" };
            TerrainFlattenQuote quote = TerrainDeformation.QuoteFlatten(
                transform.InverseTransformDirection((worldPoint - transform.position).normalized), radius, height);
            string unavailable = GetTerrainEditingUnavailableReason(worldPoint, radius);
            if (!string.IsNullOrEmpty(unavailable)) quote.Error = unavailable;
            return quote;
        }

        public string GetTerrainEditingUnavailableReason(Vector3 worldPoint, float radius)
        {
            if (_invalidTerrainSave) return "整地データが不正なため保存と整地を停止しています。";
            if (!IsApplied || TerrainDeformation == null) return "地形を準備しています。";
            if (MultiplayerSession.IsGuest) return "整地できるのは惑星の持ち主だけです。";
            if (IsTerrainEditingBusy) return "整地を反映しています。";
            if (!IsGrowthVisualSettled) return "惑星の演出が終わるまでお待ちください。";
            if (SaveManager.Instance == null || !SaveManager.Instance.CanWriteSlotThumbnail) return "現在は整地できません。";
            if (!TryGetComponent<PlanetCtrl>(out var planet)) return "惑星が見つかりません。";
            var area = HomePlanetActivityArea.ForPlanet(planet);
            if (area == null || !area.IsReady || (!area.Bounds.IsUnlimited && area.Bounds.DistanceToBoundary(worldPoint) < radius))
                return "ブラシ全体を活動範囲内に収めてください。";
            return null;
        }

        public bool RaycastTerrain(Ray ray, out RaycastHit hit)
        {
            hit = default;
            return _terrainCollider != null && _terrainCollider.Raycast(ray, out hit, 1000f);
        }

        public async UniTask<bool> ApplyFlattenAsync(TerrainFlattenQuote quote, CancellationToken cancellationToken)
        {
            TerrainEditingError = null;
            if (TerrainDeformation == null || !TerrainDeformation.IsCurrent(quote))
            {
                TerrainEditingError = "地形が変わったため見積りを更新してください。";
                return false;
            }
            Vector3 point = transform.position + transform.TransformDirection(quote.LocalDirection) * TerrainDeformation.BaseRadius;
            string reason = GetTerrainEditingUnavailableReason(point, quote.BrushRadius);
            if (reason != null) { TerrainEditingError = reason; return false; }
            if (!quote.HasChanges) return true;
            if (!TryGetComponent<PlanetCtrl>(out var planet))
            { TerrainEditingError = "惑星が見つかりません。"; return false; }
            var save = SaveManager.Instance;
            if (save.TerrainChipBalance < quote.Cost) { TerrainEditingError = "チップが足りません。"; return false; }
            cancellationToken.ThrowIfCancellationRequested();
            IsTerrainEditingBusy = true;
            var timer = System.Diagnostics.Stopwatch.StartNew();
            float[] oldRadii = TerrainDeformation.CopyRadii();
            int oldRevision = TerrainRevision;
            var moved = new List<GameObject>();
            var positions = new List<Vector3>();
            var rotations = new List<Quaternion>();
            var nextPositions = new List<Vector3>();
            var actors = new List<SphericalMovement>();
            bool committed = false;
            try
            {
                planet.CollectPlacedObjects(moved);
                foreach (var crystal in _rawCrystalObjects) if (crystal != null && !moved.Contains(crystal)) moved.Add(crystal);
                // 表示とコライダーを触る前に、すべての移動先を計算して失敗を検出する。
                foreach (GameObject obj in moved)
                {
                    Vector3 old = obj.transform.position;
                    positions.Add(old);
                    rotations.Add(obj.transform.rotation);
                    Vector3 local = transform.InverseTransformPoint(old);
                    Vector3 direction = local.normalized;
                    float delta = TerrainDeformation.SampleRadius(direction, quote.Radii) - TerrainDeformation.SampleRadius(direction, oldRadii);
                    nextPositions.Add(old + transform.TransformVector(direction * delta));
                }
                foreach (SphericalMovement actor in FindObjectsByType<SphericalMovement>(FindObjectsSortMode.None))
                    if (actor.Planet == planet) { actor.BeginTerrainEdit(); actors.Add(actor); }
                TerrainDeformation.Commit(quote);
                byte[] encoded = TerrainDeformation.Encode();
                ApplyEditedGeometry();
                for (int i = 0; i < moved.Count; i++) if (moved[i] != null) moved[i].transform.position = nextPositions[i];
                for (int i = 0; i < moved.Count; i++)
                {
                    GameObject obj = moved[i];
                    if (obj != null && obj.TryGetComponent<PlacedObjectMarker>(out var marker) &&
                        marker.DataIndex == GrassBuildObjectDataIndex)
                    {
                        Vector3 grassDirection = transform.InverseTransformPoint(obj.transform.position).normalized;
                        float angularDistance = Mathf.Atan2(
                            Vector3.Cross(grassDirection, quote.LocalDirection).magnitude,
                            Vector3.Dot(grassDirection, quote.LocalDirection)) * TerrainDeformation.BaseRadius;
                        if (angularDistance <= quote.BrushRadius + GrassGroundingBrushMargin)
                            TryGroundGrassBuildObject(obj.transform);
                    }
                }
                foreach (var actor in actors) actor.FollowEditedTerrain(transform, TerrainDeformation, oldRadii);
                Physics.SyncTransforms();
                planet.NotifyPlacedObjectsMoved(moved, false);
                planet.RefreshTerrainSnapCache();
                if (!save.TryCommitTerrainEdit(encoded, quote.Cost)) throw new InvalidOperationException("残高または保存状態が変わったため整地を中止しました。");
                committed = true;
                FindFirstObjectByType<Home_CameraMoveCtrl>()?.RefreshAfterTerrainEdit(transform);
                try { OnTerrainEdited?.Invoke(); }
                catch (Exception ex) { Debug.LogError($"[整地] 同期通知に失敗しました: {ex}"); }
                await RefreshEditedNavigationAsync(planet, quote.LocalDirection, quote.BrushRadius, cancellationToken);
                return true;
            }
            catch (Exception ex)
            {
                if (!committed)
                {
                    TerrainDeformation.Restore(oldRadii, oldRevision);
                    ApplyEditedGeometry();
                    for (int i = 0; i < positions.Count; i++)
                    {
                        if (moved[i] == null) continue;
                        moved[i].transform.position = positions[i];
                        moved[i].transform.rotation = rotations[i];
                    }
                    foreach (var actor in actors) actor.RollbackTerrainEditPosition();
                    Physics.SyncTransforms();
                    planet.NotifyPlacedObjectsMoved(moved, false);
                    planet.RefreshTerrainSnapCache();
                }
                TerrainEditingError = ex is OperationCanceledException ? "整地の更新が中断されました。" : ex.Message;
                if (!(ex is OperationCanceledException)) Debug.LogError($"[整地] {ex}");
                // 確定後の経路更新が中断した場合も、支払い済みの地形を失わない。
                if (committed && planet != null) planet.Pathfinder?.RebuildGraph();
                return committed;
            }
            finally
            {
                foreach (var actor in actors) if (actor != null) actor.EndTerrainEdit();
                IsTerrainEditingBusy = false;
                timer.Stop(); LastTerrainEditMilliseconds = timer.Elapsed.TotalMilliseconds;
                Debug.Log($"[整地] 確定={committed} 世代={TerrainRevision} 料金={(committed ? quote.Cost : 0)} 時間={LastTerrainEditMilliseconds:F1}ms");
            }
        }

        /// <summary>ネットワークではホストの最終頂点を適用し、料金もローカル保存も変更しない。</summary>
        public void ApplyRemoteTerrain(byte[] data, int revision)
        {
            if (!MultiplayerSession.IsGuest || TerrainDeformation == null) throw new InvalidOperationException("ゲストの地形が未準備です。");
            _terrainResult.Water = HomePlanetTerrainSnapshotCodec.Decode(data, TerrainDeformation, revision, _profile.ErosionResolution);
            ApplyEditedGeometry();
            FindFirstObjectByType<Home_CameraMoveCtrl>()?.RefreshAfterTerrainEdit(transform);
            if (TryGetComponent<PlanetCtrl>(out var planet)) planet.RefreshTerrainSnapCache();
            RefreshDebugVegetationAfterTerrainEdit();
        }

        public byte[] CaptureTerrainEdits() => TerrainDeformation?.Encode();

        public byte[] CaptureTerrainSnapshot() => HomePlanetTerrainSnapshotCodec.Encode(TerrainDeformation, _terrainResult.Water);

        public async UniTask RefreshEditedNavigationAsync(PlanetCtrl planet, Vector3 localDirection, float radius, CancellationToken ct)
        {
            if (planet != null && planet.Pathfinder != null)
                await planet.Pathfinder.RefreshTerrainAreaAsync(this, localDirection, radius, ct);
        }

        void ApplyEditedGeometry()
        {
            WriteEditedMeshData(_terrainResult);
            _terrainCollider.sharedMesh = null;
            Physics.BakeMesh(_generatedTerrainMesh.GetInstanceID(), false);
            _terrainCollider.sharedMesh = _generatedTerrainMesh;
            Physics.SyncTransforms();
            ReplaceLakeSurfaceMesh(HomePlanetTerrainGenerator.RebuildLakeSurfaceMesh(_terrainResult, _profile, _appliedLakeFillRatio));
        }

        void WriteEditedMeshData(HomePlanetTerrainResult result)
        {
            var model = TerrainDeformation;
            var vertices = new Vector3[model.VertexCount];
            for (int i = 0; i < vertices.Length; i++)
            {
                vertices[i] = model.Vertex(i);
                float r = vertices[i].magnitude;
                result.TerrainVertexRadii[i] = r;
                result.TerrainVertexHeights[i] = (r - model.BaseRadius) / Mathf.Max(0.00001f, _profile.ElevationScale);
                int face = i / (model.Resolution * model.Resolution), offset = i % (model.Resolution * model.Resolution);
                float2 uv = CubeSphereGrid.GridToUv(offset % model.Resolution, offset / model.Resolution, model.Resolution);
                float2 cell = CubeSphereGrid.UvToGrid(uv.x, uv.y, _profile.ErosionResolution);
                int ci = face * _profile.ErosionResolution * _profile.ErosionResolution +
                    Mathf.Clamp(Mathf.RoundToInt(cell.y), 0, _profile.ErosionResolution - 1) * _profile.ErosionResolution +
                    Mathf.Clamp(Mathf.RoundToInt(cell.x), 0, _profile.ErosionResolution - 1);
                int lakeIndex = result.Water != null ? result.Water.LakeIndexPerCell[ci] : -1;
                result.SubmergedVertices[i] = result.MaxSubmergedVertices[i] = false;
                if (lakeIndex >= 0)
                {
                    var lake = result.Water.Lakes[lakeIndex];
                    float level = Mathf.Lerp(lake.BottomHeight, lake.SpillHeight, _appliedLakeFillRatio);
                    result.SubmergedVertices[i] = result.TerrainVertexHeights[i] < level;
                    result.MaxSubmergedVertices[i] = result.TerrainVertexHeights[i] < lake.SpillHeight;
                }
            }
            result.Mesh.vertices = vertices;
            result.Mesh.RecalculateNormals();
            // 面ごとに分かれた法線を同位置で平均し、継ぎ目をなくす。
            Vector3[] normals = result.Mesh.normals;
            var sums = new Dictionary<Vector3Int, Vector3>();
            for (int i = 0; i < vertices.Length; i++)
            {
                var key = Vector3Int.RoundToInt(model.Directions[i] * 100000f);
                sums.TryGetValue(key, out Vector3 sum); sums[key] = sum + normals[i];
            }
            for (int i = 0; i < vertices.Length; i++) normals[i] = sums[Vector3Int.RoundToInt(model.Directions[i] * 100000f)].normalized;
            result.Mesh.normals = normals;
            result.Mesh.RecalculateBounds();
            Vector3[] snap = result.BuildSnapMesh.vertices;
            for (int i = 0; i < snap.Length; i++) snap[i] = snap[i].normalized * model.SampleRadius(snap[i]);
            result.BuildSnapMesh.vertices = snap;
            result.BuildSnapMesh.RecalculateBounds();
        }
    }
}
