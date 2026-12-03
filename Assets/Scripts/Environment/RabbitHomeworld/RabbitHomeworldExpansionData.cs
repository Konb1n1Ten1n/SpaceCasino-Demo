using System;
using System.Collections.Generic;
using System.Linq;
using TextImport;
using UnityEngine;

namespace SpaceCasino.RabbitHomeworld
{
    // 配置の正本。散布と地表照合はEditorで行い、ゲーム起動時には再抽選しない。
    [CreateAssetMenu(menuName = "SpaceCasino/うさぎ星人の故郷/拡充配置")]
    public sealed class RabbitHomeworldExpansionData : ScriptableObject
    {
        public enum PlantKind { Tree, Shrub, Grass, Potted }
        public enum ResidentArea { Village, Road, Forest }

        [Serializable]
        public sealed class Route
        {
            public string Id;
            public float Width;
            public Vector3[] LocalPoints = Array.Empty<Vector3>();
        }

        [Serializable]
        public sealed class Building
        {
            public string Anchor;
            public string Id;
            public string SourceAnchor;
            public GameObject SourcePrefab;
            public Vector3 LocalScale = Vector3.one;
            public Vector3 LocalPosition;
            public Quaternion LocalRotation = Quaternion.identity;
            public Vector3 Entrance;
        }

        [Serializable]
        public sealed class Plant
        {
            public string Species;
            public PlantKind Kind;
            public string ExistingAnchor;
            public Vector3 LocalPosition;
            public Quaternion LocalRotation = Quaternion.identity;
            public float Scale = 1f;
            public Vector3 LocalScale = Vector3.one;
            public float ClearanceRadius;
        }

        [Serializable]
        public sealed class Resident
        {
            public string Id;
            public ResidentArea Area;
            public Vector3 LocalPosition;
            public Quaternion LocalRotation = Quaternion.identity;
            public TextDataSO Dialogue;
        }

        [Serializable]
        public sealed class LegacyRenderer
        {
            public string Path;
            public string Kind;
            public Mesh OriginalMesh;
            public Material[] OriginalMaterials = Array.Empty<Material>();
        }

        public int Seed = 20261027;
        public string SourceHash;
        public Vector3 BakedWorldOrigin;
        public Route[] Routes = Array.Empty<Route>();
        public Building[] Buildings = Array.Empty<Building>();
        public Building[] AddedHouses = Array.Empty<Building>();
        public Building[] AddedHouseAttachments = Array.Empty<Building>();
        public IEnumerable<Building> AllBuildings => Buildings.Concat(AddedHouses);
        public Plant[] Plants = Array.Empty<Plant>();
        public Resident[] Residents = Array.Empty<Resident>();
        // 再焼込みは初回の既存配置・素材から始め、前回生成したVATを原本にしない。
        public Plant[] OriginalPlants = Array.Empty<Plant>();
        public Building[] OriginalBuildings = Array.Empty<Building>();
        public Building[] OriginalAttachments = Array.Empty<Building>();
        public LegacyRenderer[] OriginalRenderers = Array.Empty<LegacyRenderer>();

        // 折れ線の端と区間の両方を判定し、曲がり角にも通路幅を残す。
        public static float DistanceToRoute(Vector3 point, Vector3[] route)
        {
            if (route == null || route.Length == 0) return float.PositiveInfinity;
            float squared = (point - route[0]).sqrMagnitude;
            for (int i = 1; i < route.Length; i++)
            {
                Vector3 start = route[i - 1];
                Vector3 segment = route[i] - start;
                float t = segment.sqrMagnitude > .000001f
                    ? Mathf.Clamp01(Vector3.Dot(point - start, segment) / segment.sqrMagnitude) : 0f;
                squared = Mathf.Min(squared, (point - start - segment * t).sqrMagnitude);
            }
            return Mathf.Sqrt(squared);
        }

        public bool IsRouteClear(Vector3 point, float radius)
        {
            foreach (var route in Routes)
                if (DistanceToRoute(point, route.LocalPoints) < route.Width * .5f + radius) return false;
            return true;
        }
    }
}
