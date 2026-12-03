using System;
using SpaceCasino.NPC;
using UnityEngine;

namespace SpaceCasino.UI
{
    /// <summary>UIの表示準備とは独立して、実際に成立した操作を記録する。</summary>
    public static class TutorialFlow
    {
        public static event Action Changed;
        public static TutorialProgressData Progress => SaveManager.Instance?.TutorialProgress;
        public static bool Tracking => SaveManager.Instance != null && SaveManager.Instance.CanTrackTutorial
            && SaveManager.Instance.IsTutorialEnabled && Progress != null;
        public static bool Guiding => Tracking && !Progress.Paused;
        public static bool Done(TutorialQuestId id) => SaveManager.Instance != null
            && (SaveManager.Instance.TutorialCompletedMask & (1 << (int)id)) != 0;
        public static readonly TutorialQuestId[] Order = {
            TutorialQuestId.Move, TutorialQuestId.BuyBuildObject, TutorialQuestId.Build,
            TutorialQuestId.WelcomeStaff, TutorialQuestId.ReadStaffRecord, TutorialQuestId.EarnIncome,
            TutorialQuestId.EnterCasino, TutorialQuestId.WinCasino, TutorialQuestId.ReturnHome,
            TutorialQuestId.BuildAfterReturn
        };
        public static TutorialQuestId Current
        {
            get { foreach (var id in Order) if (!Done(id)) return id; return TutorialQuestId.BuildAfterReturn; }
        }
        public static bool AllDone
        {
            get { foreach (var id in Order) if (!Done(id)) return false; return true; }
        }
        public static void RaiseChanged() => Changed?.Invoke();
        public static void RefreshMiningPause()
        {
            foreach (var row in UnityEngine.Object.FindObjectsByType<MineStatusCtrl>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (!row.IsTutorialMining) continue;
                if (!row.RefreshTutorialMiningPause()) row.RestoreOrApply();
            }
        }
        public static bool Record(TutorialQuestId id) => SaveManager.Instance?.RecordTutorialQuest(id) == true;

        public static void Captured(NpcRuntimeData staff)
        {
            if (!Tracking || staff == null) return;
            if (string.IsNullOrEmpty(Progress.FirstStaffId)) Progress.FirstStaffId = staff.NpcId;
            if (Guiding && !Progress.FirstMiningAssigned)
            {
                Progress.FirstMiningAssigned = true;
                staff.TutorialMiningSeconds = 15;
            }
            Record(TutorialQuestId.WelcomeStaff);
        }

        public static void ViewedStaff(string npcId)
        {
            if (Tracking && (string.IsNullOrEmpty(Progress.FirstStaffId) || Progress.FirstStaffId == npcId))
                Record(TutorialQuestId.ReadStaffRecord);
        }

        public static void Arrived(bool casino)
        {
            if (casino)
            {
                Record(TutorialQuestId.EnterCasino);
                SaveManager.Instance?.EnsureTutorialCasinoFunds();
            }
            else if (Done(TutorialQuestId.WinCasino)) Record(TutorialQuestId.ReturnHome);
        }

        public static int LastPlacementPoints { get; private set; }
        public static float LastPlacementTime { get; private set; } = -100;
        public static BuildObjectData LastPlacementObject { get; private set; }

        public static void Placed(int points, BuildObjectData item)
        {
            LastPlacementPoints = points;
            LastPlacementTime = Time.unscaledTime;
            LastPlacementObject = item;
            Record(TutorialQuestId.Build);
            if (Done(TutorialQuestId.ReturnHome) && Progress?.PurchasedAfterReturn == true)
                Record(TutorialQuestId.BuildAfterReturn);
        }

        // 初回の購入支援は購入確定時に不足分だけ使う。残高へ先払いしない。
        public static int PurchaseSupport(BuildObjectData item, int cost, int balance)
        {
            if (!Guiding || item == null || cost <= balance) return 0;
            if (!Done(TutorialQuestId.BuyBuildObject) && !Progress.FirstPurchaseSupported && IsStarter(item))
                return Math.Max(0, cost - balance);
            if (Done(TutorialQuestId.ReturnHome) && !Done(TutorialQuestId.BuildAfterReturn)
                && !Progress.ReturnPurchaseSupported && item.Price == ShopManager.Instance?.MinimumPrice)
                return Math.Max(0, cost - balance);
            return 0;
        }

        public static bool IsStarter(BuildObjectData item) => item != null &&
            (item.name == "BOD_GrassPatch_S" || item.name == "BOD_Bench" || item.name == "BOD_NeonStreetLight");

        public static void Purchased(int support)
        {
            if (!Tracking) return;
            if (Done(TutorialQuestId.ReturnHome)) Progress.PurchasedAfterReturn = true;
            if (support > 0)
            {
                if (Done(TutorialQuestId.ReturnHome)) Progress.ReturnPurchaseSupported = true;
                else Progress.FirstPurchaseSupported = true;
            }
            Record(TutorialQuestId.BuyBuildObject);
            SaveManager.Instance.MarkDirty();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Reset() { Changed = null; LastPlacementTime = -100; LastPlacementObject = null; TutorialCasino.ResetSession(); }
    }
}
