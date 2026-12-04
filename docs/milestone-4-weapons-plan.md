# Milestone 4: Weapons Bays, Retractable Pylons, Gun Hatch & EML Railgun

Add live ventral weapons-bay doors, under-intake retractable missile pylons, internal cannon hatch, and a playable **X-02S EML Railgun** weapon option to the X-02S Strike Wyvern while preserving all carrier, menu, wing-fold, nozzle, and flight regressions.

## Changes

- **Disjoint weapon & bay animation clips** ([WyvernMotionBuilder.cs](../tools/first-flight/Editor/WyvernMotionBuilder.cs), [WyvernBindings.cs](../tools/first-flight/WyvernBindings.cs)): sliced 4 new disjoint clips (9 clips total across the airframe) with build-time travel and zero-overlap verification:
  - `WyvernBayDoors` (`BarDoor1_250`–`BarDoor4_252`, frames 80–100) — centerline ventral weapons bay doors.
  - `WyvernSidePylons` (`PortOuterPylon_262`, `StarOuterPylon_259`, `PortCMDoor_273`, `StarCMDoor_271`, frames 90–100) — under-intake retractable missile pylons & CM doors.
  - `WyvernGunHatch` (`GunHatch_85`, frames 165–170) — dorsal internal 27 mm cannon hatch.
  - `WyvernRailgun` (all 11 `Railgun*` pivots, frames 120–155) — centerline EML railgun bay doors, deployment carriage, and barrel assembly.
- **Playable EML Railgun weapon** ([WyvernAircraftBuilder.cs](../tools/first-flight/Editor/WyvernAircraftBuilder.cs)):
  - Created `X02S_EML_Info.asset` (short name `EML`, Mach 7 / `2380 m/s` muzzle velocity, `3000` pierce damage, `20` blast damage, `3.5 s` fire interval), `X02S_EML_Railgun.prefab` (wired with stock `railgun1`–`4` fire audio, `railgun_reload`, `railgunHit_armor`, `railgunHit_dusty`), and `X02S_EML_Railgun_Mount.asset` (`20` rounds).
  - Registered `X02S_EML_Railgun` in Blueprinter's Encyclopedia and added it to the X-02S `Forward Weapon Bay` `weaponOptions` alongside stock internal bay loadouts.
- **Live weapon-state visual bindings** ([WyvernFlightPlugin.cs](../tools/first-flight/Runtime/WyvernFlightPlugin.cs) `0.5.0`):
  - Drives `WyvernBayDoors` from stock `weaponDoor_*` `BayDoor.openAmount`.
  - Drives `WyvernSidePylons` from stock `sideBayDoor_*` `BayDoor.openAmount`.
  - Drives `WyvernGunHatch` smoothly open whenever the active `WeaponStation` is the 27 mm internal cannon.
  - Drives `WyvernRailgun` smoothly deployed whenever the active `WeaponStation` is `EML`, and stowed otherwise.
- **Automated weapons probe** ([WyvernSinglePlayerProbe.cs](../tools/first-flight/Test/WyvernSinglePlayerProbe.cs), [Test-FirstFlight.ps1](../tools/first-flight/Test-FirstFlight.ps1)): added `X02S_PROBE_WEAPONS=1` mode to spawn with `Internal Cannon` + `X02S_EML_Railgun`, switch active weapon stations, and assert EML ammo count, railgun bay deployment, gun hatch opening, and railgun stowing.

## Verification evidence (`milestone-4-weapons`)

Private build and evidence in `%TEMP%\NO-X02S-toolchain-26327221\FirstFlight\milestone-4-weapons`:

- `X-02S Strike Wyvern_0.1.0.nobp` — `BA0032C066570638142ACC9004E0FDA45C19B5554F33AB92F26397196DA22DAD` (`671/671` patches; `EncyclopediaLoader` loaded `X02S_EML_Railgun` and `X02S_Strike_Wyvern`)
- `WyvernFlight.dll` — `EB130DFB593D5C62CA3999147FA5235C77BB05AA82CA3F0A7EE2C6BB9F858E32`
- `WyvernSinglePlayerProbe.dll` — `A9C9A9DA7CB6EC3CCED8DE6D18B1921E1DC2358313475BE43717022627267F52`

Verified automated checks (all `exit code 0`):
- **Weapons & EML probe (`X02S_PROBE_WEAPONS=1`)** (`client-20261204-161717-950.log`): `Weapons verified: EML equipped (ammo=20), deployed (door=90.0 deg), gun hatch opened (85.1 deg), railgun stowed.`
- **FleetCarrier1 spawn** (`client-20261204-162201-782.log`): selected and spawned `X02S_Strike_Wyvern` on `FleetCarrier1/hangar_R1` (`elevator_R`), all three wheels settled with zero overlaps/fires.
- **Maris `airbase_city` menu check** (`client-20261204-162240-526.log`): verified stock aircraft selection menu availability.
- **Full cosmetics, high-speed fold, nozzles, flight & respawn** (`client-20261204-162500-917.log`): parked F7/F8 endpoints & reversals, menu/map rejection, live engine nozzles, auto high-speed wing/V-tail fold, auto low-speed unfold, Agrapol landing, and respawn.

## Next milestone: Milestone 5 — Cockpit Polish, Multiplayer & Loadout Tuning

- Tune EML Railgun recoil, visual muzzle flash / tracer, and AI usability; verify external/internal bay weapon clearance across stock missiles and bombs.
- Polish cockpit instrumentation/HUD alignment and validate multiplayer replication of wing-fold, nozzle, hook, and weapon-bay animations.
