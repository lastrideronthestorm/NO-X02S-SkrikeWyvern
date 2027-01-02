using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

namespace Wyvern
{
    internal sealed partial class WyvernPresentation
    {
        private static readonly System.Reflection.FieldInfo NozzleAfterburners =
            AccessTools.Field(typeof(JetNozzle), "afterburners");
        private static readonly System.Reflection.FieldInfo AfterburnerAmount =
            AccessTools.Field(NozzleAfterburners.FieldType.GetElementType(), "afterburnerAmount");
        private static readonly AccessTools.FieldRef<Turbojet, bool> EngineOperable =
            AccessTools.FieldRefAccess<Turbojet, bool>("operable");
        private static readonly AccessTools.FieldRef<NavLights, bool> LightsOn =
            AccessTools.FieldRefAccess<NavLights, bool>("isOn");
        private static readonly AccessTools.FieldRef<TargetCam, Camera> TargetCamCamera =
            AccessTools.FieldRefAccess<TargetCam, Camera>("cam");
        private static readonly AccessTools.FieldRef<TargetCam, bool> TargetCamIrMode =
            AccessTools.FieldRefAccess<TargetCam, bool>("IRMode");
        private static readonly int EmissiveColor = Shader.PropertyToID("_EmissionColor");
        private static readonly int EmissionMapProp = Shader.PropertyToID("_EmissionMap");
        private static readonly int BaseColorFactor = Shader.PropertyToID("baseColorFactor");
        private static readonly int BaseColorTexture = Shader.PropertyToID("baseColorTexture");
        private static readonly int BaseMapSt = Shader.PropertyToID("_BaseMap_ST");
        private static readonly int EmissionMapSt = Shader.PropertyToID("_EmissionMap_ST");
        private static readonly Quaternion Ac7PanelTilt = Quaternion.Euler(12f, 0f, 0f);
        private static readonly Color SlimeOn = new Color(0.55f, 1.35f, 0.45f);
        private static readonly Color TargetCamIrEmission = new Color(0.52f, 0.56f, 0.53f, 1f);
        private static readonly Color TargetCamOpticalEmission = new Color(0.80f, 0.80f, 0.80f, 1f);
        private const float RadarEmissionScale = 1.25f;
        private static readonly Color[] LiveryTints =
        {
            Color.white,                             // 0: Sol 1 / Mihaly (default Strike Wyvern)
            new Color(0.70f, 0.78f, 0.88f, 1f),      // 1: Osea Low-Vis Tactical
            new Color(0.44f, 0.48f, 0.56f, 1f),      // 2: Erusea Naval / Night Ops
            new Color(0.92f, 0.85f, 0.72f, 1f),      // 3: Arid Strike
        };

        private static Mesh alarmLampsLeftMesh;
        private static Mesh alarmBarRightMesh;
        private static Material alarmFallbackMaterial;
        private static Material backlitCockpitMaterial;
        private static Texture2D backlitCockpitEmission;
        private static Material reflectiveScopeMaterial;
        private readonly Aircraft aircraft;
        private readonly Burner left;
        private readonly Burner right;
        private readonly TextMesh flight;
        private readonly TextMesh status;
        private readonly TextMesh annunciator;
        private readonly IntegratedReadouts integrated;
        private readonly Transform portRpmNeedle;
        private readonly Transform starboardRpmNeedle;
        private readonly Transform ac7Root;
        private readonly Transform adiMain;
        private readonly Transform adiStandby;
        private readonly Transform adiRollMain;
        private readonly Transform adiRollStandby;
        private readonly Renderer adiMainRenderer;
        private readonly Renderer adiStandbyRenderer;
        private readonly Transform compassMain;
        private readonly Transform compassStandby;
        private readonly Transform[] compassMainDigits;
        private readonly Transform[] compassStandbyDigits;
        private readonly Transform speedNeedle;
        private readonly Transform alt100Needle;
        private readonly Transform alt1000Needle;
        private readonly Transform aoaNeedle;
        private readonly Transform vsiNeedle;
        private readonly Transform[] tachLeft;
        private readonly Transform[] tachRight;
        private readonly GameObject swpEml;
        private readonly GameObject swpAam;
        private readonly GameObject swpAgm;
        private readonly MaterialPropertyBlock adiBlock = new MaterialPropertyBlock();
        private readonly NavLights navLights;
        private readonly Renderer strobe;
        private readonly Renderer[] slimeLights;
        private readonly LiveryTarget[] liveryTargets;
        private readonly Renderer scopeRenderer;
        private readonly Color scopeBaseEmission;
        private readonly bool hasScopeEmission;
        private readonly GameObject radarTitleObj;
        private readonly GameObject targetCamScreenObj;
        private readonly Renderer targetCamScreenRenderer;
        private readonly MaterialPropertyBlock slimeBlock = new MaterialPropertyBlock();
        private readonly MaterialPropertyBlock liveryBlock = new MaterialPropertyBlock();
        private readonly MaterialPropertyBlock scopeBlock = new MaterialPropertyBlock();
        private readonly MaterialPropertyBlock targetCamBlock = new MaterialPropertyBlock();
        private Camera panelCamera;
        private RenderTexture originalFeed;
        private float originalAspect;
        private static readonly AccessTools.FieldRef<TargetCam, Camera> TargetCamOverlay =
            AccessTools.FieldRefAccess<TargetCam, Camera>("UICam");
        private Camera panelOverlay;
        private int originalOverlayMask;
        private RenderTexture panelFeed;
        private Texture lastTargetCamTex;
        private bool? lastTargetCamIr;
        private bool? lastFallbackCamActive;
        private bool? lastSlimeOn;
        private int lastLiveryIndex = -1;
        private float nextReadout;

