using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace Wyvern
{
    internal static class WyvernNavalImpact
    {
        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(DamageEffects), "ArmorPenetrate"),
                transpiler: new HarmonyMethod(typeof(WyvernNavalImpact), nameof(Trace)));
        }

        // Both local and validated remote hits use the game's penetration loop.
        // Change only the damage delivered to a compartment, never the velocity
        // or remaining penetration used to reach the next collider.
        private static IEnumerable<CodeInstruction> Trace(IEnumerable<CodeInstruction> instructions)
        {
            var damage = AccessTools.Method(typeof(IDamageable), nameof(IDamageable.TakeDamage));
            var impact = AccessTools.Method(typeof(WyvernNavalImpact), nameof(Impact));
            foreach (var instruction in instructions)
            {
                if (!instruction.Calls(damage))
                {
                    yield return instruction;
                    continue;
                }
                yield return new CodeInstruction(OpCodes.Ldarg_2).MoveLabelsFrom(instruction);
                yield return new CodeInstruction(OpCodes.Ldarg_3);
                yield return new CodeInstruction(OpCodes.Ldarg_S, (byte)4);
                yield return new CodeInstruction(OpCodes.Call, impact);
            }
        }

        private static void Impact(IDamageable part, float pierce, float blast, float factor,
            float fire, float impact, PersistentID dealer, float speed, float power, float explosive)
        {
            if (part is ShipPart hull && hull.GetUnit() is Ship ship && ship.IsServer &&
                power > 0f && dealer.TryGetUnit(out var source) && source is Aircraft plane &&
                plane.definition?.jsonKey == Bindings.AircraftId && plane.weaponStations != null)
            {
                foreach (var station in plane.weaponStations)
                {
                    var info = station?.WeaponInfo;
                    if (info == null || info.shortName != Bindings.RailgunShortName ||
                        info.muzzleVelocity != speed || info.pierceDamage != power || info.blastDamage != explosive)
                        continue;
                    var armor = hull.GetArmorProperties();
                    float hp = NominalLoss(ship.definition?.jsonKey);
                    if (hp > 0f && pierce > armor.pierceArmor && power > armor.pierceArmor)
                    {
                        float fraction = (pierce - armor.pierceArmor) / (power - armor.pierceArmor);
                        pierce = Mathf.Max(pierce, armor.pierceArmor + hp * armor.pierceTolerance * fraction);
                    }
                    break;
                }
            }
            part.TakeDamage(pierce, blast, factor, fire, impact, dealer);
        }

        private static float NominalLoss(string key)
        {
            switch (key)
            {
                case "PatrolBoat1": return 100f;
                case "Corvette1": return 85f;
                case "Frigate1": return 50f;
                case "Destroyer1": return 38f;
                case "SmallCarrier1":
                case "AssaultCarrier1":
                case "FleetCarrier1": return 20f;
                default: return 0f;
            }
        }
    }
}
