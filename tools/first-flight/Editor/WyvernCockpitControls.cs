using UnityEngine;

public static partial class WyvernFirstFlight
{
    private static void FitLowerControlPanel(Transform board, Material housing, Material metal,
        Material keys, Material marks)
    {
        // This flat face belongs to the original dash just below the display recess.
        var plate = new CockpitFaces();
        plate.Raised(CockpitFaces.Corners(new Rect(-0.064f, -0.231f, 0.128f, 0.076f)),
            -0.013f, -0.021f, 0.003f);
        plate.Mount(board, "WyvernLowerControlPlate", housing);

        var fittings = new CockpitFaces();
        var controls = new CockpitFaces();
        var indicators = new CockpitFaces();
        foreach (var x in new[] { -0.042f, 0.042f })
        {
            var center = new Vector2(x, -0.194f);
            fittings.Raised(CockpitFaces.Round(center, 0.016f, 20), -0.021f, -0.024f, 0.001f);
            controls.Raised(CockpitFaces.Round(center, 0.011f, 12), -0.024f, -0.036f, 0.002f);
            indicators.Segment(center, center + new Vector2(0.003f, 0.005f), 0.0018f, -0.0362f);
        }
        foreach (var x in new[] { -0.016f, 0f, 0.016f })
        {
            var center = new Vector2(x, -0.198f);
            fittings.Raised(CockpitFaces.Round(center, 0.006f, 10), -0.021f, -0.025f, 0.001f);
            controls.Raised(CockpitFaces.Corners(new Rect(x - 0.002f, center.y - 0.003f, 0.004f, 0.006f)),
                -0.025f, -0.033f, 0.001f);
            indicators.Circle(new Vector2(x, -0.177f), 0.0023f, -0.0213f);
        }
        fittings.Mount(board, "WyvernLowerControlFittings", metal);
        controls.Mount(board, "WyvernLowerControls", keys);
        indicators.Mount(board, "WyvernLowerControlMarkings", marks);
    }

    private static void FitSideConsoles(Transform aircraft, Transform cockpit, Material housing,
        Material metal, Material keys, Material marks)
    {
        var port = FitSideConsole(aircraft, cockpit, -1f, "WyvernPortConsole", housing, metal, keys, marks);
        var starboard = FitSideConsole(aircraft, cockpit, 1f, "WyvernStarboardConsole", housing, metal, keys, marks);
        FitSuppliedControls(port, starboard);
    }

    private static Transform FitSideConsole(Transform aircraft, Transform cockpit, float side,
        string name, Material housing, Material metal, Material keys, Material marks)
    {
        // Use the slope of the host's sloping console shelf at this station. The lower edge of the
        // mounting plate sits in the shelf, and all hardware stays below the sill and inboard of it.
        var normal = new Vector3(-side * 0.27f, 1f, -0.086f).normalized;
        var along = new Vector3(0f, 0.086f, 1f).normalized;
        var mount = AddPresentationNode(cockpit, name,
            aircraft.TransformPoint(new Vector3(side * 0.35f, 0.323f, 6.90f)));
        mount.rotation = aircraft.rotation * Quaternion.LookRotation(-normal, along);

        var panel = new CockpitFaces();
        panel.Raised(new[]
        {
            new Vector2(-0.058f, -0.138f), new Vector2(-0.058f, 0.110f),
            new Vector2(-0.044f, 0.126f), new Vector2(0.044f, 0.126f),
            new Vector2(0.058f, 0.110f), new Vector2(0.058f, -0.138f),
            new Vector2(0.044f, -0.152f), new Vector2(-0.044f, -0.152f)
        }, 0.012f, -0.010f, 0.003f);
        panel.Mount(mount, name + "Plate", housing);

        var fittings = new CockpitFaces();
        var buttons = new CockpitFaces();
        var legends = new CockpitFaces();
        foreach (var x in new[] { -0.046f, 0.046f })
        {
            foreach (var y in new[] { -0.136f, 0.109f })
            {
                fittings.Raised(CockpitFaces.Round(new Vector2(x, y), 0.004f, 8), -0.010f, -0.014f, 0.001f);
                legends.Segment(new Vector2(x - 0.0018f, y), new Vector2(x + 0.0018f, y), 0.0008f, -0.0142f);
            }
        }
        for (var row = 0; row < 3; row++)
        {
            var y = 0.051f + row * 0.020f;
            for (var col = 0; col < 3; col++)
            {
                var x = (col - 1) * 0.025f;
                buttons.Raised(CockpitFaces.Corners(new Rect(x - 0.008f, y - 0.006f, 0.016f, 0.012f)),
                    -0.010f, -0.017f, 0.0017f);
                legends.Segment(new Vector2(x - 0.0025f, y), new Vector2(x + 0.0025f, y), 0.001f, -0.0172f);
            }
        }
        var knob = new Vector2(side * 0.025f, 0.023f);
        fittings.Raised(CockpitFaces.Round(knob, 0.012f, 16), -0.010f, -0.015f, 0.0015f);
        buttons.Raised(CockpitFaces.Round(knob, 0.009f, 12), -0.015f, -0.026f, 0.0015f);
        legends.Segment(knob, knob + new Vector2(0.0035f, 0.0035f), 0.0016f, -0.0262f);

        var toggle = new Vector2(-side * 0.024f, 0.023f);
        fittings.Raised(CockpitFaces.Round(toggle, 0.009f, 12), -0.010f, -0.016f, 0.001f);
        buttons.Raised(CockpitFaces.Corners(new Rect(toggle.x - 0.003f, toggle.y - 0.004f, 0.006f, 0.008f)),
            -0.016f, -0.032f, 0.0015f);
        fittings.Mount(mount, name + "Fittings", metal);
        buttons.Mount(mount, name + "Controls", keys);
        legends.Mount(mount, name + "Markings", marks);
        return mount;
    }
}
