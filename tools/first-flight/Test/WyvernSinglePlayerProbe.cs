using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;

namespace Wyvern
{
    [BepInPlugin(PluginId, "X-02S single-player test", "0.1.0")]
    public sealed class WyvernSinglePlayerProbe : BaseUnityPlugin
    {
        private const string PluginId = "local.x02s.wyvern.test";
        private static Aircraft driven;
        private static float throttle;
        private static float brake;
        private static int inputFrames;
        private static string aircraftId;
        private static Action<string> write;
        private static Aircraft observed;
        private static Aircraft initialized;
        private static LandingGear[] wheels;
        private static Turbojet[] engines;
        private static Collider[] spawnColliders;
        private static int contactsRemaining;
        private Harmony harmony;
        private bool testCosmetics;
        private Quaternion[] parkedPose;
        private Quaternion parkedNozzle;
        private bool nozzleMoved;
        private bool autoFoldObserved;

        private void Awake()
        {
            if (!Environment.GetCommandLineArgs().Contains("-x02s-single-player-probe"))
                return;
            testCosmetics = Environment.GetCommandLineArgs().Contains("-x02s-cosmetics-probe");
            aircraftId = Environment.GetEnvironmentVariable("X02S_PROBE_AIRCRAFT") ?? Bindings.AircraftId;
            write = Logger.LogInfo;
            harmony = new Harmony(PluginId);
            Patch(typeof(Aircraft), "Awake", nameof(TraceAwake));
            Patch(typeof(Aircraft), nameof(Aircraft.FilterInputs), nameof(ApplyInputs));
            Patch(typeof(Spawner), "SpawnAircraft", nameof(TraceSpawn), true);
            Patch(typeof(AeroPart), "OnCollisionEnter", nameof(TraceContact));
            Patch(typeof(UnitPart), "TakeDamage", nameof(TracePartDamage));
            Patch(typeof(Pilot), "ApplyDamage", nameof(TracePilotDamage));
            Patch(typeof(LandingGear), "BreakWheel", nameof(TraceWheelBreak));
            StartCoroutine(GuardedRun());
        }

        private void Patch(Type type, string methodName, string hookName, bool after = false)
        {
            var method = AccessTools.DeclaredMethod(type, methodName);
            var hook = new HarmonyMethod(typeof(WyvernSinglePlayerProbe), hookName);
            harmony.Patch(method, prefix: after ? null : hook, postfix: after ? hook : null);
        }

        private void OnDestroy()
        {
            if (harmony != null)
                harmony.UnpatchSelf();
        }

        private IEnumerator GuardedRun()
        {
            using (var run = Run())
            {
                while (true)
                {
                    object step;
                    try
                    {
                        if (!run.MoveNext())
                            break;
                        step = run.Current;
                    }
                    catch (Exception error)
                    {
                        Logger.LogError(error);
                        Application.Quit(1);
                        yield break;
                    }
                    yield return step;
                }
            }
            Application.Quit();
        }

        private IEnumerator<object> Run()
        {
            // Same mission and host entry points used by the single-player menu.
            var deadline = Time.realtimeSinceStartup + 120f;
            while (Blueprinter.Api.CurrentState.ToString() != "Ready" || GameManager.gameState != GameState.Menu)
            {
                CheckDeadline(deadline, "Single-player menu did not become ready.");
                yield return null;
            }

            var mission = MissionSaveLoad.LoadDefault();
            MissionManager.SetMission(mission, false);
            NetworkManagerNuclearOption.i.StartHost(new HostOptions(SocketType.Steam, GameState.SinglePlayer, mission.MapKey));
            Logger.LogInfo("Started stock Free Flight through the single-player host.");

            Player player;
            deadline = Time.realtimeSinceStartup + 180f;
            while (!GameManager.GetLocalPlayer(out player) || !MissionManager.IsRunning || Spawner.i == null)
            {
                CheckDeadline(deadline, "Free Flight did not start with a local player and spawner.");
                yield return null;
            }

            var baseName = Environment.GetEnvironmentVariable("X02S_PROBE_BASE");
            if (string.IsNullOrEmpty(baseName) && aircraftId == Bindings.AircraftId)
                baseName = "airstrip_city2";
            var hangarName = Environment.GetEnvironmentVariable("X02S_PROBE_HANGAR");
            if (!string.IsNullOrEmpty(hangarName))
                SelectDiagnosticHangar(baseName, hangarName);
            var candidates = FindObjectsOfType<Airbase>().Where(airbase => airbase.CurrentHQ != null &&
                    (string.IsNullOrEmpty(baseName) || airbase.name == baseName || airbase.name.Contains(baseName)))
                .Select(airbase => new { Base = airbase, Choices = airbase.GetAvailableAircraft().ToArray() })
                .Where(candidate => candidate.Choices.Any(plane => plane.jsonKey == aircraftId))
                .OrderByDescending(candidate => candidate.Base.CurrentHQ == player.HQ)
                .ThenBy(candidate => candidate.Base.name, StringComparer.Ordinal).ToArray();
            if (candidates.Length == 0)
                throw new InvalidOperationException($"Free Flight has no matching airbase that offers {aircraftId} at {baseName ?? "any base"}.");
            var staging = candidates[0];
            var definition = staging.Choices.Single(plane => plane.jsonKey == aircraftId);
            if (player.HQ != staging.Base.CurrentHQ)
                player.SetFaction(staging.Base.CurrentHQ, false);
            Logger.LogInfo("Selectable at " + staging.Base.name + ": " + string.Join(", ", staging.Choices.Select(choice => choice.jsonKey)) +
                "; requesting " + definition.jsonKey + ".");
            // Allow the stock mission's first frame and its initial player setup to complete.
            yield return new WaitForSecondsRealtime(2f);

            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("X02S_PROBE_MENU_ONLY")))
            {
                GameplayUI.i.SelectAirbase(staging.Base);
                GameplayUI.i.SelectAircraft();
                yield return null;
                var menu = FindObjectOfType<AircraftSelectionMenu>();
                if (menu == null || !menu.CanFlyAircraft(definition))
                    throw new InvalidOperationException($"The stock aircraft selection menu rejected {aircraftId} at {staging.Base.name}.");
                AccessTools.DeclaredMethod(typeof(AircraftSelectionMenu), "SetSelectedType").Invoke(menu, new object[] { definition });
                yield return new WaitForSecondsRealtime(1.5f);
                Logger.LogInfo($"Stock aircraft selection verified: {aircraftId} at {staging.Base.name}.");
                Capture("aircraft-selection");
                yield return new WaitForEndOfFrame();
                yield break;
            }

