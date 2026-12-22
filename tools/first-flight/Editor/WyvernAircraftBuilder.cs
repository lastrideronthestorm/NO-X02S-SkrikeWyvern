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
    private const string MainBayAssets = Generated + "/MainBay";
    private const string SideBayAssets = Generated + "/SideBay";
    private const string RailgunInfoPath = Generated + "/X02S_EML_Info.asset";
    private const string RailgunPrefabPath = Generated + "/X02S_EML_Railgun.prefab";
    private const string RailgunMountPath = Generated + "/X02S_EML_Railgun_Mount.asset";
    private const string RailgunIconPath = ModPath + "/Icons/weaponIcon_X02S_EML.png";
    private const string StockRailgunInfo = Stock + "MonoBehaviour/Railgun1_PLACEHOLDER.asset";
    private const string StockGun27Mount = Stock + "MonoBehaviour/gun_27mm_internal_PLACEHOLDER.asset";
    private const string StockGun27Prefab = Stock + "GameObject/gun_27mm_internal_PLACEHOLDER.prefab";
    private static readonly (string UnitKey, string[] Hangars)[] HangarRegistrations =
    {
        // Exclude shelter1: the 22.08 m / 18.27 m Wyvern exceeds its 19.54 m closed-door bay (like stock EW1/FastBomber1).
        ("revetment1", new[] { "revetment1" }),
        ("hangar_med", new[] { "hangar_med" }),
        ("FleetCarrier1", new[] { "hangar_R1", "hangar_R2", "hangar_R3" }),
        // Annex: R1 catches the nose on the lift, R2 routes the wing into the island.
        ("AssaultCarrier1", new[] { "hangar_R3" }),
    };
    private const int AircraftLayer = 14;

    // Fit the visual to the reference mass center without scaling the physics hierarchy.
    private static readonly Vector3 VisualOffset = new Vector3(0, 0, -0.85f);

    public static void Build()
    {
        if (!GameAssemblies.IsInstalled || GameAssemblies.InstalledGameVersion != GameVersion ||
            !File.Exists("BlueprinterCache/Assetbundles/_donotship"))
            throw new InvalidOperationException($"The matching {GameVersion} game assemblies and placeholder cache are required.");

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
        var staleSource = PrefabPath + ".source.prefab";
        if (AssetDatabase.LoadAssetAtPath<Object>(staleSource) != null)
            AssetDatabase.DeleteAsset(staleSource);
        foreach (var staleClip in new[] { "WyvernWingtips.anim", "WyvernBayDoors.anim", "WyvernSidePylons.anim" })
        {
            if (AssetDatabase.LoadAssetAtPath<Object>(Generated + "/" + staleClip) != null)
                AssetDatabase.DeleteAsset(Generated + "/" + staleClip);
        }

        // Start from the imported reference so serialized game-system references keep their identities.
        if (!AssetDatabase.CopyAsset(StockPrefab, staleSource))
            throw new InvalidOperationException("Could not stage the Ifrit reference prefab.");

        if (AssetDatabase.LoadAssetAtPath<Object>(Generated + "/X02S_Strike_Wyvern_parameters.asset") != null)
            AssetDatabase.DeleteAsset(Generated + "/X02S_Strike_Wyvern_parameters.asset");
        var stockDefinition = RequireAsset<AircraftDefinition>(StockDefinition);
        var clone = Object.Instantiate(stockDefinition);
        clone.name = AircraftId;
        var definition = StoreAsset(clone, DefinitionPath);
        var railgunMount = CreateRailgunWeaponMount();
        var root = PrefabUtility.LoadPrefabContents(PrefabPath + ".source.prefab");
        float restPitch;
        float spawnHeight;
        Bounds dimensions;
        try
        {
            root.name = AircraftId;
            var purchaseIconPath = ModPath + "/Icons/x02s_purchase_icon.png";
            AssetDatabase.ImportAsset(purchaseIconPath, ImportAssetOptions.ForceSynchronousImport);
            var purchaseImporter = AssetImporter.GetAtPath(purchaseIconPath) as TextureImporter
                ?? throw new InvalidOperationException("Missing X-02S purchase icon.");
            purchaseImporter.textureType = TextureImporterType.Sprite;
            purchaseImporter.spriteImportMode = SpriteImportMode.Single;
            purchaseImporter.alphaIsTransparency = true;
            purchaseImporter.mipmapEnabled = false;
            purchaseImporter.textureCompression = TextureImporterCompression.Uncompressed;
            purchaseImporter.SaveAndReimport();
            var purchaseIcon = AssetDatabase.LoadAssetAtPath<Sprite>(purchaseIconPath)
                ?? throw new InvalidOperationException("Could not import X-02S purchase icon.");
            var iconNode = new GameObject("WyvernPurchaseIcon");
            iconNode.transform.SetParent(root.transform, false);
            var iconRenderer = iconNode.AddComponent<SpriteRenderer>();
            iconRenderer.sprite = purchaseIcon;
            iconRenderer.enabled = false;
            var aircraft = root.GetComponent<Aircraft>();
            var aircraftProperties = new SerializedObject(aircraft);
            aircraftProperties.FindProperty("definition").objectReferenceValue = definition;
            aircraftProperties.ApplyModifiedPropertiesWithoutUndo();
            RemoveStockVisuals(root);
            var visual = AttachVisual(root, clips);
            var railgunClip = clips.Single(clip => clip.name == Bindings.RailgunClip);
            BuildRailgunBayRearCover(root, visual, railgunClip);
            var visualNodes = visual.GetComponentsInChildren<Transform>(true);
            // Aircraft dimensions describe the airframe. Exhaust and particle bounds extend beyond it.
            dimensions = BoundsOf(visual.GetComponentsInChildren<Renderer>(true));
            restPitch = FitLandingGear(root, visualNodes, out spawnHeight);
            FitCockpit(root, visualNodes);
            FitCockpitBoard(root, visualNodes);
            FitVisualEffects(root, visualNodes);
            FitWeaponHardpoints(root, visualNodes, visual, railgunClip);
            FitAirframeColliders(root);
            TunePropulsionAndFuel(root);
            var mainBayMounts = CreateMainBayMounts(root);
            var sideBayMounts = CreateSideBayMissileMounts(root);
            ConfigureHardpointSets(root, railgunMount, mainBayMounts, sideBayMounts);
            VerifySideBayStowedEnvelope(root, root.GetComponentInChildren<WeaponManager>(true));
            FitStatusDisplayTemplate(root);
            ValidateSurfaceBindings(root, visualNodes);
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
        properties.FindProperty("description").stringValue = "Experimental twin-engine multirole fighter with variable-geometry wings, internal missile bays, and an optional electromagnetic railgun.\nExterior by Boris Chung (BorisBC) — https://sketchfab.com/3d-models/x-02s-strike-wyvern-2e0fc9ab03e44b30817d53ff9c3c2d21";
        properties.FindProperty("code").stringValue = "X-02S";
        properties.FindProperty("length").floatValue = dimensions.size.z;
        properties.FindProperty("width").floatValue = dimensions.size.x;
        properties.FindProperty("height").floatValue = dimensions.size.y;
        properties.FindProperty("unitPrefab").objectReferenceValue = RequireAsset<GameObject>(PrefabPath);
        properties.FindProperty("spawnOffset").vector3Value = new Vector3(0, spawnHeight, -1.0f);
        properties.FindProperty("restRotation").vector3Value = new Vector3(restPitch, 0, 0);
        properties.FindProperty("value").floatValue = 160f;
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

        var clipByName = clips.ToDictionary(clip => clip.name, StringComparer.Ordinal);
        Showcase().SampleAnimation(visual, 0);
        clipByName[Bindings.GearClip].SampleAnimation(visual, clipByName[Bindings.GearClip].length); // Gear down.
        clipByName[Bindings.CanopyClip].SampleAnimation(visual, 0); // Canopy closed.
        clipByName[Bindings.WingClipLeft].SampleAnimation(visual, clipByName[Bindings.WingClipLeft].length); // Port wing spread.
        clipByName[Bindings.WingClipRight].SampleAnimation(visual, clipByName[Bindings.WingClipRight].length); // Starboard wing spread.
        clipByName[Bindings.NozzleClip].SampleAnimation(visual, clipByName[Bindings.NozzleClip].length); // Nozzles constricted at idle.
        clipByName[Bindings.HookClip].SampleAnimation(visual, 0); // Arresting hook stowed.
        clipByName[Bindings.BayDoorsClipLeft].SampleAnimation(visual, 0); // Port side bay doors closed.
        clipByName[Bindings.BayDoorsClipRight].SampleAnimation(visual, 0); // Starboard side bay doors closed.
        clipByName[Bindings.SidePylonsClipLeft].SampleAnimation(visual, 0); // Port under-intake missile pylon stowed.
        clipByName[Bindings.SidePylonsClipRight].SampleAnimation(visual, 0); // Starboard under-intake missile pylon stowed.
        clipByName[Bindings.GunHatchClip].SampleAnimation(visual, 0); // Internal gun hatch closed.
        clipByName[Bindings.RailgunClip].SampleAnimation(visual, 0); // EML railgun stowed.
        clipByName[Bindings.FlareDoorsClip].SampleAnimation(visual, 0); // Countermeasure / flare doors closed.

        foreach (var node in visual.GetComponentsInChildren<Transform>(true))
            node.gameObject.layer = AircraftLayer;
        // Strip inward glass duplicates and static display props before copying meshes.
        var nodes = visual.GetComponentsInChildren<Transform>(true);
        foreach (var name in new[] { "CanopyGlassInt_15", "CockpitGlassInt_27", "AAM3_258", "AAM4_261", "AAM5_278" })
        {
            var unused = FindNode(nodes, name).gameObject;
            unused.SetActive(false);
            foreach (var renderer in unused.GetComponentsInChildren<Renderer>(true))
                Object.DestroyImmediate(renderer);
            foreach (var filter in unused.GetComponentsInChildren<MeshFilter>(true))
                Object.DestroyImmediate(filter);
        }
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

        return visual;
    }

    private static void RemoveStockVisuals(GameObject root)
    {
        // The systems still use these named renderers and hinges for cockpit, damage, and effects.
        foreach (var filter in root.GetComponentsInChildren<MeshFilter>(true))
        {
            if (filter.name != "tacScreen" && !filter.name.StartsWith("thrustTransform_", StringComparison.Ordinal))
            {
                filter.sharedMesh = null;
                if (filter.name.EndsWith("_LOD1", StringComparison.Ordinal) &&
                    filter.TryGetComponent<MeshRenderer>(out var donorRenderer))
                    donorRenderer.sharedMaterials = Array.Empty<Material>();
            }
        }
        foreach (var skin in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (skin.GetComponentInParent<Pilot>() == null)
                skin.sharedMesh = null;
        }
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
        // Balance pilot eye height beneath the sloping windscreen bow while framing the front instrument brow and MFD.
        var eyePosition = seat.position + root.transform.TransformVector(new Vector3(0f, 0.91f, -0.11f));

        var pilot0 = root.GetComponentInChildren<Pilot>(true)
            ?? throw new InvalidOperationException("Missing stock front Pilot component.");
        pilot0.transform.position = root.transform.TransformPoint(new Vector3(0f, 0.22f, 6.72f));
        pilot0.transform.localScale = Vector3.one;
        // Position the cockpit camera after seating pilot0 so helmetCamPoint keeps its exact over-the-nose alignment.
        camera.position = eyePosition;

        var wsoObject = Object.Instantiate(pilot0.gameObject, pilot0.transform.parent);
        wsoObject.name = "WSO";
        var clonedCam = wsoObject.GetComponentsInChildren<Transform>(true)
            .FirstOrDefault(node => node.name == "helmetCamPoint");
        if (clonedCam != null)
            Object.DestroyImmediate(clonedCam.gameObject);
        wsoObject.transform.position = root.transform.TransformPoint(new Vector3(0f, 0.54f, 5.22f));
        wsoObject.transform.localRotation = pilot0.transform.localRotation;
        wsoObject.transform.localScale = Vector3.one;

        var wso = wsoObject.GetComponent<Pilot>()
            ?? throw new InvalidOperationException("Cloned WSO object is missing a Pilot component.");
        var wsoSkin = wsoObject.GetComponentInChildren<SkinnedMeshRenderer>(true);
        var wsoAnimator = wsoObject.GetComponentInChildren<Animator>(true);
        var wsoCollider = wsoObject.GetComponent<Collider>();
        if (wsoSkin == null || wsoSkin.sharedMesh == null || wsoAnimator == null || wsoCollider == null)
            throw new InvalidOperationException("WSO pilot is missing required SkinnedMeshRenderer, Animator, or Collider.");
        var pilot0Skin = pilot0.GetComponentInChildren<SkinnedMeshRenderer>(true);
        if (pilot0Skin == null || pilot0Skin.sharedMesh == null)
            throw new InvalidOperationException("Front pilot is missing SkinnedMeshRenderer mesh.");

        var wsoProps = new SerializedObject(wso);
        wsoProps.FindProperty("exitDirection").enumValueIndex = 1; // Right
        wsoProps.FindProperty("skinnedMeshRenderer").objectReferenceValue = wsoSkin;
        wsoProps.FindProperty("animator").objectReferenceValue = wsoAnimator;
        wsoProps.FindProperty("pilotCollider").objectReferenceValue = wsoCollider;
        wsoProps.FindProperty("aircraft").objectReferenceValue = root.GetComponent<Aircraft>();
        wsoProps.ApplyModifiedPropertiesWithoutUndo();

        var aircraftProps = new SerializedObject(root.GetComponent<Aircraft>());
        var pilotsProp = aircraftProps.FindProperty("pilots");
        pilotsProp.arraySize = 2;
        pilotsProp.GetArrayElementAtIndex(0).objectReferenceValue = pilot0;
        pilotsProp.GetArrayElementAtIndex(1).objectReferenceValue = wso;
        aircraftProps.ApplyModifiedPropertiesWithoutUndo();

        Debug.Log($"[Wyvern fit] Front pilot {pilot0.transform.position:F3}, WSO {wso.transform.position:F3}, " +
            $"camera {camera.position:F3}, forward {camera.forward:F3}");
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

    private static Sprite LoadRailgunIcon()
    {
        AssetDatabase.ImportAsset(RailgunIconPath, ImportAssetOptions.ForceSynchronousImport);
        var importer = AssetImporter.GetAtPath(RailgunIconPath) as TextureImporter
            ?? throw new InvalidOperationException($"Missing EML weapon icon texture at {RailgunIconPath}.");
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.spritePixelsPerUnit = 100f;
        importer.alphaIsTransparency = true;
        importer.mipmapEnabled = true;
        importer.filterMode = FilterMode.Bilinear;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.SaveAndReimport();
        var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(RailgunIconPath)
            ?? throw new InvalidOperationException($"Could not load EML weapon icon Sprite from {RailgunIconPath}.");
        Debug.Log($"[Wyvern weapons] Bound custom EML Railgun weaponIcon sprite ({sprite.texture.width}x{sprite.texture.height}).");
        return sprite;
    }

    private static WeaponMount CreateRailgunWeaponMount()
    {
        var stockRailInfo = RequireAsset<WeaponInfo>(StockRailgunInfo);
        var infoClone = Object.Instantiate(stockRailInfo);
        infoClone.name = "X02S_EML_Info";
        var info = StoreAsset(infoClone, RailgunInfoPath);
        var infoProps = new SerializedObject(info);
        infoProps.FindProperty("weaponName").stringValue = "EML Railgun";
        infoProps.FindProperty("shortName").stringValue = Bindings.RailgunShortName;
        infoProps.FindProperty("description").stringValue =
            "Ventral electromagnetic railgun firing Mach 7 hypervelocity kinetic penetrators.";
        infoProps.FindProperty("fireInterval").floatValue = 3.5f;
        infoProps.FindProperty("muzzleVelocity").floatValue = 2380f;
        infoProps.FindProperty("pierceDamage").floatValue = 3000f;
        infoProps.FindProperty("blastDamage").floatValue = 20f;
        infoProps.FindProperty("armorTierEffectiveness").floatValue = 9f;
        infoProps.FindProperty("dragCoef").floatValue = 0.025f;
        infoProps.FindProperty("costPerRound").floatValue = 0.08f;
        // Dedicated WyvernRailgun pod doors animate independently; avoid triggering stock Forward Bay doors on fire.
        infoProps.FindProperty("useWeaponDoors").boolValue = false;
        infoProps.FindProperty("boresight").boolValue = true;
        infoProps.FindProperty("weaponIcon").objectReferenceValue = LoadRailgunIcon();
        var req = infoProps.FindProperty("targetRequirements");
        req.FindPropertyRelative("minRange").floatValue = 0f;
        req.FindPropertyRelative("maxSpeed").floatValue = 100000f;
        req.FindPropertyRelative("minAlignment").floatValue = 15f;
        req.FindPropertyRelative("maxRange").floatValue = 15000f;
        infoProps.ApplyModifiedPropertiesWithoutUndo();

        var railgunTemp = RailgunPrefabPath + ".source.prefab";
        if (AssetDatabase.LoadAssetAtPath<Object>(railgunTemp) != null)
            AssetDatabase.DeleteAsset(railgunTemp);
        if (!AssetDatabase.CopyAsset(StockGun27Prefab, railgunTemp))
            throw new InvalidOperationException("Could not stage the stock gun prefab for the EML railgun.");
        var gunRoot = PrefabUtility.LoadPrefabContents(RailgunPrefabPath + ".source.prefab");
        try
        {
            gunRoot.name = Bindings.RailgunMountKey;
            foreach (var filter in gunRoot.GetComponentsInChildren<MeshFilter>(true))
                filter.sharedMesh = null;
            var gun = gunRoot.GetComponentInChildren<Gun>(true);
            var gunProps = new SerializedObject(gun);
            gunProps.FindProperty("info").objectReferenceValue = info;
            gunProps.FindProperty("ammo").intValue = 20;
            gunProps.FindProperty("magazineCapacity").intValue = 20;
            gunProps.FindProperty("fireRate").floatValue = 17f;
            gunProps.FindProperty("bulletSelfDestruct").floatValue = 12f;
            gunProps.FindProperty("bulletSpread").floatValue = 0.05f;
            gunProps.FindProperty("recoilImpulse").floatValue = 3500f;
            gunProps.FindProperty("tracerColor").colorValue = new Color(0.25f, 0.85f, 1f, 1f);
            gunProps.FindProperty("tracerRatio").intValue = 1;
            gunProps.FindProperty("tracerSize").floatValue = 2.5f;
            // A single source selects Gun.ShotSound's one-shot clip bank instead of its automatic-fire loop.
            var gunSources = gun.GetComponents<AudioSource>();
            foreach (var extraSource in gunSources.Skip(1))
                Object.DestroyImmediate(extraSource);
            gunProps.FindProperty("fireStart").objectReferenceValue = null;
            gunProps.FindProperty("fireSustained").objectReferenceValue = null;
            gunProps.FindProperty("fireEnd").objectReferenceValue = null;
            var fireSounds = gunProps.FindProperty("fireSounds");
            fireSounds.arraySize = 4;
            for (var index = 0; index < 4; index++)
            {
                fireSounds.GetArrayElementAtIndex(index).objectReferenceValue =
                    RequireAsset<AudioClip>($"{Stock}AudioClip/railgun{index + 1}_PLACEHOLDER.ogg");
            }
            var reload = new GameObject("EML Reload Audio");
            reload.transform.SetParent(gun.transform, false);
            var reloadSource = reload.AddComponent<AudioSource>();
            EditorUtility.CopySerialized(gunSources[0], reloadSource);
            reloadSource.clip = RequireAsset<AudioClip>(Stock + "AudioClip/railgun_reload_PLACEHOLDER.ogg");
            reloadSource.playOnAwake = false;
            reloadSource.loop = false;
            gunProps.FindProperty("reloadSound").objectReferenceValue = reloadSource;
            gunProps.FindProperty("impactEffectArmor").objectReferenceValue =
                RequireAsset<GameObject>(Stock + "GameObject/railgunHit_armor_PLACEHOLDER.prefab");
            gunProps.FindProperty("impactEffectGround").objectReferenceValue =
                RequireAsset<GameObject>(Stock + "GameObject/railgunHit_dusty_PLACEHOLDER.prefab");
            var muzzle = gunRoot.GetComponentsInChildren<Transform>(true).FirstOrDefault(node => node.name == "muzzle");
            if (muzzle != null)
                muzzle.localPosition = new Vector3(0f, -1.13f, 1.95f);
            gunProps.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.SaveAsPrefabAsset(gunRoot, RailgunPrefabPath, out var saved);
            if (!saved)
                throw new InvalidOperationException("Could not save the EML railgun prefab.");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(gunRoot);
            AssetDatabase.DeleteAsset(RailgunPrefabPath + ".source.prefab");
        }

        var stockMount = RequireAsset<WeaponMount>(StockGun27Mount);
        var mountClone = Object.Instantiate(stockMount);
        mountClone.name = Bindings.RailgunMountKey;
        var mount = StoreAsset(mountClone, RailgunMountPath);
        var mountProps = new SerializedObject(mount);
        mountProps.FindProperty("prefab").objectReferenceValue = RequireAsset<GameObject>(RailgunPrefabPath);
        mountProps.FindProperty("jsonKey").stringValue = Bindings.RailgunMountKey;
        mountProps.FindProperty("info").objectReferenceValue = info;
        mountProps.FindProperty("mountName").stringValue = "EML Railgun (20 rounds)";
        mountProps.FindProperty("ammo").intValue = 20;
        mountProps.FindProperty("mass").floatValue = 950f;
        mountProps.FindProperty("emptyCost").floatValue = 4.0f;
        mountProps.FindProperty("drag").floatValue = 0.02f;
        mountProps.FindProperty("RCS").floatValue = 0f;
        mountProps.FindProperty("GearSafety").boolValue = true;
        mountProps.FindProperty("GroundSafety").boolValue = true;
        mountProps.ApplyModifiedPropertiesWithoutUndo();
        Debug.Log("[Wyvern weapons] Created EML Railgun WeaponInfo, Gun prefab, and WeaponMount.");
        return mount;
    }

    private static void BuildRailgunBayRearCover(GameObject root, GameObject visual, AnimationClip railgunClip)
    {
        railgunClip.SampleAnimation(visual, 0f);
        var nodes = visual.GetComponentsInChildren<Transform>(true);
        var podTf = FindNode(nodes, "RailgunPod_11");
        var srcTf = FindNode(nodes, "Railgun_mat_Wyvern_ext3_0");
        var srcFilter = srcTf.GetComponent<MeshFilter>()
            ?? throw new InvalidOperationException("Missing MeshFilter on Railgun_mat_Wyvern_ext3_0.");
        var srcRenderer = srcTf.GetComponent<MeshRenderer>()
            ?? throw new InvalidOperationException("Missing MeshRenderer on Railgun_mat_Wyvern_ext3_0.");
        var srcMesh = srcFilter.sharedMesh
            ?? throw new InvalidOperationException("Missing sharedMesh on Railgun_mat_Wyvern_ext3_0.");

        var srcVerts = srcMesh.vertices;
        var srcNorms = srcMesh.normals;
        var srcUvs = srcMesh.uv;
        var aircraftPts = new Vector3[srcVerts.Length];
        for (var i = 0; i < srcVerts.Length; i++)
            aircraftPts[i] = root.transform.InverseTransformPoint(srcTf.TransformPoint(srcVerts[i]));

        var remap = new Dictionary<int, int>();
        var verts = new List<Vector3>();
        var norms = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();
        var coverBounds = new Bounds();
        var hasBounds = false;

        for (var sub = 0; sub < srcMesh.subMeshCount; sub++)
        {
            var indices = srcMesh.GetTriangles(sub);
            for (var t = 0; t < indices.Length; t += 3)
            {
                var ia = indices[t];
                var ib = indices[t + 1];
                var ic = indices[t + 2];
                var c = (aircraftPts[ia] + aircraftPts[ib] + aircraftPts[ic]) / 3f;
                var slopeY = Mathf.Lerp(-0.424f, -0.131f, Mathf.Clamp01((-5.06f - c.z) / 1.77f)) + 0.08f;
                if (c.z > -5.02f || c.y > slopeY)
                    continue;

                foreach (var srcIdx in new[] { ia, ib, ic })
                {
                    if (!hasBounds)
                    {
                        coverBounds = new Bounds(aircraftPts[srcIdx], Vector3.zero);
                        hasBounds = true;
                    }
                    else
                    {
                        coverBounds.Encapsulate(aircraftPts[srcIdx]);
                    }
                    if (!remap.TryGetValue(srcIdx, out var dstIdx))
                    {
                        dstIdx = verts.Count;
                        remap.Add(srcIdx, dstIdx);
                        verts.Add(podTf.InverseTransformPoint(srcTf.TransformPoint(srcVerts[srcIdx])));
                        var n = srcNorms != null && srcIdx < srcNorms.Length ? srcNorms[srcIdx] : Vector3.down;
                        norms.Add(podTf.InverseTransformDirection(srcTf.TransformDirection(n)).normalized);
                        uvs.Add(srcUvs != null && srcIdx < srcUvs.Length ? srcUvs[srcIdx] : Vector2.zero);
                    }
                    tris.Add(dstIdx);
                }
            }
        }

        var triCount = tris.Count / 3;
        if (triCount <= 50)
            throw new InvalidOperationException($"Expected >50 triangles for {Bindings.RailgunBayRearCover}, extracted {triCount}.");

        var mesh = new Mesh { name = Bindings.RailgunBayRearCover };
        mesh.SetVertices(verts);
        mesh.SetNormals(norms);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        mesh = StoreAsset(mesh, Generated + "/WyvernRailgunBayRearCover.asset");

        var cover = new GameObject(Bindings.RailgunBayRearCover) { layer = AircraftLayer };
        cover.transform.SetParent(podTf, false);
        cover.transform.localPosition = Vector3.zero;
        cover.transform.localRotation = Quaternion.identity;
        cover.transform.localScale = Vector3.one;
        cover.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = cover.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = srcRenderer.sharedMaterial;
        renderer.shadowCastingMode = ShadowCastingMode.On;
        renderer.receiveShadows = true;
        cover.SetActive(true);
        Debug.Log($"[Wyvern bay] Built {Bindings.RailgunBayRearCover} ({triCount} tris, aircraft bounds min={coverBounds.min:F3} max={coverBounds.max:F3}).");
    }

    private static readonly string[] ExtraMainBaySingleAssets =
    {
        "MonoBehaviour/ARM1_single_PLACEHOLDER.asset",
        "MonoBehaviour/AShM3_single_PLACEHOLDER.asset",
        "MonoBehaviour/bomb_500_glide_single_PLACEHOLDER.asset",
        "MonoBehaviour/AIR-2_Genie_single_PLACEHOLDER.asset",
    };

    private static void ResetGeneratedFolder(string folder, string prefix)
    {
        BlueprinterAssets.EnsureFolder(folder);
        foreach (var guid in AssetDatabase.FindAssets("", new[] { folder }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var fileName = Path.GetFileName(path);
            if (!string.IsNullOrEmpty(fileName) && fileName.StartsWith(prefix, StringComparison.Ordinal))
                AssetDatabase.DeleteAsset(path);
        }
    }

    private static List<WeaponMount> CreateMainBayMounts(GameObject root)
    {
        ResetGeneratedFolder(MainBayAssets, Bindings.MainBayMountPrefix);
        var weaponManager = root.GetComponentInChildren<WeaponManager>(true);
        var serialized = new SerializedObject(weaponManager);
        var sets = serialized.FindProperty("hardpointSets");
        var stockMounts = new List<WeaponMount>();
        var seenKeys = new HashSet<string>(StringComparer.Ordinal);

        void TryAddSourceMount(WeaponMount mount)
        {
            if (mount == null || mount.prefab == null)
                return;
            if (mount.prefab.GetComponentsInChildren<MountedMissile>(true).Length == 0)
                return;
            var key = !string.IsNullOrEmpty(mount.jsonKey) ? mount.jsonKey : mount.name.Replace("_PLACEHOLDER", "");
            if (seenKeys.Add(key))
                stockMounts.Add(mount);
        }

        for (var setIndex = 0; setIndex < sets.arraySize; setIndex++)
        {
            var set = sets.GetArrayElementAtIndex(setIndex);
            var setName = set.FindPropertyRelative("name").stringValue;
            if (setName != "Forward Weapon Bay" && setName != "Main Weapon Bay")
                continue;
            var options = set.FindPropertyRelative("weaponOptions");
            for (var opt = 0; opt < options.arraySize; opt++)
                TryAddSourceMount(options.GetArrayElementAtIndex(opt).objectReferenceValue as WeaponMount);
            break;
        }
        foreach (var relPath in ExtraMainBaySingleAssets)
            TryAddSourceMount(RequireAsset<WeaponMount>(Stock + relPath));

        if (stockMounts.Count == 0)
            throw new InvalidOperationException("No stock mounts found for Main Weapon Bay.");

        var adaptedMounts = new List<WeaponMount>(stockMounts.Count);
        foreach (var stockMount in stockMounts)
        {
            var baseKey = !string.IsNullOrEmpty(stockMount.jsonKey) ? stockMount.jsonKey : stockMount.name.Replace("_PLACEHOLDER", "");
            var adaptedName = Bindings.MainBayMountPrefix + baseKey;
            var srcPrefabPath = AssetDatabase.GetAssetPath(stockMount.prefab);
            if (string.IsNullOrEmpty(srcPrefabPath))
                throw new InvalidOperationException($"Missing prefab asset path for {stockMount.name}.");

            var tempPrefabPath = $"{MainBayAssets}/{adaptedName}.source.prefab";
            var finalPrefabPath = $"{MainBayAssets}/{adaptedName}.prefab";
            if (AssetDatabase.LoadAssetAtPath<Object>(tempPrefabPath) != null)
                AssetDatabase.DeleteAsset(tempPrefabPath);
            if (!AssetDatabase.CopyAsset(srcPrefabPath, tempPrefabPath))
                throw new InvalidOperationException($"Could not stage main bay prefab from {srcPrefabPath}.");

            var mountRoot = PrefabUtility.LoadPrefabContents(tempPrefabPath);
            try
            {
                mountRoot.name = adaptedName;
                EnsureUniqueSiblingNames(mountRoot.transform);
                var missiles = mountRoot.GetComponentsInChildren<MountedMissile>(true);
                if (missiles.Length == 0)
                    throw new InvalidOperationException($"Expected MountedMissile components on {srcPrefabPath}.");

                foreach (var filter in mountRoot.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (filter.GetComponentInParent<MountedMissile>() == null)
                        filter.sharedMesh = null;
                }

                var meshBoundsList = new Bounds[missiles.Length];
                for (var i = 0; i < missiles.Length; i++)
                {
                    var mTf = missiles[i].transform;
                    var b = new Bounds();
                    var any = false;
                    foreach (var mf in mTf.GetComponentsInChildren<MeshFilter>(true))
                    {
                        if (mf.sharedMesh == null)
                            continue;
                        foreach (var v in mf.sharedMesh.vertices)
                        {
                            var pt = mTf.InverseTransformPoint(mf.transform.TransformPoint(v));
                            if (!any) { b = new Bounds(pt, Vector3.zero); any = true; }
                            else b.Encapsulate(pt);
                        }
                    }
                    if (!any)
                        b = new Bounds(Vector3.zero, new Vector3(0.20f, 0.20f, 3.0f));
                    meshBoundsList[i] = b;
                }

                var refExt = meshBoundsList[0].extents;
                var slotCenters = ComputeMainBaySlotCenters(missiles.Length, refExt);
                for (var i = 0; i < missiles.Length; i++)
                {
                    var mTf = missiles[i].transform;
                    mTf.localRotation = Quaternion.identity;
                    var cz = Mathf.Clamp(slotCenters[i].z, -2.42f + meshBoundsList[i].extents.z, 2.66f - meshBoundsList[i].extents.z);
                    var targetCenter = new Vector3(slotCenters[i].x, slotCenters[i].y, cz);
                    var desiredLocalPos = targetCenter - meshBoundsList[i].center;
                    mTf.position = mountRoot.transform.TransformPoint(desiredLocalPos);

                    var mSerialized = new SerializedObject(missiles[i]);
                    mSerialized.FindProperty("railDirection").enumValueIndex = 1; // Down
                    mSerialized.FindProperty("railLength").floatValue = 0.45f;
                    mSerialized.FindProperty("railSpeed").floatValue = 4.0f;
                    mSerialized.FindProperty("railDelay").floatValue = 0f;
                    mSerialized.ApplyModifiedPropertiesWithoutUndo();
                }

                var totalBounds = new Bounds();
                var anyTotal = false;
                for (var i = 0; i < missiles.Length; i++)
                {
                    var mTf = missiles[i].transform;
                    foreach (var mf in mTf.GetComponentsInChildren<MeshFilter>(true))
                    {
                        if (mf.sharedMesh == null)
                            continue;
                        foreach (var v in mf.sharedMesh.vertices)
                        {
                            var pt = mountRoot.transform.InverseTransformPoint(mf.transform.TransformPoint(v));
                            if (!anyTotal) { totalBounds = new Bounds(pt, Vector3.zero); anyTotal = true; }
                            else totalBounds.Encapsulate(pt);
                        }
                    }
                }

                var maxAbsX = Mathf.Max(Mathf.Abs(totalBounds.min.x), Mathf.Abs(totalBounds.max.x));
                var stowedMinZ = -2.55f + totalBounds.min.z;
                var stowedMaxZ = -2.55f + totalBounds.max.z;
                if (maxAbsX > 0.398f || totalBounds.min.y < -0.355f || totalBounds.max.y > 0.340f ||
                    stowedMinZ < -5.08f || stowedMaxZ > 0.22f)
                {
                    throw new InvalidOperationException(
                        $"Adapted bay mount {adaptedName} exceeds X-02S main bay envelope: " +
                        $"X=[{totalBounds.min.x:F3},{totalBounds.max.x:F3}], Y=[{totalBounds.min.y:F3},{totalBounds.max.y:F3}], " +
                        $"stowedZ=[{stowedMinZ:F3},{stowedMaxZ:F3}].");
                }

                var lodGroup = mountRoot.GetComponent<LODGroup>();
                if (lodGroup != null)
                    lodGroup.RecalculateBounds();

                PrefabUtility.SaveAsPrefabAsset(mountRoot, finalPrefabPath, out var saved);
                if (!saved)
                    throw new InvalidOperationException($"Could not save adapted bay prefab {finalPrefabPath}.");

                Debug.Log($"[Wyvern weapons] Adapted {adaptedName} ({missiles.Length}x): " +
                    $"X=[{totalBounds.min.x:F3},{totalBounds.max.x:F3}], Y=[{totalBounds.min.y:F3},{totalBounds.max.y:F3}], " +
                    $"stowedZ=[{stowedMinZ:F3},{stowedMaxZ:F3}].");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(mountRoot);
                AssetDatabase.DeleteAsset(tempPrefabPath);
            }

            var mountClone = Object.Instantiate(stockMount);
            mountClone.name = adaptedName;
            var adaptedMount = StoreAsset(mountClone, $"{MainBayAssets}/{adaptedName}.asset");
            var mountProps = new SerializedObject(adaptedMount);
            mountProps.FindProperty("prefab").objectReferenceValue = RequireAsset<GameObject>(finalPrefabPath);
            mountProps.FindProperty("jsonKey").stringValue = adaptedName;
            mountProps.FindProperty("missileBay").boolValue = true;
            mountProps.FindProperty("drag").floatValue = 0f;
            mountProps.FindProperty("emptyDrag").floatValue = 0f;
            mountProps.FindProperty("RCS").floatValue = 0f;
            mountProps.FindProperty("emptyRCS").floatValue = 0f;
            var dontAdd = mountProps.FindProperty("dontAutomaticallyAddToEncyclopedia");
            if (dontAdd != null)
                dontAdd.boolValue = true;
            mountProps.ApplyModifiedPropertiesWithoutUndo();
            adaptedMounts.Add(adaptedMount);
        }

        return adaptedMounts;
    }

    private static List<WeaponMount> CreateSideBayMissileMounts(GameObject root)
    {
        ResetGeneratedFolder(SideBayAssets, Bindings.SideBayMountPrefix);
        var sideHpL = root.GetComponentsInChildren<Transform>(true).Single(t => t.name == "sideWeaponBay_L");
        var rootToAircraft = root.transform.worldToLocalMatrix;
        var hpToAircraft = rootToAircraft * sideHpL.localToWorldMatrix;

        var stockIrm = RequireAsset<WeaponMount>(Stock + "MonoBehaviour/AAM3_single_internal_PLACEHOLDER.asset");
        var result = new List<WeaponMount> { stockIrm };

        var specs = new (string StockPath, string AdaptedKey, string MountName, int TargetCount, bool StripAllNonMissile, bool KeepForwardRail, float[] XOffsets)[]
        {
            ("MonoBehaviour/AAM3_single_internal_PLACEHOLDER.asset", Bindings.SideBayMountPrefix + "AAM3_double", "IRM-S2 x2", 2, true, false, new[] { -0.125f, 0.125f }),
            ("MonoBehaviour/AAM1_single_PLACEHOLDER.asset", Bindings.SideBayMountPrefix + "AAM1_single", "MMR-S3", 1, true, false, new[] { 0f }),
            ("MonoBehaviour/AIR-2_Genie_single_PLACEHOLDER.asset", Bindings.SideBayMountPrefix + "AIR2_single", "AIR-2 Genie", 1, true, false, new[] { 0f }),
            ("MonoBehaviour/Rocket2_4Pod_PLACEHOLDER.asset", Bindings.SideBayMountPrefix + "Rocket2_4Pod", "AGR-24 Kingpin x4", -1, false, true, null),
        };

        foreach (var spec in specs)
        {
            var stockMount = RequireAsset<WeaponMount>(Stock + spec.StockPath);
            var srcPrefabPath = AssetDatabase.GetAssetPath(stockMount.prefab);
            if (string.IsNullOrEmpty(srcPrefabPath))
                throw new InvalidOperationException($"Missing prefab asset path for {stockMount.name}.");

            var tempPrefabPath = $"{SideBayAssets}/{spec.AdaptedKey}.source.prefab";
            var finalPrefabPath = $"{SideBayAssets}/{spec.AdaptedKey}.prefab";
            if (AssetDatabase.LoadAssetAtPath<Object>(tempPrefabPath) != null)
                AssetDatabase.DeleteAsset(tempPrefabPath);
            if (!AssetDatabase.CopyAsset(srcPrefabPath, tempPrefabPath))
                throw new InvalidOperationException($"Could not stage side bay prefab from {srcPrefabPath}.");

            var mountRoot = PrefabUtility.LoadPrefabContents(tempPrefabPath);
            try
            {
                mountRoot.name = spec.AdaptedKey;
                foreach (var filter in mountRoot.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (spec.StripAllNonMissile)
                    {
                        if (filter.GetComponentInParent<MountedMissile>() == null)
                            filter.sharedMesh = null;
                    }
                    else if (filter.name.StartsWith("pylon", StringComparison.OrdinalIgnoreCase))
                    {
                        filter.sharedMesh = null;
                    }
                }

                var missiles = mountRoot.GetComponentsInChildren<MountedMissile>(true).ToList();
                if (missiles.Count == 0)
                    throw new InvalidOperationException($"Expected MountedMissile components on {srcPrefabPath}.");

                if (spec.TargetCount == 2 && missiles.Count == 1)
                {
                    var template = missiles[0].gameObject;
                    var cloneGo = Object.Instantiate(template, template.transform.parent);
                    cloneGo.name = template.name + " (1)";
                    missiles = mountRoot.GetComponentsInChildren<MountedMissile>(true).ToList();
                }
                else if (spec.TargetCount == 1 && missiles.Count > 1)
                {
                    for (var i = missiles.Count - 1; i >= 1; i--)
                        Object.DestroyImmediate(missiles[i].gameObject);
                    missiles = mountRoot.GetComponentsInChildren<MountedMissile>(true).ToList();
                }

                EnsureUniqueSiblingNames(mountRoot.transform);

                // Arrange single/double missiles symmetrically before fitting into the sloped side bay cavity.
                if (spec.XOffsets != null && spec.XOffsets.Length == missiles.Count)
                {
                    for (var i = 0; i < missiles.Count; i++)
                    {
                        var mTf = missiles[i].transform;
                        mTf.localRotation = Quaternion.identity;
                        var p = mTf.localPosition;
                        p.x = spec.XOffsets[i];
                        mTf.localPosition = p;
                    }
                }

                // Measure vertices in aircraft space to compute optimal Y/Z shift inside the sloped side bay cavity.
                var prefabWorldToRoot = mountRoot.transform.worldToLocalMatrix;
                var allMfs = mountRoot.GetComponentsInChildren<MeshFilter>(true)
                    .Where(mf => mf.sharedMesh != null).ToArray();
                if (allMfs.Length == 0)
                    throw new InvalidOperationException($"No meshes found on {spec.AdaptedKey}.");

                void Measure(out float minDoor, out float minCeil, out float minZ, out float maxZ, out float minAbsX, out float maxAbsX)
                {
                    minDoor = float.PositiveInfinity;
                    minCeil = float.PositiveInfinity;
                    minZ = float.PositiveInfinity;
                    maxZ = float.NegativeInfinity;
                    minAbsX = float.PositiveInfinity;
                    maxAbsX = float.NegativeInfinity;
                    foreach (var mf in allMfs)
                    {
                        var mat = hpToAircraft * (prefabWorldToRoot * mf.transform.localToWorldMatrix);
                        foreach (var v in mf.sharedMesh.vertices)
                        {
                            var pt = mat.MultiplyPoint3x4(v);
                            var doorInnerY = -0.931f - 0.1848f * (pt.z + 2.10f);
                            var ceilY = -0.342f - 0.158f * (pt.z + 2.20f);
                            minDoor = Mathf.Min(minDoor, pt.y - doorInnerY);
                            minCeil = Mathf.Min(minCeil, ceilY - pt.y);
                            minZ = Mathf.Min(minZ, pt.z);
                            maxZ = Mathf.Max(maxZ, pt.z);
                            minAbsX = Mathf.Min(minAbsX, Mathf.Abs(pt.x));
                            maxAbsX = Mathf.Max(maxAbsX, Mathf.Abs(pt.x));
                        }
                    }
                }

                var moveTargets = spec.TargetCount > 0
                    ? missiles.Select(m => m.transform).ToArray()
                    : mountRoot.transform.Cast<Transform>().ToArray();

                void ShiftRootChildren(Vector3 aircraftDelta)
                {
                    var rootDelta = hpToAircraft.inverse.MultiplyVector(aircraftDelta);
                    var worldDelta = mountRoot.transform.TransformVector(rootDelta);
                    foreach (var tf in moveTargets)
                        tf.position += worldDelta;
                }

                // First center Z within [-4.80, -1.80]
                Measure(out _, out _, out var z0, out var z1, out _, out _);
                var zCenterShift = -3.30f - 0.5f * (z0 + z1);
                ShiftRootChildren(new Vector3(0f, 0f, zCenterShift));

                // Then equalize door & ceiling margins (favoring ceiling margin slightly per envelope 0.025 door vs 0.035 ceil)
                Measure(out var doorClr, out var ceilClr, out _, out _, out _, out _);
                var yShift = 0.5f * (ceilClr - doorClr) - 0.005f;
                ShiftRootChildren(new Vector3(0f, yShift, 0f));

                // Final safety measure log
                Measure(out doorClr, out ceilClr, out z0, out z1, out var ax0, out var ax1);
                Debug.Log($"[Wyvern weapons] Fitted side-bay {spec.AdaptedKey}: |X|=[{ax0:F3},{ax1:F3}], Z=[{z0:F3},{z1:F3}], doorClr={doorClr:F3}m, ceilClr={ceilClr:F3}m.");

                foreach (var missile in missiles)
                {
                    var mSerialized = new SerializedObject(missile);
                    if (!spec.KeepForwardRail)
                    {
                        mSerialized.FindProperty("railDirection").enumValueIndex = 1; // Down
                        mSerialized.FindProperty("railLength").floatValue = 0.35f;
                        mSerialized.FindProperty("railSpeed").floatValue = 4.0f;
                        mSerialized.FindProperty("railDelay").floatValue = 0f;
                    }
                    else
                    {
                        mSerialized.FindProperty("railDirection").enumValueIndex = 0; // Forward
                    }
                    mSerialized.ApplyModifiedPropertiesWithoutUndo();
                }

                var lodGroup = mountRoot.GetComponent<LODGroup>();
                if (lodGroup != null)
                    lodGroup.RecalculateBounds();

                PrefabUtility.SaveAsPrefabAsset(mountRoot, finalPrefabPath, out var saved);
                if (!saved)
                    throw new InvalidOperationException($"Could not save side bay prefab {finalPrefabPath}.");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(mountRoot);
                AssetDatabase.DeleteAsset(tempPrefabPath);
            }

            var mountClone = Object.Instantiate(stockMount);
            mountClone.name = spec.AdaptedKey;
            var adaptedMount = StoreAsset(mountClone, $"{SideBayAssets}/{spec.AdaptedKey}.asset");
            var mountProps = new SerializedObject(adaptedMount);
            mountProps.FindProperty("prefab").objectReferenceValue = RequireAsset<GameObject>(finalPrefabPath);
            mountProps.FindProperty("jsonKey").stringValue = spec.AdaptedKey;
            mountProps.FindProperty("mountName").stringValue = spec.MountName;
            if (spec.TargetCount == 2)
            {
                mountProps.FindProperty("ammo").intValue = 2;
                mountProps.FindProperty("mass").floatValue = stockMount.mass * 2f;
            }
            else if (spec.TargetCount == 1 && stockMount.ammo > 1)
            {
                mountProps.FindProperty("ammo").intValue = 1;
                mountProps.FindProperty("mass").floatValue = stockMount.mass / stockMount.ammo;
            }
            mountProps.FindProperty("missileBay").boolValue = true;
            mountProps.FindProperty("drag").floatValue = 0f;
            mountProps.FindProperty("emptyDrag").floatValue = 0f;
            mountProps.FindProperty("RCS").floatValue = 0f;
            mountProps.FindProperty("emptyRCS").floatValue = 0f;
            var dontAdd = mountProps.FindProperty("dontAutomaticallyAddToEncyclopedia");
            if (dontAdd != null)
                dontAdd.boolValue = true;
            mountProps.ApplyModifiedPropertiesWithoutUndo();
            result.Add(adaptedMount);
        }

        return result;
    }

    private static void EnsureUniqueSiblingNames(Transform parent)
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < parent.childCount; i++)
        {
            var child = parent.GetChild(i);
            var baseName = child.name;
            if (!used.Add(baseName))
            {
                var suffix = 1;
                while (!used.Add($"{baseName} ({suffix})"))
                    suffix++;
                child.name = $"{baseName} ({suffix})";
            }
            if (child.childCount > 0)
                EnsureUniqueSiblingNames(child);
        }
    }

    private static Vector3[] ComputeMainBaySlotCenters(int count, Vector3 ext)
    {
        const float maxHalfW = 0.380f;
        const float minY = -0.330f;
        const float maxY = 0.275f;
        const float centerZ = 0.12f;

        if (count == 1)
        {
            return new[]
            {
                new Vector3(0f, Mathf.Clamp(-0.02f, minY + ext.y, maxY - ext.y), centerZ),
            };
        }
        if (count == 6)
        {
            var xOff = Mathf.Min(0.21f, Mathf.Max(0.12f, maxHalfW - ext.x));
            var yTop = Mathf.Min(0.12f, maxY - ext.y);
            var yBot = Mathf.Max(-0.15f, minY + ext.y);
            var zOff = Mathf.Min(ext.z + 0.06f, 2.50f - ext.z);
            var zFront = centerZ + zOff;
            var zRear = centerZ - zOff;
            return new[]
            {
                new Vector3(0f, yBot, zFront),
                new Vector3(-xOff, yTop, zFront),
                new Vector3(xOff, yTop, zFront),
                new Vector3(0f, yBot, zRear),
                new Vector3(-xOff, yTop, zRear),
                new Vector3(xOff, yTop, zRear),
            };
        }
        if (count == 3)
        {
            if (ext.z * 4f + 0.08f <= 5.08f && ext.x * 4f + 0.03f <= maxHalfW * 2f)
            {
                var xOff2 = Mathf.Clamp(ext.x + 0.02f, 0.14f, maxHalfW - ext.x);
                var yC = Mathf.Clamp(-0.02f, minY + ext.y, maxY - ext.y);
                var zOff = Mathf.Min(ext.z + 0.06f, 2.50f - ext.z);
                return new[]
                {
                    new Vector3(-xOff2, yC, centerZ + zOff),
                    new Vector3(xOff2, yC, centerZ + zOff),
                    new Vector3(0f, yC, centerZ - zOff),
                };
            }
            var xOff = Mathf.Min(0.22f, Mathf.Max(0.11f, maxHalfW - ext.x));
            var yTop = Mathf.Min(0.115f, maxY - ext.y);
            var yBot = Mathf.Max(-0.155f, minY + ext.y);
            return new[]
            {
                new Vector3(0f, yBot, centerZ - 0.05f),
                new Vector3(-xOff, yTop, centerZ + 0.05f),
                new Vector3(xOff, yTop, centerZ + 0.05f),
            };
        }
        if (count == 4)
        {
            var xOff = Mathf.Min(0.185f, Mathf.Max(0.10f, maxHalfW - ext.x));
            var yTop = Mathf.Min(0.110f, maxY - ext.y);
            var yBot = Mathf.Max(-0.150f, minY + ext.y);
            return new[]
            {
                new Vector3(-xOff, yTop, centerZ + 0.06f),
                new Vector3(xOff, yTop, centerZ + 0.06f),
                new Vector3(-xOff, yBot, centerZ - 0.06f),
                new Vector3(xOff, yBot, centerZ - 0.06f),
            };
        }
        if (count == 2)
        {
            var yC = Mathf.Clamp(-0.02f, minY + ext.y, maxY - ext.y);
            if (ext.z * 4f + 0.08f <= 5.08f)
            {
                var zOff = Mathf.Min(ext.z + 0.04f, 2.50f - ext.z);
                return new[]
                {
                    new Vector3(0f, yC, centerZ + zOff),
                    new Vector3(0f, yC, centerZ - zOff),
                };
            }
            if (ext.x * 4f + 0.02f <= maxHalfW * 2f)
            {
                var xOff = Mathf.Clamp(ext.x + 0.01f, 0.14f, maxHalfW - ext.x);
                return new[]
                {
                    new Vector3(-xOff, yC, centerZ),
                    new Vector3(xOff, yC, centerZ),
                };
            }
            var diagX = Mathf.Max(0.10f, Mathf.Min(0.170f, maxHalfW - ext.x));
            var diagYOff = Mathf.Min(0.09f, Mathf.Max(0f, 0.5f * ((maxY - minY) - ext.y * 2f)));
            var diagZOff = Mathf.Min(ext.z + 0.04f, 2.50f - ext.z);
            return new[]
            {
                new Vector3(-diagX, yC + diagYOff, centerZ + diagZOff),
                new Vector3(diagX, yC - diagYOff, centerZ - diagZOff),
            };
        }

        var fallback = new Vector3[count];
        for (var i = 0; i < count; i++)
        {
            var frac = count <= 1 ? 0f : (i / (float)(count - 1) - 0.5f) * 2f;
            fallback[i] = new Vector3(frac * Mathf.Max(0.05f, maxHalfW - ext.x), 0f, centerZ);
        }
        return fallback;
    }

    private static void ConfigureHardpointSets(GameObject root, WeaponMount railgunMount,
        List<WeaponMount> mainBayMounts, List<WeaponMount> sideBayMounts)
    {
        var weaponManager = root.GetComponentInChildren<WeaponManager>(true);
        var serialized = new SerializedObject(weaponManager);
        var sets = serialized.FindProperty("hardpointSets");

        for (var index = sets.arraySize - 1; index >= 0; index--)
        {
            if (sets.GetArrayElementAtIndex(index).FindPropertyRelative("name").stringValue == "Rear Weapon Bay")
                sets.DeleteArrayElementAtIndex(index);
        }

        var attached = false;
        for (var index = 0; index < sets.arraySize; index++)
        {
            var set = sets.GetArrayElementAtIndex(index);
            var setName = set.FindPropertyRelative("name").stringValue;
            if (setName != "Forward Weapon Bay" && setName != "Main Weapon Bay")
                continue;
            set.FindPropertyRelative("name").stringValue = "Main Weapon Bay";
            var options = set.FindPropertyRelative("weaponOptions");
            options.ClearArray();
            options.InsertArrayElementAtIndex(0);
            options.GetArrayElementAtIndex(0).objectReferenceValue = null;
            foreach (var mount in mainBayMounts)
            {
                options.InsertArrayElementAtIndex(options.arraySize);
                options.GetArrayElementAtIndex(options.arraySize - 1).objectReferenceValue = mount;
            }
            options.InsertArrayElementAtIndex(options.arraySize);
            options.GetArrayElementAtIndex(options.arraySize - 1).objectReferenceValue = railgunMount;
            attached = true;
            break;
        }
        if (!attached)
            throw new InvalidOperationException("Could not find Forward Weapon Bay hardpoint set for the EML railgun.");

        void SetOptions(SerializedProperty setProp, List<WeaponMount> mounts)
        {
            var options = setProp.FindPropertyRelative("weaponOptions");
            options.ClearArray();
            options.InsertArrayElementAtIndex(0);
            options.GetArrayElementAtIndex(0).objectReferenceValue = null;
            foreach (var m in mounts)
            {
                options.InsertArrayElementAtIndex(options.arraySize);
                options.GetArrayElementAtIndex(options.arraySize - 1).objectReferenceValue = m;
            }
        }

        void SplitPairedSet(string oldName, string leftName, string rightName, string symmetryName,
            string leftHpName, string rightHpName, List<WeaponMount> overrideOptions)
        {
            var idx = -1;
            for (var i = 0; i < sets.arraySize; i++)
            {
                if (sets.GetArrayElementAtIndex(i).FindPropertyRelative("name").stringValue == oldName)
                {
                    idx = i;
                    break;
                }
            }
            if (idx < 0)
                throw new InvalidOperationException($"Could not find hardpoint set '{oldName}' to split.");

            sets.InsertArrayElementAtIndex(idx);
            var leftSet = sets.GetArrayElementAtIndex(idx);
            var rightSet = sets.GetArrayElementAtIndex(idx + 1);

            leftSet.FindPropertyRelative("name").stringValue = leftName;
            leftSet.FindPropertyRelative("SymmetryWithPrev").boolValue = false;
            leftSet.FindPropertyRelative("SymmetryName").stringValue = symmetryName;

            rightSet.FindPropertyRelative("name").stringValue = rightName;
            rightSet.FindPropertyRelative("SymmetryWithPrev").boolValue = true;
            rightSet.FindPropertyRelative("SymmetryName").stringValue = symmetryName;

            if (overrideOptions != null)
            {
                SetOptions(leftSet, overrideOptions);
                SetOptions(rightSet, overrideOptions);
            }

            void KeepOnlyHardpoint(SerializedProperty setProp, string keepName)
            {
                var hps = setProp.FindPropertyRelative("hardpoints");
                for (var h = hps.arraySize - 1; h >= 0; h--)
                {
                    var tf = (Transform)hps.GetArrayElementAtIndex(h).FindPropertyRelative("transform").objectReferenceValue;
                    if (tf == null || tf.name != keepName)
                        hps.DeleteArrayElementAtIndex(h);
                }
                if (hps.arraySize != 1)
                    throw new InvalidOperationException($"Expected 1 hardpoint ({keepName}) on {setProp.FindPropertyRelative("name").stringValue}, found {hps.arraySize}.");
            }

            KeepOnlyHardpoint(leftSet, leftHpName);
            KeepOnlyHardpoint(rightSet, rightHpName);
        }

        SplitPairedSet("Side Weapon Bays", Bindings.LeftSideBaySet, Bindings.RightSideBaySet, Bindings.SideBaysSymmetryName,
            "sideWeaponBay_L", "sideWeaponBay_R", sideBayMounts);

        serialized.ApplyModifiedPropertiesWithoutUndo();
        Debug.Log($"[Wyvern weapons] Configured {sets.arraySize} hardpoint sets (Main Bay: {mainBayMounts.Count} racks + EML, Side Bays L/R: {sideBayMounts.Count} options each, Wing Pylons paired).");
    }

    private static Transform ReparentHardpointUnscaled(Transform visualParent, string anchorName, Transform hpTransform,
        Vector3 worldPos, Quaternion worldRot)
    {
        var anchor = AddPresentationNode(visualParent, anchorName, worldPos);
        anchor.rotation = worldRot;
        hpTransform.SetParent(anchor, false);
        hpTransform.localPosition = Vector3.zero;
        hpTransform.localRotation = Quaternion.identity;
        hpTransform.localScale = Vector3.one;
        if (Vector3.Distance(hpTransform.lossyScale, Vector3.one) >= 0.002f)
            throw new InvalidOperationException($"Reparented hardpoint {hpTransform.name} has non-unit lossyScale {hpTransform.lossyScale}.");
        return anchor;
    }

    private static void FitWeaponHardpoints(GameObject root, Transform[] visualNodes, GameObject visual, AnimationClip railgunClip)
    {
        // Stock gun_27mm_internal places muzzle at (0, +0.038, +3.0) and muzzleFlash/muzzleSmoke at (0, 0, -2.236),
        // giving a net flash/smoke offset of (0, +0.038, +0.764) from the "gun" hardpoint.
        // Wing pylon racks follow their pylons' nose-down cant (~3.0-3.2 deg), while the under-intake side bays
        // follow PortOuterPylon_262 / StarOuterPylon_259's ~9.0 deg bay rail slope inside the X-02S cavity.
        var mappings = new Dictionary<string, (string[] SetNames, string VisualNode, string AnchorName, Func<Bounds, Vector3> Anchor, float PitchDeg, bool BindPylonRenderer)>(StringComparer.Ordinal)
        {
            ["gun"] = (new[] { "Internal Cannon" }, "MainBody_276", "WyvernCannonMount", _ =>
            {
                var gunBounds = BoundsOf(FindNode(visualNodes, "Gun_87").GetComponentsInChildren<MeshRenderer>(false));
                return new Vector3(gunBounds.center.x, gunBounds.center.y - 0.038f, gunBounds.max.z + 0.08f - 0.764f);
            }, 0f, false),
            ["hardpoint_pylon_L1"] = (new[] { "Inner Wing Pylons" }, "PortOptionalPylon1_265", "WyvernPylonMountL1", b => new Vector3(b.center.x, b.min.y + 0.080f, b.center.z + 0.24f), 3.2f, true),
            ["hardpoint_pylon_R1"] = (new[] { "Inner Wing Pylons" }, "StarOptionalPylon1_266", "WyvernPylonMountR1", b => new Vector3(b.center.x, b.min.y + 0.080f, b.center.z + 0.24f), 3.2f, true),
            ["hardpoint_pylon_L2"] = (new[] { "Outer Wing Pylons" }, "PortOptionalPylon2_264", "WyvernPylonMountL2", b => new Vector3(b.center.x, b.min.y + 0.065f, b.center.z + 0.26f), 3.0f, true),
            ["hardpoint_pylon_R2"] = (new[] { "Outer Wing Pylons" }, "StarOptionalPylon2_267", "WyvernPylonMountR2", b => new Vector3(b.center.x, b.min.y + 0.065f, b.center.z + 0.26f), 3.0f, true),
            ["sideWeaponBay_L"] = (new[] { "Side Weapon Bays" }, "PortOuterPylon_262", "WyvernSideBayMountL", b => new Vector3(b.center.x, b.min.y + 0.23f, b.center.z - 0.25f), 9.0f, false),
            ["sideWeaponBay_R"] = (new[] { "Side Weapon Bays" }, "StarOuterPylon_259", "WyvernSideBayMountR", b => new Vector3(b.center.x, b.min.y + 0.23f, b.center.z - 0.25f), 9.0f, false),
            ["weaponBay_F"] = (new[] { "Forward Weapon Bay", "Main Weapon Bay" }, "Railgun_9", Bindings.MainBayRackMount, _ => root.transform.TransformPoint(new Vector3(0f, -0.02f, -2.55f)), 0f, false),
        };

        var weaponManager = root.GetComponentInChildren<WeaponManager>(true);
        var serialized = new SerializedObject(weaponManager);
        var sets = serialized.FindProperty("hardpointSets");
        var fitted = 0;
        var summary = new List<string>();
        Transform mainBayAnchor = null;
        Transform weaponBayF = null;

        for (var setIndex = 0; setIndex < sets.arraySize; setIndex++)
        {
            var set = sets.GetArrayElementAtIndex(setIndex);
            var setName = set.FindPropertyRelative("name").stringValue;
            var hardpoints = set.FindPropertyRelative("hardpoints");
            for (var hpIndex = 0; hpIndex < hardpoints.arraySize; hpIndex++)
            {
                var hp = hardpoints.GetArrayElementAtIndex(hpIndex);
                var hpTransform = (Transform)hp.FindPropertyRelative("transform").objectReferenceValue;
                if (hpTransform == null || !mappings.TryGetValue(hpTransform.name, out var spec) || !spec.SetNames.Contains(setName))
                    continue;

                var visualNode = FindNode(visualNodes, spec.VisualNode);
                var renderers = visualNode.GetComponentsInChildren<MeshRenderer>(false);
                var bounds = renderers.Length > 0 ? BoundsOf(renderers) : new Bounds(visualNode.position, Vector3.zero);
                var anchor = ReparentHardpointUnscaled(visualNode, spec.AnchorName, hpTransform, spec.Anchor(bounds),
                    root.transform.rotation * Quaternion.Euler(spec.PitchDeg, 0f, 0f));

                if (hpTransform.name == "weaponBay_F")
                {
                    mainBayAnchor = anchor;
                    weaponBayF = hpTransform;
                }

                if (spec.BindPylonRenderer)
                {
                    var pylonRenderer = visualNode.GetComponentInChildren<MeshRenderer>(false);
                    hp.FindPropertyRelative("Pylon").objectReferenceValue = pylonRenderer;
                    var options = hp.FindPropertyRelative("pylonOptions");
                    for (var optIndex = 0; optIndex < options.arraySize; optIndex++)
                        options.GetArrayElementAtIndex(optIndex).FindPropertyRelative("renderer").objectReferenceValue = pylonRenderer;
                    hp.FindPropertyRelative("Plug").objectReferenceValue = null;
                }

                fitted++;
                summary.Add($"{hpTransform.name}->{spec.VisualNode}={hpTransform.position:F3}@{spec.PitchDeg:F1}deg");
            }
        }

        if (fitted != mappings.Count || mainBayAnchor == null || weaponBayF == null)
            throw new InvalidOperationException($"Expected to fit {mappings.Count} hardpoints (cannon/wing/side-bay/main-bay), but matched {fitted}.");

        serialized.ApplyModifiedPropertiesWithoutUndo();

        // Machined trapeze weapon carriage bolted to the RailgunArm1/Arm2 knuckles (hidden when EML is equipped).
        BlueprinterAssets.EnsureFolder(MainBayAssets);
        var rackBarMesh = StoreAsset(BuildMainBayTrapezeCarriageMesh(Bindings.MainBayRackBar),
            MainBayAssets + "/WyvernMainBayRackBar.asset");
        var rackBarMat = PresentationMaterial("WyvernMainBayRackMat", new Color(0.16f, 0.17f, 0.19f), Color.black);
        rackBarMat.SetFloat("_Metallic", 0.65f);
        rackBarMat.SetFloat("_Smoothness", 0.42f);
        rackBarMat.SetFloat("_Cull", (int)CullMode.Back);
        EditorUtility.SetDirty(rackBarMat);
        var rackBar = AddPresentationNode(mainBayAnchor, Bindings.MainBayRackBar, mainBayAnchor.position);
        rackBar.localPosition = Vector3.zero;
        rackBar.localRotation = Quaternion.identity;
        rackBar.localScale = Vector3.one;
        var barFilter = rackBar.gameObject.AddComponent<MeshFilter>();
        barFilter.sharedMesh = rackBarMesh;
        var barRenderer = rackBar.gameObject.AddComponent<MeshRenderer>();
        barRenderer.sharedMaterial = rackBarMat;
        barRenderer.shadowCastingMode = ShadowCastingMode.On;
        barRenderer.receiveShadows = true;

        // Recompute EML muzzle localPosition in the deployed Railgun_9 / weaponBay_F frame.
        railgunClip.SampleAnimation(visual, railgunClip.length);
        // Each rail moves independently. Keep the visual markers on the animated meshes.
        foreach (var railName in new[] { "RailgunBarrel1_5", "RailgunBarrel2_6" })
        {
            var rail = FindNode(visualNodes, railName);
            var bounds = BoundsOf(rail.GetComponentsInChildren<Renderer>(true));
            var tip = new Vector3(bounds.center.x, bounds.center.y, bounds.max.z);
            var marker = AddPresentationNode(rail, Bindings.DischargeTip, tip);
            marker.rotation = Quaternion.identity;
        }
        var barrelBounds = BoundsOf(FindNode(visualNodes, "RailgunBarrel1_5").GetComponentsInChildren<Renderer>(true));
        var tipWorld = new Vector3(barrelBounds.center.x, barrelBounds.center.y, barrelBounds.max.z + 0.05f);
        var muzzleLocal = weaponBayF.InverseTransformPoint(tipWorld);
        var railPrefab = PrefabUtility.LoadPrefabContents(RailgunPrefabPath);
        try
        {
            var muzzle = railPrefab.GetComponentsInChildren<Transform>(true).FirstOrDefault(node => node.name == "muzzle");
            if (muzzle == null)
                throw new InvalidOperationException("Missing muzzle transform on EML railgun prefab.");
            muzzle.localPosition = muzzleLocal;
            PrefabUtility.SaveAsPrefabAsset(railPrefab, RailgunPrefabPath, out var saved);
            if (!saved)
                throw new InvalidOperationException("Could not save updated EML muzzle position.");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(railPrefab);
        }
        railgunClip.SampleAnimation(visual, 0f);

        Debug.Log($"[Wyvern weapons] Fitted {fitted} unscaled reparented hardpoints: {string.Join(", ", summary)}; EML muzzle={muzzleLocal:F3}.");
    }

    private static void VerifySideBayStowedEnvelope(GameObject root, WeaponManager weaponManager)
    {
        var rootToAircraft = root.transform.worldToLocalMatrix;
        var serialized = new SerializedObject(weaponManager);
        var sets = serialized.FindProperty("hardpointSets");
        var verifiedNames = new HashSet<string>(StringComparer.Ordinal);
        var failures = new List<string>();
        var totalChecked = 0;

        for (var setIndex = 0; setIndex < sets.arraySize; setIndex++)
        {
            var set = sets.GetArrayElementAtIndex(setIndex);
            var setName = set.FindPropertyRelative("name").stringValue;
            if (setName != "Side Weapon Bays" &&
                setName != Bindings.LeftSideBaySet &&
                setName != Bindings.RightSideBaySet)
                continue;
            var options = set.FindPropertyRelative("weaponOptions");
            var hardpoints = set.FindPropertyRelative("hardpoints");
            for (var hpIndex = 0; hpIndex < hardpoints.arraySize; hpIndex++)
            {
                var hpTransform = (Transform)hardpoints.GetArrayElementAtIndex(hpIndex)
                    .FindPropertyRelative("transform").objectReferenceValue;
                if (hpTransform == null || (hpTransform.name != "sideWeaponBay_L" && hpTransform.name != "sideWeaponBay_R"))
                    continue;

                verifiedNames.Add(hpTransform.name);
                var hpToAircraft = rootToAircraft * hpTransform.localToWorldMatrix;

                for (var optIndex = 0; optIndex < options.arraySize; optIndex++)
                {
                    var mount = options.GetArrayElementAtIndex(optIndex).objectReferenceValue as WeaponMount;
                    if (mount == null || mount.prefab == null)
                        continue;
                    var meshFilters = mount.prefab.GetComponentsInChildren<MeshFilter>(true)
                        .Where(filter => filter.sharedMesh != null)
                        .ToArray();
                    if (meshFilters.Length == 0)
                        continue;

                    totalChecked++;
                    var prefabWorldToRoot = mount.prefab.transform.worldToLocalMatrix;
                    var stowedBounds = new Bounds();
                    var anyVert = false;
                    var minDoorClearance = float.PositiveInfinity;
                    var minCeilClearance = float.PositiveInfinity;
                    var minAbsX = float.PositiveInfinity;
                    var maxAbsX = float.NegativeInfinity;

                    foreach (var mf in meshFilters)
                    {
                        var meshToAircraft = hpToAircraft * (prefabWorldToRoot * mf.transform.localToWorldMatrix);
                        foreach (var v in mf.sharedMesh.vertices)
                        {
                            var pt = meshToAircraft.MultiplyPoint3x4(v);
                            if (!anyVert)
                            {
                                stowedBounds = new Bounds(pt, Vector3.zero);
                                anyVert = true;
                            }
                            else
                            {
                                stowedBounds.Encapsulate(pt);
                            }

                            var doorInnerY = -0.931f - 0.1848f * (pt.z + 2.10f);
                            var ceilY = -0.342f - 0.158f * (pt.z + 2.20f);
                            minDoorClearance = Mathf.Min(minDoorClearance, pt.y - doorInnerY);
                            minCeilClearance = Mathf.Min(minCeilClearance, ceilY - pt.y);
                            minAbsX = Mathf.Min(minAbsX, Mathf.Abs(pt.x));
                            maxAbsX = Mathf.Max(maxAbsX, Mathf.Abs(pt.x));
                        }
                    }

                    if (!anyVert)
                        throw new InvalidOperationException($"No vertices found when validating {mount.jsonKey} on {hpTransform.name}.");

                    var ok = stowedBounds.max.z <= -1.80f && stowedBounds.min.z >= -4.80f &&
                        minAbsX >= 0.76f && maxAbsX <= 1.44f &&
                        minDoorClearance >= 0.025f && minCeilClearance >= 0.035f;
                    var report = $"{mount.jsonKey} on {hpTransform.name}: " +
                        $"|X|=[{minAbsX:F3},{maxAbsX:F3}], Y=[{stowedBounds.min.y:F3},{stowedBounds.max.y:F3}], " +
                        $"Z=[{stowedBounds.min.z:F3},{stowedBounds.max.z:F3}], doorClr={minDoorClearance:F3}m, ceilClr={minCeilClearance:F3}m";
                    if (!ok)
                        failures.Add(report);
                    else
                        Debug.Log($"[Wyvern weapons] Verified stowed side-bay {report}");
                }
            }
        }

        if (verifiedNames.Count != 2)
            throw new InvalidOperationException($"Expected to verify both sideWeaponBay_L and sideWeaponBay_R, matched {verifiedNames.Count}.");
        if (failures.Count > 0)
            throw new InvalidOperationException($"Side-bay stowed envelope violations ({failures.Count}/{totalChecked}):\n" + string.Join("\n", failures));
        Debug.Log($"[Wyvern weapons] All {totalChecked} side-bay mount checks passed.");
    }

    private static void FitAirframeColliders(GameObject root)
    {
        // Fit the jointed stock airframe colliders to the X-02S silhouette (forward-swept wings,
        // canards, canted V-tail, extended nose, intakes, gearbays, nacelles, and aft twin nozzles)
        // using strictly convex hulls while keeping every part clear of its neighbors so physics
        // joints do not self-collide.
        var fits = new (string Name, Vector3 Center, Vector3 Size)[]
        {
            ("nose", new Vector3(0f, -0.16f, 10.05f), new Vector3(0.65f, 0.70f, 2.75f)),
            ("wingRoot_L", new Vector3(-2.25f, 0.32f, 2.45f), new Vector3(2.25f, 0.34f, 2.30f)),
            ("wingRoot_R", new Vector3(2.25f, 0.32f, 2.45f), new Vector3(2.25f, 0.34f, 2.30f)),
            ("wing1_L", new Vector3(-3.55f, 0.30f, -2.55f), new Vector3(2.05f, 0.36f, 3.60f)),
            ("wing1_R", new Vector3(3.55f, 0.30f, -2.55f), new Vector3(2.05f, 0.36f, 3.60f)),
            ("wing2_L", new Vector3(-5.55f, 0.32f, -2.85f), new Vector3(1.85f, 0.30f, 3.20f)),
            ("wing2_R", new Vector3(5.55f, 0.32f, -2.85f), new Vector3(1.85f, 0.30f, 3.20f)),
            ("wingtip_L", new Vector3(-7.82f, 0.34f, -3.05f), new Vector3(2.55f, 0.24f, 3.20f)),
            ("wingtip_R", new Vector3(7.82f, 0.34f, -3.05f), new Vector3(2.55f, 0.24f, 3.20f)),
            ("intake_L", new Vector3(-1.38f, -0.43f, 0.84f), new Vector3(0.60f, 1.08f, 4.52f)),
            ("intake_R", new Vector3(1.38f, -0.43f, 0.84f), new Vector3(0.60f, 1.08f, 4.52f)),
            ("flap_L", new Vector3(-3.30f, 0.34f, -4.78f), new Vector3(1.55f, 0.24f, 0.72f)),
            ("flap_R", new Vector3(3.30f, 0.34f, -4.78f), new Vector3(1.55f, 0.24f, 0.72f)),
            ("aileron_L", new Vector3(-5.45f, 0.34f, -4.96f), new Vector3(1.55f, 0.20f, 0.84f)),
            ("aileron_R", new Vector3(5.45f, 0.34f, -4.96f), new Vector3(1.55f, 0.20f, 0.84f)),
            ("wing1_FL", new Vector3(-3.55f, 0.32f, -0.45f), new Vector3(1.85f, 0.22f, 0.48f)),
            ("wing1_FR", new Vector3(3.55f, 0.32f, -0.45f), new Vector3(1.85f, 0.22f, 0.48f)),
            ("wing2_FL", new Vector3(-5.55f, 0.32f, -0.95f), new Vector3(1.75f, 0.20f, 0.48f)),
            ("wing2_FR", new Vector3(5.55f, 0.32f, -0.95f), new Vector3(1.75f, 0.20f, 0.48f)),
        };

        var colliders = root.GetComponentsInChildren<MeshCollider>(true);
        var fittedCount = 0;

        void AssignColliderMesh(string name, Func<Transform, Mesh> buildMesh)
        {
            var collider = colliders.Single(part => part.name == name);
            var mesh = buildMesh(collider.transform);
            collider.sharedMesh = StoreAsset(mesh, $"{Generated}/Collider_{name}.asset");
            collider.convex = true;
            fittedCount++;
        }

        foreach (var fit in fits)
            AssignColliderMesh(fit.Name, space => BoxMesh(fit.Name, fit.Center, fit.Size, space));

        foreach (var (sign, suffix) in new[] { (-1, "L"), (1, "R") })
        {
            var xTailMin = Mathf.Min(sign * 1.62f, sign * 2.18f);
            var xTailMax = Mathf.Max(sign * 1.62f, sign * 2.18f);
            var xTipMin = Mathf.Min(sign * 1.64f, sign * 1.84f);
            var xTipMax = Mathf.Max(sign * 1.64f, sign * 1.84f);

            var nozzleName = $"nozzle_{suffix}";
            AssignColliderMesh(nozzleName, space =>
                OctagonFrustumMesh(nozzleName, sign * 0.971f, 0.576f, -8.32f, 0.47f, -9.34f, 0.38f, space));

            var engineName = $"engine_{suffix}";
            AssignColliderMesh(engineName, space => ConvexLoftMesh(engineName, new[]
            {
                SideChamferedRing(sign, -4.92f, 0.46f, 1.56f, -0.34f, 1.32f, 0.16f, 0.30f, 0.34f, 0.20f),
                SideChamferedRing(sign, -8.24f, 0.46f, 1.50f, 0.06f, 1.12f, 0.24f, 0.32f, 0.28f, 0.24f),
            }, space));

            var gearbayName = $"gearbay_{suffix}";
            AssignColliderMesh(gearbayName, space => ConvexLoftMesh(gearbayName, new[]
            {
                SideChamferedRing(sign, -1.52f, 0.50f, 1.68f, -0.64f, 0.65f, 0.12f, 0.24f, 0.24f, 0.12f),
                SideChamferedRing(sign, -4.82f, 0.50f, 1.66f, -0.34f, 0.95f, 0.14f, 0.28f, 0.30f, 0.14f),
            }, space));

            var tailSideName = $"tail_{suffix}";
            AssignColliderMesh(tailSideName, space => ConvexLoftMesh(tailSideName, new[]
            {
                RectRing(-4.95f, xTailMin, xTailMax, 0.00f, 0.68f),
                RectRing(-8.35f, xTailMin, xTailMax, 0.14f, 0.68f),
                RectRing(-10.05f, xTipMin, xTipMax, 0.38f, 0.55f),
            }, space));

            var elevatorName = $"elevator_{suffix}";
            AssignColliderMesh(elevatorName, space => CantedSlabMesh(
                elevatorName,
                new Vector3(sign * 2.34f, 0.50f, -5.25f),
                new Vector3(sign * 2.34f, 0.50f, -9.55f),
                new Vector3(sign * 3.88f, 2.10f, -6.60f),
                new Vector3(sign * 3.88f, 2.10f, -8.30f),
                0.10f,
                space));
        }

        AssignColliderMesh("tail", space => ConvexLoftMesh("tail", new[]
        {
            RectRing(-7.80f, -0.38f, 0.38f, -0.06f, 0.74f),
            RectRing(-10.50f, -0.22f, 0.22f, 0.24f, 0.44f),
        }, space));

        AssignColliderMesh("fuselage_R", space => ConvexLoftMesh("fuselage_R", new[]
        {
            RectRing(-1.55f, -0.40f, 0.40f, -0.40f, 0.80f),
            RectRing(-4.85f, -0.40f, 0.40f, -0.40f, 0.80f),
            RectRing(-7.72f, -0.40f, 0.40f, -0.12f, 0.80f),
        }, space));

        // Reflect the X-02S's scaled-back armor for mobility (85% of stock damage tolerances on
        // non-cockpit airframe parts, keeping cockpit protection intact for landings and carrier traps).
        var tunedParts = 0;
        foreach (var part in root.GetComponentsInChildren<UnitPart>(true))
        {
            if (part.name == "cockpit")
                continue;
            var serialized = new SerializedObject(part);
            var armor = serialized.FindProperty("armorProperties");
            if (armor == null)
                continue;
            var changed = false;
            foreach (var field in new[] { "pierceTolerance", "blastTolerance", "fireTolerance" })
            {
                var prop = armor.FindPropertyRelative(field);
                if (prop != null && prop.floatValue > 0f)
                {
                    prop.floatValue *= 0.85f;
                    changed = true;
                }
            }
            if (changed)
            {
                serialized.ApplyModifiedPropertiesWithoutUndo();
                tunedParts++;
            }
        }
        Debug.Log($"[Wyvern fit] Fitted {fittedCount} airframe hitboxes and tuned armor on {tunedParts} parts.");
    }

    private static Vector3[] RectRing(float z, float xMin, float xMax, float yMin, float yMax) => new[]
    {
        new Vector3(xMin, yMin, z),
        new Vector3(xMax, yMin, z),
        new Vector3(xMax, yMax, z),
        new Vector3(xMin, yMax, z),
    };

    private static Vector3[] ChamferedRing(
        float z, float xMin, float xMax, float yMin, float yMax,
        float cLeft, float cRight, float cBot, float cTop) => new[]
    {
        new Vector3(xMin + cLeft, yMin, z),
        new Vector3(xMax - cRight, yMin, z),
        new Vector3(xMax, yMin + cBot, z),
        new Vector3(xMax, yMax - cTop, z),
        new Vector3(xMax - cRight, yMax, z),
        new Vector3(xMin + cLeft, yMax, z),
        new Vector3(xMin, yMax - cTop, z),
        new Vector3(xMin, yMin + cBot, z),
    };

    private static Vector3[] SideChamferedRing(
        int sign, float z, float xIn, float xOut, float yMin, float yMax,
        float cIn, float cOut, float cBot, float cTop) => sign < 0
        ? ChamferedRing(z, -xOut, -xIn, yMin, yMax, cOut, cIn, cBot, cTop)
        : ChamferedRing(z, xIn, xOut, yMin, yMax, cIn, cOut, cBot, cTop);

    private static Mesh OctagonFrustumMesh(
        string name, float cx, float cy, float zFront, float rFront, float zBack, float rBack, Transform space)
    {
        var front = new Vector3[8];
        var back = new Vector3[8];
        for (var i = 0; i < 8; i++)
        {
            var angle = (i + 0.5f) * 2f * Mathf.PI / 8f;
            var cos = Mathf.Cos(angle);
            var sin = Mathf.Sin(angle);
            front[i] = new Vector3(cx + rFront * cos, cy + rFront * sin, zFront);
            back[i] = new Vector3(cx + rBack * cos, cy + rBack * sin, zBack);
        }
        return ConvexLoftMesh(name, new[] { front, back }, space);
    }

    private static Mesh CantedSlabMesh(
        string name, Vector3 rootFwd, Vector3 rootAft, Vector3 tipFwd, Vector3 tipAft,
        float halfThickness, Transform space)
    {
        var dx = tipFwd.x - rootFwd.x;
        var dy = tipFwd.y - rootFwd.y;
        var len = Mathf.Sqrt(dx * dx + dy * dy);
        var normal = new Vector3(-dy / len, dx / len, 0f) * halfThickness;
        var front = new[] { rootFwd - normal, rootFwd + normal, tipFwd + normal, tipFwd - normal };
        var aft = new[] { rootAft - normal, rootAft + normal, tipAft + normal, tipAft - normal };
        return ConvexLoftMesh(name, new[] { front, aft }, space);
    }

    private static Mesh ConvexLoftMesh(string name, Vector3[][] rings, Transform space)
    {
        if (rings == null || rings.Length < 2)
            throw new ArgumentException($"Convex loft {name} requires at least 2 rings.");
        var count = rings[0].Length;
        if (count < 3 || rings.Any(ring => ring.Length != count))
            throw new ArgumentException($"Convex loft {name} requires uniform rings with at least 3 vertices.");

        var area2 = 0f;
        for (var i = 0; i < count; i++)
        {
            var a = rings[0][i];
            var b = rings[0][(i + 1) % count];
            area2 += a.x * b.y - b.x * a.y;
        }
        var reverseRings = area2 < 0f;

        var vertices = new Vector3[rings.Length * count];
        for (var r = 0; r < rings.Length; r++)
        {
            for (var i = 0; i < count; i++)
            {
                var src = reverseRings ? rings[r][count - 1 - i] : rings[r][i];
                vertices[r * count + i] = space != null ? space.InverseTransformPoint(src) : src;
            }
        }

        var tris = new List<int>();
        // Front cap (+Z outward)
        for (var i = 1; i < count - 1; i++)
        {
            tris.Add(0);
            tris.Add(i);
            tris.Add(i + 1);
        }
        // Back cap (-Z outward)
        var backBase = (rings.Length - 1) * count;
        for (var i = 1; i < count - 1; i++)
        {
            tris.Add(backBase);
            tris.Add(backBase + i + 1);
            tris.Add(backBase + i);
        }
        // Side quads between adjacent rings
        for (var r = 0; r < rings.Length - 1; r++)
        {
            for (var i = 0; i < count; i++)
            {
                var j = (i + 1) % count;
                var a = r * count + i;
                var b = r * count + j;
                var c = (r + 1) * count + j;
                var d = (r + 1) * count + i;
                tris.Add(a);
                tris.Add(d);
                tris.Add(c);
                tris.Add(a);
                tris.Add(c);
                tris.Add(b);
            }
        }

        if (space != null && space.lossyScale.x * space.lossyScale.y * space.lossyScale.z < 0f)
        {
            for (var t = 0; t < tris.Count; t += 3)
            {
                var tmp = tris[t + 1];
                tris[t + 1] = tris[t + 2];
                tris[t + 2] = tmp;
            }
        }

        var mesh = new Mesh { name = name + " contact hull", vertices = vertices, triangles = tris.ToArray() };
        mesh.RecalculateBounds();
        mesh.RecalculateNormals();
        return mesh;
    }

    private static Mesh BuildMainBayTrapezeCarriageMesh(string name)
    {
        var verts = new List<Vector3>();
        var norms = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();

        void AddFace(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Vector3 normal)
        {
            var start = verts.Count;
            verts.Add(p0); verts.Add(p1); verts.Add(p2); verts.Add(p3);
            norms.Add(normal); norms.Add(normal); norms.Add(normal); norms.Add(normal);
            uvs.Add(new Vector2(0f, 0f)); uvs.Add(new Vector2(0f, 1f));
            uvs.Add(new Vector2(1f, 1f)); uvs.Add(new Vector2(1f, 0f));
            tris.Add(start); tris.Add(start + 1); tris.Add(start + 2);
            tris.Add(start); tris.Add(start + 2); tris.Add(start + 3);
        }

        void AddBox(Vector3 center, Vector3 size)
        {
            var e = size * 0.5f;
            var x0 = center.x - e.x; var x1 = center.x + e.x;
            var y0 = center.y - e.y; var y1 = center.y + e.y;
            var z0 = center.z - e.z; var z1 = center.z + e.z;
            // Winding verified for Unity left-handed coords (outward normals).
            AddFace(new Vector3(x0, y0, z0), new Vector3(x0, y1, z0), new Vector3(x1, y1, z0), new Vector3(x1, y0, z0), Vector3.back);
            AddFace(new Vector3(x1, y0, z1), new Vector3(x1, y1, z1), new Vector3(x0, y1, z1), new Vector3(x0, y0, z1), Vector3.forward);
            AddFace(new Vector3(x0, y0, z1), new Vector3(x0, y1, z1), new Vector3(x0, y1, z0), new Vector3(x0, y0, z0), Vector3.left);
            AddFace(new Vector3(x1, y0, z0), new Vector3(x1, y1, z0), new Vector3(x1, y1, z1), new Vector3(x1, y0, z1), Vector3.right);
            AddFace(new Vector3(x0, y1, z0), new Vector3(x0, y1, z1), new Vector3(x1, y1, z1), new Vector3(x1, y1, z0), Vector3.up);
            AddFace(new Vector3(x0, y0, z1), new Vector3(x0, y0, z0), new Vector3(x1, y0, z0), new Vector3(x1, y0, z1), Vector3.down);
        }

        // Spine beam connecting front and rear trapeze arm knuckles.
        AddBox(new Vector3(0f, 0.308f, -0.15f), new Vector3(0.28f, 0.056f, 3.66f));
        // Front and rear pivot yokes bolted onto RailgunArm1 and RailgunArm2 knuckles.
        AddBox(new Vector3(0f, 0.313f, 0.028f), new Vector3(0.35f, 0.088f, 0.24f));
        AddBox(new Vector3(0f, 0.315f, -1.811f), new Vector3(0.35f, 0.088f, 0.24f));
        // Three transverse BRU cross-beams.
        foreach (var z in new[] { 0.95f, 0.028f, -0.95f })
            AddBox(new Vector3(0f, 0.298f, z), new Vector3(0.64f, 0.044f, 0.12f));
        // Twin outboard rails and four sway-brace shoes.
        foreach (var x in new[] { -0.21f, 0.21f })
        {
            AddBox(new Vector3(x, 0.272f, 0f), new Vector3(0.048f, 0.044f, 2.30f));
            foreach (var z in new[] { -0.70f, 0.70f })
                AddBox(new Vector3(x, 0.240f, z), new Vector3(0.064f, 0.036f, 0.16f));
        }
        // Centerline ejector drop-rail and three stanchions.
        AddBox(new Vector3(0f, 0.252f, 0.05f), new Vector3(0.068f, 0.060f, 2.40f));
        foreach (var z in new[] { 0.75f, 0.03f, -0.75f })
            AddBox(new Vector3(0f, 0.180f, z), new Vector3(0.054f, 0.120f, 0.14f));

        var mesh = new Mesh { name = name };
        mesh.SetVertices(verts);
        mesh.SetNormals(norms);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateBounds();
        return mesh;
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
