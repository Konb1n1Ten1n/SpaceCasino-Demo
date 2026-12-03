using UnityEngine;
using UnityEngine.Rendering;

namespace SpaceCasino.Effects
{
    [DisallowMultipleComponent]
    public sealed class PortfolioLightBeam : MonoBehaviour
    {
        static readonly int ColorId = Shader.PropertyToID("_BeamColor");
        static Mesh s_mesh;
        static Material s_material;

        [SerializeField] Color m_Color = Color.white;
        [SerializeField, Min(0.05f)] float m_Length = 4f;
        [SerializeField, Range(1f, 150f)] float m_Angle = 30f;
        [SerializeField, Min(0f)] float m_Brightness = 0.2f;

        MeshRenderer m_Renderer;
        MaterialPropertyBlock m_Properties;

        public float Intensity
        {
            get => m_Brightness;
            set
            {
                m_Brightness = Mathf.Max(0f, value);
                ApplyColor();
            }
        }

        void OnEnable()
        {
            if (m_Renderer == null && !CreateRenderer())
                return;

            ApplyColor();
        }

        void OnDisable()
        {
            if (m_Renderer != null)
                m_Renderer.enabled = false;
        }

        bool CreateRenderer()
        {
            if (s_material == null)
            {
                var shader = Resources.Load<Shader>("SpaceCasinoPortfolioBeam");
                if (shader == null)
                    return false;

                s_material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            }

            if (s_mesh == null)
                s_mesh = CreateCone();

            var visual = new GameObject("Beam Visual") { hideFlags = HideFlags.DontSave };
            visual.layer = gameObject.layer;
            visual.transform.SetParent(transform, false);
            float radius = Mathf.Tan(m_Angle * Mathf.Deg2Rad * 0.5f) * m_Length;
            visual.transform.localScale = new Vector3(radius, radius, m_Length);
            visual.AddComponent<MeshFilter>().sharedMesh = s_mesh;

            m_Renderer = visual.AddComponent<MeshRenderer>();
            m_Renderer.sharedMaterial = s_material;
            m_Renderer.shadowCastingMode = ShadowCastingMode.Off;
            m_Renderer.receiveShadows = false;
            m_Renderer.lightProbeUsage = LightProbeUsage.Off;
            m_Renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            m_Properties = new MaterialPropertyBlock();
            return true;
        }

        void ApplyColor()
        {
            if (m_Renderer == null)
                return;

            m_Renderer.enabled = isActiveAndEnabled && m_Brightness > 0f;
            m_Properties.SetColor(ColorId, new Color(
                m_Color.r, m_Color.g, m_Color.b, Mathf.Clamp01(m_Brightness * 0.25f)));
            m_Renderer.SetPropertyBlock(m_Properties);
        }

        static Mesh CreateCone()
        {
            const int sides = 16;
            float[] distances = { 0.02f, 0.2f, 0.65f, 1f };
            float[] opacity = { 0f, 1f, 0.45f, 0f };
            var vertices = new Vector3[sides * distances.Length];
            var colors = new Color[vertices.Length];
            var indices = new int[sides * (distances.Length - 1) * 6];

            int index = 0;
            for (int ring = 0; ring < distances.Length; ring++)
            {
                float distance = distances[ring];
                for (int side = 0; side < sides; side++)
                {
                    int current = ring * sides + side;
                    float radians = side * Mathf.PI * 2f / sides;
                    vertices[current] = new Vector3(Mathf.Cos(radians) * distance,
                        Mathf.Sin(radians) * distance, distance);
                    colors[current] = new Color(1f, 1f, 1f, opacity[ring]);

                    if (ring == distances.Length - 1)
                        continue;

                    int next = ring * sides + (side + 1) % sides;
                    indices[index++] = current;
                    indices[index++] = next;
                    indices[index++] = current + sides;
                    indices[index++] = current + sides;
                    indices[index++] = next;
                    indices[index++] = next + sides;
                }
            }

            var mesh = new Mesh { name = "Portfolio Beam Cone", hideFlags = HideFlags.HideAndDontSave };
            mesh.vertices = vertices;
            mesh.colors = colors;
            mesh.triangles = indices;
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
