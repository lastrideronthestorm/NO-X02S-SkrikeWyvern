using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Wyvern;
using Object = UnityEngine.Object;

public static partial class WyvernFirstFlight
{
    private const float SourceFramesPerSecond = 24;

    private static bool IsWingNode(string node) =>
        node.Contains("Wingtip") || node.Contains("Winglet") || node.Contains("LeadingEdge") ||
        node.Contains("CanardTip") || node.Contains("Elevon") || node.Contains("PressureReliefDoor");

    private static AnimationClip[] BuildMotionClips()
    {
        var showcase = Showcase();
        var gear = SliceTrack(showcase, Bindings.GearClip, 40, 80,
            node => node.Contains("Gear") || node.Contains("SuspensionArm"));
        var canopy = SliceTrack(showcase, Bindings.CanopyClip, 140, 160, node => node.StartsWith("Canopy", StringComparison.Ordinal));
        var wingsLeft = SliceTrack(showcase, Bindings.WingClipLeft, 0, 50,
            node => node.StartsWith("Port", StringComparison.Ordinal) && IsWingNode(node));
        var wingsRight = SliceTrack(showcase, Bindings.WingClipRight, 0, 50,
            node => node.StartsWith("Star", StringComparison.Ordinal) && IsWingNode(node));
        var nozzles = SliceTrack(showcase, Bindings.NozzleClip, 0, 80,
            node => node.Contains("Nozzle"));
        var hook = SliceTrack(showcase, Bindings.HookClip, 95, 120,
            node => node.IndexOf("Hook", StringComparison.OrdinalIgnoreCase) >= 0);
        var bayDoors = SliceTrack(showcase, Bindings.BayDoorsClip, 80, 100,
            node => node.StartsWith("BarDoor", StringComparison.Ordinal));
        var sidePylons = SliceTrack(showcase, Bindings.SidePylonsClip, 90, 100,
            node => node.Contains("OuterPylon"));
        var flareDoors = SliceTrack(showcase, Bindings.FlareDoorsClip, 90, 100,
            node => node.Contains("CMDoor"));
        var gunHatch = SliceTrack(showcase, Bindings.GunHatchClip, 165, 170,
            node => node.StartsWith("GunHatch", StringComparison.Ordinal));
        var railgun = SliceTrack(showcase, Bindings.RailgunClip, 120, 155,
            node => node.StartsWith("Railgun", StringComparison.Ordinal));
        VerifyMotion(gear, canopy, wingsLeft, wingsRight, nozzles, hook, bayDoors, sidePylons, flareDoors, gunHatch, railgun);
        return new[] { gear, canopy, wingsLeft, wingsRight, nozzles, hook, bayDoors, sidePylons, gunHatch, railgun, flareDoors };
    }

    private static AnimationClip SliceTrack(AnimationClip source, string name, int startFrame, int endFrame,
        Func<string, bool> includesNode)
    {
        var clip = new AnimationClip { name = name, legacy = true, frameRate = source.frameRate, wrapMode = WrapMode.ClampForever };
        var start = startFrame / SourceFramesPerSecond;
        var end = endFrame / SourceFramesPerSecond;
        foreach (var binding in AnimationUtility.GetCurveBindings(source))
        {
            if (!includesNode(LeafName(binding.path)))
                continue;

            var original = AnimationUtility.GetEditorCurve(source, binding);
            var keys = original.keys.Where(key => key.time >= start && key.time <= end).ToList();
            if (keys.Count == 0 || keys[0].time > start)
                keys.Insert(0, new Keyframe(start, original.Evaluate(start)));
            if (keys[keys.Count - 1].time < end)
                keys.Add(new Keyframe(end, original.Evaluate(end)));
            for (var index = 0; index < keys.Count; index++)
            {
                var key = keys[index];
                key.time -= start;
                keys[index] = key;
            }
            AnimationUtility.SetEditorCurve(clip, binding, new AnimationCurve(keys.ToArray()));
        }
        clip.EnsureQuaternionContinuity();
        var curves = AnimationUtility.GetCurveBindings(clip);
        if (curves.Length == 0 || !Mathf.Approximately(clip.length, end - start))
            throw new InvalidOperationException($"Invalid {name} track length or binding count.");
        Debug.Log($"[Wyvern motion] {name}: {curves.Length} bindings, {curves.Select(curve => curve.path).Distinct().Count()} pivots, {clip.length:F3}s.");
        return StoreAsset(clip, $"{Generated}/{name}.anim");
    }

