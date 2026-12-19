using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Wyvern
{
    internal sealed class WyvernStatusDisplayController : MonoBehaviour
    {
        private static readonly AccessTools.FieldRef<StatusDisplay, Image> BackgroundField =
            AccessTools.FieldRefAccess<StatusDisplay, Image>("aircraftBackground");
        private static readonly AccessTools.FieldRef<StatusDisplay, List<PartStatusDisplay>> StatusDisplaysField =
            AccessTools.FieldRefAccess<StatusDisplay, List<PartStatusDisplay>>("statusDisplays");
        private static readonly AccessTools.FieldRef<PartStatusDisplay, float> DisplayConditionField =
            AccessTools.FieldRefAccess<PartStatusDisplay, float>("displayCondition");
        private static readonly AccessTools.FieldRef<PartStatusDisplay, float> RedThresholdField =
            AccessTools.FieldRefAccess<PartStatusDisplay, float>("redStatusThreshold");
        private static readonly AccessTools.FieldRef<PartStatusDisplay, UnitPart> UnitPartField =
            AccessTools.FieldRefAccess<PartStatusDisplay, UnitPart>("unitPart");
        private static bool PartDetached(UnitPart part) => part.IsDetached();

        private static readonly (string Name, Vector2 SpreadUvTopDown, Vector2 FoldedUvTopDown)[] MarkerSpecs =
        {
            ("nose", new Vector2(0.50f, 0.08f), new Vector2(0.50f, 0.08f)),
            ("cockpit", new Vector2(0.50f, 0.24f), new Vector2(0.50f, 0.24f)),
            ("fuselage_F", new Vector2(0.50f, 0.38f), new Vector2(0.50f, 0.38f)),
            ("Multirole1", new Vector2(0.50f, 0.58f), new Vector2(0.50f, 0.58f)),
            ("fuselage_R", new Vector2(0.50f, 0.77f), new Vector2(0.50f, 0.77f)),
            ("tail", new Vector2(0.50f, 0.93f), new Vector2(0.50f, 0.93f)),
            ("gearbay_L", new Vector2(0.40f, 0.57f), new Vector2(0.40f, 0.57f)),
            ("gearbay_R", new Vector2(0.60f, 0.57f), new Vector2(0.60f, 0.57f)),
            ("engine_L", new Vector2(0.45f, 0.76f), new Vector2(0.45f, 0.76f)),
            ("engine_R", new Vector2(0.55f, 0.76f), new Vector2(0.55f, 0.76f)),
            ("nozzle_L", new Vector2(0.45f, 0.89f), new Vector2(0.45f, 0.89f)),
            ("nozzle_R", new Vector2(0.55f, 0.89f), new Vector2(0.55f, 0.89f)),
            ("tail_L", new Vector2(0.42f, 0.85f), new Vector2(0.42f, 0.85f)),
            ("tail_R", new Vector2(0.58f, 0.85f), new Vector2(0.58f, 0.85f)),
            ("wingRoot_L", new Vector2(0.41f, 0.42f), new Vector2(0.42f, 0.43f)),
            ("wingRoot_R", new Vector2(0.59f, 0.42f), new Vector2(0.58f, 0.43f)),
            ("wing1_L", new Vector2(0.34f, 0.58f), new Vector2(0.35f, 0.61f)),
            ("wing1_R", new Vector2(0.66f, 0.58f), new Vector2(0.65f, 0.61f)),
            ("wing2_L", new Vector2(0.24f, 0.64f), new Vector2(0.30f, 0.75f)),
            ("wing2_R", new Vector2(0.76f, 0.64f), new Vector2(0.70f, 0.75f)),
            ("wingtip_L", new Vector2(0.14f, 0.56f), new Vector2(0.28f, 0.86f)),
            ("wingtip_R", new Vector2(0.86f, 0.56f), new Vector2(0.72f, 0.86f)),
            ("elevator_L", new Vector2(0.34f, 0.87f), new Vector2(0.35f, 0.87f)),
            ("elevator_R", new Vector2(0.66f, 0.87f), new Vector2(0.65f, 0.87f)),
        };

        private static readonly (string Primary, string[] Secondaries)[] SecondaryRollups =
        {
            ("gearbay_L", new[] { "intake_L" }),
            ("gearbay_R", new[] { "intake_R" }),
            ("wing1_L", new[] { "flap_L", "wing1_FL" }),
            ("wing1_R", new[] { "flap_R", "wing1_FR" }),
            ("wing2_L", new[] { "aileron_L", "wing2_FL" }),
            ("wing2_R", new[] { "aileron_R", "wing2_FR" }),
        };

        private StatusDisplay statusDisplay;
        private Aircraft aircraft;
        private WyvernMotion motion;
        private Image bgImage;
        private Image bgWingL;
        private Image bgWingR;
        private sealed class RollupEntry
        {
            internal UnitPart Primary;
            internal PartStatusDisplay PrimaryPsd;
            internal UnitPart[] Secondaries;
            internal Image Img;
            internal Action<UnitPart.OnApplyDamage> OnDamage;
            internal Action<UnitPart> OnDetach;
        }

        private sealed class GearEntry
        {
            internal LandingGear Gear;
            internal Image Img;
            internal bool Broken;
            internal Action<LandingGear> Handler;
        }

        private readonly Dictionary<string, Image> partImages = new Dictionary<string, Image>(StringComparer.Ordinal);
        private readonly Dictionary<string, PartStatusDisplay> psdByName = new Dictionary<string, PartStatusDisplay>(StringComparer.Ordinal);
        private readonly Dictionary<string, UnitPart> partsByName = new Dictionary<string, UnitPart>(StringComparer.Ordinal);
        private readonly List<RollupEntry> rollups = new List<RollupEntry>();
        private readonly List<(UnitPart Part, RectTransform Marker, Vector2 SpreadUv, Vector2 FoldedUv, bool LastDetached)> detachedMarkers =
            new List<(UnitPart Part, RectTransform Marker, Vector2 SpreadUv, Vector2 FoldedUv, bool LastDetached)>();
        private readonly List<GearEntry> gearEntries = new List<GearEntry>();
        private GameObject jamBadgeL;
        private GameObject jamBadgeR;
        private Image wingtipImageL;
        private Image wingtipImageR;
        private UnitPart wingtipPartL;
        private UnitPart wingtipPartR;
        private bool wasLeftJammed;
        private bool wasRightJammed;

        private string ZoneKeyForPart(UnitPart part) =>
            part != null && aircraft != null && part.gameObject == aircraft.gameObject ? "Multirole1" : part?.name;

        internal void Bind(StatusDisplay display, Aircraft owner)
        {
            statusDisplay = display;
            aircraft = owner;
            motion = owner != null ? owner.GetComponent<WyvernMotion>() : null;
            bgImage = BackgroundField(display);
            if (bgImage != null)
                bgImage.material = null;

            bgWingL = transform.Find("BgWing_L")?.GetComponent<Image>();
            bgWingR = transform.Find("BgWing_R")?.GetComponent<Image>();
            if (bgWingL != null)
                bgWingL.material = null;
            if (bgWingR != null)
                bgWingR.material = null;

            var displays = StatusDisplaysField(display);
            if (displays != null)
            {
                foreach (var psd in displays)
                {
                    if (psd != null && psd.partImage != null)
                    {
                        psd.partImage.material = null;
                        var key = psd.partImage.gameObject.name;
                        if (!partImages.ContainsKey(key))
                            partImages.Add(key, psd.partImage);
                        if (!psdByName.ContainsKey(key))
                            psdByName.Add(key, psd);
                    }
                }
            }

            if (owner != null)
            {
                void RegisterPart(UnitPart part)
                {
                    if (part == null)
                        return;
                    if (!partsByName.ContainsKey(part.name))
                        partsByName.Add(part.name, part);
                    if (part.gameObject == owner.gameObject && !partsByName.ContainsKey("Multirole1"))
                        partsByName.Add("Multirole1", part);
                }

                if (owner.partLookup != null)
                {
                    foreach (var part in owner.partLookup)
                        RegisterPart(part);
                }
                foreach (var part in owner.GetComponentsInChildren<UnitPart>(true))
                    RegisterPart(part);
            }

            partsByName.TryGetValue("wingtip_L", out wingtipPartL);
            partsByName.TryGetValue("wingtip_R", out wingtipPartR);
            partImages.TryGetValue("wingtip_L", out wingtipImageL);
            partImages.TryGetValue("wingtip_R", out wingtipImageR);

            foreach (var rollup in SecondaryRollups)
            {
                if (!partsByName.TryGetValue(rollup.Primary, out var primary) ||
                    !partImages.TryGetValue(rollup.Primary, out var img) ||
                    !psdByName.TryGetValue(rollup.Primary, out var primaryPsd))
                    continue;
                var secs = rollup.Secondaries
                    .Select(secName => partsByName.TryGetValue(secName, out var secPart) ? secPart : null)
                    .Where(secPart => secPart != null).ToArray();
                if (secs.Length > 0)
                {
                    var entry = new RollupEntry
                    {
                        Primary = primary,
                        PrimaryPsd = primaryPsd,
                        Secondaries = secs,
                        Img = img,
                    };
                    entry.OnDamage = _ => SyncRollup(entry, true);
                    entry.OnDetach = _ => SyncRollup(entry, true);
                    foreach (var sec in secs)
                    {
                        sec.onApplyDamage += entry.OnDamage;
                        sec.OnDetach += entry.OnDetach;
                    }
                    rollups.Add(entry);
                }
            }

            var gearContainer = transform.Find("WyvernGearOverlays");
            if (gearContainer != null)
            {
                for (var i = 0; i < gearContainer.childCount; i++)
                {
                    var childImg = gearContainer.GetChild(i).GetComponent<Image>();
                    if (childImg != null)
                        childImg.material = null;
                }
                if (owner != null)
                {
                    var gears = motion != null && motion.LandingGears.Length > 0
                        ? motion.LandingGears
                        : owner.GetComponentsInChildren<LandingGear>(true);
                    foreach (var gear in gears)
                    {
                        if (gear == null)
                            continue;
                        var gearImg = gearContainer.Find(gear.name)?.GetComponent<Image>();
                        if (gearImg == null)
                            continue;
                        var entry = new GearEntry
                        {
                            Gear = gear,
                            Img = gearImg,
                            Broken = false,
                        };
                        entry.Handler = _ =>
                        {
                            entry.Broken = true;
                            WakeDisplay();
                        };
                        gearEntries.Add(entry);
                        gear.onGearBreak += entry.Handler;
                    }
                }
            }

            BuildOverlays();
            if (motion != null)
                motion.AttachStatusDisplayController(this);
        }

        private void OnDestroy()
        {
            for (var i = 0; i < rollups.Count; i++)
            {
                var r = rollups[i];
                if (r.Secondaries == null)
                    continue;
                for (var s = 0; s < r.Secondaries.Length; s++)
                {
                    var sec = r.Secondaries[s];
                    if (sec == null)
                        continue;
                    if (r.OnDamage != null) sec.onApplyDamage -= r.OnDamage;
                    if (r.OnDetach != null) sec.OnDetach -= r.OnDetach;
                }
            }
            for (var i = 0; i < gearEntries.Count; i++)
            {
                var g = gearEntries[i];
                if (g.Gear != null && g.Handler != null)
                    g.Gear.onGearBreak -= g.Handler;
            }
        }

        private void BuildOverlays()
        {
            var uiLayer = gameObject.layer;
            var uiFont = TMP_Settings.defaultFontAsset ??
                Resources.FindObjectsOfTypeAll<TMP_FontAsset>().FirstOrDefault() ??
                TMP_FontAsset.CreateFontAsset(Resources.GetBuiltinResource<Font>("Arial.ttf"));

            GameObject CreateBadge(string name, string text, Vector2 normPos, Vector2 size, Color textColor, Color bgColor, float fontSize)
            {
                var badge = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image)) { layer = uiLayer };
                badge.transform.SetParent(transform, false);
                var rt = badge.GetComponent<RectTransform>();
                rt.anchorMin = normPos;
                rt.anchorMax = normPos;
                rt.anchoredPosition = Vector2.zero;
                rt.sizeDelta = size;
                var panel = badge.GetComponent<Image>();
                panel.color = bgColor;
                panel.raycastTarget = false;

                var labelGo = new GameObject("Label", typeof(RectTransform)) { layer = uiLayer };
                labelGo.transform.SetParent(badge.transform, false);
                var lrt = labelGo.GetComponent<RectTransform>();
                lrt.anchorMin = Vector2.zero;
                lrt.anchorMax = Vector2.one;
                lrt.offsetMin = Vector2.zero;
                lrt.offsetMax = Vector2.zero;
                var tmp = labelGo.AddComponent<TextMeshProUGUI>();
                tmp.font = uiFont;
                tmp.fontSize = fontSize;
                tmp.fontStyle = FontStyles.Bold;
                tmp.color = textColor;
                tmp.alignment = TextAlignmentOptions.Center;
                tmp.textWrappingMode = TextWrappingModes.NoWrap;
                tmp.raycastTarget = false;
                tmp.text = text;
                badge.SetActive(false);
                return badge;
            }

            jamBadgeL = CreateBadge("WyvernJamBadgeL", "L JAM", new Vector2(0.14f, 1f - 0.34f),
                new Vector2(46f, 16f), new Color(1f, 0.78f, 0.16f, 1f), new Color(0.08f, 0.05f, 0.01f, 0.85f), 11f);
            jamBadgeR = CreateBadge("WyvernJamBadgeR", "R JAM", new Vector2(0.86f, 1f - 0.34f),
                new Vector2(46f, 16f), new Color(1f, 0.78f, 0.16f, 1f), new Color(0.08f, 0.05f, 0.01f, 0.85f), 11f);

            var markerContainer = new GameObject("WyvernDetachedMarkers", typeof(RectTransform)) { layer = uiLayer };
            markerContainer.transform.SetParent(transform, false);
            var mcRt = markerContainer.GetComponent<RectTransform>();
            mcRt.anchorMin = Vector2.zero;
            mcRt.anchorMax = Vector2.one;
            mcRt.offsetMin = Vector2.zero;
            mcRt.offsetMax = Vector2.zero;
            markerContainer.transform.SetAsLastSibling();
            jamBadgeL.transform.SetAsLastSibling();
            jamBadgeR.transform.SetAsLastSibling();

            foreach (var spec in MarkerSpecs)
            {
                if (!partsByName.TryGetValue(spec.Name, out var part))
                    continue;
                var marker = CreateBadge("DetachedX_" + spec.Name, "X",
                    new Vector2(spec.SpreadUvTopDown.x, 1f - spec.SpreadUvTopDown.y),
                    new Vector2(22f, 22f), new Color(1f, 0.16f, 0.16f, 1f), new Color(0.06f, 0f, 0f, 0.72f), 16f);
                marker.transform.SetParent(markerContainer.transform, false);
                detachedMarkers.Add((part, marker.GetComponent<RectTransform>(), spec.SpreadUvTopDown, spec.FoldedUvTopDown, false));
            }
        }

        internal void NotifyWingJam() => WakeDisplay();

        internal void NotifyPartRepaired(UnitPart part)
        {
            if (part == null)
                return;
            var key = ZoneKeyForPart(part);
            if (!PartDetached(part) && part.hitPoints >= 99.5f && !string.IsNullOrEmpty(key))
            {
                if (psdByName.TryGetValue(key, out var psd) && psd != null)
                    DisplayConditionField(psd) = 1f;
                if (partImages.TryGetValue(key, out var partImg) && partImg != null)
                    partImg.color = new Color(1f, 1f, 0f, 0f);
            }
            for (var i = 0; i < rollups.Count; i++)
            {
                var r = rollups[i];
                if (r.Primary == part || (r.Secondaries != null && Array.IndexOf(r.Secondaries, part) >= 0))
                    SyncRollup(r, false);
            }
            if (part.name.StartsWith("gear_", StringComparison.Ordinal) && !PartDetached(part))
            {
                for (var i = 0; i < gearEntries.Count; i++)
                {
                    if (gearEntries[i].Gear != null && gearEntries[i].Gear.name == part.name)
                        gearEntries[i].Broken = false;
                }
            }
        }

        private void SyncRollup(RollupEntry r, bool wake)
        {
            if (r == null)
                return;
            var minHp = r.Primary != null ? (PartDetached(r.Primary) ? 0f : r.Primary.hitPoints) : 100f;
            if (r.Secondaries != null)
            {
                for (var s = 0; s < r.Secondaries.Length; s++)
                {
                    var sec = r.Secondaries[s];
                    if (sec == null) continue;
                    var hp = PartDetached(sec) ? 0f : sec.hitPoints;
                    if (hp < minHp)
                        minHp = hp;
                }
            }
            var thresh = r.PrimaryPsd != null && RedThresholdField(r.PrimaryPsd) < 99.9f
                ? RedThresholdField(r.PrimaryPsd)
                : 30f;
            var dc = minHp >= 99.5f ? 1f : Mathf.Clamp01((minHp - thresh) / Mathf.Max(1f, 100f - thresh));
            if (r.PrimaryPsd != null)
                DisplayConditionField(r.PrimaryPsd) = dc;
            if (wake && minHp < 99.5f)
                WakeDisplay();
            if (minHp >= 99.5f && r.Img != null && (r.Primary == null || !PartDetached(r.Primary)))
                r.Img.color = new Color(1f, 1f, 0f, 0f);
        }

        private void WakeDisplay()
        {
            if (statusDisplay != null)
                statusDisplay.DisplayDamage();
        }

        private bool failedL, failedR;
        private void EngineZone(string name, bool failed, ref bool previous, float bgAlpha)
        {
            previous = failed;
            if (!failed)
                return;
            if (!partImages.TryGetValue(name, out var img) || img == null)
                return;
            img.color = new Color(1f, 0.04f, 0.02f, Mathf.Max(bgAlpha, 0.95f));
        }

        private void LateUpdate()
        {
            if (statusDisplay == null || aircraft == null || bgImage == null)
                return;

            var wingState = motion != null
                ? motion.CurrentWingState
                : new WyvernWingState { LeftPos = 1f, RightPos = 1f, LeftDisplay = 1f, RightDisplay = 1f, LeftCommanded = 1f, RightCommanded = 1f };

            UpdateWingSideSilhouettes(true, wingState.LeftDisplay, wingState.LeftDetached, bgWingL);
            UpdateWingSideSilhouettes(false, wingState.RightDisplay, wingState.RightDetached, bgWingR);

            var leftFailed = motion != null && motion.LeftFailed;
            var rightFailed = motion != null && motion.RightFailed;
            if ((leftFailed && !failedL) || (rightFailed && !failedR))
                WakeDisplay();

            var anyJamChanged = (wingState.LeftJammed && !wasLeftJammed) || (wingState.RightJammed && !wasRightJammed);
            var unjammedL = wasLeftJammed && !wingState.LeftJammed && !wingState.LeftDetached;
            var unjammedR = wasRightJammed && !wingState.RightJammed && !wingState.RightDetached;
            wasLeftJammed = wingState.LeftJammed;
            wasRightJammed = wingState.RightJammed;
            if (anyJamChanged)
                WakeDisplay();
            if (unjammedL && wingtipImageL != null)
                wingtipImageL.color = new Color(1f, 1f, 0f, 0f);
            if (unjammedR && wingtipImageR != null)
                wingtipImageR.color = new Color(1f, 1f, 0f, 0f);

            if (jamBadgeL != null)
                jamBadgeL.SetActive(wingState.LeftJammed && !wingState.LeftDetached);
            if (jamBadgeR != null)
                jamBadgeR.SetActive(wingState.RightJammed && !wingState.RightDetached);

            var bgCol = bgImage.color;
            var bgAlpha = Mathf.Clamp01(bgCol.a);
            var clampedBg = new Color(bgCol.r, bgCol.g, bgCol.b, bgAlpha);
            if (bgWingL != null) bgWingL.color = clampedBg;
            if (bgWingR != null) bgWingR.color = clampedBg;

            for (var i = 0; i < rollups.Count; i++)
                SyncRollup(rollups[i], false);

            foreach (var kv in psdByName)
            {
                var psd = kv.Value;
                if (psd == null || psd.partImage == null)
                    continue;
                var unitPart = UnitPartField(psd);
                if (unitPart != null && PartDetached(unitPart))
                    continue;
                var dc = DisplayConditionField(psd);
                if (dc < 0.995f)
                {
                    var visAlpha = Mathf.Lerp(0.84f, 1.0f, 1f - dc) * bgAlpha;
                    psd.partImage.color = new Color(1f, Mathf.Min(1f, dc * 2f), 0f, visAlpha);
                }
                else
                {
                    psd.partImage.color = new Color(1f, 1f, 0f, 0f);
                }
            }

            psdByName.TryGetValue("wingtip_L", out var psdL);
            psdByName.TryGetValue("wingtip_R", out var psdR);
            ApplyJammedTint(wingtipImageL, wingtipPartL, psdL, wingState.LeftJammed && !wingState.LeftDetached, bgAlpha);
            ApplyJammedTint(wingtipImageR, wingtipPartR, psdR, wingState.RightJammed && !wingState.RightDetached, bgAlpha);

            EngineZone("engine_L", leftFailed, ref failedL, bgAlpha);
            EngineZone("engine_R", rightFailed, ref failedR, bgAlpha);

            for (var i = 0; i < gearEntries.Count; i++)
            {
                var g = gearEntries[i];
                if (g.Img == null)
                    continue;
                g.Img.enabled = g.Broken;
                if (g.Broken)
                    g.Img.color = new Color(0.98f, 0.14f, 0.14f, Mathf.Max(0.90f, bgAlpha));
            }

            for (var i = 0; i < detachedMarkers.Count; i++)
            {
                var m = detachedMarkers[i];
                var isDetached = m.Part != null && PartDetached(m.Part);
                var key = ZoneKeyForPart(m.Part);
                if (isDetached != m.LastDetached)
                {
                    m.LastDetached = isDetached;
                    detachedMarkers[i] = m;
                    if (isDetached)
                    {
                        WakeDisplay();
                    }
                    else if (!string.IsNullOrEmpty(key) && partImages.TryGetValue(key, out var partImg) && partImg != null)
                    {
                        partImg.color = new Color(1f, 1f, 0f, 0f);
                    }
                }
                if (m.Marker.gameObject.activeSelf != isDetached)
                    m.Marker.gameObject.SetActive(isDetached);
                if (isDetached)
                {
                    if (!string.IsNullOrEmpty(key) && partImages.TryGetValue(key, out var partImg) && partImg != null)
                        partImg.color = key.StartsWith("wingtip_", StringComparison.Ordinal)
                            ? Color.clear
                            : new Color(0.85f, 0.05f, 0.12f, Mathf.Max(bgAlpha, 0.95f));
                    var isLeft = m.Part.name.EndsWith("_L", StringComparison.Ordinal);
                    var isRight = m.Part.name.EndsWith("_R", StringComparison.Ordinal);
                    var pos = isLeft ? wingState.LeftDisplay : (isRight ? wingState.RightDisplay : 1f);
                    var uv = Vector2.Lerp(m.FoldedUv, m.SpreadUv, pos);
                    if (m.Part.name.StartsWith("wingtip_", StringComparison.Ordinal))
                        uv = new Vector2(isLeft ? .254f : .746f, .64f);
                    var anchor = new Vector2(uv.x, 1f - uv.y);
                    m.Marker.anchorMin = anchor;
                    m.Marker.anchorMax = anchor;
                }
            }
        }

        private int lastLeft = -1, lastRight = -1;

        private void UpdateWingSideSilhouettes(bool left, float spread, bool detached, Image background)
        {
            int frame = WyvernWingDisplay.Frame(spread);
            int key = frame + (detached ? 64 : 0);
            if ((left ? lastLeft : lastRight) == key) return;
            if (left) lastLeft = key; else lastRight = key;
            if (background != null)
                background.sprite = WyvernWingDisplay.Get(left, detached ? 1 : 0, frame);
            for (int i = 0; i < WyvernWingDisplay.Parts.Length; i++)
            {
                string name = WyvernWingDisplay.Parts[i] + (left ? "_L" : "_R");
                if (!partImages.TryGetValue(name, out var img) || img == null) continue;
                img.sprite = WyvernWingDisplay.Get(left, i + 2, frame);
                if (i == 4) img.enabled = !detached;
            }
        }
        private static void ApplyJammedTint(Image img, UnitPart part, PartStatusDisplay psd, bool showJamTint, float bgAlpha)
        {
            if (img == null || part == null || !showJamTint)
                return;
            if (psd != null && DisplayConditionField(psd) <= 0.35f)
                return;
            img.color = new Color(1.0f, 0.72f, 0.12f, 0.95f * bgAlpha);
        }
    }
}