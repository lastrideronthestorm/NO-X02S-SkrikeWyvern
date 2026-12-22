using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Wyvern
{
    internal static class WyvernStores
    {
        private static readonly string[] SideBayAryxKeys =
        {
            "Aryx_SRIRM1_Single_Internal",
            "Aryx_SmallCruiseMissile1_Double_Internal",
        };

        private static readonly string[] MainBayAryxKeys =
        {
            "Aryx_FastAGM1_Internal_x6",
            "Aryx_FastAGM1_Internal_x4",
            "Aryx_SmallCruiseMissile1_Quad_Internal",
            "Aryx_LRIRM1_Triple_Internal",
            "Aryx_Wep_TuskoN_Tactical_Internal",
            "Aryx_Wep_ARM2_single_internal",
            "Aryx_ClusterBomb1_Single_Internal",
            "Aryx_Submunitions_Internal_x8",
            "aryx_glidebomb400_single_internal",
            "Aryx_SmallJammingPod_Internal",
        };

        private static readonly string[] InnerPylonAryxKeys =
        {
            "Aryx_DropTank450",
            "Aryx_DropTank1200",
            "Aryx_FastAGM1_x1",
            "Aryx_FastAGM1_x2",
            "Aryx_FastAGM1_x3",
            "Aryx_SmallCruiseMissile1_Single",
            "Aryx_SmallCruiseMissile1_Double",
            "Aryx_SmallCruiseMissile1_Triple",
            "Aryx_SmallCruiseMissile1_Quad",
            "Aryx_FastAShM1_Single",
            "Aryx_LRIRM1_Single",
            "Aryx_LRIRM1_Double",
            "Aryx_LRIRM1_Triple",
            "Aryx_SRIRM1_Single",
            "Aryx_SRIRM1_Double",
            "Aryx_Wep_ARM2_single",
            "Aryx_Wep_ARM2_double",
            "Aryx_ClusterBomb1_Single",
            "Aryx_ClusterBomb1_Double",
            "aryx_glidebomb400_single",
            "aryx_glidebomb400_double",
            "aryx_wep_bombletdispenser_single",
            "Aryx_HeavyRocket1_x2",
            "Aryx_NuclearSubmunition1_x1",
            "Aryx_Wep_TuskoN_Tactical",
            "Aryx_SmallJammingPod",
            "Aryx_ExternalTargetingPod",
            "Aryx_ExternalFlareLauncher16",
            "Aryx_ExternalFlareLauncher32",
        };

        private static readonly string[] OuterPylonAryxKeys =
        {
            "Aryx_DropTank450",
            "Aryx_FastAGM1_x1",
            "Aryx_FastAGM1_x2",
            "Aryx_FastAGM1_x3",
            "Aryx_SmallCruiseMissile1_Single",
            "Aryx_SmallCruiseMissile1_Double",
            "Aryx_SmallCruiseMissile1_Triple",
            "Aryx_LRIRM1_Single",
            "Aryx_LRIRM1_Double",
            "Aryx_SRIRM1_Single",
            "Aryx_SRIRM1_Double",
            "Aryx_Wep_ARM2_single",
            "Aryx_Wep_ARM2_double",
            "Aryx_ClusterBomb1_Single",
            "aryx_glidebomb400_single",
            "Aryx_NuclearSubmunition1_x1",
            "Aryx_SmallJammingPod",
            "Aryx_ExternalTargetingPod",
            "Aryx_ExternalFlareLauncher16",
            "Aryx_ExternalFlareLauncher32",
        };

        private static readonly HashSet<string> OversizedMainBayBlocklist = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "aryx_wep_glidebomb_3000_single_internal",
            "aryx_wep_glidebomb_3000_double_internal",
            "aryx_wep_glidebomb_3000_double_internal_side",
            "Aryx_Hypersonic1_Single_Internal",
            "Aryx_Hypersonic1_Nuke_Single_Internal",
            "Aryx_MegatonNuke_Internal_Raised_x1",
            "Aryx_UCAV1_internal_EWAR",
            "Aryx_UCAV1_internal_Fighter",
            "Aryx_UCAV1_internal_Strike",
            "Aryx_Bomb_125_Internal_x120",
            "Aryx_SmallCruiseMissile_Rotary20x",
        };

        private static bool syncedAfterReady;
        private static EventInfo stateChangedEvent;
        private static Delegate stateChangedHandler;

        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method("Blueprinter.Ops.EncyclopediaLoader:Load"),
                postfix: new HarmonyMethod(typeof(WyvernStores), nameof(Register)));
            TrySubscribeBlueprinterReady();
        }

        private static void TrySubscribeBlueprinterReady()
        {
            try
            {
                var apiType = AccessTools.TypeByName("Blueprinter.Api");
                if (apiType == null)
                    return;
                var currentProp = apiType.GetProperty("CurrentState", BindingFlags.Public | BindingFlags.Static);
                if (currentProp != null && string.Equals(currentProp.GetValue(null)?.ToString(), "Ready", StringComparison.Ordinal))
                {
                    SyncMultiroleAryxWingPylons();
                    return;
                }
                stateChangedEvent = apiType.GetEvent("StateChanged", BindingFlags.Public | BindingFlags.Static);
                if (stateChangedEvent == null || stateChangedEvent.EventHandlerType == null)
                    return;
                var handlerType = stateChangedEvent.EventHandlerType;
                var invokeMethod = handlerType.GetMethod("Invoke");
                var paramType = invokeMethod?.GetParameters().FirstOrDefault()?.ParameterType;
                if (paramType == null)
                    return;
                var dm = new System.Reflection.Emit.DynamicMethod(
                    "WyvernOnBlueprinterStateChanged",
                    typeof(void),
                    new[] { paramType },
                    typeof(WyvernStores),
                    true);
                var il = dm.GetILGenerator();
                il.Emit(System.Reflection.Emit.OpCodes.Ldarg_0);
                il.Emit(System.Reflection.Emit.OpCodes.Box, paramType);
                il.Emit(System.Reflection.Emit.OpCodes.Call,
                    typeof(WyvernStores).GetMethod(nameof(OnBlueprinterStateChanged), BindingFlags.NonPublic | BindingFlags.Static));
                il.Emit(System.Reflection.Emit.OpCodes.Ret);
                stateChangedHandler = dm.CreateDelegate(handlerType);
                stateChangedEvent.AddEventHandler(null, stateChangedHandler);
            }
            catch (Exception error)
            {
                Debug.LogWarning("[Wyvern] Could not subscribe to Blueprinter.Api.StateChanged: " + error.Message);
            }
        }

        private static void OnBlueprinterStateChanged(object state)
        {
            if (syncedAfterReady || state == null || !string.Equals(state.ToString(), "Ready", StringComparison.Ordinal))
                return;
            syncedAfterReady = true;
            try
            {
                if (stateChangedEvent != null && stateChangedHandler != null)
                    stateChangedEvent.RemoveEventHandler(null, stateChangedHandler);
            }
            catch { }
            SyncMultiroleAryxWingPylons();
        }

        // Blueprinter appends its definitions after the vanilla encyclopedia is built.
        private static void Register(Encyclopedia __0)
        {
            if (__0?.aircraft == null)
                return;
            var def = __0.aircraft.FirstOrDefault(a => a != null && a.jsonKey == Bindings.AircraftId);
            var sets = def?.unitPrefab?.GetComponentInChildren<WeaponManager>(true)?.hardpointSets;
            if (sets == null)
                return;

            var added = 0;
            added += RegisterKeys(sets, MainBayAryxKeys, OversizedMainBayBlocklist, "Main Weapon Bay");
            added += RegisterKeys(sets, SideBayAryxKeys, null, Bindings.LeftSideBaySet, Bindings.RightSideBaySet, "Side Weapon Bays");
            added += RegisterKeys(sets, InnerPylonAryxKeys, null, "Inner Wing Pylons");
            added += RegisterKeys(sets, OuterPylonAryxKeys, null, "Outer Wing Pylons");
            if (added > 0)
                Debug.Log($"[Wyvern] Registered {added} Aryx weapon options across X-02S hardpoints.");
        }

        private static void SyncMultiroleAryxWingPylons()
        {
            var encyclopedia = Encyclopedia.i;
            if (encyclopedia?.aircraft == null)
                return;
            var wyvern = encyclopedia.aircraft.FirstOrDefault(a => a != null && a.jsonKey == Bindings.AircraftId);
            var multirole = encyclopedia.aircraft.FirstOrDefault(a => a != null && a.jsonKey == "Multirole1");
            var wSets = wyvern?.unitPrefab?.GetComponentInChildren<WeaponManager>(true)?.hardpointSets;
            var mSets = multirole?.unitPrefab?.GetComponentInChildren<WeaponManager>(true)?.hardpointSets;
            if (wSets == null || mSets == null)
                return;

            var added = 0;
            added += RegisterKeys(wSets, MainBayAryxKeys, OversizedMainBayBlocklist, "Main Weapon Bay");
            added += RegisterKeys(wSets, SideBayAryxKeys, null, Bindings.LeftSideBaySet, Bindings.RightSideBaySet, "Side Weapon Bays");
            added += RegisterKeys(wSets, InnerPylonAryxKeys, null, "Inner Wing Pylons");
            added += RegisterKeys(wSets, OuterPylonAryxKeys, null, "Outer Wing Pylons");

            added += MirrorAryxOptionsFrom(mSets, "Inner Wing Pylons", wSets, "Inner Wing Pylons");
            added += MirrorAryxOptionsFrom(mSets, "Outer Wing Pylons", wSets, "Outer Wing Pylons");
            if (added > 0)
                Debug.Log($"[Wyvern] Synced {added} additional Aryx weapon options after Blueprinter Ready.");
        }

        private static readonly AccessTools.FieldRef<WeaponMount, bool> MountDisabled =
            AccessTools.FieldRefAccess<WeaponMount, bool>("disabled");

        private static bool IsDisabled(WeaponMount mount) => mount == null || MountDisabled(mount);

        private static int RegisterKeys(HardpointSet[] sets, string[] keys, HashSet<string> blocklist, params string[] setNames)
        {
            var added = 0;
            foreach (var setName in setNames)
            {
                var set = sets.FirstOrDefault(s => s != null && s.name == setName);
                if (set?.weaponOptions == null)
                    continue;
                foreach (var key in keys)
                {
                    if (blocklist != null && blocklist.Contains(key))
                        continue;
                    if (!Encyclopedia.WeaponLookup.TryGetValue(key, out var mount) ||
                        mount == null || mount.prefab == null || IsDisabled(mount))
                        continue;
                    if (!set.weaponOptions.Contains(mount))
                    {
                        set.weaponOptions.Add(mount);
                        added++;
                    }
                }
            }
            return added;
        }

        private static int MirrorAryxOptionsFrom(HardpointSet[] sourceSets, string sourceSetName,
            HardpointSet[] targetSets, params string[] targetSetNames)
        {
            var src = sourceSets.FirstOrDefault(s => s != null && s.name == sourceSetName);
            if (src?.weaponOptions == null)
                return 0;
            var added = 0;
            foreach (var mount in src.weaponOptions)
            {
                if (mount == null || mount.prefab == null || IsDisabled(mount) ||
                    string.IsNullOrEmpty(mount.jsonKey) ||
                    !mount.jsonKey.StartsWith("Aryx", StringComparison.OrdinalIgnoreCase))
                    continue;
                foreach (var targetName in targetSetNames)
                {
                    var dst = targetSets.FirstOrDefault(s => s != null && s.name == targetName);
                    if (dst?.weaponOptions == null || dst.weaponOptions.Contains(mount))
                        continue;
                    dst.weaponOptions.Add(mount);
                    added++;
                }
            }
            return added;
        }

        private static bool IsAryxTank(Weapon weapon) => weapon != null &&
            weapon.GetType().FullName == "AryxWeaponryExpansion.AryxDropTank";

        private static readonly AccessTools.FieldRef<WeaponStation, int> NextStore =
            AccessTools.FieldRefAccess<WeaponStation, int>("weaponIndex");

        internal static void LoseMounts(Aircraft aircraft, UnitPart part)
        {
            if (part == null || aircraft == null || aircraft.weaponManager == null) return;
            // The Wyvern's animated anchors stay on the visual root after the physical
            // part detaches. Explicitly retire only the stores carried by that part.
            foreach (var set in aircraft.weaponManager.hardpointSets)
            foreach (var hp in set.hardpoints)
            {
                if (hp.part != part || hp.transform == null) continue;
                var mounted = hp.GetMount().WeaponMount;
                if (mounted != null && (mounted.tailHook || (mounted.info != null && mounted.info.gun)))
                    continue;
                var rack = hp.GetSpawnedPrefab();
                if (rack == null || !rack.activeSelf) continue;
                var stores = rack.GetComponentsInChildren<Weapon>(true);
                var hasMissile = stores.Any(w => w is MountedMissile);
                if (hasMissile)
                {
                    foreach (var w in stores)
                    {
                        if (w is MountedMissile && w.GetAmmoTotal() > 0)
                        {
                            // Forced removal bypasses Aryx's normal Fire path. A lost wing
                            // must not keep supplying fuel or transfer its fuel to the plane.
                            if (IsAryxTank(w))
                            {
                                var cell = w.GetComponent<FuelTank>();
                                if (cell != null && aircraft.GetFuelTanks().Remove(cell))
                                {
                                    if (part.rb != null) cell.UseFuel(cell.fuelMass);
                                    aircraft.RecalcFuelCapacity();
                                }
                            }
                            w.ForceRemoval();
                        }
                    }
                    rack.SetActive(false);
                }
                else
                {
                    var hasPod = stores.Length > 0 || rack.GetComponentsInChildren<Renderer>(true).Any(r => r != null && r.enabled);
                    if (!hasPod) continue;
                    // Destroy non-missile external pods (e.g., flare dispensers, targeting/jammer pods)
                    // so OnDestroy cleans up any contributed systems such as external flare counts.
                    rack.SetActive(false);
                    UnityEngine.Object.Destroy(rack);
                }

                hp.ShowPylon(false);
                foreach (var station in aircraft.weaponStations)
                {
                    if (station != null && station.Weapons.Any(w => stores.Contains(w)))
                    {
                        station.Ammo = station.GetAmmoTotal();
                        // Native LaunchMount indexes directly into this list, even after detachment.
                        ref int next = ref NextStore(station);
                        while (next >= 0 && next < station.Weapons.Count && stores.Contains(station.Weapons[next]))
                            next++;
                        station.Updated();
                    }
                }
            }
        }
    }
}
