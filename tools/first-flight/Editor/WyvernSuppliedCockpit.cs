using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Blueprinter;
using UnityEngine;

public static partial class WyvernFirstFlight
{
    private const string PrivateCockpitAssets = Generated + "/PrivateCockpit";

    private static void FitSuppliedControls(Transform port, Transform starboard)
    {
        var source = Environment.GetEnvironmentVariable("X02S_FIRST_FLIGHT_COCKPIT");
        if (string.IsNullOrEmpty(source))
            return;

        ReadSuppliedCockpit(source, out var positions, out var normals, out var uv, out var indices, out var image);
        var components = FindCockpitComponents(positions, indices);
        BlueprinterAssets.EnsureFolder(PrivateCockpitAssets);
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true) { name = "WyvernCockpitAtlas" };
        if (!texture.LoadImage(image, true))
            throw new InvalidDataException("Could not decode the cockpit atlas.");
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.anisoLevel = 4;
        texture = StoreAsset(texture, PrivateCockpitAssets + "/WyvernCockpitAtlas.asset");

        var shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
            throw new InvalidOperationException("URP Lit is required for the cockpit material.");
        var material = new Material(shader) { name = "WyvernDonorControls" };
        material.SetTexture("_BaseMap", texture);
        material.SetColor("_BaseColor", Color.white);
        material.SetFloat("_Smoothness", 0.24f);
        material = StoreAsset(material, PrivateCockpitAssets + "/WyvernDonorControls.mat");

        // Seeds identify the welded parts of each assembly in the prepared GLB.
        MountAssembly(port, "WyvernPortDonorAssembly",
            new[] { 15, 159, 391, 439, 443, 447, 451, 455, 471 }, 255, 0.070f);
        MountAssembly(starboard, "WyvernStarboardDonorAssembly",
            new[] { 519, 523, 527, 2539, 2551, 2571, 3436, 3468 }, 288, 0.105f);

