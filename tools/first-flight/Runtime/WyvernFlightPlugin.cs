using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using Rewired;
using UnityEngine;

namespace Wyvern
{
    [BepInPlugin(PluginId, "X-02S Wyvern flight visuals", "0.9.14")]
    public sealed class WyvernFlightPlugin : BaseUnityPlugin
    {
        private const string PluginId = "local.x02s.wyvern.flight";
        private Harmony harmony;
        internal static ManualLogSource FlightLog;
        internal static ConfigEntry<KeyCode> CanopyKey;
        internal static ConfigEntry<KeyCode> WingtipKey;
        internal static ConfigEntry<KeyCode> MusicToggleKey;
        internal static ConfigEntry<bool> MusicEnabled;
        internal static ConfigEntry<float> MusicVolume;
        internal static ConfigEntry<string> MusicStartOn;
        internal static ConfigEntry<bool> MusicLoop;

        private void Awake()
        {
            FlightLog = Logger;
            WyvernLiveryLoader.Initialize();
            CanopyKey = Config.Bind("Controls", "Canopy", KeyCode.F7,
                "Toggle the canopy in a parked single-player Wyvern. None disables the binding.");
            WingtipKey = Config.Bind("Controls", "Wingtips", KeyCode.F8,
                "Toggle the wingtips in a parked single-player Wyvern. None disables the binding.");
            MusicToggleKey = Config.Bind("Controls", "MusicToggle", KeyCode.F9,
                "Mute or unmute custom X-02S WyvernMusic soundtrack while flying. None disables the binding.");
            MusicEnabled = Config.Bind("Music", "Enabled", true,
                "Play custom audio tracks placed in WyvernMusic while flying the X-02S Strike Wyvern.");
            MusicVolume = Config.Bind("Music", "Volume", 1.0f,
                "Relative volume multiplier (0.0 to 1.5) inside Nuclear Option's Music mixer group.");
            MusicStartOn = Config.Bind("Music", "StartOn", "Spawn",
                "When to begin custom soundtrack playback: Spawn or Takeoff.");
            MusicLoop = Config.Bind("Music", "Loop", true,
                "Loop the custom soundtrack or repeat the WyvernMusic playlist.");
            if (CanopyKey.Value == WingtipKey.Value && CanopyKey.Value != KeyCode.None)
                Logger.LogWarning("Canopy and wingtips share a key. Set distinct keys to enable these controls.");
            WyvernMusicController.Initialize(gameObject);
            harmony = new Harmony(PluginId);
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Aircraft), "Awake"),
                postfix: new HarmonyMethod(typeof(WyvernFlightPlugin), nameof(OnAircraftAwake)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Gun), "SpawnBullet"),
                postfix: new HarmonyMethod(typeof(WyvernRailgunEffects), nameof(WyvernRailgunEffects.OnShot)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(WeaponStation), "Fire"),
                prefix: new HarmonyMethod(typeof(WyvernFlightPlugin), nameof(WaitForWeaponDeployment)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(WeaponStation), "LaunchMount"),
                prefix: new HarmonyMethod(typeof(WyvernFlightPlugin), nameof(WaitForMountDeployment)));
            var openCanopies = AccessTools.DeclaredMethod(typeof(Aircraft), "OpenCanopies");
            if (openCanopies != null)
            {
                harmony.Patch(openCanopies,
                    postfix: new HarmonyMethod(typeof(WyvernFlightPlugin), nameof(OnCanopyOpen)));
            }
            var canopyEject = AccessTools.DeclaredMethod(typeof(Canopy), "Eject");
            if (canopyEject != null)
            {
                harmony.Patch(canopyEject,
                    postfix: new HarmonyMethod(typeof(WyvernFlightPlugin), nameof(OnCanopyEject)));
            }
            foreach (var methodName in new[] { "PlayMusic", "CrossFadeMusic", "QueueMusicClip" })
            {
                var method = AccessTools.DeclaredMethod(typeof(MusicManager), methodName);
                if (method != null)
                {
                    harmony.Patch(method,
                        prefix: new HarmonyMethod(typeof(WyvernFlightPlugin), nameof(AllowStockMusic)));
                }
            }
        }

        private static readonly AccessTools.FieldRef<Canopy, AeroPart> CanopyAttachedPart =
            AccessTools.FieldRefAccess<Canopy, AeroPart>("attachedPart");

        private static bool WaitForWeaponDeployment(WeaponStation __instance, Unit __0, Unit __1) =>
            !(__0 is Aircraft owner) || owner.definition?.jsonKey != Bindings.AircraftId ||
            (owner.GetComponent<WyvernMotion>()?.AllowWeaponFire(__instance, __1, null) ?? true);

        private static bool WaitForMountDeployment(WeaponStation __instance, Unit __0, Unit __1, GlobalPosition __2) =>
            !(__0 is Aircraft owner) || owner.definition?.jsonKey != Bindings.AircraftId ||
            (owner.GetComponent<WyvernMotion>()?.AllowWeaponFire(__instance, __1, __2) ?? true);

        private static bool AllowStockMusic() => !WyvernMusicController.IsSuppressingStockMusic;

        private static void OnCanopyOpen(Aircraft __instance)
        {
            if (__instance == null || __instance.definition?.jsonKey != Bindings.AircraftId)
                return;
            __instance.GetComponent<WyvernMotion>()?.OnCanopyOpened();
        }

        private static void OnCanopyEject(Canopy __instance)
        {
            if (__instance == null)
                return;
            var owner = __instance.GetComponentInParent<Aircraft>() ?? CanopyAttachedPart(__instance)?.parentUnit as Aircraft;
            if (owner == null || owner.definition?.jsonKey != Bindings.AircraftId)
                return;
            owner.GetComponent<WyvernMotion>()?.OnCanopyJettisoned();
        }

        private void OnDestroy()
        {
            if (harmony != null)
                harmony.UnpatchSelf();
        }

        private static void OnAircraftAwake(Aircraft __instance)
        {
            if (__instance.definition == null || __instance.definition.jsonKey != Bindings.AircraftId)
                return;

            try
            {
                if (__instance.definition.aircraftParameters != null &&
                    __instance.definition.aircraftParameters.name != Bindings.AircraftId + "_parameters")
                {
                    var tuned = UnityEngine.Object.Instantiate(__instance.definition.aircraftParameters);
                    tuned.name = Bindings.AircraftId + "_parameters";
                    tuned.maxSpeed = 850f;
                    if (WyvernMusicController.HasConfiguredTracks)
                        tuned.takeoffMusic = null;
                    __instance.definition.aircraftParameters = tuned;
                }
                var motion = __instance.gameObject.AddComponent<WyvernMotion>();
                motion.Bind(__instance);
            }
            catch (Exception error)
            {
                FlightLog.LogError("Could not bind X-02S motion: " + error);
            }
        }
    }

    internal sealed class WyvernMotion : MonoBehaviour
    {
        private const float GearTravelTime = 4.5f;
        private const float StationarySpeed = 0.5f;
        private const float WingFoldSpeed = 220f;
        private const float WingUnfoldSpeed = 185f;
        private const float FoldedRcsReduction = 0.25f;
        private const float FoldedWingDragReduction = 0.15f;
        private static readonly AccessTools.FieldRef<LandingGear, float> GearCompression =
            AccessTools.FieldRefAccess<LandingGear, float>("compressionDistance");
        private static readonly AccessTools.FieldRef<LandingGear, float> GearSteering =
            AccessTools.FieldRefAccess<LandingGear, float>("steeringAngle");
        private static readonly AccessTools.FieldRef<Turbojet, float> EngineThrustRatio =
            AccessTools.FieldRefAccess<Turbojet, float>("thrustRatio");
        private static readonly AccessTools.FieldRef<AeroPart, float> PartDragArea =
            AccessTools.FieldRefAccess<AeroPart, float>("dragArea");
        private static readonly AccessTools.FieldRef<TailHook, float> HookDeployedAmount =
            AccessTools.FieldRefAccess<TailHook, float>("deployedAmount");
        private static readonly AccessTools.FieldRef<BayDoor, float> BayDoorOpenAmount =
            AccessTools.FieldRefAccess<BayDoor, float>("openAmount");
        private static readonly AccessTools.FieldRef<UnitPart, bool> PartDetached =
            AccessTools.FieldRefAccess<UnitPart, bool>("detachedFromUnit");

        private Aircraft aircraft;
        private GameObject visual;
        private AnimationClip gearTrack;
        private AnimationClip nozzleTrack;
        private AnimationClip hookTrack;
        private AnimationClip bayDoorsTrack;
        private AnimationClip sidePylonsTrack;
        private AnimationClip flareDoorsTrack;
        private AnimationClip gunHatchTrack;
        private AnimationClip railgunTrack;
        private CosmeticTrack canopy;
        private CosmeticTrack wingtips;
        private bool localCosmetics;
        private bool canopyOpenedBySystem;
        private Surface[] surfaces;
        private Wheel[] wheels;
        private Turbojet[] engines;
        private WyvernPresentation presentation;
        private WyvernDamageVisuals damageVisuals;
        private BayDoor[] forwardBayDoors;
        private static readonly AccessTools.FieldRef<Weapon, Hardpoint> WeaponHardpoint =
            AccessTools.FieldRefAccess<Weapon, Hardpoint>("hardpoint");
        [Flags]
        private enum Deployment { None = 0, Railgun = 1, MainBay = 2, SideBay = 4 }
        private WeaponStation pendingStation;
        private Unit pendingTarget;
        private GlobalPosition? pendingAimpoint;
        private Deployment pendingDeployment;
        private bool releasingPendingShot;
        private float bayHoldUntil;
        private Deployment heldBay;
        private Transform mainBayHardpoint;
        private Vector3 mainBayStowed;
        private GameObject railgunAssembly;
        private BayDoor[] sideBayDoors;
        private Transform flareDoorHingeL;
        private Transform flareDoorHingeR;
        private Transform sideBayHardpointL;
        private Transform sideBayHardpointR;
        private Transform portOuterPylon;
        private Transform starOuterPylon;
        private Vector3 stowedSideHpLocalL;
        private Vector3 stowedSideHpLocalR;
        private Vector3 stowedPortPylonAircraft;
        private Vector3 stowedStarPylonAircraft;
        private Transform tailHookAnchor;
        private TailHook tailHook;
        private float nextHookSearch;
        private float lastHookAmount = -1f;
        private float previewHookAmount;
        private float lastBayAmount = -1f;
        private float lastSidePylonAmount = -1f;
        private float lastFlareDoorAmount = -1f;
        private float gunHatchAmount;
        private float railgunAmount;
        private AeroPart[] wingAeroParts;
        private float[] baseWingDrag;
        private (UnitPart Part, Collider Collider)[] wingtipHitboxes;
        private float baseRcs;
        private float appliedRcsDelta;
        private float nozzleOpen;
        private bool autoWingFold;
        private Transform noseSteering;
        private Quaternion steeringRest;
        private float extension = 1f;
        private LandingGear.GearState lastState;
        private bool ready;
        private bool playerSeen;
        private bool taxiSeen;
        private bool airborneSeen;
        private bool? grounded;
        private float groundStateChanged;
        private float lastLoggedDeflection;

        internal void Bind(Aircraft owner)
        {
            aircraft = owner;
            var allNodes = aircraft.GetComponentsInChildren<Transform>(true);
            tailHookAnchor = Array.Find(allNodes, node => node.name == "tailHook_attachment");
            visual = Find(allNodes, Bindings.VisualRoot).gameObject;
            var animation = visual.GetComponent<Animation>();
            gearTrack = animation.GetClip(Bindings.GearClip);
            if (gearTrack == null)
                throw new InvalidOperationException("The serialized aircraft has no independent gear clip.");

            var canopyClip = animation.GetClip(Bindings.CanopyClip);
            var wingtipClip = animation.GetClip(Bindings.WingClip);
            nozzleTrack = animation.GetClip(Bindings.NozzleClip);
            hookTrack = animation.GetClip(Bindings.HookClip);
            bayDoorsTrack = animation.GetClip(Bindings.BayDoorsClip);
            sidePylonsTrack = animation.GetClip(Bindings.SidePylonsClip);
            flareDoorsTrack = animation.GetClip(Bindings.FlareDoorsClip);
            gunHatchTrack = animation.GetClip(Bindings.GunHatchClip);
            railgunTrack = animation.GetClip(Bindings.RailgunClip);
            if (canopyClip != null && wingtipClip != null)
            {
                canopy = new CosmeticTrack(canopyClip, "canopy", "closed", "open", 0f);
                wingtips = new CosmeticTrack(wingtipClip, "wingtips", "spread", "folded", 1f);
                ResetCosmetics();
            }
            else
                WyvernFlightPlugin.FlightLog.LogWarning("The serialized aircraft is missing a canopy or wingtip clip.");

            var model = visual.GetComponentsInChildren<Transform>(true);
            surfaces = Bindings.Surfaces.Select(binding => new Surface(Find(allNodes, binding.FlightHinge),
                Find(model, binding.ModelPivot), binding.ComposesWithWings && wingtips != null)).ToArray();
            engines = owner.GetComponentsInChildren<Turbojet>(true);
            presentation = WyvernPresentation.Bind(owner, allNodes, engines);
            damageVisuals = WyvernDamageVisuals.Bind(owner, model);
            wingAeroParts = owner.GetComponentsInChildren<AeroPart>(true)
                .Where(part => part.name == "wing1_L" || part.name == "wing1_R").ToArray();
            baseWingDrag = wingAeroParts.Select(part => PartDragArea(part)).ToArray();
            wingtipHitboxes = owner.GetComponentsInChildren<UnitPart>(true)
                .Where(part => part.name == "wingtip_L" || part.name == "wingtip_R")
                .Select(part => (Part: part, Collider: part.GetComponent<Collider>()))
                .Where(entry => entry.Collider != null).ToArray();
            var allBayDoors = owner.GetComponentsInChildren<BayDoor>(true);
            forwardBayDoors = allBayDoors.Where(door => door.name.StartsWith("weaponDoor_F", StringComparison.Ordinal)).ToArray();
            sideBayDoors = allBayDoors.Where(door => door.name.StartsWith("sideBayDoor_", StringComparison.Ordinal)).ToArray();
            baseRcs = owner.RCS;
            if (nozzleTrack != null)
                nozzleTrack.SampleAnimation(visual, nozzleTrack.length);
            if (hookTrack != null)
                hookTrack.SampleAnimation(visual, 0f);
            if (bayDoorsTrack != null)
                bayDoorsTrack.SampleAnimation(visual, 0f);
            if (sidePylonsTrack != null)
                sidePylonsTrack.SampleAnimation(visual, 0f);
            if (flareDoorsTrack != null)
                flareDoorsTrack.SampleAnimation(visual, 0f);
            if (gunHatchTrack != null)
                gunHatchTrack.SampleAnimation(visual, 0f);
            if (railgunTrack != null)
                railgunTrack.SampleAnimation(visual, 0f);
            flareDoorHingeL = Array.Find(allNodes, node => node.name == "flareDoorHinge_L");
            flareDoorHingeR = Array.Find(allNodes, node => node.name == "flareDoorHinge_R");
            mainBayHardpoint = Array.Find(allNodes, node => node.name == "weaponBay_F");
            if (mainBayHardpoint != null)
                mainBayStowed = mainBayHardpoint.localPosition;
            railgunAssembly = Array.Find(model, node => node.name == "RailgunArm1_10")?.gameObject;
            sideBayHardpointL = Array.Find(allNodes, node => node.name == "sideWeaponBay_L");
            sideBayHardpointR = Array.Find(allNodes, node => node.name == "sideWeaponBay_R");
            portOuterPylon = Array.Find(model, node => node.name == "PortOuterPylon_262");
            starOuterPylon = Array.Find(model, node => node.name == "StarOuterPylon_259");
            if (sideBayHardpointL != null)
                stowedSideHpLocalL = sideBayHardpointL.localPosition;
            if (sideBayHardpointR != null)
                stowedSideHpLocalR = sideBayHardpointR.localPosition;
            if (portOuterPylon != null)
                stowedPortPylonAircraft = aircraft.transform.InverseTransformPoint(portOuterPylon.position);
            if (starOuterPylon != null)
                stowedStarPylonAircraft = aircraft.transform.InverseTransformPoint(starOuterPylon.position);
            var gear = owner.GetComponentsInChildren<LandingGear>(true);
            wheels = new[]
            {
                new Wheel(FindGear(gear, "F"), Find(model, "NoseGearSuspension_207"), Find(model, "NoseGearWheel_206"), 0.370f),
                new Wheel(FindGear(gear, "L"), Find(model, "PortGearSuspension_227"), Find(model, "PortGearWheel_226"), 0.516f),
                new Wheel(FindGear(gear, "R"), Find(model, "StarGearSuspension_217"), Find(model, "StarGearWheel_216"), 0.516f),
            };
            noseSteering = Find(model, "NoseGearSteering_211");
            steeringRest = noseSteering.localRotation;
            ready = true;
            WyvernFlightPlugin.FlightLog.LogInfo("Bound X-02S gear and " + surfaces.Length + " flight hinges.");
        }

        private void LateUpdate()
        {
            if (!ready)
                return;

            if (!IsPreviewAircraft() && GameManager.IsLocalAircraft(aircraft))
                WyvernMusicController.ReportLocalWyvern(aircraft);

            var state = aircraft.gearState;
            if (state == LandingGear.GearState.LockedExtended)
                extension = 1f;
            else if (state == LandingGear.GearState.LockedRetracted)
                extension = 0f;
            else if (state == LandingGear.GearState.Extending || state == LandingGear.GearState.Retracting)
                extension = Mathf.MoveTowards(extension, state == LandingGear.GearState.Extending ? 1f : 0f,
                    Time.deltaTime / GearTravelTime);

            gearTrack.SampleAnimation(visual, extension * gearTrack.length);
            var compressionEnabled = state == LandingGear.GearState.LockedExtended;
            noseSteering.localRotation = steeringRest * Quaternion.Euler(0,
                compressionEnabled ? GearSteering(wheels[0].Gear) : 0f, 0);
            var speed = aircraft.rb == null ? 0f : Vector3.Dot(aircraft.rb.velocity, aircraft.transform.forward);
            foreach (var wheel in wheels)
                wheel.Update(aircraft.transform.up, speed, compressionEnabled);

            UpdateNozzles();
            UpdateHook();
            UpdateWeapons();
            UpdateCosmetics();
            damageVisuals?.Update();
            presentation?.Update(wingtips == null ? 1f : wingtips.Position,
                Mathf.Max(0f, lastHookAmount), damageVisuals);
            var largestDeflection = 0f;
            foreach (var surface in surfaces)
                largestDeflection = Mathf.Max(largestDeflection, surface.Update());
            RecordFlight(state, speed, largestDeflection);
        }

        private void UpdateNozzles()
        {
            if (nozzleTrack == null || engines == null || engines.Length == 0)
                return;
            var sum = 0f;
            var count = 0;
            foreach (var engine in engines)
            {
                if (engine == null)
                    continue;
                sum += Mathf.Clamp01(EngineThrustRatio(engine));
                count++;
            }
            var target = count > 0 ? sum / count : 0f;
            nozzleOpen = Mathf.MoveTowards(nozzleOpen, target, Time.deltaTime * 2.5f);
            nozzleTrack.SampleAnimation(visual, (1f - nozzleOpen) * nozzleTrack.length);
        }

        private void OnDestroy() => WyvernMusicController.ClearLocalWyvern(aircraft);

        private bool IsPreviewAircraft() =>
            !aircraft.networked || aircraft.gameObject.layer == PhysicsLayers.IgnoreCollisions;

        private bool HasRailgunEquipped()
        {
            if (aircraft.weaponManager?.hardpointSets != null)
            {
                foreach (var set in aircraft.weaponManager.hardpointSets)
                {
                    if (set?.weaponMount != null && set.weaponMount.jsonKey == Bindings.RailgunMountKey)
                        return true;
                }
            }
            if (aircraft.weaponStations != null)
            {
                foreach (var station in aircraft.weaponStations)
                {
                    if (station?.WeaponInfo != null && station.WeaponInfo.shortName == Bindings.RailgunShortName)
                        return true;
                }
            }
            return false;
        }

        private bool SampleWeaponTrack(AnimationClip track, ref float lastAmount, float amount)
        {
            if (track == null)
                return false;
            var clamped = Mathf.Clamp01(amount);
            if (clamped <= 0.001f)
                clamped = 0f;
            else if (clamped >= 0.999f)
                clamped = 1f;
            if (Mathf.Abs(clamped - lastAmount) <= 1e-4f)
                return false;
            lastAmount = clamped;
            track.SampleAnimation(visual, clamped * track.length);
            return true;
        }

        private static void SyncSideBayHardpoint(
            Transform aircraftRoot,
            Transform pylon,
            Vector3 stowedPylonAircraft,
            Transform hardpoint,
            Vector3 stowedHpLocal)
        {
            if (pylon == null || hardpoint == null || hardpoint.parent == null)
                return;
            var deltaAircraft = aircraftRoot.InverseTransformPoint(pylon.position) - stowedPylonAircraft;
            var deltaWorld = aircraftRoot.TransformVector(deltaAircraft);
            hardpoint.localPosition = stowedHpLocal + hardpoint.parent.InverseTransformVector(deltaWorld);
        }

        private void UpdateHook()
        {
            if (hookTrack == null)
                return;
            if (tailHookAnchor != null && tailHookAnchor.childCount > 0)
            {
                if (tailHook == null || tailHookAnchor.childCount > 1)
                {
                    foreach (var childHook in tailHookAnchor.GetComponentsInChildren<TailHook>(true))
                    {
                        foreach (var renderer in childHook.GetComponentsInChildren<Renderer>(true))
                            renderer.enabled = false;
                        tailHook = childHook;
                    }
                }
            }
            else if (tailHook == null && Time.time >= nextHookSearch)
            {
                nextHookSearch = Time.time + 0.5f;
                tailHook = FindTailHookFallback();
                if (tailHook != null)
                {
                    foreach (var renderer in tailHook.GetComponentsInChildren<Renderer>(true))
                        renderer.enabled = false;
                }
            }

            float amount;
            if (IsPreviewAircraft())
            {
                var hasHook = tailHook != null || (aircraft.weaponManager != null && aircraft.weaponManager.HasTailHook());
                previewHookAmount = Mathf.MoveTowards(previewHookAmount, hasHook ? 1f : 0f,
                    Time.deltaTime / hookTrack.length);
                amount = previewHookAmount;
            }
            else
            {
                amount = tailHook == null ? 0f : Mathf.Clamp01(HookDeployedAmount(tailHook));
            }
            SampleWeaponTrack(hookTrack, ref lastHookAmount, amount);
        }

        private TailHook FindTailHookFallback()
        {
            var hook = aircraft.GetComponentInChildren<TailHook>(true);
            if (hook != null)
                return hook;
            if (aircraft.partLookup == null)
                return null;
            for (var index = 0; index < aircraft.partLookup.Count; index++)
            {
                var part = aircraft.partLookup[index];
                if (part == null)
                    continue;
                hook = part.GetComponentInChildren<TailHook>(true);
                if (hook != null)
                    return hook;
            }
            return null;
        }

        internal bool AllowWeaponFire(WeaponStation station, Unit target, GlobalPosition? aimpoint)
        {
            if (releasingPendingShot || station == null || station.Ammo <= 0)
                return true;
            var deployment = Deployment.None;
            if (station.WeaponInfo?.shortName == Bindings.RailgunShortName)
                deployment = Deployment.Railgun;
            else
            {
                // The game can group identical missiles from multiple mounts in one station.
                foreach (var weapon in station.Weapons)
                {
                    var mount = weapon == null ? null : WeaponHardpoint(weapon)?.transform;
                    if (mount == null)
                        continue;
                    if (mount == mainBayHardpoint && !HasRailgunEquipped())
                        deployment |= Deployment.MainBay;
                    if (mount.name.StartsWith("sideWeaponBay_", StringComparison.Ordinal))
                        deployment |= Deployment.SideBay;
                }
            }
            if (deployment == Deployment.None)
                return true;
            if (deployment == Deployment.Railgun && railgunAmount >= 1f)
                return true;

            pendingStation = station;
            pendingTarget = target;
            pendingAimpoint = aimpoint;
            pendingDeployment = deployment;
            return false;
        }

        private static float DoorOpening(BayDoor[] doors)
        {
            var opening = 0f;
            foreach (var door in doors)
                if (door != null)
                    opening = Mathf.Max(opening, Mathf.Clamp01(BayDoorOpenAmount(door)));
            return opening;
        }

        private void UpdateWeapons()
        {
            if (pendingStation != null && (aircraft.weaponManager.currentWeaponStation != pendingStation ||
                pendingStation.Ammo <= 0))
            {
                pendingStation = null;
                pendingTarget = null;
                pendingAimpoint = null;
                pendingDeployment = Deployment.None;
            }

            var railgunEquipped = HasRailgunEquipped();
            var hold = Time.time < bayHoldUntil ? heldBay : Deployment.None;
            var activeDeployment = pendingDeployment | hold;
            var mainRequested = (activeDeployment & Deployment.MainBay) != 0;
            var sideRequested = (activeDeployment & Deployment.SideBay) != 0;
            var sideTarget = sideRequested ? 1f : DoorOpening(sideBayDoors);
            var sideOpen = Mathf.MoveTowards(Mathf.Max(0f, lastBayAmount), sideTarget,
                Time.deltaTime / bayDoorsTrack.length);
            SampleWeaponTrack(bayDoorsTrack, ref lastBayAmount, sideOpen);

            var pylonOpen = Mathf.InverseLerp(0.3f, 1.0f, sideOpen);
            if (SampleWeaponTrack(sidePylonsTrack, ref lastSidePylonAmount, pylonOpen))
            {
                SyncSideBayHardpoint(aircraft.transform, portOuterPylon, stowedPortPylonAircraft,
                    sideBayHardpointL, stowedSideHpLocalL);
                SyncSideBayHardpoint(aircraft.transform, starOuterPylon, stowedStarPylonAircraft,
                    sideBayHardpointR, stowedSideHpLocalR);
            }

            if (flareDoorsTrack != null)
            {
                var openL = flareDoorHingeL == null
                    ? 0f
                    : Mathf.Clamp01(Mathf.Abs(Mathf.DeltaAngle(0f, flareDoorHingeL.localEulerAngles.z)) / 90f);
                var openR = flareDoorHingeR == null
                    ? 0f
                    : Mathf.Clamp01(Mathf.Abs(Mathf.DeltaAngle(0f, flareDoorHingeR.localEulerAngles.z)) / 90f);
                SampleWeaponTrack(flareDoorsTrack, ref lastFlareDoorAmount, Mathf.Max(openL, openR));
            }

            bool gunSelected;
            bool railgunSelected;
            if (IsPreviewAircraft())
            {
                gunSelected = false;
                railgunSelected = HasRailgunEquipped();
            }
            else
            {
                var station = aircraft.weaponManager == null ? null : aircraft.weaponManager.currentWeaponStation;
                var info = station == null ? null : station.WeaponInfo;
                gunSelected = info != null && info.gun && info.shortName != Bindings.RailgunShortName && station.Ammo > 0;
                railgunSelected = info != null && info.shortName == Bindings.RailgunShortName && station.Ammo > 0;
            }
            if (gunHatchTrack != null)
            {
                var target = gunSelected ? 1f : 0f;
                if (!Mathf.Approximately(gunHatchAmount, target))
                {
                    gunHatchAmount = Mathf.MoveTowards(gunHatchAmount, target, Time.deltaTime / gunHatchTrack.length);
                    gunHatchTrack.SampleAnimation(visual, gunHatchAmount * gunHatchTrack.length);
                }
            }
            if (railgunTrack != null)
            {
                if (railgunAssembly != null && railgunAssembly.activeSelf != railgunEquipped)
                    railgunAssembly.SetActive(railgunEquipped);
                var mainOpen = railgunEquipped ? 0f : DoorOpening(forwardBayDoors);
                var target = railgunSelected || mainRequested ? 1f : mainOpen;
                if (!Mathf.Approximately(railgunAmount, target))
                {
                    railgunAmount = Mathf.MoveTowards(railgunAmount, target, Time.deltaTime / railgunTrack.length);
                    railgunTrack.SampleAnimation(visual, railgunAmount * railgunTrack.length);
                }
                if (!railgunEquipped && mainBayHardpoint != null)
                {
                    var drop = aircraft.transform.TransformVector(Vector3.down * (0.55f * railgunAmount));
                    mainBayHardpoint.localPosition = mainBayStowed + mainBayHardpoint.parent.InverseTransformVector(drop);
                }
            }

            if (pendingStation == null ||
                ((pendingDeployment & Deployment.SideBay) != 0 && pylonOpen < 1f) ||
                ((pendingDeployment & (Deployment.MainBay | Deployment.Railgun)) != 0 && railgunAmount < 1f))
                return;
            var queuedStation = pendingStation;
            var targetUnit = pendingTarget;
            var aimpoint = pendingAimpoint;
            heldBay = pendingDeployment;
            bayHoldUntil = Time.time + 1.5f;
            pendingStation = null;
            pendingTarget = null;
            pendingAimpoint = null;
            pendingDeployment = Deployment.None;
            releasingPendingShot = true;
            try
            {
                if (aimpoint.HasValue)
                    queuedStation.LaunchMount(aircraft, targetUnit, aimpoint.Value);
                else
                    queuedStation.Fire(aircraft, targetUnit);
            }
            finally { releasingPendingShot = false; }
        }

        private void UpdateAutoWingGeometry()
        {
            var onWheels = Array.Exists(wheels, wheel => wheel.Gear != null && wheel.Gear.WeightOnWheel(0.02f));
            var airborneClean = !onWheels && aircraft.gearState == LandingGear.GearState.LockedRetracted;
            if (airborneClean && aircraft.speed >= WingFoldSpeed)
            {
                if (!autoWingFold)
                {
                    autoWingFold = true;
                    wingtips.SetTarget(0f, Log, "auto high-speed");
                }
            }
            else if (autoWingFold && (!airborneClean || aircraft.speed <= WingUnfoldSpeed))
            {
                autoWingFold = false;
                wingtips.SetTarget(1f, Log, "auto low-speed");
            }
            else if (!airborneClean && aircraft.speed >= 5f && wingtips.Target < 0.5f)
            {
                wingtips.SetTarget(1f, Log, "auto takeoff");
            }
        }

        private void ApplyFoldAeroAndStealth()
        {
            var folded = 1f - wingtips.Position;
            var desiredRcsDelta = -baseRcs * FoldedRcsReduction * folded;
            var step = desiredRcsDelta - appliedRcsDelta;
            if (Mathf.Abs(step) > 1e-6f)
            {
                aircraft.ModifyRCS(step);
                appliedRcsDelta = desiredRcsDelta;
            }
            for (var index = 0; index < wingAeroParts.Length; index++)
            {
                var part = wingAeroParts[index];
                if (part != null)
                    PartDragArea(part) = baseWingDrag[index] * (1f - FoldedWingDragReduction * folded);
            }
            if (wingtipHitboxes != null)
            {
                var outerActive = wingtips.Position >= 0.35f;
                for (var index = 0; index < wingtipHitboxes.Length; index++)
                {
                    var entry = wingtipHitboxes[index];
                    if (entry.Collider != null && entry.Part != null && !PartDetached(entry.Part) &&
                        entry.Collider.enabled != outerActive)
                    {
                        entry.Collider.enabled = outerActive;
                    }
                }
            }
        }

        private bool IsLocalSinglePlayer() =>
            GameManager.gameState == GameState.SinglePlayer && GameManager.IsLocalAircraft(aircraft);

        private void UpdateCosmetics()
        {
            if (canopy == null)
                return;
            var local = IsLocalSinglePlayer();
            if (local != localCosmetics)
            {
                localCosmetics = local;
                if (local && !canopyOpenedBySystem && !aircraft.HasEjected() &&
                    (damageVisuals == null || !damageVisuals.CanopyHidden))
                {
                    ResetCosmetics();
                    Log("cosmetics reset: canopy closed, wingtips spread");
                }
            }
            UpdateAutoWingGeometry();
            var canopyIntact = damageVisuals == null || !damageVisuals.CanopyHidden;
            if (!local)
            {
                if (canopyIntact)
                    canopy.Advance(visual, Time.deltaTime, Log);
                wingtips.AdvanceAndSample(visual, Time.deltaTime, Log);
                ApplyFoldAeroAndStealth();
                return;
            }

            var canopyKey = WyvernFlightPlugin.CanopyKey.Value;
            var wingtipKey = WyvernFlightPlugin.WingtipKey.Value;
            if (canopyKey != wingtipKey && ReInput.isReady && ReInput.controllers.Keyboard.enabled)
            {
                var keyboard = ReInput.controllers.Keyboard;
                if (canopyKey != KeyCode.None && keyboard.GetKeyDown(canopyKey))
                    TryToggleCosmetic(true);
                if (wingtipKey != KeyCode.None && keyboard.GetKeyDown(wingtipKey))
                    TryToggleCosmetic(false);
            }
            if (canopyIntact)
                canopy.Advance(visual, Time.deltaTime, Log);
            wingtips.AdvanceAndSample(visual, Time.deltaTime, Log);
            ApplyFoldAeroAndStealth();
        }

        private void ResetCosmetics()
        {
            autoWingFold = false;
            canopyOpenedBySystem = false;
            canopy.Reset(visual);
            wingtips.Reset(visual);
            if (wingAeroParts != null)
                ApplyFoldAeroAndStealth();
        }

        internal void OnCanopyOpened()
        {
            if (canopy == null || (damageVisuals != null && damageVisuals.CanopyHidden))
                return;
            canopyOpenedBySystem = true;
            canopy.SetTarget(1f, Log, "open canopies");
        }

        internal void OnCanopyJettisoned() => damageVisuals?.JettisonCanopy();

        internal bool TryToggleCosmetic(bool isCanopy)
        {
            if (!ready || canopy == null || !IsLocalSinglePlayer() || !Application.isFocused ||
                !GameManager.flightControlsEnabled || GameplayUI.GameIsPaused || Time.timeScale <= 0f ||
                CursorManager.GetFlags() != CursorFlags.None ||
                (isCanopy && (canopyOpenedBySystem || (damageVisuals != null && damageVisuals.CanopyHidden))) ||
                !aircraft.pilots.Any(pilot => pilot != null && !pilot.dead &&
                    !pilot.ejected && pilot.currentState == pilot.playerState) ||
                aircraft.rb == null || aircraft.rb.velocity.sqrMagnitude >= StationarySpeed * StationarySpeed ||
                aircraft.gearState != LandingGear.GearState.LockedExtended ||
                !wheels.All(wheel => wheel.Gear != null && wheel.Gear.WeightOnWheel(0.02f)))
                return false;

            var track = isCanopy ? canopy : wingtips;
            track.Toggle(Log);
            return true;
        }

        private sealed class CosmeticTrack
        {
            private readonly AnimationClip clip;
            private readonly string name;
            private readonly string defaultPose;
            private readonly string alternatePose;
            private readonly float defaultEndpoint;
            private float position;
            private float target;

            internal CosmeticTrack(AnimationClip clip, string name, string defaultPose, string alternatePose,
                float defaultEndpoint)
            {
                this.clip = clip;
                this.name = name;
                this.defaultPose = defaultPose;
                this.alternatePose = alternatePose;
                this.defaultEndpoint = defaultEndpoint;
            }

            internal float Position => position;
            internal float Target => target;

            internal void Reset(GameObject visual)
            {
                position = target = defaultEndpoint;
                clip.SampleAnimation(visual, position * clip.length);
            }

            internal void Toggle(Action<string> log)
            {
                target = 1f - target;
                log(name + " moving toward " + TargetPose + " from " + position.ToString("F2"));
            }

            internal void SetTarget(float desired, Action<string> log, string reason)
            {
                if (Mathf.Approximately(target, desired))
                    return;
                target = desired;
                log(name + " " + reason + " moving toward " + TargetPose + " from " + position.ToString("F2"));
            }

            internal void Sample(GameObject visual)
            {
                clip.SampleAnimation(visual, position * clip.length);
            }

            internal void Advance(GameObject visual, float elapsed, Action<string> log)
            {
                if (position == target || elapsed <= 0f)
                    return;
                position = Mathf.MoveTowards(position, target, elapsed / clip.length);
                clip.SampleAnimation(visual, position * clip.length);
                if (position == target)
                    log(name + " reached " + TargetPose);
            }

            internal void AdvanceAndSample(GameObject visual, float elapsed, Action<string> log)
            {
                if (position != target && elapsed > 0f)
                {
                    position = Mathf.MoveTowards(position, target, elapsed / clip.length);
                    clip.SampleAnimation(visual, position * clip.length);
                    if (position == target)
                        log(name + " reached " + TargetPose);
                    return;
                }
                clip.SampleAnimation(visual, position * clip.length);
            }

            private string TargetPose => target == defaultEndpoint ? defaultPose : alternatePose;
        }

        private void RecordFlight(LandingGear.GearState state, float speed, float deflection)
        {
            if (!GameManager.IsLocalAircraft(aircraft))
                return;
            if (!playerSeen)
            {
                playerSeen = true;
                Log("local player spawned");
            }

            if (lastState != state)
            {
                lastState = state;
                Log("gear=" + state + ", visual extension=" + extension.ToString("F2"));
            }
            var onWheels = Array.Exists(wheels, wheel => wheel.Gear != null && wheel.Gear.WeightOnWheel(0.02f));
            if (onWheels != grounded && Time.time >= groundStateChanged + 0.5f)
            {
                grounded = onWheels;
                groundStateChanged = Time.time;
                if (onWheels)
                    Log(airborneSeen ? "touchdown" : "weight on wheels");
            }
            if (grounded == false && taxiSeen && !airborneSeen && aircraft.radarAlt > 3f && speed > 35f)
            {
                airborneSeen = true;
                Log("airborne");
            }
            if (grounded == true && !taxiSeen && speed > 3f)
            {
                taxiSeen = true;
                Log("rolling with weight on wheels");
            }
            if (lastLoggedDeflection == 0f && deflection > 3f)
            {
                lastLoggedDeflection = deflection;
                Log("live surface deflection " + deflection.ToString("F1") + " degrees");
            }
        }

        private void Log(string message)
        {
            WyvernFlightPlugin.FlightLog.LogInfo("X-02S " + aircraft.GetInstanceID() + " " + message +
                ", speed=" + aircraft.speed.ToString("F1") + " m/s, radar alt=" + aircraft.radarAlt.ToString("F1") + " m");
        }

        private static LandingGear FindGear(IEnumerable<LandingGear> gear, string suffix)
        {
            return gear.Single(part => part.name == "gear_" + suffix + "_sprung");
        }

        private static Transform Find(IEnumerable<Transform> nodes, string name)
        {
            return nodes.Single(node => node.name == name);
        }

        private sealed class Surface
        {
            private readonly Transform hinge;
            private readonly Transform pivot;
            private readonly Quaternion reverseRest;
            private readonly Quaternion pivotRest;
            private readonly bool composesWithWings;
            private readonly float deadbandDeg;
            private readonly float smoothTime;
            private float filteredTarget;
            private float smoothedAngle;
            private float angleVelocity;

            internal Surface(Transform hinge, Transform pivot, bool composesWithWings)
            {
                this.hinge = hinge;
                this.pivot = pivot;
                this.composesWithWings = composesWithWings;
                // Wing-root/aft tailerons compose with wing fold and amplify 50 Hz FBW micro-reversals.
                deadbandDeg = composesWithWings ? 0.35f : 0.15f;
                smoothTime = composesWithWings ? 0.08f : 0.045f;
                reverseRest = Quaternion.Inverse(hinge.localRotation);
                pivotRest = pivot.localRotation;
            }

            internal float Update()
            {
                if (hinge == null || pivot == null)
                    return 0f;
                var deflection = reverseRest * hinge.localRotation;
                var sign = deflection.w < 0f ? -1f : 1f;
                var rawAngle = 2f * Mathf.Atan2(deflection.x * sign, deflection.w * sign) * Mathf.Rad2Deg;
                var dt = Time.deltaTime;
                if (dt > 0f)
                {
                    if (rawAngle > filteredTarget + deadbandDeg)
                        filteredTarget = rawAngle - deadbandDeg;
                    else if (rawAngle < filteredTarget - deadbandDeg)
                        filteredTarget = rawAngle + deadbandDeg;
                    if (Mathf.Abs(rawAngle) <= 0.05f)
                        filteredTarget = Mathf.MoveTowards(filteredTarget, 0f, dt * 8f);
                    smoothedAngle = Mathf.SmoothDamp(smoothedAngle, filteredTarget, ref angleVelocity,
                        smoothTime, Mathf.Infinity, dt);
                    if (Mathf.Abs(smoothedAngle) < 0.005f && Mathf.Abs(filteredTarget) < 0.005f)
                    {
                        smoothedAngle = 0f;
                        angleVelocity = 0f;
                    }
                }
                var smoothDeflection = Quaternion.AngleAxis(smoothedAngle, Vector3.right);
                pivot.localRotation = (composesWithWings ? pivot.localRotation : pivotRest) * smoothDeflection;
                return Mathf.Abs(smoothedAngle);
            }
        }

        private sealed class Wheel
        {
            internal readonly LandingGear Gear;
            private readonly Transform suspension;
            private readonly Transform wheel;
            private readonly Quaternion wheelRest;
            private readonly float radius;
            private readonly Vector3 suspensionRest;
            private float roll;

            internal Wheel(LandingGear gear, Transform suspension, Transform wheel, float radius)
            {
                Gear = gear;
                this.suspension = suspension;
                this.wheel = wheel;
                this.radius = radius;
                wheelRest = wheel.localRotation;
                suspensionRest = suspension.localPosition;
            }

            internal void Update(Vector3 up, float speed, bool extended)
            {
                if (Gear == null || wheel == null || suspension == null)
                    return;
                if (extended)
                {
                    var displacement = suspension.parent.InverseTransformVector(up * GearCompression(Gear));
                    suspension.localPosition = suspensionRest + displacement;
                    if (Gear.WeightOnWheel(0.02f))
                        roll = Mathf.Repeat(roll + speed * Mathf.Rad2Deg / radius * Time.deltaTime, 360f);
                }
                else if (Gear.name == "gear_F_sprung")
                    suspension.localPosition = suspensionRest; // The source has no nose suspension translation curve.
                wheel.localRotation = wheelRest * Quaternion.Euler(roll, 0, 0);
            }
        }
    }
}
