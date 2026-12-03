using Unity.Mathematics;
using UnityEngine;

namespace SpaceCasino.PlanetEnvironment.HomePlanet
{
    /// <summary>惑星の岩の配色。低地・中腹・高地・急斜面の4色で構成する。</summary>
    public struct HomePlanetColorPalette
    {
        public Color Low;
        public Color Mid;
        public Color High;
        public Color Cliff;
        public string FamilyName;
    }

    /// <summary>
    /// シードから惑星の配色を決める。
    /// 同じシードからは常に同じ配色が出ること（UnityEngine.Random を使わない）。
    /// </summary>
    public static class HomePlanetPalette
    {
        // 岩の色味の系統。荒野らしさを保つため彩度は低めに抑える。
        private static readonly (float Hue, float Sat, float Val, string Name)[] Families =
        {
            (0.045f, 0.42f, 0.52f, "FERROUS"),
            (0.095f, 0.38f, 0.58f, "OCHRE"),
            (0.075f, 0.14f, 0.50f, "TAUPE"),
            (0.590f, 0.16f, 0.46f, "SLATE"),
        };

        /// <summary>シードから決定論的に配色を作る。</summary>
        public static HomePlanetColorPalette Build(uint seed)
        {
            uint randomSeed = seed == 0
                ? 0x9E3779B9u
                : unchecked(seed * 2654435761u) | 1u;
            Unity.Mathematics.Random rng = new Unity.Mathematics.Random(randomSeed);
            var family = Families[rng.NextInt(Families.Length)];

            float hue = Mathf.Repeat(family.Hue + rng.NextFloat(-0.015f, 0.015f), 1f);
            float saturation = math.saturate(family.Sat + rng.NextFloat(-0.06f, 0.06f));
            float value = math.saturate(family.Val + rng.NextFloat(-0.05f, 0.05f));

            return new HomePlanetColorPalette
            {
                Low = Color.HSVToRGB(
                    hue, math.saturate(saturation * 1.15f), math.saturate(value * 0.72f)),
                Mid = Color.HSVToRGB(hue, saturation, value),
                High = Color.HSVToRGB(
                    hue, math.saturate(saturation * 0.55f), math.saturate(value * 1.35f)),
                Cliff = Color.HSVToRGB(
                    hue, math.saturate(saturation * 0.85f), math.saturate(value * 0.58f)),
                FamilyName = family.Name,
            };
        }
    }
}
