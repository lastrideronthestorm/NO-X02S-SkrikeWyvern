using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Wyvern;
using Object = UnityEngine.Object;

public static partial class WyvernFirstFlight
{
    private const float SourceFramesPerSecond = 24;

    private static AnimationClip[] BuildMotionClips()
    {
        var showcase = Showcase();
        var gear = SliceTrack(showcase, Bindings.GearClip, 40, 80,
            node => node.Contains("Gear") || node.Contains("SuspensionArm"));
        var canopy = SliceTrack(showcase, Bindings.CanopyClip, 140, 160, node => node.StartsWith("Canopy", StringComparison.Ordinal));
        var wings = SliceTrack(showcase, Bindings.WingClip, 0, 50,
            node => node.Contains("Wingtip") || node.Contains("Winglet") || node.Contains("LeadingEdge") ||
                node.Contains("CanardTip") || node.Contains("Elevon") || node.Contains("PressureReliefDoor"));
        var nozzles = SliceTrack(showcase, Bindings.NozzleClip, 0, 80,
            node => node.Contains("Nozzle"));
        var hook = SliceTrack(showcase, Bindings.HookClip, 95, 120,
            node => node.IndexOf("Hook", StringComparison.OrdinalIgnoreCase) >= 0);
        VerifyMotion(gear, canopy, wings, nozzles, hook);
        return new[] { gear, canopy, wings, nozzles, hook };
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

    private static void VerifyMotion(AnimationClip gear, AnimationClip canopy, AnimationClip wings,
        AnimationClip nozzles, AnimationClip hook)
    {
        RequirePivots(gear, "NoseGearMain_214", "PortGearMain_232", "StarGearMain_222", "NoseGearDoor3_192",
            "PortNoseGearDoor_193", "RearGearPortDoorMain_200", "RearGearStarDoorMain_197", "NoseGearHydraulics1_212",
            "PortGearHydraulics1_233", "StarGearHydraulics1_223");
        RequirePivots(canopy, "Canopy_18", "CanopyCylinder_14", "CanopyHydraulic_19");
        RequirePivots(wings, "PortWingtip_41", "StarWingtip_74", "PortWingletTopBase_45", "StarWingletTopBase_70",
            "PortLeadingEdgeTop_36", "PortLeadingEdgeBtm_37", "StarLeadingEdgeTop_64", "StarLeadingEdgeBtm_65",
            "PortCanardTip_54", "StarCanardTip_57", "PortElevon_52", "StarElevon_49",
            "PortPressureReliefDoor_77", "StarPressureReliefDoor_79");
        RequirePivots(nozzles, "PortNozzleRing_136", "StarNozzleRing_188",
            "PortOutsideNozzleFlap1_124", "StarOutsideNozzleFlap1_170",
            "PortInsideNozzleBlade1_92", "StarInsideNozzleBlade1_172");
        RequirePivots(hook, "LandingHookDoor_83", "landingHook_81");

        var allPaths = new[] { gear, canopy, wings, nozzles, hook }.SelectMany(track => AnimationUtility.GetCurveBindings(track)
            .Select(binding => binding.path).Distinct()).ToArray();
        var liveSurfaces = Bindings.Surfaces.Select(surface => surface.ModelPivot).ToArray();
        var nonComposingSurfaces = Bindings.Surfaces.Where(surface => !surface.ComposesWithWings)
            .Select(surface => surface.ModelPivot).ToArray();
        var nonWingPaths = new[] { gear, canopy, nozzles, hook }.SelectMany(track => AnimationUtility.GetCurveBindings(track)
            .Select(binding => LeafName(binding.path)).Distinct()).ToArray();
        var wingPivots = AnimationUtility.GetCurveBindings(wings).Select(binding => LeafName(binding.path)).Distinct().ToArray();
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

            VerifyWingTrack(model, nodes, wings);
            VerifyNozzleTrack(model, nodes, nozzles);
            VerifyHookTrack(model, nodes, hook);
        }
        finally
        {
            Object.DestroyImmediate(model);
        }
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

    private static void VerifyWingTrack(GameObject model, Transform[] nodes, AnimationClip wings)
    {
        var bayDoors = new[] { "PortLeadingEdgeTop_36", "PortLeadingEdgeBtm_37", "StarLeadingEdgeTop_64", "StarLeadingEdgeBtm_65" }
            .Select(name => FindNode(nodes, name)).ToArray();
        var foldParts = new[] { "PortWingtip_41", "StarWingtip_74", "PortCanardTip_54", "StarCanardTip_57",
            "PortElevon_52", "StarElevon_49", "PortPressureReliefDoor_77", "StarPressureReliefDoor_79" }
            .Select(name => FindNode(nodes, name)).ToArray();

        wings.SampleAnimation(model, 0f);
        var doorsFolded = bayDoors.Select(node => node.localRotation).ToArray();
        var partsFolded = foldParts.Select(node => node.localRotation).ToArray();

        wings.SampleAnimation(model, 25f / SourceFramesPerSecond);
        for (var index = 0; index < bayDoors.Length; index++)
        {
            var openAngle = Quaternion.Angle(doorsFolded[index], bayDoors[index].localRotation);
            if (openAngle < 12f)
                throw new InvalidOperationException($"{bayDoors[index].name} did not open during wing fold ({openAngle:F1} deg).");
        }

        wings.SampleAnimation(model, wings.length);
        for (var index = 0; index < bayDoors.Length; index++)
        {
            var closedAngle = Quaternion.Angle(doorsFolded[index], bayDoors[index].localRotation);
            if (closedAngle > 0.5f)
                throw new InvalidOperationException($"{bayDoors[index].name} did not close at spread endpoint ({closedAngle:F1} deg).");
        }
        for (var index = 0; index < foldParts.Length; index++)
        {
            var travel = Quaternion.Angle(partsFolded[index], foldParts[index].localRotation);
            if (travel < 15f)
                throw new InvalidOperationException($"{foldParts[index].name} did not travel across the wing track ({travel:F1} deg).");
        }
        Debug.Log("[Wyvern motion] Verified leading-edge bay doors open mid-fold and close at both endpoints, plus wingtip, canard, V-tail, and intake door travel.");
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
