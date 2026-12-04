# Build and test the X-02S locally

## Maris aircraft selection

The Wyvern is registered in both `revetment1` and `hangar_med`. The original revetment-only registration worked on the automated route from `airstrip_city2`, but the BDF Maris menu used `airbase_city`, where the available medium hangars had no Wyvern entry. The fixed candidate passed the stock aircraft menu's availability check at `airbase_city`. The standard flight probe still defaults to `airstrip_city2` for its established taxi and takeoff route.

To repeat the menu check, set `X02S_PROBE_BASE=airbase_city` and `X02S_PROBE_MENU_ONLY=1` for a run of `Test-FirstFlight.ps1 -AutomatedFlight`. Look for `Stock aircraft selection verified` in the client log. Clear those overrides before running the flight or cosmetic probe.

Use Nuclear Option `0.34.6` on Steam build `26327221`, Unity `2022.3.62f2`, Blueprinter editor revision `e441cd74993fbeb87d2ec336a9bde8d788f1758e`, Blueprinter runtime `2.1.2`, and BepInEx `5.4.23.6` x64. The build script adds glTFast `6.15.1` to the private authoring project if needed.

Prepare a private Blueprinter project using the matching game assemblies and AssetRipper export. Import TextMesh Pro Essentials and use Blueprinter to build `_donotship` and refresh its stock reference index. The verified machine already has these files in `%TEMP%\NO-X02S-toolchain-26327221\Blueprinter-Editor`. The staged model is in the neighboring `WyvernInput` folder. [Blueprinter setup guide](https://github.com/nikkorap/NOBlueprinter-Editor/blob/e441cd74993fbeb87d2ec336a9bde8d788f1758e/GUIDE.md)

From the repository root, run the build in Windows PowerShell. Pass `-Unity` or `-Game` if those installations use different paths. Unity Hub must have an active editor license, and the private project must be closed in any other Unity instance.

```powershell
$toolchain = Join-Path $env:TEMP 'NO-X02S-toolchain-26327221'
$artifacts = Join-Path $toolchain 'FirstFlight/rebuild'
& .\tools\first-flight\Build-FirstFlight.ps1 `
    -Project (Join-Path $toolchain 'Blueprinter-Editor') `
    -Model (Join-Path $toolchain 'WyvernInput/X-02S_Strike_Wyvern.glb') `
    -Output $artifacts
```

The build produces `X-02S Strike Wyvern_0.1.0.nobp`, `WyvernFlight.dll`, and `unity-build.log`. Keep all three in the private work area. The runtime companion samples the gear clip by game gear state and applies the Ifrit's live hinge deflections to six Wyvern pivots. Install it with the bundle for flight tests. [Canopy and wingtip controls and checks](canopy-wingtip-plan.md)

The unit ID is `X02S_Strike_Wyvern`. It uses the Ifrit flight parameters, cockpit systems, audio, and stock HUD references. The builder fits three gear contacts, the pilot viewpoint, and the nose collider to the supplied model. It sizes the nose strut and tire contact areas for the fitted wheelbase and taxi load transfer. It keeps the other jointed Ifrit airframe hulls and gives the mirrored right gear a convex contact hull. The visuals use the model's embedded material maps and a transparent canopy material.

## Fresh client

Close Nuclear Option and run the test script with permissions to write to the game's `BepInEx/plugins` folder. The script checks the installed hashes, launches a fresh client, and removes its temporary files when the client exits. `-StartupOnly` closes the client after the startup check.

```powershell
& .\tools\first-flight\Test-FirstFlight.ps1 -Output $artifacts
```

Startup proof is the matching bundle hash, `BundleRegistry` load, completed patch count, hangar operation for the Wyvern, and Blueprinter `Ready`. The registered stock hangar key and object name are both `revetment1`. Maris Airport (`airstrip_city2`) offers the Wyvern in stock Free Flight. Taxi from the revetment to the runway before applying takeoff thrust. Confirm the Wyvern appears as its own choice, then spawn, taxi, take off, retract and extend the gear, land, and respawn. The client log captures selections and state reported by the game where available. The companion logs local-player spawns, weight on wheels, motion above taxi speed, liftoff, gear state, and a live control surface deflection. Record visibility and contact observations alongside those logs.

Run with `-AutomatedFlight` to repeat the probe in a fresh client. It loads stock Free Flight, requests a local aircraft through the stock airbase path, injects taxi controls, then uses the stock pilot controllers for runway routing, takeoff, and landing. The probe commands the gear cycle and requests a second spawn after recovery. This exercises the game's simulation and spawn APIs. A manual run also covers the player selection controls.

The probe defaults to the Wyvern and the first friendly base that offers it. Set `X02S_PROBE_BASE` to an airbase key or `X02S_PROBE_AIRCRAFT` to a stock aircraft key for controls. Set `X02S_PROBE_SPAWN_ONLY=1` to stop after recording spawn conditions or `X02S_PROBE_RESPAWN_ONLY=1` to exercise the landed exit and respawn from the first parking spot. The optional `X02S_PROBE_HANGAR` override requires an airbase key and temporarily assigns the selected aircraft to that hangar for same-marker comparisons. Clear these environment variables before returning to the default test.

Keep the model, AssetRipper export, game assemblies, `_donotship`, Unity-generated aircraft assets, and model-bearing outputs outside the checkout and public distribution.

## Spawn investigation on Steam build 26327221

All evidence paths below are relative to `%TEMP%\NO-X02S-toolchain-26327221\FirstFlight`.

- `client-20261203-180534-051.log` records a declined North Boscali spawn request before any aircraft was assigned. `client-20261203-180707-211.log` records an assigned Wyvern after selecting North Boscali `hangar_med`, the mirrored gear warning, a simulation pause, and a taxi timeout. Its cockpit capture is black, and the log omits the actual marker and impacts.
- `client-20261203-181405-985.log` lines 300–337 records the initial Maris `airstrip_city2`/`revetment1` staging choice and first wheel contact at 6.0 m/s. `probe-20261203-181405-985-cockpit.png` shows pavement, both engine-fire warnings, and pilot injury. The original log did not record the damage source.
- `client-20261203-182009-642.log` replays the same 649-patch bundle (`075A59816FE39901920F6445C6C2B41775996E823893EFBCCEDD68EA42FBAFCF`) at the actual Maris revetment. The spawn trace recorded 1.227 m root/forward fuselage overlap and 1.192 m root/rear fuselage overlap. Its first recorded contact delivered 31,873 N·s and 123.34 impact damage to the root before the floor and terrain impacts. `client-20261203-233914-455.log` also tracks the parts moved out of the root hierarchy. It records both gear bays hitting the forward fuselage and both engine nozzles hitting the rear fuselage in the first physics step, before the root and forward fuselage collided. The nozzle impacts explain the engine-fire warnings.
- `client-20261203-182305-564.log` spawns the stock CAS1 at the same Maris revetment and global marker (`-10360.7, 136.4, -6480.1`). All three tires settled on `floor`. `client-20261203-182108-757.log` and its cockpit capture show a healthy Ifrit at North Boscali. The game assigned that Ifrit `shelter1`.
- For the earlier North Boscali Wyvern, `client-20261203-181008-906.log` reports `airbase_boscali_north`/`hangar_med` as the staging choice. `probe-20261203-181008-906-cockpit.png` shows the damaged aircraft beside a hangar door with both engine-fire warnings and a heading near 245°. The log records a negative-scale BoxCollider warning on the right gear and omits impact telemetry and the assigned hangar instance. The exact 24,652,550-byte bundle was superseded.
- `client-20261203-232032-730.log` replays the archived Maris bundle with the same oversized airframe hulls at North Boscali's southwest-facing medium hangar (`-19508.2, 134.5, 32580.7`, heading 242.85°). At the first physics step, the rear fuselage hit both nozzles and the forward fuselage hit both gear bays. The left and right nozzle impact damage was 130.75 and 120.21, respectively. The replay reproduced internal impacts before any hangar or floor collision. `client-20261203-232159-594.log` uses the stock Ifrit at that exact hangar marker and reports three settled wheels, two intact engines, and no damaging contacts. The historical North Boscali capture is consistent with this location and failure, while the replay uses a different bundle hash.
- `stock-hulls\X-02S Strike Wyvern_0.1.0.nobp` (`6CDE5780010AC10C344F96DB05A1DE61DDFDC943E8E1FCED259C3767F6D34DFB`) restores the stock hulls around the fitted nose. `stock-hulls\client-20261203-231336-842.log` reports 658/658 patches, all three contacts on the Maris revetment floor, two intact engines, and a 4.0 m/s taxi. Its attempted departure from the spawn heading left the paved area and broke all three wheels. `stock-hulls\probe-20261203-231336-842-cockpit.png` shows the forward view and working HUD before taxi.
- `stock-hulls\client-20261203-231650-278.log` uses stock taxi routing at Maris. The nose wheel broke at the soft terrain boundary with only 0.322 m of compression against a 0.600 m limit. `stock-hulls\client-20261203-231905-113.log` records a nose hull strike on soft terrain during the K92 taxi. The Wyvern's main wheel contacts are farther aft than the Ifrit's. The next build scales the nose tire's contact area from 0.030 to 0.071 m² based on the resulting increase in nominal static load.

The game reparents independently simulated aircraft parts during initialization. The probe now retains the wheel and engine references from `Aircraft.Awake` and logs the hangar passed to the actual spawn call. Empty hierarchy queries and the pilot component's `playerControlled` flag are insufficient to establish damage. The healthy stock and rebuilt aircraft also showed `player controlled=False` while the local view or inputs worked.

## Fitted gear build

The private bundle is `fitted-gear\X-02S Strike Wyvern_0.1.0.nobp`, SHA-256 `F1BF8D83554755BA7938BBF2CCB6658D873D8C8554F82C68F65AB00DE9C57582`. Use its paired `fitted-gear\WyvernFlight.dll` and `fitted-gear\unity-build.log`.

`fitted-gear\client-20261203-232338-439.log` records 658/658 patches and Blueprinter Ready, three wheels and intact engines at the Maris revetment, taxi at 4.0 m/s, passage through the prior taxi failure point, and takeoff at 101.1 m/s and 21.1 m radar altitude. It reports both in-air gear locks. The sibling captures `probe-20261203-232338-439-takeoff.png`, `probe-20261203-232338-439-gear-up.png`, and `probe-20261203-232338-439-gear-down.png` show runway departure and the change between visible deployed wheels and retracted gear. Both main gears touched down at Agrapol (`airbase_mountains`) at 64.8 m/s and the nose gear followed. The stock pilot turned toward resupply and the probe timed out waiting for it to slow below 9 m/s. The next test keeps the stock approach and applies player brakes after all three wheels make contact, while the aircraft is still on the runway.

`fitted-gear\client-20261203-232841-165.log` verifies all three wheels and the braked stop at Agrapol. Calling `ReturnToInventory` directly left stale camera and HUD state when the probe requested the second aircraft. That run assigned aircraft 136 and settled its wheels, but the cockpit never initialized. `fitted-gear\client-20261203-233412-531.log` uses the stock landed exit command from a parked Wyvern. It recovers the old aircraft, assigns a new ID, and verifies the second cockpit, local pilot state, gear contacts, and engines.

### Completed first flight

`fitted-gear\client-20261203-233501-303.log` and `fitted-gear\bepinex-20261203-233501-303.log` record the successful end-to-end run. The process exited with code 0. The matching `WyvernFlight.dll` has SHA-256 `1C07A2CABFC6278C20D76E90182A1BED3BB4E9879D4C56DC06AB5D0B93F76078` and the test probe has SHA-256 `2799DDBF239B5D7374B12A32B988516DC827DF4C5EAF06BD1B68CC1F5D728AED`.

- The airbase API listed `X02S_Strike_Wyvern` separately. The game selected Maris `revetment1` from both spawn requests. Three wheels rested on the floor, engine health was full, taxi reached 4.0 m/s, and the takeoff check passed at 100.9 m/s and 21.2 m radar altitude.
- The game reached `LockedRetracted` and `LockedExtended` in the air. The pilot landed at Agrapol at 64.6 m/s, brought all three wheels onto the runway, and braked below 1 m/s. The stock exit command let the test recover unit 135 and spawn unit 137 with working cockpit, pilot state, engines, and three wheel contacts. No wheel-break or part-damage events were logged in this run.
- In the same folder, `probe-20261203-233501-303-cockpit.png`, `probe-20261203-233501-303-takeoff.png`, `probe-20261203-233501-303-gear-up.png`, `probe-20261203-233501-303-gear-down.png`, `probe-20261203-233501-303-touchdown.png`, `probe-20261203-233501-303-landed.png`, and `probe-20261203-233501-303-respawn.png` capture the forward HUD view, runway departure, both gear positions, runway contact, rollout, and the second cockpit. The probe drove local controls and stock pilot states. The captures show the rendered aircraft and HUD during that run.

`fitted-gear\client-20261203-233929-138.log` checks the rebuilt Wyvern at the same North Boscali medium hangar marker as the failing replay and Ifrit control. It shows three wheel contacts and full health on both engines, with no logged airframe impact at spawn. The probe enabled that hangar for this comparison. The bundle's normal registration is `revetment1`.

The test bundle, companion, probe, and matching generated Blueprinter cache entry were removed from the Steam installation. The private build directory retains the bundle, paired DLLs, build log, and test evidence.
