#if UNITY_EDITOR

using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(RouletteCtrl))]
public class RoulletteCtrlEditor : Editor
{
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();
        RouletteCtrl ctrl = (RouletteCtrl)target;

        /*
        GUILayout.Space(10);

        if (GUILayout.Button("Start Roulette"))
        {
            ctrl.StartRoulette();
        }

        GUILayout.Space(10);

        if (GUILayout.Button("Drop Ball"))
        {
            ctrl.DropBall();
        }
        */

        GUILayout.Space(10);

        if (GUILayout.Button("Get Colliders"))
        {
            ctrl.GetColliders();
        }

        GUILayout.Space(10);

        if (GUILayout.Button("Enable Colliders"))
        {
            ctrl.ColliderEnable();
        }

        GUILayout.Space(10);

        if (GUILayout.Button("Disable Colliders"))
        {
            ctrl.ColliderDisable();
        }
    }
}

[CustomEditor(typeof(CircleSetPos))]
public class CircleSetPosEditor : Editor
{
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();
        CircleSetPos ctrl = (CircleSetPos)target;
        GUILayout.Space(10);
        if (GUILayout.Button("Set PosAndRot"))
        {
            ctrl.ArrangeChildren();
        }
    }
}

[CustomEditor(typeof(ShopIconCtrl))]
public class ShopIconGetImage : Editor
{
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();
        ShopIconCtrl ctrl = (ShopIconCtrl)target;
        GUILayout.Space(10);
        if (GUILayout.Button("Get ImageComponent"))
        {
            ctrl.GetImageComponent();
        }
    }
}

[CustomEditor(typeof(RouletteArea))]
public class RouletteAreaEditor : Editor
{
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();

        RouletteArea rouletteArea = (RouletteArea)target;

        GUILayout.Space(10);
        if (GUILayout.Button("Generate", GUILayout.Height(30)))
        {
            rouletteArea.Generate();
        }
    }
}

#endif
