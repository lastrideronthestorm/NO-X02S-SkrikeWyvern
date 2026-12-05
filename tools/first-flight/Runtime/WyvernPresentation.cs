using System;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace Wyvern
{
    internal sealed class WyvernPresentation
    {
        private static readonly System.Reflection.FieldInfo NozzleAfterburners =
            AccessTools.Field(typeof(JetNozzle), "afterburners");
        private static readonly System.Reflection.FieldInfo AfterburnerAmount =
            AccessTools.Field(NozzleAfterburners.FieldType.GetElementType(), "afterburnerAmount");
        private static readonly AccessTools.FieldRef<Turbojet, bool> EngineOperable =
            AccessTools.FieldRefAccess<Turbojet, bool>("operable");
        private static readonly AccessTools.FieldRef<NavLights, bool> LightsOn =
            AccessTools.FieldRefAccess<NavLights, bool>("isOn");
        private static readonly int EmissiveColor = Shader.PropertyToID("_EmissionColor");
        private readonly Aircraft aircraft;
        private readonly Burner left;
        private readonly Burner right;
        private readonly TextMesh flight;
        private readonly TextMesh status;
        private readonly NavLights navLights;
        private readonly Renderer strobe;
        private float nextReadout;

        private WyvernPresentation(Aircraft aircraft, Burner left, Burner right, TextMesh flight, TextMesh status,
            NavLights navLights, Renderer strobe)
        {
            this.aircraft = aircraft;
            this.left = left;
            this.right = right;
            this.flight = flight;
            this.status = status;
            this.navLights = navLights;
            this.strobe = strobe;
        }

        internal static WyvernPresentation Bind(Aircraft owner, Transform[] nodes, Turbojet[] engines)
        {
            Transform Find(string name) => Array.Find(nodes, node => node.name == name);
            var board = owner.cockpit.GetComponentsInChildren<Transform>(true)
                .FirstOrDefault(node => node.name == Bindings.CockpitBoard);
            if (board == null)
                return null; // The companion can still load the Milestone 5 bundle.

            Burner BindBurner(string side)
            {
                var ring = Find(Bindings.BurnerRing + side).GetComponent<Renderer>();
                var plume = Find(Bindings.BurnerPlume + side)?.GetComponent<Renderer>();
                var nozzle = Find("nozzle_" + side);
                var engine = engines.First(candidate => nozzle.IsChildOf(candidate.transform));
                var stages = (Array)NozzleAfterburners.GetValue(nozzle.GetComponent<JetNozzle>());
                return new Burner(engine, ring, plume, stages.GetValue(0));
            }

            return new WyvernPresentation(owner, BindBurner("L"), BindBurner("R"),
                CreateReadout(board.Find(Bindings.FlightReadout)), CreateReadout(board.Find(Bindings.StatusReadout)),
                owner.GetComponentInChildren<NavLights>(true), Find(Bindings.Strobe)?.GetComponent<Renderer>());
        }

        internal void Update(float wingPosition)
        {
            left.Update();
            right.Update();
            if (strobe != null)
                strobe.enabled = navLights != null && LightsOn(navLights) && Mathf.Repeat(Time.time, 1.35f) < 0.075f;
            if (Time.unscaledTime < nextReadout)
                return;
            nextReadout = Time.unscaledTime + 0.1f;

            var gear = aircraft.gearState;
            var gearLabel = gear == LandingGear.GearState.LockedExtended ? "DOWN" :
                gear == LandingGear.GearState.LockedRetracted ? "UP" : "TRANSIT";
            var wingLabel = wingPosition >= 0.99f ? "SPREAD" : wingPosition <= 0.01f ? "FOLDED" : "TRANSIT";
            var station = aircraft.weaponManager?.currentWeaponStation;
            var selected = station?.WeaponInfo == null ? "—" : station.WeaponInfo.shortName;
            var speed = aircraft.speed * 3.6f;
            var fuel = aircraft.GetFuelLevel();
            flight.text = $"FLIGHT\n\nSPD  {speed:F0} km/h\nRAD  {aircraft.radarAlt:F0} m\nFUEL  {fuel:P0}\nL RPM  {left.Rpm:P0}\nR RPM  {right.Rpm:P0}";
            status.text = $"X-02S SYSTEMS\n\nGEAR  {gearLabel}\nWING  {wingLabel}\nSEL  {selected}\nQTY  {station?.Ammo.ToString() ?? "—"}";
        }

        private static TextMesh CreateReadout(Transform anchor)
        {
            var text = anchor.gameObject.AddComponent<TextMesh>();
            var font = Resources.GetBuiltinResource<Font>("Arial.ttf");
            text.font = font;
            text.GetComponent<MeshRenderer>().sharedMaterial = font.material;
            text.color = new Color(0.46f, 0.89f, 0.54f);
            text.characterSize = 0.00110f;
            text.fontSize = 72;
            text.anchor = TextAnchor.UpperLeft;
            return text;
        }

        private sealed class Burner
        {
            private readonly Turbojet engine;
            private readonly Renderer ring;
            private readonly Renderer plume;
            private readonly object stage;
            private readonly MaterialPropertyBlock properties = new MaterialPropertyBlock();
            private float intensity;

            internal Burner(Turbojet engine, Renderer ring, Renderer plume, object stage)
            {
                this.engine = engine;
                this.ring = ring;
                this.plume = plume;
                this.stage = stage;
            }

            internal float Rpm => engine == null ? 0f : engine.GetRPMRatio();

            internal void Update()
            {
                var operable = engine != null && EngineOperable(engine);
                if (plume != null)
                    plume.forceRenderingOff = !operable;
                var target = operable ? (float)AfterburnerAmount.GetValue(stage) : 0f;
                intensity = Mathf.MoveTowards(intensity, Mathf.Clamp01(target), Time.deltaTime * 4f);
                ring.enabled = intensity > 0.01f;
                if (!ring.enabled)
                    return;
                properties.SetColor(EmissiveColor, new Color(5.2f, 1.40f, 0.22f) * intensity);
                ring.SetPropertyBlock(properties);
            }
        }
    }
}
