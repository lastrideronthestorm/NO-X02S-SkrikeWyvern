using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Blueprinter;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Wyvern;
using Object = UnityEngine.Object;

public static partial class WyvernFirstFlight
{
    private const string AircraftId = Bindings.AircraftId;
    private const string VisualName = Bindings.VisualRoot;
    private const string Generated = ModPath + "/Aircraft";
    private const string PrefabPath = Generated + "/X02S_Strike_Wyvern.prefab";
    private const string DefinitionPath = Generated + "/X02S_Strike_Wyvern.asset";
    private const string HangarOpPath = Generated + "/AddWyvernToHangars.asset";
    private static readonly (string UnitKey, string[] Hangars)[] HangarRegistrations =
    {
        ("revetment1", new[] { "revetment1" }),
        ("hangar_med", new[] { "hangar_med" }),
        ("shelter1", new[] { "shelter1" }),
        ("FleetCarrier1", new[] { "hangar_R1", "hangar_R2", "hangar_R3" }),
    };
    private const int AircraftLayer = 14;

    // Fit the visual to the reference mass center without scaling the physics hierarchy.
    private static readonly Vector3 VisualOffset = new Vector3(0, 0, -0.85f);

    public static void Build()
    {
        if (!GameAssemblies.IsInstalled || GameAssemblies.InstalledGameVersion != GameVersion ||
            !File.Exists("BlueprinterCache/Assetbundles/_donotship"))
            throw new InvalidOperationException("The matching 0.34.6 game assemblies and placeholder cache are required.");

        var output = RequiredSetting("X02S_FIRST_FLIGHT_OUTPUT");
        Directory.CreateDirectory(output);
        BlueprinterAssets.EnsureFolder(Generated);
        var clips = BuildMotionClips();
        CreateAircraft(clips);
        RegisterHangar();
        AssetDatabase.SaveAssets();

        var prefab = RequireAsset<GameObject>(PrefabPath);
        if (PrefabMissingReferenceChecker.ValidatePrefabAsset(prefab) != 0)
            throw new InvalidOperationException("The Wyvern prefab has unresolved references.");

        var bundle = Path.Combine(output, $"{Title}_{Version}.nobp");
        BuildBundle(bundle);
        Debug.Log($"[Wyvern build] {AircraftId} -> {bundle}");
    }

    private static void CreateAircraft(AnimationClip[] clips)
    {
        // Start from the imported reference so serialized game-system references keep their identities.
        if (!AssetDatabase.CopyAsset(StockPrefab, PrefabPath + ".source.prefab"))
            throw new InvalidOperationException("Could not stage the Ifrit reference prefab.");

        if (AssetDatabase.LoadAssetAtPath<Object>(Generated + "/X02S_Strike_Wyvern_parameters.asset") != null)
            AssetDatabase.DeleteAsset(Generated + "/X02S_Strike_Wyvern_parameters.asset");
        var stockDefinition = RequireAsset<AircraftDefinition>(StockDefinition);
        var clone = Object.Instantiate(stockDefinition);
        clone.name = AircraftId;
        var definition = StoreAsset(clone, DefinitionPath);
        var root = PrefabUtility.LoadPrefabContents(PrefabPath + ".source.prefab");
        float restPitch;
        float spawnHeight;
        Bounds dimensions;
        try
        {
            root.name = AircraftId;
            var aircraft = root.GetComponent<Aircraft>();
            var aircraftProperties = new SerializedObject(aircraft);
            aircraftProperties.FindProperty("definition").objectReferenceValue = definition;
            aircraftProperties.ApplyModifiedPropertiesWithoutUndo();
            RemoveStockVisuals(root);
            var visual = AttachVisual(root, clips);
            var visualNodes = visual.GetComponentsInChildren<Transform>(true);
            restPitch = FitLandingGear(root, visualNodes, out spawnHeight);
            FitCockpit(root, visualNodes);
            FitAirframeColliders(root);
            TunePropulsionAndFuel(root);
            ValidateSurfaceBindings(root, visualNodes);
            dimensions = BoundsOf(visual.GetComponentsInChildren<Renderer>(true));
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath, out var saved);
            if (!saved)
                throw new InvalidOperationException("Could not save the Wyvern aircraft prefab.");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
            AssetDatabase.DeleteAsset(PrefabPath + ".source.prefab");
        }

