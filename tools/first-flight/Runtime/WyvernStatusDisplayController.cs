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
        private static readonly AccessTools.FieldRef<UnitPart, bool> PartDetached =
            AccessTools.FieldRefAccess<UnitPart, bool>("detachedFromUnit");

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
        private readonly Dictionary<string, Sprite> spriteBank = new Dictionary<string, Sprite>(StringComparer.Ordinal);
        private readonly Dictionary<string, Image> partImages = new Dictionary<string, Image>(StringComparer.Ordinal);
        private readonly Dictionary<string, UnitPart> partsByName = new Dictionary<string, UnitPart>(StringComparer.Ordinal);
        private readonly List<(UnitPart Primary, UnitPart[] Secondaries, Image Img)> rollups =
            new List<(UnitPart Primary, UnitPart[] Secondaries, Image Img)>();
        private readonly List<(UnitPart Part, RectTransform Marker, Vector2 SpreadUv, Vector2 FoldedUv, bool LastDetached)> detachedMarkers =
            new List<(UnitPart Part, RectTransform Marker, Vector2 SpreadUv, Vector2 FoldedUv, bool LastDetached)>();
        private readonly List<(LandingGear Gear, Image Img, bool Broken)> gearEntries =
            new List<(LandingGear Gear, Image Img, bool Broken)>();
        private GameObject jamBadgeL;
        private GameObject jamBadgeR;
        private Image wingtipImageL;
        private Image wingtipImageR;
        private UnitPart wingtipPartL;
        private UnitPart wingtipPartR;
        private bool wasLeftJammed;
        private bool wasRightJammed;

        internal void Bind(StatusDisplay display, Aircraft owner)
        {
            statusDisplay = display;
            aircraft = owner;
            motion = owner != null ? owner.GetComponent<WyvernMotion>() : null;
            bgImage = BackgroundField(display);

            var bank = transform.Find(Bindings.StatusSpriteBank);
            if (bank != null)
            {
                foreach (var img in bank.GetComponentsInChildren<Image>(true))
                {
                    if (img != null && img.sprite != null && !spriteBank.ContainsKey(img.gameObject.name))
                        spriteBank.Add(img.gameObject.name, img.sprite);
                }
            }

            bgWingL = transform.Find("BgWing_L")?.GetComponent<Image>();
            bgWingR = transform.Find("BgWing_R")?.GetComponent<Image>();

            var displays = StatusDisplaysField(display);
            if (displays != null)
            {
                foreach (var psd in displays)
                {
                    if (psd != null && psd.partImage != null && !partImages.ContainsKey(psd.partImage.gameObject.name))
                        partImages.Add(psd.partImage.gameObject.name, psd.partImage);
                }
            }

            if (owner != null)
            {
                foreach (var part in owner.GetComponentsInChildren<UnitPart>(true))
                {
                    if (part != null && !partsByName.ContainsKey(part.name))
                        partsByName.Add(part.name, part);
                }
            }

            partsByName.TryGetValue("wingtip_L", out wingtipPartL);
            partsByName.TryGetValue("wingtip_R", out wingtipPartR);
            partImages.TryGetValue("wingtip_L", out wingtipImageL);
            partImages.TryGetValue("wingtip_R", out wingtipImageR);

            foreach (var rollup in SecondaryRollups)
            {
                if (!partsByName.TryGetValue(rollup.Primary, out var primary) ||
                    !partImages.TryGetValue(rollup.Primary, out var img))
                    continue;
                var secs = rollup.Secondaries
                    .Select(secName => partsByName.TryGetValue(secName, out var secPart) ? secPart : null)
                    .Where(secPart => secPart != null).ToArray();
                if (secs.Length > 0)
                    rollups.Add((primary, secs, img));
            }

            var gearContainer = transform.Find("WyvernGearOverlays");
            if (gearContainer != null && owner != null)
            {
                var gears = owner.GetComponentsInChildren<LandingGear>(true);
                foreach (var gear in gears)
                {
                    if (gear == null)
                        continue;
                    var gearImg = gearContainer.Find(gear.name)?.GetComponent<Image>();
                    if (gearImg == null)
                        continue;
                    var idx = gearEntries.Count;
                    gearEntries.Add((gear, gearImg, false));
                    gear.onGearBreak += _ =>
                    {
                        var entry = gearEntries[idx];
                        entry.Broken = true;
                        gearEntries[idx] = entry;
                        WakeDisplay();
                    };
                }
            }

            BuildOverlays();
            if (motion != null)
                motion.AttachStatusDisplayController(this);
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
                tmp.enableWordWrapping = false;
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
            if (partImages.TryGetValue(part.name, out var partImg) && partImg != null && !PartDetached(part) &&
                part.hitPoints >= 99.5f)
            {
                partImg.color = new Color(1f, 1f, 0f, 0f);
            }
            if (part.name.StartsWith("gear_", StringComparison.Ordinal) && !PartDetached(part))
            {
                for (var i = 0; i < gearEntries.Count; i++)
                {
                    if (gearEntries[i].Gear != null && gearEntries[i].Gear.name == part.name)
                    {
                        var entry = gearEntries[i];
                        entry.Broken = false;
                        gearEntries[i] = entry;
                    }
                }
            }
        }

        private void WakeDisplay()
        {
            if (statusDisplay != null)
                statusDisplay.DisplayDamage();
        }

        private Sprite GetSprite(string key) =>
            spriteBank.TryGetValue(key, out var sprite) ? sprite : null;

        private void LateUpdate()
        {
            if (statusDisplay == null || aircraft == null || bgImage == null)
                return;

            var wingState = motion != null
                ? motion.CurrentWingState
                : new WyvernWingState { LeftPos = 1f, RightPos = 1f, LeftCommanded = 1f, RightCommanded = 1f };

            UpdateWingSideSilhouettes(true, wingState.LeftPos, bgWingL);
            UpdateWingSideSilhouettes(false, wingState.RightPos, bgWingR);

            var bgCol = bgImage.color;
            if (bgWingL != null) bgWingL.color = bgCol;
            if (bgWingR != null) bgWingR.color = bgCol;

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

            ApplyJammedTint(wingtipImageL, wingtipPartL, wingState.LeftJammed && !wingState.LeftDetached);
            ApplyJammedTint(wingtipImageR, wingtipPartR, wingState.RightJammed && !wingState.RightDetached);

            for (var i = 0; i < rollups.Count; i++)
            {
                var r = rollups[i];
                if (r.Primary == null || r.Img == null || PartDetached(r.Primary))
                    continue;
                var minRatio = Mathf.Clamp01(r.Primary.hitPoints / 100f);
                var anySecDamaged = false;
                for (var s = 0; s < r.Secondaries.Length; s++)
                {
                    var sec = r.Secondaries[s];
                    if (sec == null) continue;
                    var ratio = PartDetached(sec) ? 0f : Mathf.Clamp01(sec.hitPoints / 100f);
                    if (ratio < minRatio)
                    {
                        minRatio = ratio;
                        anySecDamaged = true;
                    }
                }
                if (anySecDamaged && minRatio < 0.995f)
                {
                    var dc = Mathf.Max(0f, (minRatio * 100f - 30f) / 70f);
                    var alpha = (1f - dc) * Mathf.Max(bgCol.a, 0.25f);
                    r.Img.color = new Color(1f, Mathf.Min(1f, dc * 2f), 0f, Mathf.Clamp01(alpha));
                }
            }

            for (var i = 0; i < gearEntries.Count; i++)
            {
                var g = gearEntries[i];
                if (g.Img == null)
                    continue;
                g.Img.enabled = g.Broken;
                if (g.Broken)
                    g.Img.color = new Color(0.95f, 0.20f, 0.20f, Mathf.Max(0.85f, bgCol.a));
            }

            for (var i = 0; i < detachedMarkers.Count; i++)
            {
                var m = detachedMarkers[i];
                var isDetached = m.Part != null && PartDetached(m.Part);
                if (isDetached != m.LastDetached)
                {
                    m.LastDetached = isDetached;
                    detachedMarkers[i] = m;
                    if (isDetached)
                    {
                        WakeDisplay();
                    }
                    else if (partImages.TryGetValue(m.Part.name, out var partImg) && partImg != null)
                    {
                        partImg.color = new Color(1f, 1f, 0f, 0f);
                    }
                }
                if (m.Marker.gameObject.activeSelf != isDetached)
                    m.Marker.gameObject.SetActive(isDetached);
                if (isDetached)
                {
                    if (partImages.TryGetValue(m.Part.name, out var partImg) && partImg != null)
                        partImg.color = new Color(0.75f, 0.05f, 0.18f, 1f);
                    var isLeft = m.Part.name.EndsWith("_L", StringComparison.Ordinal);
                    var isRight = m.Part.name.EndsWith("_R", StringComparison.Ordinal);
                    var pos = isLeft ? wingState.LeftPos : (isRight ? wingState.RightPos : 1f);
                    var uv = Vector2.Lerp(m.FoldedUv, m.SpreadUv, pos);
                    var anchor = new Vector2(uv.x, 1f - uv.y);
                    m.Marker.anchorMin = anchor;
                    m.Marker.anchorMax = anchor;
                }
            }
        }

        private void UpdateWingSideSilhouettes(bool isLeft, float pos, Image bgSide)
        {
            var side = isLeft ? "L" : "R";
            var state = pos >= 0.95f ? "spread" : (pos <= 0.05f ? "folded" : "transit");
            if (bgSide != null)
            {
                var bgSprite = GetSprite($"dmg_bg_{side}_{state}");
                if (bgSprite != null && bgSide.sprite != bgSprite)
                    bgSide.sprite = bgSprite;
            }

            var stepState = pos >= 0.5f ? "spread" : "folded";
            foreach (var partPrefix in new[] { "wingRoot", "wing1", "elevator" })
                AssignPartSprite($"{partPrefix}_{side}", $"dmg_{partPrefix}_{side}_{stepState}");
            foreach (var partPrefix in new[] { "wing2", "wingtip" })
                AssignPartSprite($"{partPrefix}_{side}", $"dmg_{partPrefix}_{side}_{state}");
        }

        private void AssignPartSprite(string partName, string spriteKey)
        {
            if (partImages.TryGetValue(partName, out var img) && img != null)
            {
                var sprite = GetSprite(spriteKey);
                if (sprite != null && img.sprite != sprite)
                    img.sprite = sprite;
            }
        }

        private static void ApplyJammedTint(Image img, UnitPart part, bool showJamTint)
        {
            if (img == null || part == null || !showJamTint)
                return;
            img.color = new Color(1.0f, 0.72f, 0.12f, 0.95f);
        }
    }
}