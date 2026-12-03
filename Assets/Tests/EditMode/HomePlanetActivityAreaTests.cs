using NUnit.Framework;
using UnityEngine;
using SpaceCasino.PlanetEnvironment.HomePlanet;

public sealed class HomePlanetActivityAreaTests
{
    [TestCase(35f)]
    [TestCase(50f)]
    [TestCase(65f)]
    [TestCase(80f)]
    public void BoundaryUsesSurfaceDistanceIndependentOfAltitude(float distance)
    {
        var bounds = new HomePlanetActivityBounds(new Vector3(7, 11, -13), Vector3.up, 30f, distance);
        Vector3 edge = Quaternion.AngleAxis(distance / 30f * Mathf.Rad2Deg, Vector3.forward) * Vector3.up;
        foreach (float altitude in new[] { 30f, 65f, 100f })
        {
            Vector3 position = bounds.Origin + edge * altitude;
            Assert.That(bounds.SurfaceDistance(position), Is.EqualTo(distance).Within(0.0001f));
            Assert.That(bounds.Contains(position), Is.True);
            Assert.That(bounds.Contains(bounds.Origin + Quaternion.AngleAxis(0.1f, Vector3.forward) * edge * altitude), Is.False);
        }
    }

    [Test]
    public void WideRegionRejectsArcThroughForbiddenCap()
    {
        var bounds = new HomePlanetActivityBounds(Vector3.zero, Vector3.up, 30f, 80f);
        Vector3 a = Quaternion.AngleAxis(150f, Vector3.forward) * Vector3.up * 30;
        Vector3 b = Quaternion.AngleAxis(-150f, Vector3.forward) * Vector3.up * 30;
        Assert.That(bounds.Contains(a) && bounds.Contains(b), Is.True);
        Assert.That(bounds.ContainsSegment(a, b), Is.False);
        Assert.That(bounds.ContainsSegment(Vector3.up * 30, a), Is.True);
    }

    [Test]
    public void FinalStageIsUnlimitedAndClampLeavesDirectionUnchanged()
    {
        var bounds = new HomePlanetActivityBounds(Vector3.zero, Vector3.up, 30f, float.PositiveInfinity);
        Assert.That(bounds.IsUnlimited, Is.True);
        Assert.That(bounds.Contains(Vector3.down * 30), Is.True);
        Assert.That(bounds.ClampDirection(Vector3.down), Is.EqualTo(Vector3.down));
    }

    [Test]
    public void AntipodalRestoreHasValidInteriorDirection()
    {
        var bounds = new HomePlanetActivityBounds(Vector3.zero, Vector3.up, 30f, 35f);
        Vector3 direction = bounds.ClampDirection(Vector3.down, 0.5f);
        Assert.That(bounds.SurfaceDistance(direction), Is.EqualTo(34.5f).Within(0.001f));
        Assert.That(bounds.Contains(direction), Is.True);
    }
}
