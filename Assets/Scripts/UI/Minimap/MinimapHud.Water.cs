using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using SpaceCasino.PlanetEnvironment.HomePlanet;
using UnityEngine;

namespace SpaceCasino.UI.Minimap
{
    public sealed partial class MinimapHud
    {
        sealed class WaterCache
        {
            public Texture2D Texture;
            public (int Mesh, int Revision, float Fill) Version;
            public bool Building;
        }

        readonly Dictionary<HomePlanetTerrainApplier, WaterCache> m_WaterMaps = new();

        PlanetBinding FindBinding(PlanetCtrl planet)
        {
            foreach (PlanetBinding binding in m_Planets)
                if (binding != null && binding.Planet == planet) return binding;
            return null;
        }

        void UpdateWaterMaterial(PlanetCtrl planet, in MinimapBasis basis)
        {
            if (m_DiscMaterial == null) return;
            Texture2D texture = FindBinding(planet)?.WaterMask;
            if (planet.TryGetComponent<HomePlanetTerrainApplier>(out var terrain))
            {
                if (!m_WaterMaps.TryGetValue(terrain, out WaterCache cache))
                    m_WaterMaps.Add(terrain, cache = new WaterCache());
                var version = terrain.MinimapWaterVersion;
                // 訪問・セーブ切替で別の地形になったら、前の湖を表示しない。
                if (cache.Texture != null && cache.Version.Mesh != version.Mesh)
                {
                    Destroy(cache.Texture);
                    cache.Texture = null;
                }
                if (!cache.Building && terrain.IsMinimapWaterReady &&
                    (cache.Texture == null || cache.Version != version))
                    BuildWaterMapAsync(terrain, cache, m_Cts.Token).Forget();
                texture = cache.Texture;
            }

            Transform t = planet.transform;
            m_DiscMaterial.SetVector("_MapUp", t.InverseTransformDirection(basis.Up));
            m_DiscMaterial.SetVector("_MapNorth", t.InverseTransformDirection(basis.North));
            m_DiscMaterial.SetVector("_MapEast", t.InverseTransformDirection(basis.East));
            m_DiscMaterial.SetFloat("_MapAngle", basis.HalfRangeMeters / basis.PlanetRadius);
            m_DiscMaterial.SetFloat("_GlobalMercator", basis.Mode == MinimapProjectionMode.GlobalMercator ? 1f : 0f);
            m_DiscMaterial.SetVector("_GlobalWindow", basis.GlobalWindow);
            m_DiscMaterial.SetFloat("_WaterEnabled", texture != null ? 1f : 0f);
            m_DiscMaterial.SetTexture("_WaterMask", texture);
        }

        async UniTaskVoid BuildWaterMapAsync(HomePlanetTerrainApplier terrain, WaterCache cache, CancellationToken token)
        {
            cache.Building = true;
            try
            {
                var version = terrain.MinimapWaterVersion;
                int width = MinimapWaterAtlas.Width, height = MinimapWaterAtlas.Height;
                var pixels = new Color32[width * height];
                for (int y = 0; y < height; y++)
                {
                    if (terrain == null || !terrain.IsMinimapWaterReady || terrain.MinimapWaterVersion != version)
                        return;
                    for (int x = 0; x < width; x++)
                    {
                        Vector3 direction = MinimapWaterAtlas.DirectionAtPixel(x, y);
                        if (!terrain.TrySampleCurrentWater(terrain.transform.TransformDirection(direction), out bool water))
                            return;
                        pixels[y * width + x] = new Color32(water ? (byte)255 : (byte)0, 0, 0, 255);
                    }
                    // 地形の再生成・キャンセルが割り込めるよう、8 行ずつ作る。
                    if ((y & 7) == 7) await UniTask.Yield(PlayerLoopTiming.Update, token);
                }
                token.ThrowIfCancellationRequested();
                if (terrain == null || !terrain.IsMinimapWaterReady || terrain.MinimapWaterVersion != version) return;
                Texture2D texture = MinimapWaterAtlas.CreateTexture(pixels);
                if (cache.Texture != null) Destroy(cache.Texture);
                cache.Texture = texture;
                cache.Version = version;
            }
            catch (OperationCanceledException) { }
            catch (Exception exception) { Debug.LogException(exception, this); }
            finally { cache.Building = false; }
        }

        void DisposeWaterMaps()
        {
            foreach (WaterCache cache in m_WaterMaps.Values)
                if (cache.Texture != null) Destroy(cache.Texture);
            m_WaterMaps.Clear();
        }
    }

    /// <summary>経緯度は水域の保存だけに使う。表示の投影とは独立させる。</summary>
    public static class MinimapWaterAtlas
    {
        public const int Width = 512;
        public const int Height = 256;

        public static Vector3 DirectionAtPixel(int x, int y)
        {
            float longitude = ((x + 0.5f) / Width - 0.5f) * (2f * Mathf.PI);
            float latitude = ((y + 0.5f) / Height - 0.5f) * Mathf.PI;
            float cos = Mathf.Cos(latitude);
            return new Vector3(cos * Mathf.Sin(longitude), Mathf.Sin(latitude), cos * Mathf.Cos(longitude));
        }

        public static Texture2D CreateTexture(Color32[] pixels)
        {
            var texture = new Texture2D(Width, Height, TextureFormat.RGBA32, false, true)
            {
                name = "ミニマップ水域",
                wrapModeU = TextureWrapMode.Repeat,
                wrapModeV = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            return texture;
        }
    }
}
