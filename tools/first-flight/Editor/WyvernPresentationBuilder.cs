using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Wyvern;

public static partial class WyvernFirstFlight
{
    private static void FitCockpitBoard(GameObject root, Transform[] visualNodes)
    {
        var nodes = root.GetComponentsInChildren<Transform>(true);
        var cockpitMesh = FindNode(visualNodes, "Cockpit_26");
        var tactical = FindNode(nodes, "tacScreen");
        var board = AddPresentationNode(cockpitMesh, Bindings.CockpitBoard,
            root.transform.TransformPoint(new Vector3(0f, 0.5240f, 7.3016f)));
        board.rotation = root.transform.rotation * Quaternion.Euler(24.44f, 0f, 0f);
        var bezel = PresentationMaterial("WyvernPanelBezel", new Color(0.025f, 0.042f, 0.038f),
            new Color(0.012f, 0.028f, 0.022f));
        var glass = PresentationMaterial("WyvernPanelGlass", new Color(0.018f, 0.062f, 0.038f),
            new Color(0.016f, 0.068f, 0.040f));
        var panelMesh = StoreAsset(PanelFace("WyvernPanelFace", new[]
        {
            new Vector2(-0.313f, -0.137f), new Vector2(-0.313f, 0.137f),
            new Vector2(0.313f, 0.137f), new Vector2(0.313f, -0.137f)
        }), VisualAssets + "/WyvernPanelFace.asset");
        AddPresentationSurface(board, panelMesh, bezel);

        var sideDisplay = StoreAsset(PanelFace("WyvernSideDisplay", new[]
        {
            new Vector2(-0.069f, -0.114f), new Vector2(-0.069f, 0.114f),
            new Vector2(0.069f, 0.114f), new Vector2(0.069f, -0.114f)
        }), VisualAssets + "/WyvernSideDisplay.asset");
        foreach (var x in new[] { -0.236f, 0.236f })
        {
            var screen = AddPresentationNode(board, "Display Glass", board.position);
            screen.localPosition = new Vector3(x, 0.002f, -0.0012f);
            screen.localScale = Vector3.one;
            AddPresentationSurface(screen, sideDisplay, glass);
        }

        var display = StoreAsset(PanelFace("WyvernDisplay", new[]
        {
            new Vector2(-0.159f, -0.114f), new Vector2(-0.159f, 0.114f),
            new Vector2(0.159f, 0.114f), new Vector2(0.159f, -0.114f)
        }), VisualAssets + "/WyvernDisplay.asset");
        // Retain the stock renderer and its live tactical material.
        tactical.SetParent(board, false);
        tactical.localPosition = new Vector3(0f, 0.002f, -0.0015f);
        tactical.localRotation = Quaternion.identity;
        tactical.localScale = Vector3.one;
        tactical.GetComponent<MeshFilter>().sharedMesh = display;

        var flight = AddPresentationNode(board, Bindings.FlightReadout, board.position);
        flight.localPosition = new Vector3(-0.295f, 0.094f, -0.0024f);
        var status = AddPresentationNode(board, Bindings.StatusReadout, board.position);
        status.localPosition = new Vector3(0.177f, 0.094f, -0.0024f);
    }