        private WyvernPresentation(Aircraft aircraft, Burner left, Burner right, TextMesh flight, TextMesh status,
            NavLights navLights, Renderer strobe, Renderer[] slimeLights, LiveryTarget[] liveryTargets, Transform board)
        {
            this.aircraft = aircraft;
            this.left = left;
            this.right = right;
            this.flight = flight;
            this.status = status;
            portRpmNeedle = board.Find(Bindings.PortRpmNeedle);
            starboardRpmNeedle = board.Find(Bindings.StarboardRpmNeedle);
            ac7Root = board.Find(Bindings.Ac7CockpitRoot);
            if (ac7Root != null)
            {
                adiMain = ac7Root.Find(Bindings.Ac7AdiMain);
                adiStandby = ac7Root.Find(Bindings.Ac7AdiStandby);
                adiRollMain = ac7Root.Find(Bindings.Ac7AdiRollMain);
                adiRollStandby = ac7Root.Find(Bindings.Ac7AdiRollStandby);
                adiMainRenderer = adiMain != null ? adiMain.GetComponent<Renderer>() : null;
                adiStandbyRenderer = adiStandby != null ? adiStandby.GetComponent<Renderer>() : null;
                compassMain = ac7Root.Find(Bindings.Ac7CompassMain);
                compassStandby = ac7Root.Find(Bindings.Ac7CompassStandby);
                compassMainDigits = CollectDigitChildren(compassMain);
                compassStandbyDigits = CollectDigitChildren(compassStandby);
                speedNeedle = ac7Root.Find(Bindings.Ac7SpeedNeedle);
                alt100Needle = ac7Root.Find(Bindings.Ac7Alt100Needle);
                alt1000Needle = ac7Root.Find(Bindings.Ac7Alt1000Needle);
                aoaNeedle = ac7Root.Find(Bindings.Ac7AoaNeedle);
                vsiNeedle = ac7Root.Find(Bindings.Ac7VsiNeedle);
                tachLeft = CollectTachNeedles(ac7Root, 1);
                tachRight = CollectTachNeedles(ac7Root, 2);
                // Source dial scales and pointer pivots are not yet calibrated.
                // Preserve the dial artwork without displaying invented readings.
                foreach (var needle in new[] { speedNeedle, alt100Needle, alt1000Needle, aoaNeedle, vsiNeedle }
                    .Concat(tachLeft).Concat(tachRight))
                    if (needle != null) needle.gameObject.SetActive(false);
                // Override only emission color, retaining the shared live texture.
                scopeRenderer = board.Find("tacScreen")?.GetComponent<Renderer>();
                if (scopeRenderer != null && scopeRenderer.sharedMaterial != null && scopeRenderer.sharedMaterial.HasProperty(EmissiveColor))
                {
                    hasScopeEmission = true;
                    scopeBaseEmission = scopeRenderer.sharedMaterial.GetColor(EmissiveColor);
                    ApplyReflectiveScopeMaterial(board, scopeRenderer);
                    // The stock emission is 2.0; 1.25 yields 2.5 for day/dusk radar scope visibility.
                    scopeBlock.Clear();
                    scopeBlock.SetColor(EmissiveColor, scopeBaseEmission * RadarEmissionScale);
                    scopeRenderer.SetPropertyBlock(scopeBlock);
                }
                var swpRoot = ac7Root.Find(Bindings.Ac7MfdWeaponOverlay);
                if (swpRoot != null)
                {
                    swpEml = swpRoot.Find(Bindings.Ac7SwpEml)?.gameObject;
                    swpAam = swpRoot.Find(Bindings.Ac7SwpAam)?.gameObject;
                    swpAgm = swpRoot.Find(Bindings.Ac7SwpAgm)?.gameObject;
                }
                annunciator = CreateReadout(board.Find(Bindings.CockpitAnnunciator), "", 0.00072f);
                AttachAlarmLamps(board, aircraft);
                ApplyCockpitButtonBacklight(ac7Root);
                var mfdRoot = board.Find(Bindings.IntegratedMfd);
                if (mfdRoot != null)
                {
                    radarTitleObj = (board.Find("MfdRadarTitle") ?? mfdRoot.Find("MfdRadarTitle"))?.gameObject;
                    integrated = new IntegratedReadouts(board,aircraft);
                    targetCamScreenObj = mfdRoot.Find(Bindings.MfdTargetCamScreen)?.gameObject;
                    targetCamScreenRenderer = targetCamScreenObj != null ? targetCamScreenObj.GetComponent<Renderer>() : null;
                }
                else
                {
                    flight.characterSize = 0.0015f;
                    status.characterSize = 0.00125f;
                    flight.lineSpacing = status.lineSpacing = 1.06f;
                }
            }
            else if (portRpmNeedle != null && starboardRpmNeedle != null)
            {
                flight.characterSize = status.characterSize = 0.00118f;
                flight.lineSpacing = status.lineSpacing = 1.18f;
                CreateReadout(board.Find(Bindings.CockpitLegend), "TACTICAL SCOPE", 0.00105f);
                annunciator = CreateReadout(board.Find(Bindings.CockpitAnnunciator), "", 0.0012f);
                CreateReadout(board.Find(Bindings.PortRpmLegend), "L RPM", 0.00088f);
                CreateReadout(board.Find(Bindings.StarboardRpmLegend), "R RPM", 0.00088f);
            }
            this.navLights = navLights;
            this.strobe = strobe;
            this.slimeLights = slimeLights;
            this.liveryTargets = liveryTargets;
        }

        private static Transform[] CollectDigitChildren(Transform compass)
        {
            if (compass == null)
                return Array.Empty<Transform>();
            var list = new Transform[compass.childCount];
            for (var i = 0; i < compass.childCount; i++)
                list[i] = compass.GetChild(i);
            return list;
        }

        private static Transform[] CollectTachNeedles(Transform root, int startNumber)
        {
            var needles = new Transform[5];
            for (var i = 0; i < 5; i++)
                needles[i] = root.Find($"{Bindings.Ac7TachPrefix}{startNumber + i * 2:00}");
            return needles;
        }

        internal static WyvernPresentation Bind(Aircraft owner, Transform[] nodes, Turbojet[] engines)
        {
            Transform Find(string name) => Array.Find(nodes, node => node.name == name);
            var board = Find(Bindings.CockpitBoard) ?? owner.cockpit?.GetComponentsInChildren<Transform>(true)
                .FirstOrDefault(node => node.name == Bindings.CockpitBoard);
            if (board == null)
                return null; // The companion can still load the Milestone 5 bundle.

            Burner BindBurner(string side)
            {
                var modelSide = side == "L" ? "Port" : "Star";
                var anchor = Find(Bindings.BurnerRing + side);
                var plume = Find(Bindings.BurnerPlume + side)?.GetComponent<Renderer>();
                var nozzle = Find("nozzle_" + side);
                var engine = engines.First(candidate => nozzle.IsChildOf(candidate.transform));
                var stages = (Array)NozzleAfterburners.GetValue(nozzle.GetComponent<JetNozzle>());
                var fan = Find(modelSide + "fan_mat_Wyvern_Engine_0")?.GetComponent<Renderer>();
                var liner = Find(modelSide + "engineInner_mat_Wyvern_Engine_0")?.GetComponent<Renderer>();
                var petalRenderers = nodes
                    .Where(node => (node.name.StartsWith(modelSide + "InsideNozzleBlade", StringComparison.Ordinal) ||
                            node.name.StartsWith(modelSide + "OutsideNozzleFlap", StringComparison.Ordinal)) &&
                        node.name.EndsWith("_mat_Wyvern_Engine_0", StringComparison.Ordinal))
                    .Select(node => node.GetComponent<Renderer>())
                    .Where(renderer => renderer is MeshRenderer)
                    .Distinct()
                    .ToArray();
                var nozzleRing = Find(modelSide + "NozzleRing_mat_Wyvern_Engine_0")?.GetComponent<Renderer>();
                return new Burner(side, engine, anchor, plume, nozzleRing, stages.GetValue(0), fan, liner, petalRenderers);
            }

            var slimeLights = nodes
                .Where(node => node.name.IndexOf("SlimeLight_mat_sevtf_glow", StringComparison.OrdinalIgnoreCase) >= 0)
                .Select(node => node.GetComponent<Renderer>())
                .Where(renderer => renderer != null).ToArray();
            var liveryTargets = nodes
                .Select(node => node.GetComponent<Renderer>())
                .Where(renderer => (renderer is MeshRenderer || renderer is SkinnedMeshRenderer) && renderer.sharedMaterial != null)
                .Select(renderer => new { Renderer = renderer, Slot = ClassifyLiverySlot(renderer.sharedMaterial.name) })
                .Where(entry => entry.Slot.HasValue)
                .Select(entry => new LiveryTarget(entry.Renderer, entry.Slot.Value))
                .ToArray();

            var hasIntegratedMfd = board.Find(Bindings.IntegratedMfd) != null;
            return new WyvernPresentation(owner, BindBurner("L"), BindBurner("R"),
                hasIntegratedMfd ? null : CreateReadout(board.Find(Bindings.FlightReadout)),
                hasIntegratedMfd ? null : CreateReadout(board.Find(Bindings.StatusReadout)),
                owner.GetComponentInChildren<NavLights>(true), Find(Bindings.Strobe)?.GetComponent<Renderer>(),
                slimeLights, liveryTargets, board);
        }

