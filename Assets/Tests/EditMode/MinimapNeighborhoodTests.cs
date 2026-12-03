using NUnit.Framework;
using SpaceCasino.UI.Minimap;
using UnityEngine;

public class MinimapNeighborhoodTests
{
    [Test]
    public void GlobalMercator_ProjectsBothHemispheresAndRoundTrips()
    {
        var basis = new MinimapBasis(new Vector3(250, 0, 0), Vector3.up, Vector3.forward,
            MinimapProjectionMode.GlobalMercator);
        foreach (var point in new[] { Vector2.zero, new Vector2(.8f, .7f), new Vector2(-.8f, -.7f),
                     new Vector2(.99f, 0), new Vector2(-.99f, 0), new Vector2(0, .98f) })
        {
            Vector3 world = basis.Center + basis.UnprojectDirection(point) * 100f;
            Assert.That(basis.TryProject(world, out Vector2 actual), Is.True);
            Assert.That(Vector2.Distance(point, actual), Is.LessThan(.0001f));
        }
        Assert.That(basis.TryProject(basis.Center, out _), Is.False);
        Assert.That(basis.TryProject(basis.Center + Vector3.forward * 100f, out _), Is.False);
    }

    [Test]
    public void GlobalMercator_LandWindowKeepsLocationsAndUniformScale()
    {
        var full = new MinimapBasis(Vector3.zero, Vector3.up, Vector3.forward,
            MinimapProjectionMode.GlobalMercator);
        var crop = new MinimapBasis(Vector3.zero, Vector3.up, Vector3.forward, new Vector3(.01f, -.03f, .55f));
        foreach (var point in new[] { Vector2.zero, new Vector2(.8f, .8f), new Vector2(-.8f, -.8f) })
        {
            Vector3 direction = crop.UnprojectDirection(point);
            Assert.That(crop.TryProject(direction * 100f, out var projected), Is.True);
            Assert.That(Vector2.Distance(point, projected), Is.LessThan(.0001f));
            Assert.That(full.TryProject(direction, out var wholePoint), Is.True);
            Assert.That(Vector2.Distance(wholePoint, point * .55f + new Vector2(.01f, -.03f)), Is.LessThan(.0001f));
        }
    }

    [Test]
    public void GlobalMercator_HeadingUsesTheMarkersLocalMeridian()
    {
        var basis = new MinimapBasis(Vector3.zero, Vector3.up, Vector3.forward,
            MinimapProjectionMode.GlobalMercator);
        foreach (var point in new[] { new Vector2(.2f, .3f), new Vector2(-.7f, -.4f) })
        {
            Vector3 up = basis.UnprojectDirection(point);
            Vector3 north = Vector3.ProjectOnPlane(basis.North, up).normalized;
            Vector3 east = Vector3.Cross(up, north);
            Assert.That(MinimapProjection.ComputeHeadingAtPosition(basis, up * 100f, north, up),
                Is.EqualTo(0).Within(.001f));
            Assert.That(MinimapProjection.ComputeHeadingAtPosition(basis, up * 114f, east, up),
                Is.EqualTo(90).Within(.001f));
        }
    }

    [TestCase(30f, 20f)]
    [TestCase(100f, 40f)]
    public void MeterProjection_RoundTripsIncludingSquareCorners(float radius, float halfRange)
    {
        var basis = new MinimapBasis(new Vector3(250, 0, 0), Vector3.forward, Vector3.up, radius, halfRange);
        foreach (var point in new[] { Vector2.zero, new Vector2(.5f, 0), new Vector2(-.9f, .9f), new Vector2(.001f, -.002f) })
        {
            Vector3 direction = basis.UnprojectDirection(point);
            Assert.That(basis.TryProject(basis.Center + direction * radius, out var actual), Is.True);
            Assert.That(Vector2.Distance(actual, point), Is.LessThan(.0001f));
        }
        var tenMeters = basis.UnprojectDirection(new Vector2(10f / halfRange, 0));
        Assert.That(Vector3.Angle(basis.Up, tenMeters) * Mathf.Deg2Rad * radius, Is.EqualTo(10f).Within(.001f));
    }

    [Test]
    public void Transport_CrossesBothPolesWithoutHeadingFlip()
    {
        Vector3 up = Vector3.forward, north = Vector3.up;
        for (int degree = 1; degree <= 360; degree++)
        {
            Vector3 next = Quaternion.AngleAxis(degree, Vector3.right) * Vector3.forward;
            Vector3 transported = MinimapProjection.TransportNorth(up, next, north);
            Assert.That(Vector3.Angle(north, transported), Is.LessThan(1.01f));
            Assert.That(Mathf.Abs(Vector3.Dot(next, transported)), Is.LessThan(.0001f));
            up = next;
            north = transported;
        }
        Assert.That(Vector3.Angle(north, Vector3.up), Is.LessThan(.01f));
    }

    [Test]
    public void Transport_ReversingRouteRestoresBasis()
    {
        Vector3 start = new Vector3(.2f, .9f, .3f).normalized;
        Vector3 north = MinimapProjection.AnyTangent(start);
        Vector3 end = new Vector3(-.3f, .8f, -.2f).normalized;
        Vector3 next = MinimapProjection.TransportNorth(start, end, north);
        Assert.That(Vector3.Angle(north, MinimapProjection.TransportNorth(end, start, next)), Is.LessThan(.03f));
        var basis = new MinimapBasis(Vector3.zero, end, next, 30, 20);
        Assert.That(MinimapProjection.ComputeHeadingDegrees(basis, next, Vector3.zero), Is.EqualTo(0).Within(.001f));
        Assert.That(MinimapProjection.ComputeHeadingDegrees(basis, basis.East, Vector3.zero), Is.EqualTo(90).Within(.001f));
    }

    [Test]
    public void RoundedSquare_KeepsSideRegionsAndClipsCorners()
    {
        Assert.That(MinimapProjection.RoundedEdgeDistance(new Vector2(.8f, .8f)), Is.LessThan(0));
        Assert.That(MinimapProjection.RoundedEdgeDistance(new Vector2(1, 1)), Is.GreaterThan(0));
        Assert.That(MinimapProjection.RoundedEdgeDistance(new Vector2(1, 0)), Is.EqualTo(0).Within(.0001f));
    }
}
