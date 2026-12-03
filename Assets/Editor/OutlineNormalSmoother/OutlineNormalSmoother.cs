using UnityEngine;
using UnityEditor;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Burst;
using System.Collections.Generic;

namespace OutlineNormalSmoother
{
    public static class OutlineNormalBaker
    {
        [BurstCompile]
        private struct SmoothNormalJob : IJobParallelFor
        {
            [ReadOnly, NativeDisableParallelForRestriction] public NativeArray<float3> vertices;
            [ReadOnly, NativeDisableParallelForRestriction] public NativeArray<float3> normals;
            //[ReadOnly] public NativeArray<int> triangles;
            [WriteOnly] public NativeArray<float3> smoothedNormals;

            public void Execute(int index)
            {
                float3 vertex = vertices[index];
                float3 smoothNormal = float3.zero;
                int count = 0;

                // 同じ位置の頂点を探して法線を平均化
                for (int i = 0; i < vertices.Length; i++)
                {
                    if (math.distancesq(vertex, vertices[i]) < 0.0001f)
                    {
                        smoothNormal += normals[i];
                        count++;
                    }
                }

                smoothedNormals[index] = math.normalize(smoothNormal / count);
            }
        }

        [BurstCompile]
        private struct ConvertToTangentSpaceJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<float3> smoothedNormals;
            [ReadOnly] public NativeArray<float3> normals;
            [ReadOnly] public NativeArray<float4> tangents;
            [WriteOnly] public NativeArray<float3> smoothedNormalsTS;

            public void Execute(int index)
            {
                float3 normal = normals[index];
                float3 tangent = tangents[index].xyz;
                float3 bitangent = math.cross(normal, tangent) * tangents[index].w;

                float3x3 TBN = new float3x3(tangent, bitangent, normal);
                float3x3 inverseTBN = math.transpose(TBN);

                smoothedNormalsTS[index] = math.mul(inverseTBN, smoothedNormals[index]);
            }
        }

        [BurstCompile]
        private struct EncodeToColorJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<float3> smoothedNormalsTS;
            [WriteOnly] public NativeArray<Color> colors;

            public void Execute(int index)
            {
                float3 normal = smoothedNormalsTS[index];
                // -1～1 → 0～1に変換
                colors[index] = new Color(
                    normal.x * 0.5f + 0.5f,
                    normal.y * 0.5f + 0.5f,
                    normal.z * 0.5f + 0.5f,
                    1.0f
                );
            }
        }

        public static void BakeOutlineNormalToMesh(Mesh mesh)
        {
            if (mesh == null || mesh.vertexCount == 0)
            {
                Debug.LogError("Mesh is null or has no vertices.");
                return;
            }

            // メッシュに必要なデータがあるか確認
            if (!mesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.Normal))
            {
                Debug.LogError($"Mesh '{mesh.name}' has no normals. Please recalculate normals.");
                return;
            }

            if (!mesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.Tangent))
            {
                Debug.LogError($"Mesh '{mesh.name}' has no tangents. Calculating tangents...");
                mesh.RecalculateTangents();
            }

            // データを準備
            var vertices = new NativeArray<float3>(mesh.vertexCount, Allocator.TempJob);
            var normals = new NativeArray<float3>(mesh.vertexCount, Allocator.TempJob);
            var tangents = new NativeArray<float4>(mesh.vertexCount, Allocator.TempJob);
            //var triangles = new NativeArray<int>(mesh.triangles.Length, Allocator.TempJob);
            var smoothedNormals = new NativeArray<float3>(mesh.vertexCount, Allocator.TempJob);
            var smoothedNormalsTS = new NativeArray<float3>(mesh.vertexCount, Allocator.TempJob);
            var colors = new NativeArray<Color>(mesh.vertexCount, Allocator.TempJob);

            // Meshデータをコピー
            var meshVertices = mesh.vertices;
            var meshNormals = mesh.normals;
            var meshTangents = mesh.tangents;
            //var meshTriangles = mesh.triangles;

            for (int i = 0; i < mesh.vertexCount; i++)
            {
                vertices[i] = meshVertices[i];
                normals[i] = meshNormals[i];
                tangents[i] = meshTangents[i];
            }

            /*
            for (int i = 0; i < meshTriangles.Length; i++)
            {
                triangles[i] = meshTriangles[i];
            }
            */

            // スムーズ法線を計算
            var smoothJob = new SmoothNormalJob
            {
                vertices = vertices,
                normals = normals,
                //triangles = triangles,
                smoothedNormals = smoothedNormals
            };
            smoothJob.Schedule(mesh.vertexCount, 64).Complete();

            // タンジェント空間に変換
            var convertJob = new ConvertToTangentSpaceJob
            {
                smoothedNormals = smoothedNormals,
                normals = normals,
                tangents = tangents,
                smoothedNormalsTS = smoothedNormalsTS
            };
            convertJob.Schedule(mesh.vertexCount, 64).Complete();

            // 頂点カラーにエンコード
            var encodeJob = new EncodeToColorJob
            {
                smoothedNormalsTS = smoothedNormalsTS,
                colors = colors
            };
            encodeJob.Schedule(mesh.vertexCount, 64).Complete();

            // Meshに適用
            mesh.colors = colors.ToArray();

            // クリーンアップ
            vertices.Dispose();
            normals.Dispose();
            tangents.Dispose();
            //triangles.Dispose();
            smoothedNormals.Dispose();
            smoothedNormalsTS.Dispose();
            colors.Dispose();

            Debug.Log($"Baked outline normal to mesh: {mesh.name}");
        }
    }
}