        internal bool LeftFailed => !left.Operable;
        internal bool RightFailed => !right.Operable;

        internal void Update(WyvernWingState wingState, float hookAmount, WyvernDamageVisuals damage)
        {
            var liveryChanged = UpdateLivery();
            left.Update(liveryChanged);
            right.Update(liveryChanged);
            var lightsActive = navLights != null && LightsOn(navLights);
            if (strobe != null)
                strobe.enabled = lightsActive && Mathf.Repeat(Time.time, 1.35f) < 0.075f;
            if (slimeLights != null && slimeLights.Length > 0 && lastSlimeOn != lightsActive)
            {
                lastSlimeOn = lightsActive;
                slimeBlock.SetColor(EmissiveColor, lightsActive ? SlimeOn : Color.black);
                for (var index = 0; index < slimeLights.Length; index++)
                {
                    if (slimeLights[index] != null)
                        slimeLights[index].SetPropertyBlock(slimeBlock);
                }
            }
            UpdateTargetCamDisplay();
            if (ac7Root != null)
                UpdateAc7Instruments();
            integrated?.Wings(wingState, LeftFailed, RightFailed);
            if (Time.unscaledTime < nextReadout)
                return;
            nextReadout = Time.unscaledTime + 0.1f;

            var gear = aircraft.gearState;
            var gearLabel = gear == LandingGear.GearState.LockedExtended ? "DOWN" :
                gear == LandingGear.GearState.LockedRetracted ? "UP" : "TRANSIT";
            string wingLabel;
            if (wingState.LeftJammed && wingState.RightJammed)
                wingLabel = "L+R JAM";
            else if (wingState.LeftJammed)
                wingLabel = "L JAM";
            else if (wingState.RightJammed)
                wingLabel = "R JAM";
            else if (Mathf.Abs(wingState.LeftPos - wingState.RightPos) > 0.08f)
                wingLabel = "ASYM";
            else
            {
                var meanPos = wingState.MeanIntactPos;
                wingLabel = meanPos >= 0.99f ? "SPREAD" : meanPos <= 0.01f ? "FOLDED" : "TRANSIT";
            }
            var hookLabel = hookAmount >= 0.5f ? "DOWN" : "UP";
            var station = aircraft.weaponManager?.currentWeaponStation;
            var selectedName = station?.WeaponInfo == null ? "—" : station.WeaponInfo.shortName;
            var selectedQty = station?.WeaponInfo == null ? "—" : station.Ammo.ToString();
            var caution = damage == null ? "NOMINAL" : damage.GetCaution(left.Operable, right.Operable, wingState);
            var speed = aircraft.speed * 3.6f;
            var fuel = aircraft.GetFuelLevel();
            if (ac7Root != null)
            {
                var heading = Mathf.RoundToInt(Mathf.Repeat(aircraft.transform.eulerAngles.y, 360f)) % 360;
                var altitude = Mathf.Max(0f, (float)aircraft.transform.GlobalPosition().y);
                if (integrated != null)
                    integrated.Update(speed, altitude, aircraft.radarAlt, heading, left.Rpm, right.Rpm, fuel,
                        aircraft.GetInputs().throttle, gearLabel, wingLabel, hookLabel, caution, selectedName, selectedQty, wingState);
                else
                {
                    flight.text = $"FLIGHT\nSPD {speed:F0} km/h\nALT {altitude:F0} m\nAGL {aircraft.radarAlt:F0} m\nHDG {heading:000}\nFUEL {fuel:P0}\nTHR {aircraft.GetInputs().throttle:P0}\n\nENG RPM\nL {left.Rpm:P0}\nR {right.Rpm:P0}";
                    status.text = $"SYSTEMS\nGEAR {gearLabel}\nWING {wingLabel}\nHOOK {hookLabel}\nSEL {ShortDisplayName(selectedName)}\nQTY {selectedQty}";
                }
                if (annunciator != null)
                {
                    annunciator.text = $"HDG {heading:000}   {caution}";
                    annunciator.color = caution == "NOMINAL" ? new Color(0.62f, 0.91f, 0.63f) : new Color(1f, 0.73f, 0.32f);
                }
                UpdateSwpOverlay(station);
                return;
            }
            if (portRpmNeedle != null && starboardRpmNeedle != null)
            {
                portRpmNeedle.localRotation = RpmRotation(left.Rpm);
                starboardRpmNeedle.localRotation = RpmRotation(right.Rpm);
                flight.text = $"SPD   {speed:F0} km/h\nAGL   {aircraft.radarAlt:F0} m\nFUEL  {fuel:P0}\nL RPM {left.Rpm:P0}\nR RPM {right.Rpm:P0}";
                status.text = $"GEAR  {gearLabel}\nWING  {wingLabel}\nHOOK  {hookLabel}\nQTY   {selectedQty}\n{FitDisplayName(selectedName)}";
                var heading = Mathf.RoundToInt(Mathf.Repeat(aircraft.transform.eulerAngles.y, 360f)) % 360;
                annunciator.text = $"HDG {heading:000}   {caution}";
                annunciator.color = caution == "NOMINAL" ? new Color(0.62f, 0.91f, 0.63f) : new Color(1f, 0.73f, 0.32f);
                return;
            }
            flight.text = $"FLIGHT\n\nSPD  {speed:F0} km/h\nRAD  {aircraft.radarAlt:F0} m\nFUEL  {fuel:P0}\nL RPM  {left.Rpm:P0}\nR RPM  {right.Rpm:P0}";
            status.text = $"X-02S SYSTEMS\n\nGEAR  {gearLabel}\nWING  {wingLabel}\nSEL  {selectedName}\nQTY  {selectedQty}\nHOOK  {hookLabel}\nSTAT  {caution}";
        }