    private static void VerifyMotion(AnimationClip gear, AnimationClip canopy, AnimationClip wingsLeft,
        AnimationClip wingsRight, AnimationClip nozzles, AnimationClip hook, AnimationClip bayDoors, AnimationClip sidePylons,
        AnimationClip flareDoors, AnimationClip gunHatch, AnimationClip railgun)
    {
        RequirePivots(gear, "NoseGearMain_214", "PortGearMain_232", "StarGearMain_222", "NoseGearDoor3_192",
            "PortNoseGearDoor_193", "RearGearPortDoorMain_200", "RearGearStarDoorMain_197", "NoseGearHydraulics1_212",
            "PortGearHydraulics1_233", "StarGearHydraulics1_223");
        RequirePivots(canopy, "Canopy_18", "CanopyCylinder_14", "CanopyHydraulic_19");
        RequirePivots(wingsLeft, "PortWingtip_41", "PortWingletTopBase_45", "PortLeadingEdgeTop_36",
            "PortLeadingEdgeBtm_37", "PortCanardTip_54", "PortElevon_52", "PortPressureReliefDoor_77");
        RequirePivots(wingsRight, "StarWingtip_74", "StarWingletTopBase_70", "StarLeadingEdgeTop_64",
            "StarLeadingEdgeBtm_65", "StarCanardTip_57", "StarElevon_49", "StarPressureReliefDoor_79");
        RequirePivots(nozzles, "PortNozzleRing_136", "StarNozzleRing_188",
            "PortOutsideNozzleFlap1_124", "StarOutsideNozzleFlap1_170",
            "PortInsideNozzleBlade1_92", "StarInsideNozzleBlade1_172");
        RequirePivots(hook, "LandingHookDoor_83", "landingHook_81");
        RequirePivots(bayDoors, "BarDoor1_250", "BarDoor2_248", "BarDoor3_254", "BarDoor4_252");
        RequirePivots(sidePylons, "PortOuterPylon_262", "StarOuterPylon_259");
        RequirePivots(flareDoors, "PortCMDoor_273", "StarCMDoor_271");
        RequirePivots(gunHatch, "GunHatch_85");
        RequirePivots(railgun, "RailgunPodDoor1_1", "RailgunPodDoor2_0", "RailgunArm1_10", "Railgun_9",
            "RailgunArm2_4", "RailgunPowerCable_3", "RailgunPowerCableEnd_2", "RailgunROT_7",
            "Railgunsight_8", "RailgunBarrel1_5", "RailgunBarrel2_6");

        var allTracks = new[] { gear, canopy, wingsLeft, wingsRight, nozzles, hook, bayDoors, sidePylons, flareDoors, gunHatch, railgun };
        var allPaths = allTracks.SelectMany(track => AnimationUtility.GetCurveBindings(track)
            .Select(binding => binding.path).Distinct()).ToArray();
        var liveSurfaces = Bindings.Surfaces.Select(surface => surface.ModelPivot).ToArray();
        var nonComposingSurfaces = Bindings.Surfaces.Where(surface => !surface.ComposesWithWings)
            .Select(surface => surface.ModelPivot).ToArray();
        var nonWingPaths = allTracks.Where(track => track != wingsLeft && track != wingsRight)
            .SelectMany(track => AnimationUtility.GetCurveBindings(track).Select(binding => LeafName(binding.path)).Distinct()).ToArray();
        var wingPivots = AnimationUtility.GetCurveBindings(wingsLeft).Concat(AnimationUtility.GetCurveBindings(wingsRight))
            .Select(binding => LeafName(binding.path)).Distinct().ToArray();
        if (allPaths.Distinct().Count() != allPaths.Length ||
            nonWingPaths.Intersect(liveSurfaces).Any() ||
            wingPivots.Intersect(nonComposingSurfaces).Any())
            throw new InvalidOperationException("Independent tracks overlap or animate an incompatible live flight surface.");

        var model = Object.Instantiate(RequireAsset<GameObject>(ModelPath));
        try
        {
            var nodes = model.GetComponentsInChildren<Transform>(true);
            var wheels = WheelNames.Select(name => FindNode(nodes, name)).ToArray();
            gear.SampleAnimation(model, 0);
            var retracted = wheels.Select(wheel => wheel.position.y).ToArray();
            gear.SampleAnimation(model, gear.length);
            for (var index = 0; index < wheels.Length; index++)
            {
                if (wheels[index].position.y >= retracted[index] - 0.01f)
                    throw new InvalidOperationException($"{wheels[index].name} did not extend in the gear track.");
            }
            Debug.Log("[Wyvern motion] All three wheels descend from the gear track's first frame to its last frame.");

            VerifyWingSideTrack(model, nodes, wingsLeft, "left",
                new[] { "PortLeadingEdgeTop_36", "PortLeadingEdgeBtm_37" },
                new[] { "PortWingtip_41", "PortCanardTip_54", "PortElevon_52", "PortPressureReliefDoor_77" });
            VerifyWingSideTrack(model, nodes, wingsRight, "right",
                new[] { "StarLeadingEdgeTop_64", "StarLeadingEdgeBtm_65" },
                new[] { "StarWingtip_74", "StarCanardTip_57", "StarElevon_49", "StarPressureReliefDoor_79" });
            VerifyNozzleTrack(model, nodes, nozzles);
            VerifyHookTrack(model, nodes, hook);
            VerifyWeaponTracks(model, nodes, bayDoors, sidePylons, flareDoors, gunHatch, railgun);
        }
        finally
        {
            Object.DestroyImmediate(model);
        }
    }

