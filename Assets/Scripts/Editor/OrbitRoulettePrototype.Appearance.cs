using System;
using SpaceCasino.Casino;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

public static partial class OrbitRoulettePrototype
{
    const string LitShader = "Universal Render Pipeline/Lit";
    const string UnlitShader = "Universal Render Pipeline/Unlit";
    const string MaterialFolder = "Materials";
    const string TextureFolder = Root + "Textures/";
    const string BaseMap = "_BaseMap";
    const string NormalMap = "_BumpMap";
    const string NormalKeyword = "_NORMALMAP";
    const string EmissionKeyword = "_EMISSION";
    const string Emission = "_EmissionColor";
    const string Smoothness = "_Smoothness";
    const string Metallic = "_Metallic";
    const string TopMesh = "R09-2_Tabletop";
    const string LegMesh = "R09-2_Base";
    const string TrimMesh = "R09-2_Bet_Surface";
    const string SpindleMesh = "R09-2_Wheel_Spindle";
    const string CasingColor = "R09-2_Casing_BaseColor.png";
    const string CasingNormal = "R09-2_Casing_Normal.png";
    const string WoodColor = "R09-2_Wheel_Wood_BaseColor.png";
    const string WoodNormal = "R09-2_Wheel_Wood_Normal.png";
    const string NumbersTexture = "SC_RouletteWheel_BaseColor.png";

    // R09-2の発光スロットを足元から天板裏へたどる卓のローカル座標。
    static readonly Vector3[] s_LegLightPath =
    {
        new(-.430f, .023f, .031f),
        new(-.341f, .075f, .044f),
        new(-.260f, .188f, -.095f),
        new(-.152f, .250f, -.099f),
        new(.021f, .296f, .091f),
        new(.192f, .332f, .115f)
    };

