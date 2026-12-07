using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Wyvern;

public static partial class WyvernFirstFlight
{
    private static void FitCockpitBoard(GameObject root, Transform[] visualNodes)
    {
        if (TryFitAc7FirstPersonCockpit(root, visualNodes))
            return;

        var cockpit = FindNode(visualNodes, "Cockpit_26");
        var tactical = FindNode(root.GetComponentsInChildren<Transform>(true), "tacScreen");
        var board = AddPresentationNode(cockpit, Bindings.CockpitBoard,
            root.transform.TransformPoint(new Vector3(0f, 0.5240f, 7.3016f)));
        board.rotation = root.transform.rotation * Quaternion.Euler(24.44f, 0f, 0f);

        var shell = PresentationMaterial("WyvernConsoleHousing", new Color(0.13f, 0.14f, 0.14f), Color.black);
        var frame = PresentationMaterial("WyvernConsoleFrame", new Color(0.24f, 0.24f, 0.22f),
            new Color(0.015f, 0.016f, 0.014f));
        var glass = PresentationMaterial("WyvernInstrumentGlass", new Color(0.018f, 0.025f, 0.026f),
            new Color(0.004f, 0.011f, 0.009f));
        var marks = PresentationMaterial("WyvernInstrumentMarks", new Color(0.33f, 0.40f, 0.36f),
            new Color(0.092f, 0.16f, 0.117f));
        var keys = PresentationMaterial("WyvernBezelKeys", new Color(0.20f, 0.22f, 0.21f),
            new Color(0.036f, 0.044f, 0.040f));
        var needle = PresentationMaterial("WyvernInstrumentNeedle", new Color(0.68f, 0.59f, 0.32f),
            new Color(0.44f, 0.32f, 0.11f));

        var housing = new CockpitFaces();
        housing.Polygon(new[]
        {
            new Vector2(-0.312f, -0.136f), new Vector2(-0.312f, 0.086f),
            new Vector2(-0.211f, 0.135f), new Vector2(0.211f, 0.135f),
            new Vector2(0.312f, 0.086f), new Vector2(0.312f, -0.136f)
        }, 0f);
        housing.Mount(board, "WyvernConsoleShell", shell);

        var frames = new CockpitFaces();
        var screens = new CockpitFaces();
        var trim = new CockpitFaces();
        var keyCaps = new CockpitFaces();
        var warningStrip = new CockpitFaces();
        warningStrip.Rectangle(new Rect(-0.101f, 0.156f, 0.202f, 0.04f), 0.002f);
        warningStrip.Mount(board, "WyvernAnnunciatorGlass", glass);
        foreach (var region in new[]
        {
            Rect.MinMaxRect(-0.286f, -0.106f, -0.117f, 0.096f),
            Rect.MinMaxRect(-0.108f, -0.106f, 0.108f, 0.108f),
            Rect.MinMaxRect(0.117f, -0.106f, 0.286f, 0.096f)
        })
        {
            var opening = Rect.MinMaxRect(region.xMin + 0.004f, region.yMin + 0.004f,
                region.xMax - 0.004f, region.yMax - 0.004f);
            frames.Recess(region, opening, -0.001f, -0.0044f, 0.001f);
            screens.Rectangle(opening, -0.0031f);
        }

        // The front keys project from the bezel and remain clear of the live displays.
        for (var i = 0; i < 10; i++)
        {
            var x = (i - 4.5f) * 0.049f;
            keyCaps.Raised(new[]
            {
                new Vector2(x - 0.016f, -0.126f), new Vector2(x - 0.016f, -0.116f),
                new Vector2(x - 0.012f, -0.112f), new Vector2(x + 0.012f, -0.112f),
                new Vector2(x + 0.016f, -0.116f), new Vector2(x + 0.016f, -0.126f)
            }, -0.001f, -0.011f, 0.0018f);
            trim.Segment(new Vector2(x - 0.005f, -0.119f), new Vector2(x + 0.005f, -0.119f),
                0.0011f, -0.0112f);
        }
        foreach (var x in new[] { -0.299f, 0.299f })
        {
            foreach (var y in new[] { -0.119f, 0.072f })
            {
                frames.Raised(CockpitFaces.Round(new Vector2(x, y), 0.005f, 12), -0.001f, -0.007f, 0.001f);
                trim.Segment(new Vector2(x - 0.0026f, y - 0.0014f), new Vector2(x + 0.0026f, y + 0.0014f),
                    0.0011f, -0.0072f);
            }
        }

        var dialCenters = new[] { new Vector2(-0.241f, 0.044f), new Vector2(-0.161f, 0.044f) };
        for (var i = 0; i < dialCenters.Length; i++)
        {
            var center = dialCenters[i];
            frames.Circle(center, 0.031f, -0.004f);
            screens.Circle(center, 0.028f, -0.0048f);
            for (var tick = 0; tick <= 10; tick++)
            {
                var a = Mathf.Lerp(225f, -45f, tick / 10f) * Mathf.Deg2Rad;
                var direction = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                trim.Segment(center + direction * (tick % 5 == 0 ? 0.019f : 0.022f),
                    center + direction * 0.025f, 0.0012f, -0.0055f);
            }
            trim.Circle(center, 0.0035f, -0.006f);
            var pointer = new CockpitFaces();
            pointer.Polygon(new[] { new Vector2(-0.003f, -0.0015f), new Vector2(-0.003f, 0.0015f),
                new Vector2(0.022f, 0f) }, 0f);
            pointer.Mount(board, i == 0 ? Bindings.PortRpmNeedle : Bindings.StarboardRpmNeedle, needle)
                .localPosition = new Vector3(center.x, center.y, -0.0065f);
        }

        // An original simplified airframe diagram, separate from the live radar and text.
        var outline = new[]
        {
            new Vector2(0f, 0.041f), new Vector2(0.009f, 0.030f), new Vector2(0.011f, 0.018f),
            new Vector2(0.025f, 0.015f), new Vector2(0.015f, 0.008f), new Vector2(0.014f, -0.003f),
            new Vector2(0.043f, 0.011f), new Vector2(0.040f, 0.001f), new Vector2(0.019f, -0.025f),
            new Vector2(0.029f, -0.031f), new Vector2(0.014f, -0.030f), new Vector2(0.008f, -0.034f)
        };
        foreach (var side in new[] { -1f, 1f })
        {
            var points = outline.Select(p => new Vector2(0.2015f + side * p.x, 0.043f + p.y)).ToArray();
            for (var i = 1; i < points.Length; i++)
                trim.Segment(points[i - 1], points[i], 0.00125f, -0.0045f);
        }
        trim.Segment(new Vector2(0.1935f, 0.009f), new Vector2(0.2095f, 0.009f), 0.00125f, -0.0045f);
        frames.Mount(board, "WyvernMfdBezels", frame);
        screens.Mount(board, "WyvernMfdGlass", glass);
        keyCaps.Mount(board, "WyvernKeyCaps", keys);
        trim.Mount(board, "WyvernInstrumentLegends", marks);

        // The 1024×512 Ifrit texture places its 512px-square Radar rect at x=32..544.
        // Sample it with equal texel density on both axes; retain the stock renderer and its live material.
        const float radarHalfSize = 0.102f;
        var radar = PanelFace("WyvernRadarScope", new[]
        {
            new Vector2(-radarHalfSize, -radarHalfSize), new Vector2(-radarHalfSize, radarHalfSize),
            new Vector2(radarHalfSize, radarHalfSize), new Vector2(radarHalfSize, -radarHalfSize)
        });
        radar.uv = radar.uv.Select(uv => new Vector2((32f + uv.x * 512f) / 1024f, uv.y)).ToArray();
        radar.RecalculateTangents();
        tactical.SetParent(board, false);
        tactical.localPosition = new Vector3(0f, 0.001f, -0.004f);
        tactical.localRotation = Quaternion.identity;
        tactical.localScale = Vector3.one;
        tactical.GetComponent<MeshFilter>().sharedMesh = StoreAsset(radar, VisualAssets + "/WyvernRadarScope.asset");

        MountCockpitText(board, Bindings.FlightReadout, -0.270f, 0.008f);
        MountCockpitText(board, Bindings.StatusReadout, 0.131f, 0.008f);
        MountCockpitText(board, Bindings.CockpitLegend, -0.049f, 0.132f);
        MountCockpitText(board, Bindings.CockpitAnnunciator, -0.081f, 0.185f);
        MountCockpitText(board, Bindings.PortRpmLegend, -0.263f, 0.092f);
        MountCockpitText(board, Bindings.StarboardRpmLegend, -0.183f, 0.092f);
        FitLowerControlPanel(board, shell, frame, keys, marks);
        FitSideConsoles(root.transform, cockpit, shell, frame, keys, marks);
    }

