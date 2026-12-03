#if UNITY_EDITOR || DEVELOPMENT_BUILD || PLAYTEST_BUILD
using System;
using System.IO;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using MessagePack;
using SpaceCasino.Network;
using UnityEngine;

namespace SpaceCasino.PlanetEnvironment.HomePlanet
{
    /// <summary>開発ビルドの明示的な起動引数だけで実行する、IL2CPP保存形式の検証。</summary>
    public static class HomePlanetTerrainSelfTest
    {
        [Serializable]
        sealed class NetworkState
        {
            public string role, error, localSaveTerrain, capturedUtc;
            public uint localSeed;
            public int revision, chips, objectCount;
            public bool ready;
            public NetworkObject[] objects;
        }

        [Serializable]
        sealed class NetworkObject
        {
            public string id;
            public int dataIndex;
            public Vector3 position, scale;
            public Quaternion rotation;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void StartNetworkObservation()
        {
            string[] args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "-terrain-test-output");
            if (Application.isEditor || i < 0 || i + 1 >= args.Length) return;
            ObserveNetworkAsync(Path.GetFullPath(args[i + 1])).Forget();
        }

        // 明示引数のある検証プロセスだけで状態を採取する。ゲーム・セーブ・通信へは書き込まない。
        static async UniTaskVoid ObserveNetworkAsync(string output)
        {
            try
            {
                Directory.CreateDirectory(output);
                while (true)
                {
                    await UniTask.Delay(500, ignoreTimeScale: true, cancellationToken: Application.exitCancellationToken);
                    var terrain = UnityEngine.Object.FindFirstObjectByType<HomePlanetTerrainApplier>();
                    var save = SaveManager.Instance;
                    if (terrain?.TerrainDeformation == null || save == null || !save.IsLoadCompleted) continue;
                    var sync = PlanetNetworkSync.FindInScene();
                    var state = new NetworkState {
                        capturedUtc = DateTime.UtcNow.ToString("o"),
                        role = MultiplayerSession.Role.ToString(), localSeed = save.PlanetSeed,
                        revision = terrain.TerrainRevision, chips = save.TerrainChipBalance,
                        ready = sync != null && sync.IsGuestTerrainReady, error = terrain.TerrainEditingError,
                        localSaveTerrain = Convert.ToBase64String(save.HomePlanetTerrainEdits ?? Array.Empty<byte>())
                    };
                    if (terrain.TryGetComponent<PlanetCtrl>(out var planet))
                    {
                        var placed = new List<GameObject>();
                        var objects = new List<NetworkObject>();
                        planet.CollectPlacedObjects(placed);
                        foreach (var obj in placed)
                            if (obj != null && obj.TryGetComponent<PlacedObjectMarker>(out var marker))
                                objects.Add(new NetworkObject {
                                    id = marker.UniqueId, dataIndex = marker.DataIndex,
                                    position = obj.transform.localPosition, rotation = obj.transform.localRotation,
                                    scale = obj.transform.localScale
                                });
                        state.objects = objects.ToArray();
                        state.objectCount = state.objects.Length;
                    }
                    try
                    {
                        File.WriteAllBytes(Path.Combine(output, "terrain.bin"), terrain.CaptureTerrainEdits());
                        File.WriteAllBytes(Path.Combine(output, "terrain-snapshot.bin"), terrain.CaptureTerrainSnapshot());
                        File.WriteAllText(Path.Combine(output, "state.json"), JsonUtility.ToJson(state));
                    }
                    catch (IOException ex) { Debug.LogWarning($"[TerrainSelfTest] 状態採取の書き込みを再試行します: {ex.Message}"); }
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Debug.LogError($"[TerrainSelfTest] 状態採取に失敗しました: {ex}"); }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void RunWhenRequested()
        {
            if (Application.isEditor || Array.IndexOf(Environment.GetCommandLineArgs(), "-terrain-selftest") < 0) return;
            // 検証専用プロセスではゲームの起動とセーブへの書き込みを始めない。
            foreach (var root in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects()) root.SetActive(false);
            try { Debug.Log(Run()); Application.Quit(0); }
            catch (Exception ex) { Debug.LogError($"[TerrainSelfTest] FAIL {ex}"); Application.Quit(1); }
        }

        public static string Run()
        {
            var profile = ScriptableObject.CreateInstance<HomePlanetTerrainProfileSO>();
            HomePlanetTerrainResult result = null;
            try
            {
                result = HomePlanetTerrainGenerator.Generate(918273u, profile);
                var model = new HomePlanetTerrainDeformation(918273u, profile, result.Mesh);
                var quote = model.QuoteFlatten(new Vector3(-1, -1, -1).normalized, 10f, 4.7f);
                if (!quote.IsValid || !quote.HasChanges) throw new InvalidDataException("見積りを生成できません。");
                model.Commit(quote);
                var save = new SaveData { StarChip = 10000 - quote.Cost, HomePlanetTerrainEdits = model.Encode() };
                byte[] encodedSave = MessagePackSerializer.Serialize(save);
                SaveData restored = MessagePackSerializer.Deserialize<SaveData>(encodedSave);
                var restoredModel = new HomePlanetTerrainDeformation(918273u, profile, result.Mesh);
                restoredModel.Decode(restored.HomePlanetTerrainEdits, 1);
                byte[] world = HomePlanetTerrainSnapshotCodec.Encode(model, result.Water);
                var restoredWater = HomePlanetTerrainSnapshotCodec.Decode(world, restoredModel, 1, profile.ErosionResolution);
                if ((result.Water?.Lakes.Count ?? 0) != (restoredWater?.Lakes.Count ?? 0))
                    throw new InvalidDataException("同期の往復で湖の数が変わりました。");
                byte[] reencoded = restoredModel.Encode();
                if (restored.StarChip != save.StarChip || !EqualBytes(save.HomePlanetTerrainEdits, reencoded))
                    throw new InvalidDataException("保存の往復で地形または残高が変わりました。");
                var legacy = MessagePackSerializer.Deserialize<SaveData>(MessagePackSerializer.Serialize(new SaveData()));
                if (legacy.HomePlanetTerrainEdits != null) throw new InvalidDataException("未編集セーブの互換性が失われました。");
                bool dynamicFormatter = MessagePackSerializer.DefaultOptions.Resolver.GetFormatter<SaveData>().GetType().Assembly.IsDynamic;
                if (dynamicFormatter) throw new InvalidDataException("AOT非対応の動的フォーマッターです。");
                return $"[TerrainSelfTest] PASS revision={restoredModel.Revision} chips={restored.StarChip} terrainBytes={reencoded.Length} saveBytes={encodedSave.Length} formatterDynamic={dynamicFormatter}";
            }
            finally
            {
                if (result != null)
                {
                    UnityEngine.Object.DestroyImmediate(result.Mesh);
                    UnityEngine.Object.DestroyImmediate(result.BuildSnapMesh);
                    UnityEngine.Object.DestroyImmediate(result.LakeSurfaceMesh);
                }
                UnityEngine.Object.DestroyImmediate(profile);
            }
        }

        static bool EqualBytes(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }
    }
}
#endif
