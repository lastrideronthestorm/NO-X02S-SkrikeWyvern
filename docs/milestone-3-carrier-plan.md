# Milestone 3: Carrier Operations & Arresting Hook

Add aircraft-carrier compatibility and live arresting-hook visuals to the X-02S while preserving all ground-airbase, cockpit, wing-fold, nozzle, and flight regressions.

## Changes

- **Carrier & shelter hangar registration** ([WyvernAircraftBuilder.cs](../tools/first-flight/Editor/WyvernAircraftBuilder.cs)): registered `X02S_Strike_Wyvern` in `FleetCarrier1` (`hangar_R1`, `hangar_R2`, `hangar_R3` — matching the stock Ifrit's rear elevator hangars and avoiding the smaller forward elevator `hangar_F`) and `shelter1`, alongside `revetment1` and `hangar_med`. Aligned `spawnOffset.z` to `-1.00 m` for clean elevator clearance on `FleetCarrier1`.
- **Arresting hook animation clip** ([WyvernMotionBuilder.cs](../tools/first-flight/Editor/WyvernMotionBuilder.cs), [WyvernBindings.cs](../tools/first-flight/WyvernBindings.cs)): sliced `WyvernHook` (`LandingHookDoor_83` + `landingHook_81`, frames 95–120, 1.042 s, 11 curves across 2 pivots) with build-time door-rotation (`52.2°`) and arm-extension (`0.71 m`) verification and zero overlap with existing tracks.
- **Live TailHook runtime binding** ([WyvernFlightPlugin.cs](../tools/first-flight/Runtime/WyvernFlightPlugin.cs) `0.4.0`): lazily discovers the stock `TailHook` attachment, hides its duplicate stock renderers, and drives `WyvernHook` smoothly from `TailHook.deployedAmount` (`0..1`).

## Verification evidence (`milestone-3-carrier`)

Private build and evidence in `%TEMP%\NO-X02S-toolchain-26327221\FirstFlight\milestone-3-carrier`:

- `X-02S Strike Wyvern_0.1.0.nobp` — `03D458C227C08D1DE3BC8A4880D1FDF5AE8B7965598EFB374603F4B7195073BA`
- `WyvernFlight.dll` — `C27B398E3F1B6FAD52A75E942FC23B801EBD57247B53B3FB1BA59F5B8FDD6A7F`
- `WyvernSinglePlayerProbe.dll` — `91D9B24AACC1F4DCFA5ACF28F3CB1EB07D3D8A014AD65294AA37901505219936`

Verified automated checks (all `exit code 0`):
- **FleetCarrier1 spawn** (`client-20261204-155603-128.log`): selected and spawned `X02S_Strike_Wyvern` on `FleetCarrier1/hangar_R1` (`elevator_R`) with zero spawn overlaps, zero hull contacts, all three wheels settled in `0.13 s`, and both engines intact.
- **Full cosmetics, high-speed fold, nozzles, flight & respawn** (`client-20261204-155649-498.log`): `658/658` patches, `Ready`, Maris `revetment1` spawn with `offset.z = -1.00`, parked F7/F8 endpoints & reversals, live engine nozzles, auto high-speed wing/V-tail fold, auto low-speed unfold, Agrapol landing, and respawn.
- **Maris `airbase_city` menu check**: verified stock aircraft selection menu availability.

## Next milestone: Milestone 4 — Weapons Bays & Loadout Animations

- Slice independent clips for centerline ventral bay doors (`BarDoor1_250`–`BarDoor4_252`), under-intake retractable missile pylons (`PortOuterPylon_262`, `StarOuterPylon_259`, `PortCMDoor_273`, `StarCMDoor_271`), internal gun hatch (`GunHatch_85`), and EML railgun bay (`Railgun*`).
- Bind bay door and gun hatch animations to live `WeaponManager` / `WeaponStation` bay-open and firing states.
