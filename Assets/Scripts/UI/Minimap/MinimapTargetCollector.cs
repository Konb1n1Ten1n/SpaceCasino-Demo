using System.Collections.Generic;
using SpaceCasino.NPC;
using SpaceCasino.Network;
using UnityEngine;

namespace SpaceCasino.UI.Minimap
{
    /// <summary>ミニマップに出す 1 個ぶんの対象</summary>
    public struct MinimapTarget
    {
        public Transform Transform;
        public MinimapCategory Category;
        public NetworkPlayerAvatar PlayerAvatar;
    }

    /// <summary>
    /// ミニマップに出す対象を集める。
    ///
    /// 収集は重いので毎フレームは行わない（<see cref="MinimapHud"/> が数秒おきに呼ぶ）。
    /// 集めた Transform の座標を読むだけの投影は毎回の更新で行う。
    /// 表示しない分類は <see cref="MinimapIconSetSO"/> の Visible で弾き、探索そのものを走らせない。
    /// </summary>
    public sealed class MinimapTargetCollector
    {
        readonly List<MinimapTarget> m_Targets = new List<MinimapTarget>(256);
        readonly List<GameObject> m_PlacedBuffer = new List<GameObject>(256);

        // 同じ Transform を複数の経路から二重に拾わないための記録
        readonly HashSet<Transform> m_Claimed = new HashSet<Transform>();

        // DataIndex → 分類。建築オブジェクトは数が多く、毎回 SaveManager を引くと無駄なので覚えておく
        readonly Dictionary<int, MinimapCategory> m_BuildCategoryCache = new Dictionary<int, MinimapCategory>();

        public IReadOnlyList<MinimapTarget> Targets => m_Targets;

        /// <summary>
        /// 対象を集め直す。
        /// </summary>
        /// <param name="planet">対象の惑星</param>
        /// <param name="belongRadius">この距離までを「その惑星の上にある」とみなす（もう一方の惑星を拾わないための境界）</param>
        /// <param name="iconSet">その惑星のアイコン定義。ここで Visible が false の分類は集めない</param>
        public void Recollect(PlanetCtrl planet, float belongRadius, MinimapIconSetSO iconSet)
        {
            m_Targets.Clear();
            m_Claimed.Clear();

            if (planet == null || iconSet == null) return;

            Vector3 center = planet.transform.position;
            float sqrRadius = belongRadius * belongRadius;

            // ランドマークを最初に拾う。卓に手動で付けた場合はこちらの分類が勝つ
            CollectLandmarks(center, sqrRadius, iconSet);

            CollectBuildObjects(planet, center, sqrRadius, iconSet);

            CollectByType<ChinchiroCtrl>(MinimapCategory.TableDice, center, sqrRadius, iconSet);
            CollectByType<PlayCardCtrl>(MinimapCategory.TableCard, center, sqrRadius, iconSet);
            CollectByType<RouletteCtrl>(MinimapCategory.TableRoulette, center, sqrRadius, iconSet);
            CollectByType<SlotCtrl>(MinimapCategory.TableSlot, center, sqrRadius, iconSet);

            CollectByType<NPCBrain>(MinimapCategory.Npc, center, sqrRadius, iconSet);

            CollectRemotePlayers(center, sqrRadius, iconSet);
        }

        void CollectLandmarks(Vector3 center, float sqrRadius, MinimapIconSetSO iconSet)
        {
            IReadOnlyList<MinimapLandmark> landmarks = MinimapLandmark.Active;
            for (int i = 0; i < landmarks.Count; i++)
            {
                MinimapLandmark landmark = landmarks[i];
                if (landmark == null) continue;
                if (!iconSet.IsVisible(landmark.Category)) continue;

                TryAdd(landmark.transform, landmark.Category, center, sqrRadius);
            }
        }

        /// <summary>
        /// プレイヤーが設置した建築オブジェクト。植生（草・木）は数が桁違いに多いので分類を分け、
        /// アイコン定義側で小さくしたり非表示にしたりできるようにする。
        /// </summary>
        void CollectBuildObjects(PlanetCtrl planet, Vector3 center, float sqrRadius, MinimapIconSetSO iconSet)
        {
            bool wantBuilding = iconSet.IsVisible(MinimapCategory.Building);
            bool wantVegetation = iconSet.IsVisible(MinimapCategory.Vegetation);
            if (!wantBuilding && !wantVegetation) return;

            m_PlacedBuffer.Clear();
            planet.CollectPlacedObjects(m_PlacedBuffer);

            for (int i = 0; i < m_PlacedBuffer.Count; i++)
            {
                GameObject placed = m_PlacedBuffer[i];
                if (placed == null) continue;

                MinimapCategory category = ResolveBuildCategory(placed);
                bool wanted = category == MinimapCategory.Vegetation ? wantVegetation : wantBuilding;
                if (!wanted) continue;

                TryAdd(placed.transform, category, center, sqrRadius);
            }

            m_PlacedBuffer.Clear();
        }

        MinimapCategory ResolveBuildCategory(GameObject placed)
        {
            if (!placed.TryGetComponent(out PlacedObjectMarker marker))
                return MinimapCategory.Building;

            int dataIndex = marker.DataIndex;
            if (m_BuildCategoryCache.TryGetValue(dataIndex, out MinimapCategory cached))
                return cached;

            BuildObjectData data = SaveManager.Instance != null
                ? SaveManager.Instance.GetBuildDataByDataIndex(dataIndex)
                : null;

            // マスタが引けないうちは建築物として扱う。引けた結果だけを覚える
            if (data == null)
                return MinimapCategory.Building;

            MinimapCategory category =
                data.GreenPointCategory == GreenCategory.Vegetation || data.GreenPointCategory == GreenCategory.Natural
                    ? MinimapCategory.Vegetation
                    : MinimapCategory.Building;

            m_BuildCategoryCache[dataIndex] = category;
            return category;
        }

        void CollectByType<T>(MinimapCategory category, Vector3 center, float sqrRadius, MinimapIconSetSO iconSet)
            where T : Component
        {
            if (!iconSet.IsVisible(category)) return;

            T[] found = Object.FindObjectsByType<T>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            for (int i = 0; i < found.Length; i++)
            {
                if (found[i] == null) continue;
                TryAdd(found[i].transform, category, center, sqrRadius);
            }
        }

        void CollectRemotePlayers(Vector3 center, float sqrRadius, MinimapIconSetSO iconSet)
        {
            if (!iconSet.IsVisible(MinimapCategory.RemotePlayer)) return;

            NetworkPlayerAvatar[] avatars =
                Object.FindObjectsByType<NetworkPlayerAvatar>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);

            for (int i = 0; i < avatars.Length; i++)
            {
                NetworkPlayerAvatar avatar = avatars[i];
                if (avatar == null) continue;

                // 自分のアバターはカメラに追従しているだけなので出さない（自機は中央の矢印が担当する）
                if (avatar.isLocalPlayer) continue;

                TryAdd(avatar.transform, MinimapCategory.RemotePlayer, center, sqrRadius, avatar);
            }
        }

        void TryAdd(Transform target, MinimapCategory category, Vector3 center, float sqrRadius,
            NetworkPlayerAvatar playerAvatar = null)
        {
            if (target == null) return;
            if ((target.position - center).sqrMagnitude > sqrRadius) return;
            if (!m_Claimed.Add(target)) return;

            m_Targets.Add(new MinimapTarget
            {
                Transform = target,
                Category = category,
                PlayerAvatar = playerAvatar,
            });
        }
    }
}
