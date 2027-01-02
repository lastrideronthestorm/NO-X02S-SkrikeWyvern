using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using BepInEx;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;
using TMPro;

namespace Wyvern
{
    internal sealed class ArcSweepWitness : MonoBehaviour, IDamageable
    {
        internal Unit unit;
        internal float damage;
        public void TakeDamage(float a, float b, float c, float d, float e, PersistentID id) => damage += a;
        public void ApplyDamage(float a, float b, float c, float d) {}
        public void TakeShockwave(Vector3 v, float a, float b) {}
        public void Break(Vector3 a, Vector3 b) {}
        public ArmorProperties GetArmorProperties() => default;
        public Unit GetUnit() => unit;
        public float GetMass() => 1f;
        public Transform GetTransform() => transform;
    }

    [BepInPlugin(PluginId, "X-02S single-player test", "0.1.0")]
    public sealed class WyvernSinglePlayerProbe : BaseUnityPlugin
    {
        private const string PluginId = "local.x02s.wyvern.test";
        private static Aircraft driven;
        private static float throttle;
        private static float brake;
        private static float pitch;
        private static float roll;
        private static float yaw;
        private static int inputFrames;
        private static string aircraftId;
        private static string spawnedHangarName;
        private static Action<string> write;
        private static Aircraft observed;
        private static Aircraft initialized;
        private static LandingGear[] wheels;
        private static Turbojet[] engines;
        private static Collider[] spawnColliders;
        private static Rigidbody[] spawnBodies;
        private static int contactsRemaining;
        private static Vector2 cockpitLook;
        private static Vector3? cockpitTargetWorld;
        private static float cockpitFov;
        private static Vector3 chaseCapture;
        private static Vector3 chaseTarget;
        private Harmony harmony;
        private bool testCosmetics;
        private Quaternion[] parkedPose;
        private Quaternion parkedNozzle;
        private bool nozzleMoved;
        private bool autoFoldObserved;
        private Transform boardTransform;
        private Vector3 boardRefPos;
        private Quaternion boardRefRot = Quaternion.identity;
        private Vector3 cockpitRefPos;
        private bool hasBoardRef;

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
            Patch(typeof(CameraCockpitState), "UpdateState", nameof(AimCockpitCapture), true);
            Patch(typeof(CameraChaseState), "UpdateState", nameof(AimChaseCapture), true);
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
            var matchedRoll = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("X02S_PROBE_ROLL"));
            if (matchedRoll)
            {
                // Fix the environment for both aircraft, including time progression and wind randomness.
                mission.environment.timeOfDay = 12f;
                mission.environment.timeFactor = 0f;
                mission.environment.weatherIntensity = 0f;
                mission.environment.windSpeed = 0f;
                mission.environment.windTurbulence = 0f;
                mission.environment.windHeading = 0f;
                mission.environment.windRandom = 0f;
                Logger.LogInfo("Roll environment: noon, fixed time, clear weather, zero wind and turbulence.");
            }
            var timeOfDay = Environment.GetEnvironmentVariable("X02S_PROBE_TIME_OF_DAY");
            if (!string.IsNullOrEmpty(timeOfDay))
            {
                if (matchedRoll)
                    throw new InvalidOperationException("Roll probe fixes time of day; unset X02S_PROBE_TIME_OF_DAY.");
                if (!float.TryParse(timeOfDay, NumberStyles.Float, CultureInfo.InvariantCulture, out var hour) ||
                    !(hour >= 0f && hour < 24f))
                    throw new InvalidOperationException("Set X02S_PROBE_TIME_OF_DAY to an hour from 0 to 24.");
                mission.environment.timeOfDay = hour;
            }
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
            if (string.IsNullOrEmpty(baseName) && (aircraftId == Bindings.AircraftId || matchedRoll))
                baseName = "airstrip_city2";
            var hangarName = Environment.GetEnvironmentVariable("X02S_PROBE_HANGAR");
            var carrierTest = Environment.GetEnvironmentVariable("X02S_PROBE_CARRIER") == "1";
            if (carrierTest)
            {
                foreach (var port in FindObjectsOfType<Airbase>().Where(b => b.hangars != null))
                {
                    var ship = port.GetComponentInParent<Unit>();
                    if (ship == null && !port.name.Contains("Carrier")) continue;
                    foreach (var bay in port.hangars.Where(h => h != null))
                    {
                        var types = (AircraftDefinition[])AccessTools.Field(typeof(Hangar), "availableAircraft").GetValue(bay);
                        Logger.LogInfo($"Deck: {port.name} {ship?.definition?.unitName} {ship?.unitName} {bay.name}: " +
                            string.Join(",", (types ?? Array.Empty<AircraftDefinition>()).Where(d => d != null).Select(d => d.jsonKey)));
                    }
                }
            }
            if (!string.IsNullOrEmpty(hangarName))
                SelectDiagnosticHangar(baseName, hangarName);
            var availField = AccessTools.Field(typeof(Hangar), "availableAircraft");
            bool HangarOffers(Hangar h) => h != null && ((AircraftDefinition[])availField.GetValue(h))
                .Any(d => d != null && d.jsonKey == aircraftId);
            var candidates = FindObjectsOfType<Airbase>().Where(airbase => airbase.CurrentHQ != null &&
                    (string.IsNullOrEmpty(baseName) || airbase.name == baseName || airbase.name.Contains(baseName) ||
                     (baseName == "hangar_med" && airbase.hangars != null &&
                      airbase.hangars.Any(h => h.name == "hangar_med" && HangarOffers(h)))))
                .Select(airbase => new
                {
                    Base = airbase,
                    Choices = airbase.GetAvailableAircraft().ToArray(),
                    FirstMatchingHangar = (airbase.hangars ?? Enumerable.Empty<Hangar>()).FirstOrDefault(HangarOffers)?.name ?? "",
                    OfferingCount = (airbase.hangars ?? Enumerable.Empty<Hangar>()).Count(HangarOffers)
                })
                .Where(candidate => candidate.Choices.Any(plane => plane.jsonKey == aircraftId))
                .OrderByDescending(candidate => candidate.Base.CurrentHQ == player.HQ)
                .ThenByDescending(candidate => baseName == "hangar_med" && candidate.FirstMatchingHangar == "hangar_med")
                .ThenBy(candidate => baseName == "hangar_med" ? candidate.OfferingCount : 0)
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

                var preview = (Aircraft)AccessTools.Field(typeof(AircraftSelectionMenu), "previewAircraft").GetValue(menu)
                    ?? throw new InvalidOperationException("AircraftSelectionMenu did not spawn a preview aircraft.");
                if (preview.pilots == null || preview.pilots.Length != 2)
                    throw new InvalidOperationException($"Expected 2 pilots on menu preview, found {preview.pilots?.Length ?? 0}.");
                for (var pIdx = 0; pIdx < preview.pilots.Length; pIdx++)
                {
                    var p = preview.pilots[pIdx];
                    var smr = (SkinnedMeshRenderer)AccessTools.Field(typeof(Pilot), "skinnedMeshRenderer").GetValue(p);
                    if (smr == null || smr.sharedMesh == null || smr.enabled)
                        throw new InvalidOperationException($"Preview pilot[{pIdx}] invalid state: smr={smr}, mesh={smr?.sharedMesh}, enabled={smr?.enabled}.");
                }
                var previewMotion = preview.GetComponent("WyvernMotion")
                    ?? throw new InvalidOperationException("Menu preview missing WyvernMotion.");
                var previewCanopyTrack = AccessTools.Field(previewMotion.GetType(), "canopy").GetValue(previewMotion);
                var previewCanopyPos = (float)AccessTools.Field(previewCanopyTrack.GetType(), "position").GetValue(previewCanopyTrack);
                if (previewCanopyPos < 0.95f || !FindNode(preview, "Canopy_18").gameObject.activeInHierarchy)
                    throw new InvalidOperationException($"Menu preview canopy did not open cleanly (pos={previewCanopyPos:F2}).");
                var loadoutSelector = AccessTools.Field(typeof(AircraftSelectionMenu), "loadoutSelector").GetValue(menu)
                    ?? throw new InvalidOperationException("AircraftSelectionMenu is missing loadoutSelector.");
                var selectors = (IList)AccessTools.Field(loadoutSelector.GetType(), "weaponSelectors").GetValue(loadoutSelector);
                var updateWeapons = AccessTools.DeclaredMethod(loadoutSelector.GetType(), "UpdateWeapons");

                void ApplyMenuSlots(params (string SetName, WeaponMount Mount)[] changes)
                {
                    foreach (var (setName, mount) in changes)
                    {
                        object selector = null;
                        foreach (var item in selectors)
                        {
                            var set = (HardpointSet)AccessTools.Field(item.GetType(), "hardpointSet").GetValue(item);
                            if (set.name == setName)
                            {
                                selector = item;
                                break;
                            }
                        }
                        if (selector == null)
                            throw new InvalidOperationException($"Missing WeaponSelector for {setName}.");
                        AccessTools.DeclaredMethod(selector.GetType(), "SetValue").Invoke(selector, new object[] { mount });
                    }
                    updateWeapons.Invoke(loadoutSelector, new object[] { true });
                }

                object FindSelector(string setName)
                {
                    foreach (var item in selectors)
                    {
                        var set = (HardpointSet)AccessTools.Field(item.GetType(), "hardpointSet").GetValue(item);
                        if (set.name == setName)
                            return item;
                    }
                    throw new InvalidOperationException($"Missing WeaponSelector for {setName}.");
                }

                var sideSel = FindSelector(Bindings.LeftSideBaySet);
                var sidePartner = AccessTools.Field(sideSel.GetType(), "symmetryWeaponSelector").GetValue(sideSel);
                var sideSymBtn = AccessTools.Field(sideSel.GetType(), "symmetryButton").GetValue(sideSel) as UnityEngine.UI.Button;
                if (sidePartner == null || sideSymBtn == null || !sideSymBtn.gameObject.activeSelf)
                    throw new InvalidOperationException($"Expected active L | R symmetry button on {Bindings.LeftSideBaySet} (partner={sidePartner != null}, btn={sideSymBtn?.gameObject.activeSelf}).");
                foreach (var pairedSet in new[] { "Inner Wing Pylons", "Outer Wing Pylons" })
                {
                    var sel = FindSelector(pairedSet);
                    var partner = AccessTools.Field(sel.GetType(), "symmetryWeaponSelector").GetValue(sel);
                    var symBtn = AccessTools.Field(sel.GetType(), "symmetryButton").GetValue(sel) as UnityEngine.UI.Button;
                    if (partner != null || (symBtn != null && symBtn.gameObject.activeSelf))
                        throw new InvalidOperationException($"Expected NO L | R symmetry button on {pairedSet} (partner={partner != null}, btn={symBtn?.gameObject.activeSelf}).");
                }
                Logger.LogInfo("Symmetry L | R button verified active ONLY on Side Weapon Bays (paired Inner/Outer Wing Pylons have no L | R split).");

                var outerSet = preview.weaponManager.hardpointSets.Single(s => s.name == "Outer Wing Pylons");
                var tankOption = outerSet.weaponOptions.FirstOrDefault(m => m != null && IsTank(m));
                if (tankOption != null)
                {
                    ApplyMenuSlots((outerSet.name, tankOption));
                    yield return new WaitForSecondsRealtime(.5f);
                    if (outerSet.hardpoints.Any(h => h.GetSpawnedPrefab() == null)) throw new Exception("Tank preview missing.");
                    Logger.LogInfo("Tank preview mounted.");
                    // Clear every slot first so all animated doors settle closed before sampling baselines.
                    ApplyMenuSlots(preview.weaponManager.hardpointSets.Select(set => (set.name, (WeaponMount)null)).ToArray());
                    yield return new WaitForSecondsRealtime(1.8f);

                    if (preview.GetFuelTanks().Any(t => t == null || IsExternal(t))) throw new Exception("Stale preview cell.");
                    Logger.LogInfo("Tank preview cleared.");
                }
                else
                {
                    if (outerSet.weaponOptions.Any(m => m != null && m.jsonKey.StartsWith("X02S_DropTank", StringComparison.Ordinal)))
                        throw new Exception("Built-in X-02S drop tank should not be registered.");
                    Logger.LogInfo("Standalone outer pylons verified: no built-in drop tank registered.");
                    // Clear every slot first so all animated doors settle closed before sampling baselines.
                    ApplyMenuSlots(preview.weaponManager.hardpointSets.Select(set => (set.name, (WeaponMount)null)).ToArray());
                    yield return new WaitForSecondsRealtime(1.8f);
                }
                foreach (var staticMissile in new[] { "AAM3_258", "AAM4_261", "AAM5_278" })
                {
                    var staticNode = preview.GetComponentsInChildren<Transform>(true).FirstOrDefault(n => n.name == staticMissile);
                    if (staticNode == null || staticNode.gameObject.activeInHierarchy)
                        throw new InvalidOperationException($"Static showcase missile {staticMissile} appeared in all-empty preview.");
                }
                foreach (var pylonName in new[] { "PortOptionalPylon1_265", "PortOptionalPylon2_264", "StarOptionalPylon1_266", "StarOptionalPylon2_267" })
                {
                    var pylonRenderer = FindNode(preview, pylonName).GetComponentInChildren<MeshRenderer>(false);
                    if (pylonRenderer != null && pylonRenderer.enabled)
                        throw new InvalidOperationException($"Optional pylon {pylonName} remained visible in all-empty preview.");
                }
                if (preview.weaponStations.Count != 0)
                    throw new InvalidOperationException($"Expected 0 weapon stations on all-empty preview, found {preview.weaponStations.Count}.");

                var podDoor = FindNode(preview, "RailgunPodDoor1_1");
                var gunHatch = FindNode(preview, "GunHatch_85");
                var hookDoor = FindNode(preview, "LandingHookDoor_83");
                var stowedPodDoor = podDoor.localRotation;
                var closedHatch = gunHatch.localRotation;
                var stowedHookDoor = hookDoor.localRotation;
                Capture("menu-all-empty");
                yield return new WaitForEndOfFrame();

                WeaponMount FindOption(string setName, string jsonKey)
                {
                    var set = preview.weaponManager.hardpointSets.Single(item => item.name == setName);
                    return jsonKey == null
                        ? set.weaponOptions.First(option => option != null)
                        : set.weaponOptions.Single(option => option != null && option.jsonKey == jsonKey);
                }

                var gunMount = FindOption("Internal Cannon", null);
                var emlMount = FindOption("Main Weapon Bay", Bindings.RailgunMountKey);
                if (Mathf.Abs(definition.value - 160f) >= 0.01f ||
                    Mathf.Abs(emlMount.emptyCost - 4.0f) >= 0.01f ||
                    Mathf.Abs(emlMount.info.costPerRound - 0.08f) >= 0.001f)
                {
                    throw new InvalidOperationException(
                        $"Cost mismatch: X02S value={definition.value}, EML emptyCost={emlMount.emptyCost}, costPerRound={emlMount.info.costPerRound}.");
                }
                Logger.LogInfo($"Costs verified: X02S base={definition.value:F1}M, EML empty={emlMount.emptyCost:F2}M, EML perRound={emlMount.info.costPerRound:F2}M (x{emlMount.ammo}={emlMount.emptyCost + emlMount.info.costPerRound * emlMount.ammo:F2}M loaded).");
                var hookMount = preview.weaponManager.hardpointSets.Single(item => item.name == "Tail Hook")
                    .weaponOptions.Single(option => option != null && option.tailHook);
                ApplyMenuSlots(
                    ("Internal Cannon", gunMount),
                    ("Main Weapon Bay", emlMount),
                    (Bindings.LeftSideBaySet, FindOption(Bindings.LeftSideBaySet, "AAM3_single_internal")),
                    (Bindings.RightSideBaySet, FindOption(Bindings.RightSideBaySet, "AAM3_single_internal")),
                    ("Inner Wing Pylons", FindOption("Inner Wing Pylons", "bomb_250_glide_double")),
                    ("Outer Wing Pylons", FindOption("Outer Wing Pylons", "AAM1_single")),
                    ("Tail Hook", hookMount));
                yield return new WaitForSecondsRealtime(1.8f);

                // Verify hook ground clearance in preview (lowest vertex strictly above ground plane).
                var hookArmNode = FindNode(preview, "landingHook_81");
                var hookTipWorld = hookArmNode.position;
                var hookMinY = float.PositiveInfinity;
                foreach (var mf in hookArmNode.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (mf.sharedMesh == null) continue;
                    foreach (var v in mf.sharedMesh.vertices)
                    {
                        var wp = mf.transform.TransformPoint(v);
                        if (wp.y < hookMinY) { hookMinY = wp.y; hookTipWorld = wp; }
                    }
                }
                var hookHits = Physics.RaycastAll(new Vector3(hookTipWorld.x, hookTipWorld.y + 2.5f, hookTipWorld.z),
                    Vector3.down, 6f, ~((1 << 14) | (1 << 2)), QueryTriggerInteraction.Ignore);
                var hookGroundY = float.NegativeInfinity;
                foreach (var h in hookHits)
                {
                    if (h.collider != null && !h.collider.transform.IsChildOf(preview.transform) && h.point.y <= hookTipWorld.y + 1.5f && h.point.y > hookGroundY)
                        hookGroundY = h.point.y;
                }
                var hookClearance = float.IsNegativeInfinity(hookGroundY) ? float.PositiveInfinity : (hookMinY - hookGroundY);
                if (hookClearance < 0.01f)
                    throw new InvalidOperationException($"Menu preview tail hook clipped ground: tipY={hookMinY:F3}, groundY={hookGroundY:F3}, clearance={hookClearance:F3}m.");
                Logger.LogInfo($"Menu preview tail hook clearance verified: tipY={hookMinY:F3}, groundY={hookGroundY:F3}, clearance={hookClearance:F3}m.");

                var mainCam = Camera.main;
                if (mainCam != null)
                {
                    var oldPos = mainCam.transform.position;
                    var oldRot = mainCam.transform.rotation;
                    var camPos = hookTipWorld + preview.transform.right * 3.8f + preview.transform.up * 0.45f - preview.transform.forward * 1.1f;
                    mainCam.transform.SetPositionAndRotation(camPos, Quaternion.LookRotation(hookTipWorld + Vector3.up * 0.25f - camPos, Vector3.up));
                    yield return null;
                    Capture("menu-hook-clearance");
                    yield return new WaitForEndOfFrame();
                    mainCam.transform.SetPositionAndRotation(oldPos, oldRot);
                    yield return null;
                }

                var emlWithGunAngle = Quaternion.Angle(stowedPodDoor, podDoor.localRotation);
                var hatchWithGunAngle = Quaternion.Angle(closedHatch, gunHatch.localRotation);
                var hookSelectedAngle = Quaternion.Angle(stowedHookDoor, hookDoor.localRotation);
                if (emlWithGunAngle <= 75f || hatchWithGunAngle >= 1.0f || hookSelectedAngle <= 38f)
                    throw new InvalidOperationException($"Menu preview failed with full loadout: EML={emlWithGunAngle:F1} deg, hatch={hatchWithGunAngle:F1} deg, hook={hookSelectedAngle:F1} deg.");
                Capture("menu-full-eml-27mm");
                yield return new WaitForEndOfFrame();

                // Verify asymmetric split Side Bays via native SplitSymmetry().
                var leftSideSel = FindSelector(Bindings.LeftSideBaySet);
                AccessTools.DeclaredMethod(leftSideSel.GetType(), "SplitSymmetry").Invoke(leftSideSel, null);
                var leftSideMount = FindOption(Bindings.LeftSideBaySet, Bindings.SideBayMountPrefix + "AAM3_double");
                var rightSideMount = FindOption(Bindings.RightSideBaySet, Bindings.SideBayMountPrefix + "AAM1_single");
                ApplyMenuSlots(
                    (Bindings.LeftSideBaySet, leftSideMount),
                    (Bindings.RightSideBaySet, rightSideMount));
                yield return new WaitForSecondsRealtime(0.8f);
                var leftHp = preview.weaponManager.hardpointSets.Single(s => s.name == Bindings.LeftSideBaySet).hardpoints.Single();
                var rightHp = preview.weaponManager.hardpointSets.Single(s => s.name == Bindings.RightSideBaySet).hardpoints.Single();
                var lSpawned = leftHp.GetSpawnedPrefab();
                var rSpawned = rightHp.GetSpawnedPrefab();
                if (lSpawned == null || rSpawned == null ||
                    !lSpawned.name.StartsWith(Bindings.SideBayMountPrefix + "AAM3_double", StringComparison.Ordinal) ||
                    !rSpawned.name.StartsWith(Bindings.SideBayMountPrefix + "AAM1_single", StringComparison.Ordinal))
                {
                    throw new InvalidOperationException($"Asymmetric side bays failed: L={lSpawned?.name}, R={rSpawned?.name}.");
                }
                Logger.LogInfo($"Asymmetric side bays verified: L={lSpawned.name} ({lSpawned.GetComponentsInChildren<MountedMissile>(true).Length}x), R={rSpawned.name} ({rSpawned.GetComponentsInChildren<MountedMissile>(true).Length}x).");

                // Verify expanded Main Weapon Bay options mount cleanly.
                foreach (var mainKey in new[]
                {
                    Bindings.MainBayMountPrefix + "bomb_250_internalx3",
                    Bindings.MainBayMountPrefix + "bomb_500_internalx2",
                    Bindings.MainBayMountPrefix + "bomb_125_internalx6",
                    Bindings.MainBayMountPrefix + "ARM1_single",
                    Bindings.RailgunMountKey,
                })
                {
                    var opt = FindOption("Main Weapon Bay", mainKey);
                    ApplyMenuSlots(("Main Weapon Bay", opt));
                    yield return new WaitForSecondsRealtime(0.25f);
                    var mainHp = preview.weaponManager.hardpointSets.Single(s => s.name == "Main Weapon Bay").hardpoints.Single();
                    if (mainHp.GetSpawnedPrefab() == null)
                        throw new InvalidOperationException($"Main Weapon Bay option failed to spawn: {mainKey}");
                }
                Logger.LogInfo("Expanded Main Weapon Bay options verified (PAB-250x3, GPO-500x2, PAB-125x6, ARAD-116, EML).");

                // Verify Aryx weapons when AryxWeaponsPack is installed.
                if (Encyclopedia.WeaponLookup.ContainsKey("Aryx_SRIRM1_Single_Internal"))
                {
                    ApplyMenuSlots(
                        ("Main Weapon Bay", FindOption("Main Weapon Bay", "Aryx_FastAGM1_Internal_x6")),
                        (Bindings.LeftSideBaySet, FindOption(Bindings.LeftSideBaySet, "Aryx_SRIRM1_Single_Internal")),
                        (Bindings.RightSideBaySet, FindOption(Bindings.RightSideBaySet, "Aryx_SmallCruiseMissile1_Double_Internal")),
                        ("Inner Wing Pylons", FindOption("Inner Wing Pylons", "Aryx_DropTank1200")),
                        ("Outer Wing Pylons", FindOption("Outer Wing Pylons", "Aryx_DropTank450")));
                    yield return new WaitForSecondsRealtime(0.6f);
                    foreach (var aryxSetName in new[]
                    {
                        "Main Weapon Bay",
                        Bindings.LeftSideBaySet,
                        Bindings.RightSideBaySet,
                        "Inner Wing Pylons",
                        "Outer Wing Pylons",
                    })
                    {
                        var set = preview.weaponManager.hardpointSets.Single(s => s.name == aryxSetName);
                        if (set.hardpoints.Any(hp => hp.GetSpawnedPrefab() == null))
                            throw new InvalidOperationException($"Aryx weapon option failed to spawn on {aryxSetName}.");
                    }
                    Logger.LogInfo("Aryx weapon pack menu compatibility verified across Main Bay, L/R Side Bays, and paired Inner & Outer Pylons.");
                    ApplyMenuSlots(
                        ("Main Weapon Bay", emlMount),
                        (Bindings.LeftSideBaySet, FindOption(Bindings.LeftSideBaySet, "AAM3_single_internal")),
                        (Bindings.RightSideBaySet, FindOption(Bindings.RightSideBaySet, "AAM3_single_internal")));
                    yield return new WaitForSecondsRealtime(0.5f);
                }

                ApplyMenuSlots(("Internal Cannon", null));
                yield return new WaitForSecondsRealtime(0.8f);
                var emlCannonEmptyAngle = Quaternion.Angle(stowedPodDoor, podDoor.localRotation);
                var hatchCannonEmptyAngle = Quaternion.Angle(closedHatch, gunHatch.localRotation);
                if (emlCannonEmptyAngle <= 75f || hatchCannonEmptyAngle >= 1.0f)
                    throw new InvalidOperationException($"Clearing Internal Cannon altered EML/hatch preview: EML={emlCannonEmptyAngle:F1} deg, hatch={hatchCannonEmptyAngle:F1} deg.");

                ApplyMenuSlots(("Internal Cannon", gunMount));
                yield return new WaitForSecondsRealtime(0.8f);
                var emlCannonRestoredAngle = Quaternion.Angle(stowedPodDoor, podDoor.localRotation);
                if (emlCannonRestoredAngle <= 75f)
                    throw new InvalidOperationException($"Reselecting 27mm cannon hid EML railgun in preview ({emlCannonRestoredAngle:F1} deg).");

                ApplyMenuSlots(("Tail Hook", null));
                yield return new WaitForSecondsRealtime(1.4f);
                var hookClearedAngle = Quaternion.Angle(stowedHookDoor, hookDoor.localRotation);
                if (hookClearedAngle >= 1.0f)
                    throw new InvalidOperationException($"Clearing Tail Hook left hook door open in preview ({hookClearedAngle:F1} deg).");

                ApplyMenuSlots(("Tail Hook", hookMount));
                yield return new WaitForSecondsRealtime(1.4f);
                var hookRedeployedAngle = Quaternion.Angle(stowedHookDoor, hookDoor.localRotation);
                if (hookRedeployedAngle <= 38f)
                    throw new InvalidOperationException($"Reselecting Tail Hook did not redeploy hook in preview ({hookRedeployedAngle:F1} deg).");

                Logger.LogInfo($"Stock aircraft selection verified: {aircraftId} at {staging.Base.name} " +
                    $"(all-empty static missiles hidden, EML={emlWithGunAngle:F1}/{emlCannonEmptyAngle:F1}/{emlCannonRestoredAngle:F1} deg independent of 27mm, " +
                    $"hatch={hatchWithGunAngle:F1}/{hatchCannonEmptyAngle:F1} deg, hook={hookSelectedAngle:F1}->{hookClearedAngle:F1}->{hookRedeployedAngle:F1} deg).");
                var menuEmlHud = GameObject.Find("WyvernEmlCooldownHud");
                if (menuEmlHud != null && menuEmlHud.activeInHierarchy)
                    throw new InvalidOperationException("WyvernEmlCooldownHud remained visible in aircraft selection menu.");
                var menuEmlPhysicalHud = GameObject.Find("WyvernEmlPhysicalHud");
                if (menuEmlPhysicalHud != null && menuEmlPhysicalHud.activeInHierarchy)
                    throw new InvalidOperationException("WyvernEmlPhysicalHud remained visible in aircraft selection menu.");
                yield break;
            }

            var weaponsOnly = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("X02S_PROBE_WEAPONS"));
            var tailstrikeOnly = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("X02S_PROBE_TAILSTRIKE"));
            var gearDoorsOnly = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("X02S_PROBE_GEAR_DOORS"));
            var wingStress = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("X02S_PROBE_WING_STRESS"));
            var surfacesOnly = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("X02S_PROBE_SURFACES"));
            var kulbitOnly = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("X02S_PROBE_KULBIT"));
            var burnerGlowOnly = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("X02S_PROBE_BURNER_GLOW"));
            var alarmLightsOnly = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("X02S_PROBE_ALARM_LIGHTS"));
            var damageAndLivery = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("X02S_PROBE_DAMAGE_AND_LIVERY"));
            var damageZones = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("X02S_PROBE_DAMAGE_ZONES"));
            var airborneLoadout = Environment.GetEnvironmentVariable("X02S_PROBE_AIRBORNE_LOADOUT");
            var rollProbe = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("X02S_PROBE_ROLL"));
            var checkPresentation = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("X02S_PROBE_PRESENTATION"));
            if (!string.IsNullOrEmpty(airborneLoadout) && airborneLoadout != "EML" && airborneLoadout != "stock" && airborneLoadout != "gun")
                throw new InvalidOperationException("Choose EML, stock, or gun for the airborne loadout.");
            var spawnLoadout = rollProbe ? BuildEmptyLoadout(definition) : airborneLoadout == "stock" ? BuildWeaponsLoadout(definition, stockBays: true) :
                weaponsOnly ? BuildWeaponsLoadout(definition, externalPylons: true) :
                airborneLoadout == "EML" || airborneLoadout == "gun" ? BuildWeaponsLoadout(definition) : null;
            if (player.Aircraft != null)
                player.Aircraft.ReturnToInventory();
            var fullDeckLoad = carrierTest && Environment.GetEnvironmentVariable("X02S_PROBE_FULL_LOAD") == "1";
            if (fullDeckLoad)
                spawnLoadout = BuildWeaponsLoadout(definition, externalPylons: true);
            var storeTest = Environment.GetEnvironmentVariable("X02S_PROBE_STORES");
            bool intactTanks = storeTest == "intact";
            if (intactTanks) storeTest = "tanks";
            if (storeTest == "tanks" || storeTest == "missiles")
                spawnLoadout = BuildWeaponsLoadout(definition, stockBays: true, externalPylons: true, tanks: storeTest == "tanks");
            foreach (var step in Spawn(player, staging.Base, definition, spawnLoadout, fullDeckLoad ? 1f : 0.55f))
                yield return step;
            var plane = observed;
            if (baseName == "hangar_med" && spawnedHangarName != "hangar_med")
                throw new InvalidOperationException($"Expected spawn in hangar_med at {staging.Base.name}, got {spawnedHangarName}.");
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
            if (storeTest == "tanks" || storeTest == "missiles")
            {
                var outerHps = plane.weaponManager.hardpointSets.Single(s => s.name == "Outer Wing Pylons").hardpoints;
                var lh = outerHps.Single(h => h.part.name == "wing2_L");
                var rh = outerHps.Single(h => h.part.name == "wing2_R");
                var leftRack = lh.GetSpawnedPrefab();
                var rightRack = rh.GetSpawnedPrefab();
                if (leftRack == null || rightRack == null) throw new Exception("Outer mounts missing.");
                CameraStateManager.i.SwitchState(CameraStateManager.i.chaseState);
                chaseCapture = new Vector3(-10f, -0.6f, 13f);
                yield return new WaitForSeconds(.5f);
                Capture("external-" + storeTest);
                yield return new WaitForEndOfFrame();
                if (storeTest == "tanks")
                {
                    var cells = plane.GetFuelTanks().Where(t => IsExternal(t)).ToArray();
                    Logger.LogInfo($"External cells={cells.Length}, kg={cells.Sum(t => t.fuelMass)}, all fuel={plane.GetFuelQuantity()}.");
                    if (cells.Length != 2 || cells.Any(t => t.fuelMass <= 0)) throw new Exception("Tanks did not fill.");
                    var loaded = cells.Sum(t => t.fuelMass);
                    plane.UseFuel(50f);
                    if (cells.Sum(t => t.fuelMass) >= loaded) throw new Exception("No fuel flow.");
                    var tankPilot = plane.pilots[0];
                    tankPilot.SwitchState(tankPilot.playerState);
                    driven = plane;
                    throttle = .85f;
                    brake = 0;
                    foreach (var step in ResetRollPose(plane, 180f)) yield return step;
                    plane.SetGear(false);
                    yield return new WaitForSeconds(6f);
                    if (intactTanks)
                    {
                        var pair = plane.weaponStations.Single(s => s.Weapons.Contains(rightRack.GetComponentInChildren<Weapon>(true)));
                        plane.weaponManager.SetActiveStation(pair.Number);
                        bool paired = cells.All(t => t.GetType().Name == "AryxDropTankFuelTank");
                        for (int remaining = paired ? 0 : 1; remaining >= 0; remaining--)
                        {
                            yield return new WaitForSeconds(Mathf.Max(1f, pair.WeaponInfo.fireInterval + .2f));
                            Logger.LogInfo($"Tank release safety={pair.SafetyIsOn(plane)} ammo={pair.Ammo} interval={pair.WeaponInfo.fireInterval}");
                            tankPilot.Fire();
                            yield return new WaitForSeconds(.5f);
                            var activeCells = plane.GetFuelTanks().Count(IsExternal);
                            Logger.LogInfo($"Tank release remaining={activeCells} ammo={pair.GetAmmoTotal()}");
                            if (activeCells != remaining || pair.GetAmmoTotal() != remaining)
                                throw new Exception("Wrong number of tanks after jettison.");
                        }
                        Logger.LogInfo("Stores verified: intact pair");
                        yield break;
                    }
                }
                lh.part.Break(Vector3.zero,Vector3.zero);
                yield return new WaitForSeconds(.3f);
                if (leftRack != null && leftRack.activeInHierarchy) throw new Exception("Lost wing retained its store.");
                if (!rightRack.activeInHierarchy) throw new Exception("Opposite store lost.");
                if (storeTest == "tanks")
                {
                    var tankStation = plane.weaponStations.Single(s => s.Weapons.Contains(rightRack.GetComponentInChildren<Weapon>(true)));
                    if (plane.GetFuelTanks().Count(t => IsExternal(t)) != 1) throw new Exception("Wrong cell count after break.");
                    plane.weaponManager.SetActiveStation(tankStation.Number);
                    yield return new WaitForSeconds(.4f);
                    Logger.LogInfo($"Tank altitude={plane.radarAlt} gear={plane.gearState} safety={tankStation.SafetyIsOn(plane)} disabled={plane.disabled} ammo={tankStation.Ammo} index={AccessTools.Field(typeof(WeaponStation), "weaponIndex").GetValue(tankStation)}");
                    plane.pilots[0].Fire();
                    yield return new WaitForSeconds(.5f);
                    if (tankStation.GetAmmoTotal()!=0 || plane.GetFuelTanks().Any(t => IsExternal(t)))
                        throw new Exception("Tank jettison failure.");
                }
                else
                {
                    foreach (var partName in new[]{"gearbay_L","wing1_R","fuselage_F"})
                    {
                        var points = plane.weaponManager.hardpointSets.SelectMany(s => s.hardpoints)
                            .Where(h => h.part != null && h.part.name == partName).ToArray();
                        var racks = points.Select(h => h.GetSpawnedPrefab()).Where(r => r != null && r.activeInHierarchy && r.GetComponentInChildren<MountedMissile>() != null).ToArray();
                        if (racks.Length == 0) throw new Exception("Missing rack on " + partName);
                        points.First().part.Break(Vector3.zero,Vector3.zero);
                        yield return new WaitForSeconds(.3f);
                        if (racks.Any(r => r != null && r.activeInHierarchy)) throw new Exception("Floating rack on " + partName + string.Join(",", racks.Where(r => r != null && r.activeInHierarchy).Select(r => r.name)));
                        Logger.LogInfo("Removed racks on " + partName);
                    }
                }
                Logger.LogInfo("Stores verified: " + storeTest);
                yield break;
            }
            var breakup = Environment.GetEnvironmentVariable("X02S_PROBE_COCKPIT_LOSS");
            if (!string.IsNullOrEmpty(breakup))
            {
                if (breakup != "cockpit" && breakup != "fuselage_F" && breakup != "demolish")
                    throw new InvalidOperationException("Use cockpit, fuselage_F, or demolish for the breakup probe.");
                var panel = FindNode(plane, Bindings.CockpitBoard);
                var canopyGroup = FindNode(plane, "Canopy_18");
                var seats = new[] { "acesSeatFrame2_mat_acesSeat_0", "acesSeatFrame3_mat_acesSeat_0" }
                    .Select(n => FindNode(plane, n).GetComponent<Renderer>()).ToArray();
                var shellMeshes = new[] { "Cockpit_mat_Int1_0", "Canopy_mat_Wyvern_ext1_0", "CockpitGlassExt_mat_Wyvern_Glass_0" }
                    .Select(n => FindNode(plane, n).GetComponent<Renderer>()).ToArray();
                var splitFuselageF = FindNode(plane, "Split_fuselage_F").GetComponent<Renderer>();
                var fuselageFPart = plane.partLookup.Single(p => p != null && p.name == "fuselage_F");
                var nosePart = plane.partLookup.Single(p => p != null && p.name == "nose");
                var crew = plane.pilots.Select(p => (SkinnedMeshRenderer)AccessTools.Field(typeof(Pilot),
                    "skinnedMeshRenderer").GetValue(p)).ToArray();
                bool Visible(Renderer r) => r != null && r.enabled && !r.forceRenderingOff && r.gameObject.activeInHierarchy;
                CameraStateManager.i.SwitchState(CameraStateManager.i.chaseState);
                yield return new WaitForSeconds(0.4f);
                if (crew.Length != 2 || !crew.All(Visible) || !seats.All(Visible) || !shellMeshes.All(Visible) ||
                    !panel.gameObject.activeInHierarchy || !panel.IsChildOf(plane.transform))
                    throw new InvalidOperationException($"Expected an intact, occupied cockpit before breakup (crew={crew.Count(Visible)}, seats={seats.Count(Visible)}, shell={shellMeshes.Count(Visible)}, panelActive={panel.gameObject.activeInHierarchy}, panelOnPlane={panel.IsChildOf(plane.transform)}).");

                var panelLocalInCockpit = plane.cockpit.transform.InverseTransformPoint(panel.position);
                foreach (var step in ResetRollPose(plane, 160f))
                    yield return step;
                chaseCapture = Vector3.zero;
                chaseTarget = Vector3.zero;
                CameraStateManager.i.SwitchState(CameraStateManager.i.chaseState);
                yield return new WaitForSeconds(0.4f);

                if (breakup == "demolish")
                {
                    foreach (var partName in new[] { "wing1_L", "wing1_R", "gearbay_L", "gearbay_R", "engine_L", "engine_R", "tail", "fuselage_R", "fuselage_F" })
                    {
                        var part = plane.partLookup.FirstOrDefault(p => p != null && p.name == partName);
                        if (part != null)
                            part.Break(Vector3.zero, Vector3.zero);
                    }
                    if (fuselageFPart.rb != null)
                        fuselageFPart.rb.linearVelocity += plane.transform.up * 6f + plane.transform.forward * 8f;
                }
                else
                {
                    var forwardPart = plane.partLookup.Single(p => p != null && p.name == breakup);
                    forwardPart.Break(Vector3.zero, Vector3.zero);
                }

                yield return new WaitForSeconds(1.3f);

                if (panel == null || panel.IsChildOf(plane.transform) || seats.Any(r => r != null && r.transform.IsChildOf(plane.transform)))
                    throw new InvalidOperationException($"Orphaned cockpit left on main airframe after {breakup}.");
                if (!panel.IsChildOf(plane.cockpit.transform) || !panel.gameObject.activeInHierarchy)
                    throw new InvalidOperationException($"Cockpit panel missing or detached from plane.cockpit after {breakup}.");
                if (!seats.All(r => Visible(r) && r.transform.IsChildOf(plane.cockpit.transform)))
                    throw new InvalidOperationException($"Seats invisible or not under plane.cockpit after {breakup}.");
                if (!crew.All(Visible))
                    throw new InvalidOperationException($"Seated pilots invisible after {breakup}: visible={crew.Count(Visible)}.");
                if (!shellMeshes.All(r => Visible(r) && r.transform.IsChildOf(plane.cockpit.transform)))
                    throw new InvalidOperationException($"Cockpit shell invisible or not under plane.cockpit after {breakup}.");
                var panelAfterLocal = plane.cockpit.transform.InverseTransformPoint(panel.position);
                var panelDrift = Vector3.Distance(panelLocalInCockpit, panelAfterLocal);
                if (panelDrift >= 0.05f)
                    throw new InvalidOperationException($"Cockpit panel misaligned after {breakup}: drift={panelDrift:F3}m (expected <0.05m).");
                if (CameraStateManager.i.followingRB != plane.cockpit.rb)
                    throw new InvalidOperationException($"Chase camera not following plane.cockpit.rb after {breakup}: followingRB={CameraStateManager.i.followingRB}.");

                if (breakup == "fuselage_F" || breakup == "demolish")
                {
                    if (!splitFuselageF.forceRenderingOff)
                        throw new InvalidOperationException($"Split_fuselage_F stayed visible on main airframe after {breakup}.");
                    var detachedFus = fuselageFPart.transform.Find("WyvernDetached_fuselage_F");
                    var detachedNose = nosePart.transform.Find("WyvernDetached_nose");
                    var fusVis = detachedFus != null ? detachedFus.GetComponentsInChildren<Renderer>(true).Count(Visible) : 0;
                    var noseVis = detachedNose != null ? detachedNose.GetComponentsInChildren<Renderer>(true).Count(Visible) : 0;
                    if (fusVis == 0 || noseVis == 0)
                        throw new InvalidOperationException($"Expected attached forward visuals after {breakup}: fuselage_F={fusVis}, nose={noseVis}.");
                }

                Capture("cockpit-loss-" + breakup);
                yield return new WaitForEndOfFrame();

                if (breakup == "demolish")
                {
                    yield return new WaitForFixedUpdate();
                    var blastPos = plane.cockpit.rb.position + plane.cockpit.transform.up * 2.5f;
                    var pilotPos = plane.pilots[0].transform.position;
                    DamageEffects.BlastFrag(40f, blastPos, PersistentID.None, PersistentID.None);
                    yield return new WaitForSeconds(0.6f);
                    if (!plane.pilots[0].dead || !plane.disabled || CameraStateManager.i.followingUnit != null)
                    {
                        var hp = AccessTools.Field(typeof(Pilot), "hitPoints")?.GetValue(plane.pilots[0]);
                        var toPilot = pilotPos - blastPos;
                        var hits = Physics.RaycastAll(blastPos, toPilot.normalized, toPilot.magnitude + 2f);
                        var hitSummary = string.Join(", ", hits.OrderBy(h => h.distance).Select(h => $"{h.collider?.name}@{h.distance:F2}m"));
                        throw new InvalidOperationException(
                            $"Lethal blast on demolished cockpit failed: dead={plane.pilots[0].dead}, hp={hp}, cockpitHp={plane.cockpit.hitPoints:F1}, " +
                            $"disabled={plane.disabled}, followingUnit={CameraStateManager.i.followingUnit}, rayHits=[{hitSummary}].");
                    }
                    Logger.LogInfo($"Cockpit breakup verified: demolish (pod drift={panelDrift:F3}m, lethal blast killed pilot & released camera).");
                }
                else
                {
                    plane.StartEjectionSequence();
                    yield return new WaitForSeconds(0.8f);
                    var jettisoned = GameObject.Find("WyvernJettisonedCanopy");
                    if (jettisoned == null || (canopyGroup != null && canopyGroup.gameObject.activeInHierarchy))
                        throw new InvalidOperationException($"Ejection from detached cockpit failed to jettison canopy: jettisoned={jettisoned}, canopyActive={canopyGroup?.gameObject.activeInHierarchy}.");
                    Logger.LogInfo($"Cockpit breakup verified: {breakup} (pod drift={panelDrift:F3}m, camera on cockpit.rb, canopy jettisoned on eject).");
                }
                yield break;
            }
            if (Environment.GetEnvironmentVariable("X02S_PROBE_AUDIO") == "1")
            {
                bool GetBool(object obj, string name) => (bool)AccessTools.Field(obj.GetType(), name).GetValue(obj);
                T GetObj<T>(object obj, string name) where T : UnityEngine.Object => AccessTools.Field(obj.GetType(), name).GetValue(obj) as T;
                var rpmMethod = AccessTools.Method(typeof(Aircraft), "GetCombinedJetEngineRPMRatio");
                var isWyvern = aircraftId == Bindings.AircraftId;
                var priorDriven = driven;
                driven = plane;
                brake = 1f;
                pitch = 0f;
                roll = 0f;
                yaw = 0f;
                throttle = 0f;

                CameraStateManager.i.SwitchState(CameraStateManager.i.cockpitState);
                var canopyWait = Time.realtimeSinceStartup + 4f;
                while (plane.MeanOpening > 0.01f && Time.realtimeSinceStartup < canopyWait)
                    yield return null;
                if (!plane.Ignition)
                {
                    write($"[AUDIO:{aircraftId}] Ignition was false on spawn; toggling Ignition=true for comparison.");
                    plane.Ignition = true;
                }
                var idleDeadline = Time.realtimeSinceStartup + 12f;
                while ((float)rpmMethod.Invoke(plane, null) < 0.2f && Time.realtimeSinceStartup < idleDeadline)
                    yield return null;
                yield return new WaitForSeconds(1.0f);

                // Phase 1: Cockpit Idle
                DumpAudioState("cockpit-idle", plane);
                var airSrc = GetObj<AudioSource>(plane, "turbineAirAudio");
                var intakeSrc = GetObj<AudioSource>(plane, "intakeAirAudio");
                var intakeDistSrc = GetObj<AudioSource>(plane, "intakeAirDistantAudio");
                var exhaustMinSrc = GetObj<AudioSource>(plane, "exhaustAirMinAudio");
                var exhaustMaxSrc = GetObj<AudioSource>(plane, "exhaustAirMaxAudio");
                var exhaustDistSrc = GetObj<AudioSource>(plane, "exhaustAirDistantAudio");
                var nozzles = (JetNozzle[])AccessTools.Field(typeof(Aircraft), "nozzles").GetValue(plane);
                var abField = AccessTools.Field(typeof(JetNozzle), "afterburners");

                void AssertState(string phase, bool cond, string msg)
                {
                    if (!cond) throw new InvalidOperationException($"[Audio {aircraftId} {phase}] {msg}");
                }
                var airIntClip = GetObj<AudioClip>(plane, "turbineAirInteriorSound");
                var airExtClip = GetObj<AudioClip>(plane, "turbineAirExteriorSound");
                AssertState("cockpit-idle", GetBool(plane, "usingCockpitSounds"), "expected usingCockpitSounds=true");
                AssertState("cockpit-idle", airSrc != null && airSrc.enabled && airSrc.isPlaying, $"turbineAirAudio not playing (enabled={airSrc?.enabled}, isPlaying={airSrc?.isPlaying})");
                AssertState("cockpit-idle", airIntClip != null && airSrc.clip == airIntClip, $"unexpected turbineAirAudio clip: {airSrc.clip?.name} (expected {airIntClip?.name})");
                AssertState("cockpit-idle", airSrc.volume > 0.01f, $"turbineAirAudio volume too low: {airSrc.volume:F3}");
                AssertState("cockpit-idle", engines.Length > 0, "no Turbojet engines found");
                foreach (var eng in engines)
                {
                    var spool = GetObj<AudioSource>(eng, "turbineSpoolAudio");
                    var spoolInt = GetObj<AudioClip>(eng, "interiorSpoolSound");
                    AssertState("cockpit-idle", spool != null && spool.enabled && spool.isPlaying, $"{eng.name} turbineSpoolAudio not playing (enabled={spool?.enabled}, isPlaying={spool?.isPlaying})");
                    AssertState("cockpit-idle", spoolInt != null && spool.clip == spoolInt, $"{eng.name} unexpected spool clip: {spool.clip?.name} (expected {spoolInt?.name})");
                    AssertState("cockpit-idle", spool.volume > 0.01f, $"{eng.name} spool volume too low: {spool.volume:F3}");
                }
                foreach (var ext in new[] { intakeSrc, intakeDistSrc, exhaustMinSrc, exhaustMaxSrc, exhaustDistSrc })
                    AssertState("cockpit-idle", ext == null || !ext.enabled, $"exterior source {ext?.name} should be disabled in cockpit");

                // Phase 2: Cockpit Dry Military
                throttle = 0.85f;
                var dryDeadline = Time.realtimeSinceStartup + 6f;
                while ((float)rpmMethod.Invoke(plane, null) <= 0.85f && Time.realtimeSinceStartup < dryDeadline)
                    yield return null;
                yield return new WaitForSeconds(0.5f);
                DumpAudioState("cockpit-dry-mil", plane);
                AssertState("cockpit-dry-mil", airSrc.isPlaying && airSrc.volume > 0.7f, $"turbineAirAudio invalid: playing={airSrc.isPlaying}, vol={airSrc.volume:F3}");
                foreach (var eng in engines)
                {
                    var spool = GetObj<AudioSource>(eng, "turbineSpoolAudio");
                    AssertState("cockpit-dry-mil", spool.isPlaying && spool.volume > 0.05f, $"{eng.name} spool invalid: playing={spool.isPlaying}, vol={spool.volume:F3}");
                }
                foreach (var noz in nozzles)
                {
                    var stages = (Array)abField.GetValue(noz);
                    if (stages != null && stages.Length > 0)
                    {
                        var abSrc = GetObj<AudioSource>(stages.GetValue(0), "source");
                        AssertState("cockpit-dry-mil", abSrc == null || !abSrc.enabled, $"{noz.name} afterburner[0].source should be disabled at dry military");
                    }
                }

                // Phase 3: Cockpit Full Afterburner
                throttle = 1.0f;
                yield return new WaitForSeconds(2.0f);
                DumpAudioState("cockpit-full-ab", plane);
                AssertState("cockpit-full-ab", airSrc.isPlaying && airSrc.volume > 0.85f, $"turbineAirAudio invalid: playing={airSrc.isPlaying}, vol={airSrc.volume:F3}");
                foreach (var eng in engines)
                {
                    var spool = GetObj<AudioSource>(eng, "turbineSpoolAudio");
                    AssertState("cockpit-full-ab", spool.isPlaying, $"{eng.name} spool not playing");
                }
                foreach (var noz in nozzles)
                {
                    var stages = (Array)abField.GetValue(noz);
                    AssertState("cockpit-full-ab", stages != null && stages.Length > 0, $"{noz.name} has no afterburners");
                    var st = stages.GetValue(0);
                    var abSrc = GetObj<AudioSource>(st, "source");
                    var abInt = GetObj<AudioClip>(st, "interiorSound");
                    AssertState("cockpit-full-ab", abSrc != null && abSrc.enabled && abSrc.isPlaying, $"{noz.name} ab[0].source not playing (enabled={abSrc?.enabled}, playing={abSrc?.isPlaying})");
                    AssertState("cockpit-full-ab", abInt != null && abSrc.clip == abInt, $"{noz.name} unexpected ab clip: {abSrc.clip?.name} (expected {abInt?.name})");
                    AssertState("cockpit-full-ab", abSrc.volume > 0.5f, $"{noz.name} ab volume too low: {abSrc.volume:F3}");
                }

                // Phase 4: Chase View Full Afterburner
                CameraStateManager.i.SwitchState(CameraStateManager.i.chaseState);
                yield return new WaitForSeconds(1.0f);
                DumpAudioState("chase-full-ab", plane);
                AssertState("chase-full-ab", !GetBool(plane, "usingCockpitSounds"), "expected usingCockpitSounds=false");
                AssertState("chase-full-ab", airSrc.isPlaying && airExtClip != null && airSrc.clip == airExtClip, $"turbineAirAudio exterior mismatch: playing={airSrc.isPlaying}, clip={airSrc.clip?.name} (expected {airExtClip?.name})");
                foreach (var eng in engines)
                {
                    var spool = GetObj<AudioSource>(eng, "turbineSpoolAudio");
                    var spoolExt = GetObj<AudioClip>(eng, "exteriorSpoolSound");
                    AssertState("chase-full-ab", spool.isPlaying && spoolExt != null && spool.clip == spoolExt, $"{eng.name} spool exterior mismatch: playing={spool.isPlaying}, clip={spool.clip?.name} (expected {spoolExt?.name})");
                }
                foreach (var noz in nozzles)
                {
                    var stages = (Array)abField.GetValue(noz);
                    var st = stages.GetValue(0);
                    var abSrc = GetObj<AudioSource>(st, "source");
                    var abExt = GetObj<AudioClip>(st, "exteriorSound");
                    AssertState("chase-full-ab", abSrc != null && abSrc.isPlaying && abExt != null && abSrc.clip == abExt, $"{noz.name} ab exterior mismatch: playing={abSrc?.isPlaying}, clip={abSrc?.clip?.name} (expected {abExt?.name})");
                }
                AssertState("chase-full-ab", exhaustMaxSrc != null && exhaustMaxSrc.enabled && exhaustMaxSrc.isPlaying, $"exhaustAirMaxAudio not playing (enabled={exhaustMaxSrc?.enabled}, playing={exhaustMaxSrc?.isPlaying})");

                // Phase 5: Return to Cockpit View ALREADY at Full Afterburner
                CameraStateManager.i.SwitchState(CameraStateManager.i.cockpitState);
                yield return new WaitForSeconds(1.0f);
                DumpAudioState("cockpit-return-ab", plane);
                AssertState("cockpit-return-ab", GetBool(plane, "usingCockpitSounds"), "expected usingCockpitSounds=true");
                AssertState("cockpit-return-ab", airSrc.isPlaying && airIntClip != null && airSrc.clip == airIntClip && airSrc.volume > 0.01f, $"turbineAirAudio return mismatch: playing={airSrc.isPlaying}, clip={airSrc.clip?.name}, vol={airSrc.volume:F3}");
                foreach (var eng in engines)
                {
                    var spool = GetObj<AudioSource>(eng, "turbineSpoolAudio");
                    var spoolInt = GetObj<AudioClip>(eng, "interiorSpoolSound");
                    AssertState("cockpit-return-ab", spool.isPlaying && spoolInt != null && spool.clip == spoolInt && spool.volume > 0.01f, $"{eng.name} spool return mismatch: playing={spool.isPlaying}, clip={spool.clip?.name}, vol={spool.volume:F3}");
                }
                foreach (var noz in nozzles)
                {
                    var stages = (Array)abField.GetValue(noz);
                    var st = stages.GetValue(0);
                    var abSrc = GetObj<AudioSource>(st, "source");
                    var abInt = GetObj<AudioClip>(st, "interiorSound");
                    AssertState("cockpit-return-ab", abSrc != null && abSrc.isPlaying && abInt != null && abSrc.clip == abInt && abSrc.volume > 0.01f, $"{noz.name} ab return mismatch: playing={abSrc?.isPlaying}, clip={abSrc?.clip?.name}, vol={abSrc?.volume:F3}");
                }

                // Phase 6: Check no orphaned active legacy AudioSource directly on nozzle_L / nozzle_R for X-02S
                var usedNozzleSources = new HashSet<AudioSource>();
                foreach (var noz in nozzles)
                {
                    var stages = (Array)abField.GetValue(noz);
                    for (int i = 0; stages != null && i < stages.Length; i++)
                    {
                        var s = GetObj<AudioSource>(stages.GetValue(i), "source");
                        var d = GetObj<AudioSource>(stages.GetValue(i), "distantSource");
                        if (s != null) usedNozzleSources.Add(s);
                        if (d != null) usedNozzleSources.Add(d);
                    }
                    foreach (var extra in noz.GetComponents<AudioSource>())
                    {
                        if (extra == null || usedNozzleSources.Contains(extra)) continue;
                        Logger.LogInfo($"[Audio {aircraftId}] Unreferenced source on {noz.name}: enabled={extra.enabled}, isPlaying={extra.isPlaying}, playOnAwake={extra.playOnAwake}, vol={extra.volume:F3}, clip={extra.clip?.name}");
                        if (isWyvern)
                            AssertState("legacy-check", !extra.enabled && !extra.isPlaying, $"orphaned legacy AudioSource on {noz.name} is still active/playing");
                    }
                }

                driven = priorDriven;
                Logger.LogInfo("Audio parity verified for " + aircraftId);
                yield break;
            }
            if (carrierTest)
            {
                if (!string.IsNullOrEmpty(hangarName) && spawnedHangarName != hangarName)
                    throw new InvalidOperationException($"Expected {hangarName}, spawned at {spawnedHangarName}.");
                if (staging.Base.name == "AssaultCarrier1" && string.IsNullOrEmpty(hangarName) &&
                    (staging.OfferingCount != 1 || spawnedHangarName != "hangar_R3"))
                    throw new InvalidOperationException("Annex must offer only R3.");
                var deckPilot = plane.pilots[0];
                var deckParts = plane.partLookup.Where(p => p != null).ToArray();
                Logger.LogInfo($"Deck load: {(fullDeckLoad ? "external pylons, full fuel" : (airborneLoadout ?? "default") + ", 55% fuel")}, {deckParts.Length} parts, {spawnedHangarName}.");
                driven = null;
                brake = 0f;
                AccessTools.DeclaredMethod(typeof(Pilot), "SetStartingAiState").Invoke(deckPilot, null);
                foreach (var step in WaitForFlight(plane, deckPilot, "Deck climb", 75f,
                    () => plane.radarAlt > 40f && plane.speed > 65f && !OnWheels(wheels)))
                    yield return step;
                yield return new WaitForSeconds(5f);
                if (plane == null || deckPilot.dead || plane.radarAlt < 40f || OnWheels(wheels) ||
                    engines.Length != 2 || engines.Any(e => e == null || e.engineFire || e.damageFactor < 0.99f))
                    throw new InvalidOperationException("Carrier departure unstable or engine damaged.");
                var damaged = deckParts.Where(p => p == null || p.IsDetached() || p.hitPoints < 99.99f).ToArray();
                if (deckParts.Length == 0 || damaged.Length > 0)
                    throw new InvalidOperationException("Carrier launch damage: " + string.Join(", ",
                        damaged.Select(p => p == null ? "lost" : p.name)));
                Logger.LogInfo(FlightState("Deck launch verified", plane, deckPilot));
                if (checkPresentation)
                {
                    // The unassisted launch has finished. Isolate the shutdown test at altitude.
                    deckPilot.SwitchState(deckPilot.playerState);
                    driven = plane;
                    throttle = 0.82f;
                    foreach (var step in ResetRollPose(plane, 180f))
                        yield return step;
                    CameraStateManager.i.SwitchState(CameraStateManager.i.chaseState);
                    foreach (var step in CheckPresentation(plane, deckPilot, enginesOnly: true))
                        yield return step;
                }
                yield break;
            }
            var board = plane.GetComponentsInChildren<Transform>(true).FirstOrDefault(node => node.name == Bindings.CockpitBoard);
            if (alarmLightsOnly)
            {
                foreach (var step in CheckAlarmLights(plane, board))
                    yield return step;
                yield break;
            }
            if (checkPresentation && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("X02S_PROBE_SPAWN_ONLY")) &&
                board?.Find(Bindings.IntegratedMfd) != null)
            {
                foreach (var step in CaptureIntegratedDisplay(plane, board))
                    yield return step;
                yield break;
            }
            Capture("cockpit");
            yield return new WaitForEndOfFrame();
            if (board != null)
            {
                boardTransform = board;
                boardRefPos = plane.transform.InverseTransformPoint(board.position);
                boardRefRot = Quaternion.Inverse(plane.transform.rotation) * board.rotation;
                if (plane.cockpit != null)
                    cockpitRefPos = plane.transform.InverseTransformPoint(plane.cockpit.transform.position);
                hasBoardRef = true;
                cockpitLook = new Vector2(46f, 0f);
                yield return null;
                Capture("control-board");
                yield return new WaitForEndOfFrame();
                yield return null;
                if (checkPresentation)
                {
                    var hud = FindObjectOfType<FlightHud>();
                    var flightCanvas = hud == null ? null : (Canvas)AccessTools.Field(typeof(FlightHud), "canvas").GetValue(hud);
                    var canvases = new[] { flightCanvas, GameplayUI.i.gameplayCanvas }
                        .Where(canvas => canvas != null && canvas.enabled).Distinct().ToArray();
                    foreach (var canvas in canvases)
                        canvas.enabled = false;
                    yield return null;
                    Capture("control-board-detail");
                    yield return new WaitForEndOfFrame();
                    cockpitLook = new Vector2(34f, 0f);
                    yield return null;
                    Capture("control-board-mfd");
                    yield return new WaitForEndOfFrame();
                    cockpitLook = new Vector2(72f, -40f);
                    yield return null;
                    Capture("port-console-detail");
                    yield return new WaitForEndOfFrame();
                    cockpitLook = new Vector2(72f, 40f);
                    yield return null;
                    Capture("starboard-console-detail");
                    yield return new WaitForEndOfFrame();
                    foreach (var canvas in canvases)
                        canvas.enabled = true;
                    yield return null;
                }
                cockpitLook = Vector2.zero;
                if (checkPresentation)
                {
                    var cockpitMesh = FindNode(plane, "Cockpit_26");
                    if (!board.IsChildOf(cockpitMesh))
                        throw new InvalidOperationException($"Expected {Bindings.CockpitBoard} under Cockpit_26, got parent={board.parent?.name}.");
                    if (board.Find(Bindings.Ac7CockpitRoot) != null)
                    {
                        var ac7 = board.Find(Bindings.Ac7CockpitRoot);
                        foreach (var reqName in new[] { Bindings.Ac7AdiMain, Bindings.Ac7AdiStandby })
                        {
                            var part = ac7.Find(reqName)?.GetComponent<Renderer>();
                            if (part == null || !part.enabled)
                                throw new InvalidOperationException($"Missing or disabled AC7 instrument {reqName}.");
                        }
                        foreach (var name in new[] { "Cockpit_mat_Int1_0", "dash.002_mat_sevtf_int_0", "dash.003_mat_sevtf_int_0" })
                        {
                            var original = FindNode(plane, name);
                            if (!original.gameObject.activeInHierarchy || !original.GetComponent<MeshRenderer>().enabled)
                                throw new InvalidOperationException($"The AC7 front cockpit disabled the preserved rear surface {name}.");
                        }
                        Logger.LogInfo("AC7 1st-person front cockpit and preserved rear WSO surfaces verified active.");
                        var needles = new[] { Bindings.Ac7SpeedNeedle, Bindings.Ac7Alt100Needle, Bindings.Ac7Alt1000Needle, Bindings.Ac7AoaNeedle, Bindings.Ac7VsiNeedle }
                            .Concat(Enumerable.Range(1, 10).Select(i => $"{Bindings.Ac7TachPrefix}{i:00}"));
                        foreach (var name in needles)
                        {
                            var needle = ac7.Find(name);
                            if (needle == null || needle.gameObject.activeSelf)
                                throw new InvalidOperationException($"Uncalibrated needle missing or visible: {name}.");
                        }
                        Logger.LogInfo("Uncalibrated analog needles verified hidden; digital readouts remain live.");
                    }
                    else if (cockpitMesh.Find("WyvernPortConsole") != null)
                    {
                        foreach (var name in new[] { "Cockpit_mat_Int1_0", "dash.002_mat_sevtf_int_0", "dash.003_mat_sevtf_int_0" })
                        {
                            var original = FindNode(plane, name);
                            if (!original.gameObject.activeInHierarchy || !original.GetComponent<MeshRenderer>().enabled)
                                throw new InvalidOperationException($"The fitted consoles disabled the original cockpit surface {name}.");
                        }
                        foreach (var name in new[] { "WyvernPortConsole", "WyvernStarboardConsole" })
                        {
                            var controls = cockpitMesh.Find($"{name}/{name}Controls").GetComponent<MeshFilter>().sharedMesh;
                            if (controls.bounds.size.z < 0.018f)
                                throw new InvalidOperationException($"{name} has no raised controls.");
                        }
                        Logger.LogInfo("Original cockpit shell and both dash surfaces active with raised side-console controls.");
                    }
                    var tacRenderer = board.Find("tacScreen")?.GetComponent<Renderer>();
                    if (tacRenderer == null || !tacRenderer.enabled)
                        throw new InvalidOperationException("Cockpit tacScreen renderer was missing or disabled in cockpit view.");
                    var radarMaterial = tacRenderer.sharedMaterial;
                    var radarBlock = new MaterialPropertyBlock();
                    tacRenderer.GetPropertyBlock(radarBlock);
                    Logger.LogInfo($"Radar material={radarMaterial?.name}, shader={radarMaterial?.shader?.name}, mainTexture={radarMaterial?.mainTexture?.name}, textureType={radarMaterial?.mainTexture?.GetType().Name}, emissionOverride={radarBlock.GetColor(Shader.PropertyToID("_EmissionColor"))}.");
                    if (board.Find(Bindings.CockpitLegend) != null || board.Find(Bindings.Ac7CockpitRoot) != null)
                    {
                        var radar = tacRenderer.GetComponent<MeshFilter>().sharedMesh;
                        var surfaceSize = Vector3.Scale(radar.bounds.size, tacRenderer.transform.lossyScale);
                        var uv = radar.uv;
                        var sampledWidth = (uv.Max(p => p.x) - uv.Min(p => p.x)) * 1024f;
                        var sampledHeight = (uv.Max(p => p.y) - uv.Min(p => p.y)) * 512f;
                        var integrated = board.Find(Bindings.IntegratedMfd) != null;
                        var expectedSize = integrated ? 348f : 512f;
                        var expectedLeft = integrated ? 162f : 32f;
                        if (Mathf.Abs(surfaceSize.x / surfaceSize.y - 1f) > 0.005f ||
                            Mathf.Abs(sampledWidth - expectedSize) > 0.5f || Mathf.Abs(sampledHeight - expectedSize) > 0.5f ||
                            Mathf.Abs(uv.Min(p => p.x) * 1024f - expectedLeft) > 0.5f)
                            throw new InvalidOperationException("The radar scope stretched or sampled outside the stock Radar region.");
                        Logger.LogInfo($"Radar scope verified: {sampledWidth:F0}×{sampledHeight:F0} source pixels on a {surfaceSize.x:F3}×{surfaceSize.y:F3} m surface.");
                    }
                    var mfd = board.Find(Bindings.IntegratedMfd);
                    var integratedDisplay = mfd != null;
                    Component flight = integratedDisplay
                        ? (Component)(board.Find(Bindings.FlightReadout)?.GetComponentInChildren<TMP_Text>() ?? mfd.GetComponentInChildren<TMP_Text>())
                        : board.Find(Bindings.FlightReadout).GetComponent<TextMesh>();
                    var allMfdText = integratedDisplay
                        ? string.Join(" ", mfd.GetComponentsInChildren<TMP_Text>().Select(t => t.text))
                        : string.Empty;
                    var flightText = integratedDisplay ? allMfdText : DisplayText(flight);
                    var statusText = integratedDisplay ? allMfdText : DisplayText(board.Find(Bindings.StatusReadout).GetComponent<TextMesh>());
                    if (!flightText.Contains(integratedDisplay ? "km/h" : "RPM") || !statusText.Contains("DOWN"))
                        throw new InvalidOperationException("The live cockpit readouts were missing or did not show gear down.");
                    Logger.LogInfo($"Cockpit parked telemetry: speed={plane.speed:F2} m/s, altitude={plane.transform.GlobalPosition().y:F1} m, agl={plane.radarAlt:F1} m, throttle={plane.GetInputs().throttle:F2}, fuel={plane.GetFuelLevel():F3}; flight=[{flightText.Replace('\n', '|')}], status=[{statusText.Replace('\n', '|')}].");
                    Logger.LogInfo($"Cockpit fit: camera={plane.transform.InverseTransformPoint(CameraStateManager.i.transform.position):F3}, " +
                        $"board={plane.transform.InverseTransformPoint(board.position):F3}, text size={flight.GetComponent<Renderer>().bounds.size:F3}.");
                    cockpitLook = new Vector2(4f, -35f);
                    yield return null;
                    Capture("cockpit-left");
                    yield return new WaitForEndOfFrame();
                    cockpitLook = new Vector2(4f, 35f);
                    yield return null;
                    Capture("cockpit-right");
                    yield return new WaitForEndOfFrame();
                    cockpitLook = Vector2.zero;
                    if (plane.pilots == null || plane.pilots.Length != 2)
                        throw new InvalidOperationException($"Expected 2 tandem pilots on Wyvern, found {plane.pilots?.Length ?? 0}.");
                    for (var pIdx = 0; pIdx < plane.pilots.Length; pIdx++)
                    {
                        var p = plane.pilots[pIdx];
                        var smr = (SkinnedMeshRenderer)AccessTools.Field(typeof(Pilot), "skinnedMeshRenderer").GetValue(p);
                        if (smr == null || smr.sharedMesh == null || smr.sharedMaterial == null)
                            throw new InvalidOperationException($"Pilot[{pIdx}] missing SkinnedMeshRenderer/mesh/material: smr={smr}, mesh={smr?.sharedMesh}, mat={smr?.sharedMaterial}.");
                        if (smr.enabled)
                            throw new InvalidOperationException($"Pilot[{pIdx}] SkinnedMeshRenderer remained enabled in cockpit view.");
                    }

                    CameraStateManager.i.SwitchState(CameraStateManager.i.chaseState);
                    chaseTarget = new Vector3(0f, 0.72f, 6.0f);
                    chaseCapture = new Vector3(3.4f, 1.35f, 6.8f);
                    yield return null;
                    yield return null;
                    for (var pIdx = 0; pIdx < plane.pilots.Length; pIdx++)
                    {
                        var p = plane.pilots[pIdx];
                        var smr = (SkinnedMeshRenderer)AccessTools.Field(typeof(Pilot), "skinnedMeshRenderer").GetValue(p);
                        if (!smr.enabled)
                            throw new InvalidOperationException($"Pilot[{pIdx}] SkinnedMeshRenderer stayed disabled in external chase view.");
                        var b = smr.bounds;
                        var pLocal = plane.transform.InverseTransformPoint(p.transform.position);
                        var headNode = p.GetComponentsInChildren<Transform>(true).FirstOrDefault(n => n.name == "head");
                        var hLocal = headNode != null ? plane.transform.InverseTransformPoint(headNode.position) : pLocal;
                        var bMin = plane.transform.InverseTransformPoint(b.min);
                        var bMax = plane.transform.InverseTransformPoint(b.max);
                        Logger.LogInfo($"Pilot[{pIdx}] ({p.name}) fit: root={pLocal:F3}, head={hLocal:F3}, worldBoundsCenter={plane.transform.InverseTransformPoint(b.center):F3}, approxY=({bMin.y:F3}..{bMax.y:F3}).");
                    }
                    Capture("pilot-cockpit-closeup");
                    yield return new WaitForEndOfFrame();

                    ToggleCosmetic(plane, true, true);
                    yield return new WaitForSeconds(1.0f);
                    Capture("pilot-cockpit-open");
                    yield return new WaitForEndOfFrame();
                    chaseCapture = new Vector3(3.6f, 0.82f, 7.02f);
                    yield return null;
                    Capture("pilot-cockpit-sill");
                    yield return new WaitForEndOfFrame();

                    ToggleCosmetic(plane, true, true);
                    yield return new WaitForSeconds(1.0f);
                    chaseCapture = Vector3.zero;
                    chaseTarget = Vector3.zero;
                    CameraStateManager.i.SwitchState(CameraStateManager.i.cockpitState);
                    yield return null;
                }
            }
            else if (checkPresentation)
                throw new InvalidOperationException("The candidate has no cockpit control board.");
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("X02S_PROBE_SPAWN_ONLY")))
            {
                yield return new WaitForEndOfFrame();
                yield return null;
                if (checkPresentation)
                    Logger.LogInfo("Spawn presentation captured: cockpit, control board and exterior views.");
                yield break;
            }
            if (wheels.Length != 3 || wheels.Any(wheel => wheel == null || !wheel.WeightOnWheel(0.02f)))
                throw new InvalidOperationException("The three wheels did not settle on the surface.");
            if (engines.Length == 0 || engines.Any(engine => engine == null || engine.engineFire || engine.damageFactor < 0.99f))
                throw new InvalidOperationException("The engines did not survive the spawn intact.");
            var initialHealth = plane.partLookup.Where(part => part != null).ToDictionary(part => part, part => part.hitPoints);
            if (rollProbe)
            {
                // Game 0.34.6 UnitPart.Awake sets hitPoints to 100 for every part.
                if (initialHealth.Count == 0)
                    throw new InvalidOperationException("Roll probe invalid: no airframe parts registered.");

                var fragmented = AccessTools.Field(typeof(UnitPart), "fragmented");
                foreach (var pair in initialHealth)
                {
                    if (pair.Value < 99.999f || pair.Key.IsDetached() || (bool)fragmented.GetValue(pair.Key))
                        throw new InvalidOperationException($"Roll probe invalid: damaged or detached part {pair.Key.name}, health={pair.Value:F3}.");
                }
                Logger.LogInfo($"Roll airframe health is full: {initialHealth.Count} registered parts at 100 HP and attached.");
            }
            if (weaponsOnly)
            {
                foreach (var step in CheckWeaponsAndRailgun(plane))
                    yield return step;
                yield break;
            }
            if (damageAndLivery)
            {
                foreach (var step in CheckDamageAndLivery(plane))
                    yield return step;
                yield break;
            }
            if (damageZones)
            {
                foreach (var step in CheckDamageZones(plane))
                    yield return step;
                yield break;
            }
            if (tailstrikeOnly)
            {
                foreach (var step in CheckTailstrikeClearance(plane, initialHealth))
                    yield return step;
                yield break;
            }
            if (gearDoorsOnly)
            {
                foreach (var step in CheckGearDoorAnimation(plane))
                    yield return step;
                yield break;
            }
            if (wingStress)
            {
                foreach (var step in CheckWingStressAndFolding(plane))
                    yield return step;
                yield break;
            }
            if (surfacesOnly)
            {
                foreach (var step in CheckControlSurfaceAnimations(plane))
                    yield return step;
                yield break;
            }
            if (kulbitOnly)
            {
                foreach (var step in CheckKulbitManeuver(plane))
                    yield return step;
                yield break;
            }
            if (burnerGlowOnly)
            {
                var burnerPilot = plane.pilots[0];
                burnerPilot.SwitchState(burnerPilot.playerState);
                driven = plane;
                brake = 0f;
                throttle = 0.82f;
                foreach (var step in ResetRollPose(plane, 180f))
                    yield return step;
                plane.SetGear(false);
                CameraStateManager.i.SwitchState(CameraStateManager.i.chaseState);
                var spoolDeadline = Time.realtimeSinceStartup + 20f;
                while (engines.Any(e => e == null || e.GetRPMRatio() < 0.72f))
                {
                    CheckDeadline(spoolDeadline, $"Engines did not spool up for burner glow check: rpm=({string.Join(",", engines.Select(e => e == null ? "null" : e.GetRPMRatio().ToString("F2")))}).");
                    DismissPause();
                    yield return null;
                }
                foreach (var step in CheckPresentation(plane, burnerPilot, enginesOnly: true))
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

            var pilot = plane.pilots[0];
            if (airborneLoadout == "EML" || airborneLoadout == "stock")
            {
                pilot.SwitchState(pilot.playerState);
                driven = plane;
                throttle = 0.85f;
                foreach (var step in ResetRollPose(plane, 180f))
                    yield return step;
                plane.SetGear(false);
                foreach (var step in WaitForFlight(plane, pilot, "Weapon test gear retraction", 20f,
                    () => plane.gearState == LandingGear.GearState.LockedRetracted && !OnWheels(wheels)))
                    yield return step;
                foreach (var step in CheckAirborneLoadout(plane, pilot, airborneLoadout))
                    yield return step;
                yield break;
            }
            if (rollProbe)
            {
                // The matched experiment starts airborne; AI routing is irrelevant to it
                // and an empty-loadout AI may stop and leave before reaching a runway.
                pilot.SwitchState(pilot.playerState);
                driven = plane;
                throttle = 1f;
                foreach (var step in ResetRollPose(plane, 180f))
                    yield return step;
                plane.SetGear(false);
                Logger.LogInfo("Roll setup: verified airborne reset; retracting gear and stabilizing engines before phase resets.");
                foreach (var step in WaitForFlight(plane, pilot, "Roll setup gear retraction", 20f,
                    () => plane.gearState == LandingGear.GearState.LockedRetracted && !OnWheels(wheels)))
                    yield return step;
                yield return new WaitForSeconds(5f);
                if (initialHealth.Any(e => e.Key == null || e.Key.hitPoints < e.Value - 0.001f))
                    throw new InvalidOperationException("Roll probe invalid: airframe health changed during airborne setup.");
                foreach (var step in MeasureNeutralRoll(plane, pilot))
                    yield return step;
                yield break;
            }

            // Use the stock taxi/routing and flight controllers on the same local aircraft.
            driven = null;
            AccessTools.DeclaredMethod(typeof(Pilot), "SetStartingAiState").Invoke(pilot, null);
            CameraStateManager.i.SwitchState(CameraStateManager.i.chaseState);
            foreach (var step in WaitForFlight(plane, pilot, "Takeoff", 150f,
                () => plane.radarAlt > 20f && plane.speed > 45f && !OnWheels(wheels)))
                yield return step;
            Capture("takeoff");
            if (checkPresentation)
            {
                foreach (var step in CheckPresentation(plane, pilot))
                    yield return step;
                yield break;
            }

            plane.SetGear(false);
            foreach (var step in WaitForFlight(plane, pilot, "Gear retraction", 12f,
                () => plane.gearState == LandingGear.GearState.LockedRetracted && !OnWheels(wheels)))
                yield return step;
            LogGear(plane, false);
            Capture("gear-up");
            if (!string.IsNullOrEmpty(airborneLoadout))
            {
                foreach (var step in CheckAirborneLoadout(plane, pilot, airborneLoadout))
                    yield return step;
                yield break;
            }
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
            if (method == null)
            {
                var trav = Traverse.Create(motion);
                if (!isCanopy)
                {
                    var currentlyFolded = trav.Property<bool>("DesiredWingFold").Value;
                    var desired = currentlyFolded ? 1f : 0f;
                    trav.Field("manualWingOverride").SetValue(desired < 0.5f);
                    trav.Field("manualWingTarget").SetValue(desired);
                    trav.Method("SetHealthyWingTargets", desired, desired < 0.5f ? "probe fold" : "probe spread").GetValue();
                    if (!expected)
                        throw new InvalidOperationException("Unexpected wing fold toggle expectation=false.");
                    return;
                }
                var ct = Traverse.Create(trav.Field("canopy").GetValue());
                var cur = ct.Field<float>("target").Value;
                ct.Field("target").SetValue(cur < 0.5f ? 1f : 0f);
                if (!expected)
                    throw new InvalidOperationException("Unexpected canopy toggle expectation=false.");
                return;
            }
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
            if (CosmeticParts[part] == "PortElevon_52" || CosmeticParts[part] == "StarElevon_49" ||
                CosmeticParts[part] == "PortCanardTip_54" || CosmeticParts[part] == "StarCanardTip_57")
                return Vector3.Angle(Quaternion.Inverse(before[part]) * Vector3.right, Quaternion.Inverse(after[part]) * Vector3.right);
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

        private Loadout BuildEmptyLoadout(AircraftDefinition definition)
        {
            var manager = definition.unitPrefab.GetComponentInChildren<WeaponManager>(true)
                ?? throw new InvalidOperationException("Roll loadout requires a weapon manager.");
            var loadout = new Loadout();
            foreach (var set in manager.hardpointSets)
                loadout.mounts.Add(Loadout.Mount.Empty);
            Logger.LogInfo($"Roll loadout: explicitly cleared {loadout.mounts.Count} hardpoint sets.");
            return loadout;
        }

        private static bool IsExternal(FuelTank t) => t.GetType().Name == "AryxDropTankFuelTank" && t.GetCapacity() > 0f;

        private static bool IsTank(WeaponMount mount) =>
            mount.prefab != null && mount.prefab.GetComponentsInChildren<MountedMissile>(true)
                .Any(w => w != null && w.GetType().FullName == "AryxWeaponryExpansion.AryxDropTank");

        private static Loadout BuildWeaponsLoadout(AircraftDefinition definition, bool stockBays = false, bool externalPylons = false, bool tanks = false)
        {
            var manager = definition.unitPrefab.GetComponentInChildren<WeaponManager>(true);
            var loadout = new Loadout();
            foreach (var set in manager.hardpointSets)
            {
                WeaponMount chosen = null;
                if (set.name == "Internal Cannon")
                    chosen = set.weaponOptions.FirstOrDefault(option => option != null);
                else if (set.name == "Main Weapon Bay")
                    chosen = set.weaponOptions.Single(option => option != null &&
                        option.jsonKey == (stockBays ? Bindings.MainBayMountPrefix + "AAM1_internalx3" : Bindings.RailgunMountKey));
                else if ((stockBays || externalPylons) &&
                         (set.name == Bindings.LeftSideBaySet || set.name == Bindings.RightSideBaySet))
                    chosen = set.weaponOptions.Single(option => option != null && option.jsonKey == "AAM3_single_internal");
                else if (externalPylons && set.name == "Inner Wing Pylons")
                    chosen = set.weaponOptions.Single(option => option != null && option.jsonKey == "bomb_250_glide_double");
                else if (externalPylons && set.name == "Outer Wing Pylons")
                    chosen = tanks ? (set.weaponOptions.FirstOrDefault(o => o != null && o.jsonKey == "Aryx_DropTank450") ?? set.weaponOptions.First(o => o != null && IsTank(o))) : set.weaponOptions.Single(option => option != null && option.jsonKey == "AAM1_single");
                else if (set.name == "Tail Hook")
                    chosen = set.weaponOptions.FirstOrDefault(option => option != null && option.tailHook);
                loadout.mounts.Add(Loadout.Mount.FromWeaponMountSafe(chosen));
            }
            return loadout;
        }

        private static readonly System.Reflection.FieldInfo CockpitCamRenderField =
            AccessTools.Field(typeof(CameraStateManager), "cockpitCamRender");

        private static void AimCockpitCapture(CameraStateManager __0)
        {
            if (cockpitTargetWorld.HasValue)
            {
                var up = observed != null ? observed.transform.up : Vector3.up;
                __0.transform.rotation = Quaternion.LookRotation(cockpitTargetWorld.Value - __0.transform.position, up);
            }
            else if (cockpitLook != Vector2.zero)
            {
                __0.transform.localRotation = Quaternion.Euler(cockpitLook.x, cockpitLook.y, 0f);
            }
            if (cockpitFov > 0f)
            {
                if (Camera.main != null)
                    Camera.main.fieldOfView = cockpitFov;
                var cockpitCam = CockpitCamRenderField?.GetValue(__0) as Camera;
                if (cockpitCam != null)
                    cockpitCam.fieldOfView = cockpitFov;
            }
        }

        private IEnumerable<object> CheckAlarmLights(Aircraft plane, Transform board)
        {
            if (board == null)
                throw new InvalidOperationException("Missing WyvernCockpitBoard.");
            var leftNode = board.Find(Bindings.AlarmLampsLeft)
                ?? throw new InvalidOperationException("Missing " + Bindings.AlarmLampsLeft + ".");
            var rightNode = board.Find(Bindings.AlarmBarRight)
                ?? throw new InvalidOperationException("Missing " + Bindings.AlarmBarRight + ".");
            var leftRenderer = leftNode.GetComponent<Renderer>()
                ?? throw new InvalidOperationException(Bindings.AlarmLampsLeft + " missing Renderer.");
            var rightRenderer = rightNode.GetComponent<Renderer>()
                ?? throw new InvalidOperationException(Bindings.AlarmBarRight + " missing Renderer.");
            var lights = plane.cockpitWarningLights;
            if (lights == null) lights = plane.GetComponentInChildren<CockpitWarningLights>(true);
            if (lights == null && plane.cockpit != null) lights = plane.cockpit.GetComponentInChildren<CockpitWarningLights>(true);
            if (lights == null)
                throw new InvalidOperationException("Missing CockpitWarningLights on local aircraft.");

            var lightRenderersField = AccessTools.Field(typeof(CockpitWarningLights), "lightRenderers");
            var knownMissilesField = AccessTools.Field(typeof(CockpitWarningLights), "knownMissiles");
            var missileWarningField = AccessTools.Field(typeof(CockpitWarningLights), "missileWarning");

            var bound = lightRenderersField.GetValue(lights) as Renderer[];
            if (bound == null || !bound.Contains(leftRenderer) || !bound.Contains(rightRenderer))
                throw new InvalidOperationException($"CockpitWarningLights.lightRenderers does not contain both alarm lamp renderers (count={bound?.Length ?? 0}).");
            if (leftRenderer.enabled || rightRenderer.enabled)
                throw new InvalidOperationException($"Alarm lamps started enabled without missile warning (left={leftRenderer.enabled}, right={rightRenderer.enabled}).");

            var knownMissiles = knownMissilesField.GetValue(lights) as List<Missile>
                ?? throw new InvalidOperationException("CockpitWarningLights.knownMissiles was null.");
            var missileWarning = missileWarningField.GetValue(lights) as MissileWarning;
            var prevLightsEnabled = lights.enabled;
            var prevMwEnabled = missileWarning != null && missileWarning.enabled;

            Logger.LogInfo($"Alarm lights initial: lightsEnabled={prevLightsEnabled}, mwEnabled={prevMwEnabled}, knownCount={knownMissiles.Count}, " +
                $"leftMat={leftRenderer.sharedMaterial?.name ?? "null"}, rightMat={rightRenderer.sharedMaterial?.name ?? "null"}, " +
                $"leftShader={leftRenderer.sharedMaterial?.shader?.name ?? "null"}.");

            var glowRenderer = board.Find(Bindings.Ac7CockpitRoot)?.Find("WyvernAc7CockpitGlow")?.GetComponent<Renderer>();
            if (glowRenderer == null || glowRenderer.sharedMaterial?.name != "WyvernAc7CockpitGlowMat" ||
                glowRenderer.sharedMaterial.GetTexture("_EmissionMap")?.name != "WyvernAc7Cockpit_E_Backlit" ||
                !glowRenderer.sharedMaterial.IsKeywordEnabled("_EMISSION"))
                throw new InvalidOperationException($"Expected WyvernAc7CockpitGlowMat / WyvernAc7Cockpit_E_Backlit with _EMISSION, got {glowRenderer?.sharedMaterial?.name ?? "null"} / {glowRenderer?.sharedMaterial?.GetTexture("_EmissionMap")?.name ?? "null"} (em={glowRenderer?.sharedMaterial?.IsKeywordEnabled("_EMISSION")}).");

            var scopeRenderer = board.Find("tacScreen")?.GetComponent<Renderer>();
            var mfdFaceRenderer = board.Find(Bindings.IntegratedMfd)?.Find("WyvernMfdFace")?.GetComponent<Renderer>();
            if (scopeRenderer == null || scopeRenderer.sharedMaterial == null ||
                scopeRenderer.sharedMaterial.name != "WyvernReflectiveTacScreen" ||
                scopeRenderer.sharedMaterial.GetFloat("_Surface") <= 0.5f ||
                !Mathf.Approximately(scopeRenderer.sharedMaterial.GetFloat("_DstBlend"), (float)UnityEngine.Rendering.BlendMode.One) ||
                scopeRenderer.receiveShadows)
                throw new InvalidOperationException($"Additive tacScreen mismatch: mat={scopeRenderer?.sharedMaterial?.name ?? "null"}, " +
                    $"surface={scopeRenderer?.sharedMaterial?.GetFloat("_Surface")}, " +
                    $"dstBlend={scopeRenderer?.sharedMaterial?.GetFloat("_DstBlend")}, " +
                    $"recvShadows={scopeRenderer?.receiveShadows}.");
            Logger.LogInfo($"Cockpit backlight & radar verified: glowMat={glowRenderer.sharedMaterial.name}, " +
                $"tacMat={scopeRenderer.sharedMaterial.name}, tacSurface={scopeRenderer.sharedMaterial.GetFloat("_Surface"):F0}, " +
                $"tacLayer={scopeRenderer.gameObject.layer}({LayerMask.LayerToName(scopeRenderer.gameObject.layer)}), " +
                $"mfdFaceLayer={mfdFaceRenderer?.gameObject.layer ?? -1}({(mfdFaceRenderer != null ? LayerMask.LayerToName(mfdFaceRenderer.gameObject.layer) : "null")}).");

            var hud = FindObjectOfType<FlightHud>();
            var flightCanvas = hud == null ? null : (Canvas)AccessTools.Field(typeof(FlightHud), "canvas").GetValue(hud);
            var canvases = new[] { flightCanvas, GameplayUI.i?.gameplayCanvas }
                .Where(c => c != null && c.enabled).Distinct().ToArray();
            var prevFov = Camera.main != null ? Camera.main.fieldOfView : 60f;
            var cockpitCam = CameraStateManager.i != null ? CockpitCamRenderField?.GetValue(CameraStateManager.i) as Camera : null;
            var prevCockpitFov = cockpitCam != null ? cockpitCam.fieldOfView : prevFov;
            var fullTarget = board.TransformPoint(new Vector3(0.0f, 0.185f, -0.060f));
            var mfdTarget = board.TransformPoint(new Vector3(0.0f, 0.01f, -0.01f));
            var leftTarget = board.TransformPoint(new Vector3(-0.1844f, 0.1827f, -0.0607f));
            var rightTarget = board.TransformPoint(new Vector3(0.18996f, 0.17937f, -0.05817f));

            try
            {
                foreach (var c in canvases) c.enabled = false;
                cockpitLook = Vector2.zero;
                cockpitTargetWorld = fullTarget;
                cockpitFov = 38f;
                yield return null;
                yield return null;
                Capture("alarm-off-full");
                yield return new WaitForEndOfFrame();

                cockpitTargetWorld = mfdTarget;
                cockpitFov = 38f;
                yield return null;
                yield return null;
                Capture("alarm-off-mfd");
                yield return new WaitForEndOfFrame();

                if (missileWarning != null) missileWarning.enabled = false;
                knownMissiles.Add(null);
                lights.enabled = true;

                var onCount = 0;
                var offCount = 0;
                var transitions = 0;
                bool? prevState = null;
                var pollEnd = Time.realtimeSinceStartup + 2.0f;
                while (Time.realtimeSinceStartup < pollEnd)
                {
                    if (leftRenderer.enabled != rightRenderer.enabled)
                        throw new InvalidOperationException($"Alarm lamps desynced: left={leftRenderer.enabled}, right={rightRenderer.enabled}.");
                    var on = leftRenderer.enabled;
                    if (on) onCount++; else offCount++;
                    if (prevState.HasValue && prevState.Value != on) transitions++;
                    prevState = on;
                    yield return null;
                }
                if (onCount == 0 || offCount == 0 || transitions < 2)
                    throw new InvalidOperationException($"Alarm lamps did not blink properly (on={onCount}, off={offCount}, transitions={transitions}).");

                IEnumerable<object> CaptureWhenOn(string name, Vector3 target, float fov)
                {
                    cockpitTargetWorld = target;
                    cockpitFov = fov;
                    yield return null;
                    var waitEnd = Time.realtimeSinceStartup + 3.0f;
                    while (Time.realtimeSinceStartup < waitEnd)
                    {
                        if (leftRenderer.enabled && rightRenderer.enabled && Mathf.Sin(Time.timeSinceLevelLoad * 20f) > 0.35f)
                        {
                            Capture(name);
                            yield return new WaitForEndOfFrame();
                            yield break;
                        }
                        yield return null;
                    }
                    throw new InvalidOperationException($"Timed out waiting for ON pulse to capture {name}.");
                }

                foreach (var step in CaptureWhenOn("alarm-on-full", fullTarget, 38f)) yield return step;
                foreach (var step in CaptureWhenOn("alarm-on-left", leftTarget, 14f)) yield return step;
                foreach (var step in CaptureWhenOn("alarm-on-right", rightTarget, 14f)) yield return step;

                knownMissiles.Clear();
                if (missileWarning != null) missileWarning.enabled = prevMwEnabled;
                yield return null;
                yield return null;
                if (leftRenderer.enabled || rightRenderer.enabled)
                    throw new InvalidOperationException($"Alarm lamps did not turn off after clearing knownMissiles (left={leftRenderer.enabled}, right={rightRenderer.enabled}).");

                Logger.LogInfo($"Alarm lights verified: leftMat={leftRenderer.sharedMaterial?.name ?? "null"} transitions={transitions} onFrames={onCount} offFrames={offCount} offVerified=True");
            }
            finally
            {
                knownMissiles.Clear();
                if (missileWarning != null) missileWarning.enabled = prevMwEnabled;
                lights.enabled = prevLightsEnabled;
                cockpitTargetWorld = null;
                cockpitFov = 0f;
                cockpitLook = Vector2.zero;
                if (Camera.main != null) Camera.main.fieldOfView = prevFov;
                if (cockpitCam != null) cockpitCam.fieldOfView = prevCockpitFov;
                foreach (var c in canvases) c.enabled = true;
            }
        }

        private static void AimChaseCapture(CameraStateManager __0)
        {
            if (chaseCapture == Vector3.zero || observed == null)
                return;
            var aircraft = observed.transform;
            var position = aircraft.TransformPoint(chaseCapture);
            var target = aircraft.TransformPoint(chaseTarget == Vector3.zero ? new Vector3(0f, 0.5f, -6f) : chaseTarget);
            __0.transform.SetPositionAndRotation(position, Quaternion.LookRotation(target - position, aircraft.up));
        }

        private void SampleAirborneBoardDrift(Aircraft plane, ref float maxBoardPosDrift, ref float maxBoardRotDrift,
            ref float maxCockpitDrift, ref int samples)
        {
            if (!hasBoardRef || boardTransform == null || plane == null)
                return;
            var pos = plane.transform.InverseTransformPoint(boardTransform.position);
            var rot = Quaternion.Inverse(plane.transform.rotation) * boardTransform.rotation;
            maxBoardPosDrift = Mathf.Max(maxBoardPosDrift, Vector3.Distance(boardRefPos, pos));
            maxBoardRotDrift = Mathf.Max(maxBoardRotDrift, Quaternion.Angle(boardRefRot, rot));
            if (plane.cockpit != null)
            {
                var cockpitPos = plane.transform.InverseTransformPoint(plane.cockpit.transform.position);
                maxCockpitDrift = Mathf.Max(maxCockpitDrift, Vector3.Distance(cockpitRefPos, cockpitPos));
            }
            samples++;
        }

        private static string DisplayText(Component display) =>
            display is TMP_Text tmp ? tmp.text : (display as TextMesh)?.text ?? string.Empty;

        private IEnumerable<object> CaptureIntegratedDisplay(Aircraft plane, Transform board)
        {
            var radar = board.Find("tacScreen").GetComponent<MeshRenderer>();
            var flight = board.Find(Bindings.FlightReadout).GetComponentInChildren<TMP_Text>();
            var throttle = board.Find(Bindings.ThrottleReadout).GetComponentInChildren<TMP_Text>();
            if (!radar.enabled || flight == null || !flight.text.Contains("km/h") || throttle == null || throttle.text != "0%")
                throw new InvalidOperationException("The live cockpit radar or parked flight data did not bind.");

            var hud = FindObjectOfType<FlightHud>();
            var flightCanvas = hud == null ? null : (Canvas)AccessTools.Field(typeof(FlightHud), "canvas").GetValue(hud);
            var canvases = new[] { flightCanvas, GameplayUI.i.gameplayCanvas }
                .Where(canvas => canvas != null && canvas.enabled).Distinct().ToArray();
            foreach (var canvas in canvases)
                canvas.enabled = false;
            cockpitLook = new Vector2(34f, 0f);
            yield return new WaitForSeconds(0.5f);
            Capture("control-board-mfd");
            yield return new WaitForEndOfFrame();

            cockpitLook = Vector2.zero;
            CameraStateManager.i.SwitchState(CameraStateManager.i.chaseState);
            chaseTarget = new Vector3(0f, 0.6f, 1f);
            chaseCapture = new Vector3(15f, 6f, 16f);
            yield return new WaitForSeconds(0.5f);
            var exterior = FindNode(plane, Bindings.VisualRoot).GetComponentsInChildren<MeshRenderer>()
                .Where(renderer => renderer.sharedMaterial != null &&
                    renderer.sharedMaterial.name.StartsWith("mat_Wyvern_ext", StringComparison.Ordinal))
                .ToArray();
            if (!exterior.Any(renderer => renderer.enabled && renderer.GetComponent<MeshFilter>()?.sharedMesh != null &&
                renderer.sharedMaterial.shader.name == "Universal Render Pipeline/Lit"))
                throw new InvalidOperationException("The exterior airframe has no active URP Lit mesh renderer.");
            Capture("airframe");
            yield return new WaitForEndOfFrame();
            yield return null;
            foreach (var canvas in canvases)
                canvas.enabled = true;
            Logger.LogInfo($"Spawn presentation captured: cockpit and exterior ({exterior.Length} exterior renderers).");
        }

        private IEnumerable<object> CheckPresentation(Aircraft plane, Pilot pilot, bool enginesOnly = false)
        {
            var left = FindNode(plane, Bindings.BurnerRing + "L");
            var right = FindNode(plane, Bindings.BurnerRing + "R");
            void CheckGeometry()
            {
                if (left.GetComponent<Renderer>()?.enabled == true || right.GetComponent<Renderer>()?.enabled == true)
                    throw new InvalidOperationException("Artificial afterburner geometry enabled.");
            }
            CheckGeometry();
            var hazeL = left.transform.Find("heat_haze_L");
            var hazeR = right.transform.Find("heat_haze_R");
            if (hazeL == null || hazeR == null || hazeL.localPosition.z > -1.0f || hazeR.localPosition.z > -1.0f)
                throw new InvalidOperationException($"Heat haze was not shifted aft of the nozzles: L={hazeL?.localPosition}, R={hazeR?.localPosition}.");
            var leftFan = FindNode(plane, "Portfan_mat_Wyvern_Engine_0").GetComponent<Renderer>();
            var rightFan = FindNode(plane, "Starfan_mat_Wyvern_Engine_0").GetComponent<Renderer>();
            var leftLiner = FindNode(plane, "PortengineInner_mat_Wyvern_Engine_0").GetComponent<Renderer>();
            var rightLiner = FindNode(plane, "StarengineInner_mat_Wyvern_Engine_0").GetComponent<Renderer>();
            var fanBlock = new MaterialPropertyBlock();
            float FanEmissionR(Renderer r)
            {
                fanBlock.Clear();
                r.GetPropertyBlock(fanBlock);
                return fanBlock.GetColor("_EmissionColor").r;
            }
            var leftPlume = plane.GetComponentsInChildren<Transform>(true)
                .FirstOrDefault(node => node.name == Bindings.BurnerPlume + "L")?.GetComponent<Renderer>();
            var leftEngine = engines.Single(engine => engine.name == "engine_L");
            var rightEngine = engines.Single(engine => engine.name == "engine_R");
            var ejectionAnchor = FindNode(plane, Bindings.EjectionOrigin);
            var maxBoardPosDrift = 0f;
            var maxBoardRotDrift = 0f;
            var maxCockpitDrift = 0f;
            var driftSamples = 0;
            pilot.SwitchState(pilot.playerState);
            driven = plane;
            throttle = 0.82f;
            brake = 0f;
            chaseCapture = new Vector3(0f, 1.1f, -19f);
            var deadline = Time.realtimeSinceStartup + 5f;
            while (FanEmissionR(leftFan) > 0.60f || FanEmissionR(rightFan) > 0.60f)
            {
                CheckDeadline(deadline, "Engine heat did not settle to dry power.");
                SampleAirborneBoardDrift(plane, ref maxBoardPosDrift, ref maxBoardRotDrift, ref maxCockpitDrift, ref driftSamples);
                yield return null;
            }
            yield return new WaitForSeconds(1.8f);
            CheckGeometry();
            var dryFanL = FanEmissionR(leftFan);
            var dryFanR = FanEmissionR(rightFan);
            var dryLinerL = FanEmissionR(leftLiner);
            var dryLinerR = FanEmissionR(rightLiner);
            Logger.LogInfo($"Dry-power glow: rpm=({leftEngine.GetRPMRatio():F2},{rightEngine.GetRPMRatio():F2}), fanR=({dryFanL:F3},{dryFanR:F3}), linerR=({dryLinerL:F3},{dryLinerR:F3}).");
            if (dryFanL < 0.25f || dryFanL > 0.60f || dryFanR < 0.25f || dryFanR > 0.60f)
                throw new InvalidOperationException($"Dry-power fan emission out of range [0.25, 0.60]: L={dryFanL:F3}, R={dryFanR:F3}.");
            if (dryLinerL < 0.08f || dryLinerL > 0.30f || dryLinerR < 0.08f || dryLinerR > 0.30f)
                throw new InvalidOperationException($"Dry-power liner emission out of range [0.08, 0.30]: L={dryLinerL:F3}, R={dryLinerR:F3}.");
            Capture("dry-power");
            yield return new WaitForEndOfFrame();
            chaseTarget = new Vector3(0f, 0.45f, -8.8f);
            chaseCapture = new Vector3(2.8f, -0.55f, -13.2f);
            SampleAirborneBoardDrift(plane, ref maxBoardPosDrift, ref maxBoardRotDrift, ref maxCockpitDrift, ref driftSamples);
            yield return null;
            yield return null;
            yield return new WaitForEndOfFrame();
            Capture("dry-power-closeup");
            yield return new WaitForEndOfFrame();
            chaseTarget = Vector3.zero;
            chaseCapture = new Vector3(0f, 1.1f, -19f);

            throttle = 1f;
            deadline = Time.realtimeSinceStartup + 7f;
            while (FanEmissionR(leftFan) < 2f || FanEmissionR(rightFan) < 2f)
            {
                CheckDeadline(deadline, "Both engines did not light at full throttle.");
                SampleAirborneBoardDrift(plane, ref maxBoardPosDrift, ref maxBoardRotDrift, ref maxCockpitDrift, ref driftSamples);
                yield return null;
            }
            var waitUntil = Time.time + 0.5f;
            while (Time.time < waitUntil)
            {
                SampleAirborneBoardDrift(plane, ref maxBoardPosDrift, ref maxBoardRotDrift, ref maxCockpitDrift, ref driftSamples);
                yield return null;
            }
            if (FanEmissionR(leftFan) <= 0.5f || FanEmissionR(rightFan) <= 0.5f)
                throw new InvalidOperationException($"Engine core emissive did not ignite at full throttle: L={FanEmissionR(leftFan):F3}, R={FanEmissionR(rightFan):F3}.");
            if (FanEmissionR(leftFan) <= dryFanL * 6.0f || FanEmissionR(rightFan) <= dryFanR * 6.0f)
                throw new InvalidOperationException($"Afterburner fan emission not sufficiently above dry glow: ab=({FanEmissionR(leftFan):F3},{FanEmissionR(rightFan):F3}), dry=({dryFanL:F3},{dryFanR:F3}).");
            CheckGeometry();
            Logger.LogInfo($"Engine surface: {leftFan.sharedMaterial.name}, shader={leftFan.sharedMaterial.shader.name}, keywords={string.Join(",", leftFan.sharedMaterial.shaderKeywords)}, emission map={leftFan.sharedMaterial.GetTexture("_EmissionMap")?.name}, fan={FanEmissionR(leftFan)}, active={leftFan.enabled && !leftFan.forceRenderingOff}, depth={Vector3.Distance(leftFan.bounds.center, left.position)}.");
            Capture("both-afterburners");
            var board = FindNode(plane, Bindings.CockpitBoard);
            var flightReadout = board.Find(Bindings.FlightReadout);
            var flightText = DisplayText(flightReadout.GetComponentInChildren<TMP_Text>() ?? (Component)flightReadout.GetComponent<TextMesh>());
            Logger.LogInfo($"Cockpit full-throttle telemetry: speed={plane.speed:F2} m/s, altitude={plane.transform.GlobalPosition().y:F1} m, agl={plane.radarAlt:F1} m, throttle={plane.GetInputs().throttle:F2}, fuel={plane.GetFuelLevel():F3}; flight=[{flightText.Replace('\n', '|')}].");
            yield return new WaitForEndOfFrame();
            chaseCapture = new Vector3(5.2f, 1.5f, -18f);
            SampleAirborneBoardDrift(plane, ref maxBoardPosDrift, ref maxBoardRotDrift, ref maxCockpitDrift, ref driftSamples);
            yield return null;
            Capture("afterburner-rear-quarter");
            yield return new WaitForEndOfFrame();
            chaseTarget = new Vector3(0f, 0.45f, -8.8f);
            chaseCapture = new Vector3(2.8f, -0.55f, -13.2f);
            SampleAirborneBoardDrift(plane, ref maxBoardPosDrift, ref maxBoardRotDrift, ref maxCockpitDrift, ref driftSamples);
            yield return null;
            yield return null;
            Capture("afterburner-closeup");
            yield return new WaitForEndOfFrame();
            chaseTarget = Vector3.zero;
            chaseCapture = new Vector3(5.2f, 1.5f, -18f);

            AccessTools.DeclaredMethod(typeof(Turbojet), "KillEngine").Invoke(leftEngine, null);
            waitUntil = Time.time + 0.75f;
            while (Time.time < waitUntil)
            {
                SampleAirborneBoardDrift(plane, ref maxBoardPosDrift, ref maxBoardRotDrift, ref maxCockpitDrift, ref driftSamples);
                yield return null;
            }
            if ((leftPlume != null && !leftPlume.forceRenderingOff) ||
                FanEmissionR(leftFan) > 0.01f || FanEmissionR(rightFan) <= 0.5f)
                throw new InvalidOperationException($"Burners after left engine shutdown: left plume masked={leftPlume?.forceRenderingOff}, fanEm=({FanEmissionR(leftFan):F3},{FanEmissionR(rightFan):F3}).");
            Capture("right-afterburner");

            throttle = 0f;
            deadline = Time.realtimeSinceStartup + 6f;
            while (FanEmissionR(leftFan) > 0.01f || FanEmissionR(rightFan) > 0.35f)
            {
                CheckDeadline(deadline, "Engine heat did not fade after throttle cut.");
                SampleAirborneBoardDrift(plane, ref maxBoardPosDrift, ref maxBoardRotDrift, ref maxCockpitDrift, ref driftSamples);
                yield return null;
            }
            yield return new WaitForSeconds(1.8f);
            var deadLeftFan = FanEmissionR(leftFan);
            var idleRightFan = FanEmissionR(rightFan);
            var idleRightLiner = FanEmissionR(rightLiner);
            Logger.LogInfo($"Throttle-closed glow: rpm=({leftEngine.GetRPMRatio():F2},{rightEngine.GetRPMRatio():F2}), deadLeftFanR={deadLeftFan:F3}, idleRightFanR={idleRightFan:F3}, idleRightLinerR={idleRightLiner:F3}.");
            if (deadLeftFan > 0.01f)
                throw new InvalidOperationException($"Dead left engine still glowing at throttle cut: L={deadLeftFan:F3}.");
            if (idleRightFan < 0.08f || idleRightFan > 0.35f)
                throw new InvalidOperationException($"Idling right engine fan emission out of range [0.08, 0.35]: R={idleRightFan:F3}.");
            CheckGeometry();
            Capture("throttle-closed");
            yield return new WaitForEndOfFrame();
            chaseTarget = new Vector3(0f, 0.45f, -8.8f);
            chaseCapture = new Vector3(2.8f, -0.55f, -13.2f);
            SampleAirborneBoardDrift(plane, ref maxBoardPosDrift, ref maxBoardRotDrift, ref maxCockpitDrift, ref driftSamples);
            yield return null;
            yield return null;
            yield return new WaitForEndOfFrame();
            Capture("throttle-closed-closeup");
            yield return new WaitForEndOfFrame();
            chaseTarget = Vector3.zero;
            chaseCapture = Vector3.zero;
            if (enginesOnly)
            {
                Logger.LogInfo("Deck engine check passed: dry power, both engines lit, left shutdown and throttle cut.");
                yield break;
            }
            if (driftSamples < 10 || maxBoardPosDrift >= 0.0005f || maxBoardRotDrift >= 0.01f)
                throw new InvalidOperationException($"Cockpit board airborne drift too high: maxBoardPosDrift={maxBoardPosDrift:F5}m, maxBoardRotDrift={maxBoardRotDrift:F4}deg, cockpitPartMaxDrift={maxCockpitDrift:F5}m ({driftSamples} samples).");
            Logger.LogInfo($"Cockpit board airborne stability verified: maxBoardPosDrift={maxBoardPosDrift:F5}m, maxBoardRotDrift={maxBoardRotDrift:F4}deg, cockpitPartMaxDrift={maxCockpitDrift:F5}m ({driftSamples} samples).");

            chaseTarget = new Vector3(0f, 0.8f, 3.5f);
            chaseCapture = new Vector3(6.8f, 2.8f, 1.5f);
            var seat = ejectionAnchor.GlobalPosition();
            var canopyGroup = FindNode(plane, "Canopy_18").gameObject;
            plane.StartEjectionSequence();
            deadline = Time.realtimeSinceStartup + 8f;
            while (!plane.pilots.All(item => item != null && item.ejected))
            {
                CheckDeadline(deadline, "The stock ejection sequence did not complete.");
                yield return null;
            }
            yield return new WaitForSeconds(0.15f);
            var debris = GameObject.Find("WyvernJettisonedCanopy");
            if (canopyGroup.activeInHierarchy || debris == null || debris.GetComponent<Rigidbody>() == null)
                throw new InvalidOperationException($"Airborne canopy jettison failed: airframeCanopyActive={canopyGroup.activeInHierarchy}, debris={debris}, rb={debris?.GetComponent<Rigidbody>()}.");
            if (plane.pilots.Any(item => item.gameObject.activeSelf))
                throw new InvalidOperationException("Seated pilot visuals remained active after airborne ejection.");
            CameraStateManager.i.SwitchState(CameraStateManager.i.chaseState);
            yield return null;
            Capture("ejection");
            yield return new WaitForEndOfFrame();
            chaseCapture = Vector3.zero;
            chaseTarget = Vector3.zero;
            yield return null;
            Logger.LogInfo($"Presentation verified: live control board, dry power, two burners, independent engine shutdown, throttle cut, tandem pilots, and airborne ejection near {seat}.");
        }

        // Stock initialization reparents bodies; collect the original hierarchy,
        // live ownership references and the active joint graph before moving it.
        private IEnumerable<object> ResetRollPose(Aircraft plane, float speed)
        {
            var target = new GlobalPosition(0f, 3000f, 0f).ToLocalPosition();
            var velocity = Vector3.forward * speed;
            if (plane.rb == null || !plane.LocalSim || initialized != plane)
                throw new InvalidOperationException("Roll reset requires the captured locally simulated aircraft.");
            var partField = AccessTools.Field(typeof(Pilot), "unitPart");
            var previousVelocity = AccessTools.Field(typeof(Pilot), "velocityPrev");
            if (partField == null || previousVelocity == null)
                throw new InvalidOperationException("Roll setup cannot synchronize pilot velocity history.");
            var parts = plane.partLookup.Where(part => part != null).ToArray();
            var pilotParts = plane.pilots.Where(p => p != null).Select(p => partField.GetValue(p) as UnitPart).ToArray();
            if (pilotParts.Length != plane.pilots.Length || pilotParts.Any(p => p == null || p.rb == null))
                throw new InvalidOperationException("Roll setup cannot locate every pilot part rigidbody.");
            var bodies = new HashSet<Rigidbody>();
            void Add(Rigidbody body) { if (body != null) bodies.Add(body); }
            Add(plane.rb);
            foreach (var body in spawnBodies) Add(body);
            foreach (var body in plane.GetComponentsInChildren<Rigidbody>(true)) Add(body);
            foreach (var part in parts.Concat(pilotParts))
            {
                Add(part.rb);
                foreach (var body in part.GetComponentsInChildren<Rigidbody>(true)) Add(body);
            }
            foreach (var component in wheels.Cast<Component>().Concat(engines.Cast<Component>()).Where(c => c != null))
            {
                Add(component.GetComponentInParent<Rigidbody>());
                foreach (var body in component.GetComponentsInChildren<Rigidbody>(true)) Add(body);
            }
            foreach (var collider in spawnColliders.Where(c => c != null)) Add(collider.attachedRigidbody);
            var seeded = bodies.Count;
            var foreignBodies = new HashSet<Rigidbody>(FindObjectsOfType<Aircraft>()
                .Where(other => other != null && other != plane && other.partLookup != null)
                .SelectMany(other => other.partLookup.Where(part => part != null && part.rb != null).Select(part => part.rb)));
            var joints = FindObjectsOfType<Joint>().Where(joint => joint != null).ToArray();
            bool changed;
            do
            {
                changed = false;
                foreach (var joint in joints)
                {
                    var owner = joint.GetComponent<Rigidbody>();
                    var connected = joint.connectedBody;
                    if (!bodies.Contains(owner) && (connected == null || !bodies.Contains(connected))) continue;
                    if (owner == null || connected == null)
                        throw new InvalidOperationException($"Roll reset found world-anchored joint {joint.name}; refusing an incomplete move.");
                    if (foreignBodies.Contains(owner) || foreignBodies.Contains(connected))
                        throw new InvalidOperationException($"Roll reset found joint {joint.name} connected to another aircraft.");
                    changed |= bodies.Add(owner);
                    changed |= bodies.Add(connected);
                }
            } while (changed);
            if (bodies.Overlaps(foreignBodies))
                throw new InvalidOperationException("Roll reset ownership overlaps another aircraft.");
            var connectedJoints = joints.Where(j => bodies.Contains(j.GetComponent<Rigidbody>()) ||
                (j.connectedBody != null && bodies.Contains(j.connectedBody))).ToArray();
            if (plane.rb.transform != plane.transform)
                throw new InvalidOperationException("Roll reset requires the aircraft root rigidbody on the aircraft transform.");
            // Physics poses are authoritative after free flight; interpolated transforms may lag.
            // Capture every target before touching any parent in the transform hierarchy.
            var origin = plane.rb.position;
            var delta = Quaternion.Inverse(plane.rb.rotation);
            var poses = bodies.ToDictionary(body => body, body =>
                (position: target + delta * (body.position - origin), rotation: delta * body.rotation));
            int Depth(Transform node) { var depth = 0; while (node.parent != null) { depth++; node = node.parent; } return depth; }
            // Transform writes propagate through descendants. Apply their captured world
            // poses afterwards, then sync once; mixing Rigidbody setters with a pending
            // transform sync can overwrite physics poses with propagated transform poses.
            foreach (var body in bodies.OrderBy(body => Depth(body.transform)))
                body.transform.SetPositionAndRotation(poses[body].position, poses[body].rotation);
            Physics.SyncTransforms();
            foreach (var body in bodies.Where(body => !body.isKinematic))
            {
                body.velocity = velocity;
                body.angularVelocity = Vector3.zero;
            }
            foreach (var pilot in plane.pilots)
                previousVelocity.SetValue(pilot, ((UnitPart)partField.GetValue(pilot)).rb.velocity);
            var maxPositionError = bodies.Max(body => Vector3.Distance(body.position, poses[body].position));
            var maxRotationError = bodies.Max(body => Quaternion.Angle(body.rotation, poses[body].rotation));
            var maxVelocityError = bodies.Where(body => !body.isKinematic)
                .Select(body => (body.velocity - velocity).magnitude).DefaultIfEmpty(0f).Max();
            var global = plane.transform.GlobalPosition();
            var error = (plane.transform.position - target).magnitude;
            if (Mathf.Abs(global.x) > 0.1f || Mathf.Abs(global.y - 3000f) > 0.1f || Mathf.Abs(global.z) > 0.1f ||
                error > 0.1f || maxPositionError > 0.1f || maxRotationError > 0.1f || maxVelocityError > 0.1f ||
                Quaternion.Angle(plane.transform.rotation, Quaternion.identity) > 0.1f)
            {
                var details = bodies.OrderByDescending(body => Vector3.Distance(body.position, poses[body].position))
                    .Select(body => $"{body.name}#{body.GetInstanceID()} parent={body.transform.parent?.name ?? "<none>"} expected={poses[body].position.ToString("F4")} actual={body.position.ToString("F4")} transform={body.transform.position.ToString("F4")} positionError={Vector3.Distance(body.position, poses[body].position):F4} rotationError={Quaternion.Angle(body.rotation, poses[body].rotation):F4}");
                Logger.LogError("Roll reset body diagnostics: " + string.Join("; ", details));
                throw new InvalidOperationException($"Roll reset did not synchronize assembly: global={global}, rootError={error:F3}, maxPositionError={maxPositionError:F3}, maxRotationError={maxRotationError:F3}, maxVelocityError={maxVelocityError:F3}; see body diagnostics.");
            }
            Logger.LogInfo($"Roll reset immediate: global={global}, local={plane.transform.position}, body={plane.rb.position}, velocity={plane.rb.velocity}, bodies={bodies.Count}, seeded={seeded}, jointAdded={bodies.Count - seeded}, joints={connectedJoints.Length}, parts={parts.Length}, pilotParts={pilotParts.Length}, dynamic={bodies.Count(body => !body.isKinematic)}, foreignOverlap=0, maxPositionError={maxPositionError:F4}, maxRotationError={maxRotationError:F4}, maxVelocityError={maxVelocityError:F4}.");
            Logger.LogInfo("Roll assembly bodies: " + string.Join(", ", bodies.Select(body => body.name + "#" + body.GetInstanceID() + (body.isKinematic ? ":kinematic" : ":dynamic"))));
            yield return new WaitForFixedUpdate();
            yield return null;
            global = plane.transform.GlobalPosition();
            var displacement = plane.transform.position - new GlobalPosition(0f, 3000f, 0f).ToLocalPosition();
            if (Mathf.Abs(displacement.x) > 30f || Mathf.Abs(displacement.y) > 30f ||
                displacement.z < 0.1f || displacement.z > 60f || plane.rb.velocity.magnitude < speed - 30f ||
                plane.rb.velocity.magnitude > speed + 30f || plane.pilots.Any(p => p == null || p.dead))
                throw new InvalidOperationException($"Roll reset did not survive physics: global={global}, displacement={displacement}, velocity={plane.rb.velocity}, speed={plane.speed:F1}.");
            Logger.LogInfo($"Roll reset after physics verified: global={global}, displacement={displacement}, bodyVelocity={plane.rb.velocity}, speed={plane.speed:F1}.");
        }

        private IEnumerable<object> MeasureNeutralRoll(Aircraft plane, Pilot pilot)
        {
            // Repeatable, deliberately reset initial conditions; samples after release are free flight.
            pilot.SwitchState(pilot.playerState);
            driven = plane;
            brake = 0f;
            throttle = 1f;
            var thrust = AccessTools.Field(typeof(Turbojet), "thrustRatio");
            var drag = AccessTools.Field(typeof(AeroPart), "dragArea");
            var wings = plane.GetComponentsInChildren<AeroPart>(true)
                .Where(p => p.name == "wing1_L" || p.name == "wing1_R").ToArray();
            var tips = plane.GetComponentsInChildren<Transform>(true)
                .Where(t => t.name == "PortWingtip_41" || t.name == "StarWingtip_74").ToArray();
            if (engines.Length != 2 || engines.Any(e => e == null || e.engineFire || e.damageFactor < 0.99f))
                throw new InvalidOperationException("Roll probe invalid: engine damage.");
            var motion = aircraftId == Bindings.AircraftId ? plane.GetComponent("WyvernMotion") : null;
            if (aircraftId == Bindings.AircraftId && motion == null)
                throw new InvalidOperationException("Roll probe invalid: WyvernMotion missing.");
            var track = motion == null ? null : AccessTools.Field(motion.GetType(), "wingtips").GetValue(motion);
            if (motion != null && track == null)
                throw new InvalidOperationException("Roll probe invalid: wingtip track missing.");
            var positionProperty = track == null ? null : AccessTools.Property(track.GetType(), "Position");
            float FoldPosition() => (float)positionProperty.GetValue(track);
            Logger.LogInfo("Roll probe stations: " + string.Join(", ", plane.weaponStations
                .Select(s => s == null ? "<null>" : $"#{s.Number}:{s.WeaponInfo?.shortName ?? "<none>"}:gun={s.WeaponInfo?.gun}:ammo={s.Ammo}:weapons={string.Join("|", s.Weapons.Where(w => w != null).Select(w => w.name))}")));
            var stores = plane.weaponStations.Where(s => s != null && s.WeaponInfo != null && !s.WeaponInfo.gun &&
                (s.Ammo > 0 || s.Weapons.Any(w => w != null))).ToArray();
            if (stores.Length != 0)
                throw new InvalidOperationException("Roll probe requires an empty external loadout; non-gun ammunition or instantiated stores found.");
            var phases = new[] { "before-fold", "fold", "after-fold" };
            var speeds = new[] { 180f, 230f, 180f };
            for (var phase = 0; phase < phases.Length; phase++)
            {
                if (engines.Any(e => e == null || e.engineFire || e.damageFactor < 0.99f) ||
                    Mathf.Abs(engines[0].GetRPMRatio() - engines[1].GetRPMRatio()) > 0.03f ||
                    Mathf.Abs((float)thrust.GetValue(engines[0]) - (float)thrust.GetValue(engines[1])) > 0.03f)
                    throw new InvalidOperationException($"Roll probe invalid before {phases[phase]}: engines are damaged or unequal.");
                if (track != null && (phase == 1 ? FoldPosition() < 0.99f : phase == 2 && FoldPosition() > 0.01f))
                    throw new InvalidOperationException($"Roll probe invalid before {phases[phase]}: preceding wingtip endpoint was not reached (position={FoldPosition():F3}).");
                // Reset the aircraft root to the same global point even after floating-origin shifts.
                foreach (var step in ResetRollPose(plane, speeds[phase]))
                    yield return step;
                Logger.LogInfo($"Roll phase {phases[phase]} reset verified; throttle=1 neutral controls.");
                var until = Time.time + 10f;
                var nextSample = 0f;
                var sawTransit = false;
                var reachedEndpoint = track == null;
                while (Time.time < until && plane != null && plane.rb != null)
                {
                if (pilot == null || pilot.dead || plane.pilots.Any(p => p == null || p.dead))
                    throw new InvalidOperationException($"Roll probe invalid: pilot missing or dead during {phases[phase]}.");
                if (track != null)
                {
                    var position = FoldPosition();
                    sawTransit |= position > 0.01f && position < 0.99f;
                    reachedEndpoint |= phase == 1 ? position <= 0.01f : position >= 0.99f;
                }
                if (Time.time < nextSample) { yield return null; continue; }
                nextSample = Time.time + 1f;
                var bank = Mathf.Atan2(-plane.transform.right.y, plane.transform.up.y) * Mathf.Rad2Deg;
                var rates = plane.transform.InverseTransformDirection(plane.rb.angularVelocity) * Mathf.Rad2Deg;
                var input = plane.GetInputs();
                var engineState = string.Join(",", engines.Where(e => e != null).Select(e =>
                    e.name + ":rpm=" + e.GetRPMRatio().ToString("F3") + ":thrust=" +
                    ((float)thrust.GetValue(e)).ToString("F3") + ":health=" + e.damageFactor.ToString("F3")));
                var wingState = string.Join(",", wings.Where(w => w != null).Select(w =>
                    w.name + ":drag=" + ((float)drag.GetValue(w)).ToString("F4")));
                var tipState = string.Join(",", tips.Where(t => t != null).Select(t => t.name + ":rot=" + t.localRotation.eulerAngles.ToString("F1")));
                Logger.LogInfo($"Roll sample phase={phases[phase]} t={Time.time:F2} speed={plane.speed:F2} globalY={plane.transform.GlobalPosition().y:F1} agl={plane.radarAlt:F1} " +
                    $"heading={plane.transform.eulerAngles.y:F2} bank={bank:F2} ratesLocalDeg={rates:F2} input={input.pitch:F3}/{input.roll:F3}/{input.yaw:F3} " +
                    $"mass={plane.rb.mass:F1} com={plane.rb.centerOfMass:F3} engines=[{engineState}] wings=[{wingState}] tips=[{tipState}]");
                DismissPause();
                yield return null;
                }
                if (track != null && (!reachedEndpoint || (phase > 0 && !sawTransit)))
                    throw new InvalidOperationException($"Roll probe invalid: {phases[phase]} wingtip transition incomplete (transit={sawTransit}, endpoint={reachedEndpoint}, position={FoldPosition():F3}).");
                if (track != null && (phase == 1 ? FoldPosition() > 0.01f : FoldPosition() < 0.99f))
                    throw new InvalidOperationException($"Roll probe invalid: {phases[phase]} did not retain its wingtip endpoint (position={FoldPosition():F3}).");
                if (plane.partLookup.Where(part => part != null).Any(part => part.hitPoints < 99.999f) ||
                    engines.Any(e => e == null || e.engineFire || e.damageFactor < 0.99f))
                    throw new InvalidOperationException($"Roll probe invalid: airframe or engine damaged during {phases[phase]}.");
                if (track != null)
                    Logger.LogInfo($"Roll phase {phases[phase]} wingtip verified: transit={sawTransit}, endpoint={reachedEndpoint}, position={FoldPosition():F3}.");
            }
            Logger.LogInfo("Neutral roll probe completed: inspect samples and prerequisites; no automatic pass threshold.");
        }

        private IEnumerable<object> CheckAirborneLoadout(Aircraft plane, Pilot pilot, string mode)
        {
            var manager = plane.weaponManager;
            if (mode == "gun")
            {
                var gunStation = plane.weaponStations.Single(station => station.WeaponInfo != null &&
                    station.WeaponInfo.gun && station.WeaponInfo.shortName != Bindings.RailgunShortName);
                var otherStation = plane.weaponStations.Single(station => station.WeaponInfo != null &&
                    station.WeaponInfo.shortName == Bindings.RailgunShortName);
                var gunHatch = FindNode(plane, "GunHatch_85");
                var muzzleFlash = FindStationMuzzleFlash(gunStation);
                var flashLocal = plane.transform.InverseTransformPoint(muzzleFlash.position);
                if (flashLocal.x < -0.85f || flashLocal.x > -0.60f || flashLocal.z < 4.40f || flashLocal.z > 4.85f)
                    throw new InvalidOperationException($"Airborne 27mm muzzleFlash misaligned: local={flashLocal:F3}.");

                pilot.SwitchState(pilot.playerState);
                driven = plane;
                throttle = 0.85f;
                brake = 0f;
                CameraStateManager.i.SwitchState(CameraStateManager.i.chaseState);
                chaseTarget = new Vector3(0f, 0.2f, 5.0f);
                chaseCapture = new Vector3(0f, 8.5f, 3.0f);

                manager.SetActiveStation(otherStation.Number);
                yield return new WaitForSeconds(0.6f);
                var closedHatch = gunHatch.localRotation;
                Capture("airborne-hatch-closed");
                yield return new WaitForEndOfFrame();

                manager.SetActiveStation(gunStation.Number);
                yield return new WaitForSeconds(0.6f);
                var openAngle = Quaternion.Angle(closedHatch, gunHatch.localRotation);
                if (openAngle <= 75f)
                    throw new InvalidOperationException($"GunHatch_85 did not open cleanly in flight ({openAngle:F1} deg).");

                var health = plane.partLookup.Where(part => part != null).ToDictionary(part => part, part => part.hitPoints);
                var ammoBefore = gunStation.Ammo;
                var fireUntil = Time.time + 1.2f;
                var capturedFire = false;
                while (Time.time < fireUntil && (gunStation.Ammo > ammoBefore - 3 || !capturedFire))
                {
                    pilot.Fire();
                    if (!capturedFire && gunStation.Ammo < ammoBefore)
                    {
                        capturedFire = true;
                        Capture("airborne-cannon-fire");
                        yield return new WaitForEndOfFrame();
                        continue;
                    }
                    yield return null;
                }
                if (!capturedFire)
                {
                    Capture("airborne-cannon-fire");
                    yield return new WaitForEndOfFrame();
                }

                var fired = ammoBefore - gunStation.Ammo;
                if (fired <= 0 || health.Any(entry => entry.Key == null || entry.Key.hitPoints < entry.Value))
                    throw new InvalidOperationException($"Airborne 27mm firing check failed: fired={fired}, healthIntact={!health.Any(e => e.Key == null || e.Key.hitPoints < e.Value)}.");

                manager.SetActiveStation(otherStation.Number);
                yield return new WaitForSeconds(0.6f);
                var reclosedAngle = Quaternion.Angle(closedHatch, gunHatch.localRotation);
                chaseCapture = Vector3.zero;
                chaseTarget = Vector3.zero;
                if (reclosedAngle >= 1.0f)
                    throw new InvalidOperationException($"GunHatch_85 did not close after deselecting cannon ({reclosedAngle:F1} deg).");

                Logger.LogInfo($"Airborne loadout verified: gun (port muzzleFlash={flashLocal:F3}, fired {fired} rounds, hatch open={openAngle:F1} deg, closed={reclosedAngle:F1} deg, own-aircraft health intact).");
                yield break;
            }

            var stations = plane.weaponStations.Where(station => station.WeaponInfo != null && station.Ammo > 0 &&
                (mode == "EML" ? station.WeaponInfo.shortName == Bindings.RailgunShortName : !station.WeaponInfo.gun)).ToArray();
            if (stations.Length != (mode == "EML" ? 1 : 2))
                throw new InvalidOperationException($"Unexpected stations for {mode}: {string.Join(", ", stations.Select(s => s.WeaponInfo.shortName))}.");

            pilot.SwitchState(pilot.playerState);
            driven = plane;
            throttle = 0.85f;
            brake = 0f;
            var hardpointField = AccessTools.Field(typeof(Weapon), "hardpoint");
            var weaponIndexField = AccessTools.Field(typeof(WeaponStation), "weaponIndex");
            foreach (var station in stations)
            {
                var label = station.WeaponInfo.shortName;
                var sideBay = label == "IRM-S2";
                var mainBayDoors = sideBay ? Array.Empty<Transform>() : new[] { FindNode(plane, "RailgunPodDoor1_1") };
                var leftBayDoors = sideBay ? new[] { "BarDoor3_254", "BarDoor4_252" }.Select(name => FindNode(plane, name)).ToArray() : Array.Empty<Transform>();
                var rightBayDoors = sideBay ? new[] { "BarDoor1_250", "BarDoor2_248" }.Select(name => FindNode(plane, name)).ToArray() : Array.Empty<Transform>();
                if (mode == "EML")
                {
                    var cannonBefore = plane.weaponStations.Single(item => item.WeaponInfo != null &&
                        item.WeaponInfo.gun && item != station);
                    if (manager.currentWeaponStation != cannonBefore)
                        manager.SetActiveStation(cannonBefore.Number);
                    yield return new WaitForSeconds(1.8f);
                }
                var closedMainBay = mainBayDoors.Select(door => door.localRotation).ToArray();
                var closedLeftBay = leftBayDoors.Select(door => door.localRotation).ToArray();
                var closedRightBay = rightBayDoors.Select(door => door.localRotation).ToArray();
                var portPylon = sideBay ? FindNode(plane, "PortOuterPylon_262") : null;
                var starPylon = sideBay ? FindNode(plane, "StarOuterPylon_259") : null;
                var hpNodes = sideBay
                    ? plane.GetComponentsInChildren<Transform>(true)
                        .Concat(plane.partLookup.Where(part => part != null).SelectMany(part => part.GetComponentsInChildren<Transform>(true)))
                        .ToArray()
                    : Array.Empty<Transform>();
                var hpLeft = sideBay ? hpNodes.First(n => n.name == "sideWeaponBay_L") : null;
                var hpRight = sideBay ? hpNodes.First(n => n.name == "sideWeaponBay_R") : null;
                var stowedPortPylonY = portPylon == null ? 0f : plane.transform.InverseTransformPoint(portPylon.position).y;
                var stowedStarPylonY = starPylon == null ? 0f : plane.transform.InverseTransformPoint(starPylon.position).y;
                var stowedHpLeftY = hpLeft == null ? 0f : plane.transform.InverseTransformPoint(hpLeft.position).y;
                var stowedHpRightY = hpRight == null ? 0f : plane.transform.InverseTransformPoint(hpRight.position).y;
                var shotCount = sideBay && station.Ammo >= 2 ? 2 : 1;
                manager.SetActiveStation(station.Number);
                for (var shot = 0; shot < shotCount; shot++)
                {
                    if (shot > 0)
                    {
                        var recloseDeadline = Time.realtimeSinceStartup + 4f;
                        while (Time.realtimeSinceStartup < recloseDeadline)
                        {
                            var lOpen = leftBayDoors.Select((door, index) => Quaternion.Angle(closedLeftBay[index], door.localRotation)).Max();
                            var rOpen = rightBayDoors.Select((door, index) => Quaternion.Angle(closedRightBay[index], door.localRotation)).Max();
                            if (station.Ready() && lOpen < 1.0f && rOpen < 1.0f)
                                break;
                            yield return null;
                        }
                        var lAfter = leftBayDoors.Select((door, index) => Quaternion.Angle(closedLeftBay[index], door.localRotation)).Max();
                        var rAfter = rightBayDoors.Select((door, index) => Quaternion.Angle(closedRightBay[index], door.localRotation)).Max();
                        if (!station.Ready() || lAfter >= 1.0f || rAfter >= 1.0f)
                            throw new InvalidOperationException($"{label} did not reset before shot {shot + 1}: ready={station.Ready()}, leftDoor={lAfter:F2}°, rightDoor={rAfter:F2}°.");
                    }

                    var nextIdx = (int)weaponIndexField.GetValue(station);
                    var firingMount = sideBay
                        ? ((Hardpoint)hardpointField.GetValue(station.Weapons[nextIdx])).transform
                        : null;
                    var isLeft = sideBay && firingMount.name == "sideWeaponBay_L";
                    var shotLabel = sideBay ? $"{label}({(isLeft ? "L" : "R")})" : label;
                    var doors = sideBay ? (isLeft ? leftBayDoors : rightBayDoors) : mainBayDoors;
                    var closed = sideBay ? (isLeft ? closedLeftBay : closedRightBay) : closedMainBay;
                    var oppositeDoors = sideBay ? (isLeft ? rightBayDoors : leftBayDoors) : Array.Empty<Transform>();
                    var closedOpposite = sideBay ? (isLeft ? closedRightBay : closedLeftBay) : Array.Empty<Quaternion>();
                    var pylonNode = sideBay ? (isLeft ? portPylon : starPylon) : null;
                    var hpNode = sideBay ? firingMount : null;
                    var stowedPylonY = sideBay ? (isLeft ? stowedPortPylonY : stowedStarPylonY) : 0f;
                    var stowedHpY = sideBay ? (isLeft ? stowedHpLeftY : stowedHpRightY) : 0f;
                    var maxPylonDrop = 0f;
                    var maxHpDrop = 0f;
                    var maxOppositeDoor = 0f;
                    float DoorAngle() => doors.Select((door, index) => Quaternion.Angle(closed[index], door.localRotation)).Max();
                    float OppositeDoorAngle() => oppositeDoors.Length == 0
                        ? 0f
                        : oppositeDoors.Select((door, index) => Quaternion.Angle(closedOpposite[index], door.localRotation)).Max();
                    void TrackSidePylon()
                    {
                        if (!sideBay)
                            return;
                        maxPylonDrop = Mathf.Max(maxPylonDrop, stowedPylonY - plane.transform.InverseTransformPoint(pylonNode.position).y);
                        maxHpDrop = Mathf.Max(maxHpDrop, stowedHpY - plane.transform.InverseTransformPoint(hpNode.position).y);
                        maxOppositeDoor = Mathf.Max(maxOppositeDoor, OppositeDoorAngle());
                    }

                    var gun = station.Weapons.OfType<Gun>().SingleOrDefault();
                    var recoil = gun == null ? null : AccessTools.Field(typeof(Gun), "recoilEnergy");
                    var recoilBefore = recoil == null ? 0f : (float)recoil.GetValue(gun);
                    var health = plane.partLookup.Where(part => part != null).ToDictionary(part => part, part => part.hitPoints);
                    var ammo = station.Ammo;
                    var sideBayDoors = mode == "EML"
                        ? new[] { "BarDoor1_250", "BarDoor2_248", "BarDoor3_254", "BarDoor4_252" }.Select(name => FindNode(plane, name)).ToArray()
                        : Array.Empty<Transform>();
                    var closedSideBayDoors = sideBayDoors.Select(door => door.localRotation).ToArray();
                    var maxSideBayDoor = 0f;
                    var elevon = mode == "EML" ? FindNode(plane, "PortElevon_52") : null;
                    var prevElevonRot = elevon != null ? elevon.localRotation : Quaternion.identity;
                    var maxElevonStep = 0f;
                    var elevonSamples = 0;
                    var maxBoardPosDrift = 0f;
                    var maxBoardRotDrift = 0f;
                    var maxCockpitDrift = 0f;
                    var boardSamples = 0;
                    void SampleEmlChecks(bool measureStep)
                    {
                        if (mode != "EML")
                            return;
                        SampleAirborneBoardDrift(plane, ref maxBoardPosDrift, ref maxBoardRotDrift, ref maxCockpitDrift, ref boardSamples);
                        foreach (var doorIndex in Enumerable.Range(0, sideBayDoors.Length))
                            maxSideBayDoor = Mathf.Max(maxSideBayDoor, Quaternion.Angle(closedSideBayDoors[doorIndex], sideBayDoors[doorIndex].localRotation));
                        var rot = elevon.localRotation;
                        if (float.IsNaN(rot.x) || float.IsNaN(rot.y) || float.IsNaN(rot.z) || float.IsNaN(rot.w))
                            throw new InvalidOperationException("PortElevon_52 produced NaN rotation.");
                        if (measureStep)
                        {
                            maxElevonStep = Mathf.Max(maxElevonStep, Quaternion.Angle(prevElevonRot, rot));
                            elevonSamples++;
                        }
                        prevElevonRot = rot;
                    }
                    var launchedBefore = mode == "stock"
                        ? new HashSet<Missile>(FindObjectsOfType<Missile>())
                        : null;
                    var maxDoor = DoorAngle();
                    var launchers = station.Weapons.Where(weapon => weapon != null).ToArray();
                    var launchMounts = launchers.Select(weapon => ((Hardpoint)hardpointField.GetValue(weapon)).transform).Distinct().ToArray();
                    var stowedHeight = launchMounts.ToDictionary(mount => mount,
                        mount => plane.transform.InverseTransformPoint(mount.position).y);
                    var deadline = Time.realtimeSinceStartup + 5f;
                    pilot.Fire();
                    while (station.Ammo == ammo && Time.realtimeSinceStartup < deadline)
                    {
                        maxDoor = Mathf.Max(maxDoor, DoorAngle());
                        TrackSidePylon();
                        SampleEmlChecks(true);
                        yield return null;
                    }
                    maxDoor = Mathf.Max(maxDoor, DoorAngle());
                    TrackSidePylon();
                    SampleEmlChecks(true);
                    var releaseDoorAngle = DoorAngle();
                    var dropAtRelease = sideBay
                        ? stowedHpY - plane.transform.InverseTransformPoint(firingMount.position).y
                        : launchMounts.Min(mount => stowedHeight[mount] -
                            plane.transform.InverseTransformPoint(mount.position).y);
                    if (releaseDoorAngle < (sideBay ? 35f : 85f) || (mode == "stock" && dropAtRelease < 0.1f))
                        throw new InvalidOperationException($"{shotLabel} fired before deployment: door={releaseDoorAngle:F1} degrees, rack drop={dropAtRelease:F2} m, oppositeDoor={maxOppositeDoor:F2}°.");
                    Logger.LogInfo($"{shotLabel} deployment at firing: door={releaseDoorAngle:F1} degrees, rack drop={dropAtRelease:F2} m, oppositeDoor={maxOppositeDoor:F2}°.");
                    var recoilAfter = recoil == null ? 0f : (float)recoil.GetValue(gun);
                    var released = mode == "EML";
                    if (mode == "stock")
                    {
                        // Stock stations reserve the round before the asynchronous bay-door launch.
                        var clearanceAt = Time.time + 4.5f;
                        var firstObserved = 0f;
                        while (Time.time < clearanceAt)
                        {
                            maxDoor = Mathf.Max(maxDoor, DoorAngle());
                            TrackSidePylon();
                            var projectile = FindObjectsOfType<Missile>().FirstOrDefault(item =>
                                item.NetworkownerID.Equals(plane.persistentID) && !launchedBefore.Contains(item));
                            if (projectile != null)
                            {
                                if (firstObserved == 0f)
                                    firstObserved = Time.time;
                                if ((projectile.transform.position - plane.transform.position).sqrMagnitude > 15f * 15f)
                                {
                                    released = true;
                                    break;
                                }
                            }
                            if (firstObserved > 0f && Time.time - firstObserved > 2.5f)
                                break;
                            yield return null;
                        }
                    }
                    if (mode == "EML")
                    {
                        chaseTarget = new Vector3(0f, -0.4f, -1.5f);
                        chaseCapture = new Vector3(-4.5f, -2.2f, -6.5f);
                        SampleEmlChecks(false);
                        yield return null;
                        // The first nonzero trajectory segment can arrive on the next physics tick.
                        var traceDeadline = Time.time + .50f;
                        while (GameObject.Find("Wyvern EML discharge") == null && Time.time < traceDeadline)
                            yield return null;
                        var discharge = GameObject.Find("Wyvern EML discharge");
                        var dischargeCount = discharge == null ? 0 : discharge.GetComponentsInChildren<LineRenderer>(true).Length;
                        if (discharge == null || dischargeCount != 24)
                            throw new InvalidOperationException($"The EML shot did not create its electrical discharge (found={discharge != null}, count={dischargeCount}).");
                        if (GameObject.Find("Wyvern EML pressure wave") == null)
                            throw new InvalidOperationException("No EML pressure wave.");
                        CameraStateManager.i.SwitchState(CameraStateManager.i.chaseState);
                        chaseTarget = new Vector3(0f, -1f, 8f);
                        chaseCapture = new Vector3(-10f, -4f, -12f);
                        yield return new WaitForSeconds(.055f);
                        var rings = FindObjectsOfType<LineRenderer>().Where(line =>
                            line.name == "Wyvern EML pressure wave" && line.enabled).ToArray();
                        if (rings.Length == 0) throw new InvalidOperationException("Pressure wave was not visible.");
                        var near = rings.OrderBy(ring => Vector3.Distance(ring.transform.position, discharge.transform.position)).First();
                        float PeakRadius(LineRenderer ring) => Enumerable.Range(0, ring.positionCount).Max(i => ring.GetPosition(i).magnitude);
                        float initialRadius = PeakRadius(near);
                        int aligned = 0;
                        foreach (var ring in rings)
                        {
                            var lead = Vector3.Dot(ring.transform.position - discharge.transform.position, ring.transform.forward);
                            var extent = PeakRadius(ring);
                            if (lead < 35f)
                            {
                                float error = Vector3.Cross(ring.transform.position - discharge.transform.position, discharge.transform.forward).magnitude;
                                if (error > .01f) throw new InvalidOperationException($"Off-axis pressure wave: {error:F4} m.");
                                aligned++;
                            }
                            if (lead <= 0f || extent > 1.7f || (lead < 6.9f && extent > .25f))
                                throw new InvalidOperationException($"Wave clearance failed: lead={lead:F2}, extent={extent:F2}.");
                        }
                        if (aligned == 0 || discharge.GetComponentsInChildren<LineRenderer>().Count(l => l.name == "Arc" && l.enabled) != 6)
                            throw new InvalidOperationException("Missing near-field rings or discharge arcs.");
                        Logger.LogInfo($"EML wave clearance verified for {rings.Length} rings, {aligned} near rings centered.");
                        Capture("eml-discharge");
                        yield return new WaitForEndOfFrame();
                        chaseTarget = new Vector3(0f, -1f, 4f);
                        chaseCapture = new Vector3(-7f, -3.4f, -15f);
                        yield return new WaitForSeconds(.09f);
                        var expanded = PeakRadius(near);
                        if (expanded <= initialRadius) throw new InvalidOperationException("Wave failed to expand.");
                        Logger.LogInfo($"EML wave radius {initialRadius:F2} to {expanded:F2} m.");
                        Capture("eml-expansion");
                        yield return new WaitForEndOfFrame();
                        yield return null;
                    }
                    if (mode == "stock" && !sideBay)
                    {
                        var arm1 = FindNode(plane, "RailgunArm1_mat_Wyvern_ext3_0");
                        var arm2 = FindNode(plane, "RailgunArm2_mat_Wyvern_ext3_0");
                        var rack = FindNode(plane, Bindings.MainBayRackBar);
                        var railBody = FindNode(plane, "Railgun_mat_Wyvern_ext3_0");
                        var railRot = FindNode(plane, "RailgunROT_7");
                        if (!arm1.gameObject.activeInHierarchy || !arm1.GetComponent<Renderer>().enabled ||
                            !arm2.gameObject.activeInHierarchy || !arm2.GetComponent<Renderer>().enabled ||
                            !rack.gameObject.activeInHierarchy || !rack.GetComponent<Renderer>().enabled)
                        {
                            throw new InvalidOperationException(
                                $"Main bay trapeze missing/disabled: arm1={arm1.gameObject.activeInHierarchy}/{arm1.GetComponent<Renderer>().enabled}, " +
                                $"arm2={arm2.gameObject.activeInHierarchy}/{arm2.GetComponent<Renderer>().enabled}, " +
                                $"rack={rack.gameObject.activeInHierarchy}/{rack.GetComponent<Renderer>().enabled}.");
                        }
                        if (railBody.gameObject.activeInHierarchy || railRot.gameObject.activeInHierarchy)
                        {
                            throw new InvalidOperationException(
                                $"EML weapon mesh stayed visible on missile loadout: body={railBody.gameObject.activeInHierarchy}, rot={railRot.gameObject.activeInHierarchy}.");
                        }
                        Logger.LogInfo("Main bay trapeze verified active (RailgunArm1, RailgunArm2, WyvernMainBayRackBar) with EML body/rot hidden.");
                        CameraStateManager.i.SwitchState(CameraStateManager.i.chaseState);
                        chaseTarget = new Vector3(0f, -0.55f, -2.5f);
                        chaseCapture = new Vector3(-3.8f, -1.65f, -1.8f);
                        yield return null;
                        yield return null;
                    }
                    Capture(mode == "EML" ? "eml-shot" : sideBay ? (isLeft ? "side-bay-launch-L" : "side-bay-launch-R") : "forward-bay-release");
                    if (mode == "stock" && !sideBay)
                    {
                        yield return new WaitForEndOfFrame();
                        chaseTarget = new Vector3(0f, -0.55f, -2.6f);
                        chaseCapture = new Vector3(-3.9f, -1.60f, -5.8f);
                        yield return null;
                        yield return null;
                        Capture("trapeze-closeup-aft");
                        yield return new WaitForEndOfFrame();
                        var audioNozzles = AccessTools.Field(typeof(Aircraft), "nozzles").GetValue(plane) as JetNozzle[];
                        var exhaustFacing = (float)AccessTools.Field(typeof(Aircraft), "exhaustFacing").GetValue(plane);
                        var intakeFacing = (float)AccessTools.Field(typeof(Aircraft), "intakeFacing").GetValue(plane);
                        var turbineAirAudio = AccessTools.Field(typeof(Aircraft), "turbineAirAudio").GetValue(plane) as AudioSource;
                        var turbinePitch = turbineAirAudio == null ? float.NaN : turbineAirAudio.pitch;
                        if (audioNozzles == null || audioNozzles.Length != 2 || audioNozzles.Any(n => n == null))
                            throw new InvalidOperationException($"Exterior audio nozzles invalid: count={(audioNozzles == null ? -1 : audioNozzles.Length)}.");
                        if (float.IsNaN(exhaustFacing) || float.IsInfinity(exhaustFacing) ||
                            float.IsNaN(intakeFacing) || float.IsInfinity(intakeFacing) ||
                            turbineAirAudio == null || float.IsNaN(turbinePitch) || float.IsInfinity(turbinePitch))
                            throw new InvalidOperationException($"Exterior directional audio invalid: exhaustFacing={exhaustFacing}, intakeFacing={intakeFacing}, turbineAirAudio={(turbineAirAudio != null)}, pitch={turbinePitch}.");
                        Logger.LogInfo($"Exterior directional audio verified: nozzles={audioNozzles.Length}, exhaustFacing={exhaustFacing:F3}, intakeFacing={intakeFacing:F3}, turbinePitch={turbinePitch:F3}.");
                        chaseCapture = Vector3.zero;
                        chaseTarget = Vector3.zero;
                    }
                    if (mode == "EML")
                    {
                        chaseCapture = Vector3.zero;
                        chaseTarget = Vector3.zero;
                        SampleEmlChecks(false);
                        var postFireUntil = Time.realtimeSinceStartup + 0.8f;
                        while (Time.realtimeSinceStartup < postFireUntil)
                        {
                            SampleEmlChecks(true);
                            yield return null;
                        }
                    }
                    else
                    {
                        yield return new WaitForSeconds(0.55f);
                        TrackSidePylon();
                    }
                    if (station.Ammo != ammo - 1 || maxDoor < 10f || !released ||
                        (sideBay && (maxPylonDrop < 0.10f || maxHpDrop < 0.10f || maxOppositeDoor >= 1.0f)) ||
                        (mode == "EML" && (maxSideBayDoor >= 0.5f || elevonSamples < 10 || maxElevonStep >= 3.0f || maxBoardPosDrift >= 0.0005f || maxBoardRotDrift >= 0.01f)) ||
                        health.Any(entry => entry.Key == null || entry.Key.hitPoints < entry.Value) ||
                        (recoil != null && recoilAfter <= recoilBefore))
                        throw new InvalidOperationException($"{shotLabel} verification failed: ammo {ammo}->{station.Ammo}, door={maxDoor:F1}°, oppositeDoorMax={maxOppositeDoor:F2}°, sideBayDoorMax={maxSideBayDoor:F2}°, elevonMaxStep={maxElevonStep:F2}° ({elevonSamples} samples), boardPosDrift={maxBoardPosDrift:F5}m, boardRotDrift={maxBoardRotDrift:F4}deg, cockpitPartMaxDrift={maxCockpitDrift:F5}m, pylonDrop={maxPylonDrop:F3}m, hpDrop={maxHpDrop:F3}m, released={released}, recoil={recoilBefore:F2}->{recoilAfter:F2}, radar altitude={plane.radarAlt:F0} m.");

                    if (mode == "EML")
                    {
                        var savedHudWeapons = PlayerSettings.hudWeapons;
                        try
                        {
                            if (CameraStateManager.i != null && CameraStateManager.i.currentState != CameraStateManager.i.cockpitState)
                                CameraStateManager.i.SwitchState(CameraStateManager.i.cockpitState);

                            // HMD mode (new 0.35 Physical 3D HUD): transparent indicator below lower-right Weapon UI.
                            PlayerSettings.hudWeapons = 0;
                            PlayerSettings.OnApplyOptions.Invoke();
                            yield return null;
                            yield return null;

                            var hudCanvas = FlightHud.i == null ? null : AccessTools.Field(typeof(FlightHud), "canvas").GetValue(FlightHud.i) as Canvas;
                            var canvasHud = hudCanvas?.transform.Find("WyvernEmlCooldownHud");
                            var pwi = NuclearOption.PhysicalHUD.PhysicalHUDRoot.i?.GetComponentInChildren<NuclearOption.PhysicalHUD.PhysicalWeaponIndicator>(true);
                            var physicalHud = pwi?.transform.Find("WyvernEmlPhysicalHud");
                            if (physicalHud == null || !physicalHud.gameObject.activeInHierarchy)
                                throw new InvalidOperationException($"WyvernEmlPhysicalHud missing or inactive in HMD mode (pwi={pwi != null}, found={physicalHud != null}, active={physicalHud?.gameObject.activeInHierarchy}).");
                            if (canvasHud != null && canvasHud.gameObject.activeInHierarchy)
                                throw new InvalidOperationException("WyvernEmlCooldownHud should be hidden when HMD Physical HUD indicator is active.");
                            var physicalText = physicalHud.GetComponentInChildren<TMP_Text>(true);
                            if (physicalText == null || !physicalText.text.Contains("EML") || !physicalText.text.Contains("s"))
                                throw new InvalidOperationException($"Unexpected WyvernEmlPhysicalHud text during cooldown: '{physicalText?.text}'.");
                            var physicalTextRect = physicalText.GetComponent<RectTransform>();
                            Logger.LogInfo($"EML HUD HMD cooldown active: text='{physicalText.text}', pos={physicalTextRect.anchoredPosition}, fontSize={physicalText.fontSize:F2}, alpha={physicalText.color.a:F2}, layer={physicalHud.gameObject.layer}.");
                            Capture("eml-hud-hmd-cooldown");
                            yield return new WaitForEndOfFrame();

                            deadline = Time.realtimeSinceStartup + 12f;
                            while (!station.Ready())
                            {
                                CheckDeadline(deadline, "EML did not become ready after firing.");
                                SampleEmlChecks(true);
                                yield return null;
                            }
                            yield return null;
                            yield return null;
                            if (!physicalHud.gameObject.activeInHierarchy || !physicalText.text.Contains("READY"))
                                throw new InvalidOperationException($"WyvernEmlPhysicalHud did not transition to READY (active={physicalHud.gameObject.activeInHierarchy}, text='{physicalText.text}').");
                            Logger.LogInfo($"EML HUD HMD ready transition verified: text='{physicalText.text}'.");
                            var arcSight = GameObject.Find("Wyvern Arc Light sight");
                            if (arcSight == null || Mathf.Abs(arcSight.GetComponent<RectTransform>().rect.width - .12f * Screen.height) > .5f)
                                throw new InvalidOperationException("Unexpected Arc Light reticle diameter.");
                            CheckArcSweep(plane, station.WeaponInfo);
                            if (Environment.GetEnvironmentVariable("X02S_PROBE_NAVAL") == "1")
                                CheckNavalImpact(plane, station.WeaponInfo);
                            Capture("eml-hud-hmd-ready");
                            yield return new WaitForEndOfFrame();
                            if (Environment.GetEnvironmentVariable("X02S_PROBE_ARC_RANGES") == "1")
                            {
                                LogArcArmor();
                                var marker = new GameObject("Arc range reference");
                                marker.SetActive(false);
                                var reference = marker.AddComponent<GroundVehicle>();
                                reference.definition = Resources.FindObjectsOfTypeAll<UnitDefinition>()
                                    .First(d => d.unitPrefab != null && d.unitPrefab.GetComponent<GroundVehicle>() != null);
                                var list = plane.weaponManager.GetTargetList();
                                if (list.Count != 0) throw new InvalidOperationException("Expected empty target list");
                                try
                                {
                                    foreach (var meters in new[] { 250, 500, 1000, 2000 })
                                    {
                                        yield return null;
                                        marker.transform.position = plane.transform.position + plane.transform.forward * meters;
                                        list.Add(reference);
                                        Capture("eml-range-" + meters);
                                        yield return new WaitForEndOfFrame();
                                        list.Remove(reference);
                                        var graphic = arcSight.GetComponent<UnityEngine.UI.Graphic>();
                                        Logger.LogInfo($"Arc selected {meters}m radius={AccessTools.Field(graphic.GetType(), "envelope").GetValue(graphic)}");
                                    }
                                }
                                finally { list.Remove(reference); Destroy(marker); }
                            }

                            // Corner / old Weapon UI mode: keep top-center canvas bar and hide Physical 3D HUD indicator.
                            PlayerSettings.hudWeapons = 1;
                            PlayerSettings.OnApplyOptions.Invoke();
                            yield return null;
                            yield return null;
                            canvasHud = hudCanvas?.transform.Find("WyvernEmlCooldownHud");
                            if (canvasHud == null || !canvasHud.gameObject.activeInHierarchy)
                                throw new InvalidOperationException($"WyvernEmlCooldownHud missing or inactive in Corner mode (found={canvasHud != null}, active={canvasHud?.gameObject.activeInHierarchy}).");
                            if (physicalHud.gameObject.activeInHierarchy)
                                throw new InvalidOperationException("WyvernEmlPhysicalHud remained visible in Corner mode.");
                            var canvasHudText = canvasHud.GetComponentInChildren<TMP_Text>(true);
                            if (canvasHudText == null || !canvasHudText.text.Contains("READY"))
                                throw new InvalidOperationException($"Unexpected WyvernEmlCooldownHud text in Corner mode: '{canvasHudText?.text}'.");
                            var emlHudRect = canvasHud.GetComponent<RectTransform>();
                            var scaler = hudCanvas.GetComponent<UnityEngine.UI.CanvasScaler>();
                            Logger.LogInfo($"EML HUD Corner mode verified: text='{canvasHudText.text}', anchor={emlHudRect.anchorMin}, pos={emlHudRect.anchoredPosition}, size={emlHudRect.sizeDelta}, scaler={scaler?.uiScaleMode}/{scaler?.referenceResolution}/{hudCanvas.scaleFactor:F2}.");
                            Capture("eml-hud-corner-ready");
                            yield return new WaitForEndOfFrame();

                            PlayerSettings.hudWeapons = savedHudWeapons;
                            PlayerSettings.OnApplyOptions.Invoke();

                            var cannon = plane.weaponStations.Single(item => item.WeaponInfo != null &&
                                item.WeaponInfo.gun && item != station);
                            manager.SetActiveStation(cannon.Number);
                            yield return new WaitForSeconds(1.7f);
                            if (physicalHud.gameObject.activeInHierarchy || canvasHud.gameObject.activeInHierarchy)
                                throw new InvalidOperationException($"EML HUD remained visible after switching to cannon (physical={physicalHud.gameObject.activeInHierarchy}, canvas={canvasHud.gameObject.activeInHierarchy}).");
                            Logger.LogInfo("EML HUD (both HMD and Corner) cleanly hidden after switching to cannon.");
                            if (DoorAngle() > 2f)
                                throw new InvalidOperationException("EML did not stow after the live shot.");
                            if (maxSideBayDoor >= 0.5f || maxElevonStep >= 3.0f || maxBoardPosDrift >= 0.0005f || maxBoardRotDrift >= 0.01f)
                                throw new InvalidOperationException($"EML side bay / elevon / board regression: sideBayDoorMax={maxSideBayDoor:F2}°, elevonMaxStep={maxElevonStep:F2}° ({elevonSamples} samples), boardPosDrift={maxBoardPosDrift:F5}m, boardRotDrift={maxBoardRotDrift:F4}deg.");
                        }
                        finally
                        {
                            PlayerSettings.hudWeapons = savedHudWeapons;
                            PlayerSettings.OnApplyOptions.Invoke();
                        }
                    }
                    var emlMetrics = mode == "EML"
                        ? $", sideBayDoorMax={maxSideBayDoor:F2}°, elevonMaxStep={maxElevonStep:F2}° ({elevonSamples} samples), boardPosDrift={maxBoardPosDrift:F5}m, boardRotDrift={maxBoardRotDrift:F4}deg, cockpitPartMaxDrift={maxCockpitDrift:F5}m"
                        : sideBay ? $", oppositeDoorMax={maxOppositeDoor:F2}°, pylonDrop={maxPylonDrop:F3}m, hpDrop={maxHpDrop:F3}m" : string.Empty;
                    Logger.LogInfo($"{shotLabel} airborne release: ammo {ammo}->{station.Ammo}, door={maxDoor:F1}°{emlMetrics}, recoil={recoilAfter:F2}, own-aircraft health intact.");
                }
            }
            Logger.LogInfo($"Airborne loadout verified: {mode}.");
        }

        private IEnumerable<object> CheckDamageAndLivery(Aircraft plane)
        {
            var slimeRenderers = plane.GetComponentsInChildren<Transform>(true)
                .Where(node => node.name.IndexOf("SlimeLight_mat_sevtf_glow", StringComparison.OrdinalIgnoreCase) >= 0)
                .Select(node => node.GetComponent<Renderer>())
                .Where(renderer => renderer != null).ToArray();
            if (slimeRenderers.Length != 5)
                throw new InvalidOperationException($"Expected 5 formation slime light renderers, found {slimeRenderers.Length}.");
            foreach (var pylonName in new[] { "PortOptionalPylon1_265", "PortOptionalPylon2_264", "StarOptionalPylon1_266", "StarOptionalPylon2_267" })
            {
                var pylonRenderer = FindNode(plane, pylonName).GetComponentInChildren<MeshRenderer>(true);
                if (pylonRenderer == null || pylonRenderer.enabled)
                    throw new InvalidOperationException($"Empty optional wing pylon {pylonName} remained visible on clean aircraft.");
            }

            var bodyRenderer = FindNode(plane, "MainBody_mat_Wyvern_ext1_0").GetComponent<Renderer>();
            var elevonRenderer = FindNode(plane, "PortElevon_mat_Wyvern_ext2_0").GetComponent<Renderer>();
            var noseWheelRenderer = FindNode(plane, "NoseGearWheel_mat_Wyvern_ext2_0").GetComponent<Renderer>();
            if (!(noseWheelRenderer is SkinnedMeshRenderer))
                throw new InvalidOperationException($"Expected NoseGearWheel_mat_Wyvern_ext2_0 to be SkinnedMeshRenderer, got {noseWheelRenderer?.GetType().Name}.");
            var isUrp = bodyRenderer.sharedMaterial.HasProperty("_BaseMap");
            var texProp = isUrp ? "_BaseMap" : "baseColorTexture";
            var colProp = isUrp ? "_BaseColor" : "baseColorFactor";
            var block = new MaterialPropertyBlock();
            CameraStateManager.i.SwitchState(CameraStateManager.i.chaseState);
            chaseCapture = new Vector3(11f, 3.5f, -12f);

            var customSlot = 1;
            var loaderType = AccessTools.TypeByName("Wyvern.WyvernLiveryLoader");
            var slotsProp = loaderType != null ? AccessTools.Property(loaderType, "Slots") : null;
            if (slotsProp?.GetValue(null) is IEnumerable<int> loadedSlots)
            {
                var first = loadedSlots.Where(s => s >= 4).OrderBy(s => s).ToArray();
                if (first.Length > 0)
                    customSlot = first[0];
            }

            plane.NetworkLiveryKey = new LiveryKey(customSlot);
            yield return null;
            yield return null;
            bodyRenderer.GetPropertyBlock(block);
            var customExt1 = block.GetTexture(texProp);
            elevonRenderer.GetPropertyBlock(block);
            var customExt2 = block.GetTexture(texProp);
            noseWheelRenderer.GetPropertyBlock(block);
            var customWheel = block.GetTexture(texProp);
            if (customExt1 == null || customExt2 == null || customWheel == null)
                throw new InvalidOperationException($"Custom test livery textures did not bind on slot {customSlot}: ext1={customExt1}, ext2={customExt2}, noseWheel={customWheel}.");
            Capture("livery-test-prototype");
            yield return new WaitForEndOfFrame();

            plane.NetworkLiveryKey = new LiveryKey(2);
            yield return null;
            yield return null;
            bodyRenderer.GetPropertyBlock(block);
            var tinted = block.GetColor(colProp);
            if (tinted.r > 0.6f || tinted.r < 0.2f)
                throw new InvalidOperationException($"Night-ops livery tint did not apply: {colProp}={tinted}.");
            Capture("livery-night-ops");
            yield return new WaitForEndOfFrame();

            plane.NetworkLiveryKey = new LiveryKey(0);
            yield return null;
            yield return null;
            bodyRenderer.GetPropertyBlock(block);
            var restored = block.GetColor(colProp);
            if (restored.r < 0.95f || block.GetTexture(texProp) != null)
                throw new InvalidOperationException($"Default livery did not restore cleanly: {colProp}={restored}, customTex={block.GetTexture(texProp)}.");

            var board = FindNode(plane, Bindings.CockpitBoard);
            var status = (board.Find(Bindings.CockpitAnnunciator) ?? board.Find(Bindings.StatusReadout))
                .GetComponent<TextMesh>();
            if (!status.text.Contains("NOMINAL"))
                throw new InvalidOperationException($"Expected NOMINAL MFD status before damage, got: {status.text}");

            var portWingGroup = FindNode(plane, "PortWingGroup_47").gameObject;
            var starElevonGroup = FindNode(plane, "StarElevonROT_50").gameObject;
            var canopyGroup = FindNode(plane, "Canopy_18").gameObject;
            var portNoClip = FindNode(plane, "PortNoClip_39").Find("PortNoClip_mat_Wyvern_ext2_0").GetComponent<Renderer>();
            var starNoClip = FindNode(plane, "PortNoClip_72").Find("PortNoClip_mat_Wyvern_ext2_0").GetComponent<Renderer>();
            var splitNose = FindNode(plane, "Split_nose").GetComponent<Renderer>();
            var aesaArray = FindNode(plane, "B1 | AESA \u2022 60 array modules and retainers").GetComponent<Renderer>();
            var splitWing2L = FindNode(plane, "Split_wing2_L").GetComponent<Renderer>();
            var wingSparsL = FindNode(plane, "B3 | Inner \u2022 split I beams and pierced ribs").GetComponent<Renderer>();
            var splitEngineL = FindNode(plane, "Split_engine_L").GetComponent<Renderer>();
            var engineCoreL = FindNode(plane, "B2 | Port \u2022 annular casing and heat shields").GetComponent<Renderer>();
            if (!portWingGroup.activeInHierarchy || !starElevonGroup.activeInHierarchy || !canopyGroup.activeInHierarchy ||
                portNoClip.forceRenderingOff || starNoClip.forceRenderingOff || splitNose.forceRenderingOff ||
                aesaArray.forceRenderingOff || splitWing2L.forceRenderingOff || wingSparsL.forceRenderingOff ||
                splitEngineL.forceRenderingOff || engineCoreL.forceRenderingOff)
                throw new InvalidOperationException("Visual groups or Milestone 11 renderers were unexpectedly hidden before damage.");

            var parts = plane.partLookup.Where(part => part != null).ToArray();
            var wingtipL = parts.Single(part => part.name == "wingtip_L");
            var elevatorR = parts.Single(part => part.name == "elevator_R");
            var nosePart = parts.Single(part => part.name == "nose");
            var wing2L = parts.Single(part => part.name == "wing2_L");
            var engineL = parts.Single(part => part.name == "engine_L");
            var starElevonMesh = FindNode(plane, "StarElevon_mat_Wyvern_ext2_0").GetComponent<Renderer>();

            wingtipL.Break(Vector3.zero, Vector3.zero);
            elevatorR.Break(Vector3.zero, Vector3.zero);
            yield return new WaitForSeconds(0.25f);

            if (!portWingGroup.activeInHierarchy || !starElevonGroup.activeInHierarchy)
                throw new InvalidOperationException("Animated parent transform was unexpectedly deactivated on detach.");
            if (!portNoClip.forceRenderingOff || starNoClip.forceRenderingOff)
                throw new InvalidOperationException($"PortNoClip parent disambiguation failed: port39Off={portNoClip.forceRenderingOff}, star72Off={starNoClip.forceRenderingOff}.");
            if (!starElevonMesh.forceRenderingOff)
                throw new InvalidOperationException("StarElevon_mat_Wyvern_ext2_0 was not hidden on elevator_R detach.");
            if (status.text.Contains("NOMINAL") || (!status.text.Contains("WING DMG") && !status.text.Contains("TAIL DMG")))
                throw new InvalidOperationException($"MFD status did not report combat damage: {status.text}");

            var debrisWingtip = GameObject.Find("WyvernDebris_wingtip_L");
            if (debrisWingtip == null || debrisWingtip.GetComponent<Rigidbody>() == null)
                throw new InvalidOperationException($"Expected detached physical debris WyvernDebris_wingtip_L with Rigidbody, got debris={debrisWingtip}, rb={debrisWingtip?.GetComponent<Rigidbody>()}.");

            nosePart.Break(Vector3.zero, Vector3.zero);
            yield return new WaitForSeconds(0.2f);
            if (!splitNose.forceRenderingOff || aesaArray.forceRenderingOff)
                throw new InvalidOperationException($"Nose detach interior check failed: Split_nose off={splitNose.forceRenderingOff}, AESA off={aesaArray.forceRenderingOff}.");
            var debrisNose = GameObject.Find("WyvernDebris_nose");
            if (debrisNose == null || debrisNose.GetComponent<Rigidbody>() == null)
                throw new InvalidOperationException("Missing WyvernDebris_nose physical debris rigidbody.");
            yield return new WaitForSeconds(0.65f);
            chaseTarget = new Vector3(0f, 0.0f, 8.8f);
            chaseCapture = new Vector3(-3.8f, 1.3f, 12.2f);
            yield return null;
            Capture("battle-damage-nose");
            yield return new WaitForEndOfFrame();

            wing2L.Break(Vector3.zero, Vector3.zero);
            yield return new WaitForSeconds(0.2f);
            if (!splitWing2L.forceRenderingOff || wingSparsL.forceRenderingOff)
                throw new InvalidOperationException($"Wing2_L detach interior check failed: Split_wing2_L off={splitWing2L.forceRenderingOff}, wingSparsL off={wingSparsL.forceRenderingOff}.");
            yield return new WaitForSeconds(0.65f);
            chaseTarget = new Vector3(-4.2f, 0.25f, -2.5f);
            chaseCapture = new Vector3(-6.8f, 2.8f, -5.8f);
            yield return null;
            Capture("battle-damage-wing");
            yield return new WaitForEndOfFrame();

            engineL.Break(Vector3.zero, Vector3.zero);
            yield return new WaitForSeconds(0.2f);
            var portFan = FindNode(plane, "Portfan_mat_Wyvern_Engine_0").GetComponent<Renderer>();
            var portInner = FindNode(plane, "PortengineInner_mat_Wyvern_Engine_0").GetComponent<Renderer>();
            var throatNode = FindNode(plane, Bindings.BurnerRing + "L").Find("Nozzle Throat");
            if (!splitEngineL.forceRenderingOff || engineCoreL.forceRenderingOff ||
                portFan.forceRenderingOff || portInner.forceRenderingOff ||
                (throatNode != null && throatNode.gameObject.activeInHierarchy))
                throw new InvalidOperationException($"Engine_L detach check failed: Split_engine_L off={splitEngineL.forceRenderingOff}, B2 core off={engineCoreL.forceRenderingOff}, fan off={portFan.forceRenderingOff}, inner off={portInner.forceRenderingOff}, throatActive={throatNode?.gameObject.activeInHierarchy}.");
            var debrisEngine = GameObject.Find("WyvernDebris_engine_L");
            if (debrisEngine == null || debrisEngine.GetComponent<Rigidbody>() == null)
                throw new InvalidOperationException("Missing WyvernDebris_engine_L physical debris rigidbody.");
            yield return new WaitForSeconds(0.65f);
            chaseTarget = new Vector3(-1.1f, 0.4f, -6.5f);
            chaseCapture = new Vector3(-4.8f, 2.2f, -9.8f);
            yield return null;
            Capture("battle-damage-engine");
            yield return new WaitForEndOfFrame();

            // C11 verification: fuel cell, overhead feed, engine union, saddle hoops, root receivers, and detached C5 skin.
            var engineSkinL = FindNode(plane, "C5 | engine_L layered skin").GetComponent<Renderer>();
            if (!engineSkinL.forceRenderingOff)
                throw new InvalidOperationException("C5 | engine_L layered skin remained visible after engine_L detach.");
            foreach (var keptName in new[]
            {
                "Fuel | Center cell",
                "Fuel | Overhead feed L",
                "Fuel | Engine union L",
                "C8 | Frame | Saddle hoops",
                "C5 | Root receivers L",
                "XR | Systems and root fittings L",
            })
            {
                var r = FindNode(plane, keptName).GetComponent<Renderer>();
                if (r == null || r.forceRenderingOff)
                    throw new InvalidOperationException($"Expected C11 retained mesh {keptName} to stay visible after engine_L detach.");
            }

            var wing1L = parts.Single(part => part.name == "wing1_L");
            var intakeL = parts.Single(part => part.name == "intake_L");
            wing1L.Break(Vector3.zero, Vector3.zero);
            intakeL.Break(Vector3.zero, Vector3.zero);
            yield return new WaitForSeconds(0.2f);
            foreach (var hiddenName in new[]
            {
                "Split_wing1_L",
                "C5 | Wing lugs L",
                "Split_intake_L",
                "C5 | intake_L layered skin",
            })
            {
                var r = FindNode(plane, hiddenName).GetComponent<Renderer>();
                if (r == null || !r.forceRenderingOff)
                    throw new InvalidOperationException($"Expected C11 mesh {hiddenName} to hide on wing1_L/intake_L detach.");
            }
            foreach (var keptName in new[]
            {
                "C5 | Root receivers L",
                "XR | Systems and root fittings L",
                "Fuel | Shoulder L",
                "XR | S duct L",
            })
            {
                var r = FindNode(plane, keptName).GetComponent<Renderer>();
                if (r == null || r.forceRenderingOff)
                    throw new InvalidOperationException($"Expected C11 retained mesh {keptName} to stay visible on wing1_L/intake_L detach.");
            }
            yield return new WaitForSeconds(0.65f);
            chaseTarget = new Vector3(-0.6f, 0.55f, -3.2f);
            chaseCapture = new Vector3(-4.5f, 3.6f, -6.2f);
            yield return null;
            Capture("battle-damage-root-fuel");
            yield return new WaitForEndOfFrame();

            chaseTarget = new Vector3(0f, 0.5f, -6f);
            chaseCapture = new Vector3(11f, 3.5f, -12f);
            yield return null;
            Capture("battle-damage");
            yield return new WaitForEndOfFrame();

            var fusR = parts.FirstOrDefault(part => part.name == "fuselage_R");
            var critField = AccessTools.Field(typeof(UnitPart), "criticalPart");
            if (fusR != null && critField != null && !(bool)critField.GetValue(fusR))
            {
                fusR.Break(Vector3.zero, Vector3.zero);
                yield return new WaitForSeconds(0.2f);
                var splitFusR = FindNode(plane, "Split_fuselage_R").GetComponent<Renderer>();
                var fusRSkin = FindNode(plane, "C5 | fuselage_R layered skin").GetComponent<Renderer>();
                var centerFuel = FindNode(plane, "Fuel | Center cell").GetComponent<Renderer>();
                var saddleHoops = FindNode(plane, "C8 | Frame | Saddle hoops").GetComponent<Renderer>();
                if (!splitFusR.forceRenderingOff || !fusRSkin.forceRenderingOff || centerFuel.forceRenderingOff || saddleHoops.forceRenderingOff)
                    throw new InvalidOperationException($"fuselage_R C11 fuel check failed: splitOff={splitFusR.forceRenderingOff}, skinOff={fusRSkin.forceRenderingOff}, fuelOff={centerFuel.forceRenderingOff}, hoopsOff={saddleHoops.forceRenderingOff}.");
                yield return new WaitForSeconds(0.65f);
                chaseTarget = new Vector3(0f, 0.7f, -1.5f);
                chaseCapture = new Vector3(-3.8f, 4.4f, -4.6f);
                yield return null;
                Capture("battle-damage-spine-fuel");
                yield return new WaitForEndOfFrame();
            }

            // UnitPart.Break() permanently detaches parts in Nuclear Option (non-lethal Repair() is covered by CheckDamageZones).
            foreach (var pylonName in new[] { "PortOptionalPylon1_265", "PortOptionalPylon2_264", "StarOptionalPylon1_266", "StarOptionalPylon2_267" })
            {
                var pylonRenderer = FindNode(plane, pylonName).GetComponentInChildren<MeshRenderer>(true);
                if (pylonRenderer == null || pylonRenderer.enabled)
                    throw new InvalidOperationException($"Empty optional wing pylon {pylonName} became enabled after damage.");
            }

            var closedCanopyRot = canopyGroup.transform.localRotation;
            plane.StartEjectionSequence();
            var deadline = Time.realtimeSinceStartup + 8f;
            while (plane.pilots.Any(item => item == null || !item.ejected) ||
                   Quaternion.Angle(closedCanopyRot, canopyGroup.transform.localRotation) < 20f)
            {
                CheckDeadline(deadline, "Parked exit / canopy open did not complete.");
                yield return null;
            }
            yield return new WaitForSeconds(0.15f);
            var canopyOpenAngle = Quaternion.Angle(closedCanopyRot, canopyGroup.transform.localRotation);
            if (!canopyGroup.activeInHierarchy || canopyOpenAngle < 20f)
                throw new InvalidOperationException($"Canopy_18 vanished or did not open on parked exit: active={canopyGroup.activeInHierarchy}, openAngle={canopyOpenAngle:F1} deg.");
            if (plane.pilots.Any(item => item.gameObject.activeSelf))
                throw new InvalidOperationException("Seated pilot visuals remained active after parked cockpit exit.");
            var dismountedCount = FindObjectsOfType<PilotDismounted>().Length;
            if (dismountedCount < 2)
                throw new InvalidOperationException($"Expected >=2 dismounted pilots on tandem parked exit, found {dismountedCount}.");
            chaseTarget = new Vector3(0f, 0.8f, 5.8f);
            chaseCapture = new Vector3(5.2f, 2.0f, 6.8f);
            CameraStateManager.i.SwitchState(CameraStateManager.i.chaseState);
            yield return null;
            Capture("parked-exit-canopy-open");
            yield return new WaitForEndOfFrame();
            chaseCapture = Vector3.zero;
            chaseTarget = Vector3.zero;
            Logger.LogInfo($"Damage and livery verified: slime lights={slimeRenderers.Length}, night-ops tint={tinted.r:F2}, detached PortWingGroup_47 & StarElevonROT_50, MFD status updated, parked exit canopy open ({canopyOpenAngle:F1} deg) with {dismountedCount} dismounted pilots.");
        }

        private IEnumerable<object> CheckDamageZones(Aircraft plane)
        {
            var deadline = Time.realtimeSinceStartup + 15f;
            StatusDisplay statusDisplay = null;
            while (Time.realtimeSinceStartup < deadline)
            {
                statusDisplay = FindObjectsOfType<StatusDisplay>().FirstOrDefault(sd =>
                    ReferenceEquals(AccessTools.Field(typeof(StatusDisplay), "aircraft")?.GetValue(sd), plane))
                    ?? (FlightHud.i != null && FlightHud.i.statusAnchor != null
                        ? FlightHud.i.statusAnchor.GetComponentInChildren<StatusDisplay>(true)
                        : null);
                if (statusDisplay != null)
                    break;
                yield return null;
            }
            if (statusDisplay == null)
                throw new InvalidOperationException("StatusDisplay did not spawn for player Wyvern.");

            var controller = statusDisplay.GetComponent("WyvernStatusDisplayController")
                ?? throw new InvalidOperationException("Missing WyvernStatusDisplayController on StatusDisplay.");

            var statusDisplays = (IList)AccessTools.Field(typeof(StatusDisplay), "statusDisplays").GetValue(statusDisplay);
            var bgImage = (UnityEngine.UI.Image)AccessTools.Field(typeof(StatusDisplay), "aircraftBackground").GetValue(statusDisplay);
            var partImageField = AccessTools.Field(typeof(PartStatusDisplay), "partImage");
            var unitPartField = AccessTools.Field(typeof(PartStatusDisplay), "unitPart");
            var condField = AccessTools.Field(typeof(PartStatusDisplay), "displayCondition");
            var redThreshField = AccessTools.Field(typeof(PartStatusDisplay), "redStatusThreshold");
            var displayDamageMethod = AccessTools.DeclaredMethod(typeof(StatusDisplay), "DisplayDamage");

            var gearOverlays = statusDisplay.transform.Find("WyvernGearOverlays");
            var detachedRoot = statusDisplay.transform.Find("WyvernDetachedMarkers");
            var jamBadgeL = statusDisplay.transform.Find("WyvernJamBadgeL")?.gameObject;
            var jamBadgeR = statusDisplay.transform.Find("WyvernJamBadgeR")?.gameObject;
            var board = plane.GetComponentsInChildren<Transform>(true).FirstOrDefault(n => n.name == Bindings.CockpitBoard);
            var mfdRoot = board?.Find(Bindings.IntegratedMfd);
            var mfdEngL = mfdRoot?.Find("Engine damage L")?.GetComponent<Renderer>();
            var mfdEngR = mfdRoot?.Find("Engine damage R")?.GetComponent<Renderer>();

            int passed = 0, failed = 0, total = 0, bindMissing = 0, repairStuck = 0;

            void Record(bool ok, string tag, string detail)
            {
                total++;
                if (ok)
                {
                    passed++;
                    Logger.LogInfo($"ZONE_PASS [{tag}] {detail}");
                }
                else
                {
                    failed++;
                    Logger.LogWarning($"ZONE_FAIL [{tag}] {detail}");
                }
            }

            // Audit 1: Binding inventory across all PartStatusDisplay entries
            var psdEntries = new List<(string Name, PartStatusDisplay Psd, UnityEngine.UI.Image Img, UnitPart Part)>();
            for (var i = 0; i < statusDisplays.Count; i++)
            {
                var psd = (PartStatusDisplay)statusDisplays[i];
                var img = psd != null ? (UnityEngine.UI.Image)partImageField.GetValue(psd) : null;
                var up = psd != null ? (UnitPart)unitPartField.GetValue(psd) : null;
                var red = psd != null ? (float)redThreshField.GetValue(psd) : -1f;
                var imgName = img != null ? img.gameObject.name : $"NULL_{i}";
                var texFmt = img?.sprite?.texture != null ? img.sprite.texture.format.ToString() : "NONE";
                var sprName = img?.sprite != null ? img.sprite.name : "NONE";
                Logger.LogInfo($"BIND [{i:D2}] img={imgName} unitPart={(up != null ? up.name : "NULL")} sprite={sprName} fmt={texFmt} redThresh={red:F2}");
                if (img == null || up == null)
                {
                    bindMissing++;
                    Logger.LogWarning($"BIND_FAIL [{i:D2}] img={imgName} unitPart={(up != null ? up.name : "NULL")}");
                }
                psdEntries.Add((imgName, psd, img, up));
            }

            List<(string Name, Color Col, string Fmt)> LitHudZones()
            {
                var list = new List<(string, Color, string)>();
                foreach (var entry in psdEntries)
                {
                    if (entry.Img == null || !entry.Img.enabled || !entry.Img.gameObject.activeInHierarchy)
                        continue;
                    if (entry.Img.color.a > 0.02f)
                    {
                        var fmt = entry.Img.sprite?.texture != null ? entry.Img.sprite.texture.format.ToString() : "NONE";
                        list.Add((entry.Name, entry.Img.color, fmt));
                    }
                }
                return list;
            }

            List<string> LitGearOverlays()
            {
                var list = new List<string>();
                if (gearOverlays == null) return list;
                for (var i = 0; i < gearOverlays.childCount; i++)
                {
                    var img = gearOverlays.GetChild(i).GetComponent<UnityEngine.UI.Image>();
                    if (img != null && img.enabled) list.Add(img.gameObject.name);
                }
                return list;
            }

            List<string> ActiveDetached()
            {
                var list = new List<string>();
                if (detachedRoot == null) return list;
                for (var i = 0; i < detachedRoot.childCount; i++)
                {
                    var ch = detachedRoot.GetChild(i).gameObject;
                    if (ch.activeSelf) list.Add(ch.name);
                }
                return list;
            }

            // Look forward/slightly down at dark glareshield for crisp HUD StatusDisplay captures
            cockpitLook = new Vector2(8f, 0f);
            yield return null;
            yield return null;

            // Audit 2: Baseline clean check
            var baseLit = LitHudZones();
            var baseGears = LitGearOverlays();
            var baseDet = ActiveDetached();
            var baseOk = baseLit.Count == 0 && baseGears.Count == 0 && baseDet.Count == 0 &&
                         !(jamBadgeL != null && jamBadgeL.activeSelf) &&
                         !(jamBadgeR != null && jamBadgeR.activeSelf) &&
                         !(mfdEngL != null && mfdEngL.enabled) &&
                         !(mfdEngR != null && mfdEngR.enabled);
            Record(baseOk, "baseline", $"lit=[{string.Join(",", baseLit.Select(x => x.Name))}] gears=[{string.Join(",", baseGears)}] det=[{string.Join(",", baseDet)}] mfdL={mfdEngL?.enabled} mfdR={mfdEngR?.enabled}");

            // Expected HUD zone mapping for every UnitPart on Wyvern
            var expectedMap = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "intake_L", "gearbay_L" }, { "intake_R", "gearbay_R" },
                { "flap_L", "wing1_L" }, { "wing1_FL", "wing1_L" },
                { "flap_R", "wing1_R" }, { "wing1_FR", "wing1_R" },
                { "aileron_L", "wing2_L" }, { "wing2_FL", "wing2_L" },
                { "aileron_R", "wing2_R" }, { "wing2_FR", "wing2_R" },
            };

            string ExpectedZoneFor(UnitPart part)
            {
                if (part.gameObject == plane.gameObject)
                    return "Multirole1";
                return expectedMap.TryGetValue(part.name, out var mapped) ? mapped : part.name;
            }

            var captureSet = new HashSet<string>(StringComparer.Ordinal)
            {
                "nose", "engine_L", "wing1_L", "wing2_L", "wingtip_L", "elevator_R", "intake_L", "fuselage_R"
            };

            var operableField = AccessTools.Field(typeof(Turbojet), "operable");
            var sortedParts = plane.partLookup.Where(p => p != null).Distinct().OrderBy(p => p.name, StringComparer.Ordinal).ToArray();
            Logger.LogInfo($"Auditing {sortedParts.Length} UnitParts in plane.partLookup...");

            // Audit 3: Isolated damage & repair across ALL UnitParts
            foreach (var part in sortedParts)
            {
                var expectedZone = ExpectedZoneFor(part);
                var safeName = part.gameObject == plane.gameObject ? "root_Multirole1" : part.name;

                // Apply non-lethal damage cleanly around ~50 HP
                part.ApplyDamage(45f, 0f, 0f, 0f);
                if (part.hitPoints > 65f)
                {
                    part.hitPoints = 50f;
                    part.ApplyDamage(1f, 0f, 0f, 0f);
                }
                yield return null;
                yield return null;

                var lit = LitHudZones();
                var bgAlpha = bgImage != null ? bgImage.color.a : 0f;
                var gears = LitGearOverlays();
                var det = ActiveDetached();
                var jamL = jamBadgeL != null && jamBadgeL.activeSelf;
                var jamR = jamBadgeR != null && jamBadgeR.activeSelf;
                var mfdL = mfdEngL != null && mfdEngL.enabled;
                var mfdR = mfdEngR != null && mfdEngR.enabled;

                var litNames = lit.Select(x => x.Name).ToArray();
                var hasExpected = litNames.Contains(expectedZone);
                var unexpected = litNames.Where(n => n != expectedZone).ToArray();
                var expectJamL = part.name == "wingtip_L";
                var expectJamR = part.name == "wingtip_R";
                var expectMfdL = part.name == "engine_L" && engines.Any(e => e != null && e.name == "engine_L" && !(bool)operableField.GetValue(e));
                var expectMfdR = part.name == "engine_R" && engines.Any(e => e != null && e.name == "engine_R" && !(bool)operableField.GetValue(e));
                var extraFlagsOk = gears.Count == 0 && det.Count == 0 && jamL == expectJamL && jamR == expectJamR && mfdL == expectMfdL && mfdR == expectMfdR;
                var ok = hasExpected && unexpected.Length == 0 && bgAlpha > 0.1f && extraFlagsOk;
                var litDesc = string.Join(",", lit.Select(x => $"{x.Name}(rgb={x.Col.r:F2}/{x.Col.g:F2}/{x.Col.b:F2} a={x.Col.a:F2} {x.Fmt})"));
                Record(ok, $"part:{safeName}", $"hp={part.hitPoints:F1} detached={part.IsDetached()} expect={expectedZone} bgA={bgAlpha:F2} lit=[{litDesc}] jam=({jamL},{jamR}) mfd=({mfdL},{mfdR}) det=[{string.Join(",", det)}] gears=[{string.Join(",", gears)}]");

                if (captureSet.Contains(part.name) || part.gameObject == plane.gameObject)
                {
                    Capture("dmg-" + safeName);
                    yield return new WaitForEndOfFrame();
                }

                // Repair and verify full cleanup
                part.Repair();
                yield return null;
                yield return null;

                var postLit = LitHudZones();
                var postJamL = jamBadgeL != null && jamBadgeL.activeSelf;
                var postJamR = jamBadgeR != null && jamBadgeR.activeSelf;
                var postMfdL = mfdEngL != null && mfdEngL.enabled;
                var postMfdR = mfdEngR != null && mfdEngR.enabled;
                if (postLit.Count > 0 || postJamL || postJamR || postMfdL || postMfdR)
                {
                    repairStuck++;
                    Logger.LogWarning($"REPAIR_FAIL [{safeName}] remained lit=[{string.Join(",", postLit.Select(x => $"{x.Name}(a={x.Col.a:F2})"))}] jam=({postJamL},{postJamR}) mfd=({postMfdL},{postMfdR})");
                    // Clean slate for subsequent part isolation checks
                    foreach (var entry in psdEntries)
                    {
                        if (entry.Img != null) entry.Img.color = new Color(1f, 1f, 0f, 0f);
                        if (entry.Psd != null) condField.SetValue(entry.Psd, 1f);
                    }
                    yield return null;
                }
            }

            // Audit 4: Independent Engine Failures (HUD + Cockpit MFD)
            cockpitLook = new Vector2(36f, 0f);
            yield return null;
            yield return null;

            var engLComp = engines.FirstOrDefault(e => e != null && e.name == "engine_L");
            var engRComp = engines.FirstOrDefault(e => e != null && e.name == "engine_R");

            if (engLComp != null && engRComp != null)
            {
                operableField.SetValue(engLComp, false);
                engLComp.damageFactor = 0f;
                yield return null;
                yield return null;
                yield return null;

                var litL = LitHudZones().Select(x => x.Name).ToArray();
                var mfdL = mfdEngL != null && mfdEngL.enabled;
                var mfdR = mfdEngR != null && mfdEngR.enabled;
                Record(litL.Contains("engine_L") && !litL.Contains("engine_R") && litL.Length == 1 && mfdL && !mfdR,
                    "engineFail:L", $"hud=[{string.Join(",", litL)}] mfd=({mfdL},{mfdR})");
                Capture("dmg-mfd-engine-L");
                yield return new WaitForEndOfFrame();

                operableField.SetValue(engLComp, true);
                engLComp.damageFactor = 1f;
                yield return null;
                yield return null;
                yield return null;

                var clrL = LitHudZones();
                var mfdClrL = !(mfdEngL != null && mfdEngL.enabled) && !(mfdEngR != null && mfdEngR.enabled);
                Record(clrL.Count == 0 && mfdClrL, "engineRestore:L", $"hud=[{string.Join(",", clrL.Select(x => x.Name))}] mfd=({mfdEngL?.enabled},{mfdEngR?.enabled})");

                operableField.SetValue(engRComp, false);
                engRComp.damageFactor = 0f;
                yield return null;
                yield return null;
                yield return null;

                var litR = LitHudZones().Select(x => x.Name).ToArray();
                mfdL = mfdEngL != null && mfdEngL.enabled;
                mfdR = mfdEngR != null && mfdEngR.enabled;
                Record(litR.Contains("engine_R") && !litR.Contains("engine_L") && litR.Length == 1 && !mfdL && mfdR,
                    "engineFail:R", $"hud=[{string.Join(",", litR)}] mfd=({mfdL},{mfdR})");
                Capture("dmg-mfd-engine-R");
                yield return new WaitForEndOfFrame();

                operableField.SetValue(engRComp, true);
                engRComp.damageFactor = 1f;
                yield return null;
                yield return null;
                yield return null;

                var clrR = LitHudZones();
                var mfdClrR = !(mfdEngL != null && mfdEngL.enabled) && !(mfdEngR != null && mfdEngR.enabled);
                Record(clrR.Count == 0 && mfdClrR, "engineRestore:R", $"hud=[{string.Join(",", clrR.Select(x => x.Name))}] mfd=({mfdEngL?.enabled},{mfdEngR?.enabled})");
            }

            // Audit 5: Folded-Wing Damage Zone Check
            cockpitLook = new Vector2(8f, 0f);
            var motion = plane.GetComponent("WyvernMotion");
            if (motion != null)
            {
                var mTrav = Traverse.Create(motion);
                mTrav.Field("manualWingOverride").SetValue(true);
                mTrav.Field("manualWingTarget").SetValue(0f);
                mTrav.Method("SetHealthyWingTargets", 0f, "damage zone folded test").GetValue();
                var foldDeadline = Time.realtimeSinceStartup + 6f;
                while (Time.realtimeSinceStartup < foldDeadline)
                {
                    var state = mTrav.Property("CurrentWingState").GetValue();
                    var ld = (float)Traverse.Create(state).Field("LeftDisplay").GetValue();
                    var rd = (float)Traverse.Create(state).Field("RightDisplay").GetValue();
                    if (ld < 0.05f && rd < 0.05f) break;
                    yield return null;
                }
                var wtL = sortedParts.FirstOrDefault(p => p.name == "wingtip_L");
                if (wtL != null)
                {
                    wtL.ApplyDamage(45f, 0f, 0f, 0f);
                    yield return null;
                    yield return null;
                    var fLit = LitHudZones();
                    var fNames = fLit.Select(x => x.Name).ToArray();
                    var fSpr = psdEntries.FirstOrDefault(x => x.Name == "wingtip_L").Img?.sprite;
                    Record(fNames.Length == 1 && fNames[0] == "wingtip_L" &&
                           (jamBadgeL != null && jamBadgeL.activeSelf) &&
                           !(jamBadgeR != null && jamBadgeR.activeSelf),
                        "folded:wingtip_L", $"lit=[{string.Join(",", fNames)}] spr={fSpr?.name} rect={fSpr?.textureRect} jamL={jamBadgeL?.activeSelf} jamR={jamBadgeR?.activeSelf}");
                    Capture("dmg-wingtip-L-folded");
                    yield return new WaitForEndOfFrame();
                    wtL.Repair();
                    yield return null;
                    yield return null;
                }
                mTrav.Field("manualWingTarget").SetValue(1f);
                mTrav.Method("SetHealthyWingTargets", 1f, "damage zone spread restore").GetValue();
                yield return null;
            }

            // Audit 6: Independent Landing Gear Break (kinematic runway guard so plane doesn't smash nose/wings)
            if (plane.rb != null) plane.rb.isKinematic = true;
            var breakWheelMethod = AccessTools.DeclaredMethod(typeof(LandingGear), "BreakWheel");
            var gearsList = (wheels ?? Array.Empty<LandingGear>()).Where(g => g != null).OrderBy(g => g.name, StringComparer.Ordinal).ToArray();
            if (gearsList.Length != 3)
                Record(false, "gear:count", $"expected 3 landing gears, found {gearsList.Length}");
            foreach (var g in gearsList)
            {
                var gearName = g.name;
                breakWheelMethod.Invoke(g, null);
                yield return null;
                yield return null;

                var litG = LitGearOverlays();
                var litH = LitHudZones().Select(x => x.Name).ToArray();
                Record(litG.Count == 1 && litG[0] == gearName && litH.Length == 0,
                    $"gear:{gearName}", $"gearOverlays=[{string.Join(",", litG)}] extraHud=[{string.Join(",", litH)}]");
                if (gearName == "gear_L_sprung")
                {
                    Capture("dmg-gear-L");
                    yield return new WaitForEndOfFrame();
                }

                // Clear Broken flag cleanly for the next isolated gear check
                var gearEntriesObj = (IList)AccessTools.Field(controller.GetType(), "gearEntries").GetValue(controller);
                for (var gi = 0; gi < gearEntriesObj.Count; gi++)
                {
                    var boxed = gearEntriesObj[gi];
                    var flags = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                    var fBroken = boxed.GetType().GetField("Broken", flags) ?? boxed.GetType().GetField("Item3", flags);
                    if (fBroken != null)
                    {
                        fBroken.SetValue(boxed, false);
                        if (boxed.GetType().IsValueType)
                            gearEntriesObj[gi] = boxed;
                    }
                }
                yield return null;
            }

            Logger.LogInfo($"Damage zones audit complete: passed={passed}/{total}, failed={failed}, bindMissing={bindMissing}, repairStuck={repairStuck}");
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

            manager.SetActiveStation((byte)emlIndex);
            CombatHUD.i?.ShowWeaponStation(stations[emlIndex]);
            yield return new WaitForSeconds(0.6f);
            var reclosedHatch = Quaternion.Angle(closedHatch, gunHatch.localRotation);
            if (reclosedHatch > 1.0f)
                throw new InvalidOperationException($"Gun hatch remained open after deselecting cannon ({reclosedHatch:F1} deg).");

            var emlIcon = stations[emlIndex].WeaponInfo.weaponIcon;
            if (emlIcon == null || emlIcon.name != "weaponIcon_X02S_EML" ||
                emlIcon.texture == null || emlIcon.texture.width < 256 || emlIcon.texture.height < 128)
                throw new InvalidOperationException($"Unexpected EML weaponIcon: {(emlIcon == null ? "null" : $"{emlIcon.name} ({emlIcon.texture?.width}x{emlIcon.texture?.height})")}.");
            yield return null;
            yield return null;
            Capture("eml-hud-icon");
            yield return new WaitForEndOfFrame();

            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("X02S_PROBE_EXPECT_MUSIC")))
            {
                var musicComp = Resources.FindObjectsOfTypeAll<MonoBehaviour>()
                    .FirstOrDefault(c => c != null && c.GetType().Name == "WyvernMusicController")
                    ?? throw new InvalidOperationException("Missing WyvernMusicController component.");
                var trav = Traverse.Create(musicComp);
                var musicDeadline = Time.realtimeSinceStartup + 6f;
                int tracks = 0;
                bool playing = false;
                float clipLen = 0f;
                bool hasMixer = false;
                while (Time.realtimeSinceStartup < musicDeadline)
                {
                    tracks = trav.Property<int>("LoadedTrackCount").Value;
                    playing = trav.Property<bool>("IsPlayingCustomTrack").Value;
                    clipLen = trav.Property<float>("CurrentClipLength").Value;
                    hasMixer = trav.Property<bool>("HasMusicMixer").Value;
                    if (tracks >= 1 && playing && clipLen > 0.2f && hasMixer)
                        break;
                    yield return null;
                }
                if (tracks < 1 || !playing || clipLen <= 0.2f || !hasMixer)
                    throw new InvalidOperationException($"Custom soundtrack verification failed: tracks={tracks}, playing={playing}, length={clipLen:F2}s, mixer={hasMixer}.");
                Logger.LogInfo($"Custom soundtrack verified: tracks={tracks}, playing={playing}, length={clipLen:F2}s, mixer={hasMixer}.");
            }

            var parts = plane.partLookup.Where(p => p != null).ToArray();
            var allWeaponNodes = plane.GetComponentsInChildren<Transform>(true)
                .Concat(parts.SelectMany(part => part.GetComponentsInChildren<Transform>(true)))
                .Distinct().ToArray();
            var gunHpNode = allWeaponNodes.FirstOrDefault(n => n.name == "gun")
                ?? throw new InvalidOperationException("Missing gun hardpoint transform.");
            var gunLocal = plane.transform.InverseTransformPoint(gunHpNode.position);
            if (gunLocal.x < -0.85f || gunLocal.x > -0.60f || gunLocal.y < 0.15f || gunLocal.y > 0.35f || gunLocal.z < 3.60f || gunLocal.z > 4.10f)
                throw new InvalidOperationException($"Gun hardpoint is not aligned to port barrel: local={gunLocal:F3}.");
            var muzzleFlashNode = FindStationMuzzleFlash(stations[gunIndex]);
            var flashLocal = plane.transform.InverseTransformPoint(muzzleFlashNode.position);
            if (flashLocal.x < -0.85f || flashLocal.x > -0.60f || flashLocal.y < 0.18f || flashLocal.y > 0.40f || flashLocal.z < 4.40f || flashLocal.z > 4.85f)
                throw new InvalidOperationException($"27mm muzzleFlash is not aligned to port barrel tip: local={flashLocal:F3}.");

            Logger.LogInfo($"Weapons verified: EML equipped (ammo={stations[emlIndex].Ammo}, icon={emlIcon.name} {emlIcon.texture.width}x{emlIcon.texture.height}), deployed (door={doorAngle:F1} deg), gun hatch opened ({hatchAngle:F1} deg)/closed ({reclosedHatch:F1} deg), port gun={gunLocal:F3}, muzzleFlash={flashLocal:F3}, railgun stowed.");
            var wing1 = parts.Single(p => p.name == "wing1_L");
            var cockpit = parts.Single(p => p.name == "cockpit");
            var wing1Tol = Traverse.Create(wing1).Field<ArmorProperties>("armorProperties").Value.pierceTolerance;
            var cockpitTol = Traverse.Create(cockpit).Field<ArmorProperties>("armorProperties").Value.pierceTolerance;
            if (wing1Tol <= 0f || cockpitTol <= 0f || wing1Tol >= cockpitTol)
                throw new InvalidOperationException($"Unexpected armor tuning: wing1_L pierceTol={wing1Tol:F1}, cockpit pierceTol={cockpitTol:F1}.");

            var spreadBounds = LocalColliderEnvelope(plane, parts);
            if (spreadBounds.size.x < 17.5f || spreadBounds.size.z < 21.5f)
                throw new InvalidOperationException($"Spread airframe hitbox envelope too small: {spreadBounds.size:F2}.");

            var worldToPlaneCols = plane.transform.worldToLocalMatrix;
            Bounds ExactPartColliderBounds(string partName)
            {
                var part = parts.Single(p => p.name == partName);
                var col = part.GetComponent<MeshCollider>()
                    ?? throw new InvalidOperationException($"Missing MeshCollider on {partName}.");
                if (!col.enabled || !col.convex || col.sharedMesh == null)
                    throw new InvalidOperationException($"MeshCollider on {partName} invalid: enabled={col.enabled}, convex={col.convex}, mesh={col.sharedMesh}.");
                var toPlane = worldToPlaneCols * col.transform.localToWorldMatrix;
                var verts = col.sharedMesh.vertices;
                var b = new Bounds(toPlane.MultiplyPoint3x4(verts[0]), Vector3.zero);
                for (var vi = 1; vi < verts.Length; vi++)
                    b.Encapsulate(toPlane.MultiplyPoint3x4(verts[vi]));
                return b;
            }
            Bounds nozzleLBounds = default;
            Bounds engineLBounds = default;
            foreach (var sfx in new[] { "L", "R" })
            {
                var nb = ExactPartColliderBounds($"nozzle_{sfx}");
                if (nb.min.y < 0.08f || nb.min.z < -9.38f || nb.max.z > -8.28f || Mathf.Abs(nb.min.x) > 1.48f || Mathf.Abs(nb.max.x) > 1.48f)
                    throw new InvalidOperationException($"nozzle_{sfx} collider out of tight bounds: min={nb.min:F3}, max={nb.max:F3}.");
                var eb = ExactPartColliderBounds($"engine_{sfx}");
                if (eb.min.y < -0.36f || eb.min.z < -8.28f || eb.max.z > -4.88f)
                    throw new InvalidOperationException($"engine_{sfx} collider out of tight bounds: min={eb.min:F3}, max={eb.max:F3}.");
                var gb = ExactPartColliderBounds($"gearbay_{sfx}");
                if (gb.min.y < -0.66f || gb.min.z < -4.86f || Mathf.Abs(gb.min.x) > 1.72f || Mathf.Abs(gb.max.x) > 1.72f)
                    throw new InvalidOperationException($"gearbay_{sfx} collider out of tight bounds: min={gb.min:F3}, max={gb.max:F3}.");
                var ib = ExactPartColliderBounds($"intake_{sfx}");
                if (Mathf.Abs(ib.min.x) > 1.72f || Mathf.Abs(ib.max.x) > 1.72f)
                    throw new InvalidOperationException($"intake_{sfx} collider out of tight bounds: min={ib.min:F3}, max={ib.max:F3}.");
                var tb = ExactPartColliderBounds($"tail_{sfx}");
                if (tb.min.y < -0.02f)
                    throw new InvalidOperationException($"tail_{sfx} collider hangs low: min={tb.min:F3}, max={tb.max:F3}.");
                var elvb = ExactPartColliderBounds($"elevator_{sfx}");
                if (elvb.min.y < 0.38f || Mathf.Abs(elvb.min.x) > 4.00f || Mathf.Abs(elvb.max.x) > 4.00f)
                    throw new InvalidOperationException($"elevator_{sfx} collider out of tight bounds: min={elvb.min:F3}, max={elvb.max:F3}.");
                var fb = ExactPartColliderBounds($"flap_{sfx}");
                if (fb.min.y < 0.18f)
                    throw new InvalidOperationException($"flap_{sfx} collider hangs low: min={fb.min:F3}, max={fb.max:F3}.");
                var ab = ExactPartColliderBounds($"aileron_{sfx}");
                if (ab.min.y < 0.18f)
                    throw new InvalidOperationException($"aileron_{sfx} collider hangs low: min={ab.min:F3}, max={ab.max:F3}.");
                if (sfx == "L")
                {
                    nozzleLBounds = nb;
                    engineLBounds = eb;
                }
            }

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
            CameraStateManager.i.SwitchState(CameraStateManager.i.chaseState);
            chaseTarget = new Vector3(0f, 0f, -2.0f);
            chaseCapture = new Vector3(0f, 14.5f, -5.5f);
            yield return null;
            Capture("parked-weapons-folded");
            yield return new WaitForEndOfFrame();
            chaseCapture = Vector3.zero;
            chaseTarget = Vector3.zero;

            ToggleCosmetic(plane, false, true);
            yield return new WaitForSeconds(2.5f);
            if (wingtipCols.Any(c => !c.enabled))
                throw new InvalidOperationException("Outer wingtip hitboxes did not re-enable after wings spread.");

            Logger.LogInfo($"Hitboxes verified: spread={spreadBounds.size.x:F2}m x {spreadBounds.size.z:F2}m, folded span={foldedBounds.size.x:F2}m, " +
                $"nozzle_L minY={nozzleLBounds.min.y:F3} minZ={nozzleLBounds.min.z:F3}, engine_L minY={engineLBounds.min.y:F3} minZ={engineLBounds.min.z:F3}, " +
                $"armor pierceTol wing1_L={wing1Tol:F1}/cockpit={cockpitTol:F1}.");

            var tailHook = plane.GetComponentInChildren<TailHook>(true) ??
                parts.Select(p => p.GetComponentInChildren<TailHook>(true)).FirstOrDefault(h => h != null);
            if (tailHook == null)
                throw new InvalidOperationException("TailHook was not equipped for the weapons probe.");
            var hiddenRenderers = tailHook.GetComponentsInChildren<Renderer>(true);
            if (hiddenRenderers.Length == 0 || hiddenRenderers.Any(r => r.enabled))
                throw new InvalidOperationException("Stock TailHook renderer remained visible.");

            var hookDeployedAmount = AccessTools.Field(typeof(TailHook), "deployedAmount");
            var hookDeployedFlag = AccessTools.Field(typeof(TailHook), "deployed");
            var scrapeSourceField = AccessTools.Field(typeof(Aircraft), "scrapeSource");
            var sparksEmitterField = AccessTools.Field(typeof(Aircraft), "sparksEmitter");
            bool IsScraping()
            {
                var src = scrapeSourceField.GetValue(plane) as UnityEngine.Object;
                var emitter = sparksEmitterField.GetValue(plane) as UnityEngine.Object;
                var playing = src != null && Traverse.Create(src).Property<bool>("isPlaying").Value;
                var particles = emitter != null ? Traverse.Create(emitter).Property<int>("particleCount").Value : 0;
                return playing || particles > 0;
            }

            var initialAmount = (float)hookDeployedAmount.GetValue(tailHook);
            if (!Mathf.Approximately(initialAmount, 0f) || tailHook.enabled || IsScraping())
                throw new InvalidOperationException($"TailHook scraped on spawn: deployedAmount={initialAmount:F3}, enabled={tailHook.enabled}, scraping={IsScraping()}.");

            var hookDoor = FindNode(plane, "LandingHookDoor_83");
            var stowedHookDoor = hookDoor.localRotation;
            hookDeployedAmount.SetValue(tailHook, 1.0f);
            hookDeployedFlag.SetValue(tailHook, false);
            tailHook.enabled = true;
            CameraStateManager.i.SwitchState(CameraStateManager.i.chaseState);
            chaseTarget = new Vector3(0f, -0.5f, -8.5f);
            chaseCapture = new Vector3(3.2f, -0.2f, -11.5f);
            yield return new WaitForSeconds(0.1f);
            var maxHookDoorAngle = Quaternion.Angle(stowedHookDoor, hookDoor.localRotation);
            Capture("parked-tailhook-deployed");
            yield return new WaitForEndOfFrame();
            var hookUntil = Time.time + 2.5f;
            while (Time.time < hookUntil)
            {
                maxHookDoorAngle = Mathf.Max(maxHookDoorAngle, Quaternion.Angle(stowedHookDoor, hookDoor.localRotation));
                yield return null;
            }
            var finalHookDoorAngle = Quaternion.Angle(stowedHookDoor, hookDoor.localRotation);
            var finalAmount = (float)hookDeployedAmount.GetValue(tailHook);
            if (maxHookDoorAngle < 20f || finalHookDoorAngle > 1f || !Mathf.Approximately(finalAmount, 0f) || tailHook.enabled || IsScraping())
                throw new InvalidOperationException($"TailHook sweep failed: maxDoor={maxHookDoorAngle:F1}, finalDoor={finalHookDoorAngle:F1}, deployedAmount={finalAmount:F3}, enabled={tailHook.enabled}, scraping={IsScraping()}.");

            var lightNode = plane.GetComponentsInChildren<Transform>(true).FirstOrDefault(n => n.name == "gearLight_F_effects");
            if (lightNode == null)
                throw new InvalidOperationException("Missing gearLight_F_effects on aircraft.");
            var lightComp = lightNode.GetComponent<Light>();
            var lightForwardDot = Vector3.Dot(plane.transform.forward, lightNode.forward);
            var lightUpDot = Vector3.Dot(plane.transform.up, lightNode.forward);
            if (lightForwardDot <= 0.985f || lightUpDot >= -0.08f || lightUpDot <= -0.20f ||
                lightNode.localScale.x > 0.16f || lightComp == null || (lightComp.cullingMask & (1 << 14)) != 0)
                throw new InvalidOperationException($"Nose landing light misaligned: forwardDot={lightForwardDot:F3}, upDot={lightUpDot:F3}, scale={lightNode.localScale.x:F3}, mask={lightComp?.cullingMask}.");

            var worldToPlane = plane.transform.worldToLocalMatrix;
            var allNodes = plane.GetComponentsInChildren<Transform>(true)
                .Concat(parts.SelectMany(part => part.GetComponentsInChildren<Transform>(true)))
                .Distinct().ToArray();
            Transform FindAnyNode(string nodeName) => allNodes.FirstOrDefault(n => n.name == nodeName)
                ?? throw new InvalidOperationException($"Missing aircraft/part node {nodeName}.");

            foreach (var staticMissile in new[] { "AAM3_258", "AAM4_261", "AAM5_278" })
            {
                if (FindAnyNode(staticMissile).gameObject.activeInHierarchy)
                    throw new InvalidOperationException($"Static showcase missile {staticMissile} remained active.");
            }

            foreach (var spec in new[]
            {
                (Hardpoint: "hardpoint_pylon_L1", Visual: "PortOptionalPylon1_265", YOff: 0.080f, ZOff: 0.24f, PitchDeg: 3.2f),
                (Hardpoint: "hardpoint_pylon_R1", Visual: "StarOptionalPylon1_266", YOff: 0.080f, ZOff: 0.24f, PitchDeg: 3.2f),
                (Hardpoint: "hardpoint_pylon_L2", Visual: "PortOptionalPylon2_264", YOff: 0.065f, ZOff: 0.26f, PitchDeg: 3.0f),
                (Hardpoint: "hardpoint_pylon_R2", Visual: "StarOptionalPylon2_267", YOff: 0.065f, ZOff: 0.26f, PitchDeg: 3.0f),
            })
            {
                var hp = FindAnyNode(spec.Hardpoint);
                var pylonNode = FindAnyNode(spec.Visual);
                var pylonRenderer = pylonNode.GetComponentInChildren<MeshRenderer>(false);
                if (pylonRenderer == null || !pylonRenderer.enabled)
                    throw new InvalidOperationException($"Equipped wing pylon {spec.Visual} was not visible.");
                var hpLocal = plane.transform.InverseTransformPoint(hp.position);
                if (Mathf.Abs(hpLocal.x) >= 4.5f)
                    throw new InvalidOperationException($"Wing hardpoint {spec.Hardpoint} is too far outboard (x={hpLocal.x:F3}).");
                var pylonBounds = LocalBoundsEnvelope(worldToPlane, pylonRenderer.transform, pylonRenderer.GetComponent<MeshFilter>().sharedMesh.bounds);
                var expected = new Vector3(pylonBounds.center.x, pylonBounds.min.y + spec.YOff, pylonBounds.center.z + spec.ZOff);
                var offset = Vector3.Distance(hpLocal, expected);
                var pitch = Vector3.SignedAngle(plane.transform.forward, hp.forward, plane.transform.right);
                if (offset > 0.06f || Mathf.Abs(pitch - spec.PitchDeg) > 0.5f)
                    throw new InvalidOperationException($"Hardpoint {spec.Hardpoint} mismatch: hp={hpLocal:F3}, expected={expected:F3}, delta={offset:F3}, pitch={pitch:F2} deg.");
            }

            foreach (var sideBayName in new[] { "sideWeaponBay_L", "sideWeaponBay_R" })
            {
                var bayNode = FindAnyNode(sideBayName);
                var bayLocal = plane.transform.InverseTransformPoint(bayNode.position);
                var pitch = Vector3.SignedAngle(plane.transform.forward, bayNode.forward, plane.transform.right);
                if (bayLocal.z < -3.55f || bayLocal.z > -3.15f || bayLocal.y < -0.45f || bayLocal.y > -0.25f ||
                    Mathf.Abs(pitch - 9.0f) > 0.5f)
                    throw new InvalidOperationException($"Side bay hardpoint {sideBayName} misaligned: local={bayLocal:F3}, pitch={pitch:F2} deg.");
                var missileRenderers = bayNode.GetComponentsInChildren<MeshRenderer>(false);
                if (missileRenderers.Length == 0)
                    throw new InvalidOperationException($"No spawned missile renderer under {sideBayName}.");
                foreach (var mr in missileRenderers)
                {
                    var b = LocalBoundsEnvelope(worldToPlane, mr.transform, mr.GetComponent<MeshFilter>().sharedMesh.bounds);
                    if (b.max.z >= -1.98f || b.min.z <= -4.70f || b.min.y <= -0.90f)
                        throw new InvalidOperationException(
                            $"Side bay missile under {sideBayName} violates intake back wall, rear bulkhead, or closed bay doors: min={b.min:F3}, max={b.max:F3}.");
                }
            }

            var flareEjector = plane.GetComponentInChildren<FlareEjector>(true)
                ?? parts.Select(p => p.GetComponentInChildren<FlareEjector>(true)).FirstOrDefault(f => f != null)
                ?? throw new InvalidOperationException("Missing FlareEjector on aircraft.");
            var ejectorL = FindAnyNode("flareEjector_L");
            var ejectorR = FindAnyNode("flareEjector_R");
            var ejectorLocalL = plane.transform.InverseTransformPoint(ejectorL.position);
            var ejectorLocalR = plane.transform.InverseTransformPoint(ejectorR.position);
            if (ejectorLocalL.z > -5.0f || ejectorLocalR.z > -5.0f ||
                Vector3.Dot(plane.transform.up, ejectorL.forward) > -0.7f ||
                Vector3.Dot(plane.transform.up, ejectorR.forward) > -0.7f)
                throw new InvalidOperationException($"Flare ejectors misaligned: L={ejectorLocalL:F3} R={ejectorLocalR:F3}.");
            var portCmDoor = FindNode(plane, "PortCMDoor_273");
            var starCmDoor = FindNode(plane, "StarCMDoor_271");
            var closedPortCm = portCmDoor.localRotation;
            var closedStarCm = starCmDoor.localRotation;
            chaseTarget = new Vector3(0f, -0.3f, -5.7f);
            chaseCapture = new Vector3(-2.6f, -1.6f, -7.8f);
            flareEjector.Fire();
            var maxCmAngle = 0f;
            var capturedFlareShot = false;
            var cmUntil = Time.time + 1.2f;
            while (Time.time < cmUntil)
            {
                var a = Mathf.Min(Quaternion.Angle(closedPortCm, portCmDoor.localRotation),
                    Quaternion.Angle(closedStarCm, starCmDoor.localRotation));
                maxCmAngle = Mathf.Max(maxCmAngle, a);
                if (!capturedFlareShot && a >= 75f)
                {
                    capturedFlareShot = true;
                    Capture("parked-flare-doors-open");
                    yield return new WaitForEndOfFrame();
                    continue;
                }
                yield return null;
            }
            if (!capturedFlareShot)
            {
                Capture("parked-flare-doors-open");
                yield return new WaitForEndOfFrame();
            }
            yield return new WaitForSeconds(1.5f);
            var finalCmAngle = Mathf.Max(Quaternion.Angle(closedPortCm, portCmDoor.localRotation),
                Quaternion.Angle(closedStarCm, starCmDoor.localRotation));
            if (maxCmAngle < 80f || finalCmAngle > 1.0f)
                throw new InvalidOperationException($"Countermeasure flare doors failed: max={maxCmAngle:F1} deg, closed={finalCmAngle:F1} deg.");

            var availField = AccessTools.Field(typeof(Hangar), "availableAircraft");
            var allHangars = FindObjectsOfType<Airbase>().SelectMany(a => a.hangars ?? Enumerable.Empty<Hangar>())
                .Where(h => h != null).ToArray();
            bool OffersWyvern(Hangar h) => ((AircraftDefinition[])availField.GetValue(h))
                .Any(d => d != null && d.jsonKey == Bindings.AircraftId);
            if (allHangars.Any(h => h.name == "shelter1" && OffersWyvern(h)) ||
                !allHangars.Any(h => h.name == "hangar_med" && OffersWyvern(h)) ||
                !allHangars.Any(h => h.name == "revetment1" && OffersWyvern(h)))
                throw new InvalidOperationException("Hangar registration check failed: expected shelter1 excluded, hangar_med and revetment1 included.");

            CameraStateManager.i.SwitchState(CameraStateManager.i.chaseState);
            chaseTarget = new Vector3(-3.6f, -0.25f, -3.7f);
            chaseCapture = new Vector3(-6.4f, -0.35f, -3.5f);
            yield return null;
            Capture("parked-wing-pylons-closeup");
            yield return new WaitForEndOfFrame();
            chaseTarget = new Vector3(0f, -0.55f, -3.0f);
            chaseCapture = new Vector3(1.8f, -1.65f, -6.2f);
            yield return null;
            Capture("parked-underbelly-sidebays");
            yield return new WaitForEndOfFrame();
            chaseTarget = new Vector3(0f, -0.5f, 2.5f);
            chaseCapture = new Vector3(-7.5f, -0.7f, 10.5f);
            yield return null;
            Capture("parked-front-left-low");
            yield return new WaitForEndOfFrame();
            chaseTarget = new Vector3(0f, -0.2f, 5.5f);
            chaseCapture = new Vector3(-8.0f, -0.2f, 5.5f);
            yield return null;
            Capture("parked-nose-side");
            yield return new WaitForEndOfFrame();
            chaseTarget = new Vector3(0f, -0.2f, -3.5f);
            chaseCapture = new Vector3(-7.5f, 1.8f, -10.5f);
            yield return null;
            Capture("parked-weapons-spread");
            yield return new WaitForEndOfFrame();
            chaseCapture = Vector3.zero;
            chaseTarget = Vector3.zero;
            Logger.LogInfo($"TailHook, nose light, hardpoints, flare doors, and hangars verified: stock hook hidden, deployedAmount={finalAmount:F2}, enabled={tailHook.enabled}, scrapePlaying=False, sparks=0, hookDoorMax={maxHookDoorAngle:F1}, cmDoorMax={maxCmAngle:F1}, cmFinal={finalCmAngle:F1}, lightForwardDot={lightForwardDot:F3}, lightUpDot={lightUpDot:F3}, lightScale={lightNode.localScale.x:F2}, lightMask={lightComp.cullingMask}, lightActive={lightNode.gameObject.activeInHierarchy}, wingPylons=4, shelter1Excluded=True.");
        }

        private static Transform FindStationMuzzleFlash(WeaponStation station) =>
            station.Weapons.OfType<Gun>()
                .SelectMany(gun => gun.GetComponentsInChildren<Transform>(true))
                .FirstOrDefault(node => node.name == "muzzleFlash")
            ?? throw new InvalidOperationException($"Missing muzzleFlash transform on {station.WeaponInfo?.shortName}.");

        private IEnumerable<object> CheckTailstrikeClearance(Aircraft plane, Dictionary<UnitPart, float> initialHealth)
        {
            var pilot = plane.pilots[0];
            var allParts = initialHealth.Keys.ToArray();
            var maxRunwayPitch = 0f;
            var maxLowAglBank = 0f;
            var minAglDuringBank = float.PositiveInfinity;

            void AssertIntact(string stage)
            {
                var damaged = allParts.Where(p => p == null || p.IsDetached() || p.hitPoints < initialHealth[p] - 0.001f)
                    .Select(p => p == null ? "missing" : $"{p.name}(hp={p.hitPoints:F1},detached={p.IsDetached()})").ToArray();
                var badEngines = engines.Where(e => e == null || e.engineFire || e.damageFactor < 0.99f)
                    .Select(e => e == null ? "missing" : $"{e.name}(fire={e.engineFire},dmg={e.damageFactor:F2})").ToArray();
                if (damaged.Length > 0 || badEngines.Length > 0)
                    throw new InvalidOperationException($"Tailstrike clearance failed during {stage}: damaged=[{string.Join(", ", damaged)}], engines=[{string.Join(", ", badEngines)}].");
            }

            // Let stock AI taxi out of the hangar and begin its aligned takeoff roll on the runway.
            driven = null;
            pitch = 0f;
            roll = 0f;
            brake = 0f;
            throttle = 0f;
            AccessTools.DeclaredMethod(typeof(Pilot), "SetStartingAiState").Invoke(pilot, null);
            CameraStateManager.i.SwitchState(CameraStateManager.i.chaseState);
            var currentStateField = AccessTools.Field(typeof(Pilot), "currentState");
            var startedField = AccessTools.Field(typeof(AIPilotTakeoffState), "startedTakeoffRun");
            var nozzleAnglesField = AccessTools.Field(typeof(Turbojet), "nozzleAngles");
            var nextTaxiLog = Time.realtimeSinceStartup + 5f;
            var alignDeadline = Time.realtimeSinceStartup + 120f;
            while (true)
            {
                if (plane == null)
                    throw new InvalidOperationException("Aircraft was destroyed during tailstrike setup before reaching runway roll.");
                var stateObj = currentStateField.GetValue(pilot);
                var onRunwayRoll = stateObj is AIPilotTakeoffState && (bool)startedField.GetValue(stateObj);
                if (Time.realtimeSinceStartup >= nextTaxiLog)
                {
                    var inp = plane.GetInputs();
                    var angL = engines.Length > 0 && engines[0] != null ? (Vector3)nozzleAnglesField.GetValue(engines[0]) : Vector3.zero;
                    var angR = engines.Length > 1 && engines[1] != null ? (Vector3)nozzleAnglesField.GetValue(engines[1]) : Vector3.zero;
                    Logger.LogInfo($"Tailstrike setup trace: state={pilot.GetCurrentState()} ({stateObj?.GetType().Name}), started={onRunwayRoll}, speed={plane.speed:F1} m/s, agl={plane.radarAlt:F1} m, pos={plane.transform.GlobalPosition()}, inp=({inp?.pitch:F2},{inp?.roll:F2},{inp?.yaw:F2},thr={inp?.throttle:F2}), tvcL=({angL.x:F1},{angL.y:F1}), tvcR=({angR.x:F1},{angR.y:F1}).");
                    nextTaxiLog = Time.realtimeSinceStartup + 5f;
                }
                if (onRunwayRoll && plane.speed >= 55f && OnWheels(wheels))
                    break;
                CheckDeadline(alignDeadline, $"Tailstrike setup runway roll timed out: state={pilot.GetCurrentState()} ({stateObj?.GetType().Name}), speed={plane.speed:F1} m/s, agl={plane.radarAlt:F1} m.");
                DismissPause();
                yield return null;
            }
            var initPitch = Mathf.Asin(Mathf.Clamp(plane.transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
            Logger.LogInfo($"Tailstrike takeover: state={pilot.GetCurrentState()}, pos={plane.transform.GlobalPosition()}, fwd={plane.transform.forward:F2}, speed={plane.speed:F1} m/s, pitch={initPitch:F1} deg, agl={plane.radarAlt:F1} m.");

            // Take manual player control at full afterburner for aggressive rotation and banked pull-up.
            pilot.SwitchState(pilot.playerState);
            driven = plane;
            brake = 0f;
            throttle = 1.0f;
            pitch = 0f;
            roll = 0f;
            chaseTarget = new Vector3(0f, 0.2f, -6.5f);
            chaseCapture = new Vector3(6.8f, 0.6f, -12.5f);
            var accelDeadline = Time.realtimeSinceStartup + 30f;
            while (plane.speed < 65f)
            {
                CheckDeadline(accelDeadline, $"Tailstrike full-AB acceleration timed out at speed={plane.speed:F1} m/s.");
                AssertIntact("acceleration");
                DismissPause();
                yield return null;
            }

            // Aggressive max pitch-up (input.pitch = -1.0f) on the runway until liftoff.
            pitch = -1.0f;
            roll = 0f;
            var capturedRotation = false;
            var nextLog = Time.time;
            var rotDeadline = Time.realtimeSinceStartup + 20f;
            while (OnWheels(wheels) || plane.radarAlt < 2.5f)
            {
                var pDeg = Mathf.Asin(Mathf.Clamp(plane.transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
                maxRunwayPitch = Mathf.Max(maxRunwayPitch, pDeg);
                if (Time.time >= nextLog)
                {
                    Logger.LogInfo($"Tailstrike rot: speed={plane.speed:F1} m/s, pitch={pDeg:F1} deg, agl={plane.radarAlt:F1} m, pos={plane.transform.GlobalPosition()}.");
                    nextLog = Time.time + 0.25f;
                }
                if (!capturedRotation && pDeg >= 10f)
                {
                    capturedRotation = true;
                    Capture("tailstrike-rotation");
                    yield return new WaitForEndOfFrame();
                }
                CheckDeadline(rotDeadline, $"Tailstrike runway rotation timed out: speed={plane.speed:F1}, pitch={pDeg:F1}, agl={plane.radarAlt:F1}.");
                AssertIntact("rotation");
                DismissPause();
                yield return null;
            }
            if (!capturedRotation)
            {
                Capture("tailstrike-rotation");
                yield return new WaitForEndOfFrame();
            }
            Logger.LogInfo($"Tailstrike liftoff: speed={plane.speed:F1} m/s, maxRunwayPitch={maxRunwayPitch:F1} deg, agl={plane.radarAlt:F1} m.");

            // Low-altitude full-AB banked max-pitch-up left (-35 deg) for 2.0s, then right (+35 deg) for 2.0s.
            var capturedBank = false;
            chaseTarget = new Vector3(0f, 0.0f, -4.5f);
            chaseCapture = new Vector3(-8.5f, 1.5f, -12.0f);
            for (var leg = 0; leg < 2; leg++)
            {
                var targetBank = leg == 0 ? -35f : 35f;
                var legEnd = Time.time + 2.0f;
                nextLog = Time.time;
                while (Time.time < legEnd)
                {
                    var pDeg = Mathf.Asin(Mathf.Clamp(plane.transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
                    var bankRightDeg = Mathf.Atan2(-Vector3.Dot(plane.transform.right, Vector3.up),
                        Vector3.Dot(plane.transform.up, Vector3.up)) * Mathf.Rad2Deg;
                    var absBank = Mathf.Abs(bankRightDeg);
                    throttle = 1.0f;
                    pitch = -1.0f;
                    roll = Mathf.Clamp((targetBank - bankRightDeg) / 25f, -0.75f, 0.75f);
                    if (plane.radarAlt < 60f)
                        maxLowAglBank = Mathf.Max(maxLowAglBank, absBank);
                    minAglDuringBank = Mathf.Min(minAglDuringBank, plane.radarAlt);
                    if (Time.time >= nextLog)
                    {
                        Logger.LogInfo($"Tailstrike bank[{leg}]: speed={plane.speed:F1} m/s, pitch={pDeg:F1} deg, bank={bankRightDeg:F1} deg, agl={plane.radarAlt:F1} m.");
                        nextLog = Time.time + 0.5f;
                    }
                    if (!capturedBank && leg == 0 && absBank >= 22f)
                    {
                        capturedBank = true;
                        Capture("tailstrike-banked-pullup");
                        yield return new WaitForEndOfFrame();
                    }
                    AssertIntact(leg == 0 ? "left banked pull-up" : "right banked pull-up");
                    DismissPause();
                    yield return null;
                }
            }
            if (!capturedBank)
            {
                Capture("tailstrike-banked-pullup");
                yield return new WaitForEndOfFrame();
            }

            pitch = 0f;
            roll = 0f;
            chaseCapture = Vector3.zero;
            chaseTarget = Vector3.zero;
            AssertIntact("final");
            if (maxRunwayPitch < 8f)
                throw new InvalidOperationException($"Tailstrike test did not achieve aggressive nose-up pitch (maxRunwayPitch={maxRunwayPitch:F1} deg).");
            if (maxLowAglBank < 20f)
                throw new InvalidOperationException($"Tailstrike test did not achieve banked low-AGL pull-up (maxLowAglBank={maxLowAglBank:F1} deg).");
            var minHp = allParts.Min(p => p.hitPoints);
            Logger.LogInfo($"Tailstrike clearance verified: maxRunwayPitch={maxRunwayPitch:F1} deg, maxLowAglBank={maxLowAglBank:F1} deg, minAglDuringBank={minAglDuringBank:F1} m, allPartsHP={minHp:F0}, engineFires=0.");
        }

        private IEnumerable<object> CheckGearDoorAnimation(Aircraft plane)
        {
            var pilot = plane.pilots[0];
            pilot.SwitchState(pilot.playerState);
            driven = plane;
            throttle = 0.85f;
            brake = 0f;
            pitch = 0f;
            roll = 0f;
            foreach (var step in ResetRollPose(plane, 180f))
                yield return step;

            var rearDoor = FindNode(plane, "RearGearPortDoorMain_mat_Wyvern_ext2_0");
            var noseDoor = FindNode(plane, "PortNoseGearDoor_mat_Wyvern_ext2_0");
            Quaternion LocalRot(Transform t) => Quaternion.Inverse(plane.transform.rotation) * t.rotation;

            var openRear = LocalRot(rearDoor);
            var openNose = LocalRot(noseDoor);
            CameraStateManager.i.SwitchState(CameraStateManager.i.chaseState);
            chaseTarget = new Vector3(0f, -0.4f, -3.5f);
            chaseCapture = new Vector3(-4.2f, -2.4f, -7.2f);
            yield return null;

            plane.SetGear(false);
            var prevRear = openRear;
            var prevNose = openNose;
            var maxRetractStepDeg = 0f;
            var midCloseFrames = 0;
            var firstMidClose = -1f;
            var lastMidClose = -1f;
            var capturedMid = false;
            var settledSince = -1f;
            var retractDeadline = Time.realtimeSinceStartup + 8f;
            var retractStart = Time.time;

            while (true)
            {
                var curRear = LocalRot(rearDoor);
                var curNose = LocalRot(noseDoor);
                var stepRear = Quaternion.Angle(prevRear, curRear);
                var stepNose = Quaternion.Angle(prevNose, curNose);
                maxRetractStepDeg = Mathf.Max(maxRetractStepDeg, Mathf.Max(stepRear, stepNose));
                var angleFromOpenRear = Quaternion.Angle(openRear, curRear);
                if (angleFromOpenRear >= 15f && angleFromOpenRear <= 85f)
                {
                    midCloseFrames++;
                    if (firstMidClose < 0f) firstMidClose = Time.time;
                    lastMidClose = Time.time;
                }
                if (!capturedMid && angleFromOpenRear >= 45f)
                {
                    capturedMid = true;
                    Capture("gear-doors-closing-mid");
                    Logger.LogInfo($"Gear doors mid-close captured at t={Time.time - retractStart:F2}s, state={plane.gearState}, rearClosed={angleFromOpenRear:F1} deg, noseClosed={Quaternion.Angle(openNose, curNose):F1} deg.");
                    yield return new WaitForEndOfFrame();
                }
                if (plane.gearState == LandingGear.GearState.LockedRetracted && stepRear < 0.1f && stepNose < 0.1f)
                {
                    if (settledSince < 0f) settledSince = Time.time;
                    if (Time.time - settledSince >= 0.25f)
                        break;
                }
                else
                {
                    settledSince = -1f;
                }
                prevRear = curRear;
                prevNose = curNose;
                CheckDeadline(retractDeadline, $"Gear retract timed out: state={plane.gearState}, rearClosed={angleFromOpenRear:F1} deg.");
                DismissPause();
                yield return null;
            }

            Capture("gear-doors-closed");
            yield return new WaitForEndOfFrame();
            var totalRetractAngleRear = Quaternion.Angle(openRear, LocalRot(rearDoor));
            var totalRetractAngleNose = Quaternion.Angle(openNose, LocalRot(noseDoor));
            var closeBandDuration = firstMidClose >= 0f ? (lastMidClose - firstMidClose) : 0f;
            if (totalRetractAngleRear < 85f || totalRetractAngleNose < 70f)
                throw new InvalidOperationException($"Gear doors did not close fully: rear={totalRetractAngleRear:F1} deg, nose={totalRetractAngleNose:F1} deg.");
            if (maxRetractStepDeg >= 15f)
                throw new InvalidOperationException($"Gear door retract snapped: maxRetractStep={maxRetractStepDeg:F1} deg.");
            if (midCloseFrames < 10 || closeBandDuration < 0.35f)
                throw new InvalidOperationException($"Gear door close animation too brief: frames={midCloseFrames}, duration={closeBandDuration:F2}s.");

            plane.SetGear(true);
            prevRear = LocalRot(rearDoor);
            prevNose = LocalRot(noseDoor);
            var maxExtendStepDeg = 0f;
            var midOpenFrames = 0;
            var extendDeadline = Time.realtimeSinceStartup + 8f;
            while (true)
            {
                var curRear = LocalRot(rearDoor);
                var curNose = LocalRot(noseDoor);
                var stepRear = Quaternion.Angle(prevRear, curRear);
                var stepNose = Quaternion.Angle(prevNose, curNose);
                maxExtendStepDeg = Mathf.Max(maxExtendStepDeg, Mathf.Max(stepRear, stepNose));
                var angleFromOpenRear = Quaternion.Angle(openRear, curRear);
                var angleFromOpenNose = Quaternion.Angle(openNose, curNose);
                if (angleFromOpenRear >= 15f && angleFromOpenRear <= 85f)
                    midOpenFrames++;
                if (plane.gearState == LandingGear.GearState.LockedExtended && angleFromOpenRear <= 2f && angleFromOpenNose <= 2f)
                    break;
                prevRear = curRear;
                prevNose = curNose;
                CheckDeadline(extendDeadline, $"Gear extend timed out: state={plane.gearState}, rearErr={angleFromOpenRear:F1} deg, noseErr={angleFromOpenNose:F1} deg.");
                DismissPause();
                yield return null;
            }
            if (maxExtendStepDeg >= 15f || midOpenFrames < 10)
                throw new InvalidOperationException($"Gear door extend failed smoothness check: maxExtendStep={maxExtendStepDeg:F1} deg, openFrames={midOpenFrames}.");

            chaseCapture = Vector3.zero;
            chaseTarget = Vector3.zero;
            Logger.LogInfo($"Gear doors verified: retractRear={totalRetractAngleRear:F1} deg, retractNose={totalRetractAngleNose:F1} deg, maxRetractStep={maxRetractStepDeg:F1} deg, closeFrames={midCloseFrames}, closeDuration={closeBandDuration:F2}s, maxExtendStep={maxExtendStepDeg:F1} deg, openFrames={midOpenFrames}.");
        }

        private IEnumerable<object> CheckWingStressAndFolding(Aircraft plane)
        {
            var pilot = plane.pilots[0];
            pilot.SwitchState(pilot.playerState);
            driven = plane;
            brake = 0f;
            throttle = 1.0f;
            pitch = 0f;
            roll = 0f;

            var motion = plane.GetComponent("WyvernMotion")
                ?? throw new InvalidOperationException("Wing stress probe requires WyvernMotion.");
            var motionType = motion.GetType();
            var currentWingStateProp = AccessTools.Property(motionType, "CurrentWingState")
                ?? throw new InvalidOperationException("WyvernMotion.CurrentWingState missing.");
            var surfacesField = AccessTools.Field(motionType, "surfaces")
                ?? throw new InvalidOperationException("WyvernMotion.surfaces missing.");
            var surfaceInstances = (Array)surfacesField.GetValue(motion);
            var surfaceType = surfaceInstances.GetValue(0).GetType();
            var pivotField = AccessTools.Field(surfaceType, "pivot");
            var pivotRestField = AccessTools.Field(surfaceType, "pivotRest");
            var smoothedAngleField = AccessTools.Field(surfaceType, "smoothedAngle");

            var wingSurfaceNames = new[] { "PortFlapSub_32", "StarFlapSub_60", "PortFlapMain_34", "StarFlapMain_62" };
            var foldedLockedSurfaceNames = new HashSet<string>(StringComparer.Ordinal) { "PortFlapSub_32", "StarFlapSub_60" };
            var wingSurfaces = new Dictionary<string, (object Surface, Transform Pivot, Quaternion RestRotation)>(StringComparer.Ordinal);
            foreach (var item in surfaceInstances)
            {
                var pivot = (Transform)pivotField.GetValue(item);
                if (pivot != null && wingSurfaceNames.Contains(pivot.name))
                    wingSurfaces[pivot.name] = (item, pivot, (Quaternion)pivotRestField.GetValue(item));
            }
            if (wingSurfaces.Count != wingSurfaceNames.Length)
                throw new InvalidOperationException($"Expected {wingSurfaceNames.Length} wing flap/aileron surfaces, found {wingSurfaces.Count}.");

            float GetWingPos(string fieldName)
            {
                var state = currentWingStateProp.GetValue(motion);
                return (float)AccessTools.Field(state.GetType(), fieldName).GetValue(state);
            }

            float SurfaceLocalCenterY(Transform pivot)
            {
                var sumY = 0f;
                var count = 0;
                foreach (var mf in pivot.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (mf.sharedMesh == null)
                        continue;
                    var worldCenter = mf.transform.TransformPoint(mf.sharedMesh.bounds.center);
                    sumY += plane.transform.InverseTransformPoint(worldCenter).y;
                    count++;
                }
                return count > 0 ? sumY / count : plane.transform.InverseTransformPoint(pivot.position).y;
            }

            var allParts = plane.partLookup.Where(p => p != null).Distinct().ToArray();
            void AssertAllPartsIntact(string stage)
            {
                foreach (var p in allParts)
                {
                    if (p == null)
                        throw new InvalidOperationException($"Wing stress failed ({stage}): part reference became null.");
                    if (p.IsDetached() || p.hitPoints < 99.9f)
                        throw new InvalidOperationException($"Wing stress failed ({stage}): {p.name} detached={p.IsDetached()}, hp={p.hitPoints:F2}, speed={plane.speed:F1} m/s, alt={plane.radarAlt:F1} m.");
                }
            }

            float CheckFoldedFlapDeviation(string stage)
            {
                var maxDev = 0f;
                foreach (var kv in wingSurfaces)
                {
                    if (!foldedLockedSurfaceNames.Contains(kv.Key))
                        continue;
                    var deg = Quaternion.Angle(kv.Value.RestRotation, kv.Value.Pivot.localRotation);
                    maxDev = Mathf.Max(maxDev, deg);
                    if (deg > 0.5f)
                        throw new InvalidOperationException($"Folded wing surface clipped ({stage}): {kv.Key} deviated {deg:F2} deg from rest pose while folded.");
                }
                return maxDev;
            }

            foreach (var step in ResetRollPose(plane, 420f))
                yield return step;
            plane.SetGear(false);
            CameraStateManager.i.SwitchState(CameraStateManager.i.chaseState);
            chaseTarget = new Vector3(0f, 0.3f, -4.0f);
            chaseCapture = new Vector3(0f, 13.5f, -7.5f);

            var foldDeadline = Time.realtimeSinceStartup + 15f;
            while (plane.gearState != LandingGear.GearState.LockedRetracted ||
                GetWingPos("LeftPos") > 0.01f || GetWingPos("RightPos") > 0.01f)
            {
                AssertAllPartsIntact("waiting for auto-fold");
                CheckDeadline(foldDeadline, $"Wing stress fold timeout: gear={plane.gearState}, L={GetWingPos("LeftPos"):F2}, R={GetWingPos("RightPos"):F2}, speed={plane.speed:F1}.");
                DismissPause();
                yield return null;
            }

            // Allow one extra frame after fold completion for flap SmoothDamp to settle below 0.5 deg.
            yield return null;
            yield return null;

            if (Environment.GetEnvironmentVariable("X02S_PROBE_WING_STRESS") == "endurance")
            {
                var start = Time.time;
                var report = start;
                while (Time.time - start < 60f)
                {
                    AssertAllPartsIntact("sustained flight");
                    if (GetWingPos("LeftPos") > .01f || GetWingPos("RightPos") > .01f)
                        throw new InvalidOperationException("Wings opened during folded endurance run.");
                    CheckFoldedFlapDeviation("sustained flight");
                    pitch = Mathf.Clamp(plane.rb.linearVelocity.y * .01f, -.3f, .3f);
                    if (Time.time >= report)
                    {
                        Logger.LogInfo($"Folded endurance t={Time.time-start:F1}s, speed={plane.speed:F1}, alt={plane.radarAlt:F1}");
                        report += 10f;
                    }
                    yield return null;
                }
                pitch = 0f;
                Logger.LogInfo("Folded endurance verified for 60 seconds.");
            }

            // Gear retraction bleeds speed. Start the measured run with the wings folded.
            foreach (var step in ResetRollPose(plane, 510f))
                yield return step;
            var maxSpeed = plane.speed;
            var maxFoldedDev = 0f;
            var segments = new (string Name, float Duration, float Roll, float Pitch, string Shot, Vector3 Cam, bool DoPause)[]
            {
                ("folded-roll-L", 4.0f, -1.0f, -0.35f, "wing-stress-folded-roll-L", new Vector3(-5.0f, 7.5f, -8.5f), false),
                ("folded-roll-R", 4.0f, 1.0f, -0.35f, "wing-stress-folded-roll-R", new Vector3(5.0f, 7.5f, -8.5f), false),
                ("folded-high-g-pause", 4.0f, 0.0f, -0.85f, null, new Vector3(0f, 13.5f, -7.5f), true),
                ("folded-dash", 3.0f, 0.0f, 0.0f, "wing-stress-folded-top", new Vector3(0f, 13.5f, -7.5f), false),
            };
            foreach (var seg in segments)
            {
                roll = seg.Roll;
                pitch = seg.Pitch;
                throttle = 1.0f;
                chaseCapture = seg.Cam;
                var segStart = Time.time;
                var segEnd = segStart + seg.Duration;
                var shotTaken = seg.Shot == null;
                var pauseDone = !seg.DoPause;
                var nextLog = segStart;
                while (Time.time < segEnd)
                {
                    if (!pauseDone && Time.time - segStart >= 1.5f)
                    {
                        pauseDone = true;
                        var pauseUntil = Time.realtimeSinceStartup + 0.3f;
                        Time.timeScale = 0f;
                        while (Time.realtimeSinceStartup < pauseUntil)
                            yield return null;
                        Time.timeScale = 1f;
                        Logger.LogInfo($"Wing stress pause/unpause cycle completed at speed={plane.speed:F1} m/s.");
                    }
                    maxSpeed = Mathf.Max(maxSpeed, plane.speed);
                    AssertAllPartsIntact(seg.Name);
                    maxFoldedDev = Mathf.Max(maxFoldedDev, CheckFoldedFlapDeviation(seg.Name));
                    if (!shotTaken && Time.time - segStart >= seg.Duration * 0.5f)
                    {
                        shotTaken = true;
                        yield return new WaitForEndOfFrame();
                        Capture(seg.Shot);
                        yield return new WaitForEndOfFrame();
                    }
                    if (Time.time >= nextLog)
                    {
                        Logger.LogInfo($"Wing stress {seg.Name}: speed={plane.speed:F1} m/s, alt={plane.radarAlt:F1} m, maxFoldedDev={maxFoldedDev:F2} deg.");
                        nextLog = Time.time + 1.0f;
                    }
                    DismissPause();
                    yield return null;
                }
            }

            if (maxSpeed < 450f)
                throw new InvalidOperationException($"Wing stress test did not reach >= 450 m/s (maxSpeed={maxSpeed:F1} m/s).");

            // Spread-wing dogfight check: pitch drives wing flaps symmetrically; roll opposes rear elevons.
            roll = 0f;
            pitch = 0f;
            yaw = 0f;
            throttle = 0.25f;
            foreach (var step in ResetRollPose(plane, 155f))
                yield return step;
            var spreadDeadline = Time.realtimeSinceStartup + 15f;
            while (GetWingPos("LeftPos") < 0.99f || GetWingPos("RightPos") < 0.99f)
            {
                if (plane.speed > 180f)
                    throttle = 0.05f;
                else if (plane.speed < 130f)
                    throttle = 0.45f;
                else
                    throttle = 0.25f;
                AssertAllPartsIntact("waiting for spread");
                CheckDeadline(spreadDeadline, $"Wing stress spread timeout: L={GetWingPos("LeftPos"):F2}, R={GetWingPos("RightPos"):F2}, speed={plane.speed:F1}.");
                DismissPause();
                yield return null;
            }
            yield return new WaitForSeconds(0.5f);
            var neutralY = wingSurfaces.ToDictionary(kv => kv.Key, kv => SurfaceLocalCenterY(kv.Value.Pivot), StringComparer.Ordinal);
            var neutralAng = wingSurfaces.ToDictionary(kv => kv.Key, kv => (float)smoothedAngleField.GetValue(kv.Value.Surface), StringComparer.Ordinal);

            var elevonPort = ((Array)surfacesField.GetValue(motion)).Cast<object>()
                .Single(s => ((Transform)pivotField.GetValue(s)).name == "PortElevon_52");
            var elevonStar = ((Array)surfacesField.GetValue(motion)).Cast<object>()
                .Single(s => ((Transform)pivotField.GetValue(s)).name == "StarElevon_49");
            var elevonPortNeutral = plane.transform.InverseTransformPoint(((Transform)pivotField.GetValue(elevonPort)).position).y;
            var elevonStarNeutral = plane.transform.InverseTransformPoint(((Transform)pivotField.GetValue(elevonStar)).position).y;

            chaseTarget = new Vector3(0f, 0.3f, -4.0f);
            chaseCapture = new Vector3(0f, 9.5f, -12.5f);
            pitch = -1.0f;
            roll = 0f;
            var pitchHoldEnd = Time.time + 0.8f;
            while (Time.time < pitchHoldEnd)
            {
                throttle = plane.speed > 175f ? 0.05f : 0.30f;
                if (GetWingPos("LeftPos") < 0.95f || GetWingPos("RightPos") < 0.95f)
                    throw new InvalidOperationException($"Wings started folding during spread pitch check (L={GetWingPos("LeftPos"):F2}, R={GetWingPos("RightPos"):F2}, speed={plane.speed:F1}).");
                DismissPause();
                yield return null;
            }
            var subPortDy = SurfaceLocalCenterY(wingSurfaces["PortFlapSub_32"].Pivot) - neutralY["PortFlapSub_32"];
            var subStarDy = SurfaceLocalCenterY(wingSurfaces["StarFlapSub_60"].Pivot) - neutralY["StarFlapSub_60"];
            var mainPortDy = SurfaceLocalCenterY(wingSurfaces["PortFlapMain_34"].Pivot) - neutralY["PortFlapMain_34"];
            var mainStarDy = SurfaceLocalCenterY(wingSurfaces["StarFlapMain_62"].Pivot) - neutralY["StarFlapMain_62"];
            var subPortAng = (float)smoothedAngleField.GetValue(wingSurfaces["PortFlapSub_32"].Surface) - neutralAng["PortFlapSub_32"];
            var subStarAng = (float)smoothedAngleField.GetValue(wingSurfaces["StarFlapSub_60"].Surface) - neutralAng["StarFlapSub_60"];
            var mainPortAng = (float)smoothedAngleField.GetValue(wingSurfaces["PortFlapMain_34"].Surface) - neutralAng["PortFlapMain_34"];
            var mainStarAng = (float)smoothedAngleField.GetValue(wingSurfaces["StarFlapMain_62"].Surface) - neutralAng["StarFlapMain_62"];
            Logger.LogInfo($"Spread pitch-up deflection (pitch=-1): Sub dY=(L:{subPortDy:+0.0000;-0.0000;0.0000}, R:{subStarDy:+0.0000;-0.0000;0.0000}) dAng=(L:{subPortAng:+0.0;-0.0;0.0}, R:{subStarAng:+0.0;-0.0;0.0}); Main dY=(L:{mainPortDy:+0.0000;-0.0000;0.0000}, R:{mainStarDy:+0.0000;-0.0000;0.0000}) dAng=(L:{mainPortAng:+0.0;-0.0;0.0}, R:{mainStarAng:+0.0;-0.0;0.0}).");
            if (subPortDy < 0.02f || subStarDy < 0.02f)
                throw new InvalidOperationException($"Spread sub-flap pitch-up check failed: Port dY={subPortDy:+0.0000;-0.0000;0.0000}, Star dY={subStarDy:+0.0000;-0.0000;0.0000}.");
            if (mainPortDy < 0.04f || mainStarDy < 0.04f)
                throw new InvalidOperationException($"Spread main flap pitch-up check failed: Port dY={mainPortDy:+0.0000;-0.0000;0.0000}, Star dY={mainStarDy:+0.0000;-0.0000;0.0000}.");

            pitch = 0f;
            roll = 1.0f;
            var rollHoldEnd = Time.time + 0.8f;
            while (Time.time < rollHoldEnd)
            {
                throttle = plane.speed > 175f ? 0.05f : 0.30f;
                if (GetWingPos("LeftPos") < 0.95f || GetWingPos("RightPos") < 0.95f)
                    throw new InvalidOperationException($"Wings started folding during spread roll check (L={GetWingPos("LeftPos"):F2}, R={GetWingPos("RightPos"):F2}, speed={plane.speed:F1}).");
                DismissPause();
                yield return null;
            }
            yield return new WaitForEndOfFrame();
            Capture("wing-stress-spread-roll");
            yield return new WaitForEndOfFrame();

            var elevonPortDy = plane.transform.InverseTransformPoint(((Transform)pivotField.GetValue(elevonPort)).position).y - elevonPortNeutral;
            var elevonStarDy = plane.transform.InverseTransformPoint(((Transform)pivotField.GetValue(elevonStar)).position).y - elevonStarNeutral;
            if (Mathf.Abs(elevonPortDy) < 0.25f || Mathf.Abs(elevonStarDy) < 0.25f || elevonPortDy * elevonStarDy >= 0f)
                throw new InvalidOperationException($"Spread elevon roll opposition failed: Port TE dY={elevonPortDy:+0.0000;-0.0000;0.0000}, Star TE dY={elevonStarDy:+0.0000;-0.0000;0.0000}.");

            // Damage the outer panel first, then the adjacent surfaces that can still bridge it.
            roll = 0f;
            var wing2L = allParts.Single(p => p.name == "wing2_L");
            var intactJoints = wing2L.GetComponents<Joint>();
            if (intactJoints.Length == 0 || intactJoints.Any(j => j.breakForce <= 0f))
                throw new InvalidOperationException("Wing missing live joints before damage.");
            wing2L.TakeDamage(50000f, 50000f, 1f, 0f, 0f, PersistentID.None);
            // TakeDamage weakens joints but does not simulate the projectile's impulse.
            yield return new WaitForFixedUpdate();
            if (!wing2L.IsDetached())
            {
                if (intactJoints.Any(j => j != null && j.breakForce > 0f))
                    throw new InvalidOperationException("Wing retained joint strength after lethal damage.");
                Logger.LogInfo($"Lethal damage disabled {intactJoints.Length} wing joints.");
                foreach (var neighbor in allParts.Where(part => part.name == "wingtip_L" ||
                    part.name == "wing2_FL" || part.name == "aileron_L"))
                    neighbor.TakeDamage(50000f, 50000f, 1f, 0f, 0f, PersistentID.None);
                // Native CheckAttachment requires both positional and angular separation.
                wing2L.rb.AddForceAtPosition(-plane.transform.up * 12f,
                    wing2L.rb.worldCenterOfMass + plane.transform.forward, ForceMode.VelocityChange);
            }
            var detachDeadline = Time.realtimeSinceStartup + 5f;
            while (!wing2L.IsDetached() && Time.realtimeSinceStartup < detachDeadline)
            {
                DismissPause();
                yield return null;
            }
            if (!wing2L.IsDetached())
                throw new InvalidOperationException($"Reinforced wing2_L did not detach after lethal combat damage (hp={wing2L.hitPoints:F1}).");

            chaseCapture = Vector3.zero;
            chaseTarget = Vector3.zero;
            Logger.LogInfo($"Wing stress verified: maxSpeed={maxSpeed:F1} m/s, parts={allParts.Length} intact during stress+pause, maxFoldedDev={maxFoldedDev:F2} deg, spreadSubDy=({subPortDy:+0.0000;-0.0000;0.0000},{subStarDy:+0.0000;-0.0000;0.0000}), spreadMainDy=({mainPortDy:+0.0000;-0.0000;0.0000},{mainStarDy:+0.0000;-0.0000;0.0000}), outerWingBlastDetach=wing2_L.");
        }

        private IEnumerable<object> CheckControlSurfaceAnimations(Aircraft plane)
        {
            var pilot = plane.pilots[0];
            pilot.SwitchState(pilot.playerState);
            driven = plane;
            brake = 0f;
            throttle = 0.25f;
            pitch = 0f;
            roll = 0f;
            yaw = 0f;

            var motion = plane.GetComponent("WyvernMotion")
                ?? throw new InvalidOperationException("Surface probe requires WyvernMotion.");
            var motionType = motion.GetType();
            var currentWingStateProp = AccessTools.Property(motionType, "CurrentWingState")
                ?? throw new InvalidOperationException("WyvernMotion.CurrentWingState missing.");
            var surfacesField = AccessTools.Field(motionType, "surfaces")
                ?? throw new InvalidOperationException("WyvernMotion.surfaces missing.");
            var surfaceInstances = (Array)surfacesField.GetValue(motion);
            var surfaceType = surfaceInstances.GetValue(0).GetType();
            var pivotField = AccessTools.Field(surfaceType, "pivot");
            var pivotRestField = AccessTools.Field(surfaceType, "pivotRest");
            var smoothedAngleField = AccessTools.Field(surfaceType, "smoothedAngle");

            var allSurfaceNames = new[]
            {
                "PortElevon_52", "StarElevon_49",
                "PortFlapMain_34", "StarFlapMain_62",
                "PortFlapSub_32", "StarFlapSub_60",
                "PortCanardTip_54", "StarCanardTip_57",
            };
            var byName = new Dictionary<string, (object Surface, Transform Pivot, Quaternion RestRotation)>(StringComparer.Ordinal);
            foreach (var item in surfaceInstances)
            {
                var pivot = (Transform)pivotField.GetValue(item);
                if (pivot != null)
                    byName[pivot.name] = (item, pivot, (Quaternion)pivotRestField.GetValue(item));
            }
            foreach (var expected in allSurfaceNames)
            {
                if (!byName.ContainsKey(expected))
                    throw new InvalidOperationException($"Missing control surface binding: {expected}.");
            }

            float GetWingPos(string fieldName)
            {
                var state = currentWingStateProp.GetValue(motion);
                return (float)AccessTools.Field(state.GetType(), fieldName).GetValue(state);
            }

            Vector3 LocalPoint(Transform pivot, Vector3 surfaceLocal) =>
                plane.transform.InverseTransformPoint(pivot.TransformPoint(surfaceLocal));

            float SurfaceLocalCenterY(Transform pivot)
            {
                var sumY = 0f;
                var count = 0;
                foreach (var mf in pivot.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (mf.sharedMesh == null)
                        continue;
                    var worldCenter = mf.transform.TransformPoint(mf.sharedMesh.bounds.center);
                    sumY += plane.transform.InverseTransformPoint(worldCenter).y;
                    count++;
                }
                return count > 0 ? sumY / count : plane.transform.InverseTransformPoint(pivot.position).y;
            }

            float AngleOf(string name) => (float)smoothedAngleField.GetValue(byName[name].Surface);

            IEnumerable<object> HoldInputs(float p, float r, float y, float seconds, bool keepSpread, string stage)
            {
                pitch = p;
                roll = r;
                yaw = y;
                var end = Time.time + seconds;
                while (Time.time < end)
                {
                    if (keepSpread)
                    {
                        throttle = plane.speed > 180f ? 0.05f : (plane.speed < 130f ? 0.45f : 0.25f);
                        if (GetWingPos("LeftPos") < 0.95f || GetWingPos("RightPos") < 0.95f)
                            throw new InvalidOperationException($"Wings started folding during {stage} (L={GetWingPos("LeftPos"):F2}, R={GetWingPos("RightPos"):F2}, speed={plane.speed:F1}).");
                    }
                    else
                    {
                        throttle = 0.85f;
                    }
                    DismissPause();
                    yield return null;
                }
            }

            IEnumerable<object> Shoot(string name, Vector3 target, Vector3 cam)
            {
                chaseTarget = target;
                chaseCapture = cam;
                yield return null;
                yield return null;
                yield return new WaitForEndOfFrame();
                Capture(name);
                yield return new WaitForEndOfFrame();
            }

            var gimbalL = AccessTools.Field(motionType, "nozzleGimbalL")?.GetValue(motion)
                ?? throw new InvalidOperationException("WyvernMotion.nozzleGimbalL missing.");
            var gimbalR = AccessTools.Field(motionType, "nozzleGimbalR")?.GetValue(motion)
                ?? throw new InvalidOperationException("WyvernMotion.nozzleGimbalR missing.");
            var gimbalPitchProp = AccessTools.Property(gimbalL.GetType(), "CurrentPitchDeg")
                ?? throw new InvalidOperationException("NozzleGimbal.CurrentPitchDeg missing.");
            var gimbalYawProp = AccessTools.Property(gimbalL.GetType(), "CurrentYawDeg")
                ?? throw new InvalidOperationException("NozzleGimbal.CurrentYawDeg missing.");
            float GimbalPitch(object g) => (float)gimbalPitchProp.GetValue(g);
            float GimbalYaw(object g) => (float)gimbalYawProp.GetValue(g);
            var engineNozzleAnglesField = AccessTools.Field(typeof(Turbojet), "nozzleAngles")
                ?? throw new InvalidOperationException("Turbojet.nozzleAngles missing.");
            var leftEng = (Turbojet)(AccessTools.Field(motionType, "leftEngine")?.GetValue(motion)
                ?? throw new InvalidOperationException("WyvernMotion.leftEngine missing."));
            var rightEng = (Turbojet)(AccessTools.Field(motionType, "rightEngine")?.GetValue(motion)
                ?? throw new InvalidOperationException("WyvernMotion.rightEngine missing."));
            var burnerRingL = FindNode(plane, "WyvernBurnerRingL");
            var burnerRingR = FindNode(plane, "WyvernBurnerRingR");
            float PhysicsPitchAngle(Turbojet e) => ((Vector3)engineNozzleAnglesField.GetValue(e)).x;
            float PhysicsYawAngle(Turbojet e) => ((Vector3)engineNozzleAnglesField.GetValue(e)).y;
            float YawRateDeg() => Vector3.Dot(plane.rb.angularVelocity, plane.transform.up) * Mathf.Rad2Deg;

            // 0. Ground takeoff check (radarAlt < 3 m): pitch TVC active, yaw TVC suppressed.
            CameraStateManager.i.SwitchState(CameraStateManager.i.chaseState);
            brake = 1f;
            throttle = 0.25f;
            pitch = 0f;
            roll = 0f;
            yaw = 0f;
            var gndSettleEnd = Time.time + 0.15f;
            while (Time.time < gndSettleEnd)
            {
                DismissPause();
                yield return null;
            }
            var gndBurnerL0 = plane.transform.InverseTransformPoint(burnerRingL.position);
            var gndBurnerR0 = plane.transform.InverseTransformPoint(burnerRingR.position);
            pitch = -1f;
            roll = 0f;
            yaw = 1f;
            var gndHoldEnd = Time.time + 0.4f;
            while (Time.time < gndHoldEnd)
            {
                DismissPause();
                yield return null;
            }
            var gndRadarAlt = plane.radarAlt;
            var gndVisPitchL = GimbalPitch(gimbalL);
            var gndVisPitchR = GimbalPitch(gimbalR);
            var gndVisYawL = GimbalYaw(gimbalL);
            var gndVisYawR = GimbalYaw(gimbalR);
            var gndPhysPitchL = PhysicsPitchAngle(leftEng);
            var gndPhysPitchR = PhysicsPitchAngle(rightEng);
            var gndPhysYawL = PhysicsYawAngle(leftEng);
            var gndPhysYawR = PhysicsYawAngle(rightEng);
            var gndBurnerLDy = plane.transform.InverseTransformPoint(burnerRingL.position).y - gndBurnerL0.y;
            var gndBurnerRDy = plane.transform.InverseTransformPoint(burnerRingR.position).y - gndBurnerR0.y;
            Logger.LogInfo($"Ground pitch-up + yaw-suppressed TVC: radarAlt={gndRadarAlt:F2} m, visPitch=({gndVisPitchL:+0.00;-0.00;0.00},{gndVisPitchR:+0.00;-0.00;0.00}) deg, physPitch=({gndPhysPitchL:+0.00;-0.00;0.00},{gndPhysPitchR:+0.00;-0.00;0.00}) deg, visYaw=({gndVisYawL:+0.00;-0.00;0.00},{gndVisYawR:+0.00;-0.00;0.00}) deg, physYaw=({gndPhysYawL:+0.00;-0.00;0.00},{gndPhysYawR:+0.00;-0.00;0.00}) deg, burnerDy=({gndBurnerLDy:+0.000;-0.000;0.000},{gndBurnerRDy:+0.000;-0.000;0.000}) m.");
            foreach (var step in Shoot("surfaces-ground-pitch-up-nozzles", new Vector3(0f, 0.65f, -8.5f), new Vector3(0f, 1.45f, -11.4f)))
                yield return step;
            if (gndRadarAlt >= 3f)
                throw new InvalidOperationException($"Ground TVC check did not start below 3 m AGL: radarAlt={gndRadarAlt:F2} m.");
            if (gndVisPitchL < 5.0f || gndVisPitchR < 5.0f || gndPhysPitchL < 5.0f || gndPhysPitchR < 5.0f)
                throw new InvalidOperationException($"Ground pitch-up TVC insufficient: vis=({gndVisPitchL:F2},{gndVisPitchR:F2}), phys=({gndPhysPitchL:F2},{gndPhysPitchR:F2}) deg.");
            if (gndBurnerLDy <= 0.06f || gndBurnerRDy <= 0.06f)
                throw new InvalidOperationException($"Ground pitch-up burner ring displacement insufficient: ({gndBurnerLDy:F4},{gndBurnerRDy:F4}) m.");
            if (Mathf.Abs(gndVisYawL) > 0.5f || Mathf.Abs(gndVisYawR) > 0.5f || Mathf.Abs(gndPhysYawL) > 0.5f || Mathf.Abs(gndPhysYawR) > 0.5f)
                throw new InvalidOperationException($"Ground yaw TVC was not suppressed below 3 m AGL: visYaw=({gndVisYawL:F2},{gndVisYawR:F2}), physYaw=({gndPhysYawL:F2},{gndPhysYawR:F2}) deg.");
            pitch = 0f;
            yaw = 0f;
            brake = 0f;

            foreach (var step in ResetRollPose(plane, 165f))
                yield return step;
            plane.SetGear(false);
            CameraStateManager.i.SwitchState(CameraStateManager.i.chaseState);

            var spreadDeadline = Time.realtimeSinceStartup + 15f;
            while (plane.gearState != LandingGear.GearState.LockedRetracted ||
                GetWingPos("LeftPos") < 0.99f || GetWingPos("RightPos") < 0.99f)
            {
                throttle = plane.speed > 180f ? 0.05f : (plane.speed < 130f ? 0.45f : 0.25f);
                CheckDeadline(spreadDeadline, $"Surface probe spread setup timeout: gear={plane.gearState}, L={GetWingPos("LeftPos"):F2}, R={GetWingPos("RightPos"):F2}, speed={plane.speed:F1}.");
                DismissPause();
                yield return null;
            }
            foreach (var step in HoldInputs(0f, 0f, 0f, 0.5f, true, "neutral settle"))
                yield return step;

            var flapNeutralY = new[] { "PortFlapMain_34", "StarFlapMain_62", "PortFlapSub_32", "StarFlapSub_60" }
                .ToDictionary(n => n, n => SurfaceLocalCenterY(byName[n].Pivot), StringComparer.Ordinal);
            var portElPivot = byName["PortElevon_52"].Pivot;
            var starElPivot = byName["StarElevon_49"].Pivot;
            var portCnPivot = byName["PortCanardTip_54"].Pivot;
            var starCnPivot = byName["StarCanardTip_57"].Pivot;

            var elSpindleLocal = new Vector3(0f, 0f, 2.025f);
            var elLeLocal = new Vector3(0f, 0f, 4.049f);
            var elTeLocal = Vector3.zero;
            var cnSpindleLocal = new Vector3(0f, 0f, -1.112f);
            var cnLeLocal = Vector3.zero;
            var cnTeLocal = new Vector3(0f, 0f, -2.223f);

            var portElSpindle0 = LocalPoint(portElPivot, elSpindleLocal);
            var starElSpindle0 = LocalPoint(starElPivot, elSpindleLocal);
            var portElLe0 = LocalPoint(portElPivot, elLeLocal);
            var starElLe0 = LocalPoint(starElPivot, elLeLocal);
            var portElTe0 = LocalPoint(portElPivot, elTeLocal);
            var starElTe0 = LocalPoint(starElPivot, elTeLocal);
            var portCnSpindle0 = LocalPoint(portCnPivot, cnSpindleLocal);
            var starCnSpindle0 = LocalPoint(starCnPivot, cnSpindleLocal);
            var portCnLe0 = LocalPoint(portCnPivot, cnLeLocal);
            var starCnLe0 = LocalPoint(starCnPivot, cnLeLocal);
            var portCnTe0 = LocalPoint(portCnPivot, cnTeLocal);
            var starCnTe0 = LocalPoint(starCnPivot, cnTeLocal);

            var maxSpindleDrift = 0f;
            float TrackDrift(Vector3 current, Vector3 baseline, string label)
            {
                var d = Vector3.Distance(current, baseline);
                maxSpindleDrift = Mathf.Max(maxSpindleDrift, d);
                if (d > 0.01f)
                    throw new InvalidOperationException($"Spindle drifted too far ({label}): {d:F4} m.");
                return d;
            }
            var maxRootDx = 0f;
            void TrackRootDx(Vector3 delta, string label)
            {
                var dx = Mathf.Abs(delta.x);
                maxRootDx = Mathf.Max(maxRootDx, dx);
                if (dx > 0.005f)
                    throw new InvalidOperationException($"Root separated laterally ({label}): |dX|={dx:F4} m.");
            }

            var dfBurnerL0 = plane.transform.InverseTransformPoint(burnerRingL.position);
            var dfBurnerR0 = plane.transform.InverseTransformPoint(burnerRingR.position);

            // 1. Pitch Up (pitch=-1): MainFlap + SubFlap both UP; elevons & canards stay neutral; both nozzles pitch UP.
            foreach (var step in HoldInputs(-1f, 0f, 0f, 0.6f, true, "pitch-up"))
                yield return step;
            var puMainL = SurfaceLocalCenterY(byName["PortFlapMain_34"].Pivot) - flapNeutralY["PortFlapMain_34"];
            var puMainR = SurfaceLocalCenterY(byName["StarFlapMain_62"].Pivot) - flapNeutralY["StarFlapMain_62"];
            var puSubL = SurfaceLocalCenterY(byName["PortFlapSub_32"].Pivot) - flapNeutralY["PortFlapSub_32"];
            var puSubR = SurfaceLocalCenterY(byName["StarFlapSub_60"].Pivot) - flapNeutralY["StarFlapSub_60"];
            var puAngMainL = AngleOf("PortFlapMain_34");
            var puAngMainR = AngleOf("StarFlapMain_62");
            var puAngElMax = Mathf.Max(Mathf.Abs(AngleOf("PortElevon_52")), Mathf.Abs(AngleOf("StarElevon_49")));
            var puAngCnMax = Mathf.Max(Mathf.Abs(AngleOf("PortCanardTip_54")), Mathf.Abs(AngleOf("StarCanardTip_57")));
            var puVisPitchL = GimbalPitch(gimbalL);
            var puVisPitchR = GimbalPitch(gimbalR);
            var puPhysPitchL = PhysicsPitchAngle(leftEng);
            var puPhysPitchR = PhysicsPitchAngle(rightEng);
            var puBurnerLDy = plane.transform.InverseTransformPoint(burnerRingL.position).y - dfBurnerL0.y;
            var puBurnerRDy = plane.transform.InverseTransformPoint(burnerRingR.position).y - dfBurnerR0.y;
            Logger.LogInfo($"Pitch-up: Main dY=({puMainL:+0.0000;-0.0000;0.0000},{puMainR:+0.0000;-0.0000;0.0000}) ang=({puAngMainL:+0.0;-0.0;0.0},{puAngMainR:+0.0;-0.0;0.0}), Sub dY=({puSubL:+0.0000;-0.0000;0.0000},{puSubR:+0.0000;-0.0000;0.0000}), maxEl={puAngElMax:F2}, maxCn={puAngCnMax:F2}, tvcVisPitch=({puVisPitchL:+0.00;-0.00;0.00},{puVisPitchR:+0.00;-0.00;0.00}) deg, tvcPhysPitch=({puPhysPitchL:+0.00;-0.00;0.00},{puPhysPitchR:+0.00;-0.00;0.00}) deg, burnerDy=({puBurnerLDy:+0.000;-0.000;0.000},{puBurnerRDy:+0.000;-0.000;0.000}) m.");
            if (puMainL <= 0.05f || puMainR <= 0.05f || Mathf.Abs(puAngMainL) <= 20f || Mathf.Abs(puAngMainR) <= 20f)
                throw new InvalidOperationException($"Pitch-up MainFlap check failed: dY=({puMainL:F4},{puMainR:F4}), ang=({puAngMainL:F1},{puAngMainR:F1}).");
            if (puSubL <= 0.03f || puSubR <= 0.03f)
                throw new InvalidOperationException($"Pitch-up SubFlap check failed: dY=({puSubL:F4},{puSubR:F4}).");
            if (puAngElMax >= 8.0f || puAngCnMax >= 8.0f)
                throw new InvalidOperationException($"Pitch-up leaked into elevon/canard: maxEl={puAngElMax:F2}, maxCn={puAngCnMax:F2}.");
            if (puVisPitchL < 3.5f || puVisPitchR < 3.5f || puPhysPitchL < 3.5f || puPhysPitchR < 3.5f || puBurnerLDy <= 0.045f || puBurnerRDy <= 0.045f)
                throw new InvalidOperationException($"Dogfight pitch-up TVC failed: vis=({puVisPitchL:F2},{puVisPitchR:F2}), phys=({puPhysPitchL:F2},{puPhysPitchR:F2}), burnerDy=({puBurnerLDy:F3},{puBurnerRDy:F3}).");
            foreach (var step in Shoot("surfaces-dogfight-pitch-up", new Vector3(0f, 0.35f, -5.0f), new Vector3(-6.2f, 2.8f, -11.5f)))
                yield return step;

            // 2. Pitch Down (pitch=+1): MainFlap + SubFlap both DOWN; both nozzles pitch DOWN.
            foreach (var step in HoldInputs(1f, 0f, 0f, 0.6f, true, "pitch-down"))
                yield return step;
            var pdMainL = SurfaceLocalCenterY(byName["PortFlapMain_34"].Pivot) - flapNeutralY["PortFlapMain_34"];
            var pdMainR = SurfaceLocalCenterY(byName["StarFlapMain_62"].Pivot) - flapNeutralY["StarFlapMain_62"];
            var pdSubL = SurfaceLocalCenterY(byName["PortFlapSub_32"].Pivot) - flapNeutralY["PortFlapSub_32"];
            var pdSubR = SurfaceLocalCenterY(byName["StarFlapSub_60"].Pivot) - flapNeutralY["StarFlapSub_60"];
            var pdAngMainL = AngleOf("PortFlapMain_34");
            var pdAngMainR = AngleOf("StarFlapMain_62");
            var pdVisPitchL = GimbalPitch(gimbalL);
            var pdVisPitchR = GimbalPitch(gimbalR);
            var pdPhysPitchL = PhysicsPitchAngle(leftEng);
            var pdPhysPitchR = PhysicsPitchAngle(rightEng);
            var pdBurnerLDy = plane.transform.InverseTransformPoint(burnerRingL.position).y - dfBurnerL0.y;
            var pdBurnerRDy = plane.transform.InverseTransformPoint(burnerRingR.position).y - dfBurnerR0.y;
            Logger.LogInfo($"Pitch-down: Main dY=({pdMainL:+0.0000;-0.0000;0.0000},{pdMainR:+0.0000;-0.0000;0.0000}) ang=({pdAngMainL:+0.0;-0.0;0.0},{pdAngMainR:+0.0;-0.0;0.0}), Sub dY=({pdSubL:+0.0000;-0.0000;0.0000},{pdSubR:+0.0000;-0.0000;0.0000}), tvcVisPitch=({pdVisPitchL:+0.00;-0.00;0.00},{pdVisPitchR:+0.00;-0.00;0.00}) deg, tvcPhysPitch=({pdPhysPitchL:+0.00;-0.00;0.00},{pdPhysPitchR:+0.00;-0.00;0.00}) deg, burnerDy=({pdBurnerLDy:+0.000;-0.000;0.000},{pdBurnerRDy:+0.000;-0.000;0.000}) m.");
            if (pdMainL >= -0.05f || pdMainR >= -0.05f || Mathf.Abs(pdAngMainL) <= 18f || Mathf.Abs(pdAngMainR) <= 18f)
                throw new InvalidOperationException($"Pitch-down MainFlap check failed: dY=({pdMainL:F4},{pdMainR:F4}), ang=({pdAngMainL:F1},{pdAngMainR:F1}).");
            if (pdSubL >= -0.01f || pdSubR >= -0.01f)
                throw new InvalidOperationException($"Pitch-down SubFlap check failed: dY=({pdSubL:F4},{pdSubR:F4}).");
            if (pdVisPitchL > -3.5f || pdVisPitchR > -3.5f || pdPhysPitchL > -3.5f || pdPhysPitchR > -3.5f || pdBurnerLDy >= -0.045f || pdBurnerRDy >= -0.045f)
                throw new InvalidOperationException($"Dogfight pitch-down TVC failed: vis=({pdVisPitchL:F2},{pdVisPitchR:F2}), phys=({pdPhysPitchL:F2},{pdPhysPitchR:F2}), burnerDy=({pdBurnerLDy:F3},{pdBurnerRDy:F3}).");
            foreach (var step in Shoot("surfaces-dogfight-pitch-down", new Vector3(0f, 0.35f, -5.0f), new Vector3(-6.2f, 2.8f, -11.5f)))
                yield return step;

            // 3. Roll Right (roll=+1): Rear elevons & forward canards oppose around horizontal aircraft-X spindles; nozzles differentially pitch L-down/R-up.
            foreach (var step in HoldInputs(0f, 1f, 0f, 0.6f, true, "roll-right"))
                yield return step;
            var rrPortTe = LocalPoint(portElPivot, elTeLocal) - portElTe0;
            var rrPortLe = LocalPoint(portElPivot, elLeLocal) - portElLe0;
            var rrStarTe = LocalPoint(starElPivot, elTeLocal) - starElTe0;
            var rrStarLe = LocalPoint(starElPivot, elLeLocal) - starElLe0;
            var rrPortCnLe = LocalPoint(portCnPivot, cnLeLocal) - portCnLe0;
            var rrPortCnTe = LocalPoint(portCnPivot, cnTeLocal) - portCnTe0;
            var rrStarCnLe = LocalPoint(starCnPivot, cnLeLocal) - starCnLe0;
            var rrStarCnTe = LocalPoint(starCnPivot, cnTeLocal) - starCnTe0;
            TrackDrift(LocalPoint(portElPivot, elSpindleLocal), portElSpindle0, "roll-right PortElevon");
            TrackDrift(LocalPoint(starElPivot, elSpindleLocal), starElSpindle0, "roll-right StarElevon");
            TrackDrift(LocalPoint(portCnPivot, cnSpindleLocal), portCnSpindle0, "roll-right PortCanard");
            TrackDrift(LocalPoint(starCnPivot, cnSpindleLocal), starCnSpindle0, "roll-right StarCanard");
            TrackRootDx(rrPortTe, "roll-right PortElevon TE");
            TrackRootDx(rrPortLe, "roll-right PortElevon LE");
            TrackRootDx(rrStarTe, "roll-right StarElevon TE");
            TrackRootDx(rrStarLe, "roll-right StarElevon LE");
            TrackRootDx(rrPortCnLe, "roll-right PortCanard LE");
            TrackRootDx(rrPortCnTe, "roll-right PortCanard TE");
            TrackRootDx(rrStarCnLe, "roll-right StarCanard LE");
            TrackRootDx(rrStarCnTe, "roll-right StarCanard TE");
            var rrFlapMax = new[] { "PortFlapMain_34", "StarFlapMain_62", "PortFlapSub_32", "StarFlapSub_60" }.Max(n => Mathf.Abs(AngleOf(n)));
            var rrInputs = plane.GetInputs();
            var rrVisPitchL = GimbalPitch(gimbalL);
            var rrVisPitchR = GimbalPitch(gimbalR);
            var rrPhysPitchL = PhysicsPitchAngle(leftEng);
            var rrPhysPitchR = PhysicsPitchAngle(rightEng);
            var rrBurnerLDy = plane.transform.InverseTransformPoint(burnerRingL.position).y - dfBurnerL0.y;
            var rrBurnerRDy = plane.transform.InverseTransformPoint(burnerRingR.position).y - dfBurnerR0.y;
            Logger.LogInfo($"Roll-right: fbw=({rrInputs.pitch:F2},{rrInputs.yaw:F2},{rrInputs.roll:F2}), PortEl TE dY={rrPortTe.y:+0.000;-0.000;0.000} LE dY={rrPortLe.y:+0.000;-0.000;0.000}, StarEl TE dY={rrStarTe.y:+0.000;-0.000;0.000} LE dY={rrStarLe.y:+0.000;-0.000;0.000}, PortCn TE dY={rrPortCnTe.y:+0.000;-0.000;0.000} LE dY={rrPortCnLe.y:+0.000;-0.000;0.000}, StarCn TE dY={rrStarCnTe.y:+0.000;-0.000;0.000} LE dY={rrStarCnLe.y:+0.000;-0.000;0.000}, tvcVisPitch=({rrVisPitchL:+0.00;-0.00;0.00},{rrVisPitchR:+0.00;-0.00;0.00}) deg, tvcPhysPitch=({rrPhysPitchL:+0.00;-0.00;0.00},{rrPhysPitchR:+0.00;-0.00;0.00}) deg, burnerDy=({rrBurnerLDy:+0.000;-0.000;0.000},{rrBurnerRDy:+0.000;-0.000;0.000}) m, maxFlap={rrFlapMax:F2}, maxDrift={maxSpindleDrift:F4}m, maxRootDx={maxRootDx:F4}m.");
            foreach (var step in Shoot("surfaces-dogfight-roll-R", new Vector3(0f, 0.8f, -7.2f), new Vector3(0f, 5.8f, -15.5f)))
                yield return step;
            foreach (var step in Shoot("surfaces-dogfight-roll-R-nozzles", new Vector3(0f, 0.65f, -9.0f), new Vector3(0f, 2.2f, -13.4f)))
                yield return step;
            foreach (var step in Shoot("surfaces-elevon-pivot-closeup", new Vector3(-2.17f, 0.55f, -7.22f), new Vector3(-6.2f, 2.2f, -7.4f)))
                yield return step;
            if (rrPortTe.y >= -0.40f || rrPortLe.y <= 0.40f || rrStarTe.y <= 0.40f || rrStarLe.y >= -0.40f)
                throw new InvalidOperationException($"Roll-right elevon opposition check failed: Port(TE={rrPortTe.y:F3},LE={rrPortLe.y:F3}), Star(TE={rrStarTe.y:F3},LE={rrStarLe.y:F3}).");
            if (rrPortCnTe.y >= -0.22f || rrPortCnLe.y <= 0.22f || rrStarCnTe.y <= 0.22f || rrStarCnLe.y >= -0.22f)
                throw new InvalidOperationException($"Roll-right canard opposition check failed: Port(TE={rrPortCnTe.y:F3},LE={rrPortCnLe.y:F3}), Star(TE={rrStarCnTe.y:F3},LE={rrStarCnLe.y:F3}).");
            if (rrFlapMax >= 8.0f)
                throw new InvalidOperationException($"Roll-right leaked into wing flaps: maxFlap={rrFlapMax:F2}.");
            if (rrVisPitchL > -2.5f || rrVisPitchR < 2.5f || rrPhysPitchL > -2.5f || rrPhysPitchR < 2.5f || rrBurnerLDy >= -0.03f || rrBurnerRDy <= 0.03f)
                throw new InvalidOperationException($"Dogfight roll-right differential TVC failed: vis=({rrVisPitchL:F2},{rrVisPitchR:F2}), phys=({rrPhysPitchL:F2},{rrPhysPitchR:F2}), burnerDy=({rrBurnerLDy:F3},{rrBurnerRDy:F3}).");

            // 4. Yaw Right (yaw=+1): Horizontal-shaft ruddervators, opposing canards & subtle dogfight yaw TVC.
            pitch = 0f;
            roll = 0f;
            yaw = 0f;
            foreach (var step in ResetRollPose(plane, 165f))
                yield return step;
            var dogfightStartFwd = Vector3.ProjectOnPlane(plane.transform.forward, Vector3.up).normalized;
            var dogfightYawRate = 0f;
            var dogfightYawEnd = Time.time + 1.0f;
            pitch = 0f;
            roll = 0f;
            yaw = 1f;
            while (Time.time < dogfightYawEnd)
            {
                throttle = plane.speed > 180f ? 0.05f : (plane.speed < 130f ? 0.45f : 0.25f);
                if (GetWingPos("LeftPos") < 0.95f || GetWingPos("RightPos") < 0.95f)
                    throw new InvalidOperationException($"Wings started folding during yaw-right (L={GetWingPos("LeftPos"):F2}, R={GetWingPos("RightPos"):F2}, speed={plane.speed:F1}).");
                dogfightYawRate = Mathf.Max(dogfightYawRate, YawRateDeg());
                DismissPause();
                yield return null;
            }
            var dogfightYawFinal = YawRateDeg();
            var dogfightEndFwd = Vector3.ProjectOnPlane(plane.transform.forward, Vector3.up).normalized;
            var dogfightHeadingDelta = Vector3.SignedAngle(dogfightStartFwd, dogfightEndFwd, Vector3.up);
            var dfVisYawL = GimbalYaw(gimbalL);
            var dfVisYawR = GimbalYaw(gimbalR);
            var dfPhysYawL = PhysicsYawAngle(leftEng);
            var dfPhysYawR = PhysicsYawAngle(rightEng);
            var dfBurnerLDx = plane.transform.InverseTransformPoint(burnerRingL.position).x - dfBurnerL0.x;
            var dfBurnerRDx = plane.transform.InverseTransformPoint(burnerRingR.position).x - dfBurnerR0.x;
            var yrPortElTe = LocalPoint(portElPivot, elTeLocal) - portElTe0;
            var yrPortElLe = LocalPoint(portElPivot, elLeLocal) - portElLe0;
            var yrStarElTe = LocalPoint(starElPivot, elTeLocal) - starElTe0;
            var yrStarElLe = LocalPoint(starElPivot, elLeLocal) - starElLe0;
            var yrPortCnLe = LocalPoint(portCnPivot, cnLeLocal) - portCnLe0;
            var yrPortCnTe = LocalPoint(portCnPivot, cnTeLocal) - portCnTe0;
            var yrStarCnLe = LocalPoint(starCnPivot, cnLeLocal) - starCnLe0;
            var yrStarCnTe = LocalPoint(starCnPivot, cnTeLocal) - starCnTe0;
            TrackDrift(LocalPoint(portElPivot, elSpindleLocal), portElSpindle0, "yaw-right PortElevon");
            TrackDrift(LocalPoint(starElPivot, elSpindleLocal), starElSpindle0, "yaw-right StarElevon");
            TrackDrift(LocalPoint(portCnPivot, cnSpindleLocal), portCnSpindle0, "yaw-right PortCanard");
            TrackDrift(LocalPoint(starCnPivot, cnSpindleLocal), starCnSpindle0, "yaw-right StarCanard");
            TrackRootDx(yrPortElTe, "yaw-right PortElevon TE");
            TrackRootDx(yrPortElLe, "yaw-right PortElevon LE");
            TrackRootDx(yrStarElTe, "yaw-right StarElevon TE");
            TrackRootDx(yrStarElLe, "yaw-right StarElevon LE");
            TrackRootDx(yrPortCnLe, "yaw-right PortCanard LE");
            TrackRootDx(yrPortCnTe, "yaw-right PortCanard TE");
            TrackRootDx(yrStarCnLe, "yaw-right StarCanard LE");
            TrackRootDx(yrStarCnTe, "yaw-right StarCanard TE");
            var yrFlapMax = new[] { "PortFlapMain_34", "StarFlapMain_62", "PortFlapSub_32", "StarFlapSub_60" }.Max(n => Mathf.Abs(AngleOf(n)));
            var yrInputs = plane.GetInputs();
            Logger.LogInfo($"Yaw-right (dogfight): fbw=({yrInputs.pitch:F2},{yrInputs.yaw:F2},{yrInputs.roll:F2}), yawRatePeak={dogfightYawRate:F2} deg/s, yawRateFinal={dogfightYawFinal:F2} deg/s, headingDelta={dogfightHeadingDelta:F2} deg, tvcVisYaw=({dfVisYawL:+0.00;-0.00;0.00},{dfVisYawR:+0.00;-0.00;0.00}) deg, tvcPhysYaw=({dfPhysYawL:+0.00;-0.00;0.00},{dfPhysYawR:+0.00;-0.00;0.00}) deg, burnerDx=({dfBurnerLDx:+0.000;-0.000;0.000},{dfBurnerRDx:+0.000;-0.000;0.000}) m, El TE dY=({yrPortElTe.y:+0.000;-0.000;0.000},{yrStarElTe.y:+0.000;-0.000;0.000}) LE dY=({yrPortElLe.y:+0.000;-0.000;0.000},{yrStarElLe.y:+0.000;-0.000;0.000}), Cn TE dY=({yrPortCnTe.y:+0.000;-0.000;0.000},{yrStarCnTe.y:+0.000;-0.000;0.000}) LE dY=({yrPortCnLe.y:+0.000;-0.000;0.000},{yrStarCnLe.y:+0.000;-0.000;0.000}), maxFlap={yrFlapMax:F2}, maxDrift={maxSpindleDrift:F4}m, maxRootDx={maxRootDx:F4}m.");
            if (yrPortElTe.y <= 0.35f || yrPortElLe.y >= -0.35f || yrStarElTe.y >= -0.35f || yrStarElLe.y <= 0.35f)
                throw new InvalidOperationException($"Yaw-right elevon vertical check failed: Port(TE={yrPortElTe.y:F3},LE={yrPortElLe.y:F3}), Star(TE={yrStarElTe.y:F3},LE={yrStarElLe.y:F3}).");
            if (yrPortCnTe.y >= -0.22f || yrPortCnLe.y <= 0.22f || yrStarCnTe.y <= 0.22f || yrStarCnLe.y >= -0.22f)
                throw new InvalidOperationException($"Yaw-right canard vertical check failed: Port(TE={yrPortCnTe.y:F3},LE={yrPortCnLe.y:F3}), Star(TE={yrStarCnTe.y:F3},LE={yrStarCnLe.y:F3}).");
            if (yrFlapMax >= 8.0f)
                throw new InvalidOperationException($"Yaw-right leaked into wing flaps: maxFlap={yrFlapMax:F2}.");
            if (dfVisYawL > -2.5f || dfVisYawR > -2.5f || dfPhysYawL > -2.5f || dfPhysYawR > -2.5f || dfBurnerLDx <= 0.035f || dfBurnerRDx <= 0.035f)
                throw new InvalidOperationException($"Dogfight yaw-right TVC failed: vis=({dfVisYawL:F2},{dfVisYawR:F2}), phys=({dfPhysYawL:F2},{dfPhysYawR:F2}), burnerDx=({dfBurnerLDx:F3},{dfBurnerRDx:F3}).");
            foreach (var step in Shoot("surfaces-dogfight-yaw-R", new Vector3(0f, 0.4f, -2.5f), new Vector3(0f, 16.5f, -5.0f)))
                yield return step;
            foreach (var step in Shoot("surfaces-canards-yaw-R", new Vector3(0f, 0.45f, 1.5f), new Vector3(0f, 6.2f, 2.2f)))
                yield return step;
            foreach (var step in Shoot("surfaces-canards-yaw-R-quarter", new Vector3(0f, 0.45f, 1.8f), new Vector3(-4.5f, 2.0f, 4.8f)))
                yield return step;

            // 5. Stealth-mode (folded wings) verification: pitch (MainFlap + Elevon), roll (Canard + Elevon), yaw (TVC nozzles only, reduced yaw rate).
            pitch = 0f;
            roll = 0f;
            yaw = 0f;
            foreach (var step in ResetRollPose(plane, 300f))
                yield return step;
            var foldDeadline = Time.realtimeSinceStartup + 15f;
            while (GetWingPos("LeftPos") > 0.01f || GetWingPos("RightPos") > 0.01f)
            {
                throttle = 0.85f;
                CheckDeadline(foldDeadline, $"Surface probe fold timeout: L={GetWingPos("LeftPos"):F2}, R={GetWingPos("RightPos"):F2}, speed={plane.speed:F1}.");
                DismissPause();
                yield return null;
            }
            foreach (var step in HoldInputs(0f, 0f, 0f, 0.4f, false, "stealth neutral settle"))
                yield return step;

            var stMainNeutralY = new[] { "PortFlapMain_34", "StarFlapMain_62" }
                .ToDictionary(n => n, n => SurfaceLocalCenterY(byName[n].Pivot), StringComparer.Ordinal);
            var stPortElSpindle0 = LocalPoint(portElPivot, elSpindleLocal);
            var stStarElSpindle0 = LocalPoint(starElPivot, elSpindleLocal);
            var stPortElLe0 = LocalPoint(portElPivot, elLeLocal);
            var stStarElLe0 = LocalPoint(starElPivot, elLeLocal);
            var stPortElTe0 = LocalPoint(portElPivot, elTeLocal);
            var stStarElTe0 = LocalPoint(starElPivot, elTeLocal);
            var stPortCnSpindle0 = LocalPoint(portCnPivot, cnSpindleLocal);
            var stStarCnSpindle0 = LocalPoint(starCnPivot, cnSpindleLocal);
            var stPortCnLe0 = LocalPoint(portCnPivot, cnLeLocal);
            var stStarCnLe0 = LocalPoint(starCnPivot, cnLeLocal);
            var stPortCnTe0 = LocalPoint(portCnPivot, cnTeLocal);
            var stStarCnTe0 = LocalPoint(starCnPivot, cnTeLocal);
            var stBurnerL0 = plane.transform.InverseTransformPoint(burnerRingL.position);
            var stBurnerR0 = plane.transform.InverseTransformPoint(burnerRingR.position);

            // 5a. Stealth Pitch Up (pitch=-1): MainFlap + Elevon UP; SubFlap locked, Canard neutral; nozzles pitch UP, yaw subtle.
            foreach (var step in HoldInputs(-1f, 0f, 0f, 0.6f, false, "stealth pitch-up"))
                yield return step;
            var spuMainL = SurfaceLocalCenterY(byName["PortFlapMain_34"].Pivot) - stMainNeutralY["PortFlapMain_34"];
            var spuMainR = SurfaceLocalCenterY(byName["StarFlapMain_62"].Pivot) - stMainNeutralY["StarFlapMain_62"];
            var spuAngMainL = AngleOf("PortFlapMain_34");
            var spuAngMainR = AngleOf("StarFlapMain_62");
            var spuPortElTe = LocalPoint(portElPivot, elTeLocal) - stPortElTe0;
            var spuStarElTe = LocalPoint(starElPivot, elTeLocal) - stStarElTe0;
            TrackDrift(LocalPoint(portElPivot, elSpindleLocal), stPortElSpindle0, "stealth pitch-up PortElevon");
            TrackDrift(LocalPoint(starElPivot, elSpindleLocal), stStarElSpindle0, "stealth pitch-up StarElevon");
            TrackRootDx(spuPortElTe, "stealth pitch-up PortElevon TE");
            TrackRootDx(spuStarElTe, "stealth pitch-up StarElevon TE");
            var spuSubMax = Mathf.Max(Mathf.Abs(AngleOf("PortFlapSub_32")), Mathf.Abs(AngleOf("StarFlapSub_60")));
            var spuCanardMax = Mathf.Max(Mathf.Abs(AngleOf("PortCanardTip_54")), Mathf.Abs(AngleOf("StarCanardTip_57")));
            var spuYawGimbalMax = Mathf.Max(Mathf.Abs(GimbalYaw(gimbalL)), Mathf.Abs(GimbalYaw(gimbalR)));
            var spuVisPitchL = GimbalPitch(gimbalL);
            var spuVisPitchR = GimbalPitch(gimbalR);
            var spuPhysPitchL = PhysicsPitchAngle(leftEng);
            var spuPhysPitchR = PhysicsPitchAngle(rightEng);
            var spuBurnerLDy = plane.transform.InverseTransformPoint(burnerRingL.position).y - stBurnerL0.y;
            var spuBurnerRDy = plane.transform.InverseTransformPoint(burnerRingR.position).y - stBurnerR0.y;
            Logger.LogInfo($"Stealth pitch-up: Main dY=({spuMainL:+0.000;-0.000;0.000},{spuMainR:+0.000;-0.000;0.000}) ang=({spuAngMainL:+0.0;-0.0;0.0},{spuAngMainR:+0.0;-0.0;0.0}), El TE dY=({spuPortElTe.y:+0.000;-0.000;0.000},{spuStarElTe.y:+0.000;-0.000;0.000}), maxSub={spuSubMax:F2}, maxCn={spuCanardMax:F2}, tvcVisPitch=({spuVisPitchL:+0.00;-0.00;0.00},{spuVisPitchR:+0.00;-0.00;0.00}) deg, tvcPhysPitch=({spuPhysPitchL:+0.00;-0.00;0.00},{spuPhysPitchR:+0.00;-0.00;0.00}) deg, burnerDy=({spuBurnerLDy:+0.000;-0.000;0.000},{spuBurnerRDy:+0.000;-0.000;0.000}) m, maxYawGimbal={spuYawGimbalMax:F2}.");
            foreach (var step in Shoot("surfaces-stealth-pitch-up", new Vector3(0f, 0.4f, -6.0f), new Vector3(-6.2f, 2.8f, -11.5f)))
                yield return step;
            foreach (var step in Shoot("surfaces-stealth-pitch-up-nozzles", new Vector3(0f, 0.65f, -9.0f), new Vector3(-4.2f, 1.4f, -12.6f)))
                yield return step;
            if (spuMainL <= 0.035f || spuMainR <= 0.035f || Mathf.Abs(spuAngMainL) <= 14f || Mathf.Abs(spuAngMainR) <= 14f)
                throw new InvalidOperationException($"Stealth pitch-up MainFlap check failed: dY=({spuMainL:F4},{spuMainR:F4}), ang=({spuAngMainL:F1},{spuAngMainR:F1}).");
            if (spuPortElTe.y <= 0.35f || spuStarElTe.y <= 0.35f)
                throw new InvalidOperationException($"Stealth pitch-up Elevon check failed: TE dY=({spuPortElTe.y:F3},{spuStarElTe.y:F3}).");
            if (spuSubMax > 0.5f)
                throw new InvalidOperationException($"Stealth pitch-up unlocked SubFlap: {spuSubMax:F2} deg.");
            if (spuCanardMax >= 6f)
                throw new InvalidOperationException($"Stealth pitch-up leaked into Canard: {spuCanardMax:F2} deg.");
            if (spuYawGimbalMax > 1.5f)
                throw new InvalidOperationException($"Stealth pitch-up activated nozzle yaw gimbal beyond yaw-damper trim: {spuYawGimbalMax:F2} deg.");
            if (spuVisPitchL < 3.5f || spuVisPitchR < 3.5f || spuPhysPitchL < 3.5f || spuPhysPitchR < 3.5f || spuBurnerLDy <= 0.045f || spuBurnerRDy <= 0.045f)
                throw new InvalidOperationException($"Stealth pitch-up TVC failed: vis=({spuVisPitchL:F2},{spuVisPitchR:F2}), phys=({spuPhysPitchL:F2},{spuPhysPitchR:F2}), burnerDy=({spuBurnerLDy:F3},{spuBurnerRDy:F3}).");

            // 5b. Stealth Roll Right (roll=+1): Canard + Elevon oppose; SubFlap locked, MainFlap neutral; nozzles differentially pitch L-down/R-up.
            foreach (var step in HoldInputs(0f, 1f, 0f, 0.6f, false, "stealth roll-right"))
                yield return step;
            var srrPortCnTe = LocalPoint(portCnPivot, cnTeLocal) - stPortCnTe0;
            var srrPortCnLe = LocalPoint(portCnPivot, cnLeLocal) - stPortCnLe0;
            var srrStarCnTe = LocalPoint(starCnPivot, cnTeLocal) - stStarCnTe0;
            var srrStarCnLe = LocalPoint(starCnPivot, cnLeLocal) - stStarCnLe0;
            var srrPortElTe = LocalPoint(portElPivot, elTeLocal) - stPortElTe0;
            var srrPortElLe = LocalPoint(portElPivot, elLeLocal) - stPortElLe0;
            var srrStarElTe = LocalPoint(starElPivot, elTeLocal) - stStarElTe0;
            var srrStarElLe = LocalPoint(starElPivot, elLeLocal) - stStarElLe0;
            TrackDrift(LocalPoint(portCnPivot, cnSpindleLocal), stPortCnSpindle0, "stealth roll-right PortCanard");
            TrackDrift(LocalPoint(starCnPivot, cnSpindleLocal), stStarCnSpindle0, "stealth roll-right StarCanard");
            TrackDrift(LocalPoint(portElPivot, elSpindleLocal), stPortElSpindle0, "stealth roll-right PortElevon");
            TrackDrift(LocalPoint(starElPivot, elSpindleLocal), stStarElSpindle0, "stealth roll-right StarElevon");
            TrackRootDx(srrPortCnTe, "stealth roll-right PortCanard TE");
            TrackRootDx(srrStarCnTe, "stealth roll-right StarCanard TE");
            TrackRootDx(srrPortCnLe, "stealth roll-right PortCanard LE");
            TrackRootDx(srrStarCnLe, "stealth roll-right StarCanard LE");
            TrackRootDx(srrPortElTe, "stealth roll-right PortElevon TE");
            TrackRootDx(srrStarElTe, "stealth roll-right StarElevon TE");
            TrackRootDx(srrPortElLe, "stealth roll-right PortElevon LE");
            TrackRootDx(srrStarElLe, "stealth roll-right StarElevon LE");
            var srrSubMax = Mathf.Max(Mathf.Abs(AngleOf("PortFlapSub_32")), Mathf.Abs(AngleOf("StarFlapSub_60")));
            var srrMainMax = Mathf.Max(Mathf.Abs(AngleOf("PortFlapMain_34")), Mathf.Abs(AngleOf("StarFlapMain_62")));
            var srrYawGimbalMax = Mathf.Max(Mathf.Abs(GimbalYaw(gimbalL)), Mathf.Abs(GimbalYaw(gimbalR)));
            var srrVisPitchL = GimbalPitch(gimbalL);
            var srrVisPitchR = GimbalPitch(gimbalR);
            var srrPhysPitchL = PhysicsPitchAngle(leftEng);
            var srrPhysPitchR = PhysicsPitchAngle(rightEng);
            var srrBurnerLDy = plane.transform.InverseTransformPoint(burnerRingL.position).y - stBurnerL0.y;
            var srrBurnerRDy = plane.transform.InverseTransformPoint(burnerRingR.position).y - stBurnerR0.y;
            Logger.LogInfo($"Stealth roll-right: Cn TE dY=({srrPortCnTe.y:+0.000;-0.000;0.000},{srrStarCnTe.y:+0.000;-0.000;0.000}), El TE dY=({srrPortElTe.y:+0.000;-0.000;0.000},{srrStarElTe.y:+0.000;-0.000;0.000}), maxSub={srrSubMax:F2}, maxMain={srrMainMax:F2}, tvcVisPitch=({srrVisPitchL:+0.00;-0.00;0.00},{srrVisPitchR:+0.00;-0.00;0.00}) deg, tvcPhysPitch=({srrPhysPitchL:+0.00;-0.00;0.00},{srrPhysPitchR:+0.00;-0.00;0.00}) deg, burnerDy=({srrBurnerLDy:+0.000;-0.000;0.000},{srrBurnerRDy:+0.000;-0.000;0.000}) m, maxYawGimbal={srrYawGimbalMax:F2}.");
            foreach (var step in Shoot("surfaces-stealth-roll-R", new Vector3(0f, 0.45f, -4.0f), new Vector3(-1.5f, 11.5f, -13.5f)))
                yield return step;
            foreach (var step in Shoot("surfaces-stealth-roll-R-nozzles", new Vector3(0f, 0.65f, -9.0f), new Vector3(0f, 1.8f, -13.4f)))
                yield return step;
            if (srrPortCnTe.y >= -0.20f || srrStarCnTe.y <= 0.20f)
                throw new InvalidOperationException($"Stealth roll-right Canard opposition failed: TE dY=({srrPortCnTe.y:F3},{srrStarCnTe.y:F3}).");
            if (srrPortElTe.y >= -0.28f || srrStarElTe.y <= 0.28f)
                throw new InvalidOperationException($"Stealth roll-right Elevon opposition failed: TE dY=({srrPortElTe.y:F3},{srrStarElTe.y:F3}).");
            if (srrSubMax > 0.5f)
                throw new InvalidOperationException($"Stealth roll-right unlocked SubFlap: {srrSubMax:F2} deg.");
            if (srrMainMax >= 8f)
                throw new InvalidOperationException($"Stealth roll-right leaked into MainFlap: {srrMainMax:F2} deg.");
            if (srrYawGimbalMax > 1.5f)
                throw new InvalidOperationException($"Stealth roll-right activated nozzle yaw gimbal beyond yaw-damper trim: {srrYawGimbalMax:F2} deg.");
            if (srrVisPitchL > -2.5f || srrVisPitchR < 2.5f || srrPhysPitchL > -2.5f || srrPhysPitchR < 2.5f || srrBurnerLDy >= -0.03f || srrBurnerRDy <= 0.03f)
                throw new InvalidOperationException($"Stealth roll-right differential TVC failed: vis=({srrVisPitchL:F2},{srrVisPitchR:F2}), phys=({srrPhysPitchL:F2},{srrPhysPitchR:F2}), burnerDy=({srrBurnerLDy:F3},{srrBurnerRDy:F3}).");

            // 5c. Stealth Yaw Right (yaw=+1): aero surfaces flush, engine yaw TVC active (> 250 m/s), reduced yaw rate vs dogfight.
            pitch = 0f;
            roll = 0f;
            yaw = 0f;
            foreach (var step in ResetRollPose(plane, 300f))
                yield return step;
            var stealthStartFwd = Vector3.ProjectOnPlane(plane.transform.forward, Vector3.up).normalized;
            var stealthYawRate = 0f;
            var stealthYawStart = Time.time;
            var stealthYawEnd = stealthYawStart + 1.0f;
            var nextSampleTime = stealthYawStart + 0.2f;
            pitch = 0f;
            roll = 0f;
            yaw = 1f;
            throttle = 0.90f;
            while (Time.time < stealthYawEnd)
            {
                stealthYawRate = Mathf.Max(stealthYawRate, YawRateDeg());
                if (Time.time >= nextSampleTime)
                {
                    Logger.LogInfo($"Stealth yaw sample t={Time.time - stealthYawStart:F2}s: yawRate={YawRateDeg():F2} deg/s, physTvc=({PhysicsYawAngle(leftEng):+0.00;-0.00;0.00},{PhysicsYawAngle(rightEng):+0.00;-0.00;0.00}) deg, visGimbal=({GimbalYaw(gimbalL):+0.00;-0.00;0.00},{GimbalYaw(gimbalR):+0.00;-0.00;0.00}) deg, fbwYaw={plane.GetInputs().yaw:F2}, speed={plane.speed:F1} m/s.");
                    nextSampleTime += 0.2f;
                }
                DismissPause();
                yield return null;
            }
            var stealthYawFinal = YawRateDeg();
            var stealthEndFwd = Vector3.ProjectOnPlane(plane.transform.forward, Vector3.up).normalized;
            var stealthHeadingDelta = Vector3.SignedAngle(stealthStartFwd, stealthEndFwd, Vector3.up);
            var sySubMax = Mathf.Max(Mathf.Abs(AngleOf("PortFlapSub_32")), Mathf.Abs(AngleOf("StarFlapSub_60")));
            var syMainMax = Mathf.Max(Mathf.Abs(AngleOf("PortFlapMain_34")), Mathf.Abs(AngleOf("StarFlapMain_62")));
            var syCanardMax = Mathf.Max(Mathf.Abs(AngleOf("PortCanardTip_54")), Mathf.Abs(AngleOf("StarCanardTip_57")));
            var syElevonMax = Mathf.Max(Mathf.Abs(AngleOf("PortElevon_52")), Mathf.Abs(AngleOf("StarElevon_49")));
            var syGimbalL = GimbalYaw(gimbalL);
            var syGimbalR = GimbalYaw(gimbalR);
            var syPhysL = PhysicsYawAngle(leftEng);
            var syPhysR = PhysicsYawAngle(rightEng);
            var syBurnerLDx = plane.transform.InverseTransformPoint(burnerRingL.position).x - stBurnerL0.x;
            var syBurnerRDx = plane.transform.InverseTransformPoint(burnerRingR.position).x - stBurnerR0.x;
            var sySpeed = plane.speed;
            Logger.LogInfo($"Stealth yaw-right: speed={sySpeed:F1} m/s, yawRatePeak={stealthYawRate:F2} deg/s (vs dogfight {dogfightYawRate:F2} deg/s), yawRateFinal={stealthYawFinal:F2} deg/s, headingDelta={stealthHeadingDelta:F2} deg (vs dogfight {dogfightHeadingDelta:F2} deg), visualGimbal=({syGimbalL:+0.00;-0.00;0.00},{syGimbalR:+0.00;-0.00;0.00}) deg, physicsTvc=({syPhysL:+0.00;-0.00;0.00},{syPhysR:+0.00;-0.00;0.00}) deg, burnerDx=({syBurnerLDx:+0.000;-0.000;0.000},{syBurnerRDx:+0.000;-0.000;0.000}) m, maxSub={sySubMax:F2}, maxMain={syMainMax:F2}, maxCn={syCanardMax:F2}, maxEl={syElevonMax:F2}.");
            foreach (var step in Shoot("surfaces-stealth-yaw-R-top", new Vector3(0f, 0.4f, -3.5f), new Vector3(0f, 15.5f, -5.5f)))
                yield return step;
            foreach (var step in Shoot("surfaces-stealth-yaw-R-nozzles", new Vector3(0f, 0.65f, -9.0f), new Vector3(0f, 3.2f, -13.6f)))
                yield return step;
            if (sySubMax > 0.5f || syMainMax >= 6f || syCanardMax >= 6f || syElevonMax >= 6f)
                throw new InvalidOperationException($"Stealth yaw-right aero surface not flush: Sub={sySubMax:F2}, Main={syMainMax:F2}, Cn={syCanardMax:F2}, El={syElevonMax:F2}.");
            if (syGimbalL > -3.0f || syGimbalR > -3.0f)
                throw new InvalidOperationException($"Stealth yaw-right visual nozzle gimbal insufficient: L={syGimbalL:F2}, R={syGimbalR:F2} deg.");
            if (syBurnerLDx <= 0.042f || syBurnerRDx <= 0.042f)
                throw new InvalidOperationException($"Stealth yaw-right burner ring did not shift right: L={syBurnerLDx:F3}, R={syBurnerRDx:F3} m.");
            if (syPhysL > -3.0f || syPhysR > -3.0f)
                throw new InvalidOperationException($"Stealth yaw-right physics TVC insufficient above 250 m/s: L={syPhysL:F2}, R={syPhysR:F2} deg (speed={sySpeed:F1}).");
            if (stealthYawRate <= 1.5f || stealthYawRate >= dogfightYawRate * 0.65f)
                throw new InvalidOperationException($"Stealth yaw rate out of expected range: stealth={stealthYawRate:F2} deg/s, dogfight={dogfightYawRate:F2} deg/s.");
            if (stealthHeadingDelta <= 1.0f || stealthHeadingDelta >= dogfightHeadingDelta * 0.65f)
                throw new InvalidOperationException($"Stealth heading turn out of expected range: stealth={stealthHeadingDelta:F2} deg, dogfight={dogfightHeadingDelta:F2} deg.");

            pitch = 0f;
            roll = 0f;
            yaw = 0f;
            chaseCapture = Vector3.zero;
            chaseTarget = Vector3.zero;
            Logger.LogInfo($"Control surfaces verified: pitchUpMain=({puMainL:+0.000;-0.000;0.000},{puMainR:+0.000;-0.000;0.000}), pitchDownMain=({pdMainL:+0.000;-0.000;0.000},{pdMainR:+0.000;-0.000;0.000}), rollElTeDy=({rrPortTe.y:+0.000;-0.000;0.000},{rrStarTe.y:+0.000;-0.000;0.000}), yawElTeDy=({yrPortElTe.y:+0.000;-0.000;0.000},{yrStarElTe.y:+0.000;-0.000;0.000}), yawCnLeDy=({yrPortCnLe.y:+0.000;-0.000;0.000},{yrStarCnLe.y:+0.000;-0.000;0.000}), dogfightYawRate={dogfightYawRate:F2}, dogfightHeading={dogfightHeadingDelta:F2}, stealthYawRate={stealthYawRate:F2}, stealthHeading={stealthHeadingDelta:F2}, stealthGimbal=({syGimbalL:+0.00;-0.00;0.00},{syGimbalR:+0.00;-0.00;0.00}), stealthBurnerDx=({syBurnerLDx:+0.000;-0.000;0.000},{syBurnerRDx:+0.000;-0.000;0.000}), maxRootDx={maxRootDx:F4}m, maxSpindleDrift={maxSpindleDrift:F4}m, maxFoldedLockedDev={Mathf.Max(Mathf.Max(spuSubMax, srrSubMax), sySubMax):F2} deg.");
        }

        private IEnumerable<object> CheckKulbitManeuver(Aircraft plane)
        {
            var pilot = plane.pilots[0];
            pilot.SwitchState(pilot.playerState);
            driven = plane;
            brake = 0f;
            pitch = 0f;
            roll = 0f;
            yaw = 0f;
            throttle = 0.55f;

            var motionType = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetType("Wyvern.WyvernMotion", false))
                .FirstOrDefault(t => t != null)
                ?? throw new InvalidOperationException("Wyvern.WyvernMotion not found.");
            var motion = plane.GetComponent(motionType)
                ?? throw new InvalidOperationException("WyvernMotion component missing.");
            var currentWingStateProp = AccessTools.Property(motionType, "CurrentWingState")
                ?? throw new InvalidOperationException("WyvernMotion.CurrentWingState missing.");
            float GetWingPos(string fieldName)
            {
                var state = currentWingStateProp.GetValue(motion);
                return (float)AccessTools.Field(state.GetType(), fieldName).GetValue(state);
            }
            var gimbalL = AccessTools.Field(motionType, "nozzleGimbalL")?.GetValue(motion)
                ?? throw new InvalidOperationException("WyvernMotion.nozzleGimbalL missing.");
            var gimbalR = AccessTools.Field(motionType, "nozzleGimbalR")?.GetValue(motion)
                ?? throw new InvalidOperationException("WyvernMotion.nozzleGimbalR missing.");
            var gimbalPitchProp = AccessTools.Property(gimbalL.GetType(), "CurrentPitchDeg")
                ?? throw new InvalidOperationException("NozzleGimbal.CurrentPitchDeg missing.");
            var leftEng = (Turbojet)(AccessTools.Field(motionType, "leftEngine")?.GetValue(motion)
                ?? throw new InvalidOperationException("WyvernMotion.leftEngine missing."));
            var rightEng = (Turbojet)(AccessTools.Field(motionType, "rightEngine")?.GetValue(motion)
                ?? throw new InvalidOperationException("WyvernMotion.rightEngine missing."));
            var engineNozzleAnglesField = AccessTools.Field(typeof(Turbojet), "nozzleAngles")
                ?? throw new InvalidOperationException("Turbojet.nozzleAngles missing.");
            float GimbalPitch(object g) => (float)gimbalPitchProp.GetValue(g);
            float PhysicsPitch(Turbojet e) => ((Vector3)engineNozzleAnglesField.GetValue(e)).x;

            foreach (var step in ResetRollPose(plane, 150f))
                yield return step;
            plane.SetGear(false);
            CameraStateManager.i.SwitchState(CameraStateManager.i.chaseState);

            var setupDeadline = Time.realtimeSinceStartup + 20f;
            while (plane.gearState != LandingGear.GearState.LockedRetracted ||
                GetWingPos("LeftPos") < 0.99f || GetWingPos("RightPos") < 0.99f ||
                engines.Any(e => e == null || e.GetRPMRatio() < 0.72f))
            {
                throttle = plane.speed > 170f ? 0.10f : (plane.speed < 135f ? 0.65f : 0.35f);
                CheckDeadline(setupDeadline, $"Kulbit setup timeout: gear={plane.gearState}, L={GetWingPos("LeftPos"):F2}, R={GetWingPos("RightPos"):F2}, speed={plane.speed:F1}.");
                DismissPause();
                yield return null;
            }

            plane.SetFlightAssist(false);
            if (plane.flightAssist)
                throw new InvalidOperationException("Failed to disable Stability Assist for Kulbit probe.");

            var allParts = plane.GetComponentsInChildren<UnitPart>(true);
            var startAlt = plane.GlobalPosition().y;
            var startTime = Time.time;
            var cumPitchDeg = 0f;
            var peakPitchRateDegS = 0f;
            var peakAlphaDeg = 0f;
            var peakPhysPitchTvc = 0f;
            var peakVisPitchTvc = 0f;
            var maxG = 0f;
            var minSpeed = plane.speed;
            var maxAltGain = 0f;
            var captured = new HashSet<string>(StringComparer.Ordinal);
            var nextLog = startTime + 0.5f;

            IEnumerable<object> CaptureSide(string shotName, Vector3 target, Vector3 cam)
            {
                chaseTarget = target;
                chaseCapture = cam;
                yield return null;
                var angVel = plane.transform.InverseTransformDirection(plane.rb.angularVelocity);
                cumPitchDeg += -angVel.x * Time.deltaTime * Mathf.Rad2Deg;
                yield return new WaitForEndOfFrame();
                Capture(shotName);
                yield return new WaitForEndOfFrame();
                angVel = plane.transform.InverseTransformDirection(plane.rb.angularVelocity);
                cumPitchDeg += -angVel.x * Time.deltaTime * Mathf.Rad2Deg;
            }

            Logger.LogInfo($"Kulbit start: speed={plane.speed:F1} m/s, alt={startAlt:F1} m, flightAssist={plane.flightAssist}, wings=({GetWingPos("LeftPos"):F2},{GetWingPos("RightPos"):F2}).");
            pitch = -1f;
            roll = 0f;
            yaw = 0f;
            throttle = 1.0f;

            while (cumPitchDeg < 360f && Time.time - startTime < 7.5f)
            {
                var localVel = plane.transform.InverseTransformDirection(plane.rb.linearVelocity);
                var alphaDeg = localVel.sqrMagnitude > 25f
                    ? Mathf.Atan2(Mathf.Abs(localVel.y), localVel.z) * Mathf.Rad2Deg
                    : 0f;
                var localAngVel = plane.transform.InverseTransformDirection(plane.rb.angularVelocity);
                var pitchRateDegS = -localAngVel.x * Mathf.Rad2Deg;
                cumPitchDeg += pitchRateDegS * Time.deltaTime;
                peakPitchRateDegS = Mathf.Max(peakPitchRateDegS, pitchRateDegS);
                peakAlphaDeg = Mathf.Max(peakAlphaDeg, alphaDeg);
                var physP = Mathf.Max(Mathf.Abs(PhysicsPitch(leftEng)), Mathf.Abs(PhysicsPitch(rightEng)));
                var visP = Mathf.Max(Mathf.Abs(GimbalPitch(gimbalL)), Mathf.Abs(GimbalPitch(gimbalR)));
                peakPhysPitchTvc = Mathf.Max(peakPhysPitchTvc, physP);
                peakVisPitchTvc = Mathf.Max(peakVisPitchTvc, visP);
                maxG = Mathf.Max(maxG, plane.gForce);
                minSpeed = Mathf.Min(minSpeed, plane.speed);
                maxAltGain = Mathf.Max(maxAltGain, plane.GlobalPosition().y - startAlt);

                if (Time.time >= nextLog)
                {
                    Logger.LogInfo($"Kulbit t={Time.time - startTime:F2}s: cumPitch={cumPitchDeg:F1} deg, rate={pitchRateDegS:F1} deg/s, AoA={alphaDeg:F1} deg, speed={plane.speed:F1} m/s, dAlt={plane.GlobalPosition().y - startAlt:+0.0;-0.0;0.0} m, physTvc=({PhysicsPitch(leftEng):+0.0;-0.0;0.0},{PhysicsPitch(rightEng):+0.0;-0.0;0.0}) deg, visTvc=({GimbalPitch(gimbalL):+0.0;-0.0;0.0},{GimbalPitch(gimbalR):+0.0;-0.0;0.0}) deg.");
                    nextLog += 0.5f;
                }

                if (cumPitchDeg >= 45f && captured.Add("entry"))
                {
                    foreach (var step in CaptureSide("kulbit-entry", new Vector3(0f, 0f, -1f), new Vector3(24f, 2f, -1f)))
                        yield return step;
                }
                else if (cumPitchDeg >= 90f && captured.Add("vertical"))
                {
                    foreach (var step in CaptureSide("kulbit-vertical", new Vector3(0f, 0f, -1f), new Vector3(24f, 2f, -1f)))
                        yield return step;
                    foreach (var step in CaptureSide("kulbit-nozzles-max", new Vector3(0f, 0.55f, -7.2f), new Vector3(-4.5f, 1.5f, -11.8f)))
                        yield return step;
                }
                else if (cumPitchDeg >= 180f && captured.Add("inverted"))
                {
                    foreach (var step in CaptureSide("kulbit-inverted", new Vector3(0f, 0f, -1f), new Vector3(24f, 2f, -1f)))
                        yield return step;
                }
                else if (cumPitchDeg >= 270f && captured.Add("nosedown"))
                {
                    foreach (var step in CaptureSide("kulbit-nosedown", new Vector3(0f, 0f, -1f), new Vector3(24f, 2f, -1f)))
                        yield return step;
                }

                DismissPause();
                yield return null;
            }
            var elapsed = Time.time - startTime;

            pitch = 0f;
            roll = 0f;
            yaw = 0f;
            throttle = 0.85f;
            var recoveryStart = Time.time;
            var recoveryEnd = recoveryStart + 1.5f;
            var nextRecLog = recoveryStart + 0.3f;
            while (Time.time < recoveryEnd)
            {
                if (Time.time >= nextRecLog)
                {
                    var rRate = -plane.transform.InverseTransformDirection(plane.rb.angularVelocity).x * Mathf.Rad2Deg;
                    Logger.LogInfo($"Kulbit recovery t={Time.time - recoveryStart:F2}s: pitchRate={rRate:+0.0;-0.0;0.0} deg/s, speed={plane.speed:F1} m/s, physTvc=({PhysicsPitch(leftEng):+0.0;-0.0;0.0},{PhysicsPitch(rightEng):+0.0;-0.0;0.0}) deg, fbwPitch={plane.GetInputs().pitch:+0.00;-0.00;0.00}.");
                    nextRecLog += 0.3f;
                }
                DismissPause();
                yield return null;
            }
            var recoveryPitchRate = Mathf.Abs(plane.transform.InverseTransformDirection(plane.rb.angularVelocity).x * Mathf.Rad2Deg);
            foreach (var step in CaptureSide("kulbit-recovery", new Vector3(0f, 0f, -1f), new Vector3(24f, 2f, -1f)))
                yield return step;

            chaseCapture = Vector3.zero;
            chaseTarget = Vector3.zero;
            var detached = allParts.Count(p => p == null || p.IsDetached());

            Logger.LogInfo($"Kulbit verified: cumPitch={cumPitchDeg:F1} deg in {elapsed:F2}s, peakPitchRate={peakPitchRateDegS:F1} deg/s, peakAoA={peakAlphaDeg:F1} deg, peakPhysTvc={peakPhysPitchTvc:F1} deg, peakVisTvc={peakVisPitchTvc:F1} deg, maxG={maxG:F1}, minSpeed={minSpeed:F1} m/s, maxAltGain={maxAltGain:F1} m, recoveryPitchRate={recoveryPitchRate:F1} deg/s, detached={detached}.");

            if (cumPitchDeg < 360f)
                throw new InvalidOperationException($"Kulbit did not complete 360 deg within 7.5s: cumPitch={cumPitchDeg:F1} deg, peakPitchRate={peakPitchRateDegS:F1}, peakAoA={peakAlphaDeg:F1}, peakPhysTvc={peakPhysPitchTvc:F1}.");
            if (peakPitchRateDegS < 75f)
                throw new InvalidOperationException($"Kulbit peak pitch rate too low: {peakPitchRateDegS:F1} deg/s.");
            if (peakAlphaDeg < 70f)
                throw new InvalidOperationException($"Kulbit peak AoA too low (conventional loop, not post-stall): {peakAlphaDeg:F1} deg.");
            if (peakPhysPitchTvc < 20f)
                throw new InvalidOperationException($"Kulbit peak physics TVC too low: {peakPhysPitchTvc:F1} deg.");
            if (maxAltGain >= 450f)
                throw new InvalidOperationException($"Kulbit altitude gain too large: {maxAltGain:F1} m.");
            if (detached != 0)
                throw new InvalidOperationException($"Kulbit detached {detached} aircraft part(s).");
            if (recoveryPitchRate >= 40f)
                throw new InvalidOperationException($"Kulbit recovery did not damp pitch rate below 40 deg/s: {recoveryPitchRate:F1} deg/s.");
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
                var partBounds = LocalBoundsEnvelope(inv, col.transform, col.sharedMesh.bounds);
                if (!initialized)
                {
                    result = partBounds;
                    initialized = true;
                }
                else
                    result.Encapsulate(partBounds);
            }
            return result;
        }

        private static Bounds LocalBoundsEnvelope(Matrix4x4 worldToPlane, Transform target, Bounds localBounds)
        {
            var toPlane = worldToPlane * target.localToWorldMatrix;
            var result = default(Bounds);
            for (var corner = 0; corner < 8; corner++)
            {
                var localCorner = localBounds.center + Vector3.Scale(localBounds.extents, new Vector3(
                    (corner & 1) == 0 ? -1f : 1f,
                    (corner & 2) == 0 ? -1f : 1f,
                    (corner & 4) == 0 ? -1f : 1f));
                var point = toPlane.MultiplyPoint3x4(localCorner);
                if (corner == 0)
                    result = new Bounds(point, Vector3.zero);
                else
                    result.Encapsulate(point);
            }
            return result;
        }

        private static IEnumerable<object> Spawn(Player player, Airbase airbase, AircraftDefinition definition, Loadout loadout = null, float fuel = 0.55f)
        {
            if (!player.OwnsAirframe(definition, true))
                player.CmdRequestReserveAirframe(definition);
            if (!player.OwnsAirframe(definition, true) && player.CanAffordAirframe(definition))
                player.CmdPurchaseAirframe(definition);
            if (!player.OwnsAirframe(definition, true))
                throw new InvalidOperationException($"The stock reserve and purchase actions did not provide {definition.jsonKey}.");
            observed = null;
            spawnedHangarName = null;
            var request = Spawner.i.RequestSpawnAtAirbase(airbase, definition, new LiveryKey(0), loadout ?? new Loadout(), fuel);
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
                    throw new InvalidOperationException($"{phase} interrupted: aircraftMissing={plane == null}, pilotMissing={pilot == null}, pilotDead={(pilot != null && pilot.dead)}, missingWheels={wheels.Count(wheel => wheel == null)}.");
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
            input.pitch = pitch;
            input.roll = roll;
            input.yaw = yaw;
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

        private static void DumpAudioState(string phase, Aircraft plane)
        {
            var camPos = CameraStateManager.i.transform.position;
            var useCockpit = (bool)AccessTools.Field(typeof(Aircraft), "usingCockpitSounds").GetValue(plane);
            var useDir = (bool)AccessTools.Field(typeof(Aircraft), "useDirectionalAudio").GetValue(plane);
            var flightVol = (float)AccessTools.Field(typeof(Aircraft), "flightSoundVolume").GetValue(plane);
            var rpm = (float)AccessTools.Method(typeof(Aircraft), "GetCombinedJetEngineRPMRatio").Invoke(plane, null);
            var detail = (float)AccessTools.Field(typeof(Unit), "displayDetail").GetValue(plane);
            write($"[AUDIO:{aircraftId}:{phase}] usingCockpit={useCockpit} ign={plane.Ignition} dir={useDir} flightVol={flightVol:F2} meanOpen={plane.MeanOpening:F3} glassDmg={plane.GlassDamage:F3} detail={detail:F2} rpm={rpm:F3} throttle={plane.GetInputs().throttle:F2} camPos={camPos}");

            void LogSrc(string label, AudioSource s)
            {
                if (s == null) { write($"  {label}: <null>"); return; }
                var dist = Vector3.Distance(camPos, s.transform.position);
                var rolloffEval = "n/a";
                if (s.rolloffMode == AudioRolloffMode.Custom)
                {
                    var curve = s.GetCustomCurve(AudioSourceCurveType.CustomRolloff);
                    if (curve != null && curve.length > 0)
                    {
                        var lastT = curve[curve.length - 1].time;
                        var t = lastT <= 1.01f && s.maxDistance > 0f ? Mathf.Clamp01(dist / s.maxDistance) : dist;
                        rolloffEval = $"{curve.Evaluate(t):F3}(t={t:F4},last={lastT:F2})";
                    }
                }
                write($"  {label} ({s.gameObject.name}): en={s.enabled} play={s.isPlaying} poa={s.playOnAwake} clip={s.clip?.name ?? "null"} vol={s.volume:F3} pitch={s.pitch:F3} sp={s.spatialBlend:F2} minD={s.minDistance:F1} maxD={s.maxDistance:F1} mode={s.rolloffMode} dist={dist:F2}m rolloff={rolloffEval} mixer={s.outputAudioMixerGroup?.name ?? "null"} bypE={s.bypassEffects} bypL={s.bypassListenerEffects}");
            }

            foreach (var f in new[] { "turbineAirAudio", "intakeAirAudio", "intakeAirDistantAudio", "exhaustAirMinAudio", "exhaustAirMaxAudio", "exhaustAirDistantAudio" })
                LogSrc(f, AccessTools.Field(typeof(Aircraft), f).GetValue(plane) as AudioSource);

            for (var i = 0; i < engines.Length; i++)
            {
                var eng = engines[i];
                if (eng == null) continue;
                var tVol = (float)AccessTools.Field(typeof(Turbojet), "turbineAudioVolume").GetValue(eng);
                LogSrc($"engine[{i}:{eng.name}].spool(tVol={tVol:F2})", AccessTools.Field(typeof(Turbojet), "turbineSpoolAudio").GetValue(eng) as AudioSource);
                LogSrc($"engine[{i}:{eng.name}].intake", AccessTools.Field(typeof(Turbojet), "turbineIntakeAudio").GetValue(eng) as AudioSource);
            }

            var nozzles = AccessTools.Field(typeof(Aircraft), "nozzles").GetValue(plane) as JetNozzle[];
            var abField = AccessTools.Field(typeof(JetNozzle), "afterburners");
            if (nozzles != null)
            {
                for (var i = 0; i < nozzles.Length; i++)
                {
                    var noz = nozzles[i];
                    if (noz == null) continue;
                    var stages = abField.GetValue(noz) as Array;
                    for (var j = 0; stages != null && j < stages.Length; j++)
                    {
                        var st = stages.GetValue(j);
                        var abVol = (float)AccessTools.Field(st.GetType(), "afterburnerVolume").GetValue(st);
                        var abAmt = (float)AccessTools.Field(st.GetType(), "afterburnerAmount").GetValue(st);
                        LogSrc($"nozzle[{i}:{noz.name}].ab[{j}].src(abVol={abVol:F2},amt={abAmt:F2})", AccessTools.Field(st.GetType(), "source").GetValue(st) as AudioSource);
                        LogSrc($"nozzle[{i}:{noz.name}].ab[{j}].dist", AccessTools.Field(st.GetType(), "distantSource").GetValue(st) as AudioSource);
                    }
                }
            }
        }

        private static void TraceAwake(Aircraft __instance)
        {
            if (observed != null || __instance.definition == null || __instance.definition.jsonKey != aircraftId)
                return;
            // Stock initialization moves rigidbody parts out of the aircraft root hierarchy.
            initialized = __instance;
            wheels = __instance.GetComponentsInChildren<LandingGear>(true);
            engines = __instance.GetComponentsInChildren<Turbojet>(true);
            spawnColliders = __instance.GetComponentsInChildren<Collider>(true);
            spawnBodies = __instance.GetComponentsInChildren<Rigidbody>(true);
        }

        private static void TraceSpawn(Player player, Hangar spawningHangar, Aircraft __result)
        {
            if (player == null || spawningHangar == null || __result == null || __result.definition.jsonKey != aircraftId)
                return;
            observed = __result;
            spawnedHangarName = spawningHangar.name;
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

        private static UnitPart navalTarget;
        private static float navalPierce;
        private static void TracePartDamage(UnitPart __instance, float pierceDamage, float blastDamage, float fireDamage, float impactDamage)
        {
            if (navalTarget != null && navalTarget == __instance && pierceDamage > 0f)
            {
                write($"Naval contact {__instance.name} pierce={pierceDamage:F1} blast={blastDamage:F1}");
                if (navalPierce == 0f) navalPierce = pierceDamage;
            }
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

        private void CheckNavalImpact(Aircraft owner, WeaponInfo info)
        {
            var defs = Resources.FindObjectsOfTypeAll<UnitDefinition>();
            var ships = new[] { "PatrolBoat1", "Corvette1", "Frigate1", "Destroyer1", "FleetCarrier1",
                "SmallCarrier1", "AssaultCarrier1", "LandingCraft1" };
            int passed = 0;
            foreach (var key in ships)
            {
                var def = defs.First(d => d.jsonKey == key && d.unitPrefab != null);
                var location = owner.transform.position + Vector3.right * (500 + 500 * Array.IndexOf(ships, key));
                location.y = 0;
                var ship = Spawner.i.SpawnShip(def.unitPrefab, location.ToGlobalPosition(), Quaternion.identity,
                    owner.NetworkHQ, "Arc test " + key, .5f, true);
                Physics.SyncTransforms();
                var parts = ship.GetComponentsInChildren<ShipPart>();
                var hp = parts.ToDictionary(p => p, p => p.hitPoints);
                Logger.LogInfo($"Naval {key} compartments={parts.Length} names={string.Join(",", parts.Select(p => p.name))}");
                foreach (var part in parts.OrderByDescending(p => p.GetArmorProperties().pierceTolerance))
                {
                    var collider = part.GetComponent<Collider>();
                    if (collider == null || !collider.enabled) continue;
                    if (!collider.Raycast(new Ray(collider.bounds.center + Vector3.right * 200f, Vector3.left),
                        out var hit, 400f)) continue;
                    var origin = hit.point + hit.normal * .05f;
                    if (!Physics.Raycast(origin, -hit.normal, out var first, .1f, ~PhysicsLayers.ExclusionZonesMask) ||
                        first.collider != collider) continue;
                    navalTarget = part;
                    navalPierce = 0f;
                    try { owner.RegisterHit(ship, ship.transform.InverseTransformPoint(origin), -hit.normal * info.muzzleVelocity, info); }
                    finally { navalTarget = null; }
                    var losses = parts.Where(p => p != null && hp[p] > p.hitPoints)
                        .Select(p => $"{p.name}={hp[p]-p.hitPoints:F2}");
                    Logger.LogInfo($"Naval impact {key} {part.name}: {string.Join(",", losses)}");
                    var armor = part.GetArmorProperties();
                    float expected = key == "LandingCraft1" ? (info.pierceDamage - armor.pierceArmor) / armor.pierceTolerance :
                        key == "PatrolBoat1" ? 100f : key == "Corvette1" ? 85f : key == "Frigate1" ? 50f :
                        key == "Destroyer1" ? 38f : 20f;
                    float direct = (navalPierce - armor.pierceArmor) / armor.pierceTolerance;
                    if (Mathf.Abs(direct - expected) < .2f && hp[part] - part.hitPoints >= expected - .2f) passed++;
                    break;
                }
            }
            if (passed != ships.Length) throw new InvalidOperationException($"Naval checks passed {passed}/{ships.Length}");
            Logger.LogInfo($"Naval checks passed {passed}/{ships.Length}");
        }

        private void LogArcArmor()
        {
            var critical = AccessTools.Field(typeof(UnitPart), "criticalPart");
            foreach (var def in Resources.FindObjectsOfTypeAll<UnitDefinition>())
            {
                var prefab = def.unitPrefab;
                if (prefab == null || !prefab.TryGetComponent<Unit>(out var unit) ||
                    !(unit is Aircraft || unit is Ship || unit is Building || unit is GroundVehicle)) continue;
                var parts = prefab.GetComponentsInChildren<UnitPart>(true)
                    .Where(p => p.GetComponent<Collider>() != null && p.GetArmorProperties() != null);
                var values = parts.Select(p => {
                    var a = p.GetArmorProperties();
                    return $"{p.name}:{a.pierceArmor}:{a.pierceTolerance}:{(bool)critical.GetValue(p)}";
                });
                Logger.LogInfo($"Arc armor|{unit.GetType().Name}|{def.jsonKey}|{def.unitName}|{string.Join("|", values)}");
            }
        }

        private void CheckArcSweep(Aircraft owner, WeaponInfo info)
        {
            var camera = Camera.main;
            var project = AccessTools.Method(AccessTools.TypeByName("Wyvern.WyvernArcSight"), "ProjectRadius");
            foreach (float depth in new[] { 500f, 1000f, 2000f })
            {
                var aim = camera.transform.position + camera.transform.forward * depth;
                float pixels = (float)project.Invoke(null, new object[] { camera, aim });
                float expectedPixels = 4f * camera.pixelHeight * camera.projectionMatrix.m11 / depth;
                Logger.LogInfo($"Arc envelope depth={depth} radius={pixels:F2}px expected={expectedPixels:F2}px");
                if (!(Mathf.Abs(pixels - expectedPixels) < .1f))
                    throw new InvalidOperationException("Incorrect range ring scale.");
            }
            var type = AccessTools.TypeByName("Wyvern.WyvernArcWave+Shot");
            var sweep = AccessTools.Method(type, "Sweep");
            var target = new GameObject("EML isolated sweep target");
            try
            {
                target.layer = owner.cockpit.gameObject.layer;
                target.AddComponent<SphereCollider>().radius = .5f;
                var witness = target.AddComponent<ArcSweepWitness>();
                witness.unit = FindObjectsOfType<Unit>().First(u => u != null && u != owner);
                var origin = owner.transform.position + Vector3.up * 500f;
                var gaps = new[] { -.5f, .5f, 2f, 2.1f, 4f, 4.1f, 6f, 7f, 8f, 8.1f };
                var fractions = new[] { 0f, .6f, .6f, .3f, .3f, .1f, .1f, .05f, 0f, 0f };
                for (int sample = 0; sample < gaps.Length; sample++)
                {
                    var gap = gaps[sample];
                    witness.damage = 0f;
                    target.transform.position = origin + Vector3.forward * 20f + Vector3.right * (.5f + gap);
                    Physics.SyncTransforms();
                    var shot = Activator.CreateInstance(type);
                    AccessTools.Field(type, "start").SetValue(shot, origin);
                    for (int i = 0; i < 2; i++)
                        sweep.Invoke(shot, new object[] { owner, info, origin + Vector3.forward * 40f, Vector3.forward, 40f });
                    float expected = info.pierceDamage * fractions[sample];
                    Logger.LogInfo($"Arc sweep gap={gap:F1} damage={witness.damage:F2} expected={expected:F2}");
                    if (Mathf.Abs(witness.damage - expected) > .2f)
                        throw new InvalidOperationException("Arc sweep damage outside tolerance.");
                }
            }
            finally { Destroy(target); }
        }

        private static void CheckDeadline(float deadline, string failure)
        {
            if (Time.realtimeSinceStartup >= deadline)
                throw new TimeoutException(failure);
        }
    }

}
