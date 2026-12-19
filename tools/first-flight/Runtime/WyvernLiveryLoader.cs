using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Wyvern
{
    internal enum WyvernMaterialSlot
    {
        Ext1,
        Ext2,
        Ext3,
        Engine
    }

    internal sealed class WyvernLiveryPack
    {
        internal string Name;
        internal string Author;
        internal int SlotIndex;
        internal Texture2D Ext1;
        internal Texture2D Ext2;
        internal Texture2D Ext3;
        internal Texture2D Engine;
        internal Color Ext1Tint = Color.white;
        internal Color Ext2Tint = Color.white;
        internal Color Ext3Tint = Color.white;
        internal Color EngineTint = Color.white;

        internal Texture2D TextureFor(WyvernMaterialSlot slot)
        {
            switch (slot)
            {
                case WyvernMaterialSlot.Ext1: return Ext1;
                case WyvernMaterialSlot.Ext2: return Ext2;
                case WyvernMaterialSlot.Ext3: return Ext3;
                case WyvernMaterialSlot.Engine: return Engine;
                default: return null;
            }
        }

        internal Color TintFor(WyvernMaterialSlot slot)
        {
            switch (slot)
            {
                case WyvernMaterialSlot.Ext1: return Ext1Tint;
                case WyvernMaterialSlot.Ext2: return Ext2Tint;
                case WyvernMaterialSlot.Ext3: return Ext3Tint;
                case WyvernMaterialSlot.Engine: return EngineTint;
                default: return Color.white;
            }
        }
    }

    internal static class WyvernLiveryLoader
    {
        private static readonly Dictionary<int, WyvernLiveryPack> Packs = new Dictionary<int, WyvernLiveryPack>();
        private static bool initialized;
        private static bool migratedBaseTemplate;

        internal static void Initialize()
        {
            if (initialized)
                return;
            initialized = true;
            Packs.Clear();

            var pluginDir = Path.GetDirectoryName(typeof(WyvernFlightPlugin).Assembly.Location);
            if (string.IsNullOrEmpty(pluginDir))
                return;

            var parentDir = Directory.GetParent(pluginDir)?.FullName;
            var localRoot = Path.Combine(pluginDir, "WyvernLiveries");
            if (!string.IsNullOrEmpty(parentDir))
            {
                var parentRoot = Path.Combine(parentDir, "WyvernLiveries");
                if (!string.Equals(parentRoot, localRoot, StringComparison.OrdinalIgnoreCase))
                    LoadDirectory(parentRoot);
            }
            LoadDirectory(localRoot);
        }

        private static void LoadDirectory(string root)
        {
            if (!Directory.Exists(root))
                return;

            var directories = Directory.GetDirectories(root);
            Array.Sort(directories, StringComparer.OrdinalIgnoreCase);
            foreach (var dir in directories)
            {
                try
                {
                    var pack = LoadPack(dir);
                    if (pack == null)
                        continue;
                    // Older releases installed the editable base template over preset 1.
                    // Keep its files intact while exposing it in the new template slot.
                    if (pack.SlotIndex == 1 && pack.Name == "X-02S Base Template" &&
                        pack.Author == "X-02S Base Texture Template")
                    {
                        pack.SlotIndex = 4;
                        if (Packs.ContainsKey(4))
                            continue;
                        migratedBaseTemplate = true;
                    }
                    else if (pack.SlotIndex == 4 && migratedBaseTemplate &&
                        pack.Name == "X-02S Base Template" && pack.Author == "X-02S Base Texture Template")
                        continue;
                    Packs[pack.SlotIndex] = pack;
                    WyvernFlightPlugin.FlightLog?.LogInfo(
                        $"Loaded custom X-02S livery slot {pack.SlotIndex}: '{pack.Name}' " +
                        $"(ext1={pack.Ext1 != null}, ext2={pack.Ext2 != null}, ext3={pack.Ext3 != null}, engine={pack.Engine != null}).");
                }
                catch (Exception error)
                {
                    WyvernFlightPlugin.FlightLog?.LogWarning($"Skipped custom livery folder '{dir}': {error.Message}");
                }
            }
        }

        internal static bool TryGetPack(int slotIndex, out WyvernLiveryPack pack)
        {
            Initialize();
            return Packs.TryGetValue(slotIndex, out pack);
        }

        internal static IEnumerable<int> Slots
        {
            get { Initialize(); return Packs.Keys; }
        }

        private static WyvernLiveryPack LoadPack(string directory)
        {
            var folderName = Path.GetFileName(directory);
            var jsonPath = Path.Combine(directory, "livery.json");
            var json = File.Exists(jsonPath) ? File.ReadAllText(jsonPath) : string.Empty;

            var slot = ParseIntField(json, "slotIndex");
            if (!slot.HasValue)
            {
                var prefix = Regex.Match(folderName, @"^(\d+)");
                if (!prefix.Success || !int.TryParse(prefix.Groups[1].Value, NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out var parsed))
                {
                    return null;
                }
                slot = parsed;
            }

            var ext1 = LoadTexture(Path.Combine(directory, "ext1.png"), folderName + "_ext1");
            var ext2 = LoadTexture(Path.Combine(directory, "ext2.png"), folderName + "_ext2");
            var ext3 = LoadTexture(Path.Combine(directory, "ext3.png"), folderName + "_ext3");
            var engine = LoadTexture(Path.Combine(directory, "engine.png"), folderName + "_engine");

            var ext1Tint = ParseColorField(json, "ext1Tint");
            var ext2Tint = ParseColorField(json, "ext2Tint");
            var ext3Tint = ParseColorField(json, "ext3Tint");
            var engineTint = ParseColorField(json, "engineTint");

            if (ext1 == null && ext2 == null && ext3 == null && engine == null &&
                !ext1Tint.HasValue && !ext2Tint.HasValue && !ext3Tint.HasValue && !engineTint.HasValue)
            {
                return null;
            }

            return new WyvernLiveryPack
            {
                Name = ParseStringField(json, "name") ?? folderName,
                Author = ParseStringField(json, "author") ?? string.Empty,
                SlotIndex = slot.Value,
                Ext1 = ext1,
                Ext2 = ext2,
                Ext3 = ext3,
                Engine = engine,
                Ext1Tint = ext1Tint ?? Color.white,
                Ext2Tint = ext2Tint ?? Color.white,
                Ext3Tint = ext3Tint ?? (ext3 == null ? (ext2Tint ?? ext1Tint ?? Color.white) : Color.white),
                EngineTint = engineTint ?? Color.white,
            };
        }

        private static Texture2D LoadTexture(string path, string name)
        {
#if WYVERN_PORTABLE
            bool encrypted = File.Exists(path + ".sealed");
            if (!encrypted && !File.Exists(path))
                return null;
            var bytes = encrypted ? WyvernVault.Open(File.ReadAllBytes(path + ".sealed")) : File.ReadAllBytes(path);
#else
            if (!File.Exists(path)) return null;
            var bytes = File.ReadAllBytes(path);
#endif
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true, false)
            {
                name = name,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 8,
                wrapMode = TextureWrapMode.Repeat,
            };
            bool decoded;
            try { decoded = ImageConversion.LoadImage(texture, bytes, true); }
            finally { Array.Clear(bytes, 0, bytes.Length); }
            if (!decoded)
            {
                UnityEngine.Object.Destroy(texture);
                throw new InvalidOperationException("Could not decode PNG: " + path);
            }
            return texture;
        }

        private static string ParseStringField(string json, string key)
        {
            if (string.IsNullOrEmpty(json))
                return null;
            var match = Regex.Match(json, "\"" + Regex.Escape(key) + "\"\\s*:\\s*\"([^\"]*)\"");
            return match.Success ? match.Groups[1].Value : null;
        }

        private static int? ParseIntField(string json, string key)
        {
            if (string.IsNullOrEmpty(json))
                return null;
            var match = Regex.Match(json, "\"" + Regex.Escape(key) + "\"\\s*:\\s*(-?\\d+)");
            if (match.Success && int.TryParse(match.Groups[1].Value, NumberStyles.Integer,
                CultureInfo.InvariantCulture, out var value))
                return value;
            return null;
        }

        private static Color? ParseColorField(string json, string key)
        {
            var hex = ParseStringField(json, key);
            if (string.IsNullOrEmpty(hex))
                return null;
            return ColorUtility.TryParseHtmlString(hex, out var parsed) ? parsed : (Color?)null;
        }
    }
}
