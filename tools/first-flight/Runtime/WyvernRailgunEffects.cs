using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace Wyvern
{
    [DefaultExecutionOrder(1000)]
    internal sealed class WyvernRailgunEffects : MonoBehaviour
    {
        private const float Lifetime = 0.46f;
        private static readonly int Emission = Shader.PropertyToID("_EmissionColor");
        private static readonly Color White = new Color(12f, 11f, 14f);
        private static readonly Color Violet = new Color(5f, 1.2f, 4f);
        private static readonly Color Blue = new Color(1.4f, 2.6f, 7f);
        private static Material glow;
        private readonly MaterialPropertyBlock tint = new MaterialPropertyBlock();
        private readonly LineRenderer[] strokes = new LineRenderer[24];
        private Transform[] tips;
        private float started;
        private float phase;

        internal static void OnShot(Gun __instance)
        {
            if (__instance == null || __instance.info == null ||
                __instance.info.shortName != Bindings.RailgunShortName ||
                !(__instance.attachedUnit is Aircraft aircraft) ||
                aircraft.definition?.jsonKey != Bindings.AircraftId)
                return;

            var markers = aircraft.GetComponentsInChildren<Transform>(true)
                .Where(node => node.name == Bindings.DischargeTip).ToArray();
            if (markers.Length != 2)
                return;
            if (glow == null)
                glow = CreateGlow();
            if (glow == null)
                return;

            var effect = new GameObject("Wyvern EML discharge").AddComponent<WyvernRailgunEffects>();
            effect.tips = markers;
            effect.started = Time.time;
            effect.phase = Time.frameCount * 0.37f;
            effect.CreateStrokes();
            effect.Draw(0f);
        }

        private static Material CreateGlow()
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null)
                return null;
            // Soft edges in both axes let short streaks read as luminous flecks.
            var falloff = new Texture2D(64, 64, TextureFormat.RGBA32, false, true)
            {
                wrapMode = TextureWrapMode.Clamp,
                name = "Wyvern discharge falloff"
            };
            for (var y = 0; y < 64; y++)
            for (var x = 0; x < 64; x++)
            {
                var uv = new Vector2(x, y) / 31.5f - Vector2.one;
                var weight = Mathf.Max(0f, 1f - uv.sqrMagnitude);
                falloff.SetPixel(x, y, Color.white * (weight * weight * weight));
            }
            falloff.Apply(false, true);
            var material = new Material(shader) { name = "Wyvern additive glow" };
            material.SetOverrideTag("RenderType", "Transparent");
            material.renderQueue = (int)RenderQueue.Transparent;
            material.SetFloat("_Surface", 1f);
            material.SetFloat("_SrcBlend", (float)BlendMode.One);
            material.SetFloat("_DstBlend", (float)BlendMode.One);
            material.SetFloat("_ZWrite", 0f);
            material.SetFloat("_Cull", (float)CullMode.Off);
            material.SetColor("_BaseColor", Color.black);
            material.SetFloat("_SpecularHighlights", 0f);
            material.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.EnableKeyword("_EMISSION");
            material.SetTexture("_EmissionMap", falloff);
            material.SetColor(Emission, White);
            return material;
        }

        private void CreateStrokes()
        {
            for (var i = 0; i < strokes.Length; i++)
            {
                var child = new GameObject(i < 3 ? "Flash" : "Spark");
                child.transform.SetParent(transform, false);
                var line = child.AddComponent<LineRenderer>();
                line.useWorldSpace = false;
                line.sharedMaterial = glow;
                line.shadowCastingMode = ShadowCastingMode.Off;
                line.receiveShadows = false;
                line.positionCount = 2;
                strokes[i] = line;
            }
        }

        private void LateUpdate()
        {
            var age = Time.time - started;
            if (age >= Lifetime || tips[0] == null || tips[1] == null)
            {
                Destroy(gameObject);
                return;
            }
            Draw(age);
        }

        private void Draw(float age)
        {
            // Follow the rendered pose after the aircraft samples its animation.
            transform.SetPositionAndRotation((tips[0].position + tips[1].position) * 0.5f,
                Quaternion.Slerp(tips[0].rotation, tips[1].rotation, 0.5f));
            var flash = Mathf.Clamp01(1f - age / 0.105f);
            var forward = Vector3.forward;
            Stroke(0, -forward * 0.8f, forward * 2.6f, 3.8f, Violet, flash * flash);
            Stroke(1, -forward * 0.3f, forward * 1.9f, 1.5f, White, flash);
            var head = 4f + age * 150f;
            Stroke(2, forward * Mathf.Max(0f, head - 13f), forward * head,
                0.25f + flash, Color.Lerp(Blue, White, flash), 1f - age / 0.21f);

            for (var i = 3; i < strokes.Length; i++)
            {
                var angle = phase + i * 2.4f;
                var radial = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f);
                var spread = Mathf.Repeat(i * 0.618f, 1f);
                var streak = i < 10;
                var duration = streak ? 0.18f : Lifetime - spread * 0.16f;
                var fade = Mathf.Clamp01(1f - age / duration);
                var velocity = forward * (streak ? 52f + spread * 60f : 4f + spread * 24f)
                    + radial * (3f + 9f * (1f - spread));
                var end = velocity * (age + 0.009f);
                var length = streak ? 4f * fade : 0.32f + spread * 0.38f;
                var start = end - velocity.normalized * Mathf.Min(length, end.magnitude);
                Stroke(i, start, end, streak ? 0.19f : 0.36f * fade,
                    Color.Lerp(Blue, White, spread * 0.35f), fade * fade);
            }
        }

        private void Stroke(int index, Vector3 start, Vector3 end, float width, Color color, float intensity)
        {
            var line = strokes[index];
            line.enabled = intensity > 0f;
            if (!line.enabled)
                return;
            line.SetPosition(0, start);
            line.SetPosition(1, end);
            line.widthMultiplier = width;
            tint.SetColor(Emission, color * intensity);
            line.SetPropertyBlock(tint);
        }
    }
}
