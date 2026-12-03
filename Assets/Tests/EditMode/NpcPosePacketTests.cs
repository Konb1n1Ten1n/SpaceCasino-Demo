using System.Reflection;
using Mirror;
using NUnit.Framework;
using SpaceCasino.Network;
using UnityEngine;

public sealed class NpcPosePacketTests
{
    [TestCase(1184)]
    [TestCase(2000)]
    [TestCase(65536)]
    public void PoseCapacityFitsTheSerializedRpc(int maxMessageSize)
    {
        int capacity = GetCapacity(maxMessageSize);

        Assert.That(capacity, Is.Positive);
        Assert.That(SerializeRpc(capacity), Is.LessThanOrEqualTo(maxMessageSize));
        Assert.That(SerializeRpc(capacity + 1), Is.GreaterThan(maxMessageSize));
    }

    [Test]
    public void PoseCapacityRequiresSpaceForOneCompletePose()
    {
        int minimum = SerializeRpc(1);

        Assert.That(GetCapacity(minimum - 1), Is.Zero);
        Assert.That(GetCapacity(minimum), Is.EqualTo(1));
    }

    static int GetCapacity(int maxMessageSize) =>
        (int)typeof(NpcNetworkSync)
            .GetMethod("GetPoseBatchCapacity", BindingFlags.Static | BindingFlags.NonPublic)
            .Invoke(null, new object[] { maxMessageSize });

    static int SerializeRpc(int count)
    {
        var poses = new NpcPoseNetData[count];
        for (int i = 0; i < count; i++)
        {
            poses[i] = new NpcPoseNetData
            {
                InstanceId = uint.MaxValue,
                Position = Vector3.one,
                Rotation = Quaternion.identity,
                IsWalking = true
            };
        }

        using NetworkWriterPooled payload = NetworkWriterPool.Get();
        payload.WriteArray(poses);
        using NetworkWriterPooled packet = NetworkWriterPool.Get();
        NetworkMessages.Pack(new RpcMessage
        {
            netId = uint.MaxValue,
            componentIndex = byte.MaxValue,
            functionHash = ushort.MaxValue,
            payload = payload.ToArraySegment()
        }, packet);
        return packet.Position;
    }
}
