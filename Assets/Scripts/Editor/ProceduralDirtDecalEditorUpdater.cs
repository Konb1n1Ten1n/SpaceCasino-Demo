using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

[InitializeOnLoad]
static class ProceduralDirtDecalEditorUpdater
{
    static ProceduralDirtDecalEditorUpdater()
    {
        SceneView.beforeSceneGui -= OnBeforeSceneGui;
        SceneView.beforeSceneGui += OnBeforeSceneGui;
    }

    static void OnBeforeSceneGui(SceneView sceneView)
    {
        ProceduralDirtDecalRegistry.ApplyNow();
    }

    [MenuItem("Tools/SpaceCasino/Decal/Log Procedural Dirt Decals")]
    static void LogProceduralDirtDecals()
    {
        ProceduralDirtDecalRegistry.ApplyNow();
        DecalProjector[] projectors = Object.FindObjectsByType<DecalProjector>(FindObjectsSortMode.InstanceID);
        int count = 0;

        foreach (DecalProjector projector in projectors)
        {
            if (!ProceduralDirtDecalProjector.UsesTargetShader(projector))
                continue;

            count++;
            Debug.Log($"Procedural Dirt Decal: {projector.name}, position={projector.transform.position}, rotation={projector.transform.eulerAngles}, size={projector.size}, material={projector.material.name}", projector);
        }

        Debug.Log($"Procedural Dirt Decal Count: {count}, Applied Global Count: {ProceduralDirtDecalRegistry.LastAppliedCount}");
    }
}
