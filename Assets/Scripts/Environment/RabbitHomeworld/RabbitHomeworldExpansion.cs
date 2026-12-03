using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using SpaceCasino.NPC;
using UnityEngine;

namespace SpaceCasino.RabbitHomeworld
{
    // 地形と植生は焼込み済み。ここでは各クライアントの住民演出だけを生成する。
    public sealed class RabbitHomeworldExpansion : MonoBehaviour
    {
        public RabbitHomeworldExpansionData Data;
        readonly List<RabbitHomeworldAmbientResident> m_Residents = new();
        bool m_Suspended = true;
        UIcanvasCtrl m_LocalUi;
        public bool IsReady { get; private set; }
        public int ResidentCount => m_Residents.Count;
        public IReadOnlyList<RabbitHomeworldAmbientResident> Residents => m_Residents;

        void Start() => InitializeAsync(this.GetCancellationTokenOnDestroy()).Forget();

        async UniTask InitializeAsync(CancellationToken ct)
        {
            if (Data == null || Data.Residents == null || Data.Residents.Length != 25)
                throw new InvalidOperationException("一般住民の焼込み配置25人分がありません。");
            await UniTask.WaitUntil(() => isActiveAndEnabled && RabbitHomeworldController.Instance != null &&
                RabbitHomeworldController.Instance.IsReady && RabbitHomeworldController.Instance.Planet != null &&
                RabbitHomeworldController.Instance.Planet.gameObject == gameObject &&
                RabbitHomeworldController.Instance.Planet.IsReady, cancellationToken: ct);
            await UniTask.WaitUntil(() => (m_LocalUi = FindFirstObjectByType<UIcanvasCtrl>()) != null, cancellationToken: ct);
            var world = RabbitHomeworldController.Instance;
            m_Suspended = m_LocalUi.CurrentPlanetId != GamePlanetId.RabbitHomeworld;
            if (world.Content == null || world.Content.Rabbit == null || world.Content.Rabbit.NpcPrefab == null)
                throw new InvalidOperationException("一般住民の既存うさぎモデルがありません。");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var placement in Data.Residents)
            {
                if (placement == null || string.IsNullOrEmpty(placement.Id) || !ids.Add(placement.Id) || placement.Dialogue == null)
                    throw new InvalidOperationException("一般住民の個体IDか会話データが不正です。");
            }
            try
            {
                foreach (var placement in Data.Residents)
                {
                    var go = Instantiate(world.Content.Rabbit.NpcPrefab, transform.TransformPoint(placement.LocalPosition),
                        transform.rotation * placement.LocalRotation, transform);
                    go.name = "RabbitAmbient_" + placement.Id;
                    var resident = go.AddComponent<RabbitHomeworldAmbientResident>();
                    if (!go.TryGetComponent<NPCBrain>(out var brain))
                    {
                        Destroy(go);
                        throw new InvalidOperationException("一般住民の既存NPCBrainがありません。");
                    }
                    // マーカーを先に付け、保存対象の個体データから独立して初期化する。
                    m_Residents.Add(resident);
                    brain.Initialize(world.Content.Rabbit, world.Planet);
                    resident.Initialize(world, placement, brain);
                    resident.SetSuspended(m_Suspended);
                }
                IsReady = true;
                ObserveLocalPlanetAsync(ct).Forget();
            }
            catch
            {
                foreach (var resident in m_Residents) if (resident != null) Destroy(resident.gameObject);
                m_Residents.Clear();
                throw;
            }
        }

        public void SetSuspended(bool suspended)
        {
            m_Suspended = suspended;
            if (!suspended && TryGetComponent<PlanetCtrl>(out var planet))
            {
                if (planet.Pathfinder == null) throw new InvalidOperationException("一般住民の経路探索がありません。");
                planet.Pathfinder.RequestGraphBuild();
            }
            foreach (var resident in m_Residents) if (resident != null) resident.SetSuspended(suspended);
        }

        async UniTask ObserveLocalPlanetAsync(CancellationToken ct)
        {
            var ui = m_LocalUi;
            // 共有惑星はMP中に稼働を続けるため、演出住民は自クライアントの滞在先だけを見る。
            while (true)
            {
                SetSuspended(!isActiveAndEnabled || ui.CurrentPlanetId != GamePlanetId.RabbitHomeworld);
                await UniTask.WaitUntilValueChanged(ui, value => value.CurrentPlanetId, cancellationToken: ct);
            }
        }

        void OnEnable()
        {
            if (IsReady && m_LocalUi != null)
                SetSuspended(m_LocalUi.CurrentPlanetId != GamePlanetId.RabbitHomeworld);
        }

        void OnDisable() => SetSuspended(true);
    }
}