        var properties = new SerializedObject(definition);
        properties.FindProperty("m_Name").stringValue = AircraftId;
        properties.FindProperty("jsonKey").stringValue = AircraftId;
        properties.FindProperty("unitName").stringValue = Title;
        properties.FindProperty("WorkshopTag").stringValue = Title;
        properties.FindProperty("description").stringValue = "Experimental twin-engine aircraft with variable-geometry wingtips.";
        properties.FindProperty("code").stringValue = "X-02S";
        properties.FindProperty("length").floatValue = dimensions.size.z;
        properties.FindProperty("width").floatValue = dimensions.size.x;
        properties.FindProperty("height").floatValue = dimensions.size.y;
        properties.FindProperty("unitPrefab").objectReferenceValue = RequireAsset<GameObject>(PrefabPath);
        properties.FindProperty("spawnOffset").vector3Value = new Vector3(0, spawnHeight, -1.0f);
        properties.FindProperty("restRotation").vector3Value = new Vector3(restPitch, 0, 0);
        properties.ApplyModifiedPropertiesWithoutUndo();
        Debug.Log($"[Wyvern fit] Length {dimensions.size.z:F2}m, deployed span {dimensions.size.x:F2}m, " +
            $"rest pitch {restPitch:F2} degrees, spawn height {spawnHeight:F3}m.");
    }

    private static GameObject AttachVisual(GameObject root, AnimationClip[] clips)
    {
        var visual = (GameObject)PrefabUtility.InstantiatePrefab(RequireAsset<GameObject>(ModelPath), root.transform);
        PrefabUtility.UnpackPrefabInstance(visual, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        visual.name = VisualName;
        visual.transform.localPosition = VisualOffset;
        visual.transform.localRotation = Quaternion.identity;
        visual.transform.localScale *= ModelScale;

        Showcase().SampleAnimation(visual, 0);
        clips[0].SampleAnimation(visual, clips[0].length); // Gear down.
        clips[1].SampleAnimation(visual, 0); // Canopy closed.
        clips[2].SampleAnimation(visual, clips[2].length); // Wings spread.
        clips[3].SampleAnimation(visual, clips[3].length); // Nozzles constricted at idle.
        clips[4].SampleAnimation(visual, 0); // Arresting hook stowed.

        foreach (var node in visual.GetComponentsInChildren<Transform>(true))
            node.gameObject.layer = AircraftLayer;
        PrepareVisualAssets(visual);

        var animator = visual.GetComponent<Animator>();
        if (animator)
            Object.DestroyImmediate(animator);
        var player = visual.GetComponent<Animation>();
        if (!player)
            player = visual.AddComponent<Animation>();
        var animation = new SerializedObject(player);
        animation.FindProperty("m_Animation").objectReferenceValue = null;
        var animations = animation.FindProperty("m_Animations");
        animations.arraySize = clips.Length;
        for (var index = 0; index < clips.Length; index++)
            animations.GetArrayElementAtIndex(index).objectReferenceValue = clips[index];
        animation.ApplyModifiedPropertiesWithoutUndo();
        player.playAutomatically = false;
        player.cullingType = AnimationCullingType.AlwaysAnimate;

        // The source contains separate inward-facing copies of both canopy and windscreen glass.
        FindNode(visual.GetComponentsInChildren<Transform>(true), "CanopyGlassInt_15").gameObject.SetActive(false);
        FindNode(visual.GetComponentsInChildren<Transform>(true), "CockpitGlassInt_27").gameObject.SetActive(false);
        return visual;
    }

    private static void RemoveStockVisuals(GameObject root)
    {
        // The systems still use these named renderers and hinges for cockpit, damage, and effects.
        foreach (var filter in root.GetComponentsInChildren<MeshFilter>(true))
        {
            if (filter.name != "tacScreen")
                filter.sharedMesh = null;
        }
        foreach (var skin in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            skin.sharedMesh = null;
        foreach (var group in root.GetComponentsInChildren<LODGroup>(true))
            group.enabled = false;
    }

    private static float FitLandingGear(GameObject root, Transform[] visualNodes, out float spawnHeight)
    {
        var landingGear = root.GetComponentsInChildren<LandingGear>(true);
        var gearUnits = new[] { "F", "L", "R" }.Select(suffix => new SerializedObject(
            landingGear.Single(part => part.name == $"gear_{suffix}_sprung"))).ToArray();
        var wheelBounds = WheelNames.Select(name => BoundsOf(FindNode(visualNodes, name)
            .GetComponentsInChildren<Renderer>(true))).ToArray();
        var stockNoseZ = TransformReference(gearUnits[0], "castPoint").position.z;
        var stockMainZ = (TransformReference(gearUnits[1], "castPoint").position.z +
            TransformReference(gearUnits[2], "castPoint").position.z) * 0.5f;
        var mainZ = (wheelBounds[1].center.z + wheelBounds[2].center.z) * 0.5f;
        // The new wheelbase puts more static load on the nose. Preserve the stock strut's nominal
        // sag and damping at that load, and keep the tire's nominal pressure on soft shoulders.
        var stockNoseLoad = -stockMainZ / (stockNoseZ - stockMainZ);
        var noseLoad = -mainZ / (wheelBounds[0].center.z - mainZ);
        var noseLoadRatio = noseLoad / stockNoseLoad;
        var noseGear = gearUnits[0];
        noseGear.FindProperty("contactArea").floatValue *= noseLoadRatio;
        noseGear.FindProperty("springRate").floatValue *= noseLoadRatio;
        noseGear.FindProperty("dampingRate").floatValue *= noseLoadRatio;
        // One main tire can carry the aft load as the other unloads on a pavement edge.
        var mainContactArea = noseGear.FindProperty("contactArea").floatValue * (1f - noseLoad) / noseLoad;
        Debug.Log($"[Wyvern fit] Nose gear load ratio {noseLoadRatio:F3}, " +
            $"spring {noseGear.FindProperty("springRate").floatValue:F0} N/m, " +
            $"damper {noseGear.FindProperty("dampingRate").floatValue:F0} N*s/m.");
        for (var index = 0; index < WheelNames.Length; index++)
        {
            var gear = gearUnits[index];
            var wheel = (Transform)gear.FindProperty("wheels").GetArrayElementAtIndex(0).objectReferenceValue;
            var hinge = TransformReference(gear, "gearHinge");
            var cast = TransformReference(gear, "castPoint");
            var travel = gear.FindProperty("suspensionTravel").floatValue;
            var bounds = wheelBounds[index];
            hinge.position += bounds.center - wheel.position;
            // LandingGear casts down by suspensionTravel from castPoint; align uncompressed cast end to visual tire bottom.
            cast.position = new Vector3(bounds.center.x, bounds.min.y + travel, bounds.center.z);
            gear.FindProperty("wheelRadius").floatValue = bounds.extents.y;
            if (index != 0)
                gear.FindProperty("contactArea").floatValue = mainContactArea;
            FitMirroredGearCollider(gear);
            gear.ApplyModifiedPropertiesWithoutUndo();
            Debug.Log($"[Wyvern fit] {gear.targetObject.name} wheel center {bounds.center:F3}, contact y={bounds.min.y:F3}, " +
                $"radius {bounds.extents.y:F3}m, cast {cast.position:F3}, contact area {gear.FindProperty("contactArea").floatValue:F3}m²");
        }
        var rearY = (wheelBounds[1].min.y + wheelBounds[2].min.y) * 0.5f;
        var restPitch = -Mathf.Atan2(rearY - wheelBounds[0].min.y, wheelBounds[0].center.z - mainZ) * Mathf.Rad2Deg;
        var leveledContactY = (Quaternion.Euler(restPitch, 0, 0) * new Vector3(0, wheelBounds[0].min.y, wheelBounds[0].center.z)).y;
        spawnHeight = -leveledContactY + 0.05f;
        return restPitch;
    }

    private static void FitMirroredGearCollider(SerializedObject gear)
    {
        var property = gear.FindProperty("gearCollider");
        if (!(property.objectReferenceValue is BoxCollider box))
            return;

        var scale = box.transform.lossyScale;
        if (scale.x > 0 && scale.y > 0 && scale.z > 0)
            return;

        var collider = box.gameObject.AddComponent<MeshCollider>();
        collider.sharedMesh = StoreAsset(BoxMesh(box.name, box.center, box.size), $"{Generated}/Collider_{box.name}.asset");
        collider.convex = true;
        collider.sharedMaterial = box.sharedMaterial;
        collider.contactOffset = box.contactOffset;
        collider.isTrigger = box.isTrigger;
        collider.enabled = box.enabled;
        property.objectReferenceValue = collider;
        Object.DestroyImmediate(box);
    }

    private static void FitCockpit(GameObject root, Transform[] visualNodes)
    {
        var stock = root.GetComponentsInChildren<Transform>(true);
        var camera = FindNode(stock, "helmetCamPoint");
        var seat = FindNode(visualNodes, "pasted__pasted__acesSeat1_21");
        // Balance pilot eye height beneath the sloping windscreen bow while keeping over-the-nose runway visibility clear.
        var eyePosition = seat.position + root.transform.TransformVector(new Vector3(0, 0.96f, 0.05f));
        camera.position = eyePosition;
        var tacScreen = stock.FirstOrDefault(node => node.name == "tacScreen");
        if (tacScreen != null)
            tacScreen.position += root.transform.TransformVector(new Vector3(0, -0.10f, 0));
        Debug.Log($"[Wyvern fit] Pilot camera {camera.position:F3}, forward {camera.forward:F3}");
    }

    private static void TunePropulsionAndFuel(GameObject root)
    {
        var engines = root.GetComponentsInChildren<Turbojet>(true);
        foreach (var engine in engines)
        {
            var serialized = new SerializedObject(engine);
            serialized.FindProperty("maxSpeed").floatValue = 850f;
            var thrust = serialized.FindProperty("maxThrust");
            thrust.floatValue *= 1.10f;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }
        var tanks = root.GetComponentsInChildren<FuelTank>(true);
        foreach (var tank in tanks)
        {
            var serialized = new SerializedObject(tank);
            var capacity = serialized.FindProperty("fuelCapacity");
            if (capacity != null)
                capacity.floatValue *= 0.85f;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }
        Debug.Log($"[Wyvern fit] Tuned {engines.Length} ERG-1000 engines (Mach 2.5 envelope) and {tanks.Length} fuel tanks.");
    }

    private static void FitAirframeColliders(GameObject root)
    {
        // Keep the jointed stock airframe collider layout. The extended Wyvern nose is clear
        // of the adjacent cockpit and takes its own hull.
        var nose = root.GetComponentsInChildren<MeshCollider>(true).Single(part => part.name == "nose");
        var mesh = BoxMesh("nose", new Vector3(0, -0.16f, 10.05f), new Vector3(0.65f, 0.7f, 2.75f), nose.transform);
        nose.sharedMesh = StoreAsset(mesh, $"{Generated}/Collider_nose.asset");
        nose.convex = true;
        Debug.Log("[Wyvern fit] Fitted the nose collider and three gear contact sets.");
    }

    private static Mesh BoxMesh(string name, Vector3 center, Vector3 size, Transform space = null)
    {
        var vertices = new Vector3[8];
        for (var index = 0; index < vertices.Length; index++)
        {
            var corner = new Vector3((index & 1) - 0.5f, ((index >> 1) & 1) - 0.5f, ((index >> 2) & 1) - 0.5f);
            var point = center + Vector3.Scale(size, corner);
            vertices[index] = space != null ? space.InverseTransformPoint(point) : point;
        }
        var mesh = new Mesh { name = name + " contact hull", vertices = vertices };
        mesh.triangles = new[] { 0, 2, 1, 1, 2, 3, 4, 5, 6, 5, 7, 6, 0, 1, 4, 1, 5, 4,
            2, 6, 3, 3, 6, 7, 0, 4, 2, 2, 4, 6, 1, 3, 5, 3, 7, 5 };
        mesh.RecalculateBounds();
        return mesh;
    }

    private static Material CreateCanopyMaterial()
    {
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
            throw new InvalidOperationException("URP Lit shader is missing.");
        var material = new Material(shader) { name = "Wyvern canopy", renderQueue = (int)RenderQueue.Transparent };
        material.SetColor("_BaseColor", new Color(0.62f, 0.46f, 0.30f, 0.17f));
        material.SetFloat("_Smoothness", 0.9f);
        material.SetFloat("_Surface", 1);
        material.SetFloat("_ZWrite", 0);
        material.SetFloat("_Cull", (int)CullMode.Off);
        material.SetFloat("_SrcBlend", (int)BlendMode.SrcAlpha);
        material.SetFloat("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
        material.SetOverrideTag("RenderType", "Transparent");
        material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        material.SetShaderPassEnabled("ShadowCaster", false);
        return StoreAsset(material, Generated + "/Canopy.mat");
    }

    private static void RegisterHangar()
    {
        var references = OpReferenceIndex.Load()
            ?? throw new InvalidOperationException("The stock hangar reference index has not been built.");

        var operation = ScriptableObject.CreateInstance<OpAddAircraftToHangars>();
        operation.aircraftJsonKey = AircraftId;
        foreach (var registration in HangarRegistrations)
        {
            var stockHangar = references.HangarUnits.SingleOrDefault(hangar => hangar.jsonKey == registration.UnitKey);
            if (stockHangar == null)
                throw new InvalidOperationException($"Cannot find stock hangar unit {registration.UnitKey}.");
            foreach (var name in registration.Hangars)
            {
                if (!stockHangar.hangarNames.Contains(name))
                    throw new InvalidOperationException($"Cannot find stock hangar {registration.UnitKey}/{name}.");
            }

            operation.hangars.Add(new OpAddAircraftToHangars.HangarTarget
            {
                hangarUnitJsonKey = registration.UnitKey,
                hangarNames = new List<string>(registration.Hangars),
            });
        }
        StoreAsset(operation, HangarOpPath);
    }

    private static T StoreAsset<T>(T value, string path) where T : Object
    {
        var existing = AssetDatabase.LoadAssetAtPath<T>(path);
        if (existing == null)
        {
            AssetDatabase.CreateAsset(value, path);
            return value;
        }
        EditorUtility.CopySerialized(value, existing);
        EditorUtility.SetDirty(existing);
        Object.DestroyImmediate(value);
        return existing;
    }
}
