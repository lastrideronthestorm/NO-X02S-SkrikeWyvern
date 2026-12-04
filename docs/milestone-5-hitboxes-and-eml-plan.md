# Milestone 5: Airframe Hitboxes, Armor Tuning & EML Polish

Fit all 14 airframe colliders to the X-02S Strike Wyvern silhouette (forward-swept wings, canards, canted V-tail, extended nose, and aft twin nozzles), sync outer-wingtip hitboxes dynamically with variable-geometry wing fold, scale armor tolerances per Ace Combat specifications, and align the EML railgun muzzle, tracer, and reload audio.

## Changes

- **14 fitted non-overlapping airframe hitboxes** ([WyvernAircraftBuilder.cs](../tools/first-flight/Editor/WyvernAircraftBuilder.cs)): replaced stock `Multirole1` colliders across `nose`, `wingRoot_L/R` (canards), `wing1_L/R`, `wing2_L/R`, `wingtip_L/R` (deployed forward-swept outer wings), `elevator_L/R` (canted V-tail), `nozzle_L/R` (extended twin ERG-1000 nozzles), and `tail` so the spread hitbox envelope (`18.19 m × 22.00 m`) matches the X-02S visual silhouette (`18.27 m × 22.08 m`) within `8 cm` with zero self-overlaps or hangar overlaps.
- **Dynamic outer-wingtip hitbox sync** ([WyvernFlightPlugin.cs](../tools/first-flight/Runtime/WyvernFlightPlugin.cs) `0.6.0`): enables `wingtip_L` and `wingtip_R` colliders when wings are spread (`wingtips.Position >= 0.35`) and disables them when folded (shrinking the hitbox span from `18.19 m` to `12.95 m`), guarding `UnitPart.detachedFromUnit` so destroyed wingtips are never re-enabled. Runs for all X-02S instances (local, AI, and remote multiplayer).
- **Scaled-back armor tolerances** ([WyvernAircraftBuilder.cs](../tools/first-flight/Editor/WyvernAircraftBuilder.cs)): scaled `ArmorProperties` (`pierceTolerance`, `blastTolerance`, `fireTolerance`) to `85%` of stock on 33 non-cockpit `UnitPart`s while keeping `cockpit` structural protection intact for landings and carrier traps.
- **EML Railgun barrel alignment & visual/audio polish** ([WyvernAircraftBuilder.cs](../tools/first-flight/Editor/WyvernAircraftBuilder.cs)): aligned `muzzle.localPosition` to `(0, -1.13, 1.95)` (10 cm clear of the deployed ventral railgun barrel tip), enabled cyan-blue Mach 7 tracers (`tracerColor = (0.25, 0.85, 1.0)`, `tracerRatio = 1`, `tracerSize = 2.5`), tuned `recoilImpulse = 3500`, and assigned `railgun_reload_PLACEHOLDER.ogg` to the `reloadSound` `AudioSource.clip`.
- **Hitbox inspection & automated probe assertions** ([WyvernFirstFlight.cs](../tools/first-flight/Editor/WyvernFirstFlight.cs), [WyvernSinglePlayerProbe.cs](../tools/first-flight/Test/WyvernSinglePlayerProbe.cs)): extended `Inspect()` to report all stock colliders, visual regions, and deployed railgun bounds; extended `X02S_PROBE_WEAPONS=1` to assert spread/folded collider envelopes, dynamic `wingtip_L/R` collider toggling, and `ArmorProperties` scaling.

## Verification evidence (`milestone-5-hitboxes`)

Private build and evidence in `%TEMP%\NO-X02S-toolchain-26327221\FirstFlight\milestone-5-hitboxes`:

- `X-02S Strike Wyvern_0.1.0.nobp` — `62058AADEAACDFE2EAB77B457409721AA2E5C6F8BB835B3B801D367F1F0506A4` (`658/658` patches; `EncyclopediaLoader` loaded `X02S_EML_Railgun` and `X02S_Strike_Wyvern`)
- `WyvernFlight.dll` — `5AD3759AD382D6BC5ABB4B00143F694270C7E2FD239A8EFD2D1881B35EEE2BDC`
- `WyvernSinglePlayerProbe.dll` — `D43DAB28ADBA101F1EE0C82B11115263A67C45DDB894369F73408EAEC087846A`

Verified automated checks (all `exit code 0`, zero spawn overlaps):
- **Weapons & Hitbox probe (`X02S_PROBE_WEAPONS=1`)** (`client-20261204-170231-826.log`): `Weapons verified: EML equipped (ammo=20), deployed (door=90.0 deg), gun hatch opened (85.1 deg), railgun stowed.` and `Hitboxes verified: spread=18.19m x 22.00m, folded span=12.95m, armor pierceTol wing1_L=4.3/cockpit=10.0.`
- **FleetCarrier1 spawn** (`client-20261204-170317-637.log`): selected and spawned `X02S_Strike_Wyvern` on `FleetCarrier1/hangar_R1` (`elevator_R`) with zero overlaps and all three wheels settled.
- **Full cosmetics, high-speed fold, nozzles, flight & respawn** (`client-20261204-170404-247.log`): parked F7/F8 endpoints & reversals, live nozzles, auto high-speed wing/V-tail fold, auto low-speed unfold, Agrapol landing, and respawn.
