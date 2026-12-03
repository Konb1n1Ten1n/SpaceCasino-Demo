using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using SpaceCasino.Network;
using SpaceCasino.NPC;
using SpaceCasino.PlanetEnvironment.HomePlanet;
using UnityEngine;

namespace SpaceCasino.RabbitHomeworld
{
    /// <summary>故郷の世界の権威。常時有効なネットワークルートへ置き、惑星停止と分離する。</summary>
    public sealed class RabbitHomeworldController : MonoBehaviour
    {
        public static RabbitHomeworldController Instance { get; private set; }
        public static RabbitHomeworldController Snagon { get; private set; }
        public static bool AnyRecruiting => Instance != null && Instance.IsRecruiting || Snagon != null && Snagon.IsRecruiting;
        public static RabbitHomeworldController ForPlanet(GamePlanetId planet) => planet switch
        {
            GamePlanetId.RabbitHomeworld => Instance,
            GamePlanetId.SnagonHomeworld => Snagon,
            _ => null
        };
        public GamePlanetId WorldId = GamePlanetId.RabbitHomeworld;
        public bool IsSnagon => WorldId == GamePlanetId.SnagonHomeworld;
        public RabbitHomeworldContent Content;
        public PlanetCtrl Planet;
        public Transform ArrivalPoint;
        public Transform ArrivalLookAt => Planet != null ? Planet.transform.Find("ArrivalLookAt") : null;
        public Transform[] ResidentAnchors = new Transform[5];
        public Transform LanternPart;
        public Transform Waymark;
        public GameObject WaymarkLight;
        readonly RabbitHomeworldResident[] m_Residents = new RabbitHomeworldResident[5];
        readonly HashSet<string> m_Recruiting = new();
        readonly int[] m_GuestQuests = new int[3];
        readonly long[] m_GuestRespawn = new long[2];
        bool m_HasHostSnapshot;
        int m_HostMaxGrowthStage;
        bool m_ResidentsSuspended;
        bool m_Ready;
        ulong m_LastHostRevision;
        SaveManager m_Save;
        public event Action StateChanged;

        public int EffectiveVisitGrowthStage => MultiplayerSession.IsGuest
            ? (m_HasHostSnapshot ? m_HostMaxGrowthStage : 0)
            : HomePlanetTerrainApplier.ResolveOwnVisitGrowthStage();
        public bool IsUnlocked => RabbitHomeworldRules.CanVisit(EffectiveVisitGrowthStage,
            DemoBuild.HasContentRestrictions);

        /// <summary>一時的な段階指定の変更も、保存せず既存の世界状態通知へ流す。</summary>
        public void RefreshVisitGrowthStage() => OnWorldChanged();
        public bool HasHostSnapshot => m_HasHostSnapshot;
        public bool IsReady => m_Ready;
        public bool IsRecruiting => m_Recruiting.Count > 0;
        public bool CanRecruit => !IsSnagon || Content != null && Content.Rabbit != null && NpcDataRegistry.Instance != null &&
            !NpcDataRegistry.Instance.HasWorkingStaff(Content.Rabbit.NpcId);

