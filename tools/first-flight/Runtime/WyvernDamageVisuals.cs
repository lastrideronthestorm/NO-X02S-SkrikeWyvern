using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Wyvern
{
    internal sealed class WyvernDamageVisuals
    {
        private static bool PartDetached(UnitPart part) => part.IsDetached();

        // Milestone 11 LossGroups.json membership plus remaining UnitParts.
        // Duplicate PortNoClip_mat_Wyvern_ext2_0 nodes are disambiguated with "Parent/Child".
        // Animated parent transforms remain active; visibility is driven via Renderer.forceRenderingOff.
        private static readonly (string PartName, string[] MeshPaths, string Caution)[] PartMappings =
        {
            ("nose", new[]
            {
                "B1 | Radome \u2022 chamfer and composite liner",
                "Split_nose",
            }, "NOSE DMG"),
            ("fuselage_F", new[]
            {
                "B1 | AESA \u2022 60 array modules and retainers",
                "B1 | AESA \u2022 stepped receiver housing",
                "B1 | Avionics \u2022 line replaceable units and looms",
                "B1 | Gimbal \u2022 trunnions and braces",
                "C2 | Dorsal rack forward",
                "C2 | fuselage_F Avionics racks L",
                "C2 | fuselage_F Avionics racks R",
                "C2 | fuselage_F Systems and root fittings L",
                "C2 | fuselage_F Systems and root fittings R",
                "C2 | fuselage_F open service frame",
                "C5 | fuselage_F layered skin",
                "EOTSGlass_mat_Wyvern_Glass_0",
                "EOTS_mat_Wyvern_ext2_0",
                "GunHatch_mat_Wyvern_ext2_0",
                "Gun_mat_Wyvern_ext2_0",
                "LaunchBarEnd_mat_Wyvern_ext2_0",
                "LaunchBarMain_mat_Wyvern_ext2_0",
                "NoseGearDoor3_mat_Wyvern_ext2_0",
                "NoseGearHydraulics1_mat_Wyvern_ext2_0",
                "NoseGearHydraulics2_mat_Wyvern_ext2_0",
                "NoseGearLightGlass1_mat_Wyvern_Glass_0",
                "NoseGearMain_mat_Wyvern_ext2_0",
                "NoseGearSteering_mat_Wyvern_ext2_0",
                "NoseGearSuspension_mat_Wyvern_ext2_0",
                "NoseGearWheel_mat_Wyvern_ext2_0",
                "NoseSuspensionArm1_mat_Wyvern_ext2_0",
                "NoseSuspensionArm2_mat_Wyvern_ext2_0",
                "PortNoseGearDoor_mat_Wyvern_ext2_0",
                "Split_fuselage_F",
                "StarNoseGearDoor_mat_Wyvern_ext2_0",
                "StrobeLightGlass_mat_Wyvern_Glass_0",
                "XR | Cockpit sills and nose well",
            }, "FWD FUSE DMG"),
            ("fuselage_R", new[]
            {
                "C2 | fuselage_R Spine and carry through L",
                "C2 | fuselage_R Spine and carry through R",
                "C2 | fuselage_R open service frame",
                "C2 | tail open service frame",
                "C3 | Spine ribs and couplings Split_fuselage_R",
                "C3 | Spine ribs and couplings Split_tail",
                "C5 | fuselage_R edge inserts",
                "C5 | fuselage_R layered skin",
                "C5 | tail layered skin",
                "LandingHookDoor_mat_Wyvern_ext2_0",
                "Split_fuselage_R",
                "Split_tail",
                "XR | Stinger",
                "landingHook_mat_Wyvern_ext2_0",
            }, "AFT FUSE DMG"),
            ("tail", new[]
            {
                "C2 | tail open service frame",
                "C3 | Spine ribs and couplings Split_tail",
                "C5 | tail layered skin",
                "LandingHookDoor_mat_Wyvern_ext2_0",
                "Split_tail",
                "XR | Stinger",
                "landingHook_mat_Wyvern_ext2_0",
            }, "TAIL DMG"),
            ("tail_L", new[]
            {
                "C2 | Tail channels and root webs L",
                "C5 | tail_L edge inserts",
                "C5 | tail_L layered skin",
                "PortElevonSlimeLight_mat_sevtf_glow_0",
                "PortElevon_mat_Wyvern_ext2_0",
                "Split_tail_L",
                "XR | Port Elevon",
                "XR | Tail lugs L",
            }, "TAIL DMG"),
            ("tail_R", new[]
            {
                "C2 | Tail channels and root webs R",
                "C5 | tail_R edge inserts",
                "C5 | tail_R layered skin",
                "Split_tail_R",
                "StarElevonSlimeLight_mat_sevtf_glow_0",
                "StarElevon_mat_Wyvern_ext2_0",
                "XR | Star Elevon",
                "XR | Tail lugs R",
            }, "TAIL DMG"),
            ("intake_L", new[]
            {
                "C2 | intake_L Systems and root fittings L",
                "C5 | intake_L layered skin",
                "Split_intake_L",
            }, "INTAKE DMG"),
            ("intake_R", new[]
            {
                "C2 | intake_R Systems and root fittings R",
                "C5 | intake_R layered skin",
                "Split_intake_R",
            }, "INTAKE DMG"),
            ("gearbay_L", new[]
            {
                "C5 | gearbay_L edge inserts",
                "C5 | gearbay_L layered skin",
                "PortGearGlass_mat_Wyvern_Glass_0",
                "PortGearHydraulics1_mat_Wyvern_ext2_0",
                "PortGearHydraulics2_mat_Wyvern_ext2_0",
                "PortGearMain_mat_Wyvern_ext2_0",
                "PortGearROT_mat_Wyvern_ext2_0",
                "PortGearSuspension_mat_Wyvern_ext2_0",
                "PortGearWheel_mat_Wyvern_ext2_0",
                "PortOuterPylon_mat_Wyvern_ext2_0",
                "PortSuspensionArm1_mat_Wyvern_ext2_0",
                "PortSuspensionArm2_mat_Wyvern_ext2_0",
                "RearGearPortDoorMain_mat_Wyvern_ext2_0",
                "RearGearPortDoorSubBase_mat_Wyvern_ext2_0",
                "RearGearPortDoorSubEnd_mat_Wyvern_ext2_0",
                "Split_gearbay_L",
                "XR | Gear and weapon bay frames L",
                "XR | Wheel ring L",
            }, "SIDE BAY DMG"),
            ("gearbay_R", new[]
            {
                "C5 | gearbay_R edge inserts",
                "C5 | gearbay_R layered skin",
                "RearGearStarDoorMain_mat_Wyvern_ext2_0",
                "RearGearStarDoorSubBase_mat_Wyvern_ext2_0",
                "RearGearStarDoorSubEnd_mat_Wyvern_ext2_0",
                "Split_gearbay_R",
                "StarGearGlass_mat_Wyvern_Glass_0",
                "StarGearHydraulics1_mat_Wyvern_ext2_0",
                "StarGearHydraulics2_mat_Wyvern_ext2_0",
                "StarGearMain_mat_Wyvern_ext2_0",
                "StarGearROT_mat_Wyvern_ext2_0",
                "StarGearSuspension_mat_Wyvern_ext2_0",
                "StarGearWheel_mat_Wyvern_ext2_0",
                "StarOuterPylon_mat_Wyvern_ext2_0",
                "StarSuspensionArm1_mat_Wyvern_ext2_0",
                "StarSuspensionArm2_mat_Wyvern_ext2_0",
                "XR | Gear and weapon bay frames R",
                "XR | Wheel ring R",
            }, "SIDE BAY DMG"),
            ("engine_L", new[]
            {
                "C5 | engine_L edge inserts",
                "C5 | engine_L layered skin",
                "FlareLauncher_mat_Wyvern_ext2_0",
                "PortCMDoor_mat_Wyvern_ext2_0",
                "PortInsideNozzleBlade10_mat_Wyvern_Engine_0",
                "PortInsideNozzleBlade11_mat_Wyvern_Engine_0",
                "PortInsideNozzleBlade12_mat_Wyvern_Engine_0",
                "PortInsideNozzleBlade1_mat_Wyvern_Engine_0",
                "PortInsideNozzleBlade2_mat_Wyvern_Engine_0",
                "PortInsideNozzleBlade3_mat_Wyvern_Engine_0",
                "PortInsideNozzleBlade4_mat_Wyvern_Engine_0",
                "PortInsideNozzleBlade5_mat_Wyvern_Engine_0",
                "PortInsideNozzleBlade6_mat_Wyvern_Engine_0",
                "PortInsideNozzleBlade7_mat_Wyvern_Engine_0",
                "PortInsideNozzleBlade8_mat_Wyvern_Engine_0",
                "PortInsideNozzleBlade9_mat_Wyvern_Engine_0",
                "PortNozzleRing_mat_Wyvern_Engine_0",
                "PortOutsideNozzleFlap10_mat_Wyvern_Engine_0",
                "PortOutsideNozzleFlap11_mat_Wyvern_Engine_0",
                "PortOutsideNozzleFlap12_mat_Wyvern_Engine_0",
                "PortOutsideNozzleFlap1_mat_Wyvern_Engine_0",
                "PortOutsideNozzleFlap2_mat_Wyvern_Engine_0",
                "PortOutsideNozzleFlap3_mat_Wyvern_Engine_0",
                "PortOutsideNozzleFlap4_mat_Wyvern_Engine_0",
                "PortOutsideNozzleFlap5_mat_Wyvern_Engine_0",
                "PortOutsideNozzleFlap6_mat_Wyvern_Engine_0",
                "PortOutsideNozzleFlap7_mat_Wyvern_Engine_0",
                "PortOutsideNozzleFlap8_mat_Wyvern_Engine_0",
                "PortOutsideNozzleFlap9_mat_Wyvern_Engine_0",
                "Split_engine_L",
            }, "ENG L DMG"),
            ("engine_R", new[]
            {
                "C5 | engine_R edge inserts",
                "C5 | engine_R layered skin",
                "FlareLauncher_R_mat_Wyvern_ext2_0",
                "Split_engine_R",
                "StarCMDoor_mat_Wyvern_ext2_0",
                "StarInsideNozzleBlade10_mat_Wyvern_Engine_0",
                "StarInsideNozzleBlade11_mat_Wyvern_Engine_0",
                "StarInsideNozzleBlade12_mat_Wyvern_Engine_0",
                "StarInsideNozzleBlade1_mat_Wyvern_Engine_0",
                "StarInsideNozzleBlade2_mat_Wyvern_Engine_0",
                "StarInsideNozzleBlade3_mat_Wyvern_Engine_0",
                "StarInsideNozzleBlade4_mat_Wyvern_Engine_0",
                "StarInsideNozzleBlade5_mat_Wyvern_Engine_0",
                "StarInsideNozzleBlade6_mat_Wyvern_Engine_0",
                "StarInsideNozzleBlade7_mat_Wyvern_Engine_0",
                "StarInsideNozzleBlade8_mat_Wyvern_Engine_0",
                "StarInsideNozzleBlade9_mat_Wyvern_Engine_0",
                "StarNozzleRing_mat_Wyvern_Engine_0",
                "StarOutsideNozzleFlap10_mat_Wyvern_Engine_0",
                "StarOutsideNozzleFlap11_mat_Wyvern_Engine_0",
                "StarOutsideNozzleFlap12_mat_Wyvern_Engine_0",
                "StarOutsideNozzleFlap1_mat_Wyvern_Engine_0",
                "StarOutsideNozzleFlap2_mat_Wyvern_Engine_0",
                "StarOutsideNozzleFlap3_mat_Wyvern_Engine_0",
                "StarOutsideNozzleFlap4_mat_Wyvern_Engine_0",
                "StarOutsideNozzleFlap5_mat_Wyvern_Engine_0",
                "StarOutsideNozzleFlap6_mat_Wyvern_Engine_0",
                "StarOutsideNozzleFlap7_mat_Wyvern_Engine_0",
                "StarOutsideNozzleFlap8_mat_Wyvern_Engine_0",
                "StarOutsideNozzleFlap9_mat_Wyvern_Engine_0",
            }, "ENG R DMG"),
            ("wing1_L", new[]
            {
                "B3 | Inner \u2022 aft box and hydraulic jack",
                "B3 | Inner \u2022 split I beams and pierced ribs",
                "B3 | Outer \u2022 hinge bearing and ram",
                "B3 | Outer \u2022 rib bays and composite trailing edge",
                "B3 | Wing root \u2022 keyed lugs, return flanges and services",
                "C5 | Wing lugs L",
                "C5 | wing1_L edge inserts",
                "C5 | wing1_L layered skin",
                "C5 | wing2_L edge inserts",
                "C5 | wing2_L layered skin",
                "PortFlapMain_mat_Wyvern_ext2_0",
                "PortFlapSub_mat_Wyvern_ext2_0",
                "PortLeadingEdgeBtm_mat_Wyvern_ext2_0",
                "PortLeadingEdgeTop_mat_Wyvern_ext2_0",
                "PortNoClip_39/PortNoClip_mat_Wyvern_ext2_0",
                "PortOptionalPylon1_mat_Wyvern_ext2_0",
                "PortOptionalPylon2_mat_Wyvern_ext2_0",
                "PortWingTipSlimeLight_mat_sevtf_glow_0",
                "PortWingletBtmBase_mat_Wyvern_ext2_0",
                "PortWingletBtmEnd_mat_Wyvern_ext2_0",
                "PortWingletTopBase_mat_Wyvern_ext2_0",
                "PortWingletTopEnd_mat_Wyvern_ext2_0",
                "PortWingtip_mat_Wyvern_ext2_0",
                "Split_wing1_L",
                "Split_wing2_L",
                "XR | Port BtmEnd",
                "XR | Port FlapMain",
                "XR | Port FlapSub",
                "XR | Port LeadingEdgeTop",
                "XR | Port TopEnd",
                "XR | Port WingletBtmBase",
                "XR | Port WingletTopBase",
                "XR | Port Wingtip",
                "XR | Port tip nose truss",
            }, "WING DMG"),
            ("wing1_R", new[]
            {
                "C1 | Inner \u2022 aft box and hydraulic jack",
                "C1 | Inner \u2022 split I beams and pierced ribs",
                "C1 | Outer \u2022 hinge bearing and ram",
                "C1 | Outer \u2022 rib bays and composite trailing edge",
                "C1 | Wing root \u2022 keyed lugs, return flanges and services",
                "C5 | Wing lugs R",
                "C5 | wing1_R edge inserts",
                "C5 | wing1_R layered skin",
                "C5 | wing2_R edge inserts",
                "C5 | wing2_R layered skin",
                "PortNoClip_72/PortNoClip_mat_Wyvern_ext2_0",
                "Split_wing1_R",
                "Split_wing2_R",
                "StarFlapMain_mat_Wyvern_ext2_0",
                "StarFlapSub_mat_Wyvern_ext2_0",
                "StarLeadingEdgeBtm_mat_Wyvern_ext2_0",
                "StarLeadingEdgeTop_mat_Wyvern_ext2_0",
                "StarOptionalPylon1_mat_Wyvern_ext2_0",
                "StarOptionalPylon2_mat_Wyvern_ext2_0",
                "StarWingTipSlimeLight_mat_sevtf_glow_0",
                "StarWingletBtmBase_mat_Wyvern_ext2_0",
                "StarWingletBtmEnd_mat_Wyvern_ext2_0",
                "StarWingletTopBase_mat_Wyvern_ext2_0",
                "StarWingletTopEnd_mat_Wyvern_ext2_0",
                "StarWingtip_mat_Wyvern_ext2_0",
                "XR | Star BtmEnd",
                "XR | Star FlapMain",
                "XR | Star FlapSub",
                "XR | Star LeadingEdgeTop",
                "XR | Star TopEnd",
                "XR | Star WingletBtmBase",
                "XR | Star WingletTopBase",
                "XR | Star Wingtip",
                "XR | Star tip nose truss",
            }, "WING DMG"),
            ("wing2_L", new[]
            {
                "B3 | Outer \u2022 hinge bearing and ram",
                "B3 | Outer \u2022 rib bays and composite trailing edge",
                "C5 | wing2_L edge inserts",
                "C5 | wing2_L layered skin",
                "PortFlapSub_mat_Wyvern_ext2_0",
                "PortNoClip_39/PortNoClip_mat_Wyvern_ext2_0",
                "PortOptionalPylon2_mat_Wyvern_ext2_0",
                "PortWingTipSlimeLight_mat_sevtf_glow_0",
                "PortWingletBtmBase_mat_Wyvern_ext2_0",
                "PortWingletBtmEnd_mat_Wyvern_ext2_0",
                "PortWingletTopBase_mat_Wyvern_ext2_0",
                "PortWingletTopEnd_mat_Wyvern_ext2_0",
                "PortWingtip_mat_Wyvern_ext2_0",
                "Split_wing2_L",
                "XR | Port BtmEnd",
                "XR | Port FlapSub",
                "XR | Port TopEnd",
                "XR | Port WingletBtmBase",
                "XR | Port WingletTopBase",
                "XR | Port Wingtip",
                "XR | Port tip nose truss",
            }, "WING DMG"),
            ("wing2_R", new[]
            {
                "C1 | Outer \u2022 hinge bearing and ram",
                "C1 | Outer \u2022 rib bays and composite trailing edge",
                "C5 | wing2_R edge inserts",
                "C5 | wing2_R layered skin",
                "PortNoClip_72/PortNoClip_mat_Wyvern_ext2_0",
                "Split_wing2_R",
                "StarFlapSub_mat_Wyvern_ext2_0",
                "StarOptionalPylon2_mat_Wyvern_ext2_0",
                "StarWingTipSlimeLight_mat_sevtf_glow_0",
                "StarWingletBtmBase_mat_Wyvern_ext2_0",
                "StarWingletBtmEnd_mat_Wyvern_ext2_0",
                "StarWingletTopBase_mat_Wyvern_ext2_0",
                "StarWingletTopEnd_mat_Wyvern_ext2_0",
                "StarWingtip_mat_Wyvern_ext2_0",
                "XR | Star BtmEnd",
                "XR | Star FlapSub",
                "XR | Star TopEnd",
                "XR | Star WingletBtmBase",
                "XR | Star WingletTopBase",
                "XR | Star Wingtip",
                "XR | Star tip nose truss",
            }, "WING DMG"),
            ("wingtip_L", new[]
            {
                "PortNoClip_39/PortNoClip_mat_Wyvern_ext2_0",
                "PortWingTipSlimeLight_mat_sevtf_glow_0",
                "PortWingletBtmBase_mat_Wyvern_ext2_0",
                "PortWingletBtmEnd_mat_Wyvern_ext2_0",
                "PortWingletTopBase_mat_Wyvern_ext2_0",
                "PortWingletTopEnd_mat_Wyvern_ext2_0",
                "PortWingtip_mat_Wyvern_ext2_0",
                "XR | Port BtmEnd",
                "XR | Port TopEnd",
                "XR | Port WingletBtmBase",
                "XR | Port WingletTopBase",
                "XR | Port Wingtip",
                "XR | Port tip nose truss",
            }, "WING DMG"),
            ("wingtip_R", new[]
            {
                "PortNoClip_72/PortNoClip_mat_Wyvern_ext2_0",
                "StarWingTipSlimeLight_mat_sevtf_glow_0",
                "StarWingletBtmBase_mat_Wyvern_ext2_0",
                "StarWingletBtmEnd_mat_Wyvern_ext2_0",
                "StarWingletTopBase_mat_Wyvern_ext2_0",
                "StarWingletTopEnd_mat_Wyvern_ext2_0",
                "StarWingtip_mat_Wyvern_ext2_0",
                "XR | Star BtmEnd",
                "XR | Star TopEnd",
                "XR | Star WingletBtmBase",
                "XR | Star WingletTopBase",
                "XR | Star Wingtip",
                "XR | Star tip nose truss",
            }, "WING DMG"),
            // Remaining UnitParts not present in LossGroups.json.
            ("wingRoot_L", new[]
            {
                "PortCanardBase_mat_Wyvern_ext2_0",
                "PortCanardTip_mat_Wyvern_ext2_0",
                "XR | Port CanardBase",
                "XR | Port CanardTip",
            }, "CANARD DMG"),
            ("wingRoot_R", new[]
            {
                "StarCanardBase_mat_Wyvern_ext2_0",
                "StarCanardTip_mat_Wyvern_ext2_0",
                "XR | Star CanardBase",
                "XR | Star CanardTip",
            }, "CANARD DMG"),
            ("elevator_L", new[]
            {
                "PortElevonSlimeLight_mat_sevtf_glow_0",
                "PortElevon_mat_Wyvern_ext2_0",
                "XR | Port Elevon",
            }, "TAIL DMG"),
            ("elevator_R", new[]
            {
                "StarElevonSlimeLight_mat_sevtf_glow_0",
                "StarElevon_mat_Wyvern_ext2_0",
                "XR | Star Elevon",
            }, "TAIL DMG"),
            ("nozzle_L", new[]
            {
                "PortInsideNozzleBlade10_mat_Wyvern_Engine_0",
                "PortInsideNozzleBlade11_mat_Wyvern_Engine_0",
                "PortInsideNozzleBlade12_mat_Wyvern_Engine_0",
                "PortInsideNozzleBlade1_mat_Wyvern_Engine_0",
                "PortInsideNozzleBlade2_mat_Wyvern_Engine_0",
                "PortInsideNozzleBlade3_mat_Wyvern_Engine_0",
                "PortInsideNozzleBlade4_mat_Wyvern_Engine_0",
                "PortInsideNozzleBlade5_mat_Wyvern_Engine_0",
                "PortInsideNozzleBlade6_mat_Wyvern_Engine_0",
                "PortInsideNozzleBlade7_mat_Wyvern_Engine_0",
                "PortInsideNozzleBlade8_mat_Wyvern_Engine_0",
                "PortInsideNozzleBlade9_mat_Wyvern_Engine_0",
                "PortNozzleRing_mat_Wyvern_Engine_0",
                "PortOutsideNozzleFlap10_mat_Wyvern_Engine_0",
                "PortOutsideNozzleFlap11_mat_Wyvern_Engine_0",
                "PortOutsideNozzleFlap12_mat_Wyvern_Engine_0",
                "PortOutsideNozzleFlap1_mat_Wyvern_Engine_0",
                "PortOutsideNozzleFlap2_mat_Wyvern_Engine_0",
                "PortOutsideNozzleFlap3_mat_Wyvern_Engine_0",
                "PortOutsideNozzleFlap4_mat_Wyvern_Engine_0",
                "PortOutsideNozzleFlap5_mat_Wyvern_Engine_0",
                "PortOutsideNozzleFlap6_mat_Wyvern_Engine_0",
                "PortOutsideNozzleFlap7_mat_Wyvern_Engine_0",
                "PortOutsideNozzleFlap8_mat_Wyvern_Engine_0",
                "PortOutsideNozzleFlap9_mat_Wyvern_Engine_0",
            }, "ENG L DMG"),
            ("nozzle_R", new[]
            {
                "StarInsideNozzleBlade10_mat_Wyvern_Engine_0",
                "StarInsideNozzleBlade11_mat_Wyvern_Engine_0",
                "StarInsideNozzleBlade12_mat_Wyvern_Engine_0",
                "StarInsideNozzleBlade1_mat_Wyvern_Engine_0",
                "StarInsideNozzleBlade2_mat_Wyvern_Engine_0",
                "StarInsideNozzleBlade3_mat_Wyvern_Engine_0",
                "StarInsideNozzleBlade4_mat_Wyvern_Engine_0",
                "StarInsideNozzleBlade5_mat_Wyvern_Engine_0",
                "StarInsideNozzleBlade6_mat_Wyvern_Engine_0",
                "StarInsideNozzleBlade7_mat_Wyvern_Engine_0",
                "StarInsideNozzleBlade8_mat_Wyvern_Engine_0",
                "StarInsideNozzleBlade9_mat_Wyvern_Engine_0",
                "StarNozzleRing_mat_Wyvern_Engine_0",
                "StarOutsideNozzleFlap10_mat_Wyvern_Engine_0",
                "StarOutsideNozzleFlap11_mat_Wyvern_Engine_0",
                "StarOutsideNozzleFlap12_mat_Wyvern_Engine_0",
                "StarOutsideNozzleFlap1_mat_Wyvern_Engine_0",
                "StarOutsideNozzleFlap2_mat_Wyvern_Engine_0",
                "StarOutsideNozzleFlap3_mat_Wyvern_Engine_0",
                "StarOutsideNozzleFlap4_mat_Wyvern_Engine_0",
                "StarOutsideNozzleFlap5_mat_Wyvern_Engine_0",
                "StarOutsideNozzleFlap6_mat_Wyvern_Engine_0",
                "StarOutsideNozzleFlap7_mat_Wyvern_Engine_0",
                "StarOutsideNozzleFlap8_mat_Wyvern_Engine_0",
                "StarOutsideNozzleFlap9_mat_Wyvern_Engine_0",
            }, "ENG R DMG"),
            ("flap_L", new[]
            {
                "PortFlapMain_mat_Wyvern_ext2_0",
                "XR | Port FlapMain",
            }, "WING DMG"),
            ("flap_R", new[]
            {
                "StarFlapMain_mat_Wyvern_ext2_0",
                "XR | Star FlapMain",
            }, "WING DMG"),
            ("aileron_L", new[]
            {
                "PortFlapSub_mat_Wyvern_ext2_0",
                "XR | Port FlapSub",
            }, "WING DMG"),
            ("aileron_R", new[]
            {
                "StarFlapSub_mat_Wyvern_ext2_0",
                "XR | Star FlapSub",
            }, "WING DMG"),
        };

        private static readonly (string GearName, string VisualGroup)[] GearMappings =
        {
            ("gear_F_sprung", "NoseGearMain_214"),
            ("gear_L_sprung", "PortGearMain_232"),
            ("gear_R_sprung", "StarGearMain_222"),
        };

        private static readonly HashSet<string> IntentionallyStrippedNodes = new HashSet<string>(StringComparer.Ordinal)
        {
            "CanopyGlassInt_mat_Wyvern_Glass_0",
            "CockpitGlassInt_mat_Wyvern_Glass_0",
        };

        private readonly Aircraft aircraft;
        private readonly PartBinding[] partBindings;
        private readonly GearBinding[] gearBindings;
        private readonly Dictionary<Renderer, int> hideCounts;
        private readonly GameObject canopyGroup;
        private readonly UnitPart cockpitPart;
        private readonly UnitPart fuselageFPart;
        private readonly Matrix4x4 intactCockpitFromAircraft;
        private readonly Quaternion intactCockpitRotFromAircraft;
        private readonly PodNode[] cockpitPodNodes;
        private GameObject cockpitPodRoot;
        private bool cockpitDetached;
        private bool canopyHidden;
        private bool gearBroken;

        private WyvernDamageVisuals(Aircraft aircraft, PartBinding[] partBindings, GearBinding[] gearBindings,
            Dictionary<Renderer, int> hideCounts, GameObject canopyGroup, UnitPart cockpitPart, UnitPart fuselageFPart,
            PodNode[] cockpitPodNodes)
        {
            this.aircraft = aircraft;
            this.partBindings = partBindings;
            this.gearBindings = gearBindings;
            this.hideCounts = hideCounts;
            this.canopyGroup = canopyGroup;
            this.cockpitPart = cockpitPart;
            this.fuselageFPart = fuselageFPart;
            this.cockpitPodNodes = cockpitPodNodes;
            if (cockpitPart != null)
            {
                intactCockpitFromAircraft = cockpitPart.transform.worldToLocalMatrix * aircraft.transform.localToWorldMatrix;
                intactCockpitRotFromAircraft = Quaternion.Inverse(cockpitPart.transform.rotation) * aircraft.transform.rotation;
            }
            else
            {
                intactCockpitFromAircraft = Matrix4x4.identity;
                intactCockpitRotFromAircraft = Quaternion.identity;
            }
        }

        internal static WyvernDamageVisuals Bind(Aircraft owner, Transform[] visualNodes)
        {
            var byName = new Dictionary<string, List<Transform>>(StringComparer.Ordinal);
            var byParentChild = new Dictionary<string, Transform>(StringComparer.Ordinal);
            foreach (var node in visualNodes)
            {
                if (node == null)
                    continue;
                if (!byName.TryGetValue(node.name, out var list))
                {
                    list = new List<Transform>(1);
                    byName.Add(node.name, list);
                }
                list.Add(node);
                if (node.parent != null)
                    byParentChild[node.parent.name + "/" + node.name] = node;
            }

            Renderer ResolveMeshRenderer(string path)
            {
                Transform target = null;
                if (path.IndexOf('/') >= 0)
                {
                    byParentChild.TryGetValue(path, out target);
                }
                else if (byName.TryGetValue(path, out var list) && list.Count > 0)
                {
                    target = list[0];
                }
                if (target == null)
                    return null;
                var renderer = target.GetComponent<Renderer>();
                return renderer is MeshRenderer || renderer is SkinnedMeshRenderer ? renderer : null;
            }

            GameObject FindGroup(string name) =>
                byName.TryGetValue(name, out var list) && list.Count > 0 ? list[0].gameObject : null;

            var hideCounts = new Dictionary<Renderer, int>();
            var parts = owner.GetComponentsInChildren<UnitPart>(true);
            var bindings = new List<PartBinding>();
            var missingMeshes = new HashSet<string>(StringComparer.Ordinal);
            var missingParts = new List<string>();

            foreach (var mapping in PartMappings)
            {
                var part = parts.FirstOrDefault(candidate => candidate.name == mapping.PartName);
                if (part == null)
                {
                    missingParts.Add(mapping.PartName);
                    continue;
                }
                var resolved = new HashSet<Renderer>();
                foreach (var meshPath in mapping.MeshPaths)
                {
                    var renderer = ResolveMeshRenderer(meshPath);
                    if (renderer == null)
                    {
                        if (!IntentionallyStrippedNodes.Contains(meshPath))
                            missingMeshes.Add(meshPath);
                        continue;
                    }
                    resolved.Add(renderer);
                    if (!hideCounts.ContainsKey(renderer))
                        hideCounts.Add(renderer, 0);
                }
                if (resolved.Count == 0)
                    continue;
                var binding = new PartBinding(part, resolved.ToArray(), mapping.Caution, owner.transform);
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
                var renderers = group.GetComponentsInChildren<Renderer>(true)
                    .Where(renderer => renderer is MeshRenderer || renderer is SkinnedMeshRenderer)
                    .Distinct()
                    .ToArray();
                if (renderers.Length == 0)
                    continue;
                foreach (var renderer in renderers)
                {
                    if (!hideCounts.ContainsKey(renderer))
                        hideCounts.Add(renderer, 0);
                }
                gBindings.Add(new GearBinding(gear, renderers));
            }

            var canopy = FindGroup("Canopy_18");
            var tub = FindGroup("Cockpit_26");
            var glass = FindGroup("CockpitGlassExt_29");
            var cockpit = parts.FirstOrDefault(p => p.name == "cockpit");
            var fuselageF = parts.FirstOrDefault(p => p.name == "fuselage_F");
            var podNodes = new[] { tub, canopy, glass }
                .Where(g => g != null)
                .Select(g => new PodNode(g.transform))
                .ToArray();
            var damage = new WyvernDamageVisuals(owner, bindings.ToArray(), gBindings.ToArray(), hideCounts,
                canopy, cockpit, fuselageF, podNodes);
            if (cockpit != null)
                cockpit.OnDetach += _ => damage.DetachCockpitPod();
            foreach (var binding in damage.partBindings)
                binding.Part.OnDetach += _ => damage.HidePart(binding, true);
            foreach (var gb in damage.gearBindings)
            {
                gb.Gear.onGearBreak += _ =>
                {
                    damage.HideGear(gb);
                    damage.gearBroken = true;
                };
            }
            owner.onEject += damage.JettisonCanopy;

            if (missingMeshes.Count > 0 || missingParts.Count > 0)
            {
                WyvernFlightPlugin.FlightLog?.LogWarning(
                    $"[Wyvern damage] Bound {damage.partBindings.Length} parts, {damage.gearBindings.Length} gears, {hideCounts.Count} unique renderers; " +
                    $"missingParts=[{string.Join(", ", missingParts)}], missingMeshes=[{string.Join(", ", missingMeshes.OrderBy(x => x, StringComparer.Ordinal))}].");
            }
            else
            {
                WyvernFlightPlugin.FlightLog?.LogInfo(
                    $"[Wyvern damage] Bound {damage.partBindings.Length} parts, {damage.gearBindings.Length} gears, {hideCounts.Count} unique renderers (0 missing).");
            }
            return damage;
        }

        internal bool CanopyHidden => canopyHidden;
        internal bool CockpitDetached => cockpitDetached;

        private static Vector3 DivideScale(Vector3 a, Vector3 b) => new Vector3(
            Mathf.Abs(b.x) > 1e-6f ? a.x / b.x : a.x,
            Mathf.Abs(b.y) > 1e-6f ? a.y / b.y : a.y,
            Mathf.Abs(b.z) > 1e-6f ? a.z / b.z : a.z);

        // Move the live cockpit shell, canopy, and instrument board onto the physics cockpit pod
        // using the intact transform mapping cached at Bind() time so drift before CheckAttachment
        // does not offset the visual pod from the seated pilots or camera pivot.
        private void DetachCockpitPod()
        {
            if (cockpitDetached || cockpitPart == null || aircraft == null)
                return;
            cockpitDetached = true;
            WyvernStores.LoseMounts(aircraft, cockpitPart);
            cockpitPodRoot = new GameObject("WyvernCockpitPod");
            cockpitPodRoot.transform.SetParent(cockpitPart.transform, false);
            cockpitPodRoot.transform.localPosition = Vector3.zero;
            cockpitPodRoot.transform.localRotation = Quaternion.identity;
            cockpitPodRoot.transform.localScale = Vector3.one;
            var rootLossy = cockpitPodRoot.transform.lossyScale;
            for (var i = 0; i < cockpitPodNodes.Length; i++)
            {
                var node = cockpitPodNodes[i];
                if (node.Transform == null)
                    continue;
                var posInAc = aircraft.transform.InverseTransformPoint(node.Transform.position);
                var rotInAc = Quaternion.Inverse(aircraft.transform.rotation) * node.Transform.rotation;
                var lossy = node.Transform.lossyScale;
                node.Transform.SetParent(cockpitPodRoot.transform, false);
                node.Transform.localPosition = intactCockpitFromAircraft.MultiplyPoint3x4(posInAc);
                node.Transform.localRotation = intactCockpitRotFromAircraft * rotInAc;
                node.Transform.localScale = DivideScale(lossy, rootLossy);
            }
        }

        private void RestoreCockpitPod()
        {
            if (!cockpitDetached)
                return;
            for (var i = 0; i < cockpitPodNodes.Length; i++)
            {
                var node = cockpitPodNodes[i];
                if (node.Transform == null)
                    continue;
                node.Transform.SetParent(node.OrigParent, false);
                node.Transform.localPosition = node.OrigLocalPos;
                node.Transform.localRotation = node.OrigLocalRot;
                node.Transform.localScale = node.OrigLocalScale;
            }
            if (cockpitPodRoot != null)
            {
                UnityEngine.Object.Destroy(cockpitPodRoot);
                cockpitPodRoot = null;
            }
            cockpitDetached = false;
        }

        private void HidePart(PartBinding binding, bool spawnDebris)
        {
            if (binding.Hidden)
                return;
            if (spawnDebris)
            {
                var forwardDetached = (cockpitPart != null && PartDetached(cockpitPart)) ||
                    (fuselageFPart != null && PartDetached(fuselageFPart));
                var attachToPart = binding.Part != null &&
                    (binding.Part.name == "fuselage_F" || (binding.Part.name == "nose" && forwardDetached));
                if (attachToPart)
                    AttachPartVisual(binding);
                else
                    SpawnPartDebris(binding);
            }
            binding.Hidden = true;
            WyvernStores.LoseMounts(aircraft, binding.Part);
            for (var i = 0; i < binding.Renderers.Length; i++)
            {
                var r = binding.Renderers[i];
                if (r == null)
                    continue;
                var count = hideCounts.TryGetValue(r, out var prev) ? prev + 1 : 1;
                hideCounts[r] = count;
                r.forceRenderingOff = count > 0;
            }
        }

        private void RestorePart(PartBinding binding)
        {
            if (!binding.Hidden)
                return;
            binding.Hidden = false;
            if (binding.AttachedVisual != null)
            {
                UnityEngine.Object.Destroy(binding.AttachedVisual);
                binding.AttachedVisual = null;
            }
            for (var i = 0; i < binding.Renderers.Length; i++)
            {
                var r = binding.Renderers[i];
                if (r == null)
                    continue;
                var count = hideCounts.TryGetValue(r, out var prev) ? Math.Max(0, prev - 1) : 0;
                hideCounts[r] = count;
                r.forceRenderingOff = count > 0;
            }
        }

        private void HideGear(GearBinding binding)
        {
            if (binding.Hidden)
                return;
            binding.Hidden = true;
            for (var i = 0; i < binding.Renderers.Length; i++)
            {
                var r = binding.Renderers[i];
                if (r == null)
                    continue;
                var count = hideCounts.TryGetValue(r, out var prev) ? prev + 1 : 1;
                hideCounts[r] = count;
                r.forceRenderingOff = count > 0;
            }
        }

        private void RestoreGear(GearBinding binding)
        {
            if (!binding.Hidden)
                return;
            binding.Hidden = false;
            for (var i = 0; i < binding.Renderers.Length; i++)
            {
                var r = binding.Renderers[i];
                if (r == null)
                    continue;
                var count = hideCounts.TryGetValue(r, out var prev) ? Math.Max(0, prev - 1) : 0;
                hideCounts[r] = count;
                r.forceRenderingOff = count > 0;
            }
        }

        private List<Renderer> CollectVisibleRenderers(PartBinding binding, out Bounds bounds, out bool hasBounds)
        {
            var visible = new List<Renderer>(binding.Renderers.Length);
            bounds = default(Bounds);
            hasBounds = false;
            for (var i = 0; i < binding.Renderers.Length; i++)
            {
                var r = binding.Renderers[i];
                if (r == null || !r.enabled || r.forceRenderingOff || !r.gameObject.activeInHierarchy)
                    continue;
                visible.Add(r);
                if (!hasBounds)
                {
                    bounds = r.bounds;
                    hasBounds = true;
                }
                else
                {
                    bounds.Encapsulate(r.bounds);
                }
            }
            return visible;
        }

        private static GameObject CloneRenderer(Renderer src, Transform parent, MaterialPropertyBlock propBlock, List<Mesh> bakedMeshes)
        {
            Mesh mesh = null;
            if (src is MeshRenderer)
            {
                var filter = src.GetComponent<MeshFilter>();
                mesh = filter != null ? filter.sharedMesh : null;
            }
            else if (src is SkinnedMeshRenderer smr && smr.sharedMesh != null)
            {
                mesh = new Mesh { name = "WyvernDebrisBaked_" + src.name };
                smr.BakeMesh(mesh, false);
                bakedMeshes.Add(mesh);
            }
            if (mesh == null)
                return null;

            var child = new GameObject(src.name);
            child.layer = src.gameObject.layer;
            child.AddComponent<MeshFilter>().sharedMesh = mesh;
            var dst = child.AddComponent<MeshRenderer>();
            dst.sharedMaterials = src.sharedMaterials;
            dst.shadowCastingMode = src.shadowCastingMode;
            dst.receiveShadows = src.receiveShadows;
            propBlock.Clear();
            src.GetPropertyBlock(propBlock);
            if (!propBlock.isEmpty)
                dst.SetPropertyBlock(propBlock);
            return child;
        }

        private void AttachPartVisual(PartBinding binding)
        {
            if (aircraft == null || binding.Part == null || !aircraft.gameObject.activeInHierarchy)
                return;
            var visible = CollectVisibleRenderers(binding, out _, out _);
            if (visible.Count == 0)
                return;

            if (binding.AttachedVisual != null)
                UnityEngine.Object.Destroy(binding.AttachedVisual);

            var attachedRoot = new GameObject("WyvernDetached_" + binding.Part.name);
            attachedRoot.transform.SetParent(binding.Part.transform, false);
            attachedRoot.transform.localPosition = Vector3.zero;
            attachedRoot.transform.localRotation = Quaternion.identity;
            attachedRoot.transform.localScale = Vector3.one;
            var rootLossy = attachedRoot.transform.lossyScale;
            var bakedMeshes = new List<Mesh>();
            var propBlock = new MaterialPropertyBlock();

            for (var i = 0; i < visible.Count; i++)
            {
                var src = visible[i];
                var child = CloneRenderer(src, attachedRoot.transform, propBlock, bakedMeshes);
                if (child == null)
                    continue;
                var posInAc = aircraft.transform.InverseTransformPoint(src.transform.position);
                var rotInAc = Quaternion.Inverse(aircraft.transform.rotation) * src.transform.rotation;
                child.transform.SetParent(attachedRoot.transform, false);
                child.transform.localPosition = binding.IntactPartFromAircraft.MultiplyPoint3x4(posInAc);
                child.transform.localRotation = binding.IntactPartRotFromAircraft * rotInAc;
                child.transform.localScale = DivideScale(src.transform.lossyScale, rootLossy);
            }

            if (bakedMeshes.Count > 0)
            {
                var cleanup = attachedRoot.AddComponent<DebrisMeshCleanup>();
                cleanup.Meshes = bakedMeshes.ToArray();
            }

            binding.AttachedVisual = attachedRoot;
        }

        private void SpawnPartDebris(PartBinding binding)
        {
            if (aircraft == null || !aircraft.gameObject.activeInHierarchy)
                return;
            var visible = CollectVisibleRenderers(binding, out var bounds, out var hasBounds);
            if (visible.Count == 0)
                return;

            var origin = hasBounds ? bounds.center : (binding.Part != null ? binding.Part.transform.position : aircraft.transform.position);
            var debrisRoot = new GameObject("WyvernDebris_" + (binding.Part != null ? binding.Part.name : "part"));
            debrisRoot.transform.SetPositionAndRotation(origin, Quaternion.identity);
            var bakedMeshes = new List<Mesh>();
            var propBlock = new MaterialPropertyBlock();

            for (var i = 0; i < visible.Count; i++)
            {
                var src = visible[i];
                var child = CloneRenderer(src, debrisRoot.transform, propBlock, bakedMeshes);
                if (child == null)
                    continue;
                child.transform.SetPositionAndRotation(src.transform.position, src.transform.rotation);
                child.transform.localScale = src.transform.lossyScale;
                child.transform.SetParent(debrisRoot.transform, true);
            }

            if (bakedMeshes.Count > 0)
            {
                var cleanup = debrisRoot.AddComponent<DebrisMeshCleanup>();
                cleanup.Meshes = bakedMeshes.ToArray();
            }

            var rb = debrisRoot.AddComponent<Rigidbody>();
            rb.mass = 80f;
            rb.linearDamping = 0.15f;
            rb.angularDamping = 0.12f;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            var baseVel = aircraft.rb != null ? aircraft.rb.GetPointVelocity(origin) : Vector3.zero;
            var outward = origin - aircraft.transform.position;
            outward = outward.sqrMagnitude > 0.001f ? outward.normalized : aircraft.transform.up;
            rb.linearVelocity = baseVel + outward * 3.5f + aircraft.transform.up * 2.5f - aircraft.transform.forward * 2.0f;
            rb.angularVelocity = UnityEngine.Random.insideUnitSphere * 2.5f;
            UnityEngine.Object.Destroy(debrisRoot, 12f);
        }

        internal void OnPartRepaired(UnitPart part)
        {
            if (part == null)
                return;
            if (cockpitDetached && cockpitPart != null && !PartDetached(cockpitPart))
                RestoreCockpitPod();
            for (var index = 0; index < partBindings.Length; index++)
            {
                var binding = partBindings[index];
                if (binding.Hidden && binding.Part != null && !PartDetached(binding.Part))
                    RestorePart(binding);
            }
            if (part.name.StartsWith("gear_", StringComparison.Ordinal))
            {
                for (var index = 0; index < gearBindings.Length; index++)
                {
                    if (gearBindings[index].Gear != null && gearBindings[index].Gear.name == part.name &&
                        !PartDetached(part))
                    {
                        RestoreGear(gearBindings[index]);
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
            rb.linearDamping = 0.12f;
            rb.angularDamping = 0.08f;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            var baseVel = aircraft.cockpit != null && aircraft.cockpit.rb != null
                ? aircraft.cockpit.rb.GetPointVelocity(debris.transform.position)
                : (aircraft.rb != null ? aircraft.rb.linearVelocity : Vector3.zero);
            var frame = (cockpitDetached && cockpitPart != null) ? cockpitPart.transform : aircraft.transform;
            rb.linearVelocity = baseVel + frame.up * 16f - frame.forward * 6f;
            rb.angularVelocity = frame.right * -3.5f;
            UnityEngine.Object.Destroy(debris, 10f);

            canopyGroup.SetActive(false);
        }

        internal void Update()
        {
            if (!cockpitDetached && cockpitPart != null && PartDetached(cockpitPart))
                DetachCockpitPod();
            for (var index = 0; index < partBindings.Length; index++)
            {
                var binding = partBindings[index];
                if (!binding.Hidden && (binding.Part == null || PartDetached(binding.Part)))
                    HidePart(binding, binding.Part != null);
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
            if (cockpitDetached)
                return "COCKPIT DMG";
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

        private sealed class DebrisMeshCleanup : MonoBehaviour
        {
            internal Mesh[] Meshes;

            private void OnDestroy()
            {
                if (Meshes == null)
                    return;
                for (var i = 0; i < Meshes.Length; i++)
                {
                    if (Meshes[i] != null)
                        UnityEngine.Object.Destroy(Meshes[i]);
                }
            }
        }

        private readonly struct PodNode
        {
            internal readonly Transform Transform;
            internal readonly Transform OrigParent;
            internal readonly Vector3 OrigLocalPos;
            internal readonly Quaternion OrigLocalRot;
            internal readonly Vector3 OrigLocalScale;

            internal PodNode(Transform transform)
            {
                Transform = transform;
                OrigParent = transform.parent;
                OrigLocalPos = transform.localPosition;
                OrigLocalRot = transform.localRotation;
                OrigLocalScale = transform.localScale;
            }
        }

        private sealed class PartBinding
        {
            internal readonly UnitPart Part;
            internal readonly Renderer[] Renderers;
            internal readonly string Caution;
            internal readonly Matrix4x4 IntactPartFromAircraft;
            internal readonly Quaternion IntactPartRotFromAircraft;
            internal GameObject AttachedVisual;
            internal bool Hidden;

            internal PartBinding(UnitPart part, Renderer[] renderers, string caution, Transform aircraftTransform)
            {
                Part = part;
                Renderers = renderers;
                Caution = caution;
                IntactPartFromAircraft = part.transform.worldToLocalMatrix * aircraftTransform.localToWorldMatrix;
                IntactPartRotFromAircraft = Quaternion.Inverse(part.transform.rotation) * aircraftTransform.rotation;
            }
        }

        private sealed class GearBinding
        {
            internal readonly LandingGear Gear;
            internal readonly Renderer[] Renderers;
            internal bool Hidden;

            internal GearBinding(LandingGear gear, Renderer[] renderers)
            {
                Gear = gear;
                Renderers = renderers;
            }
        }
    }
}
