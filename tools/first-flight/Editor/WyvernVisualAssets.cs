using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Blueprinter;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

public static partial class WyvernFirstFlight
{
    private const string VisualAssets = Generated + "/Visual";
    private const string MeshAsset = VisualAssets + "/WyvernMeshes.asset";
    private const int MaxTextureSize = 2048;

    private static void PrepareVisualAssets(GameObject visual)
    {
        BlueprinterAssets.EnsureFolder(VisualAssets);
        var sourceTextures = ReadEmbeddedTextures();
        var textures = new Dictionary<string, Texture2D>(StringComparer.Ordinal);
        var materials = new Dictionary<Material, Material>();
        var canopy = CreateCanopyMaterial();
        var filters = visual.GetComponentsInChildren<MeshFilter>(true);
        var sourceMeshes = filters.Select(filter => filter.sharedMesh).Distinct().ToArray();
        var meshes = new Dictionary<Mesh, Mesh>();

        // Keep the original GLB outside the bundle dependency graph. Meshes retain their local
        // coordinates, and the renderer material copies reference compressed texture imports.
        AssetDatabase.DeleteAsset(MeshAsset);
        for (var index = 0; index < sourceMeshes.Length; index++)
        {
            var source = sourceMeshes[index];
            var mesh = Object.Instantiate(source);
            mesh.name = "WyvernPart_" + index;
            if (index == 0)
                AssetDatabase.CreateAsset(mesh, MeshAsset);
            else
                AssetDatabase.AddObjectToAsset(mesh, MeshAsset);
            meshes.Add(source, mesh);
        }
        foreach (var filter in filters)
            filter.sharedMesh = meshes[filter.sharedMesh];

        foreach (var renderer in visual.GetComponentsInChildren<MeshRenderer>(true))
        {
            var assigned = renderer.sharedMaterials;
            for (var index = 0; index < assigned.Length; index++)
            {
                var original = assigned[index];
                if (!materials.TryGetValue(original, out var material))
                {
                    material = original.name == "mat_Wyvern_Glass" ? canopy
                        : CopyVisualMaterial(original, sourceTextures, textures);
                    materials.Add(original, material);
                }
                assigned[index] = material;
            }
            renderer.sharedMaterials = assigned;
        }
        AssetDatabase.SaveAssets();
        Debug.Log($"[Wyvern visual] Stored {meshes.Count} meshes and {textures.Count} texture imports at up to {MaxTextureSize}px.");
    }

    private static Material CopyVisualMaterial(Material original, Dictionary<string, byte[]> sourceTextures,
        Dictionary<string, Texture2D> textures)
    {
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
            throw new InvalidOperationException("URP Lit is required for the exterior materials.");

        var material = new Material(shader) { name = original.name };
        material.SetColor("_BaseColor", original.GetColor("baseColorFactor"));
        material.SetFloat("_Cull", original.GetFloat("_CullMode"));
        material.SetFloat("_Metallic", original.GetFloat("metallicFactor"));
        material.SetFloat("_Smoothness", 1f - original.GetFloat("roughnessFactor"));

        void CopyMap(string gltf, string urp, TextureImporterType type, bool srgb, string keyword = null)
        {
            if (!original.HasProperty(gltf) || !(original.GetTexture(gltf) is Texture2D source))
                return;
            var key = source.name + ":" + urp;
            if (!textures.TryGetValue(key, out var texture))
            {
                if (!sourceTextures.TryGetValue(source.name, out var png))
                    throw new InvalidOperationException($"Missing source texture {source.name} for {original.name}.");
                var packed = urp == "_MetallicGlossMap";
                texture = ImportTexture(source, packed ? ConvertMetallicRoughness(png) : png, type, srgb, packed);
                textures.Add(key, texture);
            }
            material.SetTexture(urp, texture);
            if (keyword != null)
                material.EnableKeyword(keyword);
        }

        CopyMap("baseColorTexture", "_BaseMap", TextureImporterType.Default, true);
        CopyMap("normalTexture", "_BumpMap", TextureImporterType.NormalMap, false, "_NORMALMAP");
        CopyMap("metallicRoughnessTexture", "_MetallicGlossMap", TextureImporterType.Default, false, "_METALLICSPECGLOSSMAP");
        if (material.GetTexture("_MetallicGlossMap") != null)
            material.SetFloat("_Smoothness", 1f);
        CopyMap("emissiveTexture", "_EmissionMap", TextureImporterType.Default, true, "_EMISSION");
        if (original.HasProperty("emissiveFactor"))
        {
            var emission = original.GetColor("emissiveFactor");
            material.SetColor("_EmissionColor", emission);
            if (emission.maxColorComponent > 0f)
                material.EnableKeyword("_EMISSION");
        }
        material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        return StoreAsset(material, $"{VisualAssets}/{original.name}.mat");
    }

