using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace Wyvern
{
    // Observe the stock projectile after each actual physics step, including the first
    // partial step at the muzzle. No second projectile or independent flight model.
    [DefaultExecutionOrder(1000)]
    internal sealed class WyvernArcWave : MonoBehaviour
    {
        internal const float Radius = 8f;
        private const float Lifetime = .43f;
        private const int Steps = 112;
        private const float MaxVisualRadius = 1.55f;
        private static readonly ConditionalWeakTable<BulletSim.Bullet, Shot> Shots =
            new ConditionalWeakTable<BulletSim.Bullet, Shot>();
        private static readonly int Emission = Shader.PropertyToID("_EmissionColor");
        private static Material waveMaterial;
        private static readonly Collider[] Candidates = new Collider[96];
        private static readonly AnimationCurve RimWidth = new AnimationCurve(
            new Keyframe(0f, 1f), new Keyframe(.08f, .32f), new Keyframe(.15f, 1.25f),
            new Keyframe(.2f, .5f), new Keyframe(.32f, 1f), new Keyframe(.41f, .26f),
            new Keyframe(.48f, 1.3f), new Keyframe(.57f, .55f), new Keyframe(.66f, 1.15f),
            new Keyframe(.78f, .27f), new Keyframe(.9f, 1.35f), new Keyframe(1f, 1f));

        internal static void Install(Harmony harmony)
        {
            WyvernNavalImpact.Install(harmony);
            harmony.Patch(AccessTools.Method(typeof(BulletSim.Bullet), "TrajectoryTrace"),
                new HarmonyMethod(typeof(WyvernArcWave), nameof(Before)),
                new HarmonyMethod(typeof(WyvernArcWave), nameof(After)));
        }

        private static void Before(BulletSim.Bullet __instance, Transform muzzle, WeaponInfo info, Unit owner,
            out Shot __state)
        {
            __state = null;
            if (info == null || info.shortName != Bindings.RailgunShortName ||
                !(owner is Aircraft plane) || plane.definition?.jsonKey != Bindings.AircraftId || __instance.impacted)
                return;
            __state = Shots.GetOrCreateValue(__instance);
            __state.start = muzzle != null ? muzzle.position : __instance.position.ToLocalPosition();
        }

        private static void After(BulletSim.Bullet __instance, WeaponInfo info, Unit owner, bool visualOnly, Shot __state)
        {
            if (__state == null) return;
            var end = __instance.position.ToLocalPosition();
            var delta = end - __state.start;
            var length = delta.magnitude;
            if (!(length > .001f && length < 5000f)) return;
            var axis = delta / length;
            if (!visualOnly && owner.IsServer)
                __state.Sweep(owner, info, end, axis, length);
            if (!GameManager.IsHeadless)
                __state.Emit(owner, axis, length);
        }

        // Direct hits are handled by the game. Only the outermost band fades out.
        internal static float Fraction(float separation)
        {
            if (separation <= .001f || separation >= Radius) return 0f;
            if (separation <= 2f) return .6f;
            if (separation <= 4f) return .3f;
            if (separation <= 6f) return .1f;
            return .1f * (Radius - separation) / (Radius - 6f);
        }

        internal sealed class Shot
        {
            public Shot() {}
            internal Vector3 start;
            internal float traveled;
            private float next;
            internal Transform[] tips;
            internal Vector3 launchAxis;
            internal float firedAt;
            internal float axialSpeed;

            // The tracer and near-field ripples share a ray through the animated rail tips.
            // Fade the visual correction out before the distant, world-space wake.
            internal Vector3 NearPoint(float lead) => Tip + launchAxis * lead;

            internal Vector3 Tip => (tips[0].position + tips[1].position) * .5f;
            internal bool HasTips => tips != null && tips.Length == 2 && tips[0] != null && tips[1] != null;
            private readonly HashSet<Unit> resolved = new HashSet<Unit>();
            private readonly Dictionary<Unit, Contact> closest = new Dictionary<Unit, Contact>();
            private struct Contact
            {
                internal IDamageable part;
                internal float gap;
            }

            internal void Sweep(Unit owner, WeaponInfo info, Vector3 end, Vector3 axis, float length)
            {
                closest.Clear();
                int mask = ~PhysicsLayers.ExclusionZonesMask;
                var path = new Ray(start, axis);
                int count = Physics.OverlapCapsuleNonAlloc(start, end, Radius, Candidates, mask, QueryTriggerInteraction.Ignore);
                var hits = count < Candidates.Length ? Candidates :
                    Physics.OverlapCapsule(start, end, Radius, mask, QueryTriggerInteraction.Ignore);
                if (hits != Candidates) count = hits.Length;
                for (int index = 0; index < count; index++)
                {
                    var c = hits[index];
                    if (!c.TryGetComponent<IDamageable>(out var part)) continue;
                    var unit = part.GetUnit();
                    if (unit == null || unit == owner || resolved.Contains(unit)) continue;
                    // Include the native 10 cm stand-off and a step-boundary margin.
                    if (c.Raycast(path, out _, length + Radius))
                    {
                        resolved.Add(unit);
                        continue;
                    }
                    if (c is MeshCollider mesh && !mesh.convex) continue;
                    var along = Mathf.Clamp(Vector3.Dot(c.bounds.center - start, axis), 0f, length);
                    // Alternate projection onto the convex hull and the swept segment.
                    for (int i = 0; i < 6; i++)
                    {
                        var p = c.ClosestPoint(start + along * axis);
                        var projected = Mathf.Clamp(Vector3.Dot(p - start, axis), 0f, length);
                        if (Mathf.Abs(projected - along) < .001f) break;
                        along = projected;
                    }
                    var origin = start + along * axis;
                    var surface = c.ClosestPoint(origin);
                    var offset = surface - origin;
                    var gap = offset.magnitude;
                    if (gap <= .001f) { resolved.Add(unit); continue; }
                    // A target ahead of the segment is evaluated at closest approach next step.
                    if (Vector3.Dot(offset, axis) > .01f || gap >= Radius ||
                        (closest.TryGetValue(unit, out var prior) && prior.gap <= gap)) continue;
                    if (Physics.Raycast(origin, offset / gap, out var wall, gap - .01f, mask,
                        QueryTriggerInteraction.Ignore) && wall.collider != c) continue;
                    closest[unit] = new Contact { part = part, gap = gap };
                }
                foreach (var hit in closest)
                {
                    if (!resolved.Add(hit.Key)) continue;
                    hit.Value.part.TakeDamage(info.pierceDamage * Fraction(hit.Value.gap), 0f, 1f, 0f, 0f, owner.persistentID);
                }
            }

            internal void Emit(Unit owner, Vector3 axis, float length)
            {
                if (tips == null)
                {
                    tips = owner.GetComponentsInChildren<Transform>(true)
                        .Where(node => node.name == Bindings.DischargeTip).ToArray();
                    // Carry the wake forward with the launch speed so the jet cannot
                    // overtake a stationary ring during its expansion.
                    launchAxis = axis;
                    firedAt = Time.time;
                    if (HasTips) WyvernRailgunEffects.OnShot(this);
                    axialSpeed = 94f + (owner.rb == null ? 0f : Mathf.Max(0f, Vector3.Dot(owner.rb.linearVelocity, axis)));
                }
                var camera = Camera.main;
                traveled += length;
                while (next <= traveled)
                {
                    var center = start + axis * (next - traveled + length);
                    if (camera != null && (center - camera.transform.position).sqrMagnitude < 1600f * 1600f)
                        Spawn(this, center, axis, next);
                    next += Mathf.Clamp(next * 1.45f, 10f, 140f);
                }
            }
        }

        private GlobalPosition anchor;
        private float born, seed, offset;
        private Shot shot;
        private LineRenderer rim, fringe;
        private readonly MaterialPropertyBlock properties = new MaterialPropertyBlock();

        private static void Spawn(Shot shot, Vector3 center, Vector3 axis, float distance)
        {
            if (waveMaterial == null)
            {
                var shader = Shader.Find("Universal Render Pipeline/Lit");
                if (shader == null) return;
                waveMaterial = new Material(shader) { name = "Wyvern pressure wave", renderQueue = 3000 };
                waveMaterial.SetOverrideTag("RenderType", "Transparent");
                waveMaterial.SetFloat("_Surface", 1);
                waveMaterial.SetFloat("_SrcBlend", (float)BlendMode.One);
                waveMaterial.SetFloat("_DstBlend", (float)BlendMode.One);
                waveMaterial.SetFloat("_ZWrite", 0);
                waveMaterial.SetFloat("_Cull", 0);
                waveMaterial.SetColor("_BaseColor", Color.black);
                // UV.x runs around the ring. Scroll a broken, feathered vapor edge over it.
                var vapor = new Texture2D(256, 32, TextureFormat.RGBA32, false, true);
                for (int x = 0; x < 256; x++)
                for (int y = 0; y < 32; y++)
                {
                    float a = x * Mathf.PI / 128f;
                    float v = (y - 15.5f) / 15.5f;
                    float density = .68f + .23f * Mathf.Sin(5*a) + .21f * Mathf.Sin(19*a)
                        + .17f * Mathf.Cos(43*a) + .15f * Mathf.Sin(81*a);
                    vapor.SetPixel(x, y, Color.white * Mathf.Clamp01(density) * (1f - v*v));
                }
                vapor.Apply(false, true);
                waveMaterial.SetTexture("_EmissionMap", vapor);
                waveMaterial.EnableKeyword("_EMISSION");
                waveMaterial.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                waveMaterial.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            }
            var wave = new GameObject("Wyvern EML pressure wave").AddComponent<WyvernArcWave>();
            wave.shot = shot;
            wave.offset = distance;
            wave.anchor = center.ToGlobalPosition();
            wave.transform.rotation = Quaternion.LookRotation(axis);
            wave.born = Time.time;
            wave.seed = distance * 1.37f;
            wave.rim = wave.gameObject.AddComponent<LineRenderer>();
            wave.rim.useWorldSpace = false;
            wave.rim.loop = true;
            wave.rim.widthCurve = RimWidth;
            wave.rim.positionCount = Steps;
            wave.rim.shadowCastingMode = ShadowCastingMode.Off;
            wave.rim.receiveShadows = false;
            wave.rim.sharedMaterial = waveMaterial;
            if (distance < 35f)
            {
                var echo = new GameObject("Wyvern EML vapor edge");
                echo.transform.SetParent(wave.transform, false);
                wave.fringe = echo.AddComponent<LineRenderer>();
                wave.fringe.useWorldSpace = false;
                wave.fringe.loop = true;
                wave.fringe.widthCurve = RimWidth;
                wave.fringe.positionCount = Steps;
                wave.fringe.shadowCastingMode = ShadowCastingMode.Off;
                wave.fringe.receiveShadows = false;
                wave.fringe.sharedMaterial = waveMaterial;
            }
            wave.LateUpdate();
        }

        private void LateUpdate()
        {
            float t = (Time.time - born) / Lifetime;
            if (t >= 1f) { Destroy(gameObject); return; }
            var axis = transform.forward;
            var advance = .12f + shot.axialSpeed * (Time.time - born);
            if (offset + advance > shot.traveled)
            {
                rim.enabled = false;
                if (fringe != null) fringe.enabled = false;
                return;
            }
            var center = anchor.ToLocalPosition() + axis * advance;
            var clearance = offset + advance;
            if (shot.HasTips)
            {
                var tip = shot.Tip;
                clearance = Vector3.Dot(center - tip, axis);
                var lead = offset + .12f + 94f * (Time.time - shot.firedAt);
                if (lead < 95f)
                {
                    var blend = Mathf.SmoothStep(0f, 1f, (lead - 35f) / 60f);
                    center = Vector3.Lerp(shot.NearPoint(lead), center, blend);
                    clearance = Vector3.Dot(center - tip, axis);
                }
            }
            rim.enabled = clearance > .08f;
            if (fringe != null) fringe.enabled = rim.enabled && clearance > 8f;
            if (!rim.enabled) return;
            transform.position = center;
            var fade = 1f - Mathf.SmoothStep(0f, 1f, (t - .3f) / .7f);
            // Stagger the expansion downrange instead of drawing a tube of identical rings.
            var expansion = Mathf.Clamp01((t - Mathf.Min(.24f, offset * .004f)) * 1.44f);
            var radius = Mathf.Min(Mathf.Lerp(.14f, MaxVisualRadius, expansion * (2f - expansion)),
                Mathf.Lerp(.22f, MaxVisualRadius, Mathf.SmoothStep(0f, 1f, (clearance - 7f) / 4.5f)));
            for (int i = 0; i < Steps; i++)
            {
                float a = 2f * Mathf.PI * i / Steps;
                float ripple = .5f * Mathf.Sin(5f*a + seed + t*9f) + .32f * Mathf.Cos(11f*a - seed - t*13f)
                    + .18f * Mathf.Sin(23f*a + seed + t*18f);
                float r = radius * (.97f + (.046f + .073f * t) * ripple);
                float depth = radius * .09f * Mathf.Sin(8f*a - seed + t*10f);
                var radial = new Vector3(Mathf.Cos(a), Mathf.Sin(a));
                rim.SetPosition(i, radial * r + Vector3.forward * depth);
                if (fringe != null && fringe.enabled)
                {
                    float split = .9f + .045f * Mathf.Sin(a * 3f + t * 7f) + .025f * Mathf.Cos(a * 29f + seed);
                    fringe.SetPosition(i, radial * (r * split) + Vector3.forward * (depth * .6f - .15f));
                }
            }
            rim.widthMultiplier = Mathf.Min(.105f * (.4f + .6f * fade), radius * .35f);
            properties.SetVector("_BaseMap_ST", new Vector4(1f, 1f, seed + .09f*t, 0f));
            var light = new Color(1.2f, 1.33f, 1.52f) * fade;
            properties.SetColor(Emission, light);
            rim.SetPropertyBlock(properties);
            if (fringe != null && fringe.enabled)
            {
                fringe.widthMultiplier = rim.widthMultiplier * .65f;
                properties.SetVector("_BaseMap_ST", new Vector4(1f, 1f, seed + .41f - .15f*t, 0f));
                properties.SetColor(Emission, light * .64f);
                fringe.SetPropertyBlock(properties);
            }
        }
    }
}
