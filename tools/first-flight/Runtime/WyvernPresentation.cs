using System;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace Wyvern
{
    internal sealed class WyvernPresentation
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
                var mfdRoot = board.Find(Bindings.IntegratedMfd);
                if (mfdRoot != null)
                {
                    integrated = new IntegratedReadouts(board);
                    radarTitleObj = board.Find("MfdRadarTitle")?.gameObject;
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
                var ring = Find(Bindings.BurnerRing + side).GetComponent<Renderer>();
                var plume = Find(Bindings.BurnerPlume + side)?.GetComponent<Renderer>();
                var nozzle = Find("nozzle_" + side);
                var engine = engines.First(candidate => nozzle.IsChildOf(candidate.transform));
                var stages = (Array)NozzleAfterburners.GetValue(nozzle.GetComponent<JetNozzle>());
                return new Burner(engine, ring, plume, stages.GetValue(0));
            }

            var slimeLights = nodes
                .Where(node => node.name.IndexOf("SlimeLight_mat_sevtf_glow", StringComparison.OrdinalIgnoreCase) >= 0)
                .Select(node => node.GetComponent<Renderer>())
                .Where(renderer => renderer != null).ToArray();
            var liveryTargets = nodes
                .Select(node => node.GetComponent<MeshRenderer>())
                .Where(renderer => renderer != null && renderer.sharedMaterial != null)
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

        internal void Update(WyvernWingState wingState, float hookAmount, WyvernDamageVisuals damage)
        {
            left.Update();
            right.Update();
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
            UpdateLivery();
            UpdateTargetCamDisplay();
            if (ac7Root != null)
                UpdateAc7Instruments();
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
            var pitchDeg = Mathf.Asin(Mathf.Clamp(aircraft.transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
            var bankDeg = Mathf.Atan2(-aircraft.transform.right.y, aircraft.transform.up.y) * Mathf.Rad2Deg;
            var headingDeg = Mathf.Repeat(aircraft.transform.eulerAngles.y, 360f);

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
            if (panelCamera != null && panelCamera.targetTexture == panelFeed)
            {
                panelCamera.targetTexture = originalFeed;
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
                originalAspect = camera.aspect;
                var descriptor = originalFeed.descriptor;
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

        private void UpdateLivery()
        {
            if (liveryTargets == null || liveryTargets.Length == 0)
                return;
            var index = Mathf.Max(0, aircraft.NetworkLiveryKey.Index);
            if (index == lastLiveryIndex)
                return;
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
                return;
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

        private sealed class IntegratedReadouts
        {
            private static TMP_FontAsset displayFont;
            private static readonly int BaseColorProp = Shader.PropertyToID("_BaseColor");
            private static readonly Color LabelColor = new Color(0.52f, 0.80f, 0.58f);
            private static readonly Color ValueColor = new Color(0.63f, 0.98f, 0.66f);
            private static readonly Color CautionColor = new Color(1f, 0.76f, 0.36f);
            private static readonly Color WingNormalBase = new Color(0.16f, 0.75f, 0.30f, 1f);
            private static readonly Color WingNormalEmit = new Color(0.12f, 0.52f, 0.20f, 1f);
            private static readonly Color WingJamBase = new Color(1.00f, 0.72f, 0.16f, 1f);
            private static readonly Color WingJamEmit = new Color(0.85f, 0.50f, 0.08f, 1f);
            private readonly TMP_Text flight;
            private readonly TMP_Text status;
            private readonly TMP_Text store;
            private readonly TMP_Text leftRpm;
            private readonly TMP_Text rightRpm;
            private readonly TMP_Text fuel;
            private readonly TMP_Text throttle;
            private readonly Transform leftBar;
            private readonly Transform rightBar;
            private readonly Transform fuelBar;
            private readonly Transform throttleBar;
            private readonly GameObject leftSpread;
            private readonly GameObject leftFolded;
            private readonly GameObject leftTransit;
            private readonly GameObject rightSpread;
            private readonly GameObject rightFolded;
            private readonly GameObject rightTransit;
            private readonly Renderer leftSpreadR;
            private readonly Renderer leftFoldedR;
            private readonly Renderer leftTransitR;
            private readonly Renderer rightSpreadR;
            private readonly Renderer rightFoldedR;
            private readonly Renderer rightTransitR;
            private readonly MaterialPropertyBlock wingBlock = new MaterialPropertyBlock();

            internal IntegratedReadouts(Transform board)
            {
                if (displayFont == null)
                    displayFont = TMP_Settings.defaultFontAsset ??
                        Resources.FindObjectsOfTypeAll<TMP_FontAsset>().FirstOrDefault() ??
                        TMP_FontAsset.CreateFontAsset(Resources.GetBuiltinResource<Font>("Arial.ttf"));

                TMP_Text Make(string name, string value, float size, Color color,
                    TextAlignmentOptions alignment = TextAlignmentOptions.TopLeft)
                {
                    var anchor = board.Find(name);
                    var glyphs = new GameObject("DisplayText", typeof(RectTransform)) { layer = anchor.gameObject.layer };
                    // TMP Awake must initialize its renderer before an inactive camera anchor can disable it.
                    var text = glyphs.AddComponent<TextMeshPro>();
                    text.rectTransform.sizeDelta = Vector2.zero;
                    text.font = displayFont;
                    text.fontSize = size;
                    text.color = color;
                    text.alignment = alignment;
                    text.enableWordWrapping = false;
                    text.richText = false;
                    text.text = value;
                    glyphs.transform.SetParent(anchor, false);
                    return text;
                }

                Make("MfdFlightTitle", "FLIGHT", 0.143f, ValueColor);
                Make("MfdRadarTitle", "TACTICAL RADAR", 0.143f, ValueColor);
                Make("MfdEngineTitle", "RPM / FUEL", 0.130f, ValueColor);
                Make("MfdSystemsTitle", "X-02S SYSTEMS", 0.143f, ValueColor);

                flight = Make(Bindings.FlightReadout, "", 0.147f, ValueColor, TextAlignmentOptions.TopRight);
                status = Make(Bindings.StatusReadout, "", 0.103f, ValueColor, TextAlignmentOptions.TopRight);
                Make("MfdFlightLabels", "SPD\nALT\nAGL\nHDG", 0.147f, LabelColor);
                Make("MfdStatusLabels", "GEAR\nWING\nHOOK", 0.103f, LabelColor);
                store = Make("MfdSystemStore", "", 0.121f, ValueColor);
                leftRpm = Make(Bindings.EngineReadout, "", 0.088f, ValueColor, TextAlignmentOptions.Top);
                rightRpm = Make("MfdRightRpm", "", 0.088f, ValueColor, TextAlignmentOptions.Top);
                fuel = Make("MfdFuel", "", 0.088f, ValueColor, TextAlignmentOptions.Top);
                Make("MfdThrottleLabel", "THR", 0.120f, LabelColor);
                throttle = Make(Bindings.ThrottleReadout, "", 0.120f, ValueColor, TextAlignmentOptions.TopRight);

                var display = board.Find(Bindings.IntegratedMfd);
                leftBar = display.Find("LeftRpmBar");
                rightBar = display.Find("RightRpmBar");
                fuelBar = display.Find("FuelBar");
                throttleBar = display.Find("ThrottleBar");
                leftSpread = display.Find(Bindings.MfdLeftSpread)?.gameObject;
                leftFolded = display.Find(Bindings.MfdLeftFolded)?.gameObject;
                leftTransit = display.Find(Bindings.MfdLeftTransit)?.gameObject;
                rightSpread = display.Find(Bindings.MfdRightSpread)?.gameObject;
                rightFolded = display.Find(Bindings.MfdRightFolded)?.gameObject;
                rightTransit = display.Find(Bindings.MfdRightTransit)?.gameObject;
                leftSpreadR = leftSpread?.GetComponent<Renderer>();
                leftFoldedR = leftFolded?.GetComponent<Renderer>();
                leftTransitR = leftTransit?.GetComponent<Renderer>();
                rightSpreadR = rightSpread?.GetComponent<Renderer>();
                rightFoldedR = rightFolded?.GetComponent<Renderer>();
                rightTransitR = rightTransit?.GetComponent<Renderer>();
            }

            internal void Update(float speed, float altitude, float agl, int heading, float leftRpm, float rightRpm,
                float fuel, float throttle, string gear, string wing, string hook, string caution,
                string selectedName, string quantity, WyvernWingState wingState)
            {
                flight.text = $"{speed:F0} km/h\n{altitude:F0} m\n{agl:F0} m\n{heading:000}\u00B0";
                status.text = $"{gear}\n{wing}\n{hook}";
                store.text = $"{caution}\n{ShortDisplayName(selectedName)}   x{quantity}";
                store.color = caution == "NOMINAL" ? ValueColor : CautionColor;
                this.leftRpm.text = $"L\n{Percent(leftRpm)}";
                this.rightRpm.text = $"R\n{Percent(rightRpm)}";
                this.fuel.text = $"FUEL\n{Percent(fuel)}";
                this.throttle.text = Percent(throttle);
                leftBar.localScale = new Vector3(1f, Mathf.Clamp01(leftRpm), 1f);
                rightBar.localScale = new Vector3(1f, Mathf.Clamp01(rightRpm), 1f);
                fuelBar.localScale = new Vector3(1f, Mathf.Clamp01(fuel), 1f);
                throttleBar.localScale = new Vector3(Mathf.Clamp01(throttle), 1f, 1f);
                UpdateWingSideIcon(wingState.LeftPos, wingState.LeftJammed, wingState.LeftDetached,
                    leftSpread, leftFolded, leftTransit, leftSpreadR, leftFoldedR, leftTransitR);
                UpdateWingSideIcon(wingState.RightPos, wingState.RightJammed, wingState.RightDetached,
                    rightSpread, rightFolded, rightTransit, rightSpreadR, rightFoldedR, rightTransitR);
            }

            private void UpdateWingSideIcon(float pos, bool jammed, bool detached,
                GameObject spread, GameObject folded, GameObject transit,
                Renderer spreadR, Renderer foldedR, Renderer transitR)
            {
                var showSpread = !detached && pos >= 0.95f;
                var showFolded = !detached && pos <= 0.05f;
                var showTransit = !detached && !showSpread && !showFolded;
                if (spread != null && spread.activeSelf != showSpread) spread.SetActive(showSpread);
                if (folded != null && folded.activeSelf != showFolded) folded.SetActive(showFolded);
                if (transit != null && transit.activeSelf != showTransit) transit.SetActive(showTransit);

                var activeRenderer = showSpread ? spreadR : (showFolded ? foldedR : (showTransit ? transitR : null));
                if (activeRenderer != null)
                {
                    wingBlock.SetColor(BaseColorProp, jammed ? WingJamBase : WingNormalBase);
                    wingBlock.SetColor(EmissiveColor, jammed ? WingJamEmit : WingNormalEmit);
                    activeRenderer.SetPropertyBlock(wingBlock);
                }
            }

            private static string Percent(float ratio) => $"{Mathf.RoundToInt(ratio * 100f)}%";

        }

        private sealed class Burner
        {
            private readonly Turbojet engine;
            private readonly Renderer ring;
            private readonly Renderer plume;
            private readonly object stage;
            private readonly MaterialPropertyBlock properties = new MaterialPropertyBlock();
            private float intensity;

            internal Burner(Turbojet engine, Renderer ring, Renderer plume, object stage)
            {
                this.engine = engine;
                this.ring = ring;
                this.plume = plume;
                this.stage = stage;
            }

            internal float Rpm => engine == null ? 0f : engine.GetRPMRatio();
            internal bool Operable => engine != null && EngineOperable(engine);

            internal void Update()
            {
                var operable = engine != null && EngineOperable(engine);
                if (plume != null)
                    plume.forceRenderingOff = !operable;
                var target = operable ? (float)AfterburnerAmount.GetValue(stage) : 0f;
                intensity = Mathf.MoveTowards(intensity, Mathf.Clamp01(target), Time.deltaTime * 4f);
                ring.enabled = intensity > 0.01f;
                if (!ring.enabled)
                    return;
                properties.SetColor(EmissiveColor, new Color(5.2f, 1.40f, 0.22f) * intensity);
                ring.SetPropertyBlock(properties);
            }
        }
    }
}
