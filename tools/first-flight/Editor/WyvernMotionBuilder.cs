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
            node => node.Contains("Wingtip") || node.Contains("Winglet"));
        VerifyMotion(gear, canopy, wings);
        return new[] { gear, canopy, wings };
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

    private static void VerifyMotion(AnimationClip gear, AnimationClip canopy, AnimationClip wings)
    {
        RequirePivots(gear, "NoseGearMain_214", "PortGearMain_232", "StarGearMain_222", "NoseGearDoor3_192",
            "PortNoseGearDoor_193", "RearGearPortDoorMain_200", "RearGearStarDoorMain_197", "NoseGearHydraulics1_212",
            "PortGearHydraulics1_233", "StarGearHydraulics1_223");
        RequirePivots(canopy, "Canopy_18", "CanopyCylinder_14", "CanopyHydraulic_19");
        RequirePivots(wings, "PortWingtip_41", "StarWingtip_74", "PortWingletTopBase_45", "StarWingletTopBase_70");

        var allPaths = new[] { gear, canopy, wings }.SelectMany(track => AnimationUtility.GetCurveBindings(track)
            .Select(binding => binding.path).Distinct()).ToArray();
        if (allPaths.Distinct().Count() != allPaths.Length ||
            allPaths.Select(LeafName).Intersect(Bindings.Surfaces.Select(surface => surface.ModelPivot)).Any())
            throw new InvalidOperationException("Independent tracks overlap or animate a live flight surface.");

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
        }
        finally
        {
            Object.DestroyImmediate(model);
        }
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