    private static void FitVisualEffects(GameObject root, Transform[] model)
    {
        var stock = root.GetComponentsInChildren<Transform>(true);
        var ringMesh = StoreAsset(BurnerMesh(), VisualAssets + "/WyvernBurnerRing.asset");
        var ring = PresentationMaterial("WyvernBurner", new Color(0.24f, 0.055f, 0.012f),
            new Color(5.2f, 1.40f, 0.22f));

        var throatInsert = StoreAsset(NozzleInsert(), VisualAssets + "/WyvernNozzleInsert.asset");
        var throatMetal = PresentationMaterial("WyvernThroatMetal", new Color(0.095f, 0.065f, 0.048f), Color.black);
        foreach (var (side, modelSide, nozzleName, wingName) in new[]
        {
            ("L", "Port", "PortNozzleRing_136", "PortWingtip_41"),
            ("R", "Star", "StarNozzleRing_188", "StarWingtip_74")
        })
        {
            var nozzle = FindNode(model, nozzleName);
            var throat = BoundsOf(nozzle.GetComponentsInChildren<MeshRenderer>(true));
            var petalBounds = BoundsOf(model.Where(node => node.name.StartsWith(modelSide + "InsideNozzleBlade") &&
                node.GetComponent<MeshRenderer>() != null).Select(node => node.GetComponent<MeshRenderer>()));
            var lip = new Vector3(throat.center.x, throat.center.y, petalBounds.min.z);
            var glow = AddPresentationNode(nozzle, Bindings.BurnerRing + side,
                lip + root.transform.forward * 0.075f);
            glow.rotation = root.transform.rotation;
            AddPresentationSurface(glow, ringMesh, ring).enabled = false;
            var insert = AddPresentationNode(glow, "Nozzle Throat", glow.position + root.transform.forward * 0.085f);
            AddPresentationSurface(insert, throatInsert, throatMetal);
            Debug.Log($"[Wyvern fit] Nozzle {side} lip={lip:F3}, burner={glow.position:F3}.");

            // Retain stock particle timing and the nozzle's force application point.
            var nozzleSettings = new SerializedObject(FindNode(stock, "nozzle_" + side).GetComponent<JetNozzle>());
            var burner = nozzleSettings.FindProperty("afterburners").GetArrayElementAtIndex(0);
            var flameProperty = burner.FindPropertyRelative("flameRenderer");
            var stockFlame = (MeshRenderer)flameProperty.objectReferenceValue;
            var flame = AddPresentationNode(glow, Bindings.BurnerPlume + side, lip);
            flame.rotation = stockFlame.transform.rotation;
            flame.localScale = stockFlame.transform.lossyScale * 0.72f;
            var flameRenderer = AddPresentationSurface(flame, stockFlame.GetComponent<MeshFilter>().sharedMesh, stockFlame.sharedMaterial);
            EditorUtility.CopySerialized(stockFlame, flameRenderer);
            stockFlame.GetComponent<MeshFilter>().sharedMesh = null;
            flameProperty.objectReferenceValue = flameRenderer;
            burner.FindPropertyRelative("flameBrightness").floatValue *= 0.22f;
            nozzleSettings.ApplyModifiedPropertiesWithoutUndo();
            var haze = FindNode(stock, "heat_haze_" + side);
            haze.SetParent(glow, true);
            haze.position = glow.position;

            var tip = FindNode(model, wingName);
            var tipBounds = BoundsOf(tip.GetComponentsInChildren<MeshRenderer>(true));
            var edge = side == "L" ? tipBounds.min.x + 0.095f : tipBounds.max.x - 0.095f;
            var emitter = FindNode(stock, "navlight_" + side + "_effects");
            var vortex = FindNode(stock, "wingtipvortex_" + side);
            var vertices = tip.GetComponentsInChildren<MeshFilter>(true)
                .SelectMany(filter => filter.sharedMesh.vertices.Select(filter.transform.TransformPoint));
            var outerEdge = side == "L" ? tipBounds.min.x + 0.14f : tipBounds.max.x - 0.14f;
            var outerVertices = vertices.Where(point => side == "L" ? point.x <= outerEdge : point.x >= outerEdge).ToArray();
            var tipPosition = new Vector3(edge, tipBounds.center.y, outerVertices.Average(point => point.z));
            var anchor = AddPresentationNode(tip, Bindings.WingEffectAnchor + side, tipPosition);
            anchor.rotation = root.transform.rotation;
            emitter.SetParent(anchor, true);
            emitter.position = anchor.position;
            vortex.SetParent(anchor, true);
            vortex.position = anchor.position - root.transform.forward * 0.14f;
        }

        var landingLens = FindNode(model, "NoseGearLightGlass1_213");
        var landingEffects = FindNode(stock, "gearLight_F_effects");
        landingEffects.SetParent(landingLens, true);
        landingEffects.position = landingLens.position + root.transform.forward * 0.025f;
        landingEffects.rotation = root.transform.rotation * Quaternion.Euler(7.5f, 0f, 0f);
        landingEffects.localScale = Vector3.one * 0.14f;
        var landingLight = landingEffects.GetComponent<Light>();
        if (landingLight != null)
            landingLight.cullingMask &= ~(1 << AircraftLayer);

        var strobeLens = FindNode(model, "StrobeLightGlass_mat_Wyvern_Glass_0");
        var strobe = AddPresentationNode(strobeLens, Bindings.Strobe, strobeLens.position);
        strobe.localScale = Vector3.one;
        var strobeRenderer = AddPresentationSurface(strobe, strobeLens.GetComponent<MeshFilter>().sharedMesh,
            PresentationMaterial("WyvernStrobe", Color.white, new Color(4.0f, 4.0f, 4.0f)));
        strobeRenderer.enabled = false;

        var slimeMaterial = PresentationMaterial("WyvernSlimeLight", new Color(0.18f, 0.24f, 0.17f),
            new Color(0.55f, 1.35f, 0.45f));
        var slimeCount = 0;
        foreach (var node in model)
        {
            if (node.name.IndexOf("SlimeLight_mat_sevtf_glow", StringComparison.OrdinalIgnoreCase) < 0)
                continue;
            var renderer = node.GetComponent<MeshRenderer>();
            if (renderer == null)
                continue;
            renderer.sharedMaterial = slimeMaterial;
            slimeCount++;
        }
        Debug.Log($"[Wyvern fit] Bound {slimeCount} formation slime light strips to URP Lit emission.");

        foreach (var (ejectorName, doorName, sideSign) in new[]
        {
            ("flareEjector_L", "PortCMDoor_273", -1f),
            ("flareEjector_R", "StarCMDoor_271", 1f),
        })
        {
            var ejector = FindNode(stock, ejectorName);
            var doorBounds = BoundsOf(FindNode(model, doorName).GetComponentsInChildren<MeshRenderer>(true));
            ejector.position = new Vector3(doorBounds.center.x, doorBounds.min.y + 0.04f, doorBounds.center.z);
            var launchDir = root.transform.TransformDirection(new Vector3(sideSign * 0.18f, -0.95f, -0.25f).normalized);
            ejector.rotation = Quaternion.LookRotation(launchDir, root.transform.forward);
            Debug.Log($"[Wyvern fit] Aligned {ejectorName} to {ejector.position:F3}, forward={ejector.forward:F3}.");
        }

        var seat = FindNode(model, "pasted__pasted__acesSeat1_21");
        var seatBounds = BoundsOf(seat.GetComponentsInChildren<MeshRenderer>(true));
        var pilot = root.GetComponentInChildren<Pilot>(true);
        AddPresentationNode(seat, Bindings.EjectionOrigin, pilot.transform.position + root.transform.forward *
            Vector3.Dot(seatBounds.center - pilot.transform.position, root.transform.forward));
    }