    private static void VerifyWeaponTracks(GameObject model, Transform[] nodes, AnimationClip bayDoors,
        AnimationClip sidePylons, AnimationClip flareDoors, AnimationClip gunHatch, AnimationClip railgun)
    {
        var barDoor = FindNode(nodes, "BarDoor1_250");
        bayDoors.SampleAnimation(model, 0f);
        var closedBay = barDoor.localRotation;
        bayDoors.SampleAnimation(model, bayDoors.length);
        var bayTravel = Quaternion.Angle(closedBay, barDoor.localRotation);
        if (bayTravel < 30f)
            throw new InvalidOperationException($"Ventral bay doors did not open cleanly ({bayTravel:F1} deg).");

        var sidePylon = FindNode(nodes, "PortOuterPylon_262");
        sidePylons.SampleAnimation(model, 0f);
        var stowedPylon = sidePylon.localPosition;
        sidePylons.SampleAnimation(model, sidePylons.length);
        var pylonTravel = Vector3.Distance(stowedPylon, sidePylon.localPosition);
        if (pylonTravel < 0.001f)
            throw new InvalidOperationException($"Retractable under-intake pylon did not extend ({pylonTravel:F4}).");

        var portCm = FindNode(nodes, "PortCMDoor_273");
        var starCm = FindNode(nodes, "StarCMDoor_271");
        flareDoors.SampleAnimation(model, 0f);
        var closedPortCm = portCm.localRotation;
        var closedStarCm = starCm.localRotation;
        flareDoors.SampleAnimation(model, flareDoors.length);
        var flareTravel = Mathf.Min(
            Quaternion.Angle(closedPortCm, portCm.localRotation),
            Quaternion.Angle(closedStarCm, starCm.localRotation));
        if (flareTravel < 80f)
            throw new InvalidOperationException($"Countermeasure doors did not open cleanly ({flareTravel:F1} deg).");

        var hatch = FindNode(nodes, "GunHatch_85");
        gunHatch.SampleAnimation(model, 0f);
        var closedHatch = hatch.localRotation;
        gunHatch.SampleAnimation(model, gunHatch.length);
        var hatchTravel = Quaternion.Angle(closedHatch, hatch.localRotation);
        if (hatchTravel < 60f)
            throw new InvalidOperationException($"Gun hatch did not open cleanly ({hatchTravel:F1} deg).");

        var podDoor = FindNode(nodes, "RailgunPodDoor1_1");
        var barrel = FindNode(nodes, "RailgunBarrel1_5");
        railgun.SampleAnimation(model, 0f);
        var closedPod = podDoor.localRotation;
        var stowedBarrel = barrel.localPosition;
        railgun.SampleAnimation(model, railgun.length);
        var podTravel = Quaternion.Angle(closedPod, podDoor.localRotation);
        var barrelTravel = Vector3.Distance(stowedBarrel, barrel.localPosition);
        if (podTravel < 80f || barrelTravel < 0.01f)
            throw new InvalidOperationException($"Railgun did not deploy cleanly (door {podTravel:F1} deg, barrel {barrelTravel:F4}).");

        Debug.Log($"[Wyvern motion] Verified weapon tracks: bay {bayTravel:F1} deg, flare {flareTravel:F1} deg, hatch {hatchTravel:F1} deg, railgun door {podTravel:F1} deg.");
    }

    private static void VerifyHookTrack(GameObject model, Transform[] nodes, AnimationClip hook)
    {
        var door = FindNode(nodes, "LandingHookDoor_83");
        var arm = FindNode(nodes, "landingHook_81");
        hook.SampleAnimation(model, 0f);
        var stowedDoor = door.localRotation;
        var stowedArm = arm.localPosition;
        hook.SampleAnimation(model, hook.length);
        var doorTravel = Quaternion.Angle(stowedDoor, door.localRotation);
        var armTravel = Vector3.Distance(stowedArm, arm.localPosition);
        if (doorTravel < 40f || armTravel < 0.005f)
            throw new InvalidOperationException($"Arresting hook did not deploy cleanly (door {doorTravel:F1} deg, arm {armTravel:F4}).");
        Debug.Log($"[Wyvern motion] Verified arresting hook deployment (door {doorTravel:F1} deg, arm extension {armTravel * ModelScale:F2}m).");
    }

