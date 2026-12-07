using System;
using System.IO;
using System.Linq;
using System.Text;
using Blueprinter;
using UnityEngine;

public static partial class WyvernFirstFlight
{
    private const string PrivateCockpitAssets = Generated + "/PrivateCockpit";

    private static bool FitSuppliedCockpit(GameObject aircraft, Transform cockpit, Transform board, Transform[] modelNodes)
    {
        var source = Environment.GetEnvironmentVariable("X02S_FIRST_FLIGHT_COCKPIT");
        if (string.IsNullOrEmpty(source))
            return false;

        // The front panel in the supplied cockpit primitive is identified by its textured display rectangle.
        var sourceDisplayCenter = new Vector3(1.042025f, 0.019635f, 0.000305f);
        var displayCenter = aircraft.transform.TransformPoint(new Vector3(0f, 0.524f, 7.3016f));
        const float scale = 10.8f;
        var interior = AddPresentationNode(cockpit, "WyvernSuppliedInterior", displayCenter);
        interior.rotation = aircraft.transform.rotation;
        BlueprinterAssets.EnsureFolder(PrivateCockpitAssets);
        var mesh = ReadSuppliedInterior(source, sourceDisplayCenter, scale, out var image);
        FitInteriorToFuselage(mesh, interior, aircraft.transform, FindNode(modelNodes, "MainBody_mat_Wyvern_ext1_0"));
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true) { name = "WyvernCockpitAtlas" };
        if (!texture.LoadImage(image, true))
            throw new InvalidDataException("Could not decode the cockpit atlas.");
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.anisoLevel = 4;
        texture = StoreAsset(texture, PrivateCockpitAssets + "/WyvernCockpitAtlas.asset");
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
            throw new InvalidOperationException("URP Lit is required for the cockpit material.");
        var material = new Material(shader) { name = "WyvernTexturedInterior" };
        material.SetTexture("_BaseMap", texture);
        material.SetColor("_BaseColor", Color.white);
        material.SetFloat("_Smoothness", 0.21f);
        material.SetTexture("_EmissionMap", texture);
        material.SetColor("_EmissionColor", new Color(0.22f, 0.22f, 0.22f));
        material.EnableKeyword("_EMISSION");
        material.SetFloat("_Cull", 0f);
        material = StoreAsset(material, PrivateCockpitAssets + "/WyvernTexturedInterior.mat");
        mesh = StoreAsset(mesh, PrivateCockpitAssets + "/WyvernSuppliedInterior.asset");
        AddPresentationSurface(interior, mesh, material);

        // The model's own canopy mechanism and seats remain in their established moving hierarchies.
        foreach (var node in modelNodes.Where(node => node.name == "Cockpit_mat_Int1_0" ||
            node.name.StartsWith("dash.002_mat_", StringComparison.Ordinal) ||
            node.name.StartsWith("dash.003_mat_", StringComparison.Ordinal)))
            node.gameObject.SetActive(false);

