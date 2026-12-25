namespace Wyvern
{
    internal static class Bindings
    {
        internal const string DischargeTip = "WyvernDischargeTip";
        internal const string AircraftId = "X02S_Strike_Wyvern";
        internal const string VisualRoot = "WyvernVisual";
        internal const string GearClip = "WyvernGear";
        internal const string CanopyClip = "WyvernCanopy";
        internal const string WingClipLeft = "WyvernWingtipsL";
        internal const string WingClipRight = "WyvernWingtipsR";
        internal const string NozzleClip = "WyvernNozzles";
        internal const string HookClip = "WyvernHook";
        internal const string BayDoorsClipLeft = "WyvernBayDoorsL";
        internal const string BayDoorsClipRight = "WyvernBayDoorsR";
        internal const string SidePylonsClipLeft = "WyvernSidePylonsL";
        internal const string SidePylonsClipRight = "WyvernSidePylonsR";
        internal const string FlareDoorsClip = "WyvernFlareDoors";
        internal const string GunHatchClip = "WyvernGunHatch";
        internal const string RailgunClip = "WyvernRailgun";
        internal const string RailgunMountKey = "X02S_EML_Railgun";
        internal const string RailgunShortName = "EML";
        internal const string RailgunBayRearCover = "WyvernRailgunBayRearCover";
        internal const string MainBayRackMount = "WyvernMainBayRackMount";
        internal const string MainBayRackBar = "WyvernMainBayRackBar";
        internal const float MainBayReleaseNormalized = 20f / 35f;
        internal const string MainBayMountPrefix = "X02S_MainBay_";
        internal const string SideBayMountPrefix = "X02S_SideBay_";
        internal const string LeftSideBaySet = "Left Side Weapon Bay";
        internal const string RightSideBaySet = "Right Side Weapon Bay";
        internal const string SideBaysSymmetryName = "Side Weapon Bays";
        internal const string StatusDisplayTemplate = "WyvernStatusDisplayTemplate";
        internal const string StatusSpriteBank = "SpriteBank";
        internal const string MfdBody = "WyvernMfdBody";
        internal const string MfdLeftSpread = "WyvernMfdLeftSpread";
        internal const string MfdRightSpread = "WyvernMfdRightSpread";
        internal const string MfdLeftFolded = "WyvernMfdLeftFolded";
        internal const string MfdRightFolded = "WyvernMfdRightFolded";
        internal const string MfdLeftTransit = "WyvernMfdLeftTransit";
        internal const string MfdRightTransit = "WyvernMfdRightTransit";
        internal const string MfdTargetCamScreen = "WyvernTargetCamScreen";
        internal static readonly string[] RailgunWeaponNodes =
        {
            "Railgun_mat_Wyvern_ext3_0",
            "RailgunROT_7",
            "RailgunPowerCable_3",
            "Railgunsight_8",
        };
        internal const string CockpitBoard = "WyvernCockpitBoard";
        internal const string CockpitLegend = "WyvernCockpitLegend";
        internal const string CockpitAnnunciator = "WyvernCockpitAnnunciator";
        internal const string PortRpmLegend = "WyvernPortRpmLegend";
        internal const string StarboardRpmLegend = "WyvernStarboardRpmLegend";
        internal const string PortRpmNeedle = "WyvernPortRpmNeedle";
        internal const string StarboardRpmNeedle = "WyvernStarboardRpmNeedle";
        internal const string IntegratedMfd = "WyvernIntegratedMfd";
        internal const string EngineReadout = "WyvernEngineReadout";
        internal const string ThrottleReadout = "WyvernThrottleReadout";
        internal const string FlightReadout = "WyvernFlightReadout";
        internal const string StatusReadout = "WyvernStatusReadout";
        internal const string Ac7CockpitRoot = "WyvernAc7Cockpit";
        internal const string Ac7AdiMain = "WyvernAdiMain";
        internal const string Ac7AdiStandby = "WyvernAdiStandby";
        internal const string Ac7AdiRollMain = "WyvernAdiRollMain";
        internal const string Ac7AdiRollStandby = "WyvernAdiRollStandby";
        internal const string Ac7CompassMain = "WyvernCompassMain";
        internal const string Ac7CompassStandby = "WyvernCompassStandby";
        internal const string Ac7SpeedNeedle = "WyvernSpeedNeedle";
        internal const string Ac7Alt100Needle = "WyvernAlt100Needle";
        internal const string Ac7Alt1000Needle = "WyvernAlt1000Needle";
        internal const string Ac7AoaNeedle = "WyvernAoaNeedle";
        internal const string Ac7VsiNeedle = "WyvernVsiNeedle";
        internal const string Ac7TachPrefix = "WyvernTach_";
        internal const string Ac7MfdWeaponOverlay = "WyvernMfdWeaponOverlay";
        internal const string Ac7SwpEml = "WyvernSwpEml";
        internal const string Ac7SwpAam = "WyvernSwpAam";
        internal const string Ac7SwpAgm = "WyvernSwpAgm";
        internal const string AlarmLampsLeft = "WyvernAlarmLampsLeft";
        internal const string AlarmBarRight = "WyvernAlarmBarRight";
        internal const string BurnerRing = "WyvernBurnerRing";
        internal const string BurnerPlume = "WyvernBurnerPlume";
        internal const string WingEffectAnchor = "WyvernWingEffect";
        internal const string EjectionOrigin = "WyvernEjectionOrigin";
        internal const string Strobe = "WyvernStrobe";

        internal enum SurfaceRole
        {
            Elevon,
            MainFlap,
            SubFlap,
            Canard,
        }

        internal static readonly SurfaceBinding[] Surfaces =
        {
            new SurfaceBinding("elevatorHinge_L", "PortElevon_52", true, 1f, -1, SurfaceRole.Elevon, 2.025f),
            new SurfaceBinding("elevatorHinge_R", "StarElevon_49", true, 1f, 1, SurfaceRole.Elevon, 2.025f),
            new SurfaceBinding("flap_hinge_L1", "PortFlapMain_34", false, 1f, -1, SurfaceRole.MainFlap, 0f),
            new SurfaceBinding("flap_hinge_R1", "StarFlapMain_62", false, -1f, 1, SurfaceRole.MainFlap, 0f),
            new SurfaceBinding("aileron_hinge_L", "PortFlapSub_32", false, 1f, -1, SurfaceRole.SubFlap, 0f),
            new SurfaceBinding("aileron_hinge_R", "StarFlapSub_60", false, -1f, 1, SurfaceRole.SubFlap, 0f),
            new SurfaceBinding(null, "PortCanardTip_54", true, 1f, -1, SurfaceRole.Canard, -1.112f),
            new SurfaceBinding(null, "StarCanardTip_57", true, 1f, 1, SurfaceRole.Canard, -1.112f),
        };

        internal struct SurfaceBinding
        {
            internal readonly string FlightHinge;
            internal readonly string ModelPivot;
            internal readonly bool ComposesWithWings;
            internal readonly float AngleSign;
            internal readonly int WingSide;
            internal readonly SurfaceRole Role;
            internal readonly float SpindleLocalZ;

            internal SurfaceBinding(string flightHinge, string modelPivot, bool composesWithWings = false,
                float angleSign = 1f, int wingSide = 0, SurfaceRole role = SurfaceRole.Elevon,
                float spindleLocalZ = 0f)
            {
                FlightHinge = flightHinge;
                ModelPivot = modelPivot;
                ComposesWithWings = composesWithWings;
                AngleSign = angleSign;
                WingSide = wingSide;
                Role = role;
                SpindleLocalZ = spindleLocalZ;
            }
        }
    }
}
