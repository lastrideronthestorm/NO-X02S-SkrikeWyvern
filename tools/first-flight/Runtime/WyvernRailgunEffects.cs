using System;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace Wyvern
{
    internal sealed class WyvernRailgunEffects : MonoBehaviour
    {
        private static readonly AccessTools.FieldRef<Gun, Transform[]> Muzzles =
            AccessTools.FieldRefAccess<Gun, Transform[]>("muzzles");
        private static Material lightMaterial;
        private const float Lifetime = 0.48f;
        private readonly LineRenderer[] lines = new LineRenderer[9];
        private Vector3 direction;
        private Vector3 sideways;
        private Vector3 upward;
        private Vector3 inheritedVelocity;
        private float started;
        private int seed;

        internal static void OnShot(Gun __instance)
        {
            if (__instance == null || __instance.info == null ||
                __instance.info.shortName != Bindings.RailgunShortName ||
                !(__instance.attachedUnit is Aircraft aircraft) ||
                aircraft.definition?.jsonKey != Bindings.AircraftId)
                return;

            var muzzle = Muzzles(__instance)?.FirstOrDefault(item => item != null);
            if (muzzle == null)
                return;

            var effect = new GameObject("Wyvern EML discharge").AddComponent<WyvernRailgunEffects>();
            effect.transform.position = muzzle.position;
            effect.direction = muzzle.forward.normalized;
            effect.sideways = muzzle.right.normalized;
            effect.upward = muzzle.up.normalized;
            effect.inheritedVelocity = aircraft.rb == null ? Vector3.zero : aircraft.rb.velocity;
            effect.started = Time.time;
            effect.seed = UnityEngine.Random.Range(0, 100000);
            effect.CreateLines();
        }

        private void CreateLines()
        {
            if (lightMaterial == null)
            {
                var shader = Shader.Find("Universal Render Pipeline/Lit");
                if (shader == null)
                {
                    Destroy(gameObject);
                    return;
                }
                lightMaterial = new Material(shader) { name = "Wyvern EML energy" };
                lightMaterial.SetColor("_BaseColor", Color.black);
                lightMaterial.EnableKeyword("_EMISSION");
                lightMaterial.SetColor("_EmissionColor", new Color(2.7f, 5.0f, 8.0f));
                lightMaterial.SetFloat("_Cull", (float)CullMode.Off);
                lightMaterial.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            }
            for (var index = 0; index < lines.Length; index++)
            {
                var child = new GameObject(index == 0 ? "Energy core" : "Electrical arc");
                child.transform.SetParent(transform, false);
                var line = child.AddComponent<LineRenderer>();
                line.useWorldSpace = false;
                line.sharedMaterial = lightMaterial;
                line.shadowCastingMode = ShadowCastingMode.Off;
                line.receiveShadows = false;
                line.numCapVertices = 3;
                line.positionCount = index == 0 ? 2 : 13;
                lines[index] = line;
            }
        }

        private void Update()
        {
            var age = Time.time - started;
            if (age >= Lifetime)
            {
                Destroy(gameObject);
                return;
            }
            if (lines[0] == null)
                return;

            transform.position += inheritedVelocity * Time.deltaTime;
            var intensity = Mathf.Clamp01(1f - age / Lifetime);
            var travel = Mathf.Min(age * 58f, 20f);
            var tail = Mathf.Max(0f, travel - 11f);
            var flash = Mathf.Clamp01(1f - age / 0.16f);
            lines[0].startWidth = (0.12f + flash * 0.75f) * intensity;
            lines[0].endWidth = (0.08f + flash * 0.32f) * intensity;
            lines[0].SetPosition(0, direction * tail);
            lines[0].SetPosition(1, direction * (travel + 1.2f));

            var phase = Mathf.FloorToInt(age * 35f);
            for (var index = 1; index < lines.Length; index++)
            {
                var line = lines[index];
                line.startWidth = 0.045f * intensity;
                line.endWidth = 0.012f * intensity;
                var offset = index * 1.73f + seed * 0.001f;
                for (var point = 0; point < line.positionCount; point++)
                {
                    var t = point / (float)(line.positionCount - 1);
                    var envelope = Mathf.Sin(t * Mathf.PI) * (0.4f + 0.7f * intensity);
                    var noiseA = Mathf.PerlinNoise(offset + point * 0.71f, phase * 0.13f) * 2f - 1f;
                    var noiseB = Mathf.PerlinNoise(offset + 23f + point * 0.67f, phase * 0.17f) * 2f - 1f;
                    line.SetPosition(point, direction * Mathf.Lerp(tail, travel + 1.2f, t) +
                        (sideways * noiseA + upward * noiseB) * envelope);
                }
            }
        }
    }
}