    private static Transform AddPresentationNode(Transform parent, string name, Vector3 position)
    {
        var node = new GameObject(name) { layer = AircraftLayer }.transform;
        node.SetParent(parent, false);
        node.position = position;
        var scale = parent.lossyScale;
        node.localScale = new Vector3(1f / scale.x, 1f / scale.y, 1f / scale.z);
        return node;
    }

    private static MeshRenderer AddPresentationSurface(Transform node, Mesh mesh, Material material)
    {
        node.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = node.gameObject.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        return renderer;
    }

    private static Material PresentationMaterial(string name, Color color, Color emission)
    {
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
            throw new System.InvalidOperationException("URP Lit shader is missing.");
        var material = new Material(shader) { name = name };
        material.SetColor("_BaseColor", color);
        material.SetFloat("_Smoothness", 0.25f);
        material.SetFloat("_Metallic", 0.05f);
        material.SetFloat("_Cull", (int)CullMode.Off);
        if (emission.maxColorComponent > 0f)
        {
            material.EnableKeyword("_EMISSION");
            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            material.SetColor("_EmissionColor", emission);
        }
        return StoreAsset(material, $"{VisualAssets}/{name}.mat");
    }

    private static Mesh PanelFace(string name, Vector2[] outline)
    {
        var triangles = new List<int>();
        for (var index = 1; index < outline.Length - 1; index++)
            triangles.AddRange(new[] { 0, index, index + 1 });
        var minX = outline.Min(point => point.x);
        var maxX = outline.Max(point => point.x);
        var minY = outline.Min(point => point.y);
        var maxY = outline.Max(point => point.y);
        var width = Mathf.Max(1e-5f, maxX - minX);
        var height = Mathf.Max(1e-5f, maxY - minY);
        var mesh = new Mesh { name = name };
        mesh.vertices = outline.Select(point => new Vector3(point.x, point.y, 0)).ToArray();
        mesh.uv = outline.Select(point => new Vector2((point.x - minX) / width, (point.y - minY) / height)).ToArray();
        mesh.triangles = triangles.ToArray();
        mesh.RecalculateNormals();
        mesh.RecalculateTangents();
        return mesh;
    }

    private static Mesh NozzleInsert()
    {
        var outline = Enumerable.Range(0, 48).Select(index =>
        {
            var angle = -2f * Mathf.PI * index / 48f;
            return new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * 0.395f;
        }).ToArray();
        return PanelFace("WyvernNozzleInsert", outline);
    }

    private static Mesh BurnerMesh()
    {
        const int segments = 28;
        var points = new List<Vector3>();
        var triangles = new List<int>();
        for (var segment = 0; segment < segments; segment++)
        {
            var start = 2f * Mathf.PI * (segment + 0.07f) / segments;
            var end = 2f * Mathf.PI * (segment + 0.93f) / segments;
            var first = points.Count;
            points.Add(new Vector3(Mathf.Cos(start) * 0.340f, Mathf.Sin(start) * 0.340f, 0.050f));
            points.Add(new Vector3(Mathf.Cos(end) * 0.340f, Mathf.Sin(end) * 0.340f, 0.050f));
            points.Add(new Vector3(Mathf.Cos(end) * 0.440f, Mathf.Sin(end) * 0.440f, 0f));
            points.Add(new Vector3(Mathf.Cos(start) * 0.440f, Mathf.Sin(start) * 0.440f, 0f));
            triangles.AddRange(new[] { first, first + 1, first + 2, first, first + 2, first + 3 });
        }
        var mesh = new Mesh { name = "WyvernBurnerRing", vertices = points.ToArray(), triangles = triangles.ToArray() };
        mesh.uv = points.Select(point => new Vector2(point.x + 0.5f, point.y + 0.5f)).ToArray();
        mesh.RecalculateNormals();
        mesh.RecalculateTangents();
        return mesh;
    }
}
