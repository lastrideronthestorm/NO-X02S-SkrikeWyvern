using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace Wyvern
{
    internal static class WyvernStores
    {
        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method("Blueprinter.Ops.EncyclopediaLoader:Load"),
                postfix: new HarmonyMethod(typeof(WyvernStores), nameof(Register)));
        }

        // Blueprinter appends its definitions after the vanilla encyclopedia is built.
        private static void Register(Encyclopedia __0)
        {
            var def = __0.aircraft.FirstOrDefault(a => a != null && a.jsonKey == Bindings.AircraftId);
            var outer = def?.unitPrefab?.GetComponentInChildren<WeaponManager>(true)?.hardpointSets
                .FirstOrDefault(s => s.name == "Outer Wing Pylons");
            if (outer == null) return;
            // Use the registered mount itself so Aryx owns fuel, jettison and rearming.
            if (Encyclopedia.WeaponLookup.TryGetValue("Aryx_DropTank450", out var aryx) &&
                aryx != null && aryx.prefab != null && aryx.info != null &&
                aryx.prefab.GetComponentsInChildren<MountedMissile>(true).Any(IsAryxTank))
            {
                if (!outer.weaponOptions.Contains(aryx)) outer.weaponOptions.Add(aryx);
                Debug.Log("[Wyvern] Aryx tank selected: " + aryx.jsonKey);
            }
        }

        private static bool IsAryxTank(Weapon weapon) => weapon != null &&
            weapon.GetType().FullName == "AryxWeaponryExpansion.AryxDropTank";

        private static readonly AccessTools.FieldRef<WeaponStation,int> NextStore =
            AccessTools.FieldRefAccess<WeaponStation,int>("weaponIndex");

        internal static void LoseMounts(Aircraft aircraft, UnitPart part)
        {
            if (part == null || aircraft == null || aircraft.weaponManager == null) return;
            // The Wyvern's animated anchors stay on the visual root after the physical
            // part detaches. Explicitly retire only the stores carried by that part.
            foreach (var set in aircraft.weaponManager.hardpointSets)
            foreach (var hp in set.hardpoints)
            {
                if (hp.part != part || hp.transform == null) continue;
                var rack = hp.GetSpawnedPrefab();
                if (rack == null || !rack.activeSelf) continue;
                var stores = rack.GetComponentsInChildren<Weapon>(true);
                if (!stores.Any(w => w is MountedMissile)) continue;
                foreach (var w in stores)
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
                rack.SetActive(false);
                hp.ShowPylon(false);
                foreach (var station in aircraft.weaponStations)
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