    private static byte[] ConvertMetallicRoughness(byte[] png)
    {
        var map = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
        try
        {
            if (!map.LoadImage(png))
                throw new InvalidDataException("Could not read a glTF metallic-roughness map.");
            var pixels = map.GetPixels32();
            // glTF packs roughness in green and metalness in blue. URP Lit reads
            // metalness from red and smoothness from alpha.
            for (var i = 0; i < pixels.Length; i++)
                pixels[i] = new Color32(pixels[i].b, 0, 0, (byte)(255 - pixels[i].g));
            map.SetPixels32(pixels);
            return map.EncodeToPNG();
        }
        finally { Object.DestroyImmediate(map); }
    }

    private static Texture2D ImportTexture(Texture2D source, byte[] png, TextureImporterType type, bool colorTexture, bool packed)
    {
        var name = BlueprinterAssets.SanitizeFileName(Path.GetFileName(source.name)).Replace(".png", "");
        var path = $"{VisualAssets}/{name}{(packed ? "_URP" : "")}.png";
        if (!File.Exists(path) || !File.ReadAllBytes(path).SequenceEqual(png))
        {
            File.WriteAllBytes(path, png);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        }
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        var alpha = packed ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
        if (importer.textureType != type || importer.maxTextureSize != MaxTextureSize || importer.sRGBTexture != colorTexture ||
            importer.textureCompression != TextureImporterCompression.Compressed || importer.alphaSource != alpha)
        {
            importer.textureType = type;
            importer.maxTextureSize = MaxTextureSize;
            importer.sRGBTexture = colorTexture;
            importer.textureCompression = TextureImporterCompression.Compressed;
            importer.alphaSource = alpha;
            importer.mipmapEnabled = true;
            importer.wrapMode = source.wrapMode;
            importer.filterMode = source.filterMode;
            importer.SaveAndReimport();
        }
        return RequireAsset<Texture2D>(path);
    }

    private static Dictionary<string, byte[]> ReadEmbeddedTextures()
    {
        const uint glbSignature = 0x46546c67;
        const uint jsonChunk = 0x4e4f534a;
        const uint binaryChunk = 0x004e4942;
        using (var reader = new BinaryReader(File.OpenRead(ModelPath)))
        {
            if (reader.ReadUInt32() != glbSignature || reader.ReadUInt32() != 2)
                throw new InvalidDataException("Expected a glTF 2.0 binary model.");
            reader.ReadUInt32(); // Total GLB size.
            var jsonLength = reader.ReadInt32();
            if (reader.ReadUInt32() != jsonChunk)
                throw new InvalidDataException("The GLB has no JSON chunk.");
            var images = JsonUtility.FromJson<GlbImages>(Encoding.UTF8.GetString(reader.ReadBytes(jsonLength)));
            var binaryLength = reader.ReadUInt32();
            if (reader.ReadUInt32() != binaryChunk)
                throw new InvalidDataException("The GLB has no binary chunk.");
            var start = reader.BaseStream.Position;
            var result = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (var image in images.images)
            {
                var view = images.bufferViews[image.bufferView];
                if (image.mimeType != "image/png" || view.buffer != 0 || view.byteOffset < 0 ||
                    view.byteLength <= 0 || (long)view.byteOffset + view.byteLength > binaryLength)
                    throw new InvalidDataException($"Invalid embedded PNG data for {image.name}.");
                reader.BaseStream.Position = start + view.byteOffset;
                var png = reader.ReadBytes(view.byteLength);
                if (png.Length != view.byteLength)
                    throw new InvalidDataException($"Truncated embedded PNG {image.name}.");
                result.Add(image.name, png);
            }
            return result;
        }
    }

    [Serializable]
    private sealed class GlbImages
    {
        public GlbImage[] images = Array.Empty<GlbImage>();
        public GlbBufferView[] bufferViews = Array.Empty<GlbBufferView>();
    }

    [Serializable]
    private sealed class GlbImage
    {
        public string name = "";
        public string mimeType = "";
        public int bufferView;
    }

    [Serializable]
    private sealed class GlbBufferView
    {
        public int buffer;
        public int byteOffset;
        public int byteLength;
    }
}