    static (Renderer leg, Renderer trim, Renderer spindle, Transform marker, Transform meter,
        Transform betCamera, Transform spinCamera, Light launchSweep)
        MakeAppearance(GameObject table, GameObject ball, Transform pivot)
    {
        const string assets = "Assets/Models/OrbitRoulette";
        if (!AssetDatabase.IsValidFolder(Root + MaterialFolder))
            AssetDatabase.CreateFolder(assets, MaterialFolder);

        PrepareNormal(CasingNormal);
        PrepareNormal(WoodNormal);
        foreach (Renderer renderer in table.GetComponentsInChildren<MeshRenderer>())
        {
            if (renderer.transform.IsChildOf(ball.transform)) continue;
            var slots = renderer.sharedMaterials;
            for (int i = 0; i < slots.Length; i++)
                slots[i] = MaterialFor(slots[i].name, renderer.name == SpindleMesh);
            renderer.sharedMaterials = slots;
        }

        const string ballMaterial = "Ball";
        foreach (Renderer renderer in ball.GetComponentsInChildren<MeshRenderer>())
            renderer.sharedMaterial = MakeMaterial(ballMaterial, new Color(.92f, .87f, .74f), .47f);

        Find(table, LegMesh).TryGetComponent(out MeshRenderer leg);
        Find(table, TrimMesh).TryGetComponent(out MeshRenderer trim);
        Find(table, SpindleMesh).TryGetComponent(out MeshRenderer spindle);
        Find(table, TopMesh).TryGetComponent(out MeshRenderer top);

        var marker = MakeMarker(pivot);
        Vector3 up = table.transform.up;
        Vector3 fromWheel = Vector3.ProjectOnPlane(trim.bounds.center - pivot.position, up).normalized;
        Vector3 across = Vector3.Cross(up, fromWheel);
        var bar = GameObject.CreatePrimitive(PrimitiveType.Quad);
        bar.name = nameof(OrbitRouletteView);
        if (bar.TryGetComponent(out Collider temporary)) Object.DestroyImmediate(temporary);
        const string meterName = "BonusMeter";
        var meter = Anchor(table.transform, meterName,
            trim.bounds.center + up * .029f - fromWheel * .09f - across * .115f,
            Quaternion.LookRotation(-up, across));
        bar.transform.SetParent(meter, false);
        bar.transform.localPosition = new Vector3(.08f, 0f, 0f);
        bar.transform.localScale = new Vector3(.16f, .014f, 1f);
        bar.TryGetComponent(out Renderer meterRenderer);
        const string meterMaterial = "OrbitMeter";
        Color amber = new(1f, .32f, .08f);
        meterRenderer.sharedMaterial = MakeMaterial(meterMaterial, amber, .3f);
        meterRenderer.sharedMaterial.shader = Shader.Find(UnlitShader);
        meterRenderer.sharedMaterial.color = amber * 1.5f;
        EditorUtility.SetDirty(meterRenderer.sharedMaterial);
        AssetDatabase.SaveAssetIfDirty(meterRenderer.sharedMaterial);
        meter.gameObject.SetActive(false);

        Vector3 offset = across * .62f;
        Vector3 betFocus = Vector3.Lerp(pivot.position, trim.bounds.center, .25f);
        const string betCameraName = "BetCamera";
        var betCamera = CameraAnchor(table.transform, betCameraName, betFocus + up * .74f + offset,
            betFocus + fromWheel * .08f, up);
        betCamera.localPosition += betCamera.localRotation * new Vector3(.02f, 0f, -.15f);
        const string spinCameraName = "SpinCamera";
        var spinCamera = CameraAnchor(table.transform, spinCameraName,
            pivot.position + up * .68f + across * .40f,
            pivot.position + fromWheel * .14f, up);
        const string lampName = "TableLamp";
        var lamp = Anchor(table.transform, lampName, top.bounds.center + up * .52f + offset * .4f, Quaternion.identity)
            .gameObject.AddComponent<Light>();
        lamp.type = LightType.Point;
        lamp.range = 2.2f;
        lamp.intensity = 1.05f;
        lamp.color = new Color(1f, .94f, .87f);
        lamp.shadows = LightShadows.None;
        const string sweepName = "LaunchSweep";
        var sweep = new GameObject(sweepName).AddComponent<Light>();
        sweep.transform.SetParent(table.transform, false);
        sweep.type = LightType.Point;
        sweep.range = .18f;
        sweep.color = amber;
        sweep.shadows = LightShadows.None;
        sweep.enabled = false;
        return (leg, trim, spindle, marker, meter, betCamera, spinCamera, sweep);
    }

    static Transform MakeMarker(Transform pivot)
    {
        var marker = new GameObject(nameof(OrbitRouletteRules)).transform;
        marker.SetParent(pivot, false);
        var line = marker.gameObject.AddComponent<LineRenderer>();
        line.useWorldSpace = false;
        line.widthMultiplier = .0015f;
        // 番号帯の実測半径は115〜127 mm。数字の両脇と外縁だけを囲む。
        line.positionCount = 4;
        line.SetPositions(new[]
        {
            new Vector3(-.007f, .0065f, .019f), new Vector3(-.007f, .009f, .030f),
            new Vector3(.007f, .009f, .030f), new Vector3(.007f, .0065f, .019f)
        });
        const string markerMaterial = "OrbitMarker";
        Color orange = new(1f, .47f, .14f);
        line.sharedMaterial = MakeMaterial(markerMaterial, orange, .3f);
        line.sharedMaterial.shader = Shader.Find(UnlitShader);
        line.sharedMaterial.color = orange;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        EditorUtility.SetDirty(line.sharedMaterial);
        AssetDatabase.SaveAssetIfDirty(line.sharedMaterial);
        marker.gameObject.SetActive(false);
        return marker;
    }

    static Transform Anchor(Transform parent, string name, Vector3 position, Quaternion rotation)
    {
        var child = new GameObject(name).transform;
        child.SetParent(parent, false);
        child.SetPositionAndRotation(position, rotation);
        return child;
    }

    static Transform CameraAnchor(Transform parent, string name, Vector3 position, Vector3 focus, Vector3 up)
        => Anchor(parent, name, position, Quaternion.LookRotation(focus - position, up));

