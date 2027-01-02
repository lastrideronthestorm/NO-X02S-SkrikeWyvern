using System.Globalization;
using HarmonyLib;
using NuclearOption.PhysicalHUD;
using NuclearOption.UIStyleSystem;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace Wyvern
{
    internal sealed class WyvernEmlHud : MonoBehaviour
    {
        private enum HudState
        {
            None,
            Empty,
            Recharging,
            Deploying,
            Safe,
            Ready
        }

        private const string CanvasHudObjectName = "WyvernEmlCooldownHud";
        private const string PhysicalHudObjectName = "WyvernEmlPhysicalHud";
        private const float ReadyFlashDuration = 1.4f;
        private const float PhysicalBarWidth = 8.5f;
        private const float PhysicalBarHeight = 0.30f;
        private const float PhysicalBarY = -5.35f;
        private const float PhysicalTextY = -4.1f;
        private const float PhysicalFontScale = 0.85f;
        private const float PhysicalTextAlpha = 0.85f;
        private const float PhysicalTrackAlpha = 0.16f;
        private const float PhysicalFillAlpha = 0.72f;

        private static readonly Vector2 PanelSize = new Vector2(236f, 38f);
        private static readonly Vector2 PhysicalFallbackAnchor = new Vector2(0.5f, 0.962f);
        private static readonly Vector2 LegacyAnchor = new Vector2(0.5f, 0.875f);
        private static readonly Color PlateColor = new Color(0.02f, 0.06f, 0.05f, 0.62f);
        private static readonly Color TrackColor = new Color(0.07f, 0.14f, 0.13f, 0.85f);
        private static readonly Color AmberColor = new Color(1f, 0.76f, 0.2f, 1f);
        private static readonly Color SafeColor = new Color(1f, 0.65f, 0.25f, 0.92f);
        private static readonly Color ReadyColor = new Color(0.32f, 0.96f, 1f, 1f);
        private static readonly Color FallbackAlertColor = new Color(1f, 0.32f, 0.28f, 1f);

        private static readonly AccessTools.FieldRef<FlightHud, Canvas> FlightHudCanvas =
            AccessTools.FieldRefAccess<FlightHud, Canvas>("canvas");
        private static readonly AccessTools.FieldRef<FlightHud, RawImage> FlightHudCompass =
            AccessTools.FieldRefAccess<FlightHud, RawImage>("compass");
        private static readonly AccessTools.FieldRef<PhysicalWeaponIndicator, TextMeshPro> PwiAmmoText =
            AccessTools.FieldRefAccess<PhysicalWeaponIndicator, TextMeshPro>("weaponAmmoText");
        private static readonly AccessTools.FieldRef<PhysicalWeaponIndicator, MeshRenderer> PwiWeaponImage =
            AccessTools.FieldRefAccess<PhysicalWeaponIndicator, MeshRenderer>("weaponImageRenderer");

        private static WyvernEmlHud instance;

        // Legacy / Corner / external top-center 2D canvas HUD
        private GameObject panelRoot;
        private RectTransform panelRect;
        private Image topBorder;
        private Image bottomBorder;
        private Image fillImage;
        private RectTransform fillRect;
        private TextMeshProUGUI statusText;
        private HudState lastCanvasState = HudState.None;
        private int lastCanvasTenths = -1;
        private Vector2 lastAnchor = new Vector2(-1f, -1f);

        // New 0.35 Physical 3D HUD (lower-right corner under Weapon UI, transparent background)
        private PhysicalWeaponIndicator cachedPwi;
        private GameObject physicalRoot;
        private TextMeshPro physicalText;
        private MeshRenderer physicalTrackRenderer;
        private MeshRenderer physicalFillRenderer;
        private Transform physicalFillTransform;
        private HudState lastPhysicalState = HudState.None;
        private int lastPhysicalTenths = -1;

        private WyvernArcSight sight;
        private Aircraft trackedAircraft;
        private WeaponStation trackedStation;
        private bool wasRecharging;
        private float readyFlashUntil;

        internal static void Initialize(GameObject host)
        {
            if (host == null || instance != null)
                return;
            instance = host.GetComponent<WyvernEmlHud>() ?? host.AddComponent<WyvernEmlHud>();
        }

        private void OnDestroy()
        {
            if (sight != null) Destroy(sight.transform.parent.gameObject);
            if (panelRoot != null)
                Destroy(panelRoot);
            if (physicalRoot != null)
                Destroy(physicalRoot);
            if (instance == this)
                instance = null;
        }

        private void LateUpdate()
        {
            if (!GameManager.GetLocalAircraft(out var aircraft) || aircraft == null || aircraft.disabled ||
                aircraft.definition == null || aircraft.definition.jsonKey != Bindings.AircraftId ||
                aircraft.cockpit == null || aircraft.cockpit.IsDetached() ||
                DynamicMap.mapMaximized ||
                GameplayUI.UIHidden || GameplayUI.GameIsPaused ||
                (CameraStateManager.i != null && CameraStateManager.i.followingUnit != aircraft) ||
                aircraft.weaponManager == null || aircraft.weaponStations == null)
            {
                HideAll();
                return;
            }

            var emlStation = FindEmlStation(aircraft);
            if (emlStation == null || emlStation.WeaponInfo == null)
            {
                ResetTracking();
                HideAll();
                return;
            }

            if (aircraft != trackedAircraft || emlStation != trackedStation)
            {
                trackedAircraft = aircraft;
                trackedStation = emlStation;
                wasRecharging = false;
                readyFlashUntil = 0f;
            }

            var isSelected = aircraft.weaponManager.currentWeaponStation == emlStation;
            var motion = aircraft.GetComponent<WyvernMotion>();
            var deployed = motion == null || motion.IsRailgunDeployed;
            var deployProgress = motion == null ? 1f : motion.RailgunDeployProgress;
            var interval = Mathf.Max(0.1f, emlStation.WeaponInfo.fireInterval);
            var elapsed = Time.timeSinceLevelLoad - emlStation.LastFiredTime;
            var hasFired = emlStation.LastFiredTime > 0f && elapsed >= 0f;
            var remaining = hasFired ? Mathf.Max(0f, interval - elapsed) : 0f;
            var isRecharging = emlStation.Ammo > 0 && hasFired && remaining > 0.02f && !emlStation.Ready();
            var safetyOn = emlStation.SafetyIsOn(aircraft);

            if (wasRecharging && !isRecharging && emlStation.Ammo > 0)
                readyFlashUntil = Time.unscaledTime + ReadyFlashDuration;
            wasRecharging = isRecharging;

            if (!isSelected && !isRecharging && Time.unscaledTime >= readyFlashUntil)
            {
                HideAll();
                return;
            }

            HudState state;
            int tenths = -1;
            Color accentColor;
            float fill;

            if (emlStation.Ammo <= 0)
            {
                state = HudState.Empty;
                accentColor = GetAlertColor();
                fill = 0f;
            }
            else if (isRecharging)
            {
                state = HudState.Recharging;
                tenths = Mathf.Max(1, Mathf.CeilToInt(remaining * 10f));
                accentColor = AmberColor;
                fill = Mathf.Clamp01(1f - remaining / interval);
            }
            else if (!deployed)
            {
                state = HudState.Deploying;
                accentColor = AmberColor;
                fill = deployProgress;
            }
            else if (safetyOn)
            {
                state = HudState.Safe;
                accentColor = SafeColor;
                fill = 1f;
            }
            else
            {
                state = HudState.Ready;
                accentColor = ReadyColor;
                fill = 1f;
            }

            var camera = Camera.main;
            if (isSelected && camera != null)
            {
                var local = WyvernFlightPlugin.GetRailgunBoresightDirection(aircraft, emlStation, motion, out var origin);
                var axis = aircraft.transform.TransformDirection(local);
                var targets = aircraft.weaponManager.GetTargetList();
                float range = 0f;
                float bestAlignment = 0f;
                if (targets != null)
                {
                    foreach (var target in targets)
                    {
                        if (target == null || target == aircraft) continue;
                        var delta = target.transform.position - origin;
                        var alignment = Vector3.Dot(axis, delta.normalized);
                        if (alignment <= bestAlignment) continue;
                        bestAlignment = alignment;
                        range = delta.magnitude;
                    }
                }
                var aim = origin + axis * (range > 0f ? range : 5000f);
                var point = camera.WorldToScreenPoint(aim);
                float radius = range > 0f ? WyvernArcSight.ProjectRadius(camera, aim) : 0f;
                if (sight == null) sight = WyvernArcSight.Create();
                sight.gameObject.SetActive(point.z > 0f);
                sight.Show(point, accentColor, state == HudState.Recharging ? fill : 1f,
                    state == HudState.Deploying, state == HudState.Empty, hasFired ? elapsed : 1f, radius);
            }
            else if (sight != null) sight.gameObject.SetActive(false);

            PhysicalWeaponIndicator pwi = null;
            var usePhysicalHmd =
                PlayerSettings.hudWeapons == 0 &&
                (HUDModeManager.i == null || HUDModeManager.i.IsPhysical3D) &&
                CameraStateManager.cameraMode == CameraMode.cockpit &&
                PhysicalHUDRoot.i != null && PhysicalHUDRoot.i.gameObject.activeInHierarchy &&
                TryResolvePhysicalWeaponIndicator(out pwi) &&
                pwi.gameObject.activeInHierarchy &&
                PwiAmmoText(pwi) != null && PwiAmmoText(pwi).enabled &&
                PwiWeaponImage(pwi) != null;

            if (usePhysicalHmd)
            {
                HideCanvas();
                UpdatePhysicalHud(pwi, state, tenths, accentColor, fill);
                return;
            }

            HidePhysical();
            var flightHud = FlightHud.i;
            var canvas = flightHud == null ? null : FlightHudCanvas(flightHud);
            if (canvas == null || !canvas.gameObject.activeInHierarchy)
            {
                HideCanvas();
                return;
            }
            UpdateCanvasHud(flightHud, canvas, state, tenths, accentColor, fill);
        }

        private void ResetTracking()
        {
            trackedAircraft = null;
            trackedStation = null;
            wasRecharging = false;
            readyFlashUntil = 0f;
        }

        private void HideAll()
        {
            if (sight != null) sight.gameObject.SetActive(false);
            HideCanvas();
            HidePhysical();
        }

        private void HideCanvas()
        {
            if (panelRoot != null && panelRoot.activeSelf)
                panelRoot.SetActive(false);
        }

        private void HidePhysical()
        {
            if (physicalRoot != null && physicalRoot.activeSelf)
                physicalRoot.SetActive(false);
        }

        private bool TryResolvePhysicalWeaponIndicator(out PhysicalWeaponIndicator pwi)
        {
            var root = PhysicalHUDRoot.i;
            if (root == null)
            {
                pwi = null;
                return false;
            }
            if (cachedPwi == null || !cachedPwi.transform.IsChildOf(root.transform))
                cachedPwi = root.GetComponentInChildren<PhysicalWeaponIndicator>(true);
            pwi = cachedPwi;
            return pwi != null;
        }

        private void UpdatePhysicalHud(PhysicalWeaponIndicator pwi, HudState state, int tenths, Color accentColor, float fill)
        {
            var ammoText = PwiAmmoText(pwi);
            var weaponImage = PwiWeaponImage(pwi);
            EnsurePhysicalUi(pwi, ammoText, weaponImage);
            if (physicalRoot == null)
                return;

            if (!physicalRoot.activeSelf)
                physicalRoot.SetActive(true);

            var targetFontSize = ammoText.fontSize * PhysicalFontScale;
            if (Mathf.Abs(physicalText.fontSize - targetFontSize) > 0.05f)
                physicalText.fontSize = targetFontSize;

            if (state != lastPhysicalState || tenths != lastPhysicalTenths)
            {
                string label;
                switch (state)
                {
                    case HudState.Empty:
                        label = "EML EMPTY";
                        break;
                    case HudState.Recharging:
                        label = "EML " + (tenths / 10f).ToString("0.0", CultureInfo.InvariantCulture) + "s";
                        break;
                    case HudState.Deploying:
                        label = "EML DEPLOY";
                        break;
                    case HudState.Safe:
                        label = "EML SAFE";
                        break;
                    default:
                        label = "EML READY";
                        break;
                }
                physicalText.text = label;
                physicalText.color = new Color(accentColor.r, accentColor.g, accentColor.b, PhysicalTextAlpha);
                HUDMeshRendererHelper.SetColor(physicalTrackRenderer,
                    new Color(accentColor.r, accentColor.g, accentColor.b, PhysicalTrackAlpha));
                HUDMeshRendererHelper.SetColor(physicalFillRenderer,
                    new Color(accentColor.r, accentColor.g, accentColor.b, PhysicalFillAlpha));
                lastPhysicalState = state;
                lastPhysicalTenths = tenths;
            }

            var clampedFill = Mathf.Clamp01(fill);
            var showFill = clampedFill > 0.001f;
            if (physicalFillRenderer.enabled != showFill)
                physicalFillRenderer.enabled = showFill;
            if (showFill)
            {
                var w = PhysicalBarWidth * clampedFill;
                physicalFillTransform.localPosition = new Vector3(w * 0.5f, PhysicalBarY, -0.01f);
                physicalFillTransform.localScale = new Vector3(w, PhysicalBarHeight, 1f);
            }
        }

        private void EnsurePhysicalUi(PhysicalWeaponIndicator pwi, TextMeshPro ammoText, MeshRenderer weaponImage)
        {
            if (physicalRoot != null && physicalRoot.transform.parent == pwi.transform)
                return;

            if (physicalRoot != null)
                Destroy(physicalRoot);

            var meshFilter = weaponImage.GetComponent<MeshFilter>();
            if (ammoText == null || meshFilter == null || meshFilter.sharedMesh == null || weaponImage.sharedMaterial == null)
                return;

            physicalRoot = new GameObject(PhysicalHudObjectName);
            physicalRoot.layer = pwi.gameObject.layer;
            physicalRoot.transform.SetParent(pwi.transform, false);
            physicalRoot.transform.localPosition = Vector3.zero;
            physicalRoot.transform.localRotation = Quaternion.identity;
            physicalRoot.transform.localScale = Vector3.one;

            var textGo = Instantiate(ammoText.gameObject, physicalRoot.transform, false);
            textGo.name = "EmlPhysicalText";
            textGo.layer = pwi.gameObject.layer;
            for (var i = textGo.transform.childCount - 1; i >= 0; i--)
                Destroy(textGo.transform.GetChild(i).gameObject);

            physicalText = textGo.GetComponent<TextMeshPro>();
            foreach (var mb in textGo.GetComponents<MonoBehaviour>())
            {
                if (mb != null && mb != physicalText)
                    Destroy(mb);
            }

            var textRect = textGo.GetComponent<RectTransform>();
            textRect.anchorMin = new Vector2(0.5f, 0.5f);
            textRect.anchorMax = new Vector2(0.5f, 0.5f);
            textRect.pivot = new Vector2(0f, 0.5f);
            textRect.anchoredPosition = new Vector2(0f, PhysicalTextY);
            textRect.sizeDelta = new Vector2(24f, 4f);
            textRect.localRotation = Quaternion.identity;
            textRect.localScale = Vector3.one;

            physicalText.fontSize = ammoText.fontSize * PhysicalFontScale;
            physicalText.alignment = TextAlignmentOptions.MidlineLeft;
            physicalText.textWrappingMode = TextWrappingModes.NoWrap;
            physicalText.overflowMode = TextOverflowModes.Overflow;
            physicalText.text = string.Empty;
            physicalText.enabled = true;

            physicalTrackRenderer = CreatePhysicalQuad("EmlBarTrack", physicalRoot.transform, pwi.gameObject.layer,
                meshFilter.sharedMesh, weaponImage.sharedMaterial,
                new Vector3(PhysicalBarWidth * 0.5f, PhysicalBarY, 0f),
                new Vector3(PhysicalBarWidth, PhysicalBarHeight, 1f),
                new Color(ReadyColor.r, ReadyColor.g, ReadyColor.b, PhysicalTrackAlpha));

            physicalFillRenderer = CreatePhysicalQuad("EmlBarFill", physicalRoot.transform, pwi.gameObject.layer,
                meshFilter.sharedMesh, weaponImage.sharedMaterial,
                new Vector3(PhysicalBarWidth * 0.5f, PhysicalBarY, -0.01f),
                new Vector3(PhysicalBarWidth, PhysicalBarHeight, 1f),
                new Color(ReadyColor.r, ReadyColor.g, ReadyColor.b, PhysicalFillAlpha));
            physicalFillTransform = physicalFillRenderer.transform;

            lastPhysicalState = HudState.None;
            lastPhysicalTenths = -1;
            physicalRoot.SetActive(false);
        }

        private static MeshRenderer CreatePhysicalQuad(string name, Transform parent, int layer,
            Mesh mesh, Material material, Vector3 localPos, Vector3 localScale, Color color)
        {
            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            go.layer = layer;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = localScale;

            var filter = go.GetComponent<MeshFilter>();
            filter.sharedMesh = mesh;

            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;

            HUDMeshRendererHelper.SetBaseMap(renderer, Texture2D.whiteTexture);
            HUDMeshRendererHelper.SetBaseMapST(renderer, new Vector4(1f, 1f, 0f, 0f));
            HUDMeshRendererHelper.SetColor(renderer, color);
            return renderer;
        }

        private void UpdateCanvasHud(FlightHud flightHud, Canvas canvas, HudState state, int tenths, Color accentColor, float fill)
        {
            EnsureCanvasUi(flightHud, canvas);
            if (panelRoot == null)
                return;

            var compass = FlightHudCompass(flightHud);
            var useLegacyAnchor = HUDModeManager.i != null && !HUDModeManager.i.IsPhysical3D &&
                compass != null && compass.gameObject.activeInHierarchy;
            var targetAnchor = useLegacyAnchor ? LegacyAnchor : PhysicalFallbackAnchor;
            if (targetAnchor != lastAnchor)
            {
                panelRect.anchorMin = targetAnchor;
                panelRect.anchorMax = targetAnchor;
                panelRect.anchoredPosition = Vector2.zero;
                lastAnchor = targetAnchor;
            }

            if (!panelRoot.activeSelf)
                panelRoot.SetActive(true);

            string label = null;
            if (state == HudState.Empty && state != lastCanvasState)
                label = "EML  EMPTY";
            else if (state == HudState.Recharging && (state != lastCanvasState || tenths != lastCanvasTenths))
                label = "EML  RECHARGE  " + (tenths / 10f).ToString("0.0", CultureInfo.InvariantCulture) + "s";
            else if (state == HudState.Deploying && state != lastCanvasState)
                label = "EML  DEPLOYING";
            else if (state == HudState.Safe && state != lastCanvasState)
                label = "EML  SAFE";
            else if (state == HudState.Ready && state != lastCanvasState)
                label = "EML  READY";

            if (label != null)
            {
                statusText.text = label;
                statusText.color = accentColor;
                var borderColor = new Color(accentColor.r, accentColor.g, accentColor.b, 0.72f);
                topBorder.color = borderColor;
                bottomBorder.color = borderColor;
                fillImage.color = accentColor;
            }

            fillRect.anchorMax = new Vector2(Mathf.Clamp01(fill), 1f);
            lastCanvasState = state;
            lastCanvasTenths = tenths;
        }

        private static WeaponStation FindEmlStation(Aircraft aircraft)
        {
            var stations = aircraft.weaponStations;
            for (var i = 0; i < stations.Count; i++)
            {
                var station = stations[i];
                if (station != null && station.WeaponInfo != null &&
                    station.WeaponInfo.shortName == Bindings.RailgunShortName)
                    return station;
            }
            return null;
        }

        private static Color GetAlertColor()
        {
            var theme = ThemeManager.Active;
            var colorTheme = theme == null ? null : theme.ColorTheme;
            return colorTheme == null ? FallbackAlertColor : colorTheme.Alert;
        }

        private static TMP_FontAsset ResolveHudFont(FlightHud flightHud)
        {
            var font = flightHud.GetComponentInChildren<TMP_Text>(true)?.font;
            if (font != null)
                return font;
            if (CombatHUD.i != null)
            {
                font = CombatHUD.i.GetComponentInChildren<TMP_Text>(true)?.font;
                if (font != null)
                    return font;
            }
            return TMP_Settings.defaultFontAsset;
        }

        private void EnsureCanvasUi(FlightHud flightHud, Canvas canvas)
        {
            if (panelRoot != null && panelRoot.transform.parent == canvas.transform)
                return;

            if (panelRoot != null)
                Destroy(panelRoot);

            panelRoot = new GameObject(CanvasHudObjectName, typeof(RectTransform), typeof(Image));
            panelRect = panelRoot.GetComponent<RectTransform>();
            panelRect.SetParent(canvas.transform, false);
            panelRect.anchorMin = PhysicalFallbackAnchor;
            panelRect.anchorMax = PhysicalFallbackAnchor;
            panelRect.pivot = new Vector2(0.5f, 0.5f);
            panelRect.sizeDelta = PanelSize;
            panelRect.anchoredPosition = Vector2.zero;
            panelRoot.transform.SetAsLastSibling();

            var plate = panelRoot.GetComponent<Image>();
            plate.sprite = null;
            plate.type = Image.Type.Simple;
            plate.color = PlateColor;
            plate.raycastTarget = false;

            topBorder = CreateBar("TopBorder", panelRect,
                new Vector2(0f, 1f), new Vector2(1f, 1f),
                new Vector2(0f, -1.5f), Vector2.zero, ReadyColor);
            bottomBorder = CreateBar("BottomBorder", panelRect,
                new Vector2(0f, 0f), new Vector2(1f, 0f),
                Vector2.zero, new Vector2(0f, 1.5f), ReadyColor);

            var labelGo = new GameObject("EmlStatusText", typeof(RectTransform), typeof(TextMeshProUGUI));
            var labelRect = labelGo.GetComponent<RectTransform>();
            labelRect.SetParent(panelRect, false);
            labelRect.anchorMin = new Vector2(0f, 0f);
            labelRect.anchorMax = new Vector2(1f, 1f);
            labelRect.offsetMin = new Vector2(6f, 11f);
            labelRect.offsetMax = new Vector2(-6f, -2f);

            statusText = labelGo.GetComponent<TextMeshProUGUI>();
            var font = ResolveHudFont(flightHud);
            if (font != null)
                statusText.font = font;
            statusText.fontSize = 17f;
            statusText.fontStyle = FontStyles.Bold;
            statusText.alignment = TextAlignmentOptions.Center;
            statusText.textWrappingMode = TextWrappingModes.NoWrap;
            statusText.overflowMode = TextOverflowModes.Overflow;
            statusText.raycastTarget = false;
            statusText.color = ReadyColor;
            statusText.text = string.Empty;

            var trackGo = new GameObject("ProgressTrack", typeof(RectTransform), typeof(Image));
            var trackRect = trackGo.GetComponent<RectTransform>();
            trackRect.SetParent(panelRect, false);
            trackRect.anchorMin = new Vector2(0f, 0f);
            trackRect.anchorMax = new Vector2(1f, 0f);
            trackRect.offsetMin = new Vector2(8f, 4f);
            trackRect.offsetMax = new Vector2(-8f, 10f);

            var trackImage = trackGo.GetComponent<Image>();
            trackImage.sprite = null;
            trackImage.type = Image.Type.Simple;
            trackImage.color = TrackColor;
            trackImage.raycastTarget = false;

            var fillGo = new GameObject("ProgressFill", typeof(RectTransform), typeof(Image));
            fillRect = fillGo.GetComponent<RectTransform>();
            fillRect.SetParent(trackRect, false);
            fillRect.anchorMin = Vector2.zero;
            fillRect.anchorMax = Vector2.one;
            fillRect.offsetMin = Vector2.zero;
            fillRect.offsetMax = Vector2.zero;

            fillImage = fillGo.GetComponent<Image>();
            fillImage.sprite = null;
            fillImage.type = Image.Type.Simple;
            fillImage.color = ReadyColor;
            fillImage.raycastTarget = false;

            lastCanvasState = HudState.None;
            lastCanvasTenths = -1;
            lastAnchor = new Vector2(-1f, -1f);
            panelRoot.SetActive(false);
        }

        private static Image CreateBar(string name, RectTransform parent,
            Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            var rect = go.GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.offsetMin = offsetMin;
            rect.offsetMax = offsetMax;

            var img = go.GetComponent<Image>();
            img.sprite = null;
            img.type = Image.Type.Simple;
            img.color = color;
            img.raycastTarget = false;
            return img;
        }
    }
}