    private static void VerifyNozzleTrack(GameObject model, Transform[] nodes, AnimationClip nozzles)
    {
        var portFlap = FindNode(nodes, "PortOutsideNozzleFlap1_124");
        var starFlap = FindNode(nodes, "StarOutsideNozzleFlap1_170");
        nozzles.SampleAnimation(model, 0f);
        var openPort = portFlap.localRotation;
        var openStar = starFlap.localRotation;
        nozzles.SampleAnimation(model, nozzles.length);
        var portTravel = Quaternion.Angle(openPort, portFlap.localRotation);
        var starTravel = Quaternion.Angle(openStar, starFlap.localRotation);
        if (portTravel < 10f || starTravel < 10f)
            throw new InvalidOperationException($"Nozzle flaps did not travel cleanly ({portTravel:F1}/{starTravel:F1} deg).");
        Debug.Log($"[Wyvern motion] Verified engine nozzle travel ({portTravel:F1} deg).");
    }

    private static void VerifyWingSideTrack(GameObject model, Transform[] nodes, AnimationClip wingSide, string side,
        string[] doorNames, string[] foldPartNames)
    {
        var bayDoors = doorNames.Select(name => FindNode(nodes, name)).ToArray();
        var foldParts = foldPartNames.Select(name => FindNode(nodes, name)).ToArray();

        wingSide.SampleAnimation(model, 0f);
        var doorsFolded = bayDoors.Select(node => node.localRotation).ToArray();
        var partsFolded = foldParts.Select(node => node.localRotation).ToArray();

        wingSide.SampleAnimation(model, 25f / SourceFramesPerSecond);
        for (var index = 0; index < bayDoors.Length; index++)
        {
            var openAngle = Quaternion.Angle(doorsFolded[index], bayDoors[index].localRotation);
            if (openAngle < 12f)
                throw new InvalidOperationException($"{bayDoors[index].name} did not open during {side} wing fold ({openAngle:F1} deg).");
        }

        wingSide.SampleAnimation(model, wingSide.length);
        for (var index = 0; index < bayDoors.Length; index++)
        {
            var closedAngle = Quaternion.Angle(doorsFolded[index], bayDoors[index].localRotation);
            if (closedAngle > 0.5f)
                throw new InvalidOperationException($"{bayDoors[index].name} did not close at {side} spread endpoint ({closedAngle:F1} deg).");
        }
        for (var index = 0; index < foldParts.Length; index++)
        {
            var travel = Quaternion.Angle(partsFolded[index], foldParts[index].localRotation);
            if (travel < 15f)
                throw new InvalidOperationException($"{foldParts[index].name} did not travel across the {side} wing track ({travel:F1} deg).");
        }
        Debug.Log($"[Wyvern motion] Verified {side} wing track ({wingSide.name}): leading-edge doors open mid-fold and close at both endpoints, plus wingtip, canard, V-tail, and intake door travel.");
    }

    private static void RequirePivots(AnimationClip clip, params string[] expected)
    {
        var pivots = AnimationUtility.GetCurveBindings(clip).Select(binding => LeafName(binding.path)).ToArray();
        var missing = expected.Except(pivots).ToArray();
        if (missing.Length != 0)
            throw new InvalidOperationException($"{clip.name} missing pivots: {string.Join(", ", missing)}");
    }

    private static string LeafName(string path) => path.Substring(path.LastIndexOf('/') + 1);

    private static void ValidateSurfaceBindings(GameObject root, Transform[] visualNodes)
    {
        var stock = root.GetComponentsInChildren<ControlSurface>(true).Select(surface =>
            (GameObject)new SerializedObject(surface).FindProperty("visibleMesh").objectReferenceValue).ToArray();
        foreach (var binding in Bindings.Surfaces)
        {
            if (stock.Count(hinge => hinge != null && hinge.name == binding.FlightHinge) != 1)
                throw new InvalidOperationException($"Missing or duplicate stock hinge {binding.FlightHinge}.");
            FindNode(visualNodes, binding.ModelPivot);
        }
        Debug.Log($"[Wyvern motion] Validated {Bindings.Surfaces.Length} stock control hinge connections.");
    }
}
