using System.Collections.Generic;
using NUnit.Framework;
using SpaceCasino.Network;
using UnityEngine;

public class MultiplayerPlayerPaletteTests
{
    [Test]
    public void Palette_HasEightDistinctOpaqueColors()
    {
        var colors = new HashSet<Color32>();
        for (int i = 0; i < MultiplayerPlayerPalette.Capacity; i++)
        {
            Color32 color = MultiplayerPlayerPalette.GetColorOrNeutral(i);
            Assert.That(color.a, Is.EqualTo(255), $"index={i}");
            Assert.That(colors.Add(color), Is.True, $"index={i} が重複しています");
        }
        Assert.That(colors.Count, Is.EqualTo(8));
    }

    [Test]
    public void FindFirstAvailable_KeepsExistingIndicesAndReusesReleasedIndex()
    {
        Assert.That(MultiplayerPlayerPalette.FindFirstAvailable(new[] { 0, 1, 3 }), Is.EqualTo(2));
        Assert.That(MultiplayerPlayerPalette.FindFirstAvailable(new[] { 0, 2, 3 }), Is.EqualTo(1));
    }

    [Test]
    public void FindFirstAvailable_ReturnsUnassignedWhenPaletteIsFull()
    {
        Assert.That(
            MultiplayerPlayerPalette.FindFirstAvailable(new[] { 0, 1, 2, 3, 4, 5, 6, 7 }),
            Is.EqualTo(MultiplayerPlayerPalette.Unassigned));
    }

    [Test]
    public void InvalidIndex_UsesNeutralColor()
    {
        Assert.That(MultiplayerPlayerPalette.GetColorOrNeutral(-1),
            Is.EqualTo(MultiplayerPlayerPalette.NeutralColor));
        Assert.That(MultiplayerPlayerPalette.GetColorOrNeutral(8),
            Is.EqualTo(MultiplayerPlayerPalette.NeutralColor));
    }
}
