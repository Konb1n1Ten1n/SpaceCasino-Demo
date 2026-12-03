using System;
using UnityEngine;

namespace SpaceCasino.Casino
{
    public sealed partial class OrbitRouletteWheel
    {
        Mesh m_RimMesh;
        Mesh m_NumberRampMesh;

        // 固定側の走路を、回転する番号帯のすぐ外まで伸ばす。
        static readonly Vector2 s_RimInnerEdge = new(.130f, .01045f);
        static readonly Vector2 s_NumberRampInnerEdge = new(.1125f, .0038f);
        static readonly Vector2 s_NumberRampShoulder = new(.1305f, .0104f);
        static readonly Vector2 s_NumberRampOuterEdge = new(.134f, .010f);
        static readonly Vector2[] s_RimProfile =
        {
            s_RimInnerEdge, new(.133f, .01155f), new(.139f, .01355f),
            new(.145f, .0154f), new(.151f, .0171f), new(.157f, .0187f), new(.163f, .0235f),
            new(.168f, .0308f), new(.173f, .036f), new(.178f, .043f),
            new(.182f, .054f), new(.184f, .085f), new(.184f, .104f)
        };

        void BuildTrackColliders()
        {
            var numbers = Array.FindAll(m_RotorColliders, collider =>
                collider.name.StartsWith("COL_Pocket_", StringComparison.Ordinal) &&
                collider.name.EndsWith("_Numbers", StringComparison.Ordinal));
            if (numbers.Length != m_Pockets.Length) return;

            var material = numbers[0].sharedMaterial;
            float contactOffset = numbers[0].contactOffset;
            int trackLayer = numbers[0].gameObject.layer;
            m_RimMesh = BuildRimMesh();
            var rim = AddTrackCollider(transform, m_RimMesh,
                m_TrackMaterial != null ? m_TrackMaterial : material, contactOffset, trackLayer, false);
            rim.transform.SetPositionAndRotation(m_Rotor.position, m_Rotor.rotation);
            foreach (var collider in m_RotorColliders)
                Physics.IgnoreCollision(collider, rim);

            // 番号帯は回転盤に取り付け、球に接触摩擦で回転を伝える。
            m_NumberRampMesh = BuildNumberRampMesh(m_Pockets.Length);
            foreach (var pocket in m_Pockets)
            {
                var ramp = AddTrackCollider(pocket.transform, m_NumberRampMesh, material,
                    contactOffset * .6f, trackLayer, true);
                Physics.IgnoreCollision(rim, ramp);
                foreach (var collider in m_FixedColliders)
                    Physics.IgnoreCollision(collider, ramp);
            }
            foreach (var collider in numbers)
                collider.enabled = false;
            if (m_OuterTrack != null)
                m_OuterTrack.enabled = false;
        }

        static MeshCollider AddTrackCollider(
            Transform parent, Mesh mesh, PhysicsMaterial material, float offset, int layer, bool convex)
        {
            var track = new GameObject(mesh.name) { layer = layer };
            track.transform.SetParent(parent, false);
            var collider = track.AddComponent<MeshCollider>();
            collider.convex = convex;
            collider.sharedMesh = mesh;
            collider.sharedMaterial = material;
            collider.contactOffset = offset;
            return collider;
        }

        static Mesh BuildRimMesh()
        {
            const int segments = 576;
            int samples = s_RimProfile.Length;
            var vertices = new Vector3[segments * samples];
            var triangles = new int[segments * (samples - 1) * 6];
            int triangle = 0;
            for (int segment = 0; segment < segments; segment++)
            {
                float angle = 2f * Mathf.PI * segment / segments;
                float x = Mathf.Cos(angle);
                float z = Mathf.Sin(angle);
                for (int j = 0; j < samples; j++)
                {
                    int current = segment * samples + j;
                    Vector2 point = s_RimProfile[j];
                    vertices[current] = new Vector3(x * point.x, point.y, z * point.x);
                    if (j == samples - 1) continue;
                    int next = (segment + 1) % segments * samples + j;
                    triangles[triangle++] = current;
                    triangles[triangle++] = next;
                    triangles[triangle++] = current + 1;
                    triangles[triangle++] = current + 1;
                    triangles[triangle++] = next;
                    triangles[triangle++] = next + 1;
                }
            }
            return new Mesh { name = "OrbitRimSlope", vertices = vertices, triangles = triangles };
        }

        static Mesh BuildNumberRampMesh(int pockets)
        {
            const float pocketRadius = .096f;
            const float pocketHeight = -.004f;
            const float depth = .012f;
            // 隣の番号帯とわずかに重ね、継ぎ目に球が落ち込まないようにする。
            float angle = Mathf.PI / pockets * 1.005f;
            float sin = Mathf.Sin(angle);
            float cos = Mathf.Cos(angle);
            Vector3 Corner(Vector2 point, float side)
                => new(side * point.x * sin, point.y - pocketHeight, point.x * cos - pocketRadius);
            // 外端を固定側の走路の下に入れ、受け渡しで球が角に当たるのを抑える。
            var vertices = new Vector3[12];
            vertices[0] = Corner(s_NumberRampInnerEdge, -1f);
            vertices[1] = Corner(s_NumberRampInnerEdge, 1f);
            vertices[2] = Corner(s_NumberRampShoulder, -1f);
            vertices[3] = Corner(s_NumberRampShoulder, 1f);
            vertices[4] = Corner(s_NumberRampOuterEdge, -1f);
            vertices[5] = Corner(s_NumberRampOuterEdge, 1f);
            for (int i = 0; i < 6; i++)
                vertices[i + 6] = vertices[i] - Vector3.up * depth;
            return new Mesh
            {
                name = "OrbitNumberRamp",
                vertices = vertices,
                triangles = new[]
                {
                    0, 2, 1, 1, 2, 3, 2, 4, 3, 3, 4, 5,
                    6, 7, 8, 7, 9, 8, 8, 9, 10, 9, 11, 10,
                    0, 1, 6, 1, 7, 6, 4, 10, 5, 5, 10, 11,
                    0, 6, 2, 2, 6, 8, 2, 8, 4, 4, 8, 10, 1, 3, 7, 3, 9, 7, 3, 5, 9, 5, 11, 9
                }
            };
        }
    }
}
