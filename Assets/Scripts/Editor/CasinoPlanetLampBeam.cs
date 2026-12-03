using SpaceCasino.Effects;
using UnityEditor;
using UnityEngine;

internal static class CasinoPlanetLampBeam
{
    static readonly Color BeamColor = new Color(1f, 0.71f, 0.353f);
    static readonly string[] Mounts = {
        "FX_Spotlight_Casino_B_NX", "FX_Spotlight_Casino_B_NY",
        "FX_Spotlight_Casino_B_PX", "FX_Spotlight_Casino_B_PY"
    };

    public static void AttachBeams(GameObject lamp)
    {
        Transform mountA = lamp.transform.Find("FX_Spotlight_Casino_A");
        if (mountA != null)
            AddBeam(mountA, Quaternion.Euler(90f, 0f, 0f), 0.43f, 120f, 3f, 0.22f);

        foreach (string name in Mounts)
        {
            Transform mount = lamp.transform.Find(name);
            if (mount == null)
                continue;

            Vector3 outward = Vector3.ProjectOnPlane(mount.localPosition, Vector3.up);
            if (outward.sqrMagnitude < 0.000001f)
                outward = Vector3.forward;

            float tilt = 25f * Mathf.Deg2Rad;
            Vector3 direction = Vector3.down * Mathf.Cos(tilt) + outward.normalized * Mathf.Sin(tilt);
            AddBeam(mount, Quaternion.LookRotation(direction, Vector3.up), 0f, 60f, 3.6f, 0.7f);
        }
    }

    static void AddBeam(Transform mount, Quaternion rotation, float height, float angle, float length, float intensity)
    {
        if (mount.GetComponentInChildren<PortfolioLightBeam>(true) != null)
            return;

        var visual = new GameObject("Portfolio Lamp Beam");
        Undo.RegisterCreatedObjectUndo(visual, "Create lamp beam");
        visual.transform.SetParent(mount, false);
        visual.transform.SetLocalPositionAndRotation(Vector3.up * height, rotation);
        var beam = Undo.AddComponent<PortfolioLightBeam>(visual);
        var data = new SerializedObject(beam);
        data.FindProperty("m_Color").colorValue = BeamColor;
        data.FindProperty("m_Length").floatValue = length;
        data.FindProperty("m_Angle").floatValue = angle;
        data.FindProperty("m_Brightness").floatValue = intensity;
        data.ApplyModifiedProperties();
    }
}
