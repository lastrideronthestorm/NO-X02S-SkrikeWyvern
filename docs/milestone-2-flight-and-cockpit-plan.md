# Milestone 2 Plan: Cockpit Usability & Speed-Driven Variable Geometry

Build on the verified `bdff45c` baseline (flyable X-02S with complete 20-pivot wing-fold animation, aligned gear contacts, and Maris selection) to make the aircraft comfortable from the pilot seat and give it its signature in-flight variable-geometry behavior from [x02s-design-spec.md](x02s-design-spec.md).

## Phase 1: Cockpit usability & HUD baseline

1. **Capture baseline views.** Run the current verified build in Free Flight and capture cockpit views parked, taxiing, and on final approach (forward plus left/right head turns).
2. **Audit against the stock Ifrit.** Check pilot eye height, windscreen/canopy glass clarity, over-the-nose runway visibility during taxi and approach, clipping into the seat or canopy frame, and stock HUD boresight/flight-path marker alignment.
3. **Apply minimal fixes in source.** Adjust `FitCockpit` camera offsets or `CreateCanopyMaterial` in [WyvernAircraftBuilder.cs](../tools/first-flight/Editor/WyvernAircraftBuilder.cs) only where reproducible issues are found.

## Phase 2: Speed-driven variable geometry & engine nozzles

1. **Airspeed-driven wing/V-tail folding.** In [WyvernFlightPlugin.cs](../tools/first-flight/Runtime/WyvernFlightPlugin.cs), keep **F8** for manual ground stowing while parked, and add automatic airspeed/Mach-based transitions in flight with hysteresis:
   - Spread wings, raised V-tails (±45°), and raised canard tips (±30°) at low speed / approach / gear down.
   - Smoothly fold wingtips (with leading-edge bay doors opening and closing), flatten V-tails and canards, and open intake pressure relief doors at high speed.
2. **Live engine nozzle animation.** Slice the showcase engine nozzle channels (`PortNozzleRing_136`, `StarNozzleRing_188`, and the 48 inner/outer nozzle blade/flap pivots, frames 0–80) into an independent clip and drive it from live engine throttle/afterburner output.
3. **Initial X-02S flight & stealth tuning.** Tune the Wyvern definition/parameters toward the [design specs](x02s-design-spec.md) (~16,800 kg reference mass, Mach 2.5 top speed, high agility traded against lighter armor and fuel capacity) and hook wing-fold state to aerodynamic drag and RCS reduction.

## Phase 3: Verification & regression

1. **Automated checks.** Extend [WyvernSinglePlayerProbe.cs](../tools/first-flight/Test/WyvernSinglePlayerProbe.cs) to verify:
   - Cockpit captures parked, taxiing, and on approach.
   - Automatic in-flight fold above threshold speed and unfold on approach, while live elevator deflections remain composed cleanly on the V-tails.
   - Nozzle animation response to throttle.
   - Full regression: Maris `airbase_city` menu preview, parked F7/F8 endpoints & reversals, taxi, takeoff, in-air gear cycle, Agrapol landing, and respawn.
2. **Manual Steam check.** Verify cockpit visibility, HUD alignment, high-speed wing/V-tail fold feel, and nozzle visuals in Free Flight.

## Verification evidence (`milestone-2-candidate`)

Private build and evidence in `%TEMP%\NO-X02S-toolchain-26327221\FirstFlight\milestone-2-candidate`:

- `X-02S Strike Wyvern_0.1.0.nobp` — `B6A970F216084F51368326500098AA55FCF7B6EB04C3363C840E260210844159`
- `WyvernFlight.dll` — `4E47C02A6C431B8D127C8647E300A36A4B37ED19EA8C8EBA0985C8AF1F087019`
- `WyvernSinglePlayerProbe.dll` — `47F0F1E5D4E7FE3E959F3276722C630382B946EB30D653BACB2E13346005B65F`

Verified checks:
- **Full automated cosmetics + flight + respawn** (`client-20261204-141835-024.log`, exit code 0): `658/658` patches, `Ready`, parked F7/F8 endpoints and reversals, live engine nozzle deflection (`WyvernNozzles`, 50 pivots), speed-driven auto high-speed wing/V-tail/canard fold at `220.1 m/s` (`probe-20261204-141835-024-highspeed-folded.png`), auto low-speed unfold at `185.0 m/s`, Agrapol landing, and respawn.
- **Polished cockpit view** (`client-20261204-142407-723.log`, `probe-20261204-142407-723-cockpit.png`, exit code 0): `helmetCamPoint` at `seat + (0, 0.96, 0.05)` with stock `tacScreen` lowered `0.10 m` — full HUD pitch ladder (`-10°` to `+10°`) and over-the-nose runway view clear of obstruction.

## Deferred to subsequent milestones

- **Milestone 3 — Carrier operations:** Carrier hangar registration, catapult launch, and arresting hook animation (`LandingHookDoor_83`, `landingHook_81`).
- **Milestone 4 — Weapons bays & loadouts:** Centerline ventral bay (`BarDoor1_250`–`BarDoor4_252`), retractable under-intake missile pylons (`PortOuterPylon_262`, `StarOuterPylon_259`, `PortCMDoor_273`, `StarCMDoor_271`), internal gun hatch (`GunHatch_85`), and EML railgun (`Railgun*`).
- **Milestone 5 — Custom cockpit instruments & multiplayer validation.**
