using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace Wyvern
{
    // 0.35 registers these sources inside three independent Awake methods.
    // The migrated aircraft retains the old turbine and thrust loops.
    internal static class WyvernAudio035
    {
        static Aircraft template;
        static readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();
        static readonly HashSet<string> warned = new HashSet<string>();

        internal static void Install(Harmony harmony)
        {
            foreach (var type in new[] {typeof(Aircraft), typeof(Turbojet), typeof(JetNozzle)})
                harmony.Patch(AccessTools.DeclaredMethod(type, "Awake"),
                    prefix: new HarmonyMethod(typeof(WyvernAudio035), nameof(BeforeAwake)));
        }

        static void BeforeAwake(Component __instance)
        {
            var owner = __instance as Aircraft ?? __instance.GetComponentInParent<Aircraft>(true);
            // Some parts have already been unparented by physics initialization.
            if (owner == null && __instance is Turbojet engine)
            {
                var parts = AccessTools.Field(typeof(Turbojet),"criticalParts").GetValue(engine) as UnitPart[];
                if (parts != null && parts.Length > 0) owner = parts[0]?.parentUnit as Aircraft;
            }
            if (owner == null && __instance is JetNozzle exhaust)
                owner = Read<UnitPart>(exhaust,"part")?.parentUnit as Aircraft;
            if (owner == null || owner.definition?.jsonKey != Bindings.AircraftId) return;
            if (template == null)
            {
                template = Resources.FindObjectsOfTypeAll<Aircraft>()
                    .FirstOrDefault(p => p != null && !p.gameObject.scene.IsValid() && p.name == "Multirole1");
            }
            if (__instance is Aircraft aircraft)
            {
                BindAircraft(aircraft);
                var lights = aircraft.GetComponentInChildren<CockpitWarningLights>(true);
                if (lights == null) return;
                var donor = template == null ? null : template.GetComponentInChildren<CockpitWarningLights>(true);
                var clip = Read<AudioClip>(donor,"terrainWarningClip") ??
                    Resources.FindObjectsOfTypeAll<CockpitWarningLights>()
                        .Select(x => Read<AudioClip>(x,"terrainWarningClip")).FirstOrDefault(x => x != null);
                if (clip != null) Write(lights,"terrainWarningClip",clip);
                // Native Update can run before the cockpit presentation is attached.
                if (Read<Renderer>(lights,"terrainWarningRenderer") == null)
                {
                    var node = new GameObject("Terrain warning anchor");
                    node.transform.SetParent(lights.transform,false);
                    var anchor = node.AddComponent<MeshRenderer>();
                    anchor.enabled = false;
                    Write(lights,"terrainWarningRenderer",anchor);
                }
            }
            else if (__instance is Turbojet jet) BindEngine(jet);
            else if (__instance is JetNozzle nozzle) BindNozzle(owner, nozzle);
        }

        static T Read<T>(object component, string name) where T : UnityEngine.Object =>
            component == null ? null : AccessTools.Field(component.GetType(), name).GetValue(component) as T;

        static CockpitWarningLights FindWarningLights(Aircraft aircraft)
        {
            if (aircraft == null) return null;
            if (aircraft.cockpitWarningLights != null) return aircraft.cockpitWarningLights;
            var local = aircraft.GetComponentInChildren<CockpitWarningLights>(true);
            if (local != null) return local;
            return aircraft.cockpit != null ? aircraft.cockpit.GetComponentInChildren<CockpitWarningLights>(true) : null;
        }

        internal static void BindTerrainLamp(Aircraft aircraft, Renderer lamp)
        {
            var lights = FindWarningLights(aircraft);
            var prior = lights == null ? null : Read<Renderer>(lights,"terrainWarningRenderer");
            lamp.enabled = prior != null && prior.enabled;
            if (lights == null) return;
            Write(lights,"terrainWarningRenderer",lamp);
            if (prior != null && prior.name == "Terrain warning anchor")
                UnityEngine.Object.Destroy(prior.gameObject);
        }

        internal static Material GetMissileWarningMaterial(Aircraft aircraft)
        {
            var lights = FindWarningLights(aircraft);
            if (lights == null) return null;
            var existing = AccessTools.Field(typeof(CockpitWarningLights), "lightRenderers")?.GetValue(lights) as Renderer[];
            if (existing == null) return null;
            for (var i = 0; i < existing.Length; i++)
                if (existing[i] != null && existing[i].sharedMaterial != null)
                    return existing[i].sharedMaterial;
            return null;
        }

        internal static void BindMissileWarningLamps(Aircraft aircraft, params Renderer[] lamps)
        {
            var valid = lamps == null ? Array.Empty<Renderer>() : lamps.Where(r => r != null).ToArray();
            if (valid.Length == 0) return;
            var lights = FindWarningLights(aircraft);
            if (lights == null)
            {
                for (var i = 0; i < valid.Length; i++) valid[i].enabled = false;
                return;
            }
            var prior = AccessTools.Field(typeof(CockpitWarningLights), "lightRenderers")?.GetValue(lights) as Renderer[];
            if (prior != null)
            {
                for (var i = 0; i < prior.Length; i++)
                    if (prior[i] != null && Array.IndexOf(valid, prior[i]) < 0)
                        prior[i].enabled = false;
            }
            var active = AccessTools.Field(typeof(CockpitWarningLights), "missileLightsOn")?.GetValue(lights) is bool on && on;
            for (var i = 0; i < valid.Length; i++) valid[i].enabled = active;
            Write(lights, "lightRenderers", valid);
        }

        static void Write(object target, string name, object value) =>
            AccessTools.Field(target.GetType(), name).SetValue(target, value);

        static void Tune(object target, object donor, string name, float fallback)
        {
            var field = AccessTools.Field(target.GetType(), name);
            field.SetValue(target, donor == null ? fallback : (float)field.GetValue(donor));
        }

        static AudioClip Clip(AudioClip original, string name, AudioClip fallback)
        {
            if (original != null) return original;
            if (!clips.TryGetValue(name,out var clip) || clip == null)
            {
                foreach (var c in Resources.FindObjectsOfTypeAll<AudioClip>())
                    if (c != null && c.name.StartsWith("Jet_", StringComparison.Ordinal)) clips[c.name]=c;
                clips.TryGetValue(name,out clip);
            }
            if (clip != null) return clip;
            if (warned.Add(name)) WyvernFlightPlugin.FlightLog.LogWarning("Using local engine audio fallback for " + name);
            return fallback;
        }

        static AudioSource Source(object target, object donor, string field, Component mount,
            string clipName, AudioSource fallback, AudioSource existing = null)
        {
            var stock = Read<AudioSource>(donor, field);
            var source = existing ?? Read<AudioSource>(target, field);
            if (source == null)
            {
                var node = new GameObject("Wyvern " + field) { layer = mount.gameObject.layer };
                node.transform.SetParent(mount.transform, false);
                source = node.AddComponent<AudioSource>();
            }
            var reference = stock != null ? stock : fallback;
            var unit = mount.GetComponentInParent<Aircraft>(true);
            // A reused legacy loop will be registered again by the native Awake.
            if (unit != null && existing == source)
                ((List<AudioSource>)AccessTools.Field(typeof(Unit),"dopplerSounds").GetValue(unit))?.Remove(source);
            source.Stop();
            source.enabled = stock == null || stock.enabled;
            source.loop = true;
            source.playOnAwake = stock == null || stock.playOnAwake;
            source.volume = 0f;
            source.clip = Clip(stock != null ? stock.clip : null, clipName, fallback != null ? fallback.clip : null);
            if (reference != null && reference != source)
            {
                source.outputAudioMixerGroup = reference.outputAudioMixerGroup;
                source.pitch = reference.pitch;
                source.panStereo = reference.panStereo;
                source.reverbZoneMix = reference.reverbZoneMix;
                source.bypassEffects = reference.bypassEffects;
                source.bypassListenerEffects = reference.bypassListenerEffects;
                source.bypassReverbZones = reference.bypassReverbZones;
                source.spatialize = reference.spatialize;
                source.spatializePostEffects = reference.spatializePostEffects;
                source.priority = reference.priority;
                source.spatialBlend = reference.spatialBlend;
                source.dopplerLevel = reference.dopplerLevel;
                source.spread = reference.spread;
                source.minDistance = reference.minDistance;
                source.maxDistance = reference.maxDistance;
                source.rolloffMode = reference.rolloffMode;
                if (source.rolloffMode == AudioRolloffMode.Custom)
                    source.SetCustomCurve(AudioSourceCurveType.CustomRolloff, reference.GetCustomCurve(AudioSourceCurveType.CustomRolloff));
            }
            Write(target, field, source);
            if (source.isActiveAndEnabled && source.playOnAwake && source.clip != null && !source.isPlaying)
            {
                if (source.clip.length > 0f)
                    source.time = UnityEngine.Random.Range(0f, source.clip.length);
                source.Play();
            }
            return source;
        }

        static void BindAircraft(Aircraft aircraft)
        {
            if (aircraft.cockpitViewPoint == null)
                aircraft.cockpitViewPoint = aircraft.GetComponentsInChildren<Transform>(true)
                    .FirstOrDefault(t => t.name == "helmetCamPoint");
            var fallback = aircraft.GetComponentsInChildren<AudioSource>(true)
                .FirstOrDefault(s => s.loop && s.clip != null && s.name == "engine_L");
            // A nozzle may already have registered its live sources in Awake.
            var doppler = (List<AudioSource>)AccessTools.Field(typeof(Unit),"dopplerSounds").GetValue(aircraft);
            var seen = new HashSet<AudioSource>();
            doppler?.RemoveAll(s => s == null || !seen.Add(s));
            var directional = template == null || (bool)AccessTools.Field(typeof(Aircraft),"useDirectionalAudio").GetValue(template);
            Write(aircraft,"useDirectionalAudio",directional);
            if (directional)
            {
                var air = Source(aircraft,template,"turbineAirAudio",aircraft,"Jet_Common_Turbine_Air",fallback);
                Source(aircraft,template,"intakeAirAudio",aircraft,"Jet_Common_Front",fallback);
                Source(aircraft,template,"intakeAirDistantAudio",aircraft,"Jet_Common_Distant_Front",fallback);
                Source(aircraft,template,"exhaustAirMaxAudio",aircraft,"Jet_Common_Exhaust_High",fallback);
                Source(aircraft,template,"exhaustAirMinAudio",aircraft,"Jet_Common_Exhaust_Low",fallback);
                Source(aircraft,template,"exhaustAirDistantAudio",aircraft,"Jet_Common_Distant_Back",fallback);
                Write(aircraft,"turbineAirInteriorSound",Clip(Read<AudioClip>(template,"turbineAirInteriorSound"),
                    "Jet_Common_Turbine_Air_Cockpit",air.clip));
                Write(aircraft,"turbineAirExteriorSound",Clip(Read<AudioClip>(template,"turbineAirExteriorSound"),
                    "Jet_Common_Turbine_Air",air.clip));
                Tune(aircraft,template,"turbineAirBasePitch",.65f);
                Tune(aircraft,template,"turbineAirPitchRange",.55f);
            }
            else Source(aircraft,template,"distantAudio",aircraft,"Jet_Common_Distant_Back",fallback);
            Tune(aircraft,template,"flightSoundVolume",1f);
            var nozzleCount = BindAircraftNozzles(aircraft);
            WyvernFlightPlugin.FlightLog.LogInfo("0.35 audio bound: directional=" + directional +
                ", stock profile=" + (template != null) + ", viewpoint=" + (aircraft.cockpitViewPoint != null) +
                ", nozzles=" + nozzleCount);
        }

        static int BindAircraftNozzles(Aircraft aircraft)
        {
            var field = AccessTools.Field(typeof(Aircraft), "nozzles");
            var list = new List<JetNozzle>();
            var seen = new HashSet<JetNozzle>();
            void Add(JetNozzle nozzle)
            {
                if (nozzle != null && seen.Add(nozzle)) list.Add(nozzle);
            }
            if (field?.GetValue(aircraft) is JetNozzle[] existing)
                foreach (var n in existing) Add(n);
            foreach (var n in aircraft.GetComponentsInChildren<JetNozzle>(true)) Add(n);
            var turbojetNozzles = AccessTools.Field(typeof(Turbojet), "nozzles");
            if (turbojetNozzles != null)
            {
                foreach (var jet in aircraft.GetComponentsInChildren<Turbojet>(true))
                {
                    if (jet != null && turbojetNozzles.GetValue(jet) is JetNozzle[] attached)
                        foreach (var n in attached) Add(n);
                }
            }
            var nozzles = list.ToArray();
            if (field != null) field.SetValue(aircraft, nozzles);
            return nozzles.Length;
        }

        static void EnsureNozzleRegistered(Aircraft owner, JetNozzle nozzle)
        {
            if (owner == null || nozzle == null) return;
            var field = AccessTools.Field(typeof(Aircraft), "nozzles");
            if (field == null) return;
            var existing = field.GetValue(owner) as JetNozzle[];
            if (existing != null && Array.IndexOf(existing, nozzle) >= 0) return;
            var list = new List<JetNozzle>();
            var seen = new HashSet<JetNozzle>();
            if (existing != null)
                foreach (var n in existing)
                    if (n != null && seen.Add(n)) list.Add(n);
            if (seen.Add(nozzle)) list.Add(nozzle);
            field.SetValue(owner, list.ToArray());
        }

        static void BindEngine(Turbojet jet)
        {
            var donor = template != null ? template.GetComponentInChildren<Turbojet>(true) : null;
            var warning = Read<AudioClip>(donor,"failureMessageAudio");
            if (warning != null && Read<AudioClip>(jet,"failureMessageAudio") == null)
                Write(jet,"failureMessageAudio",warning);
            var old = jet.GetComponents<AudioSource>().FirstOrDefault(s => s.loop);
            var spool = Source(jet,donor,"turbineSpoolAudio",jet,"Jet_Common_Turbine",old,old);
            Source(jet,donor,"turbineIntakeAudio",jet,"Jet_Beef2_Turbine_Intake",spool);
            Write(jet,"interiorSpoolSound",Clip(Read<AudioClip>(donor,"interiorSpoolSound"),"Jet_Common_Turbine_Cockpit",spool.clip));
            Write(jet,"exteriorSpoolSound",Clip(Read<AudioClip>(donor,"exteriorSpoolSound"),"Jet_Common_Turbine",spool.clip));
            Tune(jet,donor,"turbineAudioBasePitch",.5f);
            Tune(jet,donor,"turbineAudioPitchRange",.65f);
            Tune(jet,donor,"turbineAudioVolume",1f);
        }

        static void BindNozzle(Aircraft owner, JetNozzle nozzle)
        {
            EnsureNozzleRegistered(owner, nozzle);
            var donor = template != null ? template.GetComponentInChildren<JetNozzle>(true) : null;
            Tune(nozzle,donor,"thrustAudioVolume",1f);
            var field = AccessTools.Field(typeof(JetNozzle),"afterburners");
            var stages = (Array)field.GetValue(nozzle);
            var originals = donor == null ? null : (Array)field.GetValue(donor);
            var used = new HashSet<AudioSource>();
            for (int i=0; stages != null && i<stages.Length; i++)
            {
                var stage = stages.GetValue(i);
                var stock = originals != null && i<originals.Length ? originals.GetValue(i) : null;
                var local = Read<AudioSource>(stage,"source");
                var main = Source(stage,stock,"source",nozzle,"Jet_Common_Afterburner",local,local);
                var distant = Source(stage,stock,"distantSource",nozzle,"Jet_Common_Afterburner_Distant",main);
                if (main != null) used.Add(main);
                if (distant != null) used.Add(distant);
                Write(stage,"interiorSound",Clip(Read<AudioClip>(stock,"interiorSound"),"Jet_Common_Afterburner_Cockpit",main.clip));
                Write(stage,"exteriorSound",Clip(Read<AudioClip>(stock,"exteriorSound"),"Jet_Common_Afterburner",main.clip));
                Tune(stage,stock,"afterburnerVolume",1f);
            }
            var doppler = AccessTools.Field(typeof(Unit), "dopplerSounds").GetValue(owner) as List<AudioSource>;
            foreach (var extra in nozzle.GetComponents<AudioSource>())
            {
                if (extra == null || used.Contains(extra)) continue;
                extra.Stop();
                extra.playOnAwake = false;
                extra.enabled = false;
                extra.volume = 0f;
                doppler?.Remove(extra);
            }
        }
    }
}