        void MountAssembly(Transform mount, string name, int[] seeds, int expectedVertices, float height)
        {
            if (seeds.Any(seed => seed >= positions.Length))
                throw new InvalidDataException("The donor cockpit does not contain the expected control assemblies.");
            var parts = new HashSet<int>(seeds.Select(seed => components[seed]));
            var selection = Enumerable.Range(0, positions.Length).Where(i => parts.Contains(components[i])).ToArray();
            if (parts.Count != seeds.Length || selection.Length != expectedVertices ||
                selection.Any(i => positions[i].x < 0.985f || positions[i].x > 1.020f ||
                    Mathf.Abs(positions[i].z) < 0.025f || Mathf.Abs(positions[i].z) > 0.043f))
                throw new InvalidDataException($"The prepared donor GLB does not match the {name} geometry.");

            var bounds = new Bounds(positions[selection[0]], Vector3.zero);
            foreach (var index in selection)
                bounds.Encapsulate(positions[index]);

            var scale = new Vector3(0.108f / bounds.size.x, height / bounds.size.y, 0.090f / bounds.size.z);
            var center = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
            var points = selection.Select(i =>
            {
                var p = Vector3.Scale(positions[i] - center, scale);
                return new Vector3(p.z, p.x - 0.068f, -p.y - 0.008f);
            }).ToArray();
            var fittedNormals = selection.Select(i =>
            {
                var n = normals[i];
                return new Vector3(n.z / scale.z, n.x / scale.x, -n.y / scale.y).normalized;
            }).ToArray();
            var remap = selection.Select((index, fitted) => (index, fitted)).ToDictionary(pair => pair.index, pair => pair.fitted);
            var triangles = new List<int>();
            for (var i = 0; i < indices.Length; i += 3)
            {
                if (!remap.TryGetValue(indices[i], out var first))
                    continue;
                triangles.Add(first);
                triangles.Add(remap[indices[i + 2]]);
                triangles.Add(remap[indices[i + 1]]);
            }

            var mesh = new Mesh { name = name, vertices = points, normals = fittedNormals,
                uv = selection.Select(i => uv[i]).ToArray(), triangles = triangles.ToArray() };
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            var node = new GameObject(name) { layer = mount.gameObject.layer }.transform;
            node.SetParent(mount, false);
            AddPresentationSurface(node, StoreAsset(mesh, $"{PrivateCockpitAssets}/{name}.asset"), material);
            Debug.Log($"[Wyvern cockpit] Mounted {parts.Count} donor parts on {mount.name} ({triangles.Count / 3} triangles).");
        }
    }

    private static int[] FindCockpitComponents(Vector3[] positions, int[] indices)
    {
        var parents = Enumerable.Range(0, positions.Length).ToArray();
        int Root(int i)
        {
            while (parents[i] != i)
            {
                parents[i] = parents[parents[i]];
                i = parents[i];
            }
            return i;
        }

        // Weld for discovery. Keep the original vertices and UV seams in the mounted mesh.
        var seams = new Dictionary<Vector3Int, int>();
        for (var i = 0; i < positions.Length; i++)
        {
            var key = Vector3Int.RoundToInt(positions[i] * 100000f);
            if (seams.TryGetValue(key, out var existing))
                parents[Root(i)] = Root(existing);
            else
                seams.Add(key, i);
        }
        for (var i = 0; i < indices.Length; i += 3)
        {
            var first = Root(indices[i]);
            parents[Root(indices[i + 1])] = first;
            parents[Root(indices[i + 2])] = first;
        }
        return Enumerable.Range(0, positions.Length).Select(Root).ToArray();
    }


    private static void ReadSuppliedCockpit(string source, out Vector3[] vertices, out Vector3[] normals,
        out Vector2[] uv, out int[] triangles, out byte[] image)
    {
        const uint GlbSignature = 0x46546c67;
        const uint JsonChunk = 0x4e4f534a;
        const uint BinaryChunk = 0x004e4942;
        using (var reader = new BinaryReader(File.OpenRead(source)))
        {
            if (reader.ReadUInt32() != GlbSignature || reader.ReadUInt32() != 2 ||
                reader.ReadUInt32() != reader.BaseStream.Length)
                throw new InvalidDataException("Expected a complete glTF 2 cockpit reference.");
            var jsonLength = reader.ReadInt32();
            if (reader.ReadUInt32() != JsonChunk || jsonLength <= 0 || jsonLength > reader.BaseStream.Length - 28)
                throw new InvalidDataException("The cockpit GLB has an invalid JSON chunk.");
            var gltf = JsonUtility.FromJson<CockpitGlb>(Encoding.UTF8.GetString(reader.ReadBytes(jsonLength)));
            var binaryLength = reader.ReadInt32();
            if (reader.ReadUInt32() != BinaryChunk || binaryLength != reader.BaseStream.Length - reader.BaseStream.Position)
                throw new InvalidDataException("The cockpit GLB has an invalid binary chunk.");
            var binaryStart = reader.BaseStream.Position;
            var primitive = gltf.meshes.SelectMany(mesh => mesh.primitives)
                .Single(item => gltf.materials[item.material].name == "x02s_00_CP_Inst");
            var material = gltf.materials[primitive.material];
            var atlas = gltf.images[gltf.textures[material.pbrMetallicRoughness.baseColorTexture.index].source];
            var imageView = gltf.bufferViews[atlas.bufferView];
            if (atlas.mimeType != "image/png" || imageView.buffer != 0 || imageView.byteOffset < 0 ||
                imageView.byteLength <= 0 || (long)imageView.byteOffset + imageView.byteLength > binaryLength)
                throw new InvalidDataException("Missing embedded PNG atlas for the cockpit.");
            reader.BaseStream.Position = binaryStart + imageView.byteOffset;
            image = reader.ReadBytes(imageView.byteLength);

            Vector3 ReadVector(BinaryReader r) => new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            vertices = ReadCockpitAttribute(reader, gltf, binaryStart, binaryLength, primitive.attributes.POSITION,
                5126, "VEC3", 12, ReadVector);
            normals = ReadCockpitAttribute(reader, gltf, binaryStart, binaryLength, primitive.attributes.NORMAL,
                5126, "VEC3", 12, ReadVector);
            uv = ReadCockpitAttribute(reader, gltf, binaryStart, binaryLength, primitive.attributes.TEXCOORD_0,
                5126, "VEC2", 8, r => new Vector2(r.ReadSingle(), 1f - r.ReadSingle()));
            var indexType = gltf.accessors[primitive.indices].componentType;
            if (indexType != 5123 && indexType != 5125)
                throw new InvalidDataException("Unsupported cockpit index format.");
            triangles = ReadCockpitAttribute(reader, gltf, binaryStart, binaryLength, primitive.indices,
                indexType, "SCALAR", indexType == 5123 ? 2 : 4,
                r => indexType == 5123 ? r.ReadUInt16() : checked((int)r.ReadUInt32()));
            var vertexCount = vertices.Length;
            if (vertexCount != normals.Length || vertices.Length != uv.Length || triangles.Length % 3 != 0 ||
                triangles.Any(index => index < 0 || index >= vertexCount))
                throw new InvalidDataException("Cockpit mesh attributes or triangles do not match.");
        }
    }

    private static T[] ReadCockpitAttribute<T>(BinaryReader reader, CockpitGlb gltf, long binaryStart,
        int binaryLength, int index, int componentType, string type, int size, Func<BinaryReader, T> read)
    {
        var accessor = gltf.accessors[index];
        var view = gltf.bufferViews[accessor.bufferView];
        var stride = view.byteStride == 0 ? size : view.byteStride;
        if (accessor.componentType != componentType || accessor.type != type || accessor.count <= 0 ||
            stride < size || accessor.byteOffset < 0 || view.buffer != 0 || view.byteOffset < 0 ||
            (long)view.byteOffset + view.byteLength > binaryLength ||
            (long)accessor.byteOffset + (long)(accessor.count - 1) * stride + size > view.byteLength)
            throw new InvalidDataException($"Invalid cockpit GLB accessor {index}.");
        var result = new T[accessor.count];
        var start = binaryStart + view.byteOffset + accessor.byteOffset;
        for (var vertex = 0; vertex < result.Length; vertex++)
        {
            reader.BaseStream.Position = start + (long)vertex * stride;
            result[vertex] = read(reader);
        }
        return result;
    }

    #pragma warning disable 0649 // JSON fields are populated by Unity.
    [Serializable] private sealed class CockpitGlb
    {
        public CockpitMesh[] meshes;
        public CockpitMaterial[] materials;
        public CockpitTexture[] textures;
        public CockpitImage[] images;
        public CockpitView[] bufferViews;
        public CockpitAccessor[] accessors;
    }
    [Serializable] private sealed class CockpitMesh { public CockpitPrimitive[] primitives; }
    [Serializable] private sealed class CockpitPrimitive { public CockpitAttributes attributes; public int material, indices; }
    [Serializable] private sealed class CockpitAttributes { public int POSITION, NORMAL, TEXCOORD_0; }
    [Serializable] private sealed class CockpitMaterial { public string name; public CockpitPbr pbrMetallicRoughness; }
    [Serializable] private sealed class CockpitPbr { public CockpitTextureBinding baseColorTexture; }
    [Serializable] private sealed class CockpitTextureBinding { public int index; }
    [Serializable] private sealed class CockpitTexture { public int source; }
    [Serializable] private sealed class CockpitImage { public int bufferView; public string mimeType; }
    [Serializable] private sealed class CockpitView { public int buffer, byteOffset, byteLength, byteStride; }
    [Serializable] private sealed class CockpitAccessor { public int bufferView, byteOffset, count, componentType; public string type; }
    #pragma warning restore 0649
}
