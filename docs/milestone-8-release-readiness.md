# Milestone 8: Release Readiness, Packaging & Manual Flight Sign-Off

Consolidate the verified X-02S Strike Wyvern (`v0.8.0`) build into a single repeatable private-test archive, update player-facing install and control documentation, and provide a concise manual flight sign-off checklist for testing on another machine.

## Release candidate (`v0.8.0`, private test only)

Locked artifacts built from `d1c56dd` in `%TEMP%\NO-X02S-toolchain-26327221\FirstFlight\milestone-7-damage-liveries`:

- `X-02S Strike Wyvern_0.1.0.nobp` — SHA-256 `BF8D69777FF2B3C09F410AD7620605A010D2BE30E7F926C60F16F8536723C392` (`662/662` patches; `7` URP Lit shaders rebound; `EncyclopediaLoader` loaded `X02S_EML_Railgun` and `X02S_Strike_Wyvern`)
- `WyvernFlight.dll` (`0.8.0`) — SHA-256 `78F0223974C1CC1E4FA372B1F2ECABB2BA4F3AB91D5ACBD4EA7CEA66FBF260D4`

### Complete Automated Verification Matrix (8/8 passed, `exit code 0`, zero spawn overlaps)

| Check | Mode / Environment | Client Log | Result |
|---|---|---|---|
| Damage, canopy jettison, slime lights & livery | `X02S_PROBE_DAMAGE_AND_LIVERY=1` | `client-20261204-221236-673.log` | 5 slime lights, Night Ops tint `0.44`, detached `PortWingGroup_47` & `StarElevonROT_50`, MFD caution update, `Canopy_18` jettisoned |
| Daylight presentation & ejection | `X02S_PROBE_PRESENTATION=1` | `client-20261204-221517-801.log` | 6-line MFD board, dry power, twin burners, single-engine shutdown, throttle cut, fitted-seat ejection |
| Airborne EML live-fire | `X02S_PROBE_AIRBORNE_LOADOUT=EML` | `client-20261204-231227-558.log` | `ammo 20->19`, `door=91.1°`, `recoil=1.00`, reload ready, clean stow, zero self-hit |
| Airborne stock bay release | `X02S_PROBE_AIRBORNE_LOADOUT=stock` | `client-20261204-231339-805.log` | `PAB-250` (`ammo 3->2`, `door=37.0°`) & `IRM-S2` (`ammo 2->1`, `door=110.0°`), zero self-hit |
| Parked weapons & fitted hitboxes | `X02S_PROBE_WEAPONS=1` | `client-20261204-221619-803.log` | EML deploy/stow, gun hatch, 14 fitted hitboxes (`18.19m × 22.00m` spread / `12.95m` folded), 85% armor |
| Carrier rear-elevator spawn | `X02S_PROBE_BASE=FleetCarrier1; X02S_PROBE_SPAWN_ONLY=1` | `client-20261204-221643-129.log` | `FleetCarrier1/hangar_R1` (`elevator_R`), zero overlaps, all 3 wheels settled |
| Maris stock menu availability | `X02S_PROBE_BASE=airbase_city; X02S_PROBE_MENU_ONLY=1` | `client-20261204-221704-496.log` | `X02S_Strike_Wyvern` selectable at `airbase_city` |
| Full Free Flight, cosmetics & respawn | `-Cosmetics` | `client-20261204-221751-624.log` | Parked F7/F8 checks, takeoff, gear cycling, auto high-speed fold & low-speed unfold, Agrapol landing, respawn |

## Packaging

[Package-Release.ps1](../tools/first-flight/Package-Release.ps1) bundles `BepInEx/plugins/X-02S Strike Wyvern_0.1.0.nobp`, `BepInEx/plugins/WyvernFlight.dll`, `INSTALL.txt`, `NOTICE.txt`, and `SHA256SUMS.txt` into a zip outside the Git checkout so no model-bearing archive ever enters Git.

## Manual Flight Sign-Off Checklist (Second Machine)

1. **Install & Startup**: Extract the archive into `<Nuclear Option>` alongside `BepInEx 5.4.23.6` x64 and `Blueprinter_2.1.2.dll`; confirm clean startup with no Blueprinter errors.
2. **Menu, Liveries & Ground Contact**: Select `X-02S Strike Wyvern` at Maris or Boscali; verify all 3 tires sit flush on pavement, test livery indices `0`–`3`, and confirm parked `F7` (canopy) and `F8` (wing/V-tail fold).
3. **Cockpit & Flight Handling**: Confirm unobstructed over-the-nose runway visibility, legible 3-screen MFD (`FLIGHT`, `tacScreen`, `X-02S SYSTEMS`), smooth high-speed auto wing fold (`>= 220 m/s`, gear up) and low-speed unfold (`<= 185 m/s`), and independent afterburner ring glow in daylight and dusk/NVG.
4. **Weapons & EML Combat**: Equip `EML Railgun (20 rounds)` in the `Forward Weapon Bay`, fire live rounds against air/ground targets, verify cyan tracer alignment, reload audio, dorsal gun hatch when switching to 27 mm cannon, and stock ventral/side bay doors.
5. **Carrier Operations**: Spawn on `FleetCarrier1` rear elevator, launch, deploy arresting hook (`HOOK DOWN` on MFD), and perform a carrier trap.
6. **Combat Damage, Ejection & Multiplayer**: Confirm visual wing/tail/nozzle hiding if parts are shot off, canopy jettison on ejection, and wing-fold/nozzle/livery sync on remote X-02S aircraft in multiplayer.

## Redistribution Gate

Before any public release, obtain verified written permission from BorisBC (and any other applicable rights holders) for the X-02S Strike Wyvern 3D model ([Sketchfab listing](https://sketchfab.com/3d-models/x-02s-strike-wyvern-2e0fc9ab03e44b30817d53ff9c3c2d21)). Until then, keep model-bearing archives restricted to private testing.
