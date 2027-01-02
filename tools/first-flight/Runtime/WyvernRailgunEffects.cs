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
        private Light muzzleLight;
        private float started;
        private float phase;

        private WyvernArcWave.Shot shot;

        internal static void OnShot(WyvernArcWave.Shot shot)
        {
            if (glow == null)
                glow = CreateGlow();
            if (glow == null)
                return;

            var effect = new GameObject("Wyvern EML discharge").AddComponent<WyvernRailgunEffects>();
            effect.shot = shot;
            effect.tips = shot.tips;
            effect.started = Time.time;
            effect.phase = Time.frameCount * 0.37f;
            effect.CreateStrokes();
            effect.muzzleLight = effect.gameObject.AddComponent<Light>();
            effect.muzzleLight.type = LightType.Point;
            effect.muzzleLight.color = new Color(.2f, .52f, 1f);
            effect.muzzleLight.range = 4f;
            effect.muzzleLight.shadows = LightShadows.None;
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
                var child = new GameObject(i < 3 ? "Flash" : i >= 18 ? "Arc" : "Spark");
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
            transform.SetPositionAndRotation(shot.NearPoint(0f), Quaternion.LookRotation(shot.launchAxis));
            var flash = Mathf.Clamp01(1f - age / 0.105f);
            var lightFade = Mathf.Clamp01(1f - age / .16f);
            muzzleLight.intensity = 3f * lightFade * lightFade;
            muzzleLight.enabled = lightFade > 0f;
            var forward = Vector3.forward;
            Stroke(0, -forward * 0.8f, forward * 2.6f, 3.8f, Violet, flash * flash);
            Stroke(1, -forward * 0.3f, forward * 1.9f, 1.5f, White, flash);
            var head = Mathf.Min(shot.traveled, 4f + age * 150f);
            Stroke(2, forward * Mathf.Max(0f, head - 13f), forward * head,
                0.25f + flash, Color.Lerp(Blue * 1.2f, White, flash), 1f - age / 0.21f);

            for (var i = 18; i < strokes.Length; i++)
                Lightning(i, age);
            for (var i = 3; i < 18; i++)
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

        // Reuse six of the original spark renderers for forked, flickering rail arcs.
        private void Lightning(int index, float age)
        {
            var line = strokes[index];
            float life = age / .19f;
            line.enabled = life < 1f;
            if (!line.enabled) return;
            int strand = (index - 18) % 3;
            bool fork = index >= 21;
            float angle = phase + strand * 2.0944f + Mathf.Floor(age * 42f) * 1.37f;
            var radial = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle));
            var tangent = new Vector3(-radial.y, radial.x);
            float reach = 2.1f + .65f * strand + age * 9f;
            line.positionCount = 22;
            for (int j = 0; j < 22; j++)
            {
                float u = j / 21f;
                float f = fork ? .4f + u * .39f : u;
                var jag = Mathf.Sin(angle + f * 46f) * .1f + Mathf.Sin(f * 109f + angle) * .055f;
                var point = Vector3.forward * (reach * f + jag)
                    + radial * (.1f + .25f * Mathf.Sin(f * Mathf.PI) + jag)
                    + tangent * (.18f * Mathf.Cos(f * 14f + angle) + jag);
                if (fork) point += u * (tangent * .42f - radial * .18f);
                line.SetPosition(j, point);
            }
            line.widthMultiplier = (fork ? .031f : .057f) * (1f - life * .6f);
            tint.SetColor(Emission, Color.Lerp(Blue, White, .48f) * ((1f - life) * (fork ? .55f : 1f)));
            line.SetPropertyBlock(tint);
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
