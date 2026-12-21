using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Blueprinter;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

public static partial class WyvernFirstFlight
{
    private const string Mod = "x02s-strike-wyvern";
    private const string Title = "X-02S Strike Wyvern";
    private const string GameVersion = "0.34.6";
    private const string Version = "0.1.0";
    private const string ModPath = "Assets/Blueprinter/Mods/" + Mod;
    private const string ModelPath = ModPath + "/Model/X-02S_Strike_Wyvern.glb";
    private const string Stock = "Assets/Blueprinter/_donotship/";
    private const string StockPrefab = Stock + "GameObject/Multirole1_PLACEHOLDER.prefab";
    private const string StockDefinition = Stock + "MonoBehaviour/Multirole1_PLACEHOLDER.asset";
    private const float ModelScale = 100f;

    private static readonly string[] WheelNames =
        { "NoseGearWheel_206", "PortGearWheel_226", "StarGearWheel_216" };

    public static void Inspect()
    {
        var prefab = RequireAsset<GameObject>(StockPrefab);
        var model = RequireAsset<GameObject>(ModelPath);
        var clip = Showcase();
        var visual = Object.Instantiate(model);
        var reference = Object.Instantiate(prefab);
        try
        {
            visual.transform.localScale *= ModelScale;
            var nodes = visual.GetComponentsInChildren<Transform>(true);
            var renderers = visual.GetComponentsInChildren<Renderer>(true);
            var triangleCount = visual.GetComponentsInChildren<MeshFilter>(true)
                .Where(filter => filter.sharedMesh != null)
                .Sum(filter => Enumerable.Range(0, filter.sharedMesh.subMeshCount)
                    .Sum(submesh => (long)filter.sharedMesh.GetIndexCount(submesh) / 3))
                + visual.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .Where(skin => skin.sharedMesh != null)
                .Sum(skin => Enumerable.Range(0, skin.sharedMesh.subMeshCount)
                    .Sum(submesh => (long)skin.sharedMesh.GetIndexCount(submesh) / 3));
            Debug.Log($"[Wyvern inspect] {renderers.Length} renderers, {triangleCount} triangles, " +
                $"{clip.length:F3}s, {AnimationUtility.GetCurveBindings(clip).Length} curves.");
            foreach (var time in new[] { 0f, 40f / 24f, 80f / 24f, 50f / 24f, 140f / 24f, 160f / 24f })
            {
                clip.SampleAnimation(visual, time);
                var bounds = BoundsOf(renderers);
                Debug.Log($"[Wyvern inspect] {time:F3}s bounds min={bounds.min:F3} max={bounds.max:F3}");
                foreach (var name in WheelNames.Concat(new[] { "CanopyGlassExt_17", "pasted__pasted__acesSeat1_21", "PortWingtip_41" }))
                {
                    var node = FindNode(nodes, name);
                    var partBounds = BoundsOf(node.GetComponentsInChildren<Renderer>(true));
                    Debug.Log($"[Wyvern inspect] {name} pos={node.position:F3} rot={node.rotation.eulerAngles:F1} " +
                        $"center={partBounds.center:F3} size={partBounds.size:F3} bottom={partBounds.min.y:F3}");
                }
            }

            foreach (var node in nodes.Where(node => node.name.StartsWith("MainBody", StringComparison.Ordinal) ||
                node.name.StartsWith("NoseGearSteering", StringComparison.Ordinal) || node.name.Contains("pitGlass")))
                Debug.Log($"[Wyvern inspect] visual {node.name} position={node.position:F3} rotation={node.rotation.eulerAngles:F1}");
            foreach (var material in renderers.SelectMany(renderer => renderer.sharedMaterials).Distinct())
            {
                var shader = material.shader;
                var textures = Enumerable.Range(0, shader.GetPropertyCount()).Select(shader.GetPropertyName)
                    .Where(property => material.GetTexturePropertyNames().Contains(property))
                    .Select(property => $"{property}={material.GetTexture(property)?.name}");
                Debug.Log($"[Wyvern inspect] material {material.name} {shader.name} {string.Join(", ", textures)}");
            }

            foreach (var component in reference.GetComponentsInChildren<LandingGear>(true))
            {
                var gear = new SerializedObject(component);
                var wheel = (Transform)gear.FindProperty("wheels").GetArrayElementAtIndex(0).objectReferenceValue;
                var axle = TransformReference(gear, "axle");
                var cast = TransformReference(gear, "castPoint");
                Debug.Log($"[Wyvern inspect] stock {component.name} wheel={wheel.position:F3} axle={axle.position:F3} " +
                    $"cast={cast.position:F3} radius={gear.FindProperty("wheelRadius").floatValue:F3}");
            }
            var stockNodes = reference.GetComponentsInChildren<Transform>(true);
            foreach (var node in nodes.Where(node => node.name.StartsWith("dash.") ||
                node.name.EndsWith("NozzleRing_136") || node.name.EndsWith("NozzleRing_188") ||
                node.name.Contains("StrobeLight") || node.name.Contains("GearLightGlass")))
            {
                var bounds = BoundsOf(node.GetComponentsInChildren<Renderer>(true));
                Debug.Log($"[Wyvern inspect] attachment {node.name} pos={node.position:F3} center={bounds.center:F3} size={bounds.size:F3}");
            }
            foreach (var node in stockNodes.Where(node => System.Text.RegularExpressions.Regex.IsMatch(node.name,
                "jet|exhaust|nozzle|vort|contrail|strobe|light|eject|tacScreen|pilot", System.Text.RegularExpressions.RegexOptions.IgnoreCase)))
                Debug.Log($"[Wyvern inspect] stock attachment {node.name} parent={node.parent?.name} pos={node.position:F3} rotation={node.rotation.eulerAngles:F1} components={string.Join(",", node.GetComponents<Component>().Where(c => c != null).Select(c => c.GetType().Name))}");
            foreach (var name in new[] { "helmetCamPoint", "cockpit_int", "fuselage_F", "fuselage_R", "nose", "wing1_L", "wing1_R" })
            {
                var node = FindNode(stockNodes, name);
                Debug.Log($"[Wyvern inspect] stock {name} position={node.position:F3} rotation={node.rotation.eulerAngles:F1}");
            }
            foreach (var surface in reference.GetComponentsInChildren<ControlSurface>(true))
            {
                var stock = new SerializedObject(surface);
                var hinge = (GameObject)stock.FindProperty("visibleMesh").objectReferenceValue;
                Debug.Log($"[Wyvern inspect] stock surface {surface.name} hinge={hinge.name} " +
                    $"world={hinge.transform.rotation.eulerAngles:F1} local={hinge.transform.localEulerAngles:F1}");
            }

            Debug.Log("[Wyvern inspect] --- STOCK COLLIDERS & UNITPARTS ---");
            foreach (var col in reference.GetComponentsInChildren<Collider>(true))
            {
                var part = col.GetComponentInParent<UnitPart>();
                var hp = part != null ? new SerializedObject(part).FindProperty("hitPoints")?.floatValue ?? -1f : -1f;
                var st = part != null ? new SerializedObject(part).FindProperty("structuralThreshold")?.floatValue ?? -1f : -1f;
                var crit = part != null && (new SerializedObject(part).FindProperty("criticalPart")?.boolValue ?? false);
                var b = col.bounds;
                Debug.Log($"[Wyvern inspect] collider {col.name} ({col.GetType().Name}) part={part?.name} hp={hp:F1} st={st:F1} crit={crit} " +
                    $"min={b.min:F2} max={b.max:F2} center={b.center:F2} size={b.size:F2}");
            }

            visual.transform.localPosition = VisualOffset;
            clip.SampleAnimation(visual, 155f / 24f);
            var railNodes = nodes.Where(n => n.name.IndexOf("Railgun", StringComparison.OrdinalIgnoreCase) >= 0);
            var railRenderers = railNodes.SelectMany(n => n.GetComponentsInChildren<Renderer>(true)).Distinct().ToArray();
            if (railRenderers.Length > 0)
            {
                var rb = BoundsOf(railRenderers);
                Debug.Log($"[Wyvern inspect] deployed Railgun bounds min={rb.min:F3} max={rb.max:F3} center={rb.center:F3} size={rb.size:F3}");
            }
            clip.SampleAnimation(visual, 0f);
            foreach (var pattern in new[] { "MainBody", "Wingtip", "LeadingEdge", "Canard", "Elevon", "Flap", "Aileron", "Intake", "Canopy" })
            {
                var matched = nodes.Where(n => n.name.IndexOf(pattern, StringComparison.OrdinalIgnoreCase) >= 0)
                    .SelectMany(n => n.GetComponentsInChildren<Renderer>(true)).Distinct().ToArray();
                if (matched.Length > 0)
                {
                    var mb = BoundsOf(matched);
                    Debug.Log($"[Wyvern inspect] visual[{pattern}] ({matched.Length}) min={mb.min:F2} max={mb.max:F2} center={mb.center:F2} size={mb.size:F2}");
                }
            }
            var stockBay = reference.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name.IndexOf("weaponBay", StringComparison.OrdinalIgnoreCase) >= 0 || t.name == "hardpoint_F");
            foreach (var wm in reference.GetComponentsInChildren<WeaponManager>(true))
            {
                var so = new SerializedObject(wm);
                var sets = so.FindProperty("hardpointSets");
                for (var i = 0; i < sets.arraySize; i++)
                {
                    var set = sets.GetArrayElementAtIndex(i);
                    var hps = set.FindPropertyRelative("hardpoints");
                    for (var j = 0; j < hps.arraySize; j++)
                    {
                        var tr = (Transform)hps.GetArrayElementAtIndex(j).FindPropertyRelative("transform").objectReferenceValue;
                        if (tr != null)
                            Debug.Log($"[Wyvern inspect] hardpoint {set.FindPropertyRelative("name").stringValue}[{j}]={tr.name} pos={tr.position:F3}");
                    }
                }
            }
        }
        finally
        {
            Object.DestroyImmediate(reference);
            Object.DestroyImmediate(visual);
        }
    }

    private static AnimationClip Showcase()
    {
        return AssetDatabase.LoadAllAssetsAtPath(ModelPath).OfType<AnimationClip>()
            .Single(clip => clip.name == "Take 001");
    }

    private static Bounds BoundsOf(IEnumerable<Renderer> renderers)
    {
        using (var enumerator = renderers.GetEnumerator())
        {
            if (!enumerator.MoveNext())
                throw new InvalidOperationException("Expected at least one mesh renderer.");
            var bounds = enumerator.Current.bounds;
            while (enumerator.MoveNext())
                bounds.Encapsulate(enumerator.Current.bounds);
            return bounds;
        }
    }

    private static Transform FindNode(IEnumerable<Transform> nodes, string name) =>
        nodes.Single(node => node.name == name);

    private static T RequireAsset<T>(string path) where T : Object
    {
        var asset = AssetDatabase.LoadAssetAtPath<T>(path);
        if (asset == null)
        {
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            asset = AssetDatabase.LoadAssetAtPath<T>(path);
        }
        if (asset == null)
        {
            var mainType = AssetDatabase.GetMainAssetTypeAtPath(path);
            throw new InvalidOperationException(
                $"Missing asset {path} (expected {typeof(T).Name}, found {(mainType != null ? mainType.FullName : "null")})");
        }
        return asset;
    }

    private static Transform TransformReference(SerializedObject target, string property) =>
        (Transform)target.FindProperty(property).objectReferenceValue;

    private static string RequiredSetting(string name)
    {
        var value = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidOperationException($"Set {name} before running the builder.");
        return value;
    }
}
