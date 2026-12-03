using NUnit.Framework;
using SpaceCasino.Network;
using UnityEngine;

public class SteamPendingLobbyTests
{
    [SetUp]
    public void SetUp()
    {
        SteamBootstrap.ClearPendingLobby();
    }

    [TearDown]
    public void TearDown()
    {
        SteamBootstrap.ClearPendingLobby();
    }

    [Test]
    public void SameLobbyDuplicate_DoesNotEraseSelectedSlot()
    {
        SteamBootstrap.SetPendingLobby(123ul, 2);

        SteamBootstrap.SetPendingLobby(123ul);

        Assert.That(SteamBootstrap.PendingConnectLobbyId, Is.EqualTo(123ul));
        Assert.That(SteamBootstrap.PendingConnectSaveSlot, Is.EqualTo(2));
    }

    [Test]
    public void DifferentLobby_ReplacesLobbyAndClearsUnselectedSlot()
    {
        SteamBootstrap.SetPendingLobby(123ul, 2);

        SteamBootstrap.SetPendingLobby(456ul);

        Assert.That(SteamBootstrap.PendingConnectLobbyId, Is.EqualTo(456ul));
        Assert.That(SteamBootstrap.PendingConnectSaveSlot, Is.Zero);
    }

    [Test]
    public void PreparedFriendSlot_FirstInviteClaimsGenericChoice()
    {
        var gameObject = new GameObject("StartSceneManagerTest");
        var manager = gameObject.AddComponent<StartSceneManager>();
        try
        {
            manager.SetPreparedFriendSaveSlot(5);

            Assert.That(manager.TryClaimPreparedFriendSaveSlot(123ul, out int slot), Is.True);
            Assert.That(slot, Is.EqualTo(5));
            Assert.That(manager.PreparedFriendLobbyId, Is.EqualTo(123ul));
        }
        finally
        {
            Object.DestroyImmediate(gameObject);
        }
    }

    [Test]
    public void PreparedFriendSlot_SameLobbyDuplicatePreservesChoice()
    {
        var gameObject = new GameObject("StartSceneManagerTest");
        var manager = gameObject.AddComponent<StartSceneManager>();
        try
        {
            manager.SetPreparedFriendSaveSlot(5);
            Assert.That(manager.TryClaimPreparedFriendSaveSlot(123ul, out _), Is.True);

            Assert.That(manager.TryClaimPreparedFriendSaveSlot(123ul, out int slot), Is.True);
            Assert.That(slot, Is.EqualTo(5));
            Assert.That(manager.PreparedFriendLobbyId, Is.EqualTo(123ul));
        }
        finally
        {
            Object.DestroyImmediate(gameObject);
        }
    }

    [Test]
    public void PreparedFriendSlot_DifferentLobbyReplacementInvalidatesChoice()
    {
        var gameObject = new GameObject("StartSceneManagerTest");
        var manager = gameObject.AddComponent<StartSceneManager>();
        try
        {
            manager.SetPreparedFriendSaveSlot(5);
            Assert.That(manager.TryClaimPreparedFriendSaveSlot(123ul, out _), Is.True);
            SteamBootstrap.SetPendingLobby(123ul, 5);
            SteamBootstrap.SetPendingLobby(456ul);

            Assert.That(manager.TryClaimPreparedFriendSaveSlot(456ul, out int slot), Is.False);
            Assert.That(slot, Is.Zero);
            Assert.That(manager.PreparedFriendSaveSlot, Is.Zero);
            Assert.That(manager.PreparedFriendLobbyId, Is.Zero);

            // B で選び直した予約は重複通知でも維持し、破棄した A の選択は復活しない。
            SteamBootstrap.SetPendingLobby(456ul, 4);
            SteamBootstrap.SetPendingLobby(456ul);
            Assert.That(SteamBootstrap.PendingConnectSaveSlot, Is.EqualTo(4));
            Assert.That(manager.TryClaimPreparedFriendSaveSlot(456ul, out _), Is.False);
        }
        finally
        {
            Object.DestroyImmediate(gameObject);
        }
    }

    [Test]
    public void TryConsumePendingLobby_ConsumesOnlyMatchingSlotOnce()
    {
        SteamBootstrap.SetPendingLobby(123ul, 2);

        Assert.That(SteamBootstrap.TryConsumePendingLobby(1, out ulong mismatch), Is.False);
        Assert.That(mismatch, Is.Zero);
        Assert.That(SteamBootstrap.PendingConnectLobbyId, Is.EqualTo(123ul));

        Assert.That(SteamBootstrap.TryConsumePendingLobby(2, out ulong lobbyId), Is.True);
        Assert.That(lobbyId, Is.EqualTo(123ul));
        Assert.That(SteamBootstrap.PendingConnectLobbyId, Is.Zero);
        Assert.That(SteamBootstrap.PendingConnectSaveSlot, Is.Zero);
        Assert.That(SteamBootstrap.TryConsumePendingLobby(2, out _), Is.False);
    }

    [Test]
    public void JoinPreparation_IsBusyBeforeSteamJoin_AndCancelReleasesIt()
    {
        var gameObject = new GameObject("SteamLobbyServiceTest");
        var service = gameObject.AddComponent<SteamLobbyService>();
        SteamBootstrap.SetPendingLobby(123ul, 2);

        service.JoinPendingLobbyAfterSlotReady(2);

        Assert.That(service.IsJoinOperationPending, Is.True);

        service.CancelPendingJoin();

        Assert.That(service.IsJoinOperationPending, Is.False);
        Assert.That(SteamBootstrap.PendingConnectLobbyId, Is.Zero);
        Object.DestroyImmediate(gameObject);
    }
}