    static void PrepareNormal(string file)
    {
        var importer = (TextureImporter)AssetImporter.GetAtPath(TextureFolder + file);
        if (importer.textureType == TextureImporterType.NormalMap) return;
        importer.textureType = TextureImporterType.NormalMap;
        importer.SaveAndReimport();
    }

    static Material MaterialFor(string name, bool spindle)
    {
        const string casing = "R09-2 _ Ivory Casing and Green Felt";
        const string wood = "R09-2 _ Walnut";
        const string numbered = "R09-2 Rotor _ numbered rim";
        const string legEmission = "R09-2 _ Leg Emission (Unity)";
        const string steel = "R09-2 _ Satin Steel";
        const string gunmetal = "R09-2 _ Gunmetal";
        const string black = "R09-2 _ Black Satin";
        const string pocketRed = "R09-2 Pocket _ red";
        const string pocketBlack = "R09-2 Pocket _ black";
        const string pocketGreen = "R09-2 Pocket _ green 0";
        const string amber = "R09-2 Trim _ amber";
        const string trim = "R09-2 Trim _ bronze";
        const string rotorTrim = "R09-2 Rotor _ bronze";
        const string spindleMaterial = "Spindle";
        Color bronze = new(.46f, .3f, .155f);
        return name switch
        {
            casing => MakeMaterial(casing, Color.white, .36f, texture: CasingColor, normal: CasingNormal),
            wood => MakeMaterial(wood, Color.white, .48f, texture: WoodColor, normal: WoodNormal),
            numbered => MakeMaterial(numbered, Color.white, .25f, texture: NumbersTexture),
            legEmission => MakeMaterial(legEmission, new Color(.54f, .21f, .035f), .4f, emit: true),
            steel => MakeMaterial(spindle ? spindleMaterial : steel, new Color(.58f, .62f, .65f), .56f, .75f, spindle),
            gunmetal => MakeMaterial(gunmetal, new Color(.18f, .23f, .25f), .52f, .74f),
            black => MakeMaterial(black, new Color(.054f, .063f, .071f), .31f, .21f),
            pocketRed => MakeMaterial(pocketRed, new Color(.46f, .05f, .063f), .29f),
            pocketGreen => MakeMaterial(pocketGreen, new Color(.052f, .31f, .23f), .29f),
            pocketBlack => MakeMaterial(pocketBlack, new Color(.067f, .076f, .095f), .29f),
            amber => MakeMaterial(amber, new Color(.85f, .3f, .056f), .45f, .23f),
            trim => MakeMaterial(trim, bronze, .57f, .61f, true),
            rotorTrim => MakeMaterial(rotorTrim, bronze, .57f, .61f),
            _ => throw new InvalidOperationException(name)
        };
    }

    static Material MakeMaterial(string name, Color tint, float smoothness, float metallic = 0, bool emit = false,
        string texture = null, string normal = null)
    {
        const string extension = ".mat";
        string path = Root + MaterialFolder + "/" + name + extension;
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material != null)
        {
            if (emit)
            {
                ConfigureEmission(material);
                AssetDatabase.SaveAssetIfDirty(material);
            }
            return material;
        }
        material = new Material(Shader.Find(LitShader)) { name = name, color = tint };
        material.SetFloat(Smoothness, smoothness);
        material.SetFloat(Metallic, metallic);
        if (texture != null) material.SetTexture(BaseMap, Load<Texture2D>(TextureFolder + texture));
        if (normal != null)
        {
            material.SetTexture(NormalMap, Load<Texture2D>(TextureFolder + normal));
            material.EnableKeyword(NormalKeyword);
        }
        if (emit) ConfigureEmission(material);
        AssetDatabase.CreateAsset(material, path);
        return material;
    }

    static void ConfigureEmission(Material material)
    {
        material.SetColor(Emission, new Color(.025f, .009f, .002f));
        MaterialEditor.FixupEmissiveFlag(material);
        material.EnableKeyword(EmissionKeyword);
        EditorUtility.SetDirty(material);
    }
}
