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
            node => node.Contains("Gear") || node.Contains("SuspensionArm") || node.Contains("Wheel ring"));
        var canopy = SliceTrack(showcase, Bindings.CanopyClip, 140, 160, node => node.StartsWith("Canopy", StringComparison.Ordinal));
        var wingsLeft = SliceTrack(showcase, Bindings.WingClipLeft, 0, 50,
            node => (node.StartsWith("Port", StringComparison.Ordinal) && IsWingNode(node)) ||
                node.StartsWith("XR | Port ", StringComparison.Ordinal));
        var wingsRight = SliceTrack(showcase, Bindings.WingClipRight, 0, 50,
            node => (node.StartsWith("Star", StringComparison.Ordinal) && IsWingNode(node)) ||
                node.StartsWith("XR | Star ", StringComparison.Ordinal));
        var nozzles = SliceTrack(showcase, Bindings.NozzleClip, 0, 80,
            node => node.Contains("Nozzle"));
        var hook = SliceTrack(showcase, Bindings.HookClip, 95, 120,
            node => node.IndexOf("Hook", StringComparison.OrdinalIgnoreCase) >= 0);
        var bayDoorsLeft = SliceTrack(showcase, Bindings.BayDoorsClipLeft, 80, 100,
            node => node == "BarDoor3_254" || node == "BarDoor4_252");
        var bayDoorsRight = SliceTrack(showcase, Bindings.BayDoorsClipRight, 80, 100,
            node => node == "BarDoor1_250" || node == "BarDoor2_248");
        var sidePylonsLeft = SliceTrack(showcase, Bindings.SidePylonsClipLeft, 90, 100,
            node => node == "PortOuterPylon_262");
        var sidePylonsRight = SliceTrack(showcase, Bindings.SidePylonsClipRight, 90, 100,
            node => node == "StarOuterPylon_259");
        var flareDoors = SliceTrack(showcase, Bindings.FlareDoorsClip, 90, 100,
            node => node.Contains("CMDoor"));
        var gunHatch = SliceTrack(showcase, Bindings.GunHatchClip, 165, 170,
            node => node.StartsWith("GunHatch", StringComparison.Ordinal));
        var railgun = SliceTrack(showcase, Bindings.RailgunClip, 120, 155,
            node => node.StartsWith("Railgun", StringComparison.Ordinal));
        VerifyMotion(gear, canopy, wingsLeft, wingsRight, nozzles, hook,
            bayDoorsLeft, bayDoorsRight, sidePylonsLeft, sidePylonsRight, flareDoors, gunHatch, railgun);
        return new[]
        {
            gear, canopy, wingsLeft, wingsRight, nozzles, hook,
            bayDoorsLeft, bayDoorsRight, sidePylonsLeft, sidePylonsRight, gunHatch, railgun, flareDoors,
        };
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
        var morphCount = curves.Count(curve => curve.propertyName.StartsWith("blendShape.", StringComparison.Ordinal));
        Debug.Log($"[Wyvern motion] {name}: {curves.Length} bindings ({morphCount} blendShape), {curves.Select(curve => curve.path).Distinct().Count()} pivots, {clip.length:F3}s.");
        return StoreAsset(clip, $"{Generated}/{name}.anim");
    }

    private static void VerifyMotion(AnimationClip gear, AnimationClip canopy, AnimationClip wingsLeft,
        AnimationClip wingsRight, AnimationClip nozzles, AnimationClip hook,
        AnimationClip bayDoorsLeft, AnimationClip bayDoorsRight, AnimationClip sidePylonsLeft, AnimationClip sidePylonsRight,
        AnimationClip flareDoors, AnimationClip gunHatch, AnimationClip railgun)
    {
        RequirePivots(gear, "NoseGearMain_214", "PortGearMain_232", "StarGearMain_222", "NoseGearDoor3_192",
            "PortNoseGearDoor_193", "RearGearPortDoorMain_200", "RearGearStarDoorMain_197", "NoseGearHydraulics1_212",
            "PortGearHydraulics1_233", "StarGearHydraulics1_223",
            "NoseGearWheel_mat_Wyvern_ext2_0", "XR | Wheel ring L", "XR | Wheel ring R",
            "NoseGearDoor3_mat_Wyvern_ext2_0", "RearGearPortDoorMain_mat_Wyvern_ext2_0", "RearGearStarDoorMain_mat_Wyvern_ext2_0");
        RequirePivots(canopy, "Canopy_18", "CanopyCylinder_14", "CanopyHydraulic_19");
        RequirePivots(wingsLeft, "PortWingtip_41", "PortWingletTopBase_45", "PortLeadingEdgeTop_36",
            "PortLeadingEdgeBtm_37", "PortCanardTip_54", "PortElevon_52", "PortPressureReliefDoor_77",
            "XR | Port Wingtip", "XR | Port LeadingEdgeTop", "XR | Port FlapMain");
        RequirePivots(wingsRight, "StarWingtip_74", "StarWingletTopBase_70", "StarLeadingEdgeTop_64",
            "StarLeadingEdgeBtm_65", "StarCanardTip_57", "StarElevon_49", "StarPressureReliefDoor_79",
            "XR | Star Wingtip", "XR | Star LeadingEdgeTop", "XR | Star FlapMain");
        RequirePivots(nozzles, "PortNozzleRing_136", "StarNozzleRing_188",
            "PortOutsideNozzleFlap1_124", "StarOutsideNozzleFlap1_170",
            "PortInsideNozzleBlade1_92", "StarInsideNozzleBlade1_172");
        RequirePivots(hook, "LandingHookDoor_83", "landingHook_81");
        RequirePivots(bayDoorsLeft, "BarDoor3_254", "BarDoor4_252");
        RequirePivots(bayDoorsRight, "BarDoor1_250", "BarDoor2_248");
        RequirePivots(sidePylonsLeft, "PortOuterPylon_262");
        RequirePivots(sidePylonsRight, "StarOuterPylon_259");
        RequirePivots(flareDoors, "PortCMDoor_273", "StarCMDoor_271");
        RequirePivots(gunHatch, "GunHatch_85");
        RequirePivots(railgun, "RailgunPodDoor1_1", "RailgunPodDoor2_0", "RailgunArm1_10", "Railgun_9",
            "RailgunArm2_4", "RailgunPowerCable_3", "RailgunPowerCableEnd_2", "RailgunROT_7",
            "Railgunsight_8", "RailgunBarrel1_5", "RailgunBarrel2_6");

        var allTracks = new[]
        {
            gear, canopy, wingsLeft, wingsRight, nozzles, hook,
            bayDoorsLeft, bayDoorsRight, sidePylonsLeft, sidePylonsRight, flareDoors, gunHatch, railgun,
        };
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
            VerifyWeaponTracks(model, nodes, bayDoorsLeft, bayDoorsRight, sidePylonsLeft, sidePylonsRight,
                flareDoors, gunHatch, railgun);
        }
        finally
        {
            Object.DestroyImmediate(model);
        }
    }

    private static float VerifySideDoorIsolation(GameObject model, AnimationClip clip, string side,
        Transform[] activeDoors, Transform[] oppositeDoors)
    {
        clip.SampleAnimation(model, 0f);
        var activeClosed = activeDoors.Select(door => door.localRotation).ToArray();
        var oppositeClosed = oppositeDoors.Select(door => door.localRotation).ToArray();
        clip.SampleAnimation(model, clip.length);
        var minTravel = float.MaxValue;
        for (var i = 0; i < activeDoors.Length; i++)
        {
            var angle = Quaternion.Angle(activeClosed[i], activeDoors[i].localRotation);
            if (angle < 30f)
                throw new InvalidOperationException($"{side} side bay door {activeDoors[i].name} did not open cleanly ({angle:F1} deg).");
            minTravel = Mathf.Min(minTravel, angle);
        }
        for (var i = 0; i < oppositeDoors.Length; i++)
        {
            var leak = Quaternion.Angle(oppositeClosed[i], oppositeDoors[i].localRotation);
            if (leak >= 0.1f)
                throw new InvalidOperationException($"{side} bay clip moved opposite door {oppositeDoors[i].name} ({leak:F2} deg).");
        }
        clip.SampleAnimation(model, 0f);
        return minTravel;
    }

    private static float VerifySidePylonIsolation(GameObject model, AnimationClip clip, string side,
        Transform activePylon, Transform oppositePylon)
    {
        clip.SampleAnimation(model, 0f);
        var activeStowed = activePylon.localPosition;
        var oppositeStowed = oppositePylon.localPosition;
        clip.SampleAnimation(model, clip.length);
        var travel = Vector3.Distance(activeStowed, activePylon.localPosition);
        if (travel < 0.001f)
            throw new InvalidOperationException($"{side} under-intake pylon {activePylon.name} did not extend ({travel:F4}).");
        var leak = Vector3.Distance(oppositeStowed, oppositePylon.localPosition);
        if (leak >= 1e-5f)
            throw new InvalidOperationException($"{side} pylon clip moved opposite pylon {oppositePylon.name} ({leak:F6}).");
        clip.SampleAnimation(model, 0f);
        return travel;
    }

    private static void VerifyWeaponTracks(GameObject model, Transform[] nodes, AnimationClip bayDoorsLeft,
        AnimationClip bayDoorsRight, AnimationClip sidePylonsLeft, AnimationClip sidePylonsRight,
        AnimationClip flareDoors, AnimationClip gunHatch, AnimationClip railgun)
    {
        var portDoor3 = FindNode(nodes, "BarDoor3_254");
        var portDoor4 = FindNode(nodes, "BarDoor4_252");
        var starDoor1 = FindNode(nodes, "BarDoor1_250");
        var starDoor2 = FindNode(nodes, "BarDoor2_248");
        var portPylon = FindNode(nodes, "PortOuterPylon_262");
        var starPylon = FindNode(nodes, "StarOuterPylon_259");

        bayDoorsLeft.SampleAnimation(model, 0f);
        bayDoorsRight.SampleAnimation(model, 0f);
        sidePylonsLeft.SampleAnimation(model, 0f);
        sidePylonsRight.SampleAnimation(model, 0f);

        foreach (var portNode in new[] { portDoor3, portDoor4, portPylon })
        {
            var centerX = BoundsOf(portNode.GetComponentsInChildren<Renderer>(true)).center.x;
            if (centerX >= 0f)
                throw new InvalidOperationException($"Expected port node {portNode.name} on -X side, found center.x={centerX:F3}.");
        }
        foreach (var starNode in new[] { starDoor1, starDoor2, starPylon })
        {
            var centerX = BoundsOf(starNode.GetComponentsInChildren<Renderer>(true)).center.x;
            if (centerX <= 0f)
                throw new InvalidOperationException($"Expected starboard node {starNode.name} on +X side, found center.x={centerX:F3}.");
        }

        var leftBayTravel = VerifySideDoorIsolation(model, bayDoorsLeft, "left",
            new[] { portDoor3, portDoor4 }, new[] { starDoor1, starDoor2 });
        var rightBayTravel = VerifySideDoorIsolation(model, bayDoorsRight, "right",
            new[] { starDoor1, starDoor2 }, new[] { portDoor3, portDoor4 });
        var leftPylonTravel = VerifySidePylonIsolation(model, sidePylonsLeft, "left", portPylon, starPylon);
        var rightPylonTravel = VerifySidePylonIsolation(model, sidePylonsRight, "right", starPylon, portPylon);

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

        Debug.Log($"[Wyvern motion] Verified weapon tracks: bay L/R {leftBayTravel:F1}/{rightBayTravel:F1} deg, pylon L/R {leftPylonTravel:F4}/{rightPylonTravel:F4}, flare {flareTravel:F1} deg, hatch {hatchTravel:F1} deg, railgun door {podTravel:F1} deg.");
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
            if (!string.IsNullOrEmpty(binding.FlightHinge) &&
                stock.Count(hinge => hinge != null && hinge.name == binding.FlightHinge) != 1)
                throw new InvalidOperationException($"Missing or duplicate stock hinge {binding.FlightHinge}.");
            FindNode(visualNodes, binding.ModelPivot);
        }
        Debug.Log($"[Wyvern motion] Validated {Bindings.Surfaces.Length} stock control hinge connections.");
    }
}
