using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using NuclearOption.Jobs;
using NuclearOption.SavedMission;
using Rewired;
using TMPro;
using UnityEngine;

namespace Wyvern
{
    [BepInDependency("com.nikkorap.blueprinter", "2.2.2")]
    [BepInPlugin(PluginId, "X-02S Wyvern flight visuals", "0.9.49")]
    public sealed class WyvernFlightPlugin : BaseUnityPlugin
    {
        private const string PluginId = "local.x02s.wyvern.flight";
        private Harmony harmony;
        private static GameObject cachedStatusDisplayTemplate;
        internal static ManualLogSource FlightLog;
        internal static ConfigEntry<bool> MusicEnabled;
        internal static ConfigEntry<float> MusicVolume;
        internal static ConfigEntry<string> MusicStartOn;
        internal static ConfigEntry<bool> MusicLoop;

        private void Awake()
        {
            FlightLog = Logger;
            harmony = new Harmony(PluginId);
#if WYVERN_PORTABLE
            if (!WyvernProtectedBundle.Install(harmony)) return;
#endif
            WyvernAudio035.Install(harmony);
            WyvernStores.Install(harmony);
            harmony.Patch(AccessTools.Method(typeof(NuclearOption.PhysicalHUD.PhysicalHUDRoot),"LateUpdate"),
                postfix: new HarmonyMethod(typeof(WyvernFlightPlugin),nameof(FinishHudStartup)));
            WyvernLiveryLoader.Initialize();
            MusicEnabled = Config.Bind("Music", "Enabled", true,
                "Play tracks from BepInEx/config/X02S_Strike_Wyvern/WyvernMusic while flying the X-02S Strike Wyvern.");
            MusicVolume = Config.Bind("Music", "Volume", 1.0f,
                new ConfigDescription("Custom track volume within the game music mixer.", new AcceptableValueRange<float>(0f, 1f)));
            MusicStartOn = Config.Bind("Music", "StartOn", "Spawn",
                new ConfigDescription("When custom tracks become eligible.", new AcceptableValueList<string>("Spawn", "Takeoff")));
            MusicLoop = Config.Bind("Music", "Loop", true,
                "Loop the custom soundtrack or repeat the WyvernMusic playlist.");
            WyvernMusicController.Initialize(gameObject, harmony);
            WyvernEmlHud.Initialize(gameObject);
            WyvernArcWave.Install(harmony);

            harmony.Patch(AccessTools.DeclaredMethod(typeof(AeroPart), "Awake"),
                prefix: new HarmonyMethod(typeof(WyvernMotion), nameof(WyvernMotion.ReinforceAeroPartAwake)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(AeroPart), "CreateJoints"),
                postfix: new HarmonyMethod(typeof(WyvernMotion), nameof(WyvernMotion.ConfigureRigidBodySolver)));
            var setComplexPhysics = AccessTools.DeclaredMethod(typeof(Aircraft), "SetComplexPhysics");
            if (setComplexPhysics != null)
            {
                harmony.Patch(setComplexPhysics,
                    postfix: new HarmonyMethod(typeof(WyvernMotion), nameof(WyvernMotion.OnSetComplexPhysics)));
            }
            harmony.Patch(AccessTools.DeclaredMethod(typeof(AeroPart), "OnCollisionStay", new[] { typeof(Collision) }),
                prefix: new HarmonyMethod(typeof(WyvernMotion), nameof(WyvernMotion.AllowContactEffects)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(ControlSurface), "UpdateJobFields"),
                postfix: new HarmonyMethod(typeof(WyvernMotion), nameof(WyvernMotion.ApplyWingAuthority)));
            var nozzleThrust = AccessTools.DeclaredMethod(typeof(JetNozzle), "Thrust",
                new[] { typeof(float), typeof(float), typeof(float), typeof(float), typeof(bool) });
            if (nozzleThrust != null)
            {
                harmony.Patch(nozzleThrust,
                    prefix: new HarmonyMethod(typeof(WyvernMotion), nameof(WyvernMotion.ApplyThrustVectoring)));
            }
            var filterInputs = AccessTools.DeclaredMethod(typeof(Aircraft), nameof(Aircraft.FilterInputs));
            if (filterInputs != null)
            {
                var rawPrefix = new HarmonyMethod(typeof(WyvernMotion), nameof(WyvernMotion.CaptureRawInputs))
                {
                    priority = Priority.Last,
                };
                var psmPostfix = new HarmonyMethod(typeof(WyvernMotion), nameof(WyvernMotion.ApplyPostStallControls));
                harmony.Patch(filterInputs, prefix: rawPrefix, postfix: psmPostfix);
            }
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Aircraft), "Awake"),
                postfix: new HarmonyMethod(typeof(WyvernFlightPlugin), nameof(OnAircraftAwake)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(AircraftSelectionButton), "Initialize"),
                postfix: new HarmonyMethod(typeof(WyvernFlightPlugin), nameof(OnAircraftSelectionInitialized)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(LoadoutSelector), "GetLiveryOptions"),
                prefix: new HarmonyMethod(typeof(WyvernFlightPlugin), nameof(PrepareLiveryOptions)),
                postfix: new HarmonyMethod(typeof(WyvernFlightPlugin), nameof(FilterLiveryOptions)));
            var loadDefaults = AccessTools.DeclaredMethod(typeof(LoadoutSelector), "LoadDefaults");
            if (loadDefaults != null)
            {
                harmony.Patch(loadDefaults,
                    prefix: new HarmonyMethod(typeof(WyvernFlightPlugin), nameof(MigrateSavedLoadout)));
            }
            harmony.Patch(AccessTools.DeclaredMethod(typeof(WeaponStation), "Fire"),
                prefix: new HarmonyMethod(typeof(WyvernFlightPlugin), nameof(WaitForWeaponDeployment)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(WeaponStation), "LaunchMount"),
                prefix: new HarmonyMethod(typeof(WyvernFlightPlugin), nameof(WaitForMountDeployment)));
            var boresightUpdate = AccessTools.DeclaredMethod(typeof(HUDBoresightState), "UpdateWeaponDisplay",
                new[] { typeof(Aircraft), typeof(List<Unit>) });
            if (boresightUpdate != null)
            {
                harmony.Patch(boresightUpdate,
                    postfix: new HarmonyMethod(typeof(WyvernFlightPlugin), nameof(OnBoresightUpdated)));
            }
            var physicalBoresightUpdate = AccessTools.DeclaredMethod(
                typeof(NuclearOption.PhysicalHUD.PhysicalHUDBoresightState), "UpdateWeaponDisplay",
                new[] { typeof(Aircraft), typeof(List<Unit>) });
            if (physicalBoresightUpdate != null)
            {
                harmony.Patch(physicalBoresightUpdate,
                    prefix: new HarmonyMethod(typeof(WyvernFlightPlugin), nameof(OnPhysicalBoresightPrefix)),
                    postfix: new HarmonyMethod(typeof(WyvernFlightPlugin), nameof(OnPhysicalBoresightUpdated)));
            }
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
            var statusInit = AccessTools.DeclaredMethod(typeof(StatusDisplay), "Initialize", new[] { typeof(Aircraft) });
            if (statusInit != null)
            {
                harmony.Patch(statusInit,
                    prefix: new HarmonyMethod(typeof(WyvernFlightPlugin), nameof(OnStatusDisplayInitializePrefix)),
                    postfix: new HarmonyMethod(typeof(WyvernFlightPlugin), nameof(OnStatusDisplayInitialize)));
            }
            var partRepair = AccessTools.DeclaredMethod(typeof(UnitPart), "Repair", Type.EmptyTypes);
            if (partRepair != null)
            {
                harmony.Patch(partRepair,
                    postfix: new HarmonyMethod(typeof(WyvernFlightPlugin), nameof(OnUnitPartRepaired)));
            }
        }

        private static readonly AccessTools.FieldRef<Canopy, AeroPart> CanopyAttachedPart =
            AccessTools.FieldRefAccess<Canopy, AeroPart>("attachedPart");

        private static void PrepareLiveryOptions(AircraftDefinition __1)
        {
            if (__1 == null || __1.jsonKey != Bindings.AircraftId || __1.aircraftParameters == null)
                return;
            var source = __1.aircraftParameters;
            if (source.liveries == null || source.liveries.Count == 0 || source.liveries[0] == null)
            {
                FlightLog.LogWarning("Cannot build Wyvern livery menu: the stock livery reference is missing.");
                return;
            }
            // The asset references remain valid game resources; the list and entries are Wyvern-owned.
            if (source.name != Bindings.AircraftId + "_parameters" &&
                source.name != Bindings.AircraftId + "_menu_parameters")
            {
                source = Instantiate(source);
                source.name = Bindings.AircraftId + "_menu_parameters";
                source.aircraftName = "X-02S Strike Wyvern";
                __1.aircraftParameters = source;
            }
            var reference = source.liveries[0].assetReference;
            var names = new[] { "Sol 1 / Mihaly", "Osea Low-Vis Tactical", "Erusea Naval / Night Ops", "Arid Strike" };
            var maxSlot = 3;
            foreach (var slot in WyvernLiveryLoader.Slots)
                if (slot >= 0 && slot <= 63) maxSlot = Math.Max(maxSlot, slot);
            var entries = new List<AircraftParameters.Livery>();
            for (var i = 0; i <= maxSlot; i++)
            {
                var name = i < names.Length ? names[i] : "Custom slot " + i;
                if (WyvernLiveryLoader.TryGetPack(i, out var pack)) name = pack.Name;
                entries.Add(new AircraftParameters.Livery { name = name, faction = null, assetReference = reference });
            }
            source.liveries = entries;
        }

        private static void FilterLiveryOptions(List<(LiveryKey, string)> __0, AircraftDefinition __1)
        {
            if (__1 == null || __1.jsonKey != Bindings.AircraftId) return;
            __0.RemoveAll(item => item.Item1.Type == LiveryKey.KeyType.Builtin &&
                item.Item1.Index >= 4 && !WyvernLiveryLoader.TryGetPack(item.Item1.Index, out _));
        }

        private static readonly AccessTools.FieldRef<AircraftSelectionButton, UnityEngine.UI.Image> SelectionImage =
            AccessTools.FieldRefAccess<AircraftSelectionButton, UnityEngine.UI.Image>("image");

        private static void OnAircraftSelectionInitialized(AircraftSelectionButton __instance)
        {
            var definition = __instance.definition;
            if (definition == null || definition.jsonKey != Bindings.AircraftId || definition.unitPrefab == null)
                return;
            var icon = definition.unitPrefab.transform.Find("WyvernPurchaseIcon")?.GetComponent<SpriteRenderer>();
            if (icon != null && icon.sprite != null && SelectionImage(__instance) != null)
                SelectionImage(__instance).sprite = icon.sprite;
        }

        private static readonly AccessTools.FieldRef<HUDBoresightState, UnityEngine.UI.Image> BoresightImage =
            AccessTools.FieldRefAccess<HUDBoresightState, UnityEngine.UI.Image>("boresight");
        private static readonly AccessTools.FieldRef<HUDBoresightState, UnityEngine.UI.Image> BoresightProjected =
            AccessTools.FieldRefAccess<HUDBoresightState, UnityEngine.UI.Image>("projectedPosition");
        private static readonly AccessTools.FieldRef<HUDBoresightState, TextMeshProUGUI> BoresightHint =
            AccessTools.FieldRefAccess<HUDBoresightState, TextMeshProUGUI>("hint");
        private static readonly AccessTools.FieldRef<HUDBoresightState, WeaponStation> BoresightStation =
            AccessTools.FieldRefAccess<HUDBoresightState, WeaponStation>("weaponStation");
        private static readonly AccessTools.FieldRef<HUDBoresightState, Vector3> BoresightGunDir =
            AccessTools.FieldRefAccess<HUDBoresightState, Vector3>("gunDirectionRelative");
        private static readonly AccessTools.FieldRef<Gun, Transform[]> GunMuzzles =
            AccessTools.FieldRefAccess<Gun, Transform[]>("muzzles");
        private static readonly Action<HUDBoresightState> UpdateBoresightDisplayState = CreateBoresightDisplayUpdater();
        private static HUDBoresightState overriddenBoresightState;
        private static readonly AccessTools.FieldRef<NuclearOption.PhysicalHUD.PhysicalHUDBoresightState, TextMeshPro> PhysicalBoresightHint =
            AccessTools.FieldRefAccess<NuclearOption.PhysicalHUD.PhysicalHUDBoresightState, TextMeshPro>("fireHintText");
        private static readonly AccessTools.FieldRef<NuclearOption.PhysicalHUD.PhysicalHUDBoresightState, WeaponStation> PhysicalBoresightStation =
            AccessTools.FieldRefAccess<NuclearOption.PhysicalHUD.PhysicalHUDBoresightState, WeaponStation>("weaponStation");
        private static readonly AccessTools.FieldRef<NuclearOption.PhysicalHUD.PhysicalHUDBoresightState, Vector3> PhysicalBoresightGunDir =
            AccessTools.FieldRefAccess<NuclearOption.PhysicalHUD.PhysicalHUDBoresightState, Vector3>("gunDirectionRelative");
        private static readonly Action<NuclearOption.PhysicalHUD.PhysicalHUDBoresightState> UpdatePhysicalBoresightDisplayState =
            CreatePhysicalBoresightDisplayUpdater();
        private static NuclearOption.PhysicalHUD.PhysicalHUDBoresightState overriddenPhysicalBoresightState;

        private static Action<HUDBoresightState> CreateBoresightDisplayUpdater()
        {
            var method = AccessTools.DeclaredMethod(typeof(HUDBoresightState), "UpdateDisplayState");
            return method == null ? null : AccessTools.MethodDelegate<Action<HUDBoresightState>>(method);
        }

        private static Action<NuclearOption.PhysicalHUD.PhysicalHUDBoresightState> CreatePhysicalBoresightDisplayUpdater()
        {
            var method = AccessTools.DeclaredMethod(typeof(NuclearOption.PhysicalHUD.PhysicalHUDBoresightState), "UpdateDisplayState");
            return method == null ? null : AccessTools.MethodDelegate<Action<NuclearOption.PhysicalHUD.PhysicalHUDBoresightState>>(method);
        }

        internal static Vector3 GetRailgunBoresightDirection(Aircraft aircraft, WeaponStation station, WyvernMotion motion)
            => GetRailgunBoresightDirection(aircraft, station, motion, out _);

        internal static Vector3 GetRailgunBoresightDirection(Aircraft aircraft, WeaponStation station, WyvernMotion motion, out Vector3 origin)
        {
            origin = aircraft.transform.position;
            if (motion != null && motion.IsRailgunDeployed &&
                station.Weapons != null && station.Weapons.Count > 0 && station.Weapons[0] is Gun railGun)
            {
                var muzzles = GunMuzzles(railGun);
                if (muzzles != null && muzzles.Length > 0 && muzzles[0] != null)
                {
                    origin = muzzles[0].position;
                    return aircraft.transform.InverseTransformDirection(muzzles[0].forward).normalized;
                }
            }
            return Vector3.forward;
        }

        private static void OnPhysicalBoresightPrefix(NuclearOption.PhysicalHUD.PhysicalHUDBoresightState __instance, Aircraft __0, List<Unit> __1)
        {
            if (__instance == null || __0 == null || __0.definition?.jsonKey != Bindings.AircraftId)
                return;
            var station = PhysicalBoresightStation(__instance);
            if (station == null || station.WeaponInfo == null || station.WeaponInfo.shortName != Bindings.RailgunShortName)
                return;
            PhysicalBoresightGunDir(__instance) = GetRailgunBoresightDirection(__0, station, __0.GetComponent<WyvernMotion>());
        }

        private static void OnPhysicalBoresightUpdated(NuclearOption.PhysicalHUD.PhysicalHUDBoresightState __instance, Aircraft __0, List<Unit> __1)
        {
            if (__instance == null || __0 == null || __0.definition?.jsonKey != Bindings.AircraftId)
                return;
            var station = PhysicalBoresightStation(__instance);
            if (station == null || station.WeaponInfo == null || station.WeaponInfo.shortName != Bindings.RailgunShortName)
                return;

            var hint = PhysicalBoresightHint(__instance);
            if (__0.gearDeployed)
            {
                if (overriddenPhysicalBoresightState == __instance)
                {
                    overriddenPhysicalBoresightState = null;
                    if (hint != null)
                        hint.text = string.Empty;
                }
                return;
            }
            if (station.Ammo <= 0)
            {
                if (overriddenPhysicalBoresightState == __instance)
                {
                    overriddenPhysicalBoresightState = null;
                    UpdatePhysicalBoresightDisplayState?.Invoke(__instance);
                }
                return;
            }

            var motion = __0.GetComponent<WyvernMotion>();
            var deployed = motion == null || motion.IsRailgunDeployed;
            var cooldown = Mathf.Max(0f, station.WeaponInfo.fireInterval - (Time.timeSinceLevelLoad - station.LastFiredTime));
            var recharging = !station.Ready() && cooldown > 0.05f;
            if (!deployed || recharging)
            {
                if (hint != null)
                    hint.text = !deployed ? "DEPLOYING" : "CHARGE " + cooldown.ToString("F1") + "s";
                overriddenPhysicalBoresightState = __instance;
                return;
            }

            if (overriddenPhysicalBoresightState == __instance)
            {
                overriddenPhysicalBoresightState = null;
                UpdatePhysicalBoresightDisplayState?.Invoke(__instance);
            }
        }

        private static bool WaitForWeaponDeployment(WeaponStation __instance, Unit __0, Unit __1) =>
            !(__0 is Aircraft owner) || owner.definition?.jsonKey != Bindings.AircraftId ||
            (owner.GetComponent<WyvernMotion>()?.AllowWeaponFire(__instance, __1, null, false) ?? true);

        private static bool WaitForMountDeployment(WeaponStation __instance, Unit __0, Unit __1, GlobalPosition __2) =>
            !(__0 is Aircraft owner) || owner.definition?.jsonKey != Bindings.AircraftId ||
            (owner.GetComponent<WyvernMotion>()?.AllowWeaponFire(__instance, __1, __2, true) ?? true);

        private static void OnBoresightUpdated(HUDBoresightState __instance, Aircraft __0, List<Unit> __1)
        {
            if (__instance == null || __0 == null || __0.definition?.jsonKey != Bindings.AircraftId)
                return;
            var station = BoresightStation(__instance);
            if (station == null || station.WeaponInfo == null || station.WeaponInfo.shortName != Bindings.RailgunShortName)
                return;

            var dir = Vector3.forward;
            var motion = __0.GetComponent<WyvernMotion>();
            if (motion != null && motion.IsRailgunDeployed &&
                station.Weapons != null && station.Weapons.Count > 0 && station.Weapons[0] is Gun railGun)
            {
                var muzzles = GunMuzzles(railGun);
                if (muzzles != null && muzzles.Length > 0 && muzzles[0] != null)
                    dir = __0.transform.InverseTransformDirection(muzzles[0].forward).normalized;
            }
            BoresightGunDir(__instance) = dir;

            var hint = BoresightHint(__instance);
            var reticle = BoresightImage(__instance);
            var pipper = BoresightProjected(__instance);
            if (__0.gearDeployed)
            {
                if (overriddenBoresightState == __instance)
                {
                    overriddenBoresightState = null;
                    if (hint != null)
                        hint.text = string.Empty;
                }
                return;
            }
            if (station.Ammo <= 0)
            {
                if (overriddenBoresightState == __instance)
                {
                    overriddenBoresightState = null;
                    UpdateBoresightDisplayState?.Invoke(__instance);
                }
                return;
            }

            var deployed = motion == null || motion.IsRailgunDeployed;
            var cooldown = Mathf.Max(0f, station.WeaponInfo.fireInterval - (Time.timeSinceLevelLoad - station.LastFiredTime));
            var recharging = !station.Ready() && cooldown > 0.05f;
            if (!deployed || recharging)
            {
                if (hint != null)
                    hint.text = !deployed ? "DEPLOYING" : "CHARGE " + cooldown.ToString("F1") + "s";
                overriddenBoresightState = __instance;
                if (reticle != null)
                    reticle.color = new Color(1f, 0.72f, 0.2f, 0.78f);
                return;
            }

            if (overriddenBoresightState == __instance)
            {
                overriddenBoresightState = null;
                UpdateBoresightDisplayState?.Invoke(__instance);
            }
            if (reticle != null && (pipper == null || !pipper.enabled))
                reticle.color = new Color(0.35f, 0.95f, 1f, 0.95f);
        }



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

        private static void OnStatusDisplayInitializePrefix(StatusDisplay __instance, Aircraft __0, out Transform __state)
        {
            __state = null;
            if (__instance == null || __0 == null || __0.definition?.jsonKey != Bindings.AircraftId)
                return;
            var center = __instance.transform.Find("Multirole1");
            if (center != null)
            {
                center.name = __0.gameObject.name;
                __state = center;
            }
        }

        private static void OnStatusDisplayInitialize(StatusDisplay __instance, Aircraft __0, Transform __state)
        {
            if (__state != null)
                __state.name = "Multirole1";
            if (__instance == null || __0 == null || __0.definition?.jsonKey != Bindings.AircraftId)
                return;
            if (__instance.GetComponent<WyvernStatusDisplayController>() != null)
                return;
            var controller = __instance.gameObject.AddComponent<WyvernStatusDisplayController>();
            controller.Bind(__instance, __0);
        }

        private static void OnUnitPartRepaired(UnitPart __instance)
        {
            if (__instance?.parentUnit is Aircraft owner && owner.definition?.jsonKey == Bindings.AircraftId)
                owner.GetComponent<WyvernMotion>()?.OnPartRepaired(__instance);
        }

        // A landed spawn can leave the template visible when startup never runs.
        // Leave actual boot animations and other aircraft under native control.
        private static NuclearOption.PhysicalHUD.PhysicalLoadingScreen pendingBoot;
        private static float bootDeadline;
        private static void FinishHudStartup(NuclearOption.PhysicalHUD.PhysicalHUDRoot __instance)
        {
            var owner = __instance.CurrentAircraft;
            if (owner == null || owner.definition?.jsonKey != Bindings.AircraftId) return;
            var screen = __instance.LoadingScreen;
            if (screen == null || !screen.gameObject.activeInHierarchy || screen.IsPlaying)
            {
                pendingBoot = null;
                return;
            }
            if (screen != pendingBoot)
            {
                pendingBoot = screen;
                bootDeadline = Time.unscaledTime + 1f;
            }
            if (Time.unscaledTime < bootDeadline) return;
            var label = AccessTools.Field(screen.GetType(),"appNameText").GetValue(screen) as TMPro.TMP_Text;
            if (label != null && label.text != null && label.text.Contains("VeryLongAndVeryCoolAppName"))
                screen.gameObject.SetActive(false);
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
                var templateNode = Array.Find(__instance.GetComponentsInChildren<Transform>(true),
                    node => node.name == Bindings.StatusDisplayTemplate);
                if (templateNode != null)
                {
                    if (cachedStatusDisplayTemplate == null)
                    {
                        var holder = new GameObject("WyvernStatusDisplayHolder");
                        holder.SetActive(false);
                        DontDestroyOnLoad(holder);
                        cachedStatusDisplayTemplate = Instantiate(templateNode.gameObject, holder.transform);
                        cachedStatusDisplayTemplate.name = Bindings.StatusDisplayTemplate;
                        cachedStatusDisplayTemplate.SetActive(true);
                    }
                    templateNode.gameObject.SetActive(false);
                    Destroy(templateNode.gameObject);
                }

                if (__instance.definition.aircraftParameters != null &&
                    __instance.definition.aircraftParameters.name != Bindings.AircraftId + "_parameters")
                {
                    var tuned = Instantiate(__instance.definition.aircraftParameters);
                    tuned.name = Bindings.AircraftId + "_parameters";
                    tuned.aircraftName = "X-02S Strike Wyvern";
                    tuned.maxSpeed = 850f;
                    if (cachedStatusDisplayTemplate != null)
                        tuned.StatusDisplay = cachedStatusDisplayTemplate;
                    RemapLoadouts(tuned, __instance.weaponManager);
                    __instance.definition.aircraftParameters = tuned;
                }
                else if (__instance.definition.aircraftParameters != null &&
                    cachedStatusDisplayTemplate != null &&
                    __instance.definition.aircraftParameters.StatusDisplay != cachedStatusDisplayTemplate)
                {
                    __instance.definition.aircraftParameters.StatusDisplay = cachedStatusDisplayTemplate;
                }

                var motion = __instance.gameObject.AddComponent<WyvernMotion>();
                motion.Bind(__instance);
            }
            catch (Exception error)
            {
                FlightLog.LogError("Could not bind X-02S motion: " + error);
            }
        }

        private static readonly System.Reflection.FieldInfo LoadoutSelectorAircraftField =
            AccessTools.Field(typeof(LoadoutSelector), "aircraft");

        private static void MigrateSavedLoadout(LoadoutSelector __instance)
        {
            if (__instance == null || LoadoutSelectorAircraftField == null)
                return;
            var owner = LoadoutSelectorAircraftField.GetValue(__instance) as Aircraft;
            if (owner == null || owner.definition == null || owner.definition.jsonKey != Bindings.AircraftId ||
                owner.weaponManager?.hardpointSets == null)
                return;
            if (GameManager.aircraftCustomization == null ||
                !GameManager.aircraftCustomization.TryGetValue(owner.definition, out var saved) ||
                saved?.loadout?.mounts == null)
                return;
            var setCount = owner.weaponManager.hardpointSets.Length;
            if (saved.loadout.mounts.Count == setCount)
                return;
            var expanded = MigrateSavedWyvernMounts(saved.loadout.mounts, setCount);
            if (expanded.Count == setCount)
            {
                saved.loadout = new Loadout(expanded);
                FlightLog.LogInfo($"Migrated saved X-02S loadout to {setCount} hardpoint sets.");
            }
        }

        private static List<Loadout.Mount> RemapStockIfritMounts(IList<Loadout.Mount> source, int targetSetCount)
        {
            var mounts = new List<Loadout.Mount>(source);
            if (mounts.Count == 7 && targetSetCount == 7)
            {
                mounts = new List<Loadout.Mount>
                {
                    mounts[0], mounts[1],
                    mounts[3], mounts[3],
                    mounts[4], mounts[5],
                    mounts[6],
                };
            }
            else if (mounts.Count == 7 && targetSetCount == 6)
            {
                mounts.RemoveAt(2);
            }
            return mounts;
        }

        private static Loadout.Mount NonEmpty(Loadout.Mount first, Loadout.Mount second) =>
            first.WeaponMount != null ? first : second;

        private static List<Loadout.Mount> MigrateSavedWyvernMounts(IList<Loadout.Mount> source, int targetSetCount)
        {
            var mounts = new List<Loadout.Mount>(source);
            if (mounts.Count == 6 && targetSetCount == 7)
            {
                mounts = new List<Loadout.Mount>
                {
                    mounts[0], mounts[1],
                    mounts[2], mounts[2],
                    mounts[3], mounts[4],
                    mounts[5],
                };
            }
            else if (mounts.Count == 9 && targetSetCount == 7)
            {
                mounts = new List<Loadout.Mount>
                {
                    mounts[0], mounts[1],
                    mounts[2], mounts[3],
                    NonEmpty(mounts[4], mounts[5]),
                    NonEmpty(mounts[6], mounts[7]),
                    mounts[8],
                };
            }
            return mounts;
        }

        private static void RemapLoadouts(AircraftParameters tuned, WeaponManager weaponManager)
        {
            if (weaponManager?.hardpointSets == null)
                return;

            var sets = weaponManager.hardpointSets;
            var mainBayIndex = -1;
            var adaptedByStockKey = new Dictionary<string, WeaponMount>(StringComparer.Ordinal);
            var allowedMainBay = new HashSet<WeaponMount>();
            for (var i = 0; i < sets.Length; i++)
            {
                var set = sets[i];
                if (set == null || set.name != "Main Weapon Bay")
                    continue;
                mainBayIndex = i;
                if (set.weaponOptions != null)
                {
                    foreach (var opt in set.weaponOptions)
                    {
                        if (opt == null)
                            continue;
                        allowedMainBay.Add(opt);
                        if (!string.IsNullOrEmpty(opt.jsonKey) &&
                            opt.jsonKey.StartsWith(Bindings.MainBayMountPrefix, StringComparison.Ordinal))
                        {
                            var stockKey = opt.jsonKey.Substring(Bindings.MainBayMountPrefix.Length);
                            if (!adaptedByStockKey.ContainsKey(stockKey))
                                adaptedByStockKey.Add(stockKey, opt);
                        }
                    }
                }
                break;
            }
            if (mainBayIndex < 0 && adaptedByStockKey.Count == 0)
                return;

            Loadout Adapt(Loadout source)
            {
                if (source == null) return null;
                var mounts = RemapStockIfritMounts(source.mounts, sets.Length);
                if (mainBayIndex >= 0 && mainBayIndex < mounts.Count)
                {
                    var current = mounts[mainBayIndex].WeaponMount;
                    if (current != null && !allowedMainBay.Contains(current))
                    {
                        var key = string.IsNullOrEmpty(current.jsonKey)
                            ? current.name.Replace("_PLACEHOLDER", "") : current.jsonKey;
                        mounts[mainBayIndex] = adaptedByStockKey.TryGetValue(key, out var replacement)
                            ? new Loadout.Mount(replacement) : Loadout.Mount.Empty;
                    }
                }
                return new Loadout(mounts);
            }
            tuned.DefaultPlayerLoadout = Adapt(tuned.DefaultPlayerLoadout);
            if (tuned.StandardLoadouts != null)
                tuned.StandardLoadouts = tuned.StandardLoadouts.Select(s => s == null ? null :
                    new StandardLoadout { Name = s.Name, disabled = s.disabled, FuelRatio = s.FuelRatio,
                        loadout = Adapt(s.loadout) }).ToArray();
        }
    }

    internal struct WyvernWingState
    {
        internal float LeftPos;
        internal float RightPos;
        internal float LeftDisplay;
        internal float RightDisplay;
        internal float LeftCommanded;
        internal float RightCommanded;
        internal bool LeftJammed;
        internal bool RightJammed;
        internal bool LeftDetached;
        internal bool RightDetached;

        internal float MeanIntactPos
        {
            get
            {
                var sum = 0f;
                var count = 0;
                if (!LeftDetached) { sum += LeftPos; count++; }
                if (!RightDetached) { sum += RightPos; count++; }
                return count > 0 ? sum / count : 0f;
            }
        }
    }

    internal sealed class WyvernMotion : MonoBehaviour
    {
        private const float FallbackGearTravelTime = 3.0f;
        private const float GearDoorClipEnd = 0.12f;
        private const float GearDoorTimeShare = 0.28f;
        private const float StationarySpeed = 0.5f;
        private const float WingFoldSpeed = 220f;
        private const float WingUnfoldSpeed = 185f;
        private const float FoldedRcsReduction = 0.25f;
        private const float OpenWingAreaBonus = 0.10f;
        private const float OpenWingDragBonus = 0.10f;
        private const float FoldedWingAreaReduction = 0.05f;
        private const float FoldedWingDragReduction = 0.15f;
        private const float StealthTailVerticalAreaReduction = 0.65f;
        private const float StealthAeroYawScale = 0.12f;
        private const float StealthSplitYawScale = 0.0f;
        private const float TvcPitchMaxDeg = 10.5f;
        private const float TvcRollMaxDeg = 7.5f;
        private const float TvcMaxVerticalDeg = 13.0f;
        private const float TvcYawMaxDeg = 6.5f;
        private const float TvcSlewDeg = 85f;
        private const float TvcPsmPitchMaxDeg = 25.0f;
        private const float TvcPsmRollMaxDeg = 15.0f;
        private const float TvcPsmMaxVerticalDeg = 27.0f;
        private const float TvcPsmYawMaxDeg = 15.0f;
        private const float TvcPsmSlewDeg = 200f;
        private const float NozzleVisualMaxVerticalDeg = 22.0f;
        private const float NozzleVisualMaxYawDeg = 14.0f;
        private const float PostStallMaxPitchRateRad = 2.35f;
        private const float PostStallMaxYawRateRad = 1.60f;
        private const float PostStallMaxRollRateRad = 4.20f;
        private const float PostStallPitchDamping = 1.45f;
        private const float PostStallYawDamping = 0.45f;
        private const float PostStallRollDamping = 0.25f;
        private const float StealthYawTvcRateDamping = 2.5f;
        private static readonly AccessTools.FieldRef<Aircraft, float> GearTransitionDuration =
            AccessTools.FieldRefAccess<Aircraft, float>("gearTransitionDuration");
        private static readonly AccessTools.FieldRef<LandingGear, float> GearCompression =
            AccessTools.FieldRefAccess<LandingGear, float>("compressionDistance");
        private static readonly AccessTools.FieldRef<LandingGear, float> GearSteering =
            AccessTools.FieldRefAccess<LandingGear, float>("steeringAngle");
        private static readonly AccessTools.FieldRef<Turbojet, float> EngineThrustRatio =
            AccessTools.FieldRefAccess<Turbojet, float>("thrustRatio");
        private static readonly AccessTools.FieldRef<JetNozzle, Aircraft> NozzleAircraft =
            AccessTools.FieldRefAccess<JetNozzle, Aircraft>("aircraft");
        private static readonly AccessTools.FieldRef<JetNozzle, Turbojet> NozzleTurbojet =
            AccessTools.FieldRefAccess<JetNozzle, Turbojet>("turbojet");
        private static readonly AccessTools.FieldRef<JetNozzle, Transform> NozzleThrustTransform =
            AccessTools.FieldRefAccess<JetNozzle, Transform>("thrustTransform");
        private static readonly AccessTools.FieldRef<Turbojet, Vector3> EngineNozzleAngles =
            AccessTools.FieldRefAccess<Turbojet, Vector3>("nozzleAngles");
        private static readonly AccessTools.FieldRef<AeroPart, float> PartDragArea =
            AccessTools.FieldRefAccess<AeroPart, float>("dragArea");
        private static readonly AccessTools.FieldRef<AeroPart, PartJoint[]> AeroPartJoints =
            AccessTools.FieldRefAccess<AeroPart, PartJoint[]>("joints");
        private static readonly System.Reflection.FieldInfo PartAttachInfo = AccessTools.Field(typeof(UnitPart), "attachInfo");
        private static readonly System.Reflection.FieldInfo AttachStrength =
            PartAttachInfo == null ? null : AccessTools.Field(PartAttachInfo.FieldType, "Strength");
        private static readonly HashSet<string> ReinforcedAirframeParts = new HashSet<string>(StringComparer.Ordinal)
        {
            "wing1_L", "wing1_R", "wing2_L", "wing2_R", "wingtip_L", "wingtip_R",
            "wing1_FL", "wing1_FR", "wing2_FL", "wing2_FR",
            "flap_L", "flap_R", "aileron_L", "aileron_R",
            "wingRoot_L", "wingRoot_R", "tail_L", "tail_R", "elevator_L", "elevator_R", "tail",
        };
        private static readonly AccessTools.FieldRef<TailHook, float> HookDeployedAmount =
            AccessTools.FieldRefAccess<TailHook, float>("deployedAmount");
        private static readonly AccessTools.FieldRef<BayDoor, float> BayDoorOpenAmount =
            AccessTools.FieldRefAccess<BayDoor, float>("openAmount");
        private static bool PartDetached(UnitPart part) => part.IsDetached();
        private static readonly AccessTools.FieldRef<WeaponStation, int> StationWeaponIndex =
            AccessTools.FieldRefAccess<WeaponStation, int>("weaponIndex");
        private static readonly AccessTools.FieldRef<Turbojet, bool> EngineOperable =
            AccessTools.FieldRefAccess<Turbojet, bool>("operable");
        private static readonly AccessTools.FieldRef<Turbojet, float> EngineCondition =
            AccessTools.FieldRefAccess<Turbojet, float>("condition");
        private static readonly AccessTools.FieldRef<Turbojet, UnitPart[]> EngineCriticalParts =
            AccessTools.FieldRefAccess<Turbojet, UnitPart[]>("criticalParts");

        private Aircraft aircraft;
        private GameObject visual;
        private AnimationClip gearTrack;
        private AnimationClip nozzleTrack;
        private AnimationClip hookTrack;
        private AnimationClip bayDoorsLeftTrack;
        private AnimationClip bayDoorsRightTrack;
        private AnimationClip sidePylonsLeftTrack;
        private AnimationClip sidePylonsRightTrack;
        private AnimationClip flareDoorsTrack;
        private AnimationClip gunHatchTrack;
        private AnimationClip railgunTrack;
        private CosmeticTrack canopy;
        private Transform leftPivot, rightPivot;
        private WingSideTrack wingLeft;
        private WingSideTrack wingRight;
        private bool localCosmetics;
        private bool canopyOpenedBySystem;
        private Surface[] surfaces;
        private Wheel[] wheels;
        private Turbojet[] engines;
        private Turbojet leftEngine;
        private Turbojet rightEngine;
        private readonly float[] physicsPitchTvcDeg = new float[2];
        private readonly float[] physicsYawTvcDeg = new float[2];
        private NozzleGimbal nozzleGimbalL;
        private NozzleGimbal nozzleGimbalR;
        private WyvernPresentation presentation;
        internal bool LeftFailed => presentation?.LeftFailed == true;
        internal bool RightFailed => presentation?.RightFailed == true;
        internal LandingGear[] LandingGears =>
            wheels == null ? Array.Empty<LandingGear>() : wheels.Select(w => w.Gear).Where(g => g != null).ToArray();
        private Material exteriorGlass;
        private WyvernDamageVisuals damageVisuals;
        private WyvernStatusDisplayController statusDisplayController;
        private BayDoor[] forwardBayDoors;
        private static readonly AccessTools.FieldRef<Weapon, Hardpoint> WeaponHardpoint =
            AccessTools.FieldRefAccess<Weapon, Hardpoint>("hardpoint");
        [Flags]
        private enum Deployment
        {
            None = 0,
            Railgun = 1,
            MainBay = 2,
            SideBayLeft = 4,
            SideBayRight = 8,
        }
        private struct PendingShot
        {
            internal WeaponStation Station;
            internal Unit Target;
            internal GlobalPosition? Aimpoint;
            internal bool IsLaunchMount;
        }
        private readonly List<PendingShot> pendingShots = new List<PendingShot>();
        private bool releasingPendingShot;
        private float railgunHoldUntil;
        private float mainBayHoldUntil;
        private float sideBayLeftHoldUntil;
        private float sideBayRightHoldUntil;
        private Transform mainBayHardpoint;
        private Transform sideBayHardpointL;
        private Transform sideBayHardpointR;
        private GameObject[] railgunWeaponObjects;
        private Renderer railgunRootRenderer;
        private GameObject railgunBayRearCover;
        private GameObject mainBayRackBar;
        private BayDoor[] sideBayDoorsLeft;
        private BayDoor[] sideBayDoorsRight;
        private Transform flareDoorHingeL;
        private Transform flareDoorHingeR;
        private Transform tailHookAnchor;
        private Transform hookDoorTransform;
        private Transform hookArmTransform;
        private Vector3 hookTipLocal = new Vector3(0f, 0f, -0.85f);
        private TailHook tailHook;
        private float nextHookSearch;
        private float lastHookAmount = -1f;
        private float previewHookAmount;
        private float lastBayLeftAmount = -1f;
        private float lastBayRightAmount = -1f;
        private float lastSidePylonLeftAmount = -1f;
        private float lastSidePylonRightAmount = -1f;
        private float lastFlareDoorAmount = -1f;
        private float gunHatchAmount;
        private float railgunAmount;
        internal bool IsRailgunDeployed => railgunAmount >= 0.999f;
        internal float RailgunDeployProgress => Mathf.Clamp01(railgunAmount);
        private WingAeroEntry[] wingLiftEntries;
        private WingAeroEntry[] wingDragEntries;
        private WingAeroEntry[] tailVerticalEntries;
        private UnitPart wingtipPartL;
        private UnitPart wingtipPartR;
        private Collider wingtipColliderL;
        private Collider wingtipColliderR;
        private Collider[] airframeColliders;
        private float baseRcs;
        private float appliedRcsDelta;
        private float nozzleOpen;
        private bool autoWingFold;
        private bool manualWingOverride;
        private float manualWingTarget = 1f;
        private float nextJamNoticeTime;
        private Rewired.Player rewiredPlayer;
        private bool prevAxisDigitalActive;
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
            BindExteriorGlass(allNodes);
            var animation = visual.GetComponent<Animation>();
            gearTrack = animation.GetClip(Bindings.GearClip);
            if (gearTrack == null)
                throw new InvalidOperationException("The serialized aircraft has no independent gear clip.");

            var canopyClip = animation.GetClip(Bindings.CanopyClip);
            var wingClipL = animation.GetClip(Bindings.WingClipLeft);
            var wingClipR = animation.GetClip(Bindings.WingClipRight);
            nozzleTrack = animation.GetClip(Bindings.NozzleClip);
            hookTrack = animation.GetClip(Bindings.HookClip);
            bayDoorsLeftTrack = animation.GetClip(Bindings.BayDoorsClipLeft);
            bayDoorsRightTrack = animation.GetClip(Bindings.BayDoorsClipRight);
            sidePylonsLeftTrack = animation.GetClip(Bindings.SidePylonsClipLeft);
            sidePylonsRightTrack = animation.GetClip(Bindings.SidePylonsClipRight);
            flareDoorsTrack = animation.GetClip(Bindings.FlareDoorsClip);
            gunHatchTrack = animation.GetClip(Bindings.GunHatchClip);
            railgunTrack = animation.GetClip(Bindings.RailgunClip);

            var unitParts = owner.GetComponentsInChildren<UnitPart>(true);
            wingtipPartL = Array.Find(unitParts, part => part.name == "wingtip_L");
            wingtipPartR = Array.Find(unitParts, part => part.name == "wingtip_R");
            wingtipColliderL = wingtipPartL != null ? wingtipPartL.GetComponent<Collider>() : null;
            wingtipColliderR = wingtipPartR != null ? wingtipPartR.GetComponent<Collider>() : null;

            if (canopyClip != null && wingClipL != null && wingClipR != null)
            {
                canopy = new CosmeticTrack(canopyClip, "canopy", "closed", "open", 0f);
                wingLeft = new WingSideTrack(wingClipL, "left wingtip", wingtipPartL, OnWingJammed);
                wingRight = new WingSideTrack(wingClipR, "right wingtip", wingtipPartR, OnWingJammed);
            }
            else
            {
                WyvernFlightPlugin.FlightLog.LogWarning("The serialized aircraft is missing a canopy or split wingtip clip.");
            }

            var model = visual.GetComponentsInChildren<Transform>(true);
            hookDoorTransform = Array.Find(model, t => t.name == "LandingHookDoor_83");
            hookArmTransform = Array.Find(model, t => t.name == "landingHook_81");
            if (hookArmTransform != null)
            {
                var foundTip = false;
                var bestZ = float.PositiveInfinity;
                foreach (var mf in hookArmTransform.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (mf.sharedMesh == null)
                        continue;
                    var verts = mf.sharedMesh.vertices;
                    for (var vi = 0; vi < verts.Length; vi++)
                    {
                        var localPt = hookArmTransform.InverseTransformPoint(mf.transform.TransformPoint(verts[vi]));
                        if (localPt.z < bestZ)
                        {
                            bestZ = localPt.z;
                            hookTipLocal = localPt;
                            foundTip = true;
                        }
                    }
                }
                if (!foundTip)
                    hookTipLocal = new Vector3(0f, 0f, -0.85f);
            }
            leftPivot = Array.Find(model, t => t.name == "PortWingtip_41");
            rightPivot = Array.Find(model, t => t.name == "StarWingtip_74");
            surfaces = Bindings.Surfaces.Select(binding => new Surface(
                string.IsNullOrEmpty(binding.FlightHinge) ? null : Find(allNodes, binding.FlightHinge),
                Find(model, binding.ModelPivot),
                binding.ComposesWithWings && wingLeft != null && wingRight != null,
                binding.AngleSign, binding.WingSide, binding.Role, binding.SpindleLocalZ)).ToArray();
            engines = owner.GetComponentsInChildren<Turbojet>(true);
            leftEngine = Array.Find(engines, e => e != null && e.name == "engine_L")
                ?? Array.Find(engines, e => e != null && e.transform.localPosition.x < 0f);
            rightEngine = Array.Find(engines, e => e != null && e.name == "engine_R")
                ?? Array.Find(engines, e => e != null && e.transform.localPosition.x > 0f);
            var portEngineGroup = Array.Find(model, t => t.name == "PortEngineGroup_139");
            var starEngineGroup = Array.Find(model, t => t.name == "StarEngineGroup_191");
            var portNozzleRing = Array.Find(model, t => t.name == "PortNozzleRing_136");
            var starNozzleRing = Array.Find(model, t => t.name == "StarNozzleRing_188");
            nozzleGimbalL = new NozzleGimbal(leftEngine, portEngineGroup, portNozzleRing, new Vector3(-0.9713f, 0.5757f, -7.547f));
            nozzleGimbalR = new NozzleGimbal(rightEngine, starEngineGroup, starNozzleRing, new Vector3(0.9719f, 0.5757f, -7.547f));
            presentation = WyvernPresentation.Bind(owner, allNodes, engines);
            damageVisuals = WyvernDamageVisuals.Bind(owner, model);

            var aeroParts = owner.GetComponentsInChildren<AeroPart>(true);
            var reinforcedAwake = 0;
            var reinforcedLate = 0;
            var collectedColliders = new List<Collider>();
            foreach (var part in aeroParts)
            {
                if (part == null)
                    continue;
                if (ReinforcedAirframeParts.Contains(part.name))
                {
                    var changed = ReinforcePartJoints(part, true);
                    reinforcedLate += changed;
                    var joints = AeroPartJoints(part);
                    if (joints != null)
                    {
                        foreach (var joint in joints)
                            if (joint != null && joint.solverIterations >= 14)
                                reinforcedAwake++;
                    }
                }
                foreach (var col in part.GetComponentsInChildren<Collider>(true))
                {
                    if (col != null && !col.isTrigger && col.GetComponentInParent<LandingGear>() == null)
                        collectedColliders.Add(col);
                }
            }
            airframeColliders = collectedColliders.Distinct().ToArray();
            RefreshInternalColliderIgnores();
            wingLiftEntries = new[]
            {
                ("wing1_L", true), ("wing2_L", true), ("wingtip_L", true),
                ("wing1_R", false), ("wing2_R", false), ("wingtip_R", false),
            }.Select(spec =>
            {
                var part = Array.Find(aeroParts, p => p.name == spec.Item1);
                return part != null ? new WingAeroEntry(part, spec.Item2, part.GetWingArea()) : null;
            }).Where(entry => entry != null).ToArray();

            wingDragEntries = new[]
            {
                ("wing1_L", true),
                ("wing1_R", false),
            }.Select(spec =>
            {
                var part = Array.Find(aeroParts, p => p.name == spec.Item1);
                return part != null ? new WingAeroEntry(part, spec.Item2, PartDragArea(part)) : null;
            }).Where(entry => entry != null).ToArray();

            tailVerticalEntries = new[]
            {
                ("tail_L", true),
                ("tail_R", false),
            }.Select(spec =>
            {
                var part = Array.Find(aeroParts, p => p.name == spec.Item1);
                return part != null ? new WingAeroEntry(part, spec.Item2, part.GetWingArea()) : null;
            }).Where(entry => entry != null).ToArray();

            var allBayDoors = owner.GetComponentsInChildren<BayDoor>(true);
            forwardBayDoors = allBayDoors.Where(door => door.name.StartsWith("weaponDoor_F", StringComparison.Ordinal)).ToArray();
            sideBayHardpointL = Array.Find(allNodes, node => node.name == "sideWeaponBay_L");
            sideBayHardpointR = Array.Find(allNodes, node => node.name == "sideWeaponBay_R");
            sideBayDoorsLeft = CollectHardpointBayDoors(owner.weaponManager, sideBayHardpointL);
            if (sideBayDoorsLeft.Length == 0)
                sideBayDoorsLeft = allBayDoors.Where(door => door.name.StartsWith("sideBayDoor_L", StringComparison.Ordinal)).ToArray();
            sideBayDoorsRight = CollectHardpointBayDoors(owner.weaponManager, sideBayHardpointR);
            if (sideBayDoorsRight.Length == 0)
                sideBayDoorsRight = allBayDoors.Where(door => door.name.StartsWith("sideBayDoor_R", StringComparison.Ordinal)).ToArray();
            baseRcs = owner.RCS;

            if (canopy != null)
                ResetCosmetics();
            if (nozzleTrack != null)
                nozzleTrack.SampleAnimation(visual, nozzleTrack.length);
            if (hookTrack != null)
                hookTrack.SampleAnimation(visual, 0f);
            if (bayDoorsLeftTrack != null)
                bayDoorsLeftTrack.SampleAnimation(visual, 0f);
            if (bayDoorsRightTrack != null)
                bayDoorsRightTrack.SampleAnimation(visual, 0f);
            if (sidePylonsLeftTrack != null)
                sidePylonsLeftTrack.SampleAnimation(visual, 0f);
            if (sidePylonsRightTrack != null)
                sidePylonsRightTrack.SampleAnimation(visual, 0f);
            if (flareDoorsTrack != null)
                flareDoorsTrack.SampleAnimation(visual, 0f);
            if (gunHatchTrack != null)
                gunHatchTrack.SampleAnimation(visual, 0f);
            if (railgunTrack != null)
                railgunTrack.SampleAnimation(visual, 0f);

            flareDoorHingeL = Array.Find(allNodes, node => node.name == "flareDoorHinge_L");
            flareDoorHingeR = Array.Find(allNodes, node => node.name == "flareDoorHinge_R");
            mainBayHardpoint = Array.Find(allNodes, node => node.name == "weaponBay_F");
            railgunWeaponObjects = Bindings.RailgunWeaponNodes
                .Select(name => Array.Find(model, node => node.name == name)?.gameObject)
                .Where(go => go != null).ToArray();
            railgunRootRenderer = Array.Find(model, node => node.name == "Railgun_9")?.GetComponent<Renderer>();
            railgunBayRearCover = Array.Find(model, node => node.name == Bindings.RailgunBayRearCover)?.gameObject;
            mainBayRackBar = Array.Find(allNodes, node => node.name == Bindings.MainBayRackBar)?.gameObject;

            var gear = owner.GetComponentsInChildren<LandingGear>(true);
            wheels = new[]
            {
                new Wheel(FindGear(gear, "F"), Find(model, "NoseGearSuspension_207"), Find(model, "NoseGearWheel_206"), 0.370f),
                new Wheel(FindGear(gear, "L"), Find(model, "PortGearSuspension_227"), Find(model, "PortGearWheel_226"), 0.516f),
                new Wheel(FindGear(gear, "R"), Find(model, "StarGearSuspension_217"), Find(model, "StarGearWheel_216"), 0.516f),
            };
            noseSteering = Find(model, "NoseGearSteering_211");
            steeringRest = noseSteering.localRotation;
            extension = owner.gearState == LandingGear.GearState.LockedRetracted ? 0f : 1f;
            lastState = owner.gearState;
            if (gearTrack != null)
                gearTrack.SampleAnimation(visual, MapGearClipFraction(extension) * gearTrack.length);
            ready = true;
            WyvernFlightPlugin.FlightLog.LogInfo($"Bound X-02S gear, {surfaces.Length} flight hinges, {reinforcedAwake} reinforced joints (late={reinforcedLate}), and {airframeColliders.Length} airframe colliders.");
        }

        internal void AttachStatusDisplayController(WyvernStatusDisplayController controller)
        {
            statusDisplayController = controller;
        }

        private void OnWingJammed(string msg)
        {
            Log(msg);
            statusDisplayController?.NotifyWingJam();
        }

        private bool DesiredWingFold => manualWingOverride ? manualWingTarget < 0.5f : autoWingFold;

        internal void OnPartRepaired(UnitPart part)
        {
            if (!ready || part == null)
                return;
            var desiredFold = DesiredWingFold;
            wingLeft?.OnRepaired(part, desiredFold);
            wingRight?.OnRepaired(part, desiredFold);
            damageVisuals?.OnPartRepaired(part);
            if (engines != null && !PartDetached(part) && part.hitPoints >= 99.5f)
            {
                for (var i = 0; i < engines.Length; i++)
                {
                    var engine = engines[i];
                    if (engine == null)
                        continue;
                    var crit = EngineCriticalParts(engine);
                    var belongs = engine.name == part.name ||
                        (crit != null && Array.IndexOf(crit, part) >= 0);
                    if (!belongs)
                        continue;
                    var allIntact = crit == null || crit.All(p => p == null || (!PartDetached(p) && p.hitPoints >= 99.5f));
                    if (allIntact)
                    {
                        EngineOperable(engine) = true;
                        EngineCondition(engine) = 1f;
                        engine.damageFactor = 1f;
                        engine.engineFire = false;
                    }
                }
            }
            statusDisplayController?.NotifyPartRepaired(part);
        }

        // The hinge travels 90 degrees during only part of the full animation.
        private static float Spread(Transform pivot, WingSideTrack track) =>
            pivot == null ? track?.Position ?? 1f :
            1f - Mathf.Clamp01(Quaternion.Angle(Quaternion.identity, pivot.localRotation) / 90f);

        internal WyvernWingState CurrentWingState => new WyvernWingState
        {
            LeftPos = wingLeft != null ? wingLeft.Position : 1f,
            RightPos = wingRight != null ? wingRight.Position : 1f,
            LeftDisplay = Spread(leftPivot, wingLeft),
            RightDisplay = Spread(rightPivot, wingRight),
            LeftCommanded = wingLeft != null ? wingLeft.Target : 1f,
            RightCommanded = wingRight != null ? wingRight.Target : 1f,
            LeftJammed = wingLeft != null && wingLeft.Jammed,
            RightJammed = wingRight != null && wingRight.Jammed,
            LeftDetached = wingLeft != null && wingLeft.Detached,
            RightDetached = wingRight != null && wingRight.Detached,
        };

        private void LateUpdate()
        {
            if (!ready)
                return;

            if (!IsPreviewAircraft() && GameManager.IsLocalAircraft(aircraft))
                WyvernMusicController.ReportLocalWyvern(aircraft);

            var state = aircraft.gearState;
            var duration = GearTransitionDuration(aircraft);
            var travelTime = duration > 0.5f ? duration : FallbackGearTravelTime;
            var target = (state == LandingGear.GearState.LockedRetracted || state == LandingGear.GearState.Retracting) ? 0f : 1f;
            extension = Mathf.MoveTowards(extension, target, Time.deltaTime / travelTime);

            gearTrack.SampleAnimation(visual, MapGearClipFraction(extension) * gearTrack.length);
            var compressionEnabled = state == LandingGear.GearState.LockedExtended && extension >= 0.99f;
            noseSteering.localRotation = steeringRest * Quaternion.Euler(0,
                compressionEnabled ? GearSteering(wheels[0].Gear) : 0f, 0);
            var speed = aircraft.rb == null ? 0f : Vector3.Dot(aircraft.rb.linearVelocity, aircraft.transform.forward);
            foreach (var wheel in wheels)
                wheel.Update(aircraft.transform.up, speed, compressionEnabled);

            UpdateHook();
            UpdateWeapons();
            UpdateCosmetics();
            damageVisuals?.Update();
            var wingState = CurrentWingState;
            var controlInputs = ComputeVisualControlInputs();
            UpdateNozzles();
            presentation?.Update(wingState, Mathf.Max(0f, lastHookAmount), damageVisuals);
            var largestDeflection = 0f;
            foreach (var surface in surfaces)
                largestDeflection = Mathf.Max(largestDeflection,
                    surface.Update(wingState.LeftPos, wingState.RightPos, controlInputs));
            RecordFlight(state, speed, largestDeflection);
        }

        private void UpdateNozzles()
        {
            var sampled = false;
            if (nozzleTrack != null && engines != null && engines.Length > 0)
            {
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
                sampled = true;
            }

            UpdateNozzleGimbal(nozzleGimbalL, 0, sampled);
            UpdateNozzleGimbal(nozzleGimbalR, 1, sampled);
        }

        private void UpdateNozzleGimbal(NozzleGimbal gimbal, int slot, bool sampled)
        {
            if (gimbal == null)
                return;
            var active = !IsPreviewAircraft() &&
                gimbal.Engine != null && EngineOperable(gimbal.Engine);
            gimbal.Update(
                active ? Mathf.Clamp(physicsPitchTvcDeg[slot], -NozzleVisualMaxVerticalDeg, NozzleVisualMaxVerticalDeg) : 0f,
                active ? Mathf.Clamp(physicsYawTvcDeg[slot], -NozzleVisualMaxYawDeg, NozzleVisualMaxYawDeg) : 0f,
                sampled, Time.deltaTime);
        }

        private void BindExteriorGlass(Transform[] nodes)
        {
            // The exterior panes share a two-sided material with the light lenses.
            // Cull only the inward view of the canopy and fixed windscreen.
            foreach (var node in nodes)
            {
                if (node.name != "CanopyGlassExt_mat_Wyvern_Glass_0" &&
                    node.name != "CockpitGlassExt_mat_Wyvern_Glass_0")
                    continue;
                var pane = node.GetComponent<MeshRenderer>();
                if (pane == null || pane.sharedMaterial == null)
                    continue;
                if (exteriorGlass == null)
                {
                    exteriorGlass = new Material(pane.sharedMaterial) { name = "Wyvern exterior glass" };
                    exteriorGlass.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Back);
                }
                pane.sharedMaterial = exteriorGlass;
            }
        }

        private void OnDisable() => presentation?.ReleasePanelFeed();

        private void OnDestroy()
        {
            presentation?.ReleasePanelFeed();
            if (exteriorGlass != null)
                Destroy(exteriorGlass);
            WyvernMusicController.ClearLocalWyvern(aircraft);
        }

        private bool IsPreviewAircraft() =>
            !aircraft.networked || aircraft.gameObject.layer == PhysicsLayers.IgnoreCollisions;

        private bool HasRailgunEquipped()
        {
            if (aircraft.weaponManager?.hardpointSets != null)
            {
                foreach (var set in aircraft.weaponManager.hardpointSets)
                {
                    if (set?.mount.WeaponMount != null && set.mount.WeaponMount.jsonKey == Bindings.RailgunMountKey)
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
                previewHookAmount = Mathf.MoveTowards(previewHookAmount, hasHook ? 0.78f : 0f,
                    Time.deltaTime / hookTrack.length);
                amount = previewHookAmount;
            }
            else
            {
                amount = tailHook == null ? 0f : Mathf.Clamp01(HookDeployedAmount(tailHook));
            }
            var probed = false;
            if (amount > 0.001f && hookDoorTransform != null && hookArmTransform != null)
            {
                hookTrack.SampleAnimation(visual, amount * hookTrack.length);
                probed = true;
                var pivotWorld = hookDoorTransform.position;
                var tipWorld = hookArmTransform.TransformPoint(hookTipLocal);
                var rayMask = ~((1 << 14) | (1 << 2));
                var hits = Physics.RaycastAll(new Vector3(tipWorld.x, pivotWorld.y + 0.4f, tipWorld.z),
                    Vector3.down, 4.5f, rayMask, QueryTriggerInteraction.Ignore);
                var hasSurface = false;
                var surfaceY = float.NegativeInfinity;
                for (var i = 0; i < hits.Length; i++)
                {
                    var col = hits[i].collider;
                    if (col == null || col.transform.IsChildOf(aircraft.transform))
                        continue;
                    if (hits[i].point.y <= pivotWorld.y + 0.1f && hits[i].point.y > surfaceY)
                    {
                        surfaceY = hits[i].point.y;
                        hasSurface = true;
                    }
                }
                if (hasSurface && tipWorld.y < surfaceY + 0.04f)
                {
                    var lo = 0f;
                    var hi = amount;
                    for (var iter = 0; iter < 7; iter++)
                    {
                        var mid = 0.5f * (lo + hi);
                        hookTrack.SampleAnimation(visual, mid * hookTrack.length);
                        if (hookArmTransform.TransformPoint(hookTipLocal).y >= surfaceY + 0.04f)
                            lo = mid;
                        else
                            hi = mid;
                    }
                    amount = lo;
                }
            }
            if (probed)
            {
                var clamped = Mathf.Clamp01(amount);
                if (clamped <= 0.001f) clamped = 0f;
                else if (clamped >= 0.999f) clamped = 1f;
                lastHookAmount = clamped;
                hookTrack.SampleAnimation(visual, clamped * hookTrack.length);
            }
            else
            {
                SampleWeaponTrack(hookTrack, ref lastHookAmount, amount);
            }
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

        private static BayDoor[] CollectHardpointBayDoors(WeaponManager weaponManager, Transform hardpointTransform)
        {
            if (weaponManager?.hardpointSets == null || hardpointTransform == null)
                return Array.Empty<BayDoor>();
            var doors = new List<BayDoor>();
            foreach (var set in weaponManager.hardpointSets)
            {
                if (set?.hardpoints == null)
                    continue;
                foreach (var hp in set.hardpoints)
                {
                    if (hp == null || hp.transform != hardpointTransform || hp.bayDoors == null)
                        continue;
                    foreach (var door in hp.bayDoors)
                    {
                        if (door != null && !doors.Contains(door))
                            doors.Add(door);
                    }
                }
            }
            return doors.ToArray();
        }

        private Deployment DeploymentForMount(Transform mount, bool railgunEquipped)
        {
            if (mount == null)
                return Deployment.None;
            if (mount == mainBayHardpoint && !railgunEquipped)
                return Deployment.MainBay;
            if (mount == sideBayHardpointL || mount.name == "sideWeaponBay_L")
                return Deployment.SideBayLeft;
            if (mount == sideBayHardpointR || mount.name == "sideWeaponBay_R")
                return Deployment.SideBayRight;
            return Deployment.None;
        }

        private Deployment RequiredDeployment(WeaponStation station, bool isLaunchMount)
        {
            if (station == null || station.Ammo <= 0)
                return Deployment.None;
            if (station.WeaponInfo?.shortName == Bindings.RailgunShortName)
                return Deployment.Railgun;
            if (station.Weapons == null)
                return Deployment.None;

            var railgunEquipped = HasRailgunEquipped();
            if (isLaunchMount)
            {
                var index = StationWeaponIndex(station);
                if (index < 0 || index >= station.Weapons.Count)
                    return Deployment.None;
                var nextWeapon = station.Weapons[index];
                if (nextWeapon == null || !nextWeapon.IsAttached())
                    return Deployment.None;
                return DeploymentForMount(WeaponHardpoint(nextWeapon)?.transform, railgunEquipped);
            }

            var deployment = Deployment.None;
            // The game can group identical missiles or guns from multiple mounts in one station.
            foreach (var weapon in station.Weapons)
            {
                if (weapon == null || !weapon.IsAttached())
                    continue;
                deployment |= DeploymentForMount(WeaponHardpoint(weapon)?.transform, railgunEquipped);
            }
            return deployment;
        }

        private bool IsDeploymentReady(Deployment deployment) =>
            ((deployment & Deployment.SideBayLeft) == 0 || lastSidePylonLeftAmount >= 0.999f) &&
            ((deployment & Deployment.SideBayRight) == 0 || lastSidePylonRightAmount >= 0.999f) &&
            ((deployment & Deployment.Railgun) == 0 || railgunAmount >= 0.999f) &&
            ((deployment & Deployment.MainBay) == 0 || railgunAmount >= Bindings.MainBayReleaseNormalized - 0.001f);

        private void HoldBay(Deployment deployment, float duration = 1.5f)
        {
            var until = Time.time + duration;
            if ((deployment & Deployment.Railgun) != 0)
                railgunHoldUntil = Mathf.Max(railgunHoldUntil, until);
            if ((deployment & Deployment.MainBay) != 0)
                mainBayHoldUntil = Mathf.Max(mainBayHoldUntil, until);
            if ((deployment & Deployment.SideBayLeft) != 0)
                sideBayLeftHoldUntil = Mathf.Max(sideBayLeftHoldUntil, until);
            if ((deployment & Deployment.SideBayRight) != 0)
                sideBayRightHoldUntil = Mathf.Max(sideBayRightHoldUntil, until);
        }

        private Deployment CurrentHeldDeployment()
        {
            var held = Deployment.None;
            if (Time.time < railgunHoldUntil)
                held |= Deployment.Railgun;
            if (Time.time < mainBayHoldUntil)
                held |= Deployment.MainBay;
            if (Time.time < sideBayLeftHoldUntil)
                held |= Deployment.SideBayLeft;
            if (Time.time < sideBayRightHoldUntil)
                held |= Deployment.SideBayRight;
            return held;
        }

        internal bool AllowWeaponFire(WeaponStation station, Unit target, GlobalPosition? aimpoint, bool isLaunchMount)
        {
            if (releasingPendingShot || station == null || station.Ammo <= 0)
                return true;

            if (pendingShots.Count > 0)
            {
                if (station.SalvoInProgress && pendingShots[0].Station == station && pendingShots.Count < station.Ammo)
                {
                    pendingShots.Add(new PendingShot
                    {
                        Station = station,
                        Target = target,
                        Aimpoint = aimpoint,
                        IsLaunchMount = isLaunchMount,
                    });
                }
                return false;
            }

            var deployment = RequiredDeployment(station, isLaunchMount);
            if (deployment == Deployment.None)
                return true;

            if (IsDeploymentReady(deployment))
            {
                HoldBay(deployment);
                return true;
            }

            pendingShots.Add(new PendingShot
            {
                Station = station,
                Target = target,
                Aimpoint = aimpoint,
                IsLaunchMount = isLaunchMount,
            });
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

        private void UpdateSideBay(AnimationClip doorsTrack, AnimationClip pylonsTrack, BayDoor[] doors,
            bool requested, ref float lastDoorAmount, ref float lastPylonAmount)
        {
            var target = requested ? 1f : DoorOpening(doors);
            var doorOpen = doorsTrack == null
                ? 0f
                : Mathf.MoveTowards(Mathf.Max(0f, lastDoorAmount), target, Time.deltaTime / doorsTrack.length);
            SampleWeaponTrack(doorsTrack, ref lastDoorAmount, doorOpen);
            SampleWeaponTrack(pylonsTrack, ref lastPylonAmount, Mathf.InverseLerp(0.3f, 1.0f, doorOpen));
        }

        private void UpdateWeapons()
        {
            if (pendingShots.Count > 0 &&
                (aircraft.weaponManager == null ||
                 aircraft.weaponManager.currentWeaponStation != pendingShots[0].Station ||
                 pendingShots[0].Station.Ammo <= 0))
            {
                pendingShots.Clear();
            }

            var railgunEquipped = HasRailgunEquipped();
            var pendingDeployment = pendingShots.Count > 0
                ? RequiredDeployment(pendingShots[0].Station, pendingShots[0].IsLaunchMount)
                : Deployment.None;
            var activeDeployment = pendingDeployment | CurrentHeldDeployment();
            var mainRequested = (activeDeployment & Deployment.MainBay) != 0;

            UpdateSideBay(bayDoorsLeftTrack, sidePylonsLeftTrack, sideBayDoorsLeft,
                (activeDeployment & Deployment.SideBayLeft) != 0,
                ref lastBayLeftAmount, ref lastSidePylonLeftAmount);
            UpdateSideBay(bayDoorsRightTrack, sidePylonsRightTrack, sideBayDoorsRight,
                (activeDeployment & Deployment.SideBayRight) != 0,
                ref lastBayRightAmount, ref lastSidePylonRightAmount);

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
                railgunSelected = railgunEquipped;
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
                if (railgunWeaponObjects != null)
                {
                    for (var i = 0; i < railgunWeaponObjects.Length; i++)
                    {
                        var go = railgunWeaponObjects[i];
                        if (go != null && go.activeSelf != railgunEquipped)
                            go.SetActive(railgunEquipped);
                    }
                }
                if (railgunRootRenderer != null && railgunRootRenderer.enabled != railgunEquipped)
                    railgunRootRenderer.enabled = railgunEquipped;
                if (railgunBayRearCover != null && railgunBayRearCover.activeSelf == railgunEquipped)
                    railgunBayRearCover.SetActive(!railgunEquipped);
                if (mainBayRackBar != null && mainBayRackBar.activeSelf == railgunEquipped)
                    mainBayRackBar.SetActive(!railgunEquipped);

                var mainOpenRequested = !railgunEquipped && (mainRequested || DoorOpening(forwardBayDoors) > 0.05f);
                var railgunTarget = (railgunSelected || (activeDeployment & Deployment.Railgun) != 0)
                    ? 1f
                    : (mainOpenRequested ? Bindings.MainBayReleaseNormalized : 0f);
                if (!Mathf.Approximately(railgunAmount, railgunTarget))
                {
                    railgunAmount = Mathf.MoveTowards(railgunAmount, railgunTarget, Time.deltaTime / railgunTrack.length);
                    railgunTrack.SampleAnimation(visual, railgunAmount * railgunTrack.length);
                }
            }

            if (pendingShots.Count == 0)
                return;

            var next = pendingShots[0];
            var nextDeploy = RequiredDeployment(next.Station, next.IsLaunchMount);
            if (!IsDeploymentReady(nextDeploy))
                return;
            if (next.IsLaunchMount && !next.Station.Ready())
                return;

            pendingShots.RemoveAt(0);
            if (nextDeploy != Deployment.None)
                HoldBay(nextDeploy);
            releasingPendingShot = true;
            try
            {
                if (next.IsLaunchMount && next.Aimpoint.HasValue)
                    next.Station.LaunchMount(aircraft, next.Target, next.Aimpoint.Value);
                else
                    next.Station.Fire(aircraft, next.Target);
            }
            finally { releasingPendingShot = false; }
        }

        private void SetHealthyWingTargets(float desired, string reason)
        {
            wingLeft?.SetTarget(desired, Log, reason);
            wingRight?.SetTarget(desired, Log, reason);
        }

        private void SyncCustomAxis1(float value)
        {
            var inputs = aircraft != null ? aircraft.GetInputs() : null;
            if (inputs != null)
                inputs.customAxis1 = Mathf.Clamp01(value);
        }

        private void UpdateAutoWingGeometry()
        {
            var onWheels = Array.Exists(wheels, wheel => wheel.Gear != null && wheel.Gear.WeightOnWheel(0.02f));
            var airborneClean = !onWheels && aircraft.gearState == LandingGear.GearState.LockedRetracted;
            var prevAutoFold = autoWingFold;
            if (airborneClean && aircraft.speed >= WingFoldSpeed)
                autoWingFold = true;
            else if (!airborneClean || aircraft.speed <= WingUnfoldSpeed)
                autoWingFold = false;

            if (autoWingFold != prevAutoFold)
            {
                manualWingOverride = false;
                var desired = autoWingFold ? 0f : 1f;
                manualWingTarget = desired;
                SetHealthyWingTargets(desired, autoWingFold ? "auto high-speed" : "auto low-speed");
                SyncCustomAxis1(desired);
            }
            else if (!manualWingOverride)
            {
                SetHealthyWingTargets(autoWingFold ? 0f : 1f, autoWingFold ? "auto high-speed" : "auto low-speed");
            }
        }

        private void UpdateCustomAxisWingControl()
        {
            var pilotActive = aircraft.pilots.Any(pilot => pilot != null && !pilot.dead &&
                !pilot.ejected && pilot.currentState == pilot.playerState);
            if (!ready || wingLeft == null || wingRight == null || IsPreviewAircraft() ||
                !GameManager.IsLocalAircraft(aircraft) || !Application.isFocused ||
                !GameManager.flightControlsEnabled || GameplayUI.GameIsPaused || Time.timeScale <= 0f ||
                CursorManager.GetFlags() != CursorFlags.None || !pilotActive)
            {
                prevAxisDigitalActive = false;
                return;
            }

            if (rewiredPlayer == null && ReInput.isReady)
                rewiredPlayer = ReInput.players.GetPlayer(0);
            if (rewiredPlayer == null || !ReInput.isReady)
            {
                prevAxisDigitalActive = false;
                return;
            }

            var axisRaw = Mathf.Clamp(rewiredPlayer.GetAxisRaw("Custom Axis 1"), -1f, 1f);
            var axisRawPrev = Mathf.Clamp(rewiredPlayer.GetAxisRawPrev("Custom Axis 1"), -1f, 1f);
            if (rewiredPlayer.GetButton("Axis Modifier"))
            {
                axisRaw = Mathf.Clamp(axisRaw + Mathf.Clamp(rewiredPlayer.GetAxisRaw("Throttle"), -1f, 1f), -1f, 1f);
                axisRawPrev = Mathf.Clamp(axisRawPrev + Mathf.Clamp(rewiredPlayer.GetAxisRawPrev("Throttle"), -1f, 1f), -1f, 1f);
            }

            var digitalActive = Mathf.Abs(axisRaw) > 0.5f;
            var freshDigitalEdge = digitalActive && !prevAxisDigitalActive;
            prevAxisDigitalActive = digitalActive;

            float? requestedTarget = null;
            if (freshDigitalEdge)
            {
                requestedTarget = axisRaw > 0f ? 1f : 0f;
            }
            else if (!digitalActive)
            {
                var axisDelta = Mathf.Abs(axisRaw - axisRawPrev);
                if (axisDelta > 0.01f && axisDelta < 0.5f)
                {
                    var inputs = aircraft.GetInputs();
                    var axisValue = inputs != null ? inputs.customAxis1 : Mathf.Clamp01((axisRaw + 1f) * 0.5f);
                    if (axisValue >= 0.55f)
                        requestedTarget = 1f;
                    else if (axisValue <= 0.45f)
                        requestedTarget = 0f;
                }
            }

            if (!requestedTarget.HasValue)
                return;

            if (!wingLeft.CanMove && !wingRight.CanMove)
            {
                if (freshDigitalEdge && Time.unscaledTime >= nextJamNoticeTime)
                {
                    nextJamNoticeTime = Time.unscaledTime + 1.5f;
                    Log("wingtips jammed or detached; ignoring custom axis wing command");
                    SceneSingleton<AircraftActionsReport>.i?.ReportText("Wings jammed", 3f);
                }
                return;
            }

            var desired = requestedTarget.Value;
            var currentDesired = DesiredWingFold ? 0f : 1f;
            var autoDesired = autoWingFold ? 0f : 1f;
            var nextManualOverride = !Mathf.Approximately(desired, autoDesired);
            var changed = !Mathf.Approximately(desired, currentDesired) || nextManualOverride != manualWingOverride;

            manualWingOverride = nextManualOverride;
            manualWingTarget = desired;
            SetHealthyWingTargets(desired, desired >= 0.5f ? "custom axis open" : "custom axis fold");
            SyncCustomAxis1(desired);

            if (changed)
            {
                var notice = desired >= 0.5f
                    ? (nextManualOverride ? "Wings: Open (Manual)" : "Wings: Open (Auto)")
                    : (nextManualOverride ? "Wings: Folded (Manual)" : "Wings: Folded (Auto)");
                SceneSingleton<AircraftActionsReport>.i?.ReportText(notice, 3f);
            }
        }

        private float nextContactLog;

        internal static void ReinforceAeroPartAwake(AeroPart __instance)
        {
            if (__instance == null)
                return;
            ReinforcePartJoints(__instance, false);
        }

        private static int ReinforcePartJoints(AeroPart part, bool updateAttachStrength)
        {
            if (part == null || !ReinforcedAirframeParts.Contains(part.name))
                return 0;
            var owner = part.parentUnit as Aircraft ?? part.GetComponentInParent<Aircraft>();
            if (owner == null || owner.definition == null || owner.definition.jsonKey != Bindings.AircraftId)
                return 0;
            var joints = AeroPartJoints(part);
            if (joints == null || joints.Length == 0)
                return 0;
            var updated = 0;
            for (var i = 0; i < joints.Length; i++)
            {
                var joint = joints[i];
                if (joint == null || joint.solverIterations >= 14)
                    continue;
                joint.breakForce = Mathf.Max(joint.breakForce * 3.5f, 250000f);
                joint.breakTorque = Mathf.Max(joint.breakTorque * 5.0f, 400000f);
                // Keep strictly < 20 so AeroPart.CreateJoints creates FixedJoint rather than a spring HingeJoint.
                joint.solverIterations = 14;
                updated++;
            }
            if (updated > 0 && updateAttachStrength && joints[0] != null)
            {
                // AttachInfo is private. Write the boxed struct back after changing its field.
                var info = PartAttachInfo?.GetValue(part);
                if (info != null && AttachStrength != null)
                {
                    AttachStrength.SetValue(info, joints[0].breakForce + joints[0].breakTorque);
                    PartAttachInfo.SetValue(part, info);
                }
            }
            return updated;
        }

        internal static void ConfigureRigidBodySolver(AeroPart __instance)
        {
            if (__instance == null || __instance.rb == null || !ReinforcedAirframeParts.Contains(__instance.name))
                return;
            var owner = __instance.parentUnit as Aircraft;
            if (owner == null || owner.definition == null || owner.definition.jsonKey != Bindings.AircraftId)
                return;
            __instance.rb.solverIterations = Mathf.Max(__instance.rb.solverIterations, 14);
            __instance.rb.solverVelocityIterations = Mathf.Max(__instance.rb.solverVelocityIterations, 6);
        }

        internal static void OnSetComplexPhysics(Aircraft __instance)
        {
            if (__instance == null)
                return;
            var motion = __instance.GetComponent<WyvernMotion>();
            motion?.RefreshInternalColliderIgnores();
        }

        internal void RefreshInternalColliderIgnores()
        {
            if (airframeColliders == null || airframeColliders.Length < 2)
                return;
            for (var i = 0; i < airframeColliders.Length; i++)
            {
                var a = airframeColliders[i];
                if (a == null || !a.enabled || !a.gameObject.activeInHierarchy)
                    continue;
                for (var j = i + 1; j < airframeColliders.Length; j++)
                {
                    var b = airframeColliders[j];
                    if (b == null || !b.enabled || !b.gameObject.activeInHierarchy)
                        continue;
                    if (a.attachedRigidbody != b.attachedRigidbody)
                        Physics.IgnoreCollision(a, b, true);
                }
            }
        }

        private void IgnoreInternalCollisionsFor(Collider target)
        {
            if (target == null || !target.enabled || !target.gameObject.activeInHierarchy || airframeColliders == null)
                return;
            for (var i = 0; i < airframeColliders.Length; i++)
            {
                var other = airframeColliders[i];
                if (other == null || other == target || !other.enabled || !other.gameObject.activeInHierarchy)
                    continue;
                if (target.attachedRigidbody != other.attachedRigidbody)
                    Physics.IgnoreCollision(target, other, true);
            }
        }

        internal static bool AllowContactEffects(AeroPart __instance, Collision __0)
        {
            if (!(__instance.parentUnit is Aircraft owner) || owner.definition?.jsonKey != Bindings.AircraftId ||
                __0 == null || __0.relativeVelocity.sqrMagnitude < 25f || PartDetached(__instance))
                return true;

            var motion = owner.GetComponent<WyvernMotion>();
            if (motion == null || motion.wingLeft == null || motion.wingRight == null ||
                (motion.wingLeft.Position >= 0.35f && motion.wingRight.Position >= 0.35f))
                return true;

            var other = __0.collider;
            if (other == null)
                return true;
            var part = other.GetComponentInParent<UnitPart>();
            var otherOwner = part != null ? part.parentUnit : other.GetComponentInParent<Aircraft>();
            var internalContact = otherOwner == owner && (part == null || !PartDetached(part));
            if (Time.time >= motion.nextContactLog)
            {
                motion.nextContactLog = Time.time + 2f;
                motion.Log($"folded contact {__instance.name} with {other.name}, internal={internalContact}, speed={__0.relativeVelocity.magnitude:F1} m/s");
            }
            return !internalContact;
        }

        private float wingSpread = 1f;
        private float openWingAuthority;
        private float highAlphaResponse;
        private float StealthYawBlend => Mathf.InverseLerp(0.85f, 0.15f, wingSpread);

        private float PostStallBlend(Aircraft owner)
        {
            if (owner == null || owner.flightAssist || owner.radarAlt < 3f || owner.gearDeployed)
                return 0f;
            var wingFactor = Mathf.Clamp01((wingSpread - 0.35f) / 0.50f);
            var speedFactor = Mathf.InverseLerp(235f, 185f, owner.speed);
            return wingFactor * speedFactor;
        }

        // The game caches the ranges when it allocates the surface job. Refresh them
        // from the original component values before scheduling each physics step.
        internal static void ApplyWingAuthority(Aircraft ___aircraft,
            ref PtrAllocation<ControlSurfaceFields> ___JobFields,
            float ___pitchRange, float ___rollRange, float ___yawRange, float ___yawSplitFactor, float ___servoSpeed)
        {
            if (___aircraft == null || !___aircraft.TryGetComponent<WyvernMotion>(out var motion) ||
                !motion.ready || !___JobFields.IsCreated)
                return;

            ref var fields = ref ___JobFields.Ref();
            float open = motion.openWingAuthority;
            float stealthBlend = motion.StealthYawBlend;
            float psm = motion.PostStallBlend(___aircraft);
            fields.pitchRange = ___pitchRange * (1f + 0.15f * open + 0.15f * psm);
            fields.rollRange = ___rollRange * (1f + 0.08f * open);
            fields.yawRange = ___yawRange * Mathf.Lerp(1f + 0.05f * open, StealthAeroYawScale, stealthBlend);
            fields.yawSplitFactor = ___yawSplitFactor * Mathf.Lerp(1f, StealthSplitYawScale, stealthBlend);
            fields.servoSpeed = ___servoSpeed * (1f + 0.12f * motion.highAlphaResponse + 0.25f * psm);
        }

        internal static void ApplyThrustVectoring(JetNozzle __instance)
        {
            var owner = NozzleAircraft(__instance);
            if (owner == null || !owner.TryGetComponent<WyvernMotion>(out var motion) || !motion.ready)
                return;

            var engine = NozzleTurbojet(__instance);
            var thrustTr = NozzleThrustTransform(__instance);
            if (engine == null || thrustTr == null)
                return;

            var slot = engine == motion.leftEngine ? 0 : engine == motion.rightEngine ? 1 : -1;
            if (slot < 0)
                return;

            var inputs = owner.GetInputs();
            var active = EngineOperable(engine) && inputs != null;
            var psm = motion.PostStallBlend(owner);
            var slewDeg = Mathf.Lerp(TvcSlewDeg, TvcPsmSlewDeg, psm);
            var targetPitch = 0f;
            var targetYaw = 0f;
            if (active)
            {
                var fbwPitch = Mathf.Clamp(inputs.pitch, -1f, 1f);
                var fbwYaw = Mathf.Clamp(inputs.yaw, -1f, 1f);
                var fbwRoll = Mathf.Clamp(inputs.roll, -1f, 1f);
                var hasRaw = Time.time - motion.lastRawInputTime <= 0.15f;
                var normPitch = hasRaw
                    ? Mathf.Clamp(fbwPitch * 0.40f + motion.rawControlInputs.x * 0.85f, -1f, 1f)
                    : fbwPitch;
                var normRoll = hasRaw
                    ? Mathf.Clamp(fbwRoll * 0.40f + motion.rawControlInputs.z * 0.85f, -1f, 1f)
                    : fbwRoll;
                var stealthBlend = motion.StealthYawBlend;
                var normYaw = hasRaw
                    ? Mathf.Lerp(Mathf.Clamp(fbwYaw * 0.40f + motion.rawControlInputs.y * 0.85f, -1f, 1f),
                        motion.rawControlInputs.y, stealthBlend)
                    : fbwYaw;
                if (stealthBlend > 0.001f && owner.flightAssist && owner.rb != null)
                {
                    var yawRateRad = Vector3.Dot(owner.rb.angularVelocity, owner.transform.up);
                    normYaw = Mathf.Clamp(normYaw - yawRateRad * StealthYawTvcRateDamping * stealthBlend, -1f, 1f);
                }
                var cmdPitch = Mathf.Lerp(normPitch, fbwPitch, psm);
                var cmdRoll = Mathf.Lerp(normRoll, fbwRoll, psm);
                var cmdYaw = Mathf.Lerp(normYaw, fbwYaw, psm);
                var pitchMax = Mathf.Lerp(TvcPitchMaxDeg, TvcPsmPitchMaxDeg, psm);
                var rollMax = Mathf.Lerp(TvcRollMaxDeg, TvcPsmRollMaxDeg, psm);
                var maxVertical = Mathf.Lerp(TvcMaxVerticalDeg, TvcPsmMaxVerticalDeg, psm);
                var yawMax = Mathf.Lerp(TvcYawMaxDeg, TvcPsmYawMaxDeg, psm);
                var rollSign = slot == 0 ? 1f : -1f;
                targetPitch = Mathf.Clamp(-cmdPitch * pitchMax - rollSign * cmdRoll * rollMax,
                    -maxVertical, maxVertical);
                // Keep yaw TVC suppressed below 3 m AGL so nosewheel steering doesn't wag nozzles.
                targetYaw = owner.radarAlt >= 3f ? -cmdYaw * yawMax : 0f;
            }
            var maxStep = slewDeg * Time.fixedDeltaTime;
            var curPitch = Mathf.MoveTowards(motion.physicsPitchTvcDeg[slot], targetPitch, maxStep);
            var curYaw = Mathf.MoveTowards(motion.physicsYawTvcDeg[slot], targetYaw, maxStep);
            motion.physicsPitchTvcDeg[slot] = curPitch;
            motion.physicsYawTvcDeg[slot] = curYaw;

            ref var angles = ref EngineNozzleAngles(engine);
            angles.x = curPitch;
            angles.y = curYaw;
            angles.z = 0f;
            thrustTr.localEulerAngles = new Vector3(curPitch, curYaw, 0f);
        }

        private void ApplyFoldAeroAndStealth()
        {
            var leftPos = wingLeft != null ? wingLeft.Position : 1f;
            var rightPos = wingRight != null ? wingRight.Position : 1f;
            var leftDetached = wingLeft != null && wingLeft.Detached;
            var rightDetached = wingRight != null && wingRight.Detached;

            // Keep baseline handling through takeoff, landing and gear travel.
            // Fold penalties still follow the physical wings in every gear state.
            var gearUp = aircraft.gearState == LandingGear.GearState.LockedRetracted;
            wingSpread = 0.5f * ((leftDetached ? 0f : leftPos) + (rightDetached ? 0f : rightPos));
            openWingAuthority = gearUp ? wingSpread : 0f;
            highAlphaResponse = 0f;
            if (openWingAuthority > 0f && aircraft.rb != null)
            {
                var velocity = aircraft.transform.InverseTransformDirection(aircraft.rb.linearVelocity);
                if (velocity.sqrMagnitude > 25f)
                {
                    float alpha = Mathf.Atan2(Mathf.Abs(velocity.y), velocity.z) * Mathf.Rad2Deg;
                    highAlphaResponse = openWingAuthority * Mathf.InverseLerp(12f, 22f, alpha);
                }
            }

            var intactSum = 0f;
            var intactCount = 0;
            if (!leftDetached) { intactSum += 1f - leftPos; intactCount++; }
            if (!rightDetached) { intactSum += 1f - rightPos; intactCount++; }
            var meanFolded = intactCount > 0 ? intactSum / intactCount : 0f;

            var desiredRcsDelta = -baseRcs * FoldedRcsReduction * meanFolded;
            var rcsStep = desiredRcsDelta - appliedRcsDelta;
            if (Mathf.Abs(rcsStep) > 1e-6f)
            {
                aircraft.ModifyRCS(rcsStep);
                appliedRcsDelta = desiredRcsDelta;
            }

            if (wingLiftEntries != null)
            {
                for (var index = 0; index < wingLiftEntries.Length; index++)
                {
                    var entry = wingLiftEntries[index];
                    if (entry.Part == null || PartDetached(entry.Part))
                        continue;
                    var pos = entry.IsLeft ? leftPos : rightPos;
                    var desiredDelta = entry.Base * Mathf.Lerp(-FoldedWingAreaReduction, gearUp ? OpenWingAreaBonus : 0f, pos);
                    var step = desiredDelta - entry.AppliedDelta;
                    if (Mathf.Abs(step) > 1e-6f)
                    {
                        entry.Part.SetWingArea(entry.Part.GetWingArea() + step);
                        entry.AppliedDelta = desiredDelta;
                    }
                }
            }

            if (tailVerticalEntries != null)
            {
                for (var index = 0; index < tailVerticalEntries.Length; index++)
                {
                    var entry = tailVerticalEntries[index];
                    if (entry.Part == null || PartDetached(entry.Part))
                        continue;
                    var pos = entry.IsLeft ? leftPos : rightPos;
                    var desiredDelta = entry.Base * Mathf.Lerp(-StealthTailVerticalAreaReduction, 0f, pos);
                    var step = desiredDelta - entry.AppliedDelta;
                    if (Mathf.Abs(step) > 1e-6f)
                    {
                        entry.Part.SetWingArea(entry.Part.GetWingArea() + step);
                        entry.AppliedDelta = desiredDelta;
                    }
                }
            }

            if (wingDragEntries != null)
            {
                for (var index = 0; index < wingDragEntries.Length; index++)
                {
                    var entry = wingDragEntries[index];
                    if (entry.Part == null || PartDetached(entry.Part))
                        continue;
                    var pos = entry.IsLeft ? leftPos : rightPos;
                    var desiredDelta = entry.Base * Mathf.Lerp(-FoldedWingDragReduction, gearUp ? OpenWingDragBonus : 0f, pos);
                    var step = desiredDelta - entry.AppliedDelta;
                    if (Mathf.Abs(step) > 1e-6f)
                    {
                        entry.Part.ModifyDrag(step);
                        entry.AppliedDelta = desiredDelta;
                    }
                }
            }

            if (wingtipColliderL != null && wingtipPartL != null && !PartDetached(wingtipPartL))
            {
                var activeL = leftPos >= 0.35f;
                if (wingtipColliderL.enabled != activeL)
                {
                    wingtipColliderL.enabled = activeL;
                    if (activeL)
                        IgnoreInternalCollisionsFor(wingtipColliderL);
                }
            }
            if (wingtipColliderR != null && wingtipPartR != null && !PartDetached(wingtipPartR))
            {
                var activeR = rightPos >= 0.35f;
                if (wingtipColliderR.enabled != activeR)
                {
                    wingtipColliderR.enabled = activeR;
                    if (activeR)
                        IgnoreInternalCollisionsFor(wingtipColliderR);
                }
            }
        }

        private void UpdateCosmetics()
        {
            if (canopy == null || wingLeft == null || wingRight == null)
                return;
            var local = !IsPreviewAircraft() && GameManager.IsLocalAircraft(aircraft);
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
            if (local)
                UpdateCustomAxisWingControl();
            var canopyIntact = damageVisuals == null || (!damageVisuals.CanopyHidden && !damageVisuals.CockpitDetached);
            if (canopyIntact)
                canopy.Advance(visual, Time.deltaTime, Log);
            wingLeft.AdvanceAndSample(visual, Time.deltaTime, Log);
            wingRight.AdvanceAndSample(visual, Time.deltaTime, Log);
            ApplyFoldAeroAndStealth();
        }

        private void ResetCosmetics()
        {
            autoWingFold = false;
            manualWingOverride = false;
            manualWingTarget = 1f;
            prevAxisDigitalActive = false;
            canopyOpenedBySystem = false;
            physicsPitchTvcDeg[0] = 0f;
            physicsPitchTvcDeg[1] = 0f;
            physicsYawTvcDeg[0] = 0f;
            physicsYawTvcDeg[1] = 0f;
            nozzleGimbalL?.Reset();
            nozzleGimbalR?.Reset();
            canopy.Reset(visual);
            wingLeft.Reset(visual);
            wingRight.Reset(visual);
            SyncCustomAxis1(1f);
            if (wingLiftEntries != null)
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

        private sealed class WingAeroEntry
        {
            internal readonly AeroPart Part;
            internal readonly bool IsLeft;
            internal readonly float Base;
            internal float AppliedDelta;

            internal WingAeroEntry(AeroPart part, bool isLeft, float baseValue)
            {
                Part = part;
                IsLeft = isLeft;
                Base = baseValue;
            }
        }

        private sealed class WingSideTrack
        {
            private readonly AnimationClip clip;
            private readonly string label;
            private readonly UnitPart part;
            private readonly Action<string> onJam;
            private float initialHp;
            private float position = 1f;
            private float target = 1f;

            internal WingSideTrack(AnimationClip clip, string label, UnitPart part, Action<string> onJam)
            {
                this.clip = clip;
                this.label = label;
                this.part = part;
                this.onJam = onJam;
                initialHp = part != null && part.hitPoints > 0f ? part.hitPoints : 100f;
                if (part != null)
                {
                    part.onApplyDamage += HandleDamage;
                    part.OnDetach += HandleDetach;
                }
            }

            internal float Position => position;
            internal float Target => target;
            internal bool Jammed { get; private set; }
            internal bool Detached { get; private set; }
            internal bool CanMove => !Jammed && !Detached;

            private void HandleDetach(UnitPart _)
            {
                if (Detached)
                    return;
                Detached = true;
                Jammed = false;
            }

            private void HandleDamage(UnitPart.OnApplyDamage e)
            {
                if (Detached)
                    return;
                if (e.detached || (part != null && PartDetached(part)))
                {
                    HandleDetach(part);
                    return;
                }
                var newHp = part != null ? Mathf.Min(e.hitPoints, part.hitPoints) : e.hitPoints;
                if (!Jammed && newHp < Mathf.Min(initialHp - 0.5f, 99.5f))
                    TriggerJam(newHp);
            }

            private void TriggerJam(float hp)
            {
                Jammed = true;
                target = position;
                onJam?.Invoke($"{label} jammed at {position:F2} (hp={hp:F1})");
            }

            internal void Reset(GameObject visual)
            {
                Detached = part != null && PartDetached(part);
                Jammed = false;
                if (part != null && part.hitPoints > 0f)
                    initialHp = part.hitPoints;
                position = target = 1f;
                clip.SampleAnimation(visual, position * clip.length);
            }

            internal void SetTarget(float desired, Action<string> log, string reason)
            {
                if (!CanMove || Mathf.Approximately(target, desired))
                    return;
                target = desired;
                var pose = target >= 0.5f ? "spread" : "folded";
                log($"{label} {reason} moving toward {pose} from {position:F2}");
            }

            internal void OnRepaired(UnitPart repairedPart, bool currentAutoFold)
            {
                if (part == null || repairedPart != part)
                    return;
                if (!PartDetached(part))
                {
                    Detached = false;
                    Jammed = false;
                    initialHp = part.hitPoints > 0f ? part.hitPoints : 100f;
                    target = currentAutoFold ? 0f : 1f;
                }
            }

            internal void AdvanceAndSample(GameObject visual, float elapsed, Action<string> log)
            {
                if (!Detached && part != null && PartDetached(part))
                {
                    HandleDetach(part);
                }
                else if (CanMove && part != null && part.hitPoints < Mathf.Min(initialHp - 0.5f, 99.5f))
                {
                    TriggerJam(part.hitPoints);
                }

                if (CanMove && position != target && elapsed > 0f)
                {
                    position = Mathf.MoveTowards(position, target, elapsed / clip.length);
                    if (position == target)
                        log($"{label} reached {(target >= 0.5f ? "spread" : "folded")}");
                }
                clip.SampleAnimation(visual, position * clip.length);
            }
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

            internal void Advance(GameObject visual, float elapsed, Action<string> log)
            {
                if (position == target || elapsed <= 0f)
                    return;
                position = Mathf.MoveTowards(position, target, elapsed / clip.length);
                clip.SampleAnimation(visual, position * clip.length);
                if (position == target)
                    log(name + " reached " + TargetPose);
            }

            private string TargetPose => target == defaultEndpoint ? defaultPose : alternatePose;
        }

        private static float MapGearClipFraction(float progress)
        {
            var p = Mathf.Clamp01(progress);
            if (p <= GearDoorTimeShare)
                return (p / GearDoorTimeShare) * GearDoorClipEnd;
            return GearDoorClipEnd + ((p - GearDoorTimeShare) / (1f - GearDoorTimeShare)) * (1f - GearDoorClipEnd);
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

        private Vector3 rawControlInputs;
        private float lastRawInputTime = float.NegativeInfinity;

        internal static void CaptureRawInputs(Aircraft __instance)
        {
            if (__instance == null || !__instance.TryGetComponent<WyvernMotion>(out var motion) || !motion.ready)
                return;
            var inputs = __instance.GetInputs();
            if (inputs == null)
                return;
            motion.rawControlInputs = new Vector3(
                Mathf.Clamp(inputs.pitch, -1f, 1f),
                Mathf.Clamp(inputs.yaw, -1f, 1f),
                Mathf.Clamp(inputs.roll, -1f, 1f));
            motion.lastRawInputTime = Time.time;
        }

        internal static void ApplyPostStallControls(Aircraft __instance)
        {
            if (__instance == null || !__instance.TryGetComponent<WyvernMotion>(out var motion) || !motion.ready)
                return;
            var psm = motion.PostStallBlend(__instance);
            if (psm <= 0.001f || Time.time - motion.lastRawInputTime > 0.15f || __instance.rb == null)
                return;
            var inputs = __instance.GetInputs();
            if (inputs == null)
                return;

            var raw = motion.rawControlInputs;
            var localAngVel = __instance.transform.InverseTransformDirection(__instance.rb.angularVelocity);

            var targetPitchRate = raw.x * PostStallMaxPitchRateRad;
            var pitchRateErr = localAngVel.x - targetPitchRate;
            var psmPitch = Mathf.Clamp(raw.x - pitchRateErr * PostStallPitchDamping, -1f, 1f);

            var targetYawRate = raw.y * PostStallMaxYawRateRad;
            var yawRateErr = localAngVel.y - targetYawRate;
            var psmYaw = Mathf.Clamp(raw.y - yawRateErr * PostStallYawDamping, -1f, 1f);

            var targetRollRate = -raw.z * PostStallMaxRollRateRad;
            var rollRateErr = localAngVel.z - targetRollRate;
            var psmRoll = Mathf.Clamp(raw.z + rollRateErr * PostStallRollDamping, -1f, 1f);

            inputs.pitch = Mathf.Lerp(inputs.pitch, psmPitch, psm);
            inputs.yaw = Mathf.Lerp(inputs.yaw, psmYaw, psm);
            inputs.roll = Mathf.Lerp(inputs.roll, psmRoll, psm);
        }

        private Vector3 ComputeVisualControlInputs()
        {
            if (IsPreviewAircraft())
                return Vector3.zero;
            var inputs = aircraft.GetInputs();
            if (inputs == null)
                return Vector3.zero;
            var fbw = new Vector3(
                Mathf.Clamp(inputs.pitch, -1f, 1f),
                Mathf.Clamp(inputs.yaw, -1f, 1f),
                Mathf.Clamp(inputs.roll, -1f, 1f));
            if (Time.time - lastRawInputTime <= 0.15f)
            {
                return new Vector3(
                    Mathf.Clamp(fbw.x * 0.40f + rawControlInputs.x * 0.85f, -1f, 1f),
                    Mathf.Clamp(fbw.y * 0.40f + rawControlInputs.y * 0.85f, -1f, 1f),
                    Mathf.Clamp(fbw.z * 0.40f + rawControlInputs.z * 0.85f, -1f, 1f));
            }
            return fbw;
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
            private readonly Vector3 pivotPosRest;
            private readonly bool composesWithWings;
            private readonly float angleSign;
            private readonly int wingSide;
            private readonly Bindings.SurfaceRole role;
            private readonly float spindleLocalZ;
            private readonly float deadbandDeg;
            private readonly float smoothTime;
            private readonly float maxSpeedDeg;
            private float filteredTarget;
            private float smoothedAngle;
            private float angleVelocity;

            internal Surface(Transform hinge, Transform pivot, bool composesWithWings, float angleSign,
                int wingSide, Bindings.SurfaceRole role, float spindleLocalZ)
            {
                this.hinge = hinge;
                this.pivot = pivot;
                this.composesWithWings = composesWithWings;
                this.angleSign = angleSign;
                this.wingSide = wingSide;
                this.role = role;
                this.spindleLocalZ = spindleLocalZ;
                deadbandDeg = 0.05f;
                smoothTime = role == Bindings.SurfaceRole.Elevon ? 0.035f : 0.032f;
                maxSpeedDeg = role == Bindings.SurfaceRole.Elevon ? 280f : 300f;
                reverseRest = hinge != null ? Quaternion.Inverse(hinge.localRotation) : Quaternion.identity;
                pivotRest = pivot.localRotation;
                pivotPosRest = pivot.localPosition;
            }

            internal float Update(float leftWingPos, float rightWingPos, Vector3 controlInputs)
            {
                if (pivot == null)
                    return 0f;
                var sidePos = wingSide < 0 ? leftWingPos :
                    wingSide > 0 ? rightWingPos : 0.5f * (leftWingPos + rightWingPos);
                var dogfightBlend = Mathf.InverseLerp(0.45f, 0.85f, sidePos);
                float target;
                switch (role)
                {
                    case Bindings.SurfaceRole.MainFlap:
                    {
                        var pitchCmd = -controlInputs.x;
                        var upRange = Mathf.Lerp(20f, 30f, dogfightBlend);
                        var downRange = Mathf.Lerp(20f, 24f, dogfightBlend);
                        target = pitchCmd >= 0f ? pitchCmd * upRange : pitchCmd * downRange;
                        break;
                    }
                    case Bindings.SurfaceRole.SubFlap:
                    {
                        var pitchCmd = -controlInputs.x;
                        var mainTarget = (pitchCmd >= 0f ? pitchCmd * 30f : pitchCmd * 24f) * dogfightBlend;
                        target = mainTarget >= 0f ? mainTarget * 0.75f : mainTarget * 0.45f;
                        break;
                    }
                    case Bindings.SurfaceRole.Canard:
                    {
                        var canardSide = wingSide < 0 ? -1f : 1f;
                        var canardDogfight = Mathf.Clamp(canardSide * (controlInputs.z * 22f + controlInputs.y * 22f), -26f, 26f);
                        var canardStealth = Mathf.Clamp(canardSide * controlInputs.z * 20f, -26f, 26f);
                        target = Mathf.Lerp(canardStealth, canardDogfight, dogfightBlend);
                        break;
                    }
                    default:
                        var sideSign = wingSide < 0 ? -1f : 1f;
                        var dogfightAngle = Mathf.Clamp(
                            sideSign * controlInputs.z * 22f - sideSign * controlInputs.y * 20f, -26f, 26f);
                        var stealthAngle = Mathf.Clamp(
                            -controlInputs.x * 24f + sideSign * controlInputs.z * 18f, -26f, 26f);
                        target = Mathf.Lerp(stealthAngle, dogfightAngle, dogfightBlend);
                        break;
                }
                var rawAngle = target * angleSign;
                var dt = Time.deltaTime;
                if (dt > 0f)
                {
                    if (Mathf.Abs(rawAngle) <= 0.05f)
                        filteredTarget = 0f;
                    else if (Mathf.Abs(rawAngle - filteredTarget) > deadbandDeg)
                        filteredTarget = rawAngle;
                    smoothedAngle = Mathf.SmoothDamp(smoothedAngle, filteredTarget, ref angleVelocity,
                        smoothTime, maxSpeedDeg, dt);
                    if (Mathf.Abs(smoothedAngle) < 0.005f && filteredTarget == 0f)
                    {
                        smoothedAngle = 0f;
                        angleVelocity = 0f;
                    }
                }
                var qDefl = Quaternion.AngleAxis(smoothedAngle, Vector3.right);
                if (composesWithWings)
                {
                    var qFold = pivot.localRotation;
                    pivot.localRotation = qDefl * qFold;
                    if (Mathf.Abs(spindleLocalZ) > 1e-4f)
                    {
                        var spParent = qFold * new Vector3(0f, 0f, spindleLocalZ);
                        pivot.localPosition = pivotPosRest + (spParent - qDefl * spParent);
                    }
                }
                else
                {
                    pivot.localRotation = pivotRest * qDefl;
                }
                return Mathf.Abs(smoothedAngle);
            }
        }

        private sealed class NozzleGimbal
        {
            private readonly struct GroupEntry
            {
                internal readonly Transform Transform;
                internal readonly Vector3 RestPos;
                internal readonly Quaternion RestRot;

                internal GroupEntry(Transform transform)
                {
                    Transform = transform;
                    RestPos = transform.localPosition;
                    RestRot = transform.localRotation;
                }
            }

            private readonly Turbojet engine;
            private readonly Transform ring;
            private readonly Vector3 ringRestPos;
            private readonly Quaternion ringRestRot;
            private readonly Vector3 pivotLocal;
            private readonly GroupEntry[] petalGroups;
            private float currentPitchDeg;
            private float pitchVelocity;
            private float currentYawDeg;
            private float yawVelocity;

            internal NozzleGimbal(Turbojet engine, Transform engineGroup, Transform ring, Vector3 pivotLocal)
            {
                this.engine = engine;
                this.ring = ring;
                this.pivotLocal = pivotLocal;
                ringRestPos = ring != null ? ring.localPosition : Vector3.zero;
                ringRestRot = ring != null ? ring.localRotation : Quaternion.identity;
                var entries = new List<GroupEntry>(24);
                if (engineGroup != null)
                {
                    for (var i = 0; i < engineGroup.childCount; i++)
                    {
                        var child = engineGroup.GetChild(i);
                        if (child != null && child.name.IndexOf("NozzleGroup", StringComparison.Ordinal) >= 0)
                            entries.Add(new GroupEntry(child));
                    }
                }
                petalGroups = entries.ToArray();
            }

            internal Turbojet Engine => engine;
            internal float CurrentPitchDeg => currentPitchDeg;
            internal float CurrentYawDeg => currentYawDeg;
            internal float CurrentAngleDeg => currentYawDeg;

            internal void Reset()
            {
                currentPitchDeg = 0f;
                pitchVelocity = 0f;
                currentYawDeg = 0f;
                yawVelocity = 0f;
                for (var i = 0; i < petalGroups.Length; i++)
                {
                    var entry = petalGroups[i];
                    if (entry.Transform == null)
                        continue;
                    entry.Transform.localPosition = entry.RestPos;
                    entry.Transform.localRotation = entry.RestRot;
                }
                if (ring != null)
                {
                    ring.localPosition = ringRestPos;
                    ring.localRotation = ringRestRot;
                }
            }

            internal void Update(float targetPitchDeg, float targetYawDeg, bool sampledNozzleTrack, float dt)
            {
                if (dt > 0f)
                {
                    currentPitchDeg = Mathf.SmoothDamp(currentPitchDeg, targetPitchDeg, ref pitchVelocity, 0.04f, 220f, dt);
                    if (Mathf.Abs(currentPitchDeg) < 0.005f && targetPitchDeg == 0f)
                    {
                        currentPitchDeg = 0f;
                        pitchVelocity = 0f;
                    }
                    currentYawDeg = Mathf.SmoothDamp(currentYawDeg, targetYawDeg, ref yawVelocity, 0.04f, 220f, dt);
                    if (Mathf.Abs(currentYawDeg) < 0.005f && targetYawDeg == 0f)
                    {
                        currentYawDeg = 0f;
                        yawVelocity = 0f;
                    }
                }

                var qGimbal = Quaternion.Euler(currentPitchDeg, currentYawDeg, 0f);
                for (var i = 0; i < petalGroups.Length; i++)
                {
                    var entry = petalGroups[i];
                    if (entry.Transform == null)
                        continue;
                    entry.Transform.localPosition = pivotLocal + qGimbal * (entry.RestPos - pivotLocal);
                    entry.Transform.localRotation = qGimbal * entry.RestRot;
                }
                if (ring != null)
                {
                    var baseRingPos = sampledNozzleTrack ? ring.localPosition : ringRestPos;
                    ring.localPosition = pivotLocal + qGimbal * (baseRingPos - pivotLocal);
                    ring.localRotation = qGimbal * ringRestRot;
                }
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
