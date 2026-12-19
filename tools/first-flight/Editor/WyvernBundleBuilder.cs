using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Blueprinter;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

public static partial class WyvernFirstFlight
{
    private const string BundleCache = "BlueprinterCache/WyvernFirstFlight";
    private const string ManifestAsset = "Assets/Blueprinter/Generated/patch_manifest.json";

    private static void BuildBundle(string output)
    {
        var roots = BlueprinterAssets.GetModAssetPaths(Mod).Where(path => path != ModelPath)
            .Where(path => !path.StartsWith(VisualAssets + "/", StringComparison.Ordinal))
            .Where(path => !path.StartsWith(PrivateCockpitAssets + "/", StringComparison.Ordinal))
            .Where(path => !Path.GetFileName(path).StartsWith("Collider_", StringComparison.Ordinal)).ToArray();
        if (!PrefabHashWriter.Write(roots))
            throw new InvalidOperationException("Blueprinter failed to update the network prefab identity.");

        // The pinned Blueprinter package owns the patch manifest format. Reuse its builder while
        // limiting the companion _donotship bundle to the assets used by this aircraft.
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var includedPaths = typeof(ModBuilder).GetMethod("GetIncludedAssetPaths", flags);
        var buildManifest = typeof(ModBuilder).GetMethod("BuildPatchManifest", flags);
        if (includedPaths == null || buildManifest == null)
            throw new InvalidOperationException("The pinned Blueprinter manifest builder is unavailable.");
        var included = (HashSet<string>)includedPaths.Invoke(null, new object[] { roots });
        var manifest = included == null ? null : (PatchManifest)buildManifest.Invoke(null, new object[] { Title, Version, roots, included });
        if (manifest == null)
            throw new InvalidOperationException("Blueprinter rejected the reference or operation manifest.");
        ValidateUniquePatchLocations(manifest);

        File.WriteAllText(ManifestAsset, JsonUtility.ToJson(manifest, true));
        AssetDatabase.ImportAsset(ManifestAsset, ImportAssetOptions.ForceUpdate);
        var dependencies = AssetDatabase.GetDependencies(roots, true);
        if (dependencies.Contains(ModelPath))
            throw new InvalidOperationException("A generated asset still depends on the uncompressed source GLB.");
        var placeholders = dependencies.Where(BlueprinterAssets.IsGameAssetPath)
            .Where(path => !BlueprinterAssets.IsCodeOrAssemblyFile(path)).OrderBy(path => path, StringComparer.Ordinal).ToArray();
        if (placeholders.Length == 0)
            throw new InvalidOperationException("The aircraft has no stock reference dependencies.");
        var builds = new[]
        {
            new AssetBundleBuild { assetBundleName = Mod, assetNames = roots.Concat(new[] { ManifestAsset }).ToArray() },
            new AssetBundleBuild { assetBundleName = "_donotship", assetNames = placeholders },
        };

        const BuildTarget target = BuildTarget.StandaloneWindows64;
        var automatic = UnityEditor.PlayerSettings.GetUseDefaultGraphicsAPIs(target);
        var graphics = UnityEditor.PlayerSettings.GetGraphicsAPIs(target);
        Directory.CreateDirectory(BundleCache);
        Debug.Log($"[Wyvern build] Packaging {roots.Length} root assets with {placeholders.Length} external game dependencies.");
        try
        {
            UnityEditor.PlayerSettings.SetUseDefaultGraphicsAPIs(target, false);
            UnityEditor.PlayerSettings.SetGraphicsAPIs(target, new[] { GraphicsDeviceType.Direct3D11 });
            if (BuildPipeline.BuildAssetBundles(BundleCache, builds, BuildAssetBundleOptions.ChunkBasedCompression, target) == null)
                throw new InvalidOperationException("Unity did not build the Windows asset bundle.");
        }
        finally
        {
            UnityEditor.PlayerSettings.SetGraphicsAPIs(target, graphics);
            UnityEditor.PlayerSettings.SetUseDefaultGraphicsAPIs(target, automatic);
        }

        File.Copy(Path.Combine(BundleCache, Mod), output, overwrite: true);
    }

    private static void ValidateUniquePatchLocations(PatchManifest manifest)
    {
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        var duplicates = new List<string>();
        foreach (var patch in manifest.Patches)
        {
            if (patch?.PatchLocations == null)
                continue;
            foreach (var loc in patch.PatchLocations)
            {
                if (loc == null)
                    continue;
                var locator = loc.asset != null ? loc.asset.locator ?? string.Empty : string.Empty;
                var key = $"{locator}|{loc.hierarchyPath ?? string.Empty}|{loc.componentType ?? string.Empty}|{loc.componentIndex}|{loc.memberPath ?? string.Empty}";
                if (seen.TryGetValue(key, out var count))
                {
                    seen[key] = count + 1;
                    if (count == 1)
                        duplicates.Add(key);
                }
                else
                {
                    seen[key] = 1;
                }
            }
        }
        if (duplicates.Count > 0)
            throw new InvalidOperationException($"Duplicate Blueprinter PatchLocation keys detected: {string.Join("; ", duplicates)}");
    }
}
