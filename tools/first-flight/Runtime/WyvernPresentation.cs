using System;
using System.Linq;
using HarmonyLib;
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
        private static readonly int EmissiveColor = Shader.PropertyToID("_EmissionColor");
        private static readonly int BaseColorFactor = Shader.PropertyToID("baseColorFactor");
        private static readonly int BaseColorTexture = Shader.PropertyToID("baseColorTexture");
        private static readonly int BaseMapSt = Shader.PropertyToID("_BaseMap_ST");
        private static readonly Quaternion Ac7PanelTilt = Quaternion.Euler(12f, 0f, 0f);
        private static readonly Color SlimeOn = new Color(0.55f, 1.35f, 0.45f);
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
        private readonly MaterialPropertyBlock slimeBlock = new MaterialPropertyBlock();
        private readonly MaterialPropertyBlock liveryBlock = new MaterialPropertyBlock();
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
                var swpRoot = ac7Root.Find(Bindings.Ac7MfdWeaponOverlay);
                if (swpRoot != null)
                {
                    swpEml = swpRoot.Find(Bindings.Ac7SwpEml)?.gameObject;
                    swpAam = swpRoot.Find(Bindings.Ac7SwpAam)?.gameObject;
                    swpAgm = swpRoot.Find(Bindings.Ac7SwpAgm)?.gameObject;
                }
                flight.characterSize = 0.00072f;
                status.characterSize = 0.00066f;
                flight.lineSpacing = status.lineSpacing = 1.06f;
                annunciator = CreateReadout(board.Find(Bindings.CockpitAnnunciator), "", 0.00072f);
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

            return new WyvernPresentation(owner, BindBurner("L"), BindBurner("R"),
                CreateReadout(board.Find(Bindings.FlightReadout)), CreateReadout(board.Find(Bindings.StatusReadout)),
                owner.GetComponentInChildren<NavLights>(true), Find(Bindings.Strobe)?.GetComponent<Renderer>(),
                slimeLights, liveryTargets, board);
        }

        internal void Update(float wingPosition, float hookAmount, WyvernDamageVisuals damage)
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
            if (ac7Root != null)
                UpdateAc7Instruments();
            if (Time.unscaledTime < nextReadout)
                return;
            nextReadout = Time.unscaledTime + 0.1f;

            var gear = aircraft.gearState;
            var gearLabel = gear == LandingGear.GearState.LockedExtended ? "DOWN" :
                gear == LandingGear.GearState.LockedRetracted ? "UP" : "TRANSIT";
            var wingLabel = wingPosition >= 0.99f ? "SPREAD" : wingPosition <= 0.01f ? "FOLDED" : "TRANSIT";
            var hookLabel = hookAmount >= 0.5f ? "DOWN" : "UP";
            var station = aircraft.weaponManager?.currentWeaponStation;
            var selectedName = station?.WeaponInfo == null ? "—" : station.WeaponInfo.shortName;
            var selectedQty = station?.WeaponInfo == null ? "—" : station.Ammo.ToString();
            var caution = damage == null ? "NOMINAL" : damage.GetCaution(left.Operable, right.Operable);
            var speed = aircraft.speed * 3.6f;
            var fuel = aircraft.GetFuelLevel();
            if (ac7Root != null)
            {
                flight.text = $"SPD  {speed:F0} km/h\nAGL  {aircraft.radarAlt:F0} m\nFUEL {fuel:P0}\nRPM  {left.Rpm:P0}/{right.Rpm:P0}";
                status.text = $"GEAR {gearLabel}  WG {wingLabel}\nHOOK {hookLabel} {FitDisplayName(selectedName)}({selectedQty})";
                if (annunciator != null)
                {
                    var heading = Mathf.RoundToInt(Mathf.Repeat(aircraft.transform.eulerAngles.y, 360f)) % 360;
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
            adiBlock.SetVector(BaseMapSt, new Vector4(1f, 1f, 0f, Mathf.Clamp(pitchDeg / 90f, -1f, 1f) * 0.23f));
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

            var speedKmh = Mathf.Max(0f, aircraft.speed * 3.6f);
            if (speedNeedle != null)
                speedNeedle.localRotation = Ac7PanelTilt * Quaternion.Euler(0f, 0f, 180f - (speedKmh / 1000f) * 360f);
            var altM = Mathf.Max(0f, aircraft.radarAlt);
            if (alt100Needle != null)
                alt100Needle.localRotation = Ac7PanelTilt * Quaternion.Euler(0f, 0f, 180f - (altM / 1000f) * 360f);
            if (alt1000Needle != null)
                alt1000Needle.localRotation = Ac7PanelTilt * Quaternion.Euler(0f, 0f, 180f - (altM / 10000f) * 360f);

            var aoaDeg = 0f;
            if (aircraft.rb != null && aircraft.speed > 5f)
            {
                var localVel = aircraft.transform.InverseTransformDirection(aircraft.rb.velocity);
                aoaDeg = Mathf.Atan2(-localVel.y, Mathf.Max(1f, localVel.z)) * Mathf.Rad2Deg;
            }
            if (aoaNeedle != null)
                aoaNeedle.localRotation = Ac7PanelTilt * Quaternion.Euler(0f, 0f, -23f - Mathf.Clamp(aoaDeg, -15f, 30f) * 1.15f);

            var climbMps = aircraft.rb != null ? aircraft.rb.velocity.y : 0f;
            if (vsiNeedle != null)
                vsiNeedle.localRotation = Ac7PanelTilt * Quaternion.Euler(0f, 0f, Mathf.Clamp(climbMps / 40f, -1f, 1f) * 45f);

            UpdateTachColumn(tachLeft, left.Operable ? left.Rpm : 0f);
            UpdateTachColumn(tachRight, right.Operable ? right.Rpm : 0f);
        }

        private static void UpdateTachColumn(Transform[] column, float rpmRatio)
        {
            if (column == null)
                return;
            var r = Mathf.Clamp01(rpmRatio);
            for (var i = 0; i < column.Length; i++)
            {
                if (column[i] == null)
                    continue;
                var val = i == 0 ? (r > 0.05f ? 0.80f : 0f) :
                          i == 1 ? Mathf.Clamp01(r * 0.9f + 0.1f) :
                          i == 2 ? Mathf.Pow(r, 0.85f) : r;
                column[i].localRotation = Ac7PanelTilt * Quaternion.Euler(0f, 0f, (1f - val) * 240f);
            }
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

        private static string FitDisplayName(string name) =>
            name.Length <= 21 ? name : name.Substring(0, 20) + "…";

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
                        liveryBlock.SetTexture(BaseColorTexture, tex);
                    liveryBlock.SetColor(BaseColorFactor, tint);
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
                if (target.Slot == WyvernMaterialSlot.Ext1 || target.Slot == WyvernMaterialSlot.Ext2)
                {
                    liveryBlock.Clear();
                    liveryBlock.SetColor(BaseColorFactor, presetTint);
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

            internal LiveryTarget(Renderer renderer, WyvernMaterialSlot slot)
            {
                Renderer = renderer;
                Slot = slot;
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
