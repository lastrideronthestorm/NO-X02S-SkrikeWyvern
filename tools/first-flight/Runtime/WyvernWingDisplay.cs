using System;
using System.IO;
using System.IO.Compression;
using UnityEngine;

namespace Wyvern
{
    // Frames use the same aircraft canvas and pivot for both the HUD and the MFD.
    internal static class WyvernWingDisplay
    {
        const int Tile = 192, Grid = 8, Width = Grid * Tile, Count = Grid * Grid;
        internal static readonly string[] Parts = { "wingRoot", "wing1", "elevator", "wing2", "wingtip" };
        static readonly Sprite[,] frames = new Sprite[14, Count];
        static bool loaded;
        static readonly Texture2D[] schematic = new Texture2D[3];
        internal static Texture2D SchematicMask(int side)
        {
            if (!loaded || schematic[side] == null) Load();
            return schematic[side];
        }
        static readonly int BaseMap = Shader.PropertyToID("_BaseMap");
        static readonly int EmissionMap = Shader.PropertyToID("_EmissionMap");
        static readonly int BaseST = Shader.PropertyToID("_BaseMap_ST");
        static readonly int EmissionST = Shader.PropertyToID("_EmissionMap_ST");

        internal static int Frame(float spread) => Mathf.RoundToInt((1f - Mathf.Clamp01(spread)) * (Count - 1));

        internal static Sprite Get(bool left, int layer, int frame)
        {
            int row = (left ? 0 : 7) + layer;
            if (!loaded || frames[row,frame] == null) Load();
            return frames[row,frame];
        }

        static void Load()
        {
            using (var source = typeof(WyvernWingDisplay).Assembly.GetManifestResourceStream("Wyvern.WingFrames"))
            {
                if (source == null) throw new InvalidDataException("Missing Wyvern.WingFrames");
                using (var deflate = new DeflateStream(source, CompressionMode.Decompress))
                using (var reader = new BinaryReader(deflate))
                {
                    for (int row = 0; row < 14; row++)
                    {
                        var bytes = reader.ReadBytes(Width * Width);
                        if (bytes.Length != Width * Width) throw new EndOfStreamException();
                        bool cockpit = row % 7 < 2;
                        var atlas = new Texture2D(Width, Width, cockpit ? TextureFormat.RGBA32 : TextureFormat.Alpha8, false, true)
                        {
                            name = "Wyvern wing masks " + row, wrapMode = TextureWrapMode.Clamp,
                            filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave
                        };
                        if (cockpit)
                        {
                            // URP reads emission from RGB. Preserve sprite coverage for the HUD.
                            var pixels = new Color32[bytes.Length];
                            for (int p = 0; p < pixels.Length; p++)
                            {
                                byte light = bytes[p] == 0 ? (byte)0 : (byte)255;
                                pixels[p] = new Color32(light, light, light, bytes[p]);
                            }
                            atlas.SetPixels32(pixels);
                        }
                        else atlas.LoadRawTextureData(bytes);
                        atlas.Apply(false, true);
                        for (int i = 0; i < Count; i++)
                        {
                            var rect = new Rect(i % Grid * Tile, i / Grid * Tile, Tile, Tile);
                            var sprite = Sprite.Create(atlas, rect, new Vector2(.5f,.5f), 100f, 0, SpriteMeshType.FullRect);
                            sprite.hideFlags = HideFlags.HideAndDontSave;
                            frames[row,i] = sprite;
                        }
                    }
                    for (int side = 0; side < 3; side++)
                    {
                        var alpha = reader.ReadBytes(512 * 512);
                        if (alpha.Length != 512 * 512) throw new EndOfStreamException();
                        var pixels = new Color32[alpha.Length];
                        for (int p = 0; p < pixels.Length; p++)
                        {
                            byte light = alpha[p] == 0 ? (byte)0 : (byte)255;
                            pixels[p] = new Color32(light, light, light, alpha[p]);
                        }
                        var texture = new Texture2D(512,512,TextureFormat.RGBA32,false,true)
                            { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
                        texture.SetPixels32(pixels);
                        texture.Apply(false,true);
                        schematic[side] = texture;
                    }
                }
            }
            loaded = true;
        }

        internal static void Bind(MaterialPropertyBlock properties, bool left, float spread, bool detached)
        {
            int i = Frame(spread);
            var sprite = Get(left, detached ? 1 : 0, i);
            float tile = 1f / Grid;
            var uv = new Vector4(tile, tile, i % Grid * tile, i / Grid * tile);
            properties.SetTexture(BaseMap, sprite.texture);
            properties.SetTexture(EmissionMap, sprite.texture);
            properties.SetVector(BaseST, uv);
            properties.SetVector(EmissionST, uv);
        }
    }
}