using System;
using System.Collections;
using System.IO;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Wyvern
{
    internal static class WyvernProtectedBundle
    {
        const string Resource = "Wyvern.Portable.nobp";
        static readonly Assembly Owner = typeof(WyvernProtectedBundle).Assembly;
        static FieldInfo assembly, resource;

        internal static bool Install(Harmony harmony)
        {
            try { Register(harmony); return true; }
            catch (Exception error)
            {
                harmony.UnpatchSelf();
                WyvernFlightPlugin.FlightLog.LogError("Cannot register protected Wyvern. Check Blueprinter 2.2.2 and remove older copies. " + error.Message);
                return false;
            }
        }

        private static void Register(Harmony harmony)
        {
            if (Owner.GetManifestResourceInfo(Resource) == null) return;
            var registry = AccessTools.TypeByName("Blueprinter.BundleRegistry");
            var load = AccessTools.DeclaredMethod(registry, "LoadCandidate");
            var prepare = AccessTools.DeclaredMethod(AccessTools.TypeByName("Blueprinter.BundleCache"), "PrepareCandidate",
                new[] { typeof(string), typeof(Assembly), typeof(string) });
            if (load == null || load.ReturnType != typeof(AssetBundle) || load.GetParameters().Length != 1 ||
                prepare == null || prepare.ReturnType != typeof(IEnumerator))
                throw new MissingMethodException("Unexpected bundle registry or cache API.");
            var candidate = load.GetParameters()[0].ParameterType;
            assembly = AccessTools.Field(candidate, "assembly");
            resource = AccessTools.Field(candidate, "resourceName");
            if (assembly?.FieldType != typeof(Assembly) || resource?.FieldType != typeof(string)) throw new MissingFieldException(candidate.FullName);
            harmony.Patch(prepare,
                prefix: new HarmonyMethod(typeof(WyvernProtectedBundle), nameof(SkipCache)));
            harmony.Patch(load, prefix: new HarmonyMethod(typeof(WyvernProtectedBundle), nameof(Load)));
            WyvernFlightPlugin.FlightLog.LogInfo("Portable aircraft loader active. Exterior by Boris Chung (BorisBC) https://sketchfab.com/3d-models/x-02s-strike-wyvern-2e0fc9ab03e44b30817d53ff9c3c2d21");
        }

        static bool SkipCache(Assembly __1, string __2, ref IEnumerator __result)
        {
            if (__1 != Owner || __2 != Resource) return true;
            __result = Array.Empty<object>().GetEnumerator();
            return false;
        }

        static bool Load(object __0, ref AssetBundle __result)
        {
            if ((Assembly)assembly.GetValue(__0) != Owner || (string)resource.GetValue(__0) != Resource)
                return true;
            using (var stream = Owner.GetManifestResourceStream(Resource))
            using (var reader = new BinaryReader(stream))
            {
                var bytes = WyvernVault.Open(reader.ReadBytes(checked((int)stream.Length)));
                try { __result = AssetBundle.LoadFromMemory(bytes); }
                finally { Array.Clear(bytes, 0, bytes.Length); }
            }
            return false;
        }
    }
}