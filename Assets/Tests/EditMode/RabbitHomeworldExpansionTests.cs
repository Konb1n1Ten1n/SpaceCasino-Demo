using NUnit.Framework;
using SpaceCasino.RabbitHomeworld;
using UnityEngine;

public sealed class RabbitHomeworldExpansionTests
{
    [Test]
    public void CornerAndEndCapsKeepTheFullPathWidth()
    {
        var data = ScriptableObject.CreateInstance<RabbitHomeworldExpansionData>();
        try
        {
            data.Routes = new[]
            {
                new RabbitHomeworldExpansionData.Route
                {
                    Id = "main", Width = 3,
                    LocalPoints = new[] { Vector3.zero, new Vector3(0, 0, 5), new Vector3(5, 0, 5) }
                }
            };
            // 道の中央線だけでなく、曲がり角と終点の外側にも草木の半径を残す。
            Assert.That(data.IsRouteClear(new Vector3(-1, 0, 6), .5f), Is.False);
            Assert.That(data.IsRouteClear(new Vector3(6.9f, 0, 5), .5f), Is.False);
            Assert.That(data.IsRouteClear(new Vector3(7.1f, 0, 5), .5f), Is.True);
            Assert.That(data.IsRouteClear(new Vector3(2.1f, 0, 2), .5f), Is.True);
        }
        finally { Object.DestroyImmediate(data); }
    }

    [Test]
    public void RepeatedSamplesDoNotEraseTheNextSegment()
    {
        var route = new[] { Vector3.zero, Vector3.zero, new Vector3(0, 0, 8), new Vector3(0, 0, 8) };
        Assert.That(RabbitHomeworldExpansionData.DistanceToRoute(new Vector3(2, 0, 4), route), Is.EqualTo(2).Within(.00001f));
        Assert.That(RabbitHomeworldExpansionData.DistanceToRoute(new Vector3(0, 0, 10), route), Is.EqualTo(2).Within(.00001f));
    }

    [Test]
    public void SeparateRoutesKeepBothTheirOwnWidths()
    {
        var data = ScriptableObject.CreateInstance<RabbitHomeworldExpansionData>();
        try
        {
            data.Routes = new[]
            {
                new RabbitHomeworldExpansionData.Route { Id = "main", Width = 3, LocalPoints = new[] { Vector3.zero, Vector3.forward * 8 } },
                new RabbitHomeworldExpansionData.Route { Id = "branch", Width = 2, LocalPoints = new[] { new Vector3(8, 0, 0), new Vector3(8, 0, 8) } }
            };
            Assert.That(data.IsRouteClear(new Vector3(1.3f, 0, 4), 0), Is.False);
            Assert.That(data.IsRouteClear(new Vector3(6.7f, 0, 4), 0), Is.True);
            Assert.That(data.IsRouteClear(new Vector3(6.7f, 0, 4), .4f), Is.False);
        }
        finally { Object.DestroyImmediate(data); }
    }
}