        private void UpdateAc7Instruments()
        {
            var attitude = (aircraft.cockpit != null && aircraft.cockpit.IsDetached()) ? aircraft.cockpit.transform : aircraft.transform;
            var pitchDeg = Mathf.Asin(Mathf.Clamp(attitude.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
            var bankDeg = Mathf.Atan2(-attitude.right.y, attitude.up.y) * Mathf.Rad2Deg;
            var headingDeg = Mathf.Repeat(attitude.eulerAngles.y, 360f);

            var adiRot = Ac7PanelTilt * Quaternion.Euler(0f, 0f, bankDeg);
            if (adiMain != null) adiMain.localRotation = adiRot;
            if (adiStandby != null) adiStandby.localRotation = adiRot;
            if (adiRollMain != null) adiRollMain.localRotation = adiRot;
            if (adiRollStandby != null) adiRollStandby.localRotation = adiRot;
            var adiTextureTransform = new Vector4(1f, 1f, 0f, Mathf.Clamp(pitchDeg / 90f, -1f, 1f) * 0.23f);
            adiBlock.SetVector(BaseMapSt, adiTextureTransform);
            adiBlock.SetVector(EmissionMapSt, adiTextureTransform);
            if (adiMainRenderer != null) adiMainRenderer.SetPropertyBlock(adiBlock);
            if (adiStandbyRenderer != null) adiStandbyRenderer.SetPropertyBlock(adiBlock);

            var compassZ = headingDeg - 90f;
            var compassRot = Ac7PanelTilt * Quaternion.Euler(0f, 0f, compassZ);
            var counterRot = Quaternion.Euler(0f, 0f, -compassZ);
            if (compassMain != null) compassMain.localRotation = compassRot;
            if (compassStandby != null) compassStandby.localRotation = compassRot;
            for (var i = 0; i < compassMainDigits.Length; i++)
                compassMainDigits[i].localRotation = counterRot;
            for (var i = 0; i < compassStandbyDigits.Length; i++)
                compassStandbyDigits[i].localRotation = counterRot;

        }

        private void UpdateSwpOverlay(WeaponStation station)
        {
            if (swpEml == null && swpAam == null && swpAgm == null)
                return;
            var info = station?.WeaponInfo;
            var showEml = false;
            var showAam = false;
            var showAgm = false;

            if (info != null && info.shortName == Bindings.RailgunShortName)
            {
                showEml = true;
            }
            else if (info != null && !info.gun)
            {
                var label = (info.shortName + " " + info.weaponName).ToUpperInvariant();
                if (label.Contains("AAM") || label.Contains("IRM") || label.Contains("ASR") ||
                    label.Contains("MRM") || label.Contains("SCYTHE"))
                    showAam = true;
                else
                    showAgm = true;
            }
            else if (aircraft.weaponStations != null &&
                aircraft.weaponStations.Any(s => s?.WeaponInfo != null && s.WeaponInfo.shortName == Bindings.RailgunShortName))
            {
                showEml = true;
            }

            if (swpEml != null && swpEml.activeSelf != showEml) swpEml.SetActive(showEml);
            if (swpAam != null && swpAam.activeSelf != showAam) swpAam.SetActive(showAam);
            if (swpAgm != null && swpAgm.activeSelf != showAgm) swpAgm.SetActive(showAgm);
        }

        private static Quaternion RpmRotation(float ratio) =>
            Quaternion.Euler(0f, 0f, Mathf.Lerp(225f, -45f, Mathf.Clamp01(ratio)));

        private static string ShortDisplayName(string name) => name.Length <= 10 ? name : name.Substring(0, 10);

        private static string FitDisplayName(string name) =>
            name.Length <= 21 ? name : name.Substring(0, 20) + "…";

        internal void ReleasePanelFeed()
        {
            if (panelFeed == null)
                return;
            if (panelCamera != null)
            {
                if (panelCamera.targetTexture == panelFeed) panelCamera.targetTexture = originalFeed;
                panelCamera.aspect = originalAspect;
                panelCamera.ResetProjectionMatrix();
            }
            if (panelOverlay != null)
                panelOverlay.cullingMask = originalOverlayMask;
            panelOverlay = null;
            panelCamera = null;
            originalFeed = null;
            panelFeed.Release();
            UnityEngine.Object.Destroy(panelFeed);
            panelFeed = null;
        }

        private void FramePanelFeed(Camera camera, Camera overlay)
        {
            // Retain the native optical/IR processing but project directly onto the Wyvern glass.
            if (panelCamera != camera || panelOverlay != overlay || camera.targetTexture != panelFeed)
            {
                ReleasePanelFeed();
                panelCamera = camera;
                originalFeed = camera.targetTexture;
                originalAspect = Mathf.Max(.01f, camera.aspect);
                var descriptor = originalFeed.descriptor;
                // Inner glass measures 163.8 x 199 mm, with no text bands.
                descriptor.width = 819;
                descriptor.height = 995;
                // The wide stock labels extend beyond the portrait glass.
                panelOverlay = overlay;
                if (overlay != null)
                {
                    originalOverlayMask = overlay.cullingMask;
                    overlay.cullingMask = 0;
                }
                panelFeed = new RenderTexture(descriptor) { name = "Wyvern tactical display" };
                camera.targetTexture = panelFeed;
                lastTargetCamTex = null;
            }
            // Keep the full horizontal view as the panel gets taller. Leave the game's
            // fieldOfView value available to its zoom interpolation on the next frame.
            camera.aspect = (float)panelFeed.width / panelFeed.height;
            camera.ResetProjectionMatrix();
            var projection = camera.projectionMatrix;
            float fit = Mathf.Min(1f, camera.aspect / originalAspect);
            projection.m00 *= fit;
            projection.m11 *= fit;
            camera.projectionMatrix = projection;
        }

        private void UpdateTargetCamDisplay()
        {
            if (targetCamScreenRenderer == null && !hasScopeEmission)
                return;

            var tc = aircraft != null ? aircraft.targetCam : null;
            var cam = tc != null ? TargetCamCamera(tc) : null;
            var camFeedActive = cam != null && cam.isActiveAndEnabled && cam.targetTexture != null;
            var inCockpit = scopeRenderer == null || scopeRenderer.enabled;
            var irMode = tc != null && TargetCamIrMode(tc);

            if (targetCamScreenObj != null && targetCamScreenRenderer != null)
            {
                var showFullTargetCam = camFeedActive && inCockpit;
                if (targetCamScreenObj.activeSelf != showFullTargetCam)
                    targetCamScreenObj.SetActive(showFullTargetCam);
                if (radarTitleObj != null && radarTitleObj.activeSelf == camFeedActive)
                    radarTitleObj.SetActive(!camFeedActive);
                if (scopeRenderer != null && scopeRenderer.forceRenderingOff != camFeedActive)
                    scopeRenderer.forceRenderingOff = camFeedActive;

                if (showFullTargetCam)
                {
                    FramePanelFeed(cam, TargetCamOverlay(tc));
                    var tex = panelFeed;
                    if (tex != lastTargetCamTex || lastTargetCamIr != irMode)
                    {
                        lastTargetCamTex = tex;
                        lastTargetCamIr = irMode;
                        targetCamBlock.Clear();
                        if (tex != null)
                            targetCamBlock.SetTexture(EmissionMapProp, tex);
                        targetCamBlock.SetColor(EmissiveColor, irMode ? TargetCamIrEmission : TargetCamOpticalEmission);
                        targetCamScreenRenderer.SetPropertyBlock(targetCamBlock);
                    }
                }
                else
                {
                    ReleasePanelFeed();
                    lastTargetCamTex = null;
                    lastTargetCamIr = null;
                }
                return;
            }

            if (hasScopeEmission && scopeRenderer != null &&
                (lastFallbackCamActive != camFeedActive || (camFeedActive && lastTargetCamIr != irMode)))
            {
                lastFallbackCamActive = camFeedActive;
                lastTargetCamIr = camFeedActive ? irMode : (bool?)null;
                var emission = camFeedActive
                    ? (irMode ? TargetCamIrEmission : TargetCamOpticalEmission)
                    : scopeBaseEmission * RadarEmissionScale;
                scopeBlock.Clear();
                scopeBlock.SetColor(EmissiveColor, emission);
                scopeRenderer.SetPropertyBlock(scopeBlock);
            }
        }

        private bool UpdateLivery()
        {
            if (liveryTargets == null || liveryTargets.Length == 0)
                return false;
            var index = Mathf.Max(0, aircraft.NetworkLiveryKey.Index);
            if (index == lastLiveryIndex)
                return false;
            lastLiveryIndex = index;

            if (WyvernLiveryLoader.TryGetPack(index, out var pack))
            {
                for (var i = 0; i < liveryTargets.Length; i++)
                {
                    var target = liveryTargets[i];
                    if (target.Renderer == null)
                        continue;
                    var tex = pack.TextureFor(target.Slot);
                    var tint = pack.TintFor(target.Slot);
                    liveryBlock.Clear();
                    if (tex != null)
                        liveryBlock.SetTexture(target.TextureProperty, tex);
                    liveryBlock.SetColor(target.ColorProperty, tint);
                    target.Renderer.SetPropertyBlock(liveryBlock);
                }
                return true;
            }

            var presetTint = LiveryTints[index % LiveryTints.Length];
            for (var i = 0; i < liveryTargets.Length; i++)
            {
                var target = liveryTargets[i];
                if (target.Renderer == null)
                    continue;
                if (target.Slot == WyvernMaterialSlot.Ext1 || target.Slot == WyvernMaterialSlot.Ext2 || target.Slot == WyvernMaterialSlot.Ext3)
                {
                    liveryBlock.Clear();
                    liveryBlock.SetColor(target.ColorProperty, presetTint);
                    target.Renderer.SetPropertyBlock(liveryBlock);
                }
                else
                {
                    target.Renderer.SetPropertyBlock(null);
                }
            }
            return true;
        }

        private static WyvernMaterialSlot? ClassifyLiverySlot(string materialName)
        {
            if (materialName.StartsWith("mat_Wyvern_ext1", StringComparison.Ordinal))
                return WyvernMaterialSlot.Ext1;
            if (materialName.StartsWith("mat_Wyvern_ext2", StringComparison.Ordinal))
                return WyvernMaterialSlot.Ext2;
            if (materialName.StartsWith("mat_Wyvern_ext3", StringComparison.Ordinal))
                return WyvernMaterialSlot.Ext3;
            if (materialName.StartsWith("mat_Wyvern_Engine", StringComparison.Ordinal))
                return WyvernMaterialSlot.Engine;
            return null;
        }

        private readonly struct LiveryTarget
        {
            internal readonly Renderer Renderer;
            internal readonly WyvernMaterialSlot Slot;
            internal readonly int TextureProperty;
            internal readonly int ColorProperty;

            internal LiveryTarget(Renderer renderer, WyvernMaterialSlot slot)
            {
                Renderer = renderer;
                Slot = slot;
                var urp = renderer.sharedMaterial.HasProperty("_BaseMap");
                TextureProperty = urp ? Shader.PropertyToID("_BaseMap") : BaseColorTexture;
                ColorProperty = urp ? Shader.PropertyToID("_BaseColor") : BaseColorFactor;
            }
        }

        private static void EnsureAlarmMeshes()
        {
            var right = Vector3.right;
            var up = Ac7PanelTilt * Vector3.up;
            var normal = Ac7PanelTilt * Vector3.back;
            const float proudOffset = 0.00035f;

            if (alarmLampsLeftMesh == null)
            {
                var centers = new[]
                {
                    new Vector3(-0.18439f, 0.19084f, -0.05894f), // top-left
                    new Vector3(-0.17060f, 0.19084f, -0.05894f), // top-right
                    new Vector3(-0.19817f, 0.17452f, -0.06241f), // bottom-left
                    new Vector3(-0.18439f, 0.17452f, -0.06241f), // bottom-mid
                    new Vector3(-0.17060f, 0.17452f, -0.06241f), // bottom-right
                };
                const int segments = 24;
                const float radius = 0.00315f;
                var vertices = new List<Vector3>(centers.Length * (segments + 1));
                var normals = new List<Vector3>(centers.Length * (segments + 1));
                var triangles = new List<int>(centers.Length * segments * 3);

                for (var c = 0; c < centers.Length; c++)
                {
                    var center = centers[c] + normal * proudOffset;
                    var centerIdx = vertices.Count;
                    vertices.Add(center);
                    normals.Add(normal);
                    for (var s = 0; s < segments; s++)
                    {
                        var angle = 2f * Mathf.PI * s / segments;
                        vertices.Add(center + (right * Mathf.Cos(angle) + up * Mathf.Sin(angle)) * radius);
                        normals.Add(normal);
                    }
                    for (var s = 0; s < segments; s++)
                    {
                        var currIdx = centerIdx + 1 + s;
                        var nextIdx = centerIdx + 1 + ((s + 1) % segments);
                        // Clockwise viewed from pilot so Cross(next - center, curr - center) faces +normal.
                        triangles.Add(centerIdx);
                        triangles.Add(nextIdx);
                        triangles.Add(currIdx);
                    }
                }

                alarmLampsLeftMesh = new Mesh { name = Bindings.AlarmLampsLeft, hideFlags = HideFlags.HideAndDontSave };
                alarmLampsLeftMesh.SetVertices(vertices);
                alarmLampsLeftMesh.SetNormals(normals);
                alarmLampsLeftMesh.SetTriangles(triangles, 0);
                alarmLampsLeftMesh.RecalculateBounds();
            }

            if (alarmBarRightMesh == null)
            {
                var center = new Vector3(0.189955f, 0.179365f, -0.058165f) + normal * proudOffset;
                const float halfW = 0.011875f;
                const float halfH = 0.00480f;
                var vertices = new[]
                {
                    center - right * halfW - up * halfH, // bl
                    center - right * halfW + up * halfH, // tl
                    center + right * halfW + up * halfH, // tr
                    center + right * halfW - up * halfH, // br
                };
                var normals = new[] { normal, normal, normal, normal };
                // Clockwise viewed from pilot so Cross(tl - bl, tr - bl) faces +normal.
                var triangles = new[] { 0, 1, 2, 0, 2, 3 };

                alarmBarRightMesh = new Mesh { name = Bindings.AlarmBarRight, hideFlags = HideFlags.HideAndDontSave };
                alarmBarRightMesh.SetVertices(vertices);
                alarmBarRightMesh.SetNormals(normals);
                alarmBarRightMesh.SetTriangles(triangles, 0);
                alarmBarRightMesh.RecalculateBounds();
            }
        }

        private static Material ResolveAlarmMaterial(Transform board, Aircraft aircraft)
        {
            var stock = WyvernAudio035.GetMissileWarningMaterial(aircraft);
            if (stock != null)
                return stock;
            if (alarmFallbackMaterial != null)
                return alarmFallbackMaterial;
            var source = board.Find(Bindings.IntegratedMfd)?.Find("FuelBar")?.GetComponent<Renderer>()?.sharedMaterial;
            if (source == null)
                return null;
            alarmFallbackMaterial = new Material(source)
            {
                name = "WyvernAlarmFallback",
                hideFlags = HideFlags.HideAndDontSave,
            };
            alarmFallbackMaterial.SetColor("_BaseColor", new Color(0.28f, 0.02f, 0.01f, 1f));
            alarmFallbackMaterial.SetColor(EmissiveColor, new Color(18f, 0.25f, 0.05f, 1f));
            alarmFallbackMaterial.EnableKeyword("_EMISSION");
            return alarmFallbackMaterial;
        }

        private static void AttachAlarmLamps(Transform board, Aircraft aircraft)
        {
            EnsureAlarmMeshes();
            var material = ResolveAlarmMaterial(board, aircraft);

            Renderer EnsureLamp(string name, Mesh mesh)
            {
                var node = board.Find(name);
                if (node == null)
                {
                    var go = new GameObject(name) { layer = board.gameObject.layer };
                    node = go.transform;
                    node.SetParent(board, false);
                }
                else
                {
                    node.gameObject.layer = board.gameObject.layer;
                }
                node.localPosition = Vector3.zero;
                node.localRotation = Quaternion.identity;
                node.localScale = Vector3.one;

                var filter = node.GetComponent<MeshFilter>() ?? node.gameObject.AddComponent<MeshFilter>();
                filter.sharedMesh = mesh;
                var renderer = node.GetComponent<MeshRenderer>() ?? node.gameObject.AddComponent<MeshRenderer>();
                if (material != null)
                    renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                renderer.lightProbeUsage = LightProbeUsage.Off;
                renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
                renderer.enabled = false;
                return renderer;
            }

            var leftRenderer = EnsureLamp(Bindings.AlarmLampsLeft, alarmLampsLeftMesh);
            var rightRenderer = EnsureLamp(Bindings.AlarmBarRight, alarmBarRightMesh);
            WyvernAudio035.BindMissileWarningLamps(aircraft, leftRenderer, rightRenderer);
        }

        private static void ApplyReflectiveScopeMaterial(Transform board, Renderer scope)
        {
            var stockMat = scope.sharedMaterial;
            if (stockMat == null)
                return;
            var emissionMap = stockMat.HasProperty(EmissionMapProp) ? stockMat.GetTexture(EmissionMapProp) : null;

            if (reflectiveScopeMaterial == null ||
                (emissionMap != null && reflectiveScopeMaterial.GetTexture(EmissionMapProp) != emissionMap))
            {
                // Pure additive emissive using the game's compiled transparent variant so
                // WyvernMfdFace's continuous glass reflection shows seamlessly through the radar.
                reflectiveScopeMaterial = new Material(stockMat)
                {
                    name = "WyvernReflectiveTacScreen",
                    hideFlags = HideFlags.HideAndDontSave,
                };
                reflectiveScopeMaterial.SetColor("_BaseColor", new Color(0f, 0f, 0f, 0f));
                reflectiveScopeMaterial.SetFloat("_Surface", 1f);
                reflectiveScopeMaterial.SetFloat("_Blend", 2f);
                reflectiveScopeMaterial.SetFloat("_SrcBlend", (float)BlendMode.One);
                reflectiveScopeMaterial.SetFloat("_DstBlend", (float)BlendMode.One);
                reflectiveScopeMaterial.SetFloat("_ZWrite", 0f);
                reflectiveScopeMaterial.SetFloat("_Cull", (float)CullMode.Back);
                reflectiveScopeMaterial.SetFloat("_SpecularHighlights", 0f);
                reflectiveScopeMaterial.SetFloat("_EnvironmentReflections", 0f);
                reflectiveScopeMaterial.SetOverrideTag("RenderType", "Transparent");
                reflectiveScopeMaterial.renderQueue = (int)RenderQueue.Transparent + 4;
                reflectiveScopeMaterial.EnableKeyword("_EMISSION");
                reflectiveScopeMaterial.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                reflectiveScopeMaterial.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
                reflectiveScopeMaterial.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
                reflectiveScopeMaterial.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            }

            scope.sharedMaterial = reflectiveScopeMaterial;
            scope.shadowCastingMode = ShadowCastingMode.Off;
            scope.receiveShadows = false;
            scope.lightProbeUsage = LightProbeUsage.Off;
            scope.reflectionProbeUsage = ReflectionProbeUsage.Off;
        }

        private static void ApplyCockpitButtonBacklight(Transform ac7Root)
        {
            var cockpitRenderer = ac7Root.GetComponent<Renderer>();
            var cockpitFilter = ac7Root.GetComponent<MeshFilter>();
            if (cockpitRenderer == null || cockpitFilter == null || cockpitFilter.sharedMesh == null ||
                cockpitRenderer.sharedMaterial == null)
                return;
            var sourceMat = cockpitRenderer.sharedMaterial;
            if (!sourceMat.HasProperty(EmissionMapProp))
                return;
            var srcTex = sourceMat.GetTexture(EmissionMapProp);
            if (srcTex == null)
                return;

            if (backlitCockpitMaterial == null || backlitCockpitEmission == null)
            {
                var w = srcTex.width;
                var h = srcTex.height;
                var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                var prevRt = RenderTexture.active;
                Color32[] srcPixels;
                var readTex = new Texture2D(w, h, TextureFormat.RGBA32, false, false);
                try
                {
                    Graphics.Blit(srcTex, rt);
                    RenderTexture.active = rt;
                    readTex.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
                    srcPixels = readTex.GetPixels32();
                }
                finally
                {
                    RenderTexture.active = prevRt;
                    RenderTexture.ReleaseTemporary(rt);
                    UnityEngine.Object.Destroy(readTex);
                }

                // Auto-detect vertical orientation using the LOCK button center (1480, 380 in 4096 top-down coords).
                var sx = Mathf.Clamp(Mathf.RoundToInt(1480f * w / 4096f), 8, w - 9);
                var topDownY = Mathf.Clamp(Mathf.RoundToInt(380f * h / 4096f), 8, h - 9);
                var bottomUpY = Mathf.Clamp(h - 1 - topDownY, 8, h - 9);
                long topSum = 0;
                long botSum = 0;
                for (var dy = -8; dy < 8; dy++)
                {
                    for (var dx = -8; dx < 8; dx++)
                    {
                        topSum += srcPixels[(topDownY + dy) * w + (sx + dx)].g;
                        botSum += srcPixels[(bottomUpY + dy) * w + (sx + dx)].g;
                    }
                }
                var bottomUp = botSum >= topSum;

                var outPixels = new Color32[w * h];
                var rects = new List<RectInt>(53)
                {
                    // Center LOCK-FLIR (6)
                    new RectInt(1450, 347, 1513 - 1450, 411 - 347),
                    new RectInt(1560, 347, 1624 - 1560, 411 - 347),
                    new RectInt(1667, 347, 1731 - 1667, 411 - 347),
                    new RectInt(1776, 347, 1839 - 1776, 411 - 347),
                    new RectInt(1883, 347, 1948 - 1883, 411 - 347),
                    new RectInt(1994, 347, 2057 - 1994, 411 - 347),
                };

                // Upper glareshield HDG-CLM & A/S-DAS (10)
                int[] glareX0 = { 1586, 1751, 1918, 2083, 2250 };
                int[] glareX1 = { 1720, 1885, 2052, 2217, 2384 };
                int[] glareY0 = { 792, 880 };
                int[] glareY1 = { 848, 936 };
                for (var r = 0; r < 2; r++)
                    for (var c = 0; c < 5; c++)
                        rects.Add(new RectInt(glareX0[c], glareY0[r], glareX1[c] - glareX0[c], glareY1[r] - glareY0[r]));

                // Main 9x5 button grid (exact 122px pitch; widen left keypad col 0..3 to 96px for CLR/EXT).
                for (var row = 0; row < 5; row++)
                {
                    for (var col = 0; col < 9; col++)
                    {
                        var isKeypad = col <= 3 && !(col == 1 && row == 4);
                        var isChPwr = col >= 4 && row <= 1;
                        var isRightStack = col >= 7 && row >= 2;
                        if (!isKeypad && !isChPwr && !isRightStack)
                            continue;
                        var rx0 = (isKeypad ? 2351 : 2357) + col * 122;
                        var width = isKeypad ? 96 : 84;
                        var ry0 = 1038 + row * 122;
                        rects.Add(new RectInt(rx0, ry0, width, 84));
                    }
                }

                // Far-left FUEL NAV / SCAN AUTO indicator bars (2)
                rects.Add(new RectInt(1951, 1752, 2164 - 1951, 1800 - 1752));
                rects.Add(new RectInt(1951, 1810, 2164 - 1951, 1857 - 1810));

                var scaleX = w / 4096f;
                var scaleY = h / 4096f;
                for (var i = 0; i < rects.Count; i++)
                {
                    var rect = rects[i];
                    var px0 = Mathf.Clamp(Mathf.RoundToInt(rect.xMin * scaleX), 0, w - 1);
                    var px1 = Mathf.Clamp(Mathf.RoundToInt(rect.xMax * scaleX), 0, w - 1);
                    var ya = Mathf.RoundToInt(rect.yMin * scaleY);
                    var yb = Mathf.RoundToInt(rect.yMax * scaleY);
                    var py0 = Mathf.Clamp(bottomUp ? Mathf.Min(h - 1 - ya, h - 1 - yb) : Mathf.Min(ya, yb), 0, h - 1);
                    var py1 = Mathf.Clamp(bottomUp ? Mathf.Max(h - 1 - ya, h - 1 - yb) : Mathf.Max(ya, yb), 0, h - 1);
                    if (px1 <= px0 || py1 <= py0)
                        continue;

                    var cx = 0.5f * (px0 + px1);
                    var cy = 0.5f * (py0 + py1);
                    var halfW = Mathf.Max(1f, 0.5f * (px1 - px0));
                    var halfH = Mathf.Max(1f, 0.5f * (py1 - py0));

                    for (var y = py0; y <= py1; y++)
                    {
                        var ny = (y - cy) / halfH;
                        var rowOffset = y * w;
                        for (var x = px0; x <= px1; x++)
                        {
                            var nx = (x - cx) / halfW;
                            var edge = Mathf.Max(Mathf.Abs(nx), Mathf.Abs(ny));
                            var radial = Mathf.Clamp01(1f - 0.35f * (nx * nx + ny * ny));
                            var borderFade = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(0.72f, 1f, edge));
                            var capGlow = radial * (0.55f + 0.45f * borderFade);

                            var capR = 78f * capGlow;
                            var capG = 118f * capGlow;
                            var capB = 18f * capGlow;

                            var idx = rowOffset + x;
                            var srcPx = srcPixels[idx];
                            var isWhite = srcPx.b > 70 && Mathf.Abs(srcPx.r - srcPx.g) < 25;
                            float rr, gg, bb;
                            if (isWhite)
                            {
                                var t = Mathf.Clamp01((srcPx.g - 15f) / 155f);
                                rr = Mathf.Lerp(capR, 200f, t);
                                gg = Mathf.Lerp(capG, 215f, t);
                                bb = Mathf.Lerp(capB, 190f, t);
                            }
                            else
                            {
                                var t = Mathf.Clamp01((srcPx.g - 10f) / 105f);
                                rr = Mathf.Lerp(capR, 175f, t);
                                gg = Mathf.Lerp(capG, 240f, t);
                                bb = Mathf.Lerp(capB, 48f, t);
                            }

                            outPixels[idx] = new Color32(
                                (byte)Mathf.Clamp(Mathf.RoundToInt(rr), 0, 255),
                                (byte)Mathf.Clamp(Mathf.RoundToInt(gg), 0, 255),
                                (byte)Mathf.Clamp(Mathf.RoundToInt(bb), 0, 255),
                                255);
                        }
                    }
                }

                var outTex = new Texture2D(w, h, TextureFormat.RGBA32, true, false)
                {
                    name = "WyvernAc7Cockpit_E_Backlit",
                    hideFlags = HideFlags.HideAndDontSave,
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                    anisoLevel = 8,
                };
                outTex.SetPixels32(outPixels);
                outTex.Apply(true, true);
                WyvernFlightPlugin.FlightLog.LogInfo($"[Wyvern backlight] w={w} h={h} bottomUp={bottomUp} topSum={topSum} botSum={botSum} rects={rects.Count}");
                backlitCockpitEmission = outTex;

                // Additive transparent emissive pass using Nuclear Option's compiled shader variant,
                // leaving the opaque WyvernAc7Cockpit normal/metallic-smoothness material untouched.
                backlitCockpitMaterial = new Material(sourceMat.shader)
                {
                    name = "WyvernAc7CockpitGlowMat",
                    hideFlags = HideFlags.HideAndDontSave,
                    renderQueue = (int)RenderQueue.Transparent + 2,
                    globalIlluminationFlags = MaterialGlobalIlluminationFlags.None,
                };
                backlitCockpitMaterial.SetColor("_BaseColor", new Color(0f, 0f, 0f, 0f));
                backlitCockpitMaterial.SetTexture(EmissionMapProp, outTex);
                backlitCockpitMaterial.SetColor(EmissiveColor, new Color(1.6f, 1.6f, 1.6f, 1f));
                backlitCockpitMaterial.SetFloat("_Surface", 1f);
                backlitCockpitMaterial.SetFloat("_Blend", 2f);
                backlitCockpitMaterial.SetFloat("_SrcBlend", (float)BlendMode.One);
                backlitCockpitMaterial.SetFloat("_DstBlend", (float)BlendMode.One);
                backlitCockpitMaterial.SetFloat("_ZWrite", 0f);
                backlitCockpitMaterial.SetFloat("_Cull", (float)CullMode.Back);
                backlitCockpitMaterial.SetFloat("_SpecularHighlights", 0f);
                backlitCockpitMaterial.SetFloat("_EnvironmentReflections", 0f);
                backlitCockpitMaterial.SetOverrideTag("RenderType", "Transparent");
                backlitCockpitMaterial.EnableKeyword("_EMISSION");
                backlitCockpitMaterial.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                backlitCockpitMaterial.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
                backlitCockpitMaterial.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            }

            const string glowName = "WyvernAc7CockpitGlow";
            var glowNode = ac7Root.Find(glowName);
            if (glowNode == null)
            {
                var go = new GameObject(glowName) { layer = ac7Root.gameObject.layer };
                glowNode = go.transform;
                glowNode.SetParent(ac7Root, false);
            }
            else
            {
                glowNode.gameObject.layer = ac7Root.gameObject.layer;
            }
            glowNode.localPosition = Vector3.zero;
            glowNode.localRotation = Quaternion.identity;
            glowNode.localScale = Vector3.one;

            var glowFilter = glowNode.GetComponent<MeshFilter>() ?? glowNode.gameObject.AddComponent<MeshFilter>();
            glowFilter.sharedMesh = cockpitFilter.sharedMesh;
            var glowRenderer = glowNode.GetComponent<MeshRenderer>() ?? glowNode.gameObject.AddComponent<MeshRenderer>();
            glowRenderer.sharedMaterial = backlitCockpitMaterial;
            glowRenderer.shadowCastingMode = ShadowCastingMode.Off;
            glowRenderer.receiveShadows = false;
            glowRenderer.lightProbeUsage = LightProbeUsage.Off;
            glowRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        }

        private static TextMesh CreateReadout(Transform anchor, string value = "", float size = 0.00145f)
        {
            var text = anchor.gameObject.AddComponent<TextMesh>();
            var font = Resources.GetBuiltinResource<Font>("Arial.ttf");
            text.font = font;
            text.GetComponent<MeshRenderer>().sharedMaterial = font.material;
            text.color = new Color(0.46f, 0.92f, 0.58f);
            text.characterSize = size;
            text.fontSize = 72;
            text.lineSpacing = 1.22f;
            text.anchor = TextAnchor.UpperLeft;
            text.text = value;
            return text;
        }

        private sealed class Burner
        {
            // The C11 emission map supplies the hot metal pattern on the actual meshes.
            private static readonly Color FanGlow = new Color(5.8f, 5.2f, 3.4f);
            private static readonly Color LinerGlow = new Color(2.8f, 2.4f, 1.6f);
            private static readonly Color PetalGlow = new Color(0.85f, 0.65f, 0.42f);
            private static readonly Color DryFanGlow = new Color(0.45f, 0.22f, 0.08f);
            private static readonly Color DryLinerGlow = new Color(0.18f, 0.085f, 0.03f);
            private static readonly Color DryPetalGlow = new Color(0.02f, 0.008f, 0.003f);
            private readonly Turbojet engine;
            private readonly Renderer fan, liner, plume, nozzleRing;
            private readonly Renderer[] petals;
            private readonly Light chamberLight;
            private readonly object stage;
            private readonly MaterialPropertyBlock properties = new MaterialPropertyBlock();
            private float combustion, wallHeat, petalHeat, dryHeat;

            internal Burner(string side, Turbojet engine, Transform anchor, Renderer plume, Renderer nozzleRing,
                object stage, Renderer fan, Renderer liner, Renderer[] petals)
            {
                this.engine = engine;
                this.plume = plume;
                this.nozzleRing = nozzleRing;
                this.stage = stage;
                this.fan = fan;
                this.liner = liner;
                this.petals = petals;
                // Cast light from the fan down the inside of the real exhaust tube.
                // Keep the range inside this nacelle and avoid shadow-map passes.
                if (fan != null)
                {
                    var lamp = new GameObject("Wyvern chamber light");
                    lamp.transform.SetParent(fan.transform, false);
                    lamp.transform.position = Vector3.Lerp(fan.bounds.center, anchor.position, 0.22f);
                    chamberLight = lamp.AddComponent<Light>();
                    chamberLight.enabled = false;
                    chamberLight.type = LightType.Point;
                    chamberLight.range = 1.05f;
                    chamberLight.color = new Color(1f, 0.38f, 0.09f);
                    chamberLight.shadows = LightShadows.None;
                }

                // Older exports include a disk on the plume anchor. Never render it.
                var disk = anchor.GetComponent<Renderer>();
                if (disk != null) disk.enabled = false;
                var throat = anchor.Find("Nozzle Throat");
                if (throat != null) throat.gameObject.SetActive(false);
                var haze = anchor.Find("heat_haze_" + side);
                if (haze != null)
                {
                    haze.localPosition = new Vector3(0f, 0f, -1.35f);
                    haze.localScale = new Vector3(0.55f, 0.55f, 0.75f);
                }
                ApplyHeat();
            }

            internal float Rpm => engine == null ? 0f : engine.GetRPMRatio();
            internal bool Operable => engine != null && EngineOperable(engine);

            private void Emit(Renderer target, Color color)
            {
                if (target == null) return;
                target.GetPropertyBlock(properties);
                properties.SetColor(EmissiveColor, color);
                target.SetPropertyBlock(properties);
            }

            private void ApplyHeat()
            {
                var dryWeight = 1f - combustion;
                var dryWallWeight = 1f - wallHeat;
                var dryPetalWeight = 1f - petalHeat;
                if (chamberLight != null)
                {
                    chamberLight.intensity = 16f * combustion + 3f * wallHeat + 0.45f * dryHeat * dryWeight;
                }
                Emit(fan, FanGlow * combustion + DryFanGlow * (dryHeat * dryWeight));
                Emit(liner, LinerGlow * wallHeat + DryLinerGlow * (dryHeat * dryWallWeight));
                var color = PetalGlow * petalHeat + DryPetalGlow * (dryHeat * dryPetalWeight);
                foreach (var petal in petals) Emit(petal, color);
            }

            internal void Update(bool forceApply)
            {
                var running = Operable;
                var intact = nozzleRing == null || !nozzleRing.forceRenderingOff;
                if (plume != null)
                    plume.forceRenderingOff = !running || !intact;
                var target = running ? Mathf.Clamp01((float)AfterburnerAmount.GetValue(stage)) : 0f;
                var dt = Time.deltaTime;
                // Combustion responds first. The liner and petals heat and cool more slowly.
                var previous = new Vector4(combustion, wallHeat, petalHeat, dryHeat);
                combustion = Mathf.MoveTowards(combustion, target, dt * (target > combustion ? 2.8f : 1.8f));
                wallHeat = Mathf.MoveTowards(wallHeat, combustion, dt * (combustion > wallHeat ? 1.65f : 0.95f));
                petalHeat = Mathf.MoveTowards(petalHeat, wallHeat, dt * (wallHeat > petalHeat ? 1.1f : 0.65f));
                var rpm = Rpm;
                var dryTarget = running && rpm > 0.05f
                    ? Mathf.Lerp(0.38f, 1f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.18f, 0.88f, rpm)))
                    : 0f;
                var dryRate = running ? (dryTarget > dryHeat ? 0.55f : 0.40f) : 2.2f;
                dryHeat = Mathf.MoveTowards(dryHeat, dryTarget, dt * dryRate);
                if (forceApply || !previous.Equals(new Vector4(combustion, wallHeat, petalHeat, dryHeat)))
                    ApplyHeat();
                if (chamberLight != null)
                    chamberLight.enabled = intact && fan != null && !fan.forceRenderingOff && chamberLight.intensity > 0.001f;
            }
        }
    }
}