    private static void MountCockpitText(Transform board, string name, float x, float y)
    {
        var anchor = new GameObject(name) { layer = board.gameObject.layer }.transform;
        anchor.SetParent(board, false);
        anchor.localPosition = new Vector3(x, y, -0.007f);
    }

    private sealed class CockpitFaces
    {
        private readonly List<Vector3> vertices = new List<Vector3>();
        private readonly List<int> triangles = new List<int>();

        internal void Polygon(Vector2[] outline, float z)
        {
            var first = vertices.Count;
            vertices.AddRange(outline.Select(point => new Vector3(point.x, point.y, z)));
            for (var i = 1; i < outline.Length - 1; i++)
                triangles.AddRange(new[] { first, first + i, first + i + 1 });
        }

        internal void Rectangle(Rect rect, float z)
        {
            Polygon(Corners(rect), z);
        }

        internal static Vector2[] Corners(Rect rect) => new[]
        {
            rect.min, new Vector2(rect.xMin, rect.yMax), rect.max, new Vector2(rect.xMax, rect.yMin)
        };

        internal static Vector2[] Round(Vector2 center, float radius, int sides) =>
            Enumerable.Range(0, sides).Select(i =>
            {
                var angle = -i * Mathf.PI * 2f / sides;
                return center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
            }).ToArray();