        // Mount live instruments just in front of the front station's baked screen.
        board.rotation = aircraft.transform.rotation * Quaternion.Euler(12.1f, 0f, 0f);
        board.position = displayCenter - board.forward * 0.007f;
        board.localScale *= 0.93f;
        Debug.Log($"[Wyvern cockpit] Fitted supplied textured interior ({mesh.vertexCount} vertices) to the live front display.");
        return true;
    }

    private static void FitInteriorToFuselage(Mesh mesh, Transform interior, Transform aircraft, Transform body)
    {
        const float clearance = 0.012f;
        var shell = body.GetComponent<MeshFilter>().sharedMesh;
        var bodyToAircraft = aircraft.worldToLocalMatrix * body.localToWorldMatrix;
        var bodyPoints = shell.vertices.Select(bodyToAircraft.MultiplyPoint3x4).ToArray();
        var indices = shell.triangles;
        var vertices = mesh.vertices;
        var interiorToAircraft = aircraft.worldToLocalMatrix * interior.localToWorldMatrix;
        var aircraftToInterior = interiorToAircraft.inverse;
        var fitted = 0;

        // The source cockpit includes tub surfaces sized for a different fuselage.
        // At each vertex, find the outer skin at the same height and longitudinal station.
        for (var i = 0; i < vertices.Length; i++)
        {
            var point = interiorToAircraft.MultiplyPoint3x4(vertices[i]);
            var side = Mathf.Sign(point.x);
            var width = Mathf.Abs(point.x);
            if (width < 0.24f)
                continue;
            var outerSkin = 0f;
            for (var j = 0; j < indices.Length; j += 3)
            {
                var a = bodyPoints[indices[j]];
                var b = bodyPoints[indices[j + 1]];
                var c = bodyPoints[indices[j + 2]];
                if ((a.y < point.y && b.y < point.y && c.y < point.y) ||
                    (a.y > point.y && b.y > point.y && c.y > point.y) ||
                    (a.z < point.z && b.z < point.z && c.z < point.z) ||
                    (a.z > point.z && b.z > point.z && c.z > point.z))
                    continue;
                var ab = b - a;
                var ac = c - a;
                var ap = point - a;
                var determinant = ab.y * ac.z - ab.z * ac.y;
                if (Mathf.Abs(determinant) < 1e-8f)
                    continue;
                var u = (ap.y * ac.z - ap.z * ac.y) / determinant;
                var v = (ab.y * ap.z - ab.z * ap.y) / determinant;
                if (u < 0f || v < 0f || u + v > 1f)
                    continue;
                outerSkin = Mathf.Max(outerSkin, side * (a.x + u * ab.x + v * ac.x));
            }
            if (outerSkin <= clearance || width <= outerSkin - clearance)
                continue;
            point.x = side * (outerSkin - clearance);
            vertices[i] = aircraftToInterior.MultiplyPoint3x4(point);
            fitted++;
        }
        mesh.vertices = vertices;
        mesh.RecalculateBounds();
        mesh.RecalculateTangents();
        Debug.Log($"[Wyvern cockpit] Fitted {fitted} interior vertices behind the existing fuselage skin.");
    }

    private static Mesh ReadSuppliedInterior(string source, Vector3 origin, float scale, out byte[] image)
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

            Vector3 Swizzle(Vector3 v) => new Vector3(v.z, v.y, v.x);
            var vertices = ReadCockpitAttribute(reader, gltf, binaryStart, binaryLength, primitive.attributes.POSITION,
                5126, "VEC3", 12, r => Swizzle(new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()) - origin) * scale);
            var normals = ReadCockpitAttribute(reader, gltf, binaryStart, binaryLength, primitive.attributes.NORMAL,
                5126, "VEC3", 12, r => Swizzle(new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle())));
            var uv = ReadCockpitAttribute(reader, gltf, binaryStart, binaryLength, primitive.attributes.TEXCOORD_0,
                5126, "VEC2", 8, r => new Vector2(r.ReadSingle(), 1f - r.ReadSingle()));
            var indexType = gltf.accessors[primitive.indices].componentType;
            if (indexType != 5123 && indexType != 5125)
                throw new InvalidDataException("Unsupported cockpit index format.");
            var triangles = ReadCockpitAttribute(reader, gltf, binaryStart, binaryLength, primitive.indices,
                indexType, "SCALAR", indexType == 5123 ? 2 : 4,
                r => indexType == 5123 ? r.ReadUInt16() : checked((int)r.ReadUInt32()));
            if (vertices.Length != normals.Length || vertices.Length != uv.Length || triangles.Length % 3 != 0 ||
                triangles.Any(index => index < 0 || index >= vertices.Length))
                throw new InvalidDataException("Cockpit mesh attributes or triangles do not match.");
            // Swapping the source forward and lateral axes reverses the face winding.
            for (var i = 0; i < triangles.Length; i += 3)
                (triangles[i + 1], triangles[i + 2]) = (triangles[i + 2], triangles[i + 1]);
            var mesh = new Mesh { name = "WyvernSuppliedInterior", vertices = vertices, normals = normals,
                uv = uv, triangles = triangles };
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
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
