using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace Wyvern
{
    internal sealed class WyvernDamageVisuals
    {
        private static readonly AccessTools.FieldRef<UnitPart, bool> PartDetached =
            AccessTools.FieldRefAccess<UnitPart, bool>("detachedFromUnit");

        private static readonly (string PartName, string[] VisualGroups, string Caution)[] PartMappings =
        {
            ("wingtip_L", new[] { "PortWingGroup_47" }, "WING DMG"),
            ("wing2_L", new[] { "PortWingGroup_47", "PortOptionalPylon2_264" }, "WING DMG"),
            ("wing1_L", new[] { "PortMainFlapGroup_35", "PortSubFlapGroup_33", "PortLeadingEdgeGroup_38", "PortWingGroup_47", "PortOptionalPylon1_265", "PortOptionalPylon2_264" }, "WING DMG"),
            ("wingtip_R", new[] { "StarWingGroup_75" }, "WING DMG"),
            ("wing2_R", new[] { "StarWingGroup_75", "StarOptionalPylon2_267" }, "WING DMG"),
            ("wing1_R", new[] { "StarMainFlapGroup_63", "StarSubFlapGroup_61", "StarLeadingEdgeGroup_66", "StarWingGroup_75", "StarOptionalPylon1_266", "StarOptionalPylon2_267" }, "WING DMG"),
            ("gearbay_L", new[] { "PortOuterPylon_262" }, "SIDE BAY DMG"),
            ("gearbay_R", new[] { "StarOuterPylon_259" }, "SIDE BAY DMG"),
            ("wingRoot_L", new[] { "PortCanardGroup_55" }, "CANARD DMG"),
            ("wingRoot_R", new[] { "StarCanardGroup_58" }, "CANARD DMG"),
            ("elevator_L", new[] { "PortElevonROT_53" }, "TAIL DMG"),
            ("elevator_R", new[] { "StarElevonROT_50" }, "TAIL DMG"),
            ("nozzle_L", new[] { "PortEngineGroup_139" }, "ENG L DMG"),
            ("nozzle_R", new[] { "StarEngineGroup_191" }, "ENG R DMG"),
        };

        private static readonly (string GearName, string VisualGroup)[] GearMappings =
        {
            ("gear_F_sprung", "NoseGearMain_214"),
            ("gear_L_sprung", "PortGearMain_232"),
            ("gear_R_sprung", "StarGearMain_222"),
        };

        private readonly Aircraft aircraft;
        private readonly PartBinding[] partBindings;
        private readonly GearBinding[] gearBindings;
        private readonly GameObject canopyGroup;
        private bool canopyHidden;
        private bool gearBroken;

        private WyvernDamageVisuals(Aircraft aircraft, PartBinding[] partBindings, GearBinding[] gearBindings, GameObject canopyGroup)
        {
            this.aircraft = aircraft;
            this.partBindings = partBindings;
            this.gearBindings = gearBindings;
            this.canopyGroup = canopyGroup;
        }

        internal static WyvernDamageVisuals Bind(Aircraft owner, Transform[] visualNodes)
        {
            GameObject FindGroup(string name) =>
                visualNodes.FirstOrDefault(node => node.name == name)?.gameObject;

            var parts = owner.GetComponentsInChildren<UnitPart>(true);
            var bindings = new List<PartBinding>();
            foreach (var mapping in PartMappings)
            {
                var part = parts.FirstOrDefault(candidate => candidate.name == mapping.PartName);
                if (part == null)
                    continue;
                var groups = mapping.VisualGroups.Select(FindGroup).Where(group => group != null).ToArray();
                if (groups.Length == 0)
                    continue;
                var binding = new PartBinding(part, groups, mapping.Caution);
                part.onPartDetached += _ => binding.Hide();
                bindings.Add(binding);
            }

            var gears = owner.GetComponentsInChildren<LandingGear>(true);
            var gBindings = new List<GearBinding>();
            foreach (var mapping in GearMappings)
            {
                var gear = gears.FirstOrDefault(candidate => candidate.name == mapping.GearName);
                var group = FindGroup(mapping.VisualGroup);
                if (gear == null || group == null)
                    continue;
                var gb = new GearBinding(gear, group);
                gBindings.Add(gb);
            }

            var damage = new WyvernDamageVisuals(owner, bindings.ToArray(), gBindings.ToArray(), FindGroup("Canopy_18"));
            foreach (var gb in damage.gearBindings)
            {
                gb.Gear.onGearBreak += _ =>
                {
                    gb.Hide();
                    damage.gearBroken = true;
                };
            }
            owner.onEject += damage.JettisonCanopy;
            return damage;
        }

        internal bool CanopyHidden => canopyHidden;

        internal void OnPartRepaired(UnitPart part)
        {
            if (part == null)
                return;
            for (var index = 0; index < partBindings.Length; index++)
            {
                var binding = partBindings[index];
                if (binding.Hidden && binding.Part != null && !PartDetached(binding.Part))
                    binding.Restore();
            }
            if (part.name.StartsWith("gear_", StringComparison.Ordinal))
            {
                for (var index = 0; index < gearBindings.Length; index++)
                {
                    if (gearBindings[index].Gear != null && gearBindings[index].Gear.name == part.name &&
                        !PartDetached(part))
                    {
                        gearBindings[index].Restore();
                    }
                }
                gearBroken = gearBindings.Any(gb => gb.Hidden);
            }
        }

        internal void JettisonCanopy()
        {
            if (canopyHidden || canopyGroup == null)
                return;
            canopyHidden = true;

            var debris = UnityEngine.Object.Instantiate(canopyGroup,
                canopyGroup.transform.position, canopyGroup.transform.rotation);
            debris.name = "WyvernJettisonedCanopy";
            debris.transform.localScale = canopyGroup.transform.lossyScale;
            debris.SetActive(true);
            foreach (var col in debris.GetComponentsInChildren<Collider>(true))
                col.enabled = false;
            var rb = debris.AddComponent<Rigidbody>();
            rb.mass = 100f;
            rb.drag = 0.12f;
            rb.angularDrag = 0.08f;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            var baseVel = aircraft.cockpit != null && aircraft.cockpit.rb != null
                ? aircraft.cockpit.rb.GetPointVelocity(debris.transform.position)
                : (aircraft.rb != null ? aircraft.rb.velocity : Vector3.zero);
            rb.velocity = baseVel + aircraft.transform.up * 16f - aircraft.transform.forward * 6f;
            rb.angularVelocity = aircraft.transform.right * -3.5f;
            UnityEngine.Object.Destroy(debris, 10f);

            canopyGroup.SetActive(false);
        }

        internal void Update()
        {
            for (var index = 0; index < partBindings.Length; index++)
            {
                var binding = partBindings[index];
                if (!binding.Hidden && (binding.Part == null || PartDetached(binding.Part)))
                    binding.Hide();
            }
        }

        internal string GetCaution(bool leftEngineOperable, bool rightEngineOperable, WyvernWingState wingState)
        {
            if (canopyHidden || aircraft.HasEjected())
                return "EJECTED";
            if (!leftEngineOperable && !rightEngineOperable)
                return "DUAL ENG";
            if (!leftEngineOperable)
                return "ENG L FAIL";
            if (!rightEngineOperable)
                return "ENG R FAIL";
            for (var index = 0; index < partBindings.Length; index++)
            {
                if (partBindings[index].Hidden)
                    return partBindings[index].Caution;
            }
            if (wingState.LeftJammed && wingState.RightJammed)
                return "WING L/R JAM";
            if (wingState.LeftJammed)
                return "WING L JAM";
            if (wingState.RightJammed)
                return "WING R JAM";
            if (gearBroken)
                return "GEAR DMG";
            return "NOMINAL";
        }

        private sealed class PartBinding
        {
            internal readonly UnitPart Part;
            internal readonly string Caution;
            private readonly GameObject[] groups;

            internal PartBinding(UnitPart part, GameObject[] groups, string caution)
            {
                Part = part;
                this.groups = groups;
                Caution = caution;
            }

            internal bool Hidden { get; private set; }

            internal void Hide()
            {
                if (Hidden)
                    return;
                Hidden = true;
                for (var index = 0; index < groups.Length; index++)
                {
                    if (groups[index] != null)
                        groups[index].SetActive(false);
                }
            }

            internal void Restore()
            {
                if (!Hidden)
                    return;
                Hidden = false;
                for (var index = 0; index < groups.Length; index++)
                {
                    if (groups[index] != null)
                        groups[index].SetActive(true);
                }
            }
        }

        private sealed class GearBinding
        {
            internal readonly LandingGear Gear;
            private readonly GameObject group;

            internal GearBinding(LandingGear gear, GameObject group)
            {
                Gear = gear;
                this.group = group;
            }

            internal bool Hidden { get; private set; }

            internal void Hide()
            {
                Hidden = true;
                if (group != null)
                    group.SetActive(false);
            }

            internal void Restore()
            {
                Hidden = false;
                if (group != null)
                    group.SetActive(true);
            }
        }
    }
}