        void Awake()
        {
            if (IsSnagon) Snagon = this;
            else Instance = this;
        }
        void Start() { InitializeAsync(this.GetCancellationTokenOnDestroy()).Forget(); }
        async UniTaskVoid InitializeAsync(CancellationToken ct)
        {
            try
            {
                await UniTask.WaitUntil(() => SaveManager.Instance != null && SaveManager.Instance.IsLoadCompleted,
                    cancellationToken: ct);
                m_Save = SaveManager.Instance;
                m_Save.OnRabbitHomeworldStateChanged += OnWorldChanged;
                m_Save.OnRabbitHomeworldLoaded += OnWorldLoaded;
                MultiplayerSession.OnGuestJoinStarted += EnterGuestWorld;
                MultiplayerSession.OnSessionEnded += OnSessionEnded;
                m_Ready = true;
                OnWorldChanged();
                await RefreshCooldownsAsync(ct);
            }
            catch (OperationCanceledException) { }
        }
        async UniTask RefreshCooldownsAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                if (!MultiplayerSession.IsGuest) RefreshResidents();
                long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                long wait = 60;
                for (int slot = 0; slot < 2; slot++)
                {
                    long due = GetRespawnUnix(slot);
                    if (due > now) wait = Math.Min(wait, due - now);
                }
                await UniTask.Delay(TimeSpan.FromSeconds(Math.Max(1, wait)), ignoreTimeScale: true,
                    cancellationToken: ct);
            }
        }
        void OnDestroy()
        {
            if (m_Save != null) m_Save.OnRabbitHomeworldStateChanged -= OnWorldChanged;
            if (m_Save != null) m_Save.OnRabbitHomeworldLoaded -= OnWorldLoaded;
            MultiplayerSession.OnGuestJoinStarted -= EnterGuestWorld;
            MultiplayerSession.OnSessionEnded -= OnSessionEnded;
            if (Instance == this) Instance = null;
            if (Snagon == this) Snagon = null;
        }
        void ClearResidents()
        {
            m_Recruiting.Clear();
            for (int i = 0; i < m_Residents.Length; i++)
            {
                if (m_Residents[i] != null) Destroy(m_Residents[i].gameObject);
                m_Residents[i] = null;
            }
        }
        void OnWorldLoaded()
        {
            if (MultiplayerSession.IsGuest) return;
            ClearResidents();
            OnWorldChanged();
        }
        public void EnterGuestWorld()
        {
            m_HasHostSnapshot = false; m_LastHostRevision = 0;
            m_HostMaxGrowthStage = 0;
            Array.Clear(m_GuestQuests, 0, m_GuestQuests.Length);
            Array.Clear(m_GuestRespawn, 0, m_GuestRespawn.Length);
            ClearResidents();
            RefreshObjectives(); StateChanged?.Invoke();
        }
        void OnSessionEnded(MultiplayerDisconnectReason reason, bool wasGuest)
        {
            if (!wasGuest) return;
            EnterGuestWorld();
            OnWorldChanged();
        }
        void OnWorldChanged()
        {
            if (!MultiplayerSession.IsGuest && m_Ready) RefreshResidents();
            RefreshObjectives();
            StateChanged?.Invoke();
        }
        public int[] GetQuestStates() => new[] { (int)GetQuestState(0), (int)GetQuestState(1), (int)GetQuestState(2) };
        public RabbitQuestState GetQuestState(int shopId) => MultiplayerSession.IsGuest
            ? RabbitHomeworldRules.GetState(m_GuestQuests, shopId)
            : (RabbitQuestState)(SaveManager.Instance != null ? SaveManager.Instance.GetRabbitHomeworldQuestState(shopId, IsSnagon) : 0);
        public long GetRespawnUnix(int slot) => slot < 0 || slot >= 2 ? long.MaxValue :
            MultiplayerSession.IsGuest ? m_GuestRespawn[slot] : SaveManager.Instance != null ?
            SaveManager.Instance.GetRabbitHomeworldRespawnUnix(slot, IsSnagon) : 0L;
        public bool IsProductUnlocked(int productId) => IsUnlocked &&
            RabbitHomeworldRules.IsProductUnlocked(productId, GetQuestStates());

        public bool ValidatePurchase(int shopId, int productId, int quantity)
        {
            var product = Content != null ? Content.GetProduct(shopId, productId) : null;
            return m_Ready && IsUnlocked && product != null && product.Price >= 0 &&
                quantity > 0 && quantity <= BuildObjectInventory.DEFAULT_INVENTORY_SIZE && IsProductUnlocked(productId);
        }
        public RabbitHomeworldResident GetResident(int index) => index >= 0 && index < 5 ? m_Residents[index] : null;
        public string[] GetResidentIds()
        {
            var ids = new string[5];
            for (int i = 0; i < ids.Length; i++) ids[i] = m_Residents[i] != null ? m_Residents[i].IndividualId : string.Empty;
            return ids;
        }
        public void ApplyHostSnapshot(ulong revision, int maxGrowth, int[] quests, long respawn0, long respawn1, string[] ids)
        {
            if (!MultiplayerSession.IsGuest || revision <= m_LastHostRevision || quests == null || quests.Length != 3 || ids == null || ids.Length != 5) return;
            m_LastHostRevision = revision;
            m_HostMaxGrowthStage = maxGrowth;
            m_HasHostSnapshot = true;
            for (int i = 0; i < 3; i++) m_GuestQuests[i] = (int)RabbitHomeworldRules.GetState(quests, i);
            m_GuestRespawn[0] = respawn0; m_GuestRespawn[1] = respawn1;
            for (int i = 0; i < 5; i++)
            {
                if (m_Residents[i] != null && m_Residents[i].IndividualId != ids[i])
                { Destroy(m_Residents[i].gameObject); m_Residents[i] = null; }
                if (m_Residents[i] == null && !string.IsNullOrEmpty(ids[i])) SpawnResident(i, ids[i]);
            }
            RefreshObjectives();
            StateChanged?.Invoke();
        }
        void RefreshResidents()
        {
            if (!IsUnlocked)
            {
                // 再ロックしても、受け付けた勧誘は演出と登録が終わるまで維持する。
                if (!IsSnagon || !IsRecruiting) ClearResidents();
                return;
            }
            if (Content == null || Content.Rabbit == null || Planet == null) return;
            bool changed = false;
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            for (int i = 0; i < 5; i++)
            {
                if (m_Residents[i] != null || (i >= 3 && !RabbitHomeworldRules.CanRespawn(GetRespawnUnix(i - 3), now))) continue;
                SpawnResident(i, Guid.NewGuid().ToString("N"));
                changed |= m_Residents[i] != null;
            }
            if (changed) StateChanged?.Invoke();
        }
        void SpawnResident(int index, string individualId)
        {
            if (Content == null || Content.Rabbit == null || Content.Rabbit.NpcPrefab == null ||
                ResidentAnchors == null || index >= ResidentAnchors.Length || ResidentAnchors[index] == null) return;
            Transform anchor = ResidentAnchors[index];
            GameObject actor = Instantiate(Content.Rabbit.NpcPrefab, anchor.position, anchor.rotation, Planet.transform);
            actor.name = $"{(IsSnagon ? "Snagon" : "Rabbit")}Resident_{index}_{individualId}";
            var resident = actor.AddComponent<RabbitHomeworldResident>();
            resident.Initialize(this, index, individualId);
            m_Residents[index] = resident;
            if (actor.TryGetComponent<NPCBrain>(out var brain)) brain.Initialize(Content.Rabbit, Planet);
            if (actor.TryGetComponent<Rigidbody>(out var body)) body.isKinematic = true;
            resident.SetSuspended(m_ResidentsSuspended);
        }
        public void SetResidentsSuspended(bool suspended)
        {
            m_ResidentsSuspended = suspended;
            foreach (var resident in m_Residents) if (resident != null) resident.SetSuspended(suspended);
        }

        public bool TryAct(RabbitWorldAction action, int shopId, string individualId = null)
        {
            if (!IsUnlocked || MultiplayerSession.IsGuest || m_Save == null || !m_Save.CanWriteRabbitHomeworld) return false;
            switch (action)
            {
                case RabbitWorldAction.AcceptQuest:
                    return m_Save.TryAdvanceRabbitHomeworldQuest(shopId, (int)RabbitQuestState.Accepted, IsSnagon);
                case RabbitWorldAction.ReportQuest:
                    return m_Save.TryAdvanceRabbitHomeworldQuest(shopId, (int)RabbitQuestState.Reported, IsSnagon);
                case RabbitWorldAction.DeliverSeeds:
                    return m_Save.TryAdvanceRabbitHomeworldQuest(0, (int)RabbitQuestState.ObjectiveComplete, IsSnagon);
                case RabbitWorldAction.FindLanternPart:
                    return m_Save.TryAdvanceRabbitHomeworldQuest(1, (int)RabbitQuestState.ObjectiveComplete, IsSnagon);
                case RabbitWorldAction.LightWaymark:
                    return m_Save.TryAdvanceRabbitHomeworldQuest(2, (int)RabbitQuestState.ObjectiveComplete, IsSnagon);
                case RabbitWorldAction.Recruit:
                    for (int i = 3; i < 5; i++)
                        if (m_Residents[i] != null && m_Residents[i].IndividualId == individualId &&
                            m_Residents[i].TryGetComponent<NPCBrain>(out var brain) && !brain.IsBeingCaptured)
                        { brain.TriggerCapture(); return brain.IsBeingCaptured; }
                    return false;
                default: return false;
            }
        }
        public bool TryReserveRecruitment(RabbitHomeworldResident resident)
        {
            return !MultiplayerSession.IsGuest && m_Save != null && m_Save.CanWriteRabbitHomeworld &&
                CanRecruit && (!IsSnagon || !IsRecruiting) &&
                IsUnlocked && resident.Role == RabbitResidentRole.Traveler &&
                GetResident(resident.AnchorIndex) == resident && m_Recruiting.Add(resident.IndividualId);
        }
        public bool CompleteRecruitment(RabbitHomeworldResident resident)
        {
            if (resident == null || resident.Role != RabbitResidentRole.Traveler || MultiplayerSession.IsGuest ||
                GetResident(resident.AnchorIndex) != resident || !m_Recruiting.Remove(resident.IndividualId) ||
                m_Save == null || !m_Save.CanWriteRabbitHomeworld || NpcDataRegistry.Instance == null || !CanRecruit) return false;
            // 自然出現数は触らない。スタッフと捕獲累計は従来のレジストリへ一度だけ記録する。
            NpcDataRegistry.Instance.RegisterCapture(Content.Rabbit.NpcId, Content.Rabbit, Content.Rabbit.CrimeTextData,
                updateNaturalSpawnCooldown: false);
            m_Residents[resident.AnchorIndex] = null;
            m_Save.TrySetRabbitHomeworldRespawnUnix(resident.AnchorIndex - 3,
                RabbitHomeworldRules.NextRespawnUnix(DateTimeOffset.UtcNow.ToUnixTimeSeconds()), IsSnagon);
            if (IsSnagon) m_Save.SaveImmediateAsync().Forget();
            return true;
        }
        public void AbortRecruitment(RabbitHomeworldResident resident)
        {
            if (resident == null || GetResident(resident.AnchorIndex) != resident) return;
            int index = resident.AnchorIndex;
            string id = resident.IndividualId;
            m_Recruiting.Remove(id); m_Residents[index] = null;
            Destroy(resident.gameObject);
            if (!MultiplayerSession.IsGuest && IsUnlocked) SpawnResident(index, id);
            StateChanged?.Invoke();
        }
        void RefreshObjectives()
        {
            if (LanternPart != null) LanternPart.gameObject.SetActive(GetQuestState(1) < RabbitQuestState.ObjectiveComplete);
            if (WaymarkLight != null) WaymarkLight.SetActive(GetQuestState(2) >= RabbitQuestState.ObjectiveComplete);
        }
        public Transform GetActionTarget(RabbitWorldAction action, int shopId, string id)
        {
            if (action == RabbitWorldAction.FindLanternPart) return LanternPart;
            if (action == RabbitWorldAction.LightWaymark) return Waymark;
            if (action == RabbitWorldAction.DeliverSeeds) return ResidentAnchors != null && ResidentAnchors.Length > 2 ? ResidentAnchors[2] : null;
            if (action == RabbitWorldAction.Recruit)
            {
                foreach (var resident in m_Residents)
                    if (resident != null && resident.IndividualId == id && resident.Role == RabbitResidentRole.Traveler) return resident.transform;
                return null;
            }
            return shopId >= 0 && shopId < 3 && ResidentAnchors != null && shopId < ResidentAnchors.Length ? ResidentAnchors[shopId] : null;
        }
    }
}
