using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Blueprinter;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Wyvern;
using Object = UnityEngine.Object;

public static partial class WyvernFirstFlight
{
    private const string PrivateCockpitAssets = Generated + "/PrivateCockpit";
    private const float Ac7Scale = 10.10f;
    private const float Ac7OffsetY = 0.3379f;
    private const float Ac7OffsetZ = -3.12055f;
    private static readonly Quaternion Ac7PanelTilt = Quaternion.Euler(12f, 0f, 0f);
    private static readonly Vector3 Ac7PanelNormalToPilot = new Vector3(0f, 0.20791f, -0.97815f);

    private static readonly Dictionary<string, string> Ac7InstrumentBindings = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["SpeedometerKMH"] = Bindings.Ac7SpeedNeedle,
        ["AltimeterB_100m"] = Bindings.Ac7Alt100Needle,
        ["AltimeterB_1000m"] = Bindings.Ac7Alt1000Needle,
        ["AngleOfAttack"] = Bindings.Ac7AoaNeedle,
        ["VariometerM"] = Bindings.Ac7VsiNeedle,
        ["Compass_01"] = Bindings.Ac7CompassMain,
        ["Compass_14"] = Bindings.Ac7CompassStandby,
        ["AttitudeIndZ"] = Bindings.Ac7AdiRollMain,
        ["AttitudeIndZ_02"] = Bindings.Ac7AdiRollStandby,
        ["Tachometer_01"] = Bindings.Ac7TachPrefix + "01",
        ["Tachometer_02"] = Bindings.Ac7TachPrefix + "02",
        ["Tachometer_03"] = Bindings.Ac7TachPrefix + "03",
        ["Tachometer_04"] = Bindings.Ac7TachPrefix + "04",
        ["Tachometer_05"] = Bindings.Ac7TachPrefix + "05",
        ["Tachometer_06"] = Bindings.Ac7TachPrefix + "06",
        ["Tachometer_07"] = Bindings.Ac7TachPrefix + "07",
        ["Tachometer_08"] = Bindings.Ac7TachPrefix + "08",
        ["Tachometer_09"] = Bindings.Ac7TachPrefix + "09",
        ["Tachometer_10"] = Bindings.Ac7TachPrefix + "10",
    };

    /// <summary>
    /// Replaces the front cockpit interior with the supplied Ace Combat 7 first-person cockpit asset
    /// when <c>X02S_FIRST_FLIGHT_COCKPIT</c> points to a GLB containing <c>x02s_CP_Inst</c>.
    /// </summary>
    private static bool TryFitAc7FirstPersonCockpit(GameObject root, Transform[] visualNodes)
    {
        var source = Environment.GetEnvironmentVariable("X02S_FIRST_FLIGHT_COCKPIT");
        if (string.IsNullOrEmpty(source) || !File.Exists(source))
            return false;

        CockpitGlb gltf;
        byte[] bin;
        int cockpitMatIndex;
        if (!TryLoadAc7Glb(source, out gltf, out bin, out cockpitMatIndex))
            return false;

        BlueprinterAssets.EnsureFolder(PrivateCockpitAssets);
        TrimHostCockpitToRearTub(root, visualNodes);

        var primitives = gltf.meshes.SelectMany(mesh => mesh.primitives).ToArray();
        var bodyPrim = primitives.Single(item => gltf.materials[item.material].name == "x02s_CP_Inst");
        var digitsPrim = primitives.FirstOrDefault(item => gltf.materials[item.material].name == "x02s_CP_Digits_Inst");

        var materials = BuildAc7Materials(source, gltf, bin);

        var cockpit = FindNode(visualNodes, "Cockpit_26");
        var board = AddPresentationNode(cockpit, Bindings.CockpitBoard,
            root.transform.TransformPoint(new Vector3(0f, 0.535f, 7.395f)));
        board.rotation = root.transform.rotation;

        var ac7Root = new GameObject(Bindings.Ac7CockpitRoot) { layer = board.gameObject.layer }.transform;
        ac7Root.SetParent(board, false);

        var canopyVoxels = BuildCanopyVoxelSet(root, FindNode(visualNodes, "Canopy_18"));
        var jointNames = MapJointNames(gltf);
        var jointPositions = MapJointAircraftPositions(gltf);

        int staticTris;
        int gaugeParts;
        BuildAc7BodyAndGauges(root, ac7Root, bin, gltf, bodyPrim, jointNames, jointPositions, canopyVoxels,
            materials.Cockpit, out staticTris, out gaugeParts);

        var digitCount = 0;
        if (digitsPrim != null)
        {
            digitCount = BuildAc7CompassDigits(root, ac7Root, bin, gltf, digitsPrim, jointNames, materials.Digits);
        }

        MountAdiDisk(root, ac7Root, Bindings.Ac7AdiMain, MfdPoint(-0.194f, 0.488f, 0.004f),
            0.038f, materials.Adi);
        MountAdiDisk(root, ac7Root, Bindings.Ac7AdiStandby, new Vector3(0.14485f, 0.70820f, 7.33445f),
            0.0195f, materials.Adi);

        // The MFD now supplies its own heading and attitude framing.
        foreach (var name in new[] { Bindings.Ac7CompassMain, Bindings.Ac7AdiRollMain })
        {
            var instrument = ac7Root.Find(name);
            if (instrument != null)
                instrument.gameObject.SetActive(false);
        }
        MountIntegratedMfd(root, board, materials.ReadoutBg);
        MountAnnunciator(root, board, materials.ReadoutBg);

        Debug.Log($"[Wyvern cockpit] Mounted the four-zone MFD and AC7 cockpit ({staticTris} static tris, " +
            $"{gaugeParts} instrument parts, {digitCount} compass digits).");
        return true;
    }

    private static bool TryLoadAc7Glb(string source, out CockpitGlb gltf, out byte[] bin, out int cockpitMatIndex)
    {
        const uint GlbSignature = 0x46546c67;
        const uint JsonChunk = 0x4e4f534a;
        const uint BinaryChunk = 0x004e4942;

        using (var reader = new BinaryReader(File.OpenRead(source)))
        {
            if (reader.ReadUInt32() != GlbSignature || reader.ReadUInt32() != 2 ||
                reader.ReadUInt32() != reader.BaseStream.Length)
                throw new InvalidDataException("Expected a complete glTF 2 cockpit GLB.");
            var jsonLength = reader.ReadInt32();
            if (reader.ReadUInt32() != JsonChunk || jsonLength <= 0 || jsonLength > reader.BaseStream.Length - 28)
                throw new InvalidDataException("The cockpit GLB has an invalid JSON chunk.");
            gltf = JsonUtility.FromJson<CockpitGlb>(Encoding.UTF8.GetString(reader.ReadBytes(jsonLength)));
            cockpitMatIndex = Array.FindIndex(gltf.materials ?? Array.Empty<CockpitMaterial>(),
                mat => mat != null && mat.name == "x02s_CP_Inst");
            if (cockpitMatIndex < 0)
            {
                bin = Array.Empty<byte>();
                return false;
            }
            var binaryLength = reader.ReadInt32();
            if (reader.ReadUInt32() != BinaryChunk || binaryLength != reader.BaseStream.Length - reader.BaseStream.Position)
                throw new InvalidDataException("The cockpit GLB has an invalid binary chunk.");
            bin = reader.ReadBytes(binaryLength);
        }
        return true;
    }

    private static void TrimHostCockpitToRearTub(GameObject root, Transform[] visualNodes)
    {
        var hostTub = FindNode(visualNodes, "Cockpit_mat_Int1_0");
        var filter = hostTub.GetComponent<MeshFilter>();
        if (filter == null || filter.sharedMesh == null)
            return;

        var mesh = filter.sharedMesh;
        var verts = mesh.vertices;
        var aircraftPts = new Vector3[verts.Length];
        for (var i = 0; i < verts.Length; i++)
            aircraftPts[i] = root.transform.InverseTransformPoint(hostTub.TransformPoint(verts[i]));

        var before = 0;
        var after = 0;
        for (var sub = 0; sub < mesh.subMeshCount; sub++)
        {
            var tris = mesh.GetTriangles(sub);
            before += tris.Length / 3;
            var kept = new List<int>(tris.Length);
            for (var i = 0; i < tris.Length; i += 3)
            {
                var c = (aircraftPts[tris[i]] + aircraftPts[tris[i + 1]] + aircraftPts[tris[i + 2]]) / 3f;
                if (c.z < 6.32f)
                {
                    kept.Add(tris[i]);
                    kept.Add(tris[i + 1]);
                    kept.Add(tris[i + 2]);
                }
            }
            after += kept.Count / 3;
            mesh.SetTriangles(kept, sub);
        }
        mesh.RecalculateBounds();
        EditorUtility.SetDirty(mesh);
        Debug.Log($"[Wyvern cockpit] Trimmed host Cockpit_mat_Int1_0 to rear WSO tub ({before} -> {after} tris).");
    }

    private sealed class Ac7Materials
    {
        public Material Cockpit;
        public Material Adi;
        public Material Digits;
        public Material ReadoutBg;
    }

    private static Ac7Materials BuildAc7Materials(string glbPath, CockpitGlb gltf, byte[] bin)
    {
        var cpDir = Path.Combine(Path.GetDirectoryName(glbPath) ?? string.Empty, "CP");

        byte[] LoadPngBytes(string looseFileName, string glbImageName, bool required)
        {
            var loosePath = Path.Combine(cpDir, looseFileName);
            if (File.Exists(loosePath))
                return File.ReadAllBytes(loosePath);

            if (!string.IsNullOrEmpty(glbImageName) && gltf.images != null)
            {
                var img = gltf.images.FirstOrDefault(item => item != null && item.name == glbImageName);
                if (img != null && gltf.bufferViews != null && img.bufferView >= 0 && img.bufferView < gltf.bufferViews.Length)
                {
                    var bv = gltf.bufferViews[img.bufferView];
                    if (bv.byteOffset >= 0 && bv.byteLength > 0 && (long)bv.byteOffset + bv.byteLength <= bin.Length)
                    {
                        var bytes = new byte[bv.byteLength];
                        Buffer.BlockCopy(bin, bv.byteOffset, bytes, 0, bv.byteLength);
                        return bytes;
                    }
                }
            }

            if (required)
                throw new FileNotFoundException($"Missing required cockpit texture {looseFileName} / {glbImageName}.");
            return null;
        }

        // This atlas strip contains fixed Mach, pressure and altitude figures,
        // not gauge markings. Remove it before deriving both base and emission
        // textures so those sample values cannot masquerade as live data.
        var rawD = MaskBakedFlightFigures(LoadPngBytes("x02s_CP_D.png", "x02s_CP_D", true));
        var texD = WriteAndImportTexture(PrivateCockpitAssets + "/WyvernAc7Cockpit_D.png", rawD,
            TextureImporterType.Default, true, TextureImporterAlphaSource.None, 4096,
            TextureImporterCompression.CompressedHQ, true, 8);

        var rawN = LoadPngBytes("x02s_CP_N.png", "x02s_CP_N", false);
        Texture2D texN = null;
        if (rawN != null)
        {
            var invertedNormal = InvertNormalMapGreen(rawN);
            texN = WriteAndImportTexture(PrivateCockpitAssets + "/WyvernAc7Cockpit_N.png", invertedNormal,
                TextureImporterType.NormalMap, false, TextureImporterAlphaSource.None, 2048,
                TextureImporterCompression.Compressed, true, 4);
        }

        Texture2D texMs = null;
        Texture2D texE = null;
        var rawMrec = LoadPngBytes("x02s_CP_MREC.png", null, false);
        if (rawMrec != null)
        {
            byte[] msPng;
            byte[] ePng;
            BuildMetallicAndEmissivePngs(rawD, rawMrec, out msPng, out ePng);
            texMs = WriteAndImportTexture(PrivateCockpitAssets + "/WyvernAc7Cockpit_MS.png", msPng,
                TextureImporterType.Default, false, TextureImporterAlphaSource.FromInput, 2048,
                TextureImporterCompression.Compressed, true, 4);
            texE = WriteAndImportTexture(PrivateCockpitAssets + "/WyvernAc7Cockpit_E.png", ePng,
                TextureImporterType.Default, true, TextureImporterAlphaSource.None, 4096,
                TextureImporterCompression.CompressedHQ, true, 8);
        }

        var rawAdi = LoadPngBytes("x02s_CP_ADIM_D.png", "x02s_CP_ADIM_D", true);
        var texAdi = WriteAndImportTexture(PrivateCockpitAssets + "/WyvernAc7Adi_D.png", rawAdi,
            TextureImporterType.Default, true, TextureImporterAlphaSource.None, 2048,
            TextureImporterCompression.CompressedHQ, false, 8);

        var litShader = Shader.Find("Universal Render Pipeline/Lit")
            ?? throw new InvalidOperationException("URP Lit shader is required for the AC7 cockpit.");

        var cockpitMat = new Material(litShader) { name = "WyvernAc7Cockpit" };
        cockpitMat.SetTexture("_BaseMap", texD);
        cockpitMat.SetColor("_BaseColor", Color.white);
        cockpitMat.SetFloat("_Cull", (int)CullMode.Back);
        if (texN != null)
        {
            cockpitMat.SetTexture("_BumpMap", texN);
            cockpitMat.SetFloat("_BumpScale", 1.0f);
            cockpitMat.EnableKeyword("_NORMALMAP");
        }
        if (texMs != null)
        {
            cockpitMat.SetTexture("_MetallicGlossMap", texMs);
            cockpitMat.SetFloat("_Smoothness", 0.85f);
            cockpitMat.EnableKeyword("_METALLICSPECGLOSSMAP");
        }
        else
        {
            cockpitMat.SetFloat("_Metallic", 0.10f);
            cockpitMat.SetFloat("_Smoothness", 0.35f);
        }
        if (texE != null)
        {
            cockpitMat.SetTexture("_EmissionMap", texE);
            cockpitMat.SetColor("_EmissionColor", new Color(2.4f, 2.4f, 2.4f, 1f));
            cockpitMat.EnableKeyword("_EMISSION");
            cockpitMat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        }
        cockpitMat = StoreAsset(cockpitMat, PrivateCockpitAssets + "/WyvernAc7Cockpit.mat");

        // The game successfully renders URP Lit from this bundle; the Unlit
        // shader appeared magenta in the clean-project acceptance build.
        var adiMat = new Material(litShader) { name = "WyvernAc7Adi" };
        adiMat.SetTexture("_BaseMap", texAdi);
        adiMat.SetColor("_BaseColor", new Color(1.15f, 1.15f, 1.15f, 1f));
        // Keep the display legible when cockpit lighting falls at dusk.
        adiMat.SetTexture("_EmissionMap", texAdi);
        adiMat.SetColor("_EmissionColor", new Color(0.45f, 0.45f, 0.45f, 1f));
        adiMat.EnableKeyword("_EMISSION");
        adiMat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        adiMat.SetFloat("_Cull", (int)CullMode.Back);
        adiMat = StoreAsset(adiMat, PrivateCockpitAssets + "/WyvernAc7Adi.mat");

        Material CreateAdditiveMaterial(string matName, Texture2D tex, Color tint, int queueOffset)
        {
            var mat = new Material(litShader) { name = matName, renderQueue = (int)RenderQueue.Transparent + queueOffset };
            mat.SetTexture("_BaseMap", tex);
            mat.SetColor("_BaseColor", tint);
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", 2f);
            mat.SetFloat("_SrcBlend", (int)BlendMode.One);
            mat.SetFloat("_DstBlend", (int)BlendMode.One);
            mat.SetFloat("_ZWrite", 0f);
            mat.SetFloat("_Cull", (int)CullMode.Off);
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            return StoreAsset(mat, PrivateCockpitAssets + "/" + matName + ".mat");
        }

        var digitsMat = CreateAdditiveMaterial("WyvernAc7Digits", texE != null ? texE : texD,
            new Color(1.8f, 1.8f, 1.8f, 1f), 5);
        var bgMat = new Material(litShader) { name = "WyvernAc7ReadoutBg" };
        bgMat.SetColor("_BaseColor", new Color(0.012f, 0.020f, 0.018f, 1f));
        bgMat.SetFloat("_Cull", (int)CullMode.Back);
        bgMat = StoreAsset(bgMat, PrivateCockpitAssets + "/WyvernAc7ReadoutBg.mat");

        return new Ac7Materials
        {
            Cockpit = cockpitMat,
            Adi = adiMat,
            Digits = digitsMat,
            ReadoutBg = bgMat,
        };
    }

    private static Texture2D WriteAndImportTexture(string assetPath, byte[] pngBytes, TextureImporterType type,
        bool sRgb, TextureImporterAlphaSource alphaSource, int maxSize, TextureImporterCompression compression,
        bool mipmapEnabled, int anisoLevel)
    {
        if (!File.Exists(assetPath) || !File.ReadAllBytes(assetPath).SequenceEqual(pngBytes))
        {
            File.WriteAllBytes(assetPath, pngBytes);
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
        }
        var importer = (TextureImporter)AssetImporter.GetAtPath(assetPath);
        if (importer.textureType != type || importer.sRGBTexture != sRgb || importer.alphaSource != alphaSource ||
            importer.maxTextureSize != maxSize || importer.textureCompression != compression ||
            importer.mipmapEnabled != mipmapEnabled || importer.wrapMode != TextureWrapMode.Clamp ||
            importer.anisoLevel != anisoLevel)
        {
            importer.textureType = type;
            importer.sRGBTexture = sRgb;
            importer.alphaSource = alphaSource;
            importer.maxTextureSize = maxSize;
            importer.textureCompression = compression;
            importer.mipmapEnabled = mipmapEnabled;
            importer.anisoLevel = anisoLevel;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            importer.SaveAndReimport();
        }
        return RequireAsset<Texture2D>(assetPath);
    }

    private static byte[] MaskBakedFlightFigures(byte[] png)
    {
        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        try
        {
            if (!tex.LoadImage(png, false))
                throw new InvalidDataException("Could not decode cockpit diffuse texture.");
            var pixels = tex.GetPixels32();
            // Coordinates are measured from the upper-left of the 4096 atlas;
            // Unity's pixel array instead begins at the lower-left.
            var x0 = Mathf.FloorToInt(tex.width * (442f / 1600f));
            var x1 = Mathf.CeilToInt(tex.width * (759f / 1600f));
            var top = Mathf.FloorToInt(tex.height * (685f / 1600f));
            var bottom = Mathf.CeilToInt(tex.height * (729f / 1600f));
            var background = pixels[(tex.height - 1 - top) * tex.width + x0];
            for (var y = top; y < bottom; y++)
                for (var x = x0; x < x1; x++)
                    pixels[(tex.height - 1 - y) * tex.width + x] = background;
            tex.SetPixels32(pixels);
            tex.Apply();
            return tex.EncodeToPNG();
        }
        finally { Object.DestroyImmediate(tex); }
    }

    private static byte[] InvertNormalMapGreen(byte[] rawNormalPng)
    {
        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
        try
        {
            if (!tex.LoadImage(rawNormalPng, false))
                throw new InvalidDataException("Could not decode AC7 cockpit normal map.");
            var pixels = tex.GetPixels32();
            for (var i = 0; i < pixels.Length; i++)
                pixels[i].g = (byte)(255 - pixels[i].g);
            tex.SetPixels32(pixels);
            return tex.EncodeToPNG();
        }
        finally
        {
            Object.DestroyImmediate(tex);
        }
    }

    private static void BuildMetallicAndEmissivePngs(byte[] rawDiffusePng, byte[] rawMrecPng,
        out byte[] msPng, out byte[] ePng)
    {
        var texD = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
        var texM = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
        var outMs = null as Texture2D;
        var outE = null as Texture2D;
        try
        {
            if (!texD.LoadImage(rawDiffusePng, false) || !texM.LoadImage(rawMrecPng, false))
                throw new InvalidDataException("Could not decode AC7 cockpit diffuse or MREC map.");
            if (texD.width != texM.width || texD.height != texM.height)
                throw new InvalidDataException($"Diffuse ({texD.width}x{texD.height}) and MREC ({texM.width}x{texM.height}) sizes differ.");

            var w = texD.width;
            var h = texD.height;
            var dPix = texD.GetPixels32();
            var mPix = texM.GetPixels32();
            var msPix = new Color32[dPix.Length];
            var ePix = new Color32[dPix.Length];

            for (var i = 0; i < dPix.Length; i++)
            {
                var d = dPix[i];
                var m = mPix[i];
                msPix[i] = new Color32(m.r, m.r, m.r, (byte)(255 - m.g));
                var emit = m.b / 255f;
                ePix[i] = new Color32(
                    (byte)Mathf.Clamp(Mathf.RoundToInt(d.r * emit), 0, 255),
                    (byte)Mathf.Clamp(Mathf.RoundToInt(d.g * emit), 0, 255),
                    (byte)Mathf.Clamp(Mathf.RoundToInt(d.b * emit), 0, 255),
                    255);
            }

            outMs = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
            outMs.SetPixels32(msPix);
            msPng = outMs.EncodeToPNG();

            outE = new Texture2D(w, h, TextureFormat.RGBA32, false, false);
            outE.SetPixels32(ePix);
            ePng = outE.EncodeToPNG();
        }
        finally
        {
            Object.DestroyImmediate(texD);
            Object.DestroyImmediate(texM);
            if (outMs != null) Object.DestroyImmediate(outMs);
            if (outE != null) Object.DestroyImmediate(outE);
        }
    }

    private static HashSet<long> BuildCanopyVoxelSet(GameObject root, Transform canopyRoot)
    {
        var voxels = new HashSet<long>();
        foreach (var filter in canopyRoot.GetComponentsInChildren<MeshFilter>(false))
        {
            if (filter.sharedMesh == null || !filter.gameObject.activeInHierarchy)
                continue;
            foreach (var v in filter.sharedMesh.vertices)
            {
                var p = root.transform.InverseTransformPoint(filter.transform.TransformPoint(v));
                var gx = Mathf.RoundToInt(p.x * 30f);
                var gy = Mathf.RoundToInt(p.y * 30f);
                var gz = Mathf.RoundToInt(p.z * 30f);
                for (var dx = -1; dx <= 1; dx++)
                for (var dy = -1; dy <= 1; dy++)
                for (var dz = -1; dz <= 1; dz++)
                    voxels.Add(PackVoxelKey(gx + dx, gy + dy, gz + dz));
            }
        }
        return voxels;
    }

    private static bool HitsCanopy(Vector3 a, Vector3 b, Vector3 c, Vector3 centroid, HashSet<long> voxels)
    {
        return PointHitsCanopy(a, voxels) || PointHitsCanopy(b, voxels) ||
            PointHitsCanopy(c, voxels) || PointHitsCanopy(centroid, voxels);
    }

    private static bool PointHitsCanopy(Vector3 p, HashSet<long> voxels)
    {
        if (p.y <= 0.62f)
            return false;
        return voxels.Contains(PackVoxelKey(
            Mathf.RoundToInt(p.x * 30f),
            Mathf.RoundToInt(p.y * 30f),
            Mathf.RoundToInt(p.z * 30f)));
    }

    private static long PackVoxelKey(int gx, int gy, int gz) =>
        (((long)(gx + 2000) & 0xFFFFFL) << 40) |
        (((long)(gy + 2000) & 0xFFFFFL) << 20) |
        ((long)(gz + 2000) & 0xFFFFFL);

    private static string[] MapJointNames(CockpitGlb gltf)
    {
        var joints = gltf.skins[0].joints;
        var names = new string[joints.Length];
        for (var i = 0; i < joints.Length; i++)
            names[i] = gltf.nodes[joints[i]]?.name ?? string.Empty;
        return names;
    }

    private static Dictionary<string, Vector3> MapJointAircraftPositions(CockpitGlb gltf)
    {
        var result = new Dictionary<string, Vector3>(StringComparer.Ordinal);
        foreach (var nodeIdx in gltf.skins[0].joints)
        {
            var node = gltf.nodes[nodeIdx];
            if (node == null || string.IsNullOrEmpty(node.name) || node.translation == null || node.translation.Length < 3)
                continue;
            var gltfPos = new Vector3(node.translation[0], node.translation[1], node.translation[2]);
            result[node.name] = Ac7ToAircraft(gltfPos, clampTub: false);
        }
        return result;
    }

    private static Vector3 Ac7ToAircraft(Vector3 g, bool clampTub = true)
    {
        var ux = g.z * Ac7Scale;
        var uy = g.y * Ac7Scale + Ac7OffsetY;
        var uz = g.x * Ac7Scale + Ac7OffsetZ;
        if (clampTub && uy < 0.45f && Mathf.Abs(ux) > 0.525f)
            ux = Mathf.Sign(ux) * 0.525f;
        return new Vector3(ux, uy, uz);
    }

    private static Vector3 Ac7NormalToAircraft(Vector3 n) =>
        new Vector3(n.z, n.y, n.x).normalized;

    private static void ReadPrimitiveGeometry(byte[] bin, CockpitGlb gltf, CockpitPrimitive primitive,
        out Vector3[] positions, out Vector3[] normals, out Vector2[] uv, out int[] dominantJoint, out int[] indices)
    {
        var attrs = primitive.attributes;
        positions = ReadAccessor(bin, gltf, attrs.POSITION, 5126, "VEC3", 12,
            (data, o) => new Vector3(
                BitConverter.ToSingle(data, o),
                BitConverter.ToSingle(data, o + 4),
                BitConverter.ToSingle(data, o + 8)));
        normals = ReadAccessor(bin, gltf, attrs.NORMAL, 5126, "VEC3", 12,
            (data, o) => new Vector3(
                BitConverter.ToSingle(data, o),
                BitConverter.ToSingle(data, o + 4),
                BitConverter.ToSingle(data, o + 8)));
        uv = ReadAccessor(bin, gltf, attrs.TEXCOORD_0, 5126, "VEC2", 8,
            (data, o) => new Vector2(
                BitConverter.ToSingle(data, o),
                1f - BitConverter.ToSingle(data, o + 4)));

        var jointType = gltf.accessors[attrs.JOINTS_0].componentType;
        if (jointType != 5121 && jointType != 5123)
            throw new InvalidDataException($"Unsupported JOINTS_0 componentType {jointType}.");
        var joints = ReadAccessor(bin, gltf, attrs.JOINTS_0, jointType, "VEC4", jointType == 5121 ? 4 : 8,
            (data, o) => jointType == 5121
                ? new[] { (int)data[o], data[o + 1], data[o + 2], data[o + 3] }
                : new[]
                {
                    (int)BitConverter.ToUInt16(data, o),
                    BitConverter.ToUInt16(data, o + 2),
                    BitConverter.ToUInt16(data, o + 4),
                    BitConverter.ToUInt16(data, o + 6)
                });
        var weights = ReadAccessor(bin, gltf, attrs.WEIGHTS_0, 5126, "VEC4", 16,
            (data, o) => new[]
            {
                BitConverter.ToSingle(data, o),
                BitConverter.ToSingle(data, o + 4),
                BitConverter.ToSingle(data, o + 8),
                BitConverter.ToSingle(data, o + 12)
            });

        dominantJoint = new int[positions.Length];
        for (var i = 0; i < positions.Length; i++)
        {
            var best = 0;
            var bestW = weights[i][0];
            for (var k = 1; k < 4; k++)
            {
                if (weights[i][k] > bestW)
                {
                    bestW = weights[i][k];
                    best = k;
                }
            }
            dominantJoint[i] = joints[i][best];
        }

        var indexType = gltf.accessors[primitive.indices].componentType;
        if (indexType != 5123 && indexType != 5125)
            throw new InvalidDataException($"Unsupported index componentType {indexType}.");
        indices = ReadAccessor(bin, gltf, primitive.indices, indexType, "SCALAR", indexType == 5123 ? 2 : 4,
            (data, o) => indexType == 5123 ? (int)BitConverter.ToUInt16(data, o) : checked((int)BitConverter.ToUInt32(data, o)));
    }

    private static T[] ReadAccessor<T>(byte[] bin, CockpitGlb gltf, int accessorIndex,
        int expectedComponentType, string expectedType, int elementSize, Func<byte[], int, T> read)
    {
        var acc = gltf.accessors[accessorIndex];
        var bv = gltf.bufferViews[acc.bufferView];
        var stride = bv.byteStride == 0 ? elementSize : bv.byteStride;
        if (acc.componentType != expectedComponentType || acc.type != expectedType || acc.count <= 0 ||
            stride < elementSize || acc.byteOffset < 0 || bv.buffer != 0 || bv.byteOffset < 0 ||
            (long)bv.byteOffset + bv.byteLength > bin.Length ||
            (long)acc.byteOffset + (long)(acc.count - 1) * stride + elementSize > bv.byteLength)
            throw new InvalidDataException($"Invalid cockpit GLB accessor {accessorIndex}.");

        var result = new T[acc.count];
        var start = bv.byteOffset + acc.byteOffset;
        for (var i = 0; i < result.Length; i++)
            result[i] = read(bin, start + i * stride);
        return result;
    }

    private static void BuildAc7BodyAndGauges(GameObject root, Transform ac7Root, byte[] bin, CockpitGlb gltf,
        CockpitPrimitive bodyPrim, string[] jointNames, Dictionary<string, Vector3> jointPositions,
        HashSet<long> canopyVoxels, Material cockpitMat, out int staticTris, out int gaugeParts)
    {
        Vector3[] rawPos;
        Vector3[] rawNorm;
        Vector2[] rawUv;
        int[] dominantJoint;
        int[] indices;
        ReadPrimitiveGeometry(bin, gltf, bodyPrim, out rawPos, out rawNorm, out rawUv, out dominantJoint, out indices);

        // Weld UV seams for selection only. Reject entire connected parts that cross a grip boundary
        // so the surrounding console and socket never move with a handle.
        var parent = new Dictionary<Vector3, Vector3>();
        Vector3 Part(Vector3 point)
        {
            while (parent.TryGetValue(point, out var next))
            {
                if (parent.TryGetValue(next, out var grandparent))
                    parent[point] = grandparent;
                point = next;
            }
            return point;
        }
        for (int i = 0; i < indices.Length; i++)
        {
            var first = Part(rawPos[indices[i - i % 3]]);
            var current = Part(rawPos[indices[i]]);
            if (!first.Equals(current))
                parent[current] = first;
        }
        var fixedParts = new HashSet<Vector3>();
        var stick = new List<int>();
        var throttle = new List<int>();
        var stickBounds = new Bounds(new Vector3(0.352f, 0.396f, 7.05f), new Vector3(0.10f, 0.19f, 0.14f));
        var throttleBounds = new Bounds(new Vector3(-0.346f, 0.311f, 6.993f), new Vector3(0.156f, 0.19f, 0.09f));
        foreach (var point in rawPos)
        {
            var p = Ac7ToAircraft(point);
            if (!stickBounds.Contains(p) && !throttleBounds.Contains(p))
                fixedParts.Add(Part(point));
        }
        var staticList = new List<int>(indices.Length);
        var gaugeBuckets = new Dictionary<string, List<int>>(StringComparer.Ordinal);

        for (var t = 0; t < indices.Length; t += 3)
        {
            var ia = indices[t];
            var ib = indices[t + 1];
            var ic = indices[t + 2];
            var bone = jointNames[dominantJoint[ia]];

            if (Ac7InstrumentBindings.ContainsKey(bone))
            {
                if (!gaugeBuckets.TryGetValue(bone, out var list))
                {
                    list = new List<int>(128);
                    gaugeBuckets.Add(bone, list);
                }
                list.Add(ia);
                list.Add(ib);
                list.Add(ic);
                continue;
            }

            var ua = Ac7ToAircraft(rawPos[ia]);
            var ub = Ac7ToAircraft(rawPos[ib]);
            var uc = Ac7ToAircraft(rawPos[ic]);
            var c = (ua + ub + uc) / 3f;

            var isSeat = Mathf.Abs(c.x) < 0.24f && c.z < 6.62f && c.y > 0.35f;
            var isDash = c.z >= 7.18f && Mathf.Abs(c.x) < 0.40f && c.y <= 0.81f;
            if (c.z < 6.32f || isSeat)
                continue;
            if (!isDash && ((c.y > 0.81f && c.z < 7.45f) || HitsCanopy(ua, ub, uc, c, canopyVoxels)))
                continue;

            var destination = staticList;
            if (!fixedParts.Contains(Part(rawPos[ia])))
                destination = ua.x > 0f ? stick : throttle;
            destination.Add(ia);
            destination.Add(ib);
            destination.Add(ic);
        }

        MountTransformedBucket(root, ac7Root, "WyvernAc7CockpitStatic", staticList, rawPos, rawNorm, rawUv, cockpitMat,
            Quaternion.identity, false);
        staticTris = staticList.Count / 3;

        var controls = new SerializedObject(root.GetComponentInChildren<Cockpit>(true));
        void BindControl(string field, string name, List<int> triangles, Vector3 center)
        {
            if (triangles.Count == 0)
                throw new InvalidOperationException($"Missing cockpit geometry for {name}");
            var handle = new GameObject(name) { layer = ac7Root.gameObject.layer }.transform;
            handle.SetParent(ac7Root, false);
            handle.localPosition = ac7Root.InverseTransformPoint(root.transform.TransformPoint(center));
            MountTransformedBucket(root, handle, name + "Mesh", triangles, rawPos, rawNorm, rawUv,
                cockpitMat, Quaternion.identity, false);
            var binding = controls.FindProperty(field).GetArrayElementAtIndex(0);
            binding.FindPropertyRelative("transform").objectReferenceValue = handle;
            Debug.Log($"Bound {name} ({triangles.Count / 3} triangles) to Cockpit.{field}");
        }
        BindControl("joysticks", "WyvernStick", stick, new Vector3(0.345f, 0.308f, 7.001f));
        BindControl("throttles", "WyvernThrottle", throttle, new Vector3(-0.346f, 0.232f, 6.985f));
        controls.ApplyModifiedPropertiesWithoutUndo();

        gaugeParts = 0;
        foreach (var pair in Ac7InstrumentBindings)
        {
            if (!gaugeBuckets.TryGetValue(pair.Key, out var bucket) || bucket.Count == 0)
                continue;
            if (!jointPositions.TryGetValue(pair.Key, out var pivotAircraft))
                continue;

            var pivot = new GameObject(pair.Value) { layer = ac7Root.gameObject.layer }.transform;
            pivot.SetParent(ac7Root, false);
            pivot.localPosition = ac7Root.InverseTransformPoint(root.transform.TransformPoint(pivotAircraft));
            pivot.localRotation = Ac7PanelTilt;

            MountTransformedBucket(root, pivot, pair.Value + "Mesh", bucket, rawPos, rawNorm, rawUv, cockpitMat,
                Quaternion.identity, false);
            gaugeParts++;
        }
    }

    private static int BuildAc7CompassDigits(GameObject root, Transform ac7Root, byte[] bin, CockpitGlb gltf,
        CockpitPrimitive digitsPrim, string[] jointNames, Material digitsMat)
    {
        Vector3[] rawPos;
        Vector3[] rawNorm;
        Vector2[] rawUv;
        int[] dominantJoint;
        int[] indices;
        ReadPrimitiveGeometry(bin, gltf, digitsPrim, out rawPos, out rawNorm, out rawUv, out dominantJoint, out indices);

        var mainParent = ac7Root.Find(Bindings.Ac7CompassMain);
        var standbyParent = ac7Root.Find(Bindings.Ac7CompassStandby);
        if (mainParent == null || standbyParent == null)
            return 0;

        var byBone = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        for (var t = 0; t < indices.Length; t += 3)
        {
            var bone = jointNames[dominantJoint[indices[t]]];
            if (!byBone.TryGetValue(bone, out var list))
            {
                list = new List<int>(6);
                byBone.Add(bone, list);
            }
            list.Add(indices[t]);
            list.Add(indices[t + 1]);
            list.Add(indices[t + 2]);
        }

        var count = 0;
        foreach (var entry in byBone.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            var bone = entry.Key;
            int number;
            if (!bone.StartsWith("Compass_", StringComparison.Ordinal) ||
                !int.TryParse(bone.Substring("Compass_".Length), out number))
                continue;

            var isMain = number >= 2 && number <= 13;
            var parent = isMain ? mainParent : (number >= 15 && number <= 26 ? standbyParent : null);
            if (parent == null)
                continue;

            var uniqueVerts = entry.Value.Distinct().ToArray();
            var centerAircraft = Vector3.zero;
            foreach (var vi in uniqueVerts)
                centerAircraft += Ac7ToAircraft(rawPos[vi], clampTub: false);
            centerAircraft /= uniqueVerts.Length;

            var digitPivot = new GameObject(bone) { layer = parent.gameObject.layer }.transform;
            digitPivot.SetParent(parent, false);
            digitPivot.localPosition = parent.InverseTransformPoint(root.transform.TransformPoint(centerAircraft));
            digitPivot.localRotation = Quaternion.identity;

            MountTransformedBucket(root, digitPivot, "WyvernDigit_" + bone, entry.Value, rawPos, rawNorm, rawUv, digitsMat,
                Quaternion.identity, offsetTowardPilot: true);
            count++;
        }
        return count;
    }

    private static void MountTransformedBucket(GameObject root, Transform space, string meshName, List<int> triIndices,
        Vector3[] rawPos, Vector3[] rawNorm, Vector2[] rawUv, Material material, Quaternion unused, bool offsetTowardPilot)
    {
        if (triIndices.Count == 0)
            return;

        var remap = new Dictionary<int, int>(triIndices.Count);
        var verts = new List<Vector3>(triIndices.Count);
        var norms = new List<Vector3>(triIndices.Count);
        var uvs = new List<Vector2>(triIndices.Count);
        var tris = new int[triIndices.Count];

        var depthBias = offsetTowardPilot ? Ac7PanelNormalToPilot * 0.0004f : Vector3.zero;
        for (var i = 0; i < triIndices.Count; i++)
        {
            var src = triIndices[i];
            int dst;
            if (!remap.TryGetValue(src, out dst))
            {
                dst = verts.Count;
                remap.Add(src, dst);
                var ptAircraft = Ac7ToAircraft(rawPos[src]) + depthBias;
                var nmAircraft = Ac7NormalToAircraft(rawNorm[src]);
                verts.Add(space.InverseTransformPoint(root.transform.TransformPoint(ptAircraft)));
                norms.Add(space.InverseTransformDirection(root.transform.TransformDirection(nmAircraft)).normalized);
                uvs.Add(rawUv[src]);
            }
            tris[i] = dst;
        }

        // Ac7ToAircraft swaps X and Z axes (det = -1); reverse winding so front faces point outward in Unity.
        for (var i = 0; i < tris.Length; i += 3)
        {
            var tmp = tris[i + 1];
            tris[i + 1] = tris[i + 2];
            tris[i + 2] = tmp;
        }

        var mesh = new Mesh { name = meshName };
        if (verts.Count > 65000)
            mesh.indexFormat = IndexFormat.UInt32;
        mesh.SetVertices(verts);
        mesh.SetNormals(norms);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();

        var assetPath = $"{PrivateCockpitAssets}/{meshName}.asset";
        var targetTransform = space.name == meshName ? space : null;
        if (targetTransform == null && space.GetComponent<MeshFilter>() == null)
        {
            targetTransform = space;
        }
        else if (targetTransform == null)
        {
            targetTransform = new GameObject(meshName) { layer = space.gameObject.layer }.transform;
            targetTransform.SetParent(space, false);
        }
        AddPresentationSurface(targetTransform, StoreAsset(mesh, assetPath), material);
    }

    private static void MountAdiDisk(GameObject root, Transform ac7Root, string name, Vector3 aircraftCenter,
        float radius, Material adiMat)
    {
        const int segments = 32;
        var verts = new Vector3[segments + 1];
        var uvs = new Vector2[segments + 1];
        var tris = new int[segments * 3];

        verts[0] = Vector3.zero;
        uvs[0] = new Vector2(0.500f, 0.500f);
        for (var i = 0; i < segments; i++)
        {
            var angle = -i * Mathf.PI * 2f / segments;
            var x = Mathf.Cos(angle) * radius;
            var y = Mathf.Sin(angle) * radius;
            verts[i + 1] = new Vector3(x, y, 0f);
            uvs[i + 1] = new Vector2(0.500f + (x / radius) * 0.4435f, 0.500f + (y / radius) * 0.1029f);
            var next = i == segments - 1 ? 1 : i + 2;
            tris[i * 3] = 0;
            tris[i * 3 + 1] = i + 1;
            tris[i * 3 + 2] = next;
        }

        var mesh = new Mesh { name = name, vertices = verts, uv = uvs, triangles = tris };
        mesh.RecalculateNormals();
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();

        var node = new GameObject(name) { layer = ac7Root.gameObject.layer }.transform;
        node.SetParent(ac7Root, false);
        node.localPosition = ac7Root.InverseTransformPoint(root.transform.TransformPoint(aircraftCenter));
        node.localRotation = Ac7PanelTilt;
        AddPresentationSurface(node, StoreAsset(mesh, $"{PrivateCockpitAssets}/{name}.asset"), adiMat);
    }

    private static void MountIntegratedMfd(GameObject root, Transform board, Material background)
    {
        Transform Anchor(string name, float x, float y, float depth)
        {
            var node = new GameObject(name) { layer = board.gameObject.layer }.transform;
            node.SetParent(board, false);
            node.localPosition = board.InverseTransformPoint(root.transform.TransformPoint(MfdPoint(x, y, depth)));
            node.localRotation = Ac7PanelTilt;
            return node;
        }

        const float centerY = 0.536f;
        var display = Anchor(Bindings.IntegratedMfd, 0f, centerY, 0.0028f);
        var backing = new CockpitFaces();
        backing.Rectangle(new Rect(-0.266f, -0.106f, 0.532f, 0.212f), 0f);
        backing.Mount(display, "WyvernMfdFace", background);

        var lineMaterial = PresentationMaterial("WyvernMfdLine", new Color(0.015f, 0.044f, 0.028f),
            new Color(0.09f, 0.25f, 0.14f));
        var fillMaterial = PresentationMaterial("WyvernMfdFill", new Color(0.04f, 0.22f, 0.10f),
            new Color(0.20f, 0.72f, 0.35f));
        var lines = new CockpitFaces();
        void Outline(Rect rect)
        {
            var corners = CockpitFaces.Corners(rect);
            for (var i = 0; i < corners.Length; i++)
                lines.Segment(corners[i], corners[(i + 1) % corners.Length], 0.00075f, -0.00065f);
        }
        var edges = new[] { -0.260f, -0.126f, 0.041f, 0.126f, 0.260f };
        for (var i = 1; i < edges.Length; i++)
        {
            var left = edges[i - 1] + 0.0011f;
            var right = edges[i] - 0.0011f;
            Outline(Rect.MinMaxRect(left, -0.100f, right, 0.100f));
            lines.Segment(new Vector2(left, 0.078f), new Vector2(right, 0.078f), 0.00065f, -0.00065f);
        }

        // Fixed reference marks stay level while the attitude disc banks.
        var attitudeCenter = new Vector2(-0.194f, -0.049f);
        var bezel = CockpitFaces.Round(attitudeCenter, 0.0395f, 48);
        for (var i = 0; i < bezel.Length; i++)
            lines.Segment(bezel[i], bezel[(i + 1) % bezel.Length], 0.00085f, -0.0023f);
        foreach (var sign in new[] { -1f, 1f })
        {
            var inner = attitudeCenter + new Vector2(0.010f * sign, 0f);
            lines.Segment(inner, attitudeCenter + new Vector2(0.027f * sign, 0f), 0.0011f, -0.0023f);
            lines.Segment(inner, inner + new Vector2(0f, -0.004f), 0.0011f, -0.0023f);
        }

        MountMfdAircraftIcon(display, Bindings.MfdBody, "Cockpit/x02s_mfd_body.png", true);
        MountMfdAircraftIcon(display, Bindings.MfdLeftSpread, "Cockpit/x02s_mfd_left_spread.png", true);
        MountMfdAircraftIcon(display, Bindings.MfdRightSpread, "Cockpit/x02s_mfd_right_spread.png", true);
        MountMfdAircraftIcon(display, Bindings.MfdLeftFolded, "Cockpit/x02s_mfd_left_folded.png", false);
        MountMfdAircraftIcon(display, Bindings.MfdRightFolded, "Cockpit/x02s_mfd_right_folded.png", false);
        MountMfdAircraftIcon(display, Bindings.MfdLeftTransit, "Cockpit/x02s_mfd_left_transit.png", false);
        MountMfdAircraftIcon(display, Bindings.MfdRightTransit, "Cockpit/x02s_mfd_right_transit.png", false);
        lines.Segment(new Vector2(0.135f, -0.055f), new Vector2(0.251f, -0.055f), 0.00065f, -0.00065f);

        void Bar(string name, Rect bounds, bool horizontal)
        {
            Outline(bounds);
            var inset = new Rect(bounds.x + 0.002f, bounds.y + 0.002f,
                bounds.width - 0.004f, bounds.height - 0.004f);
            var fill = new CockpitFaces();
            var pivot = horizontal ? new Vector2(inset.xMin, inset.center.y) : new Vector2(inset.center.x, inset.yMin);
            inset.position -= pivot;
            fill.Rectangle(inset, 0f);
            var surface = fill.Mount(display, name, fillMaterial);
            surface.localPosition = new Vector3(pivot.x, pivot.y, -0.001f);
        }

        Bar("LeftRpmBar", new Rect(0.050f, -0.030f, 0.013f, 0.066f), false);
        Bar("RightRpmBar", new Rect(0.077f, -0.030f, 0.013f, 0.066f), false);
        Bar("FuelBar", new Rect(0.104f, -0.030f, 0.013f, 0.066f), false);
        Bar("ThrottleBar", new Rect(0.050f, -0.084f, 0.067f, 0.012f), true);
        lines.Mount(display, "WyvernMfdRules", lineMaterial);

        Anchor("MfdFlightTitle", -0.253f, 0.633f, 0.0045f);
        Anchor("MfdRadarTitle", -0.119f, 0.633f, 0.0045f);
        Anchor("MfdEngineTitle", 0.047f, 0.633f, 0.0045f);
        Anchor("MfdSystemsTitle", 0.133f, 0.633f, 0.0045f);
        Anchor("MfdFlightLabels", -0.252f, 0.605f, 0.0045f);
        Anchor(Bindings.FlightReadout, -0.134f, 0.605f, 0.0045f);
        Anchor("MfdStatusLabels", 0.179f, 0.592f, 0.0045f);
        Anchor(Bindings.StatusReadout, 0.253f, 0.592f, 0.0045f);
        Anchor("MfdSystemStore", 0.135f, 0.473f, 0.0045f);
        Anchor(Bindings.EngineReadout, 0.0565f, 0.606f, 0.0045f);
        Anchor("MfdRightRpm", 0.0835f, 0.606f, 0.0045f);
        Anchor("MfdFuel", 0.1105f, 0.606f, 0.0045f);
        Anchor("MfdThrottleLabel", 0.049f, 0.493f, 0.0045f);
        Anchor(Bindings.ThrottleReadout, 0.117f, 0.493f, 0.0045f);

        var tactical = FindNode(root.GetComponentsInChildren<Transform>(true), "tacScreen");
        const float radarRadius = 0.078f;
        var radar = PanelFace("WyvernRadarScope", CockpitFaces.Round(Vector2.zero, radarRadius, 64));
        // Sample a circle in pixel space, centered on the stock sweep rather than
        // on the full render texture, which also contains labels and a frame.
        radar.uv = radar.uv.Select(uv => new Vector2((114f + uv.x * 348f) / 1024f,
            (136f + uv.y * 348f) / 512f)).ToArray();
        radar.RecalculateTangents();
        tactical.SetParent(board, false);
        tactical.localPosition = board.InverseTransformPoint(root.transform.TransformPoint(
            MfdPoint(-0.0425f, 0.524f, 0.0039f)));
        tactical.localRotation = Ac7PanelTilt;
        tactical.localScale = Vector3.one;
        tactical.GetComponent<MeshFilter>().sharedMesh = StoreAsset(radar, VisualAssets + "/WyvernRadarScope.asset");

        // Full-section target camera feed covering the entire TACTICAL RADAR box (from top-left title corner to bottom-right corner).
        var targetCamShader = Shader.Find("Universal Render Pipeline/Lit")
            ?? throw new InvalidOperationException("URP Lit is required for the target camera MFD surface.");
        var targetCamMat = new Material(targetCamShader) { name = "WyvernTargetCamMat" };
        targetCamMat.SetColor("_BaseColor", Color.black);
        targetCamMat.SetTexture("_EmissionMap",
            RequireAsset<RenderTexture>(Stock + "RenderTexture/TargetWindowRender_PLACEHOLDER.renderTexture"));
        targetCamMat.SetColor("_EmissionColor", new Color(0.68f, 0.68f, 0.68f, 1f));
        targetCamMat.EnableKeyword("_EMISSION");
        targetCamMat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        targetCamMat.SetFloat("_Smoothness", 0.05f);
        targetCamMat.SetFloat("_Metallic", 0f);
        targetCamMat.SetFloat("_SpecularHighlights", 0f);
        targetCamMat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
        targetCamMat.SetFloat("_EnvironmentReflections", 0f);
        targetCamMat.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
        targetCamMat.SetFloat("_Cull", (int)CullMode.Off);
        targetCamMat = StoreAsset(targetCamMat, PrivateCockpitAssets + "/WyvernTargetCamMat.mat");

        var targetCamMesh = PanelFace(Bindings.MfdTargetCamScreen,
            CockpitFaces.Corners(Rect.MinMaxRect(-0.1244f, -0.0995f, 0.0394f, 0.0995f)));
        var targetCamScreen = new GameObject(Bindings.MfdTargetCamScreen) { layer = display.gameObject.layer }.transform;
        targetCamScreen.SetParent(display, false);
        targetCamScreen.localPosition = new Vector3(0f, 0f, -0.0020f);
        targetCamScreen.localRotation = Quaternion.identity;
        targetCamScreen.localScale = Vector3.one;
        AddPresentationSurface(targetCamScreen,
            StoreAsset(targetCamMesh, PrivateCockpitAssets + "/" + Bindings.MfdTargetCamScreen + ".asset"),
            targetCamMat);

        var reticleCenter = new Vector2(-0.0425f, 0f);
        var targetCamReticle = new CockpitFaces();
        targetCamReticle.Segment(new Vector2(reticleCenter.x - 0.018f, reticleCenter.y), new Vector2(reticleCenter.x - 0.006f, reticleCenter.y), 0.00055f, -0.00045f);
        targetCamReticle.Segment(new Vector2(reticleCenter.x + 0.006f, reticleCenter.y), new Vector2(reticleCenter.x + 0.018f, reticleCenter.y), 0.00055f, -0.00045f);
        targetCamReticle.Segment(new Vector2(reticleCenter.x, reticleCenter.y - 0.018f), new Vector2(reticleCenter.x, reticleCenter.y - 0.006f), 0.00055f, -0.00045f);
        targetCamReticle.Segment(new Vector2(reticleCenter.x, reticleCenter.y + 0.006f), new Vector2(reticleCenter.x, reticleCenter.y + 0.018f), 0.00055f, -0.00045f);
        foreach (var sx in new[] { -1f, 1f })
        {
            foreach (var sy in new[] { -1f, 1f })
            {
                var corner = new Vector2(reticleCenter.x + sx * 0.058f, reticleCenter.y + sy * 0.052f);
                targetCamReticle.Segment(corner + new Vector2(sx * 0.000275f, 0f), corner + new Vector2(-sx * 0.008f, 0f), 0.00055f, -0.00045f);
                targetCamReticle.Segment(corner + new Vector2(0f, sy * 0.000275f), corner + new Vector2(0f, -sy * 0.008f), 0.00055f, -0.00045f);
            }
        }
        targetCamReticle.Mount(targetCamScreen, "WyvernTargetCamReticle", lineMaterial);

        targetCamScreen.gameObject.SetActive(false);
    }

    private static void MountMfdAircraftIcon(Transform display, string name, string file, bool defaultActive)
    {
        var texturePath = ModPath + "/Icons/" + file;
        var importer = (TextureImporter)AssetImporter.GetAtPath(texturePath);
        if (importer == null)
            throw new FileNotFoundException("Missing cockpit outline texture", texturePath);
        importer.alphaSource = TextureImporterAlphaSource.FromInput;
        importer.alphaIsTransparency = true;
        importer.mipmapEnabled = false;
        importer.filterMode = FilterMode.Bilinear;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.SaveAndReimport();
        var texture = RequireAsset<Texture2D>(texturePath);
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
            throw new InvalidOperationException("URP Lit is required for the cockpit icon.");
        var material = new Material(shader) { name = name, renderQueue = (int)RenderQueue.Transparent + 4 };
        material.SetTexture("_BaseMap", texture);
        material.SetColor("_BaseColor", new Color(0.16f, 0.75f, 0.30f, 1f));
        material.SetTexture("_EmissionMap", texture);
        material.SetColor("_EmissionColor", new Color(0.12f, 0.52f, 0.20f));
        material.EnableKeyword("_EMISSION");
        material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        material.SetFloat("_Surface", 1f);
        material.SetFloat("_Blend", 2f);
        material.SetFloat("_SrcBlend", (int)BlendMode.SrcAlpha);
        material.SetFloat("_DstBlend", (int)BlendMode.One);
        material.SetFloat("_ZWrite", 0f);
        material.SetFloat("_Cull", (int)CullMode.Off);
        material.SetOverrideTag("RenderType", "Transparent");
        material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        material = StoreAsset(material, PrivateCockpitAssets + "/" + name + ".mat");
        var face = PanelFace(name, CockpitFaces.Corners(new Rect(-0.032f, -0.032f, 0.064f, 0.064f)));
        var node = new GameObject(name) { layer = display.gameObject.layer }.transform;
        node.SetParent(display, false);
        node.localPosition = new Vector3(0.159f, 0.006f, -0.0012f);
        AddPresentationSurface(node, StoreAsset(face, PrivateCockpitAssets + "/" + name + ".asset"), material);
        node.gameObject.SetActive(defaultActive);
    }

    private static void MountAnnunciator(GameObject root, Transform board, Material material)
    {
        var position = new Vector3(0f, 0.7739f, 7.3189f);
        var face = PanelFace("WyvernAnnunciatorFace",
            CockpitFaces.Corners(new Rect(-0.055f, -0.0055f, 0.110f, 0.011f)));
        var surface = AddPresentationNode(board, "WyvernAnnunciatorFace",
            root.transform.TransformPoint(position + Ac7PanelNormalToPilot * 0.0012f));
        surface.localRotation = Ac7PanelTilt;
        AddPresentationSurface(surface, StoreAsset(face, PrivateCockpitAssets + "/WyvernAnnunciatorFace.asset"), material);
        var text = AddPresentationNode(board, Bindings.CockpitAnnunciator, root.transform.TransformPoint(
            position + new Vector3(-0.050f, 0.0046f, 0f) + Ac7PanelNormalToPilot * 0.0018f));
        text.localRotation = Ac7PanelTilt;
    }

    private static Vector3 MfdPoint(float x, float y, float frontOffsetMeters) =>
        new Vector3(x, y, 7.37349f + (y - 0.43228f) * 0.21255f) + Ac7PanelNormalToPilot * frontOffsetMeters;

    // Fallback donor-assembly importer for earlier exterior glTFs (no-op when x02s_00_CP_Inst is absent).
    private static void FitSuppliedControls(Transform port, Transform starboard)
    {
        var source = Environment.GetEnvironmentVariable("X02S_FIRST_FLIGHT_COCKPIT");
        if (string.IsNullOrEmpty(source))
            return;

        byte[] image;
        Vector3[] positions;
        Vector3[] normals;
        Vector2[] uv;
        int[] indices;
        if (!TryReadLegacySuppliedCockpit(source, out positions, out normals, out uv, out indices, out image))
            return;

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

            var mesh = new Mesh
            {
                name = name,
                vertices = points,
                normals = fittedNormals,
                uv = selection.Select(i => uv[i]).ToArray(),
                triangles = triangles.ToArray()
            };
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

    private static bool TryReadLegacySuppliedCockpit(string source, out Vector3[] vertices, out Vector3[] normals,
        out Vector2[] uv, out int[] triangles, out byte[] image)
    {
        vertices = Array.Empty<Vector3>();
        normals = Array.Empty<Vector3>();
        uv = Array.Empty<Vector2>();
        triangles = Array.Empty<int>();
        image = Array.Empty<byte>();

        CockpitGlb gltf;
        byte[] bin;
        using (var reader = new BinaryReader(File.OpenRead(source)))
        {
            if (reader.ReadUInt32() != 0x46546c67 || reader.ReadUInt32() != 2 ||
                reader.ReadUInt32() != reader.BaseStream.Length)
                return false;
            var jsonLength = reader.ReadInt32();
            if (reader.ReadUInt32() != 0x4e4f534a || jsonLength <= 0 || jsonLength > reader.BaseStream.Length - 28)
                return false;
            gltf = JsonUtility.FromJson<CockpitGlb>(Encoding.UTF8.GetString(reader.ReadBytes(jsonLength)));
            var binaryLength = reader.ReadInt32();
            if (reader.ReadUInt32() != 0x004e4942 || binaryLength != reader.BaseStream.Length - reader.BaseStream.Position)
                return false;
            bin = reader.ReadBytes(binaryLength);
        }

        var primitive = gltf.meshes.SelectMany(mesh => mesh.primitives)
            .FirstOrDefault(item => gltf.materials[item.material].name == "x02s_00_CP_Inst");
        if (primitive == null)
            return false;

        var material = gltf.materials[primitive.material];
        var atlas = gltf.images[gltf.textures[material.pbrMetallicRoughness.baseColorTexture.index].source];
        var imageView = gltf.bufferViews[atlas.bufferView];
        if (atlas.mimeType != "image/png" || imageView.buffer != 0 || imageView.byteOffset < 0 ||
            imageView.byteLength <= 0 || (long)imageView.byteOffset + imageView.byteLength > bin.Length)
            throw new InvalidDataException("Missing embedded PNG atlas for legacy cockpit.");
        image = new byte[imageView.byteLength];
        Buffer.BlockCopy(bin, imageView.byteOffset, image, 0, imageView.byteLength);

        vertices = ReadAccessor(bin, gltf, primitive.attributes.POSITION, 5126, "VEC3", 12,
            (d, o) => new Vector3(BitConverter.ToSingle(d, o), BitConverter.ToSingle(d, o + 4), BitConverter.ToSingle(d, o + 8)));
        normals = ReadAccessor(bin, gltf, primitive.attributes.NORMAL, 5126, "VEC3", 12,
            (d, o) => new Vector3(BitConverter.ToSingle(d, o), BitConverter.ToSingle(d, o + 4), BitConverter.ToSingle(d, o + 8)));
        uv = ReadAccessor(bin, gltf, primitive.attributes.TEXCOORD_0, 5126, "VEC2", 8,
            (d, o) => new Vector2(BitConverter.ToSingle(d, o), 1f - BitConverter.ToSingle(d, o + 4)));
        var indexType = gltf.accessors[primitive.indices].componentType;
        if (indexType != 5123 && indexType != 5125)
            throw new InvalidDataException("Unsupported cockpit index format.");
        triangles = ReadAccessor(bin, gltf, primitive.indices, indexType, "SCALAR", indexType == 5123 ? 2 : 4,
            (d, o) => indexType == 5123 ? (int)BitConverter.ToUInt16(d, o) : checked((int)BitConverter.ToUInt32(d, o)));
        return true;
    }

    #pragma warning disable 0649 // JSON fields are populated by Unity.
    [Serializable] private sealed class CockpitGlb
    {
        public CockpitNode[] nodes;
        public CockpitSkin[] skins;
        public CockpitMesh[] meshes;
        public CockpitMaterial[] materials;
        public CockpitTexture[] textures;
        public CockpitImage[] images;
        public CockpitView[] bufferViews;
        public CockpitAccessor[] accessors;
    }
    [Serializable] private sealed class CockpitNode { public string name; public float[] translation; }
    [Serializable] private sealed class CockpitSkin { public int[] joints; }
    [Serializable] private sealed class CockpitMesh { public CockpitPrimitive[] primitives; }
    [Serializable] private sealed class CockpitPrimitive { public CockpitAttributes attributes; public int material, indices; }
    [Serializable] private sealed class CockpitAttributes { public int POSITION, NORMAL, TEXCOORD_0, JOINTS_0, WEIGHTS_0; }
    [Serializable] private sealed class CockpitMaterial { public string name; public CockpitPbr pbrMetallicRoughness; }
    [Serializable] private sealed class CockpitPbr { public CockpitTextureBinding baseColorTexture; }
    [Serializable] private sealed class CockpitTextureBinding { public int index; }
    [Serializable] private sealed class CockpitTexture { public int source; }
    [Serializable] private sealed class CockpitImage { public string name; public int bufferView; public string mimeType; }
    [Serializable] private sealed class CockpitView { public int buffer, byteOffset, byteLength, byteStride; }
    [Serializable] private sealed class CockpitAccessor { public int bufferView, byteOffset, count, componentType; public string type; }
    #pragma warning restore 0649
}
