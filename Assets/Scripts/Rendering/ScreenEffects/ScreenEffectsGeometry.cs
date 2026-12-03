using UnityEngine;
namespace SpaceCasino.Rendering
{
    public readonly struct ScreenEffectsGeometry
    {
        public readonly Mesh Mesh;
        public readonly int SubMesh;
        public readonly Material Material;
        public readonly Matrix4x4 Matrix;
        public readonly int Owner;
        public readonly Renderer Renderer;
        public ScreenEffectsGeometry(Mesh mesh, int subMesh, Material material, Matrix4x4 matrix, int owner, Renderer renderer = null)
        { Mesh = mesh; SubMesh = subMesh; Material = material; Matrix = matrix; Owner = owner; Renderer = renderer; }
    }
}
