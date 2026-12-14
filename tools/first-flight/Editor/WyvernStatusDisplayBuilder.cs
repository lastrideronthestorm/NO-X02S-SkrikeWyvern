using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Wyvern;
using Object = UnityEngine.Object;

public static partial class WyvernFirstFlight
{
    private const string DamageUiAssets = ModPath + "/Icons/DamageUi";

    private static readonly Dictionary<string, string> DefaultDamagePartSprites =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["nose"] = "dmg_nose",
            ["cockpit"] = "dmg_cockpit",
            ["fuselage_F"] = "dmg_fuselage_F",
            ["Multirole1"] = "dmg_Multirole1",
            ["fuselage_R"] = "dmg_fuselage_R",
            ["tail"] = "dmg_tail",
            ["engine_L"] = "dmg_engine_L",
            ["engine_R"] = "dmg_engine_R",
            ["nozzle_L"] = "dmg_nozzle_L",
            ["nozzle_R"] = "dmg_nozzle_R",
            ["gearbay_L"] = "dmg_gearbay_L",
            ["gearbay_R"] = "dmg_gearbay_R",
            ["tail_L"] = "dmg_tail_L",
            ["tail_R"] = "dmg_tail_R",
            ["wingRoot_L"] = "dmg_wingRoot_L_spread",
            ["wingRoot_R"] = "dmg_wingRoot_R_spread",
            ["wing1_L"] = "dmg_wing1_L_spread",
            ["wing1_R"] = "dmg_wing1_R_spread",
            ["wing2_L"] = "dmg_wing2_L_spread",
            ["wing2_R"] = "dmg_wing2_R_spread",
            ["wingtip_L"] = "dmg_wingtip_L_spread",
            ["wingtip_R"] = "dmg_wingtip_R_spread",
            ["elevator_L"] = "dmg_elevator_L_spread",
            ["elevator_R"] = "dmg_elevator_R_spread",
        };

    private static readonly string[] BankedSpriteKeys =
    {
        "dmg_bg_body",
        "dmg_bg_L_spread",
        "dmg_bg_L_folded",
        "dmg_bg_L_transit",
        "dmg_bg_R_spread",
        "dmg_bg_R_folded",
        "dmg_bg_R_transit",
        "dmg_wingRoot_L_spread",
        "dmg_wingRoot_L_folded",
        "dmg_wingRoot_R_spread",
        "dmg_wingRoot_R_folded",
        "dmg_wing1_L_spread",
        "dmg_wing1_L_folded",
        "dmg_wing1_R_spread",
        "dmg_wing1_R_folded",
        "dmg_wing2_L_spread",
        "dmg_wing2_L_folded",
        "dmg_wing2_L_transit",
        "dmg_wing2_R_spread",
        "dmg_wing2_R_folded",
        "dmg_wing2_R_transit",
        "dmg_wingtip_L_spread",
        "dmg_wingtip_L_folded",
        "dmg_wingtip_L_transit",
        "dmg_wingtip_R_spread",
        "dmg_wingtip_R_folded",
        "dmg_wingtip_R_transit",
        "dmg_elevator_L_spread",
        "dmg_elevator_L_folded",
        "dmg_elevator_R_spread",
        "dmg_elevator_R_folded",
        "dmg_gear_F",
        "dmg_gear_L",
        "dmg_gear_R",
    };

    private static void FitStatusDisplayTemplate(GameObject root)
    {
        var stockPath = Stock + "GameObject/StatusDisplay_Multirole1_PLACEHOLDER.prefab";
        var stockTemplate = RequireAsset<GameObject>(stockPath);
        var template = (GameObject)PrefabUtility.InstantiatePrefab(stockTemplate, root.transform);
        PrefabUtility.UnpackPrefabInstance(template, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        template.name = Bindings.StatusDisplayTemplate;
        template.SetActive(false);

        var statusDisplay = template.GetComponent<StatusDisplay>()
            ?? throw new InvalidOperationException("Cloned StatusDisplay template is missing StatusDisplay component.");
        var so = new SerializedObject(statusDisplay);
        var bgImage = so.FindProperty("aircraftBackground").objectReferenceValue as Image
            ?? throw new InvalidOperationException("Missing aircraftBackground Image on StatusDisplay template.");

        bgImage.sprite = LoadDamageSprite("dmg_bg_body");
        bgImage.preserveAspect = true;
        bgImage.raycastTarget = false;

        var uiMaterial = bgImage.material;
        var uiLayer = template.layer;

        void StretchFullFrame(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.localRotation = Quaternion.identity;
            rt.localScale = Vector3.one;
        }

        Image CreateOverlayImage(string name, Transform parent, Sprite sprite, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image)) { layer = uiLayer };
            go.transform.SetParent(parent, false);
            var image = go.GetComponent<Image>();
            image.sprite = sprite;
            image.material = uiMaterial;
            image.color = color;
            image.preserveAspect = true;
            image.raycastTarget = false;
            StretchFullFrame(image.rectTransform);
            return image;
        }

        var bgWingL = CreateOverlayImage("BgWing_L", template.transform, LoadDamageSprite("dmg_bg_L_spread"), bgImage.color);
        var bgWingR = CreateOverlayImage("BgWing_R", template.transform, LoadDamageSprite("dmg_bg_R_spread"), bgImage.color);
        bgWingL.transform.SetSiblingIndex(0);
        bgWingR.transform.SetSiblingIndex(1);

        var displays = so.FindProperty("statusDisplays");
        var matchedNames = new HashSet<string>(StringComparer.Ordinal);
        for (var i = displays.arraySize - 1; i >= 0; i--)
        {
            var elem = displays.GetArrayElementAtIndex(i);
            var partImage = elem.FindPropertyRelative("partImage").objectReferenceValue as Image;
            if (partImage == null)
            {
                displays.DeleteArrayElementAtIndex(i);
                continue;
            }
            var partName = partImage.gameObject.name;
            if (!DefaultDamagePartSprites.TryGetValue(partName, out var spriteKey))
            {
                var unmappedGo = partImage.gameObject;
                elem.FindPropertyRelative("partImage").objectReferenceValue = null;
                displays.DeleteArrayElementAtIndex(i);
                Object.DestroyImmediate(unmappedGo);
                continue;
            }

            partImage.sprite = LoadDamageSprite(spriteKey);
            partImage.material = uiMaterial;
            partImage.color = new Color(1f, 1f, 0f, 0f);
            partImage.preserveAspect = true;
            partImage.raycastTarget = false;
            StretchFullFrame(partImage.rectTransform);
            matchedNames.Add(partName);
        }

        foreach (var pair in DefaultDamagePartSprites)
        {
            if (matchedNames.Contains(pair.Key))
                continue;
            var addedImage = CreateOverlayImage(pair.Key, template.transform, LoadDamageSprite(pair.Value),
                new Color(1f, 1f, 0f, 0f));
            var newIndex = displays.arraySize;
            displays.InsertArrayElementAtIndex(newIndex);
            var newElem = displays.GetArrayElementAtIndex(newIndex);
            newElem.FindPropertyRelative("partImage").objectReferenceValue = addedImage;
            newElem.FindPropertyRelative("redStatusThreshold").floatValue = 30f;
            matchedNames.Add(pair.Key);
        }

        var gearContainer = new GameObject("WyvernGearOverlays", typeof(RectTransform)) { layer = uiLayer };
        gearContainer.transform.SetParent(template.transform, false);
        StretchFullFrame(gearContainer.GetComponent<RectTransform>());
        foreach (var (gearName, spriteKey) in new[]
        {
            ("gear_F_sprung", "dmg_gear_F"),
            ("gear_L_sprung", "dmg_gear_L"),
            ("gear_R_sprung", "dmg_gear_R"),
        })
        {
            var gearImg = CreateOverlayImage(gearName, gearContainer.transform, LoadDamageSprite(spriteKey),
                new Color(0.95f, 0.22f, 0.22f, 0f));
            gearImg.enabled = false;
        }

        var failureIndicators = so.FindProperty("failureIndicators");
        for (var i = 0; i < failureIndicators.arraySize; i++)
        {
            var ind = failureIndicators.GetArrayElementAtIndex(i).objectReferenceValue as GameObject;
            if (ind == null)
                continue;
            var rt = ind.GetComponent<RectTransform>();
            if (rt != null)
            {
                if (ind.name == "ENGINE FIRE L")
                {
                    rt.anchoredPosition = new Vector2(-14f, -86f);
                    rt.sizeDelta = new Vector2(14f, 48f);
                }
                else if (ind.name == "ENGINE FIRE R")
                {
                    rt.anchoredPosition = new Vector2(14f, -86f);
                    rt.sizeDelta = new Vector2(14f, 48f);
                }
            }
            ind.transform.SetAsLastSibling();
        }

        var bank = new GameObject(Bindings.StatusSpriteBank, typeof(RectTransform)) { layer = uiLayer };
        bank.transform.SetParent(template.transform, false);
        bank.SetActive(false);
        foreach (var key in BankedSpriteKeys)
        {
            CreateOverlayImage(key, bank.transform, LoadDamageSprite(key), Color.clear);
        }

        so.ApplyModifiedPropertiesWithoutUndo();
        Debug.Log($"[Wyvern damage-ui] Built {Bindings.StatusDisplayTemplate} with {matchedNames.Count} mapped parts, " +
            $"3 gear overlays, and {BankedSpriteKeys.Length} banked sprites.");
    }

    private static Sprite LoadDamageSprite(string key)
    {
        var assetPath = $"{DamageUiAssets}/{key}.png";
        if (!File.Exists(assetPath))
            throw new FileNotFoundException($"Missing Damage UI sprite at {assetPath}");
        AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
        var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter
            ?? throw new InvalidOperationException($"Expected TextureImporter for {assetPath}");
        if (importer.textureType != TextureImporterType.Sprite ||
            importer.spriteImportMode != SpriteImportMode.Single ||
            !importer.alphaIsTransparency ||
            importer.mipmapEnabled ||
            importer.filterMode != FilterMode.Bilinear ||
            importer.textureCompression != TextureImporterCompression.Uncompressed)
        {
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spritePixelsPerUnit = 100f;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.filterMode = FilterMode.Bilinear;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.SaveAndReimport();
        }
        return RequireAsset<Sprite>(assetPath);
    }
}