        internal void Circle(Vector2 center, float radius, float z) => Polygon(Round(center, radius, 36), z);

        internal void Raised(Vector2[] outline, float baseDepth, float faceDepth, float bevel)
        {
            var center = outline.Aggregate(Vector2.zero, (sum, point) => sum + point) / outline.Length;
            var face = outline.Select(point => Vector2.MoveTowards(point, center, bevel)).ToArray();
            Polygon(face, faceDepth);
            for (var i = 0; i < outline.Length; i++)
            {
                var next = (i + 1) % outline.Length;
                AddQuad(outline[i], outline[next], baseDepth, outline[next], outline[i], faceDepth + bevel);
                AddQuad(outline[i], outline[next], faceDepth + bevel, face[next], face[i], faceDepth);
            }
        }

        internal void Recess(Rect outside, Rect inside, float baseDepth, float faceDepth, float bevel)
        {
            var outer = Corners(outside);
            var rim = Corners(Rect.MinMaxRect(outside.xMin + bevel, outside.yMin + bevel,
                outside.xMax - bevel, outside.yMax - bevel));
            var opening = Corners(inside);
            for (var i = 0; i < outer.Length; i++)
            {
                var next = (i + 1) % outer.Length;
                AddQuad(outer[i], outer[next], baseDepth, rim[next], rim[i], faceDepth);
                AddQuad(rim[i], rim[next], faceDepth, opening[next], opening[i], faceDepth);
                AddQuad(opening[i], opening[next], faceDepth, opening[next], opening[i], baseDepth);
            }
        }

        private void AddQuad(Vector2 a, Vector2 b, float near, Vector2 c, Vector2 d, float far)
        {
            var first = vertices.Count;
            vertices.AddRange(new[] { new Vector3(a.x, a.y, near), new Vector3(b.x, b.y, near),
                new Vector3(c.x, c.y, far), new Vector3(d.x, d.y, far) });
            triangles.AddRange(new[] { first, first + 1, first + 2, first, first + 2, first + 3 });
        }

        internal void Segment(Vector2 from, Vector2 to, float width, float z)
        {
            var axis = (to - from).normalized;
            var offset = new Vector2(-axis.y, axis.x) * (width * 0.5f);
            Polygon(new[] { from - offset, from + offset, to + offset, to - offset }, z);
        }

        internal Transform Mount(Transform board, string name, Material material)
        {
            var mesh = new Mesh { name = name, vertices = vertices.ToArray(), triangles = triangles.ToArray() };
            mesh.uv = vertices.Select(p => new Vector2(p.x + 0.5f, p.y + 0.5f)).ToArray();
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            var surface = new GameObject(name) { layer = board.gameObject.layer }.transform;
            surface.SetParent(board, false);
            AddPresentationSurface(surface, StoreAsset(mesh, $"{VisualAssets}/{name}.asset"), material);
            return surface;
        }
    }
}