            var weaponsOnly = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("X02S_PROBE_WEAPONS"));
            var spawnLoadout = weaponsOnly ? BuildWeaponsLoadout(definition) : null;
            if (player.Aircraft != null)
                player.Aircraft.ReturnToInventory();
            foreach (var step in Spawn(player, staging.Base, definition, spawnLoadout))
                yield return step;
            var plane = observed;
            Logger.LogInfo("Local player spawned " + plane.definition.jsonKey + " id=" + plane.persistentID + ".");
            driven = plane;
            brake = 1f;
            var settledAt = Time.realtimeSinceStartup + 3f;
            var previousContact = "";
            while (Time.realtimeSinceStartup < settledAt)
            {
                var state = WheelState(wheels);
                if (state != previousContact)
                {
                    Logger.LogInfo($"Wheel state at {Time.time:F3}, position={plane.transform.GlobalPosition()}: {state}");
                    previousContact = state;
                }
                DismissPause();
                yield return null;
            }
            DismissPause();
            Logger.LogInfo("Spawn state: local simulation=" + plane.LocalSim + ", gear=" + plane.gearState +
                ", pilot controlled=" + plane.pilots.Any(pilot => pilot != null && pilot.playerControlled) + ", input ticks=" + inputFrames +
                ", camera=" + CameraStateManager.cameraMode + ", time scale=" + Time.timeScale +
                ", wheels=" + WheelState(wheels) + ".");
            Logger.LogInfo("Spawn engines: " + string.Join(", ", engines.Where(engine => engine != null)
                .Select(engine => engine.name + " damage=" + engine.damageFactor.ToString("F2") + " fire=" + engine.engineFire)));
            Capture("cockpit");
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("X02S_PROBE_SPAWN_ONLY")))
            {
                yield return new WaitForEndOfFrame();
                yield return null;
                yield break;
            }
            if (wheels.Length != 3 || wheels.Any(wheel => wheel == null || !wheel.WeightOnWheel(0.02f)))
                throw new InvalidOperationException("The three wheels did not settle on the surface.");
            if (engines.Length == 0 || engines.Any(engine => engine == null || engine.engineFire || engine.damageFactor < 0.99f))
                throw new InvalidOperationException("The engines did not survive the spawn intact.");
            if (weaponsOnly)
            {
                foreach (var step in CheckWeaponsAndRailgun(plane))
                    yield return step;
                yield break;
            }
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("X02S_PROBE_RESPAWN_ONLY")))
            {
                foreach (var step in RecoverAndRespawn(plane, player, staging.Base, definition))
                    yield return step;
                yield break;
            }
            if (testCosmetics)
            {
                parkedPose = CosmeticPose(plane);
                parkedNozzle = FindNode(plane, "PortOutsideNozzleFlap1_124").localRotation;
                foreach (var step in CheckParkedCosmetics(plane))
                    yield return step;
                Logger.LogInfo("Parked cosmetics verified before taxi.");
            }
            brake = 0f;
            throttle = 0.55f;
            var start = plane.transform.GlobalPosition();
            deadline = Time.realtimeSinceStartup + 30f;
            while (plane.speed < 4f || !OnWheels(wheels))
            {
                CheckDeadline(deadline, "Taxi timed out at " + plane.speed.ToString("F1") + " m/s, weight on wheels=" +
                    OnWheels(wheels) + ", brake=" + plane.GetInputs().brake.ToString("F2") +
                    ", throttle=" + plane.GetInputs().throttle.ToString("F2") + ", input ticks=" + inputFrames + ".");
                DismissPause();
                yield return null;
            }
            Logger.LogInfo("Taxi verified at " + plane.speed.ToString("F1") + " m/s and " +
                (plane.transform.GlobalPosition() - start).magnitude.ToString("F1") + " m from the test start.");
            if (testCosmetics)
                CheckCosmeticRejection(plane, "rolling on the ground");

            // Use the stock taxi/routing and flight controllers on the same local aircraft.
            driven = null;
            var pilot = plane.pilots[0];
            AccessTools.DeclaredMethod(typeof(Pilot), "SetStartingAiState").Invoke(pilot, null);
            CameraStateManager.i.SwitchState(CameraStateManager.i.chaseState);
            foreach (var step in WaitForFlight(plane, pilot, "Takeoff", 150f,
                () => plane.radarAlt > 20f && plane.speed > 45f && !OnWheels(wheels)))
                yield return step;
            Capture("takeoff");

            plane.SetGear(false);
            foreach (var step in WaitForFlight(plane, pilot, "Gear retraction", 12f,
                () => plane.gearState == LandingGear.GearState.LockedRetracted && !OnWheels(wheels)))
                yield return step;
            LogGear(plane, false);
            Capture("gear-up");
            plane.SetGear(true);
            foreach (var step in WaitForFlight(plane, pilot, "Gear extension", 12f,
                () => plane.gearState == LandingGear.GearState.LockedExtended && !OnWheels(wheels)))
                yield return step;
            LogGear(plane, true);
            Capture("gear-down");

            if (testCosmetics)
            {
                pilot.SwitchState(pilot.playerState);
                CheckCosmeticRejection(plane, "airborne with player pilot state");
                plane.SetGear(false);
            }
            pilot.SwitchState(pilot.AILandingState);
            var wingtipNode = testCosmetics ? FindNode(plane, "PortWingtip_41") : null;
            var nozzleNode = testCosmetics ? FindNode(plane, "PortOutsideNozzleFlap1_124") : null;
            foreach (var step in WaitForFlight(plane, pilot, "Touchdown", 220f,
                () =>
                {
                    if (testCosmetics)
                    {
                        if (!nozzleMoved && Quaternion.Angle(parkedNozzle, nozzleNode.localRotation) > 3f)
                        {
                            nozzleMoved = true;
                            Logger.LogInfo("Live engine nozzle deflection verified in flight.");
                        }
                        if (!autoFoldObserved && plane.speed >= 220f &&
                            Quaternion.Angle(parkedPose[1], wingtipNode.localRotation) > 45f)
                        {
                            autoFoldObserved = true;
                            Logger.LogInfo($"High-speed auto wing fold verified at {plane.speed:F1} m/s.");
                            Capture("highspeed-folded");
                        }
                    }
                    return plane.gearDeployed && OnWheels(wheels) && plane.radarAlt < 5f;
                }))
                yield return step;
            Capture("touchdown");
            foreach (var step in WaitForFlight(plane, pilot, "All wheels on runway", 12f,
                () => wheels.All(wheel => wheel != null && wheel.WeightOnWheel(0.02f))))
                yield return step;

            // Finish with player braking on the runway before the stock AI turns for resupply.
            throttle = 0f;
            brake = 1f;
            driven = plane;
            pilot.SwitchState(pilot.playerState);
            foreach (var step in WaitForFlight(plane, pilot, "Landing rollout", 30f,
                () => plane.speed < 1f && wheels.All(wheel => wheel != null && wheel.WeightOnWheel(0.02f))))
                yield return step;
            if (wheels.Any(wheel => wheel == null) || engines.Any(engine => engine == null || engine.engineFire || engine.damageFactor < 0.99f))
                throw new InvalidOperationException("The aircraft suffered gear or engine damage during the landing.");
            Capture("landed");
            yield return new WaitForEndOfFrame();

            if (testCosmetics)
            {
                if (!nozzleMoved)
                    throw new InvalidOperationException("Engine nozzle animation did not respond to throttle in flight.");
                if (!autoFoldObserved)
                    throw new InvalidOperationException("Speed-driven high-speed wing fold did not trigger in flight.");
                foreach (var step in WaitForFlight(plane, pilot, "Stationary after landing", 10f, () => plane.rb.velocity.magnitude < 0.4f))
                    yield return step;
                var landedPose = CosmeticPose(plane);
                for (var part = 0; part < parkedPose.Length; part++)
                    RequireSamePose(parkedPose, landedPose, part, "default poses through flight and gear cycling");
                ToggleCosmetic(plane, true, true);
                ToggleCosmetic(plane, false, true);
                yield return new WaitForSeconds(2.2f);
                RequirePoseChange(parkedPose, CosmeticPose(plane), 0, "canopy open before respawn");
                RequirePoseChange(parkedPose, CosmeticPose(plane), 1, "port wingtip folded before respawn");
                RequirePoseChange(parkedPose, CosmeticPose(plane), 2, "starboard wingtip folded before respawn");
            }
            foreach (var step in RecoverAndRespawn(plane, player, staging.Base, definition))
                yield return step;
            if (testCosmetics)
            {
                var pose = CosmeticPose(observed);
                for (var part = 0; part < parkedPose.Length; part++)
                    RequireSamePose(parkedPose, pose, part, "respawn defaults");
                Logger.LogInfo("Cosmetics probe passed: parked endpoints, independence, reversal and menu rejection before taxi; flight and respawn.");
            }
        }

        private IEnumerable<object> CheckParkedCosmetics(Aircraft plane)
        {
            var gear = plane.gearState;
            GameplayUI.i.PauseGame();
            CheckCosmeticRejection(plane, "paused menu");
            FindObjectOfType<NuclearOption.UI.LeaderboardMenu>().Close();
            yield return null;
            DynamicMap.i.Maximize();
            if (!DynamicMap.mapMaximized)
                throw new InvalidOperationException("The stock map did not open for the cosmetics check.");
            CheckCosmeticRejection(plane, "the map was open");
            DynamicMap.i.Minimize();
            yield return null;

            ToggleCosmetic(plane, true, true);
            yield return new WaitForSeconds(0.9f);
            var opened = CosmeticPose(plane);
            RequirePoseChange(parkedPose, opened, 0, "canopy open");
            for (var part = 1; part < parkedPose.Length; part++)
                RequireSamePose(parkedPose, opened, part, "wing-fold part while opening canopy");
            ToggleCosmetic(plane, true, true);
            yield return new WaitForSeconds(0.9f);
            RequireSamePose(parkedPose, CosmeticPose(plane), 0, "canopy closed");

            ToggleCosmetic(plane, false, true);
            yield return new WaitForSeconds(1.0f);
            var midFold = CosmeticPose(plane);
            RequirePoseChange(parkedPose, midFold, 3, "port leading-edge top bay door open mid-fold");
            RequirePoseChange(parkedPose, midFold, 4, "port leading-edge bottom bay door open mid-fold");
            RequirePoseChange(parkedPose, midFold, 5, "starboard leading-edge top bay door open mid-fold");
            RequirePoseChange(parkedPose, midFold, 6, "starboard leading-edge bottom bay door open mid-fold");
            yield return new WaitForSeconds(1.2f);
            var folded = CosmeticPose(plane);
            RequireSamePose(parkedPose, folded, 0, "canopy while folding wingtips");
            RequirePoseChange(parkedPose, folded, 1, "port wingtip folded");
            RequirePoseChange(parkedPose, folded, 2, "starboard wingtip folded");
            RequireSamePose(parkedPose, folded, 3, "port leading-edge top bay door closed after fold");
            RequireSamePose(parkedPose, folded, 4, "port leading-edge bottom bay door closed after fold");
            RequireSamePose(parkedPose, folded, 5, "starboard leading-edge top bay door closed after fold");
            RequireSamePose(parkedPose, folded, 6, "starboard leading-edge bottom bay door closed after fold");
            RequirePoseChange(parkedPose, folded, 7, "port canard tip folded");
            RequirePoseChange(parkedPose, folded, 8, "starboard canard tip folded");
            RequirePoseChange(parkedPose, folded, 9, "port V-tail elevon folded");
            RequirePoseChange(parkedPose, folded, 10, "starboard V-tail elevon folded");
            RequirePoseChange(parkedPose, folded, 11, "port pressure relief door moved");
            RequirePoseChange(parkedPose, folded, 12, "starboard pressure relief door moved");
            ToggleCosmetic(plane, false, true);
            yield return new WaitForSeconds(2.2f);
            var respread = CosmeticPose(plane);
            for (var part = 1; part < parkedPose.Length; part++)
                RequireSamePose(parkedPose, respread, part, "wing-fold part returned to spread");

            foreach (var isCanopy in new[] { true, false })
            {
                ToggleCosmetic(plane, isCanopy, true);
                yield return new WaitForSeconds(isCanopy ? 0.3f : 1.2f);
                var part = isCanopy ? 0 : 1;
                var intermediate = CosmeticPose(plane);
                RequirePoseChange(parkedPose, intermediate, part, "transition left default before reversal");
                RequirePoseChange(isCanopy ? opened : folded, intermediate, part, "transition reversed before alternate endpoint");
                ToggleCosmetic(plane, isCanopy, true);
                RequireSamePose(intermediate, CosmeticPose(plane), part, "reversal preserved current pose");
                yield return new WaitForSeconds(isCanopy ? 0.9f : 2.2f);
                RequireSamePose(parkedPose, CosmeticPose(plane), part, "reversal returned to default");
            }
            if (gear != plane.gearState || wheels.Any(wheel => wheel == null || !wheel.WeightOnWheel(0.02f)))
                throw new InvalidOperationException("The aircraft did not retain its three locked gear contacts during the parked checks.");
            Logger.LogInfo("Verified independent parked endpoints and mid-transition reversals for canopy and wingtips.");
        }

        private void CheckCosmeticRejection(Aircraft plane, string context)
        {
            ToggleCosmetic(plane, true, false);
            ToggleCosmetic(plane, false, false);
            Logger.LogInfo("Both cosmetics commands rejected while " + context + ".");
        }

        private static void ToggleCosmetic(Aircraft plane, bool isCanopy, bool expected)
        {
            var motion = plane.GetComponent("WyvernMotion");
            if (motion == null)
                throw new InvalidOperationException("No Wyvern motion component on the local aircraft.");
            var method = AccessTools.DeclaredMethod(motion.GetType(), "TryToggleCosmetic");
            if ((bool)method.Invoke(motion, new object[] { isCanopy }) != expected)
                throw new InvalidOperationException($"Unexpected command result: canopy={isCanopy}, expected acceptance={expected}, " +
                    $"speed={plane.rb.velocity.magnitude:F2}, flight controls={GameManager.flightControlsEnabled}, " +
                    $"paused={GameplayUI.GameIsPaused}, focus={Application.isFocused}, cursor flags={CursorManager.GetFlags()}, " +
                    $"time scale={Time.timeScale}, state={GameManager.gameState}, local={GameManager.IsLocalAircraft(plane)}, " +
                    $"pilot={plane.pilots[0].GetCurrentState()}, ejected={plane.pilots[0].ejected}, " +
                    $"gear={plane.gearState}, wheels={WheelState(wheels)}.");
        }

        private static readonly string[] CosmeticParts =
        {
            "Canopy_18",
            "PortWingtip_41",
            "StarWingtip_74",
            "PortLeadingEdgeTop_36",
            "PortLeadingEdgeBtm_37",
            "StarLeadingEdgeTop_64",
            "StarLeadingEdgeBtm_65",
            "PortCanardTip_54",
            "StarCanardTip_57",
            "PortElevon_52",
            "StarElevon_49",
            "PortPressureReliefDoor_77",
            "StarPressureReliefDoor_79",
        };

        private static Transform FindNode(Aircraft plane, string name) =>
            plane.GetComponentsInChildren<Transform>(true).Single(node => node.name == name);

        private static Quaternion[] CosmeticPose(Aircraft plane)
        {
            var nodes = plane.GetComponentsInChildren<Transform>(true);
            return CosmeticParts.Select(name => nodes.Single(node => node.name == name).localRotation).ToArray();
        }

        private static float CosmeticDelta(Quaternion[] before, Quaternion[] after, int part)
        {
            if (CosmeticParts[part] == "PortElevon_52" || CosmeticParts[part] == "StarElevon_49")
                return Vector3.Angle(before[part] * Vector3.right, after[part] * Vector3.right);
            return Quaternion.Angle(before[part], after[part]);
        }

        private static void RequireSamePose(Quaternion[] before, Quaternion[] after, int part, string check)
        {
            var angle = CosmeticDelta(before, after, part);
            if (angle > 0.2f)
                throw new InvalidOperationException($"Pose unexpectedly changed ({CosmeticParts[part]} moved {angle:F2} deg): {check}");
        }

        private static void RequirePoseChange(Quaternion[] before, Quaternion[] after, int part, string check)
        {
            var angle = CosmeticDelta(before, after, part);
            if (angle < 2f)
                throw new InvalidOperationException($"Pose did not move far enough ({CosmeticParts[part]} moved {angle:F2} deg): {check}");
        }

        private IEnumerable<object> RecoverAndRespawn(Aircraft plane, Player player, Airbase airbase, AircraftDefinition definition)
        {
            var landed = plane.persistentID;
            if (!plane.IsLanded() || plane.speed >= 2f)
                throw new InvalidOperationException("The aircraft must be stationary at a friendly airbase before leaving it.");
            driven = null;
            // The stock exit command dismounts the pilot and releases the camera and HUD before recovery.
            plane.StartEjectionSequence();
            var deadline = Time.realtimeSinceStartup + 20f;
            while (plane != null || player.Aircraft != null)
            {
                CheckDeadline(deadline, "The landed aircraft did not return to stock inventory.");
                DismissPause();
                yield return null;
            }
            foreach (var step in Spawn(player, airbase, definition))
                yield return step;
            yield return new WaitForSecondsRealtime(2f);
            if (observed.persistentID.Equals(landed) || wheels.Length != 3 || wheels.Any(wheel => wheel == null || !wheel.WeightOnWheel(0.02f)))
                throw new InvalidOperationException("Respawn did not yield a distinct aircraft resting on all three wheels.");
            var pilot = observed.pilots[0];
            if (pilot == null || pilot.dead || pilot.currentState != pilot.playerState || CameraStateManager.cameraMode != CameraMode.cockpit ||
                engines.Length == 0 || engines.Any(engine => engine == null || engine.engineFire || engine.damageFactor < 0.99f))
                throw new InvalidOperationException("The respawned aircraft did not initialize the local cockpit and engines.");
            Logger.LogInfo($"Respawn verified: {landed} -> {observed.persistentID}, wheels={WheelState(wheels)}.");
            Capture("respawn");
            yield return new WaitForEndOfFrame();
            yield return null;
        }

        private static string WeaponMountKey(AircraftDefinition definition, string setName, string jsonKey)
        {
            var manager = definition.unitPrefab.GetComponentInChildren<WeaponManager>(true);
            var set = manager.hardpointSets.Single(item => item.name == setName);
            var mount = set.weaponOptions.Single(option => option != null && option.jsonKey == jsonKey);
            return mount.jsonKey;
        }

        private static Loadout BuildWeaponsLoadout(AircraftDefinition definition)
        {
            var manager = definition.unitPrefab.GetComponentInChildren<WeaponManager>(true);
            var loadout = new Loadout();
            foreach (var set in manager.hardpointSets)
            {
                WeaponMount chosen = null;
                if (set.name == "Internal Cannon")
                    chosen = set.weaponOptions.FirstOrDefault(option => option != null);
                else if (set.name == "Forward Weapon Bay")
                    chosen = set.weaponOptions.Single(option => option != null && option.jsonKey == Bindings.RailgunMountKey);
                loadout.weapons.Add(chosen);
            }
            return loadout;
        }

        private IEnumerable<object> CheckWeaponsAndRailgun(Aircraft plane)
        {
            var manager = plane.weaponManager;
            var stations = plane.weaponStations;
            var emlIndex = stations.FindIndex(station => station.WeaponInfo != null &&
                station.WeaponInfo.shortName == Bindings.RailgunShortName);
            var gunIndex = stations.FindIndex(station => station.WeaponInfo != null &&
                station.WeaponInfo.gun && station.WeaponInfo.shortName != Bindings.RailgunShortName);
            if (emlIndex < 0 || gunIndex < 0)
                throw new InvalidOperationException($"Missing expected weapon stations: EML={emlIndex}, Gun={gunIndex}.");
            if (stations[emlIndex].Ammo != 20)
                throw new InvalidOperationException($"Unexpected EML ammo count: {stations[emlIndex].Ammo}.");

            var podDoor = FindNode(plane, "RailgunPodDoor1_1");
            var barrel = FindNode(plane, "RailgunBarrel1_5");
            var gunHatch = FindNode(plane, "GunHatch_85");
            var stowedDoor = podDoor.localRotation;
            var stowedBarrel = barrel.localPosition;

            manager.SetActiveStation((byte)emlIndex);
            yield return new WaitForSeconds(1.7f);
            var doorAngle = Quaternion.Angle(stowedDoor, podDoor.localRotation);
            var barrelShift = Vector3.Distance(stowedBarrel, barrel.localPosition);
            var closedHatch = gunHatch.localRotation;
            if (doorAngle < 70f || barrelShift < 0.01f)
                throw new InvalidOperationException($"EML railgun did not deploy on selection (door={doorAngle:F1} deg, barrel={barrelShift:F4}).");

            manager.SetActiveStation((byte)gunIndex);
            yield return new WaitForSeconds(1.7f);
            var hatchAngle = Quaternion.Angle(closedHatch, gunHatch.localRotation);
            var restowedDoor = Quaternion.Angle(stowedDoor, podDoor.localRotation);
            if (hatchAngle < 60f || restowedDoor > 2f)
                throw new InvalidOperationException($"Gun hatch / railgun stow check failed (hatch={hatchAngle:F1} deg, door={restowedDoor:F1} deg).");

            Logger.LogInfo($"Weapons verified: EML equipped (ammo={stations[emlIndex].Ammo}), deployed (door={doorAngle:F1} deg), gun hatch opened ({hatchAngle:F1} deg), railgun stowed.");

            var parts = plane.partLookup.Where(p => p != null).ToArray();
            var wing1 = parts.Single(p => p.name == "wing1_L");
            var cockpit = parts.Single(p => p.name == "cockpit");
            var wing1Tol = Traverse.Create(wing1).Field<ArmorProperties>("armorProperties").Value.pierceTolerance;
            var cockpitTol = Traverse.Create(cockpit).Field<ArmorProperties>("armorProperties").Value.pierceTolerance;
            if (wing1Tol <= 0f || cockpitTol <= 0f || wing1Tol >= cockpitTol)
                throw new InvalidOperationException($"Unexpected armor tuning: wing1_L pierceTol={wing1Tol:F1}, cockpit pierceTol={cockpitTol:F1}.");

            var spreadBounds = LocalColliderEnvelope(plane, parts);
            if (spreadBounds.size.x < 17.5f || spreadBounds.size.z < 21.5f)
                throw new InvalidOperationException($"Spread airframe hitbox envelope too small: {spreadBounds.size:F2}.");

            var wingtipCols = parts.Where(p => p.name == "wingtip_L" || p.name == "wingtip_R")
                .Select(p => p.GetComponent<Collider>()).Where(c => c != null).ToArray();
            if (wingtipCols.Length != 2 || wingtipCols.Any(c => !c.enabled))
                throw new InvalidOperationException("Outer wingtip hitboxes were not enabled while wings were spread.");

            ToggleCosmetic(plane, false, true);
            yield return new WaitForSeconds(2.5f);
            if (wingtipCols.Any(c => c.enabled))
                throw new InvalidOperationException("Outer wingtip hitboxes remained enabled while wings were folded.");
            var foldedBounds = LocalColliderEnvelope(plane, parts);
            if (foldedBounds.size.x >= 14.0f)
                throw new InvalidOperationException($"Folded airframe hitbox span did not shrink: {foldedBounds.size.x:F2}m.");

            ToggleCosmetic(plane, false, true);
            yield return new WaitForSeconds(2.5f);
            if (wingtipCols.Any(c => !c.enabled))
                throw new InvalidOperationException("Outer wingtip hitboxes did not re-enable after wings spread.");

            Logger.LogInfo($"Hitboxes verified: spread={spreadBounds.size.x:F2}m x {spreadBounds.size.z:F2}m, folded span={foldedBounds.size.x:F2}m, armor pierceTol wing1_L={wing1Tol:F1}/cockpit={cockpitTol:F1}.");
        }

        private static Bounds LocalColliderEnvelope(Aircraft plane, UnitPart[] parts)
        {
            var inv = plane.transform.worldToLocalMatrix;
            var initialized = false;
            var result = default(Bounds);
            foreach (var part in parts)
            {
                var col = part.GetComponent<MeshCollider>();
                if (col == null || !col.enabled || col.sharedMesh == null)
                    continue;
                var meshBounds = col.sharedMesh.bounds;
                var toPlane = inv * col.transform.localToWorldMatrix;
                for (var corner = 0; corner < 8; corner++)
                {
                    var localCorner = meshBounds.center + Vector3.Scale(meshBounds.extents, new Vector3(
                        (corner & 1) == 0 ? -1f : 1f,
                        (corner & 2) == 0 ? -1f : 1f,
                        (corner & 4) == 0 ? -1f : 1f));
                    var point = toPlane.MultiplyPoint3x4(localCorner);
                    if (!initialized)
                    {
                        result = new Bounds(point, Vector3.zero);
                        initialized = true;
                    }
                    else
                        result.Encapsulate(point);
                }
            }
            return result;
        }

        private static IEnumerable<object> Spawn(Player player, Airbase airbase, AircraftDefinition definition, Loadout loadout = null)
        {
            if (!player.OwnsAirframe(definition, true))
                player.CmdRequestReserveAirframe(definition);
            if (!player.OwnsAirframe(definition, true) && player.CanAffordAirframe(definition))
                player.CmdPurchaseAirframe(definition);
            if (!player.OwnsAirframe(definition, true))
                throw new InvalidOperationException($"The stock reserve and purchase actions did not provide {definition.jsonKey}.");
            observed = null;
            var request = Spawner.i.RequestSpawnAtAirbase(airbase, definition, new LiveryKey(0), loadout ?? new Loadout(), 0.55f);
            var deadline = Time.realtimeSinceStartup + 50f;
            while (request.Status == UniTaskStatus.Pending)
            {
                CheckDeadline(deadline, "Stock airbase spawn request timed out.");
                yield return null;
            }
            if (!request.GetAwaiter().GetResult())
                throw new InvalidOperationException($"The stock airbase declined the {definition.jsonKey} spawn request.");
            while (observed == null || !GameManager.GetLocalAircraft(out var local) || local != observed || observed.rb == null)
            {
                CheckDeadline(deadline, $"The stock spawn did not assign {definition.jsonKey} to the local player.");
                yield return null;
            }
        }

        private IEnumerable<object> WaitForFlight(Aircraft plane, Pilot pilot, string phase, float seconds, Func<bool> passed)
        {
            var deadline = Time.realtimeSinceStartup + seconds;
            var next = 0f;
            while (!passed())
            {
                if (plane == null || pilot == null || pilot.dead || wheels.Any(wheel => wheel == null))
                    throw new InvalidOperationException($"{phase} interrupted by loss of the aircraft, pilot, or gear.");
                CheckDeadline(deadline, $"{phase} timed out in state {pilot.GetCurrentState()}.");
                if (Time.realtimeSinceStartup >= next)
                {
                    Logger.LogInfo(FlightState(phase, plane, pilot));
                    next = Time.realtimeSinceStartup + 5f;
                }
                DismissPause();
                yield return null;
            }
            Logger.LogInfo(FlightState(phase + " verified", plane, pilot));
        }

        private static string FlightState(string phase, Aircraft plane, Pilot pilot) =>
            $"{phase}: {pilot.GetCurrentState()}, position={plane.transform.GlobalPosition()}, " +
            $"speed={plane.speed:F1} m/s, radar alt={plane.radarAlt:F1} m, wheels={WheelState(wheels)}.";

        private static void ApplyInputs(Aircraft __instance)
        {
            if (__instance != driven)
                return;
            inputFrames++;
            var input = __instance.GetInputs();
            input.throttle = throttle;
            input.pitch = 0f;
            input.roll = 0f;
            input.yaw = 0f;
            input.brake = brake;
        }

        private static bool OnWheels(LandingGear[] wheels) => wheels.Any(gear => gear != null && gear.WeightOnWheel(0.02f));

        private static void SelectDiagnosticHangar(string baseName, string hangarName)
        {
            // Let a stock control and the Wyvern use the same stock spawn marker without changing the bundle.
            var airbase = FindObjectsOfType<Airbase>().Single(candidate => candidate.name == baseName);
            var target = airbase.hangars.First(hangar => hangar != null && hangar.name == hangarName);
            if (!Encyclopedia.i.TryGetPrefab(aircraftId, out var prefab))
                throw new InvalidOperationException($"Cannot resolve {aircraftId} for the hangar control.");
            var definition = prefab.GetComponent<Aircraft>().definition;
            var field = AccessTools.Field(typeof(Hangar), "availableAircraft");
            foreach (var hangar in airbase.hangars.Where(item => item != null))
            {
                var choices = (AircraftDefinition[])field.GetValue(hangar);
                var adjusted = choices.Where(choice => choice != definition);
                field.SetValue(hangar, (hangar == target ? adjusted.Append(definition) : adjusted).ToArray());
            }
            write($"Diagnostic hangar override for {aircraftId}: {baseName}/{hangarName}, marker={target.GetSpawnTransform().GlobalPosition()}.");
        }

        private static string WheelState(LandingGear[] wheels) => string.Join(", ", wheels.Select(wheel =>
            wheel == null ? "lost" : wheel.name + "=" + (wheel.WeightOnWheel(0.02f)
                ? ((Collider)AccessTools.Field(typeof(LandingGear), "contactCollider").GetValue(wheel))?.name ?? "contact"
                : "clear")));

        private static void TraceAwake(Aircraft __instance)
        {
            if (observed != null || __instance.definition == null || __instance.definition.jsonKey != aircraftId)
                return;
            // Stock initialization moves rigidbody parts out of the aircraft root hierarchy.
            initialized = __instance;
            wheels = __instance.GetComponentsInChildren<LandingGear>(true);
            engines = __instance.GetComponentsInChildren<Turbojet>(true);
            spawnColliders = __instance.GetComponentsInChildren<Collider>(true);
        }

        private static void TraceSpawn(Player player, Hangar spawningHangar, Aircraft __result)
        {
            if (player == null || spawningHangar == null || __result == null || __result.definition.jsonKey != aircraftId)
                return;
            observed = __result;
            contactsRemaining = 32;
            var marker = spawningHangar.GetSpawnTransform();
            write($"Actual stock spawn {observed.definition.jsonKey}: airbase={spawningHangar.parentAirbase.name}, hangar={spawningHangar.name}, " +
                $"hangar position={spawningHangar.transform.GlobalPosition()}, marker={marker.GlobalPosition()}, " +
                $"aircraft={observed.transform.GlobalPosition()}, rotation={observed.transform.eulerAngles:F2}, " +
                $"offset={observed.definition.spawnOffset:F2}, rest rotation={observed.definition.restRotation:F2}, time={Time.time:F3}.");
            if (initialized != observed)
                throw new InvalidOperationException("The spawn was not captured during aircraft initialization.");
            foreach (var wheel in wheels)
            {
                var fields = Traverse.Create(wheel);
                var cast = fields.Field<Transform>("castPoint").Value;
                write($"Spawn gear {wheel.name}: cast={marker.InverseTransformPoint(cast.position):F2}, " +
                    $"radius={fields.Field<float>("wheelRadius").Value:F3}, " +
                    $"travel={fields.Field<float>("suspensionTravel").Value:F3}, " +
                    $"max compression={fields.Field<float>("maxCompression").Value:F3}, " +
                    $"spring={fields.Field<float>("springRate").Value:F0}, damper={fields.Field<float>("dampingRate").Value:F0}, " +
                    $"contact area={fields.Field<float>("contactArea").Value:F3}.");
            }
            Physics.SyncTransforms();
            var aircraftColliders = spawnColliders.Where(collider => collider != null && collider.enabled &&
                collider.gameObject.activeInHierarchy && !collider.isTrigger).ToArray();
            foreach (var collider in aircraftColliders)
            {
                foreach (var other in Physics.OverlapBox(collider.bounds.center, collider.bounds.extents,
                    Quaternion.identity, ~0, QueryTriggerInteraction.Ignore))
                {
                    if (collider == other || (collider.attachedRigidbody == other.attachedRigidbody) ||
                        Physics.GetIgnoreLayerCollision(collider.gameObject.layer, other.gameObject.layer) ||
                        Physics.GetIgnoreCollision(collider, other) ||
                        (aircraftColliders.Contains(other) && collider.GetInstanceID() > other.GetInstanceID()))
                        continue;
                    if (Physics.ComputePenetration(collider, collider.transform.position, collider.transform.rotation,
                        other, other.transform.position, other.transform.rotation, out _, out var depth) && depth > 0.01f)
                        write($"Spawn overlap {collider.name} / {ColliderPath(other)}, depth={depth:F3} m, " +
                            $"same aircraft={aircraftColliders.Contains(other)}.");
                }
            }
        }

        private static void TraceContact(AeroPart __instance, Collision __0)
        {
            if (contactsRemaining <= 0 || !BelongsToSpawn(__instance) || __0.contactCount == 0)
                return;
            contactsRemaining--;
            var contact = __0.GetContact(0);
            write($"Contact at {Time.time:F3}: {contact.thisCollider.name} / {ColliderPath(contact.otherCollider)}, " +
                $"point={contact.point:F2}, impulse={__0.impulse.magnitude:F0} N*s, relative speed={__0.relativeVelocity.magnitude:F1} m/s.");
        }

        private static void TracePartDamage(UnitPart __instance, float pierceDamage, float blastDamage, float fireDamage, float impactDamage)
        {
            if (BelongsToSpawn(__instance) && (pierceDamage > 0f || blastDamage > 0f || fireDamage > 0f || impactDamage > 0f))
                write($"Part damage at {Time.time:F3}: {__instance.name}, pierce={pierceDamage:F2}, " +
                    $"blast={blastDamage:F2}, fire={fireDamage:F2}, impact={impactDamage:F2}.");
        }

        private static void TracePilotDamage(Pilot __instance, float impactDamage)
        {
            if (BelongsToSpawn(__instance) && impactDamage > 0f)
                write($"Pilot damage at {Time.time:F3}: {__instance.name}, impact={impactDamage:F2}.");
        }

        private static void TraceWheelBreak(LandingGear __instance)
        {
            if (BelongsToSpawn(__instance))
            {
                var fields = Traverse.Create(__instance);
                var hinge = fields.Field<Transform>("gearHinge").Value;
                write($"Wheel broke at {Time.time:F3}: {__instance.name}, compression=" +
                    $"{fields.Field<float>("compressionDistance").Value:F3}, " +
                    $"hinge pitch={hinge.localEulerAngles.x:F3}, " +
                    $"ground depth={fields.Field<float>("groundDepth").Value:F3}, " +
                    $"speed={observed.speed:F1} m/s, position={__instance.transform.GlobalPosition()}, " +
                    $"surface={fields.Field<Collider>("contactCollider").Value?.name}.");
            }
        }

        private static bool BelongsToSpawn(Component part)
        {
            if (observed == null)
                return false;
            if (part is UnitPart unitPart)
                return ReferenceEquals(AccessTools.Field(typeof(UnitPart), "parentUnit").GetValue(unitPart), observed);
            if (part is LandingGear wheel)
                return wheels.Contains(wheel);
            return observed.pilots.Contains(part as Pilot);
        }

        private static string ColliderPath(Collider collider) => collider == null ? "missing" :
            (collider.transform.parent == null ? "" : collider.transform.parent.name + "/") + collider.name;

        private static void DismissPause()
        {
            if (Time.timeScale > 0f || GameplayUI.i == null)
                return;
            if (GameplayUI.GameIsPaused)
                GameplayUI.i.ResumeGame();
            if (GameplayUI.i.DialogueBox != null)
                GameplayUI.i.DialogueBox.Hide();
        }

        private void LogGear(Aircraft plane, bool extended)
        {
            if (plane.gearDeployed != extended)
                throw new InvalidOperationException("The in-air gear command failed to set its requested state.");
            Logger.LogInfo("In-air gear command and state verified: deployed=" + extended + ", state=" + plane.gearState + ".");
        }

        private static void Capture(string view)
        {
            var prefix = Environment.GetEnvironmentVariable("X02S_FIRST_FLIGHT_EVIDENCE");
            if (!string.IsNullOrEmpty(prefix))
                ScreenCapture.CaptureScreenshot(Path.GetFullPath(prefix + "-" + view + ".png"));
        }

        private static void CheckDeadline(float deadline, string failure)
        {
            if (Time.realtimeSinceStartup >= deadline)
                throw new TimeoutException(failure);
        }
    }

}
