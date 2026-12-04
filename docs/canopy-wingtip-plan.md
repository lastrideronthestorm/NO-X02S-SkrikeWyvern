# Canopy and wingtip controls

Add independent pilot controls for the existing canopy and folding wingtip clips. Preserve the verified first-flight bundle as the baseline. Keep the new controls local to the player's Wyvern and keep wingtip movement visual for this milestone.

## Development

1. Reuse the authored clips and follow the runtime companion's existing aircraft binding lifecycle. Provide two configurable, documented bindings with distinct defaults. Check stock input conflicts and suppress commands when the player lacks control or is interacting with menus.
2. Spawn with canopy closed and wingtips spread. Allow toggles while stationary on the ground in single-player. Preserve the current clip position when reversing a transition. Reset state when the player changes aircraft or respawns. Keep gear and live hinge sampling independent.
3. Build the modified bundle and companion into a new private output folder. Preserve the tested baseline, keep model-bearing files out of Git, and document controls and test commands.

## Verification

1. In a fresh stock Free Flight session, confirm the exact candidate loads, Blueprinter reaches Ready, and the Wyvern spawns undamaged.
2. Verify both directions and endpoint poses for each control, intermediate reversal, and independence from the other control, gear, and live hinges. Check that commands are ignored while airborne and outside the active Wyvern. Confirm respawn restores the default poses.
3. Repeat taxi, takeoff, gear cycling, landing, and respawn against the candidate. Record the candidate hash, client log, and captures where available. Label any checks that lack direct evidence.
4. The parent agent independently tests the candidate. If it finds defects, send Sol High the smallest reproducible cases, expected behavior, and evidence. Retest any fixes.

## Controls

In stock single-player Free Flight, spawn the X-02S at Maris Airport (`airstrip_city2`). Start with the canopy closed and the wingtips spread. Stop with the gear locked down and all three wheels supporting the aircraft. The controls accept commands below 0.5 m/s with the local pilot in control and flight input active.

- **F7** opens or closes the canopy in about 0.83 seconds.
- **F8** folds or spreads both wingtips in about 2.08 seconds.
- Press the same key during travel to reverse from the current pose. Each accepted transition targets its own endpoint. The wingtips are visual.

Stock keyboard maps on Steam build `26327221` leave F7 and F8 free. To change the bindings, close the client and edit `BepInEx/config/local.x02s.wyvern.flight.cfg` under `[Controls]`. Set `Canopy` and `Wingtips` to distinct Unity `KeyCode` names. Use `None` to disable either key. Two identical assigned keys disable both controls until the configuration is corrected.

## Repeat the checks in Free Flight

From the repository root, run these commands in Windows PowerShell. Use the candidate folder with matching bundle and DLL. Close the current game before each run.

```powershell
$toolchain = Join-Path $env:TEMP 'NO-X02S-toolchain-26327221'
$candidate = Join-Path $toolchain 'FirstFlight/canopy-wingtips-parked-departure'
& .\tools\first-flight\Test-FirstFlight.ps1 -Output $candidate -Cosmetics
& .\tools\first-flight\Test-FirstFlight.ps1 -Output $candidate
```

The first command launches the stock mission and invokes the same runtime command handler as the keyboard. Keep the game window focused while it runs. It checks both endpoints, intermediate reversal, independent pivot motion, and rejection with the pause menu or map open before releasing the brakes at Maris. It follows the first-flight route and checks taxi rejection, the stock gear cycle, airborne rejection with a player pilot, and default poses after landing. It recovers and respawns after both parts finish in their alternate poses. Look for `Parked cosmetics verified before taxi` and `Cosmetics probe passed` in the dated client log.

The second command launches a fresh client for keyboard and visual checks. In Free Flight, select the Wyvern at Maris and switch to an external camera for a clear view of the canopy and both wingtips.

1. Tap F7 twice, with time to settle between taps. Repeat with F8. Then tap each key twice in quick succession to reverse in mid-travel. Fold the tips while the canopy is open and close the canopy while the tips stay folded.
2. Press both keys while paused, with chat or the map open, while rolling, and in flight. Verify the poses hold. Use the gear control and move the flight controls to check the wheel and hinge visuals.
3. Stop on friendly pavement, open the canopy and fold the wingtips, then use the stock landed exit and respawn. The new aircraft starts closed and spread. Spawn a stock aircraft and repeat the key presses to check that they have no Wyvern effect.
4. To exercise configuration, change one key to another unused key and relaunch. Verify the new key works and the original no longer toggles that control.

For the build command and pinned toolchain, use the [first-flight build notes](first-flight-build.md) with `$candidate` as the output path.

## Parked departure regression

Evidence paths are relative to `%TEMP%\NO-X02S-toolchain-26327221\FirstFlight`.

- `parent-parked-004129466/client-20261204-004129-613.log` records the original candidate completing the parked commands and reaching a 4.0 m/s taxi. The nose wheel broke at 0.692 m compression against its 0.600 m limit on the turn out of the Maris revetment.
- `parked-dwell-004322669/client-20261204-004322-748.log` uses the same candidate and brake, throttle, menu, and wait sequence with zero cosmetic commands. It held position at 0.000 m/s for 10.866 simulation seconds. The nose wheel broke at 0.693 m in the same place, within 0.1 m of the original reproduction.
- `fitted-gear-dwell-004434827/client-20261204-004434-899.log` reproduces the break at 0.698 m on the older fitted-gear bundle and companion. The wheel trace shows the stock taxi route taking the nose wheel onto `terrain2_tile149` before the wheel returns to `airstrip_city2`. The nose was loaded to 0.307 m while parked. Before the break the soft shoulder allowed the cast point to approach within 0.014 m of the surface. When the stock contact switched back to pavement, ground depth reset to zero and the strut exceeded its compression limit.
- `canopy-wingtips-parked-fix/parked-trajectory/client-20261204-004900-594.log` records the spring and damper trial. The nose compression was 0.411 m at the sampled pavement re-entry and the nose gear stayed intact. The aircraft rolled to about 4.9 degrees with the port main on the shoulder and the starboard main unloaded. The stock AI braked and disembarked later in taxi. The stock taxi controller checks whether the cockpit's lateral axis has a vertical component greater than 0.05, about 2.9 degrees of roll on level ground, on its periodic disembark check.
- `main-tire-load-prototype/client-20261204-005050-862.log` records the contact-area trial. With the main tire areas set to 0.073 m², the probe sampled 0.389 m peak nose compression and 3.89 degrees peak roll through the turn. The stock pilot completed taxi, takeoff, the gear cycle, landing at Agrapol, and the probe verified respawn.

The parked dwell moves the taxi handoff past the stock eight-second post-spawn interval that adds braking. The resulting turn exposed the fitted gear to the Maris pavement edge. The fitted wheelbase puts about 2.35 times the stock nominal load on the nose. The builder applies that load ratio to the nose spring and damper as well as the tire contact area. Both main tire contact areas are sized for the aft load during weight transfer across a shoulder. The final nose spring is 705,944 N/m, the damper is 70,594 N·s/m, and each main tire contact area is 0.073 m². The nose has 0.700 m of suspension travel and a 0.600 m break limit. Both departure probes use the stock taxi controller.

## Private candidate and verification

The bundle, companion, probe, Unity build log, client logs, loader logs, and captures are in `%TEMP%\NO-X02S-toolchain-26327221\FirstFlight\canopy-wingtips-parked-departure`. See `SHA256SUMS.txt` in that folder for the evidence checksums.

- `X-02S Strike Wyvern_0.1.0.nobp` — `2E8496B7CEA58B81082C1D0B84F8A8CBD85247FE7E6E17FD91320A16282131C6`
- `WyvernFlight.dll` — `AE33BEC4755101976EFA4D5941339D32DDFC21CB9975E3B118227461F4E4C6C5`
- `WyvernSinglePlayerProbe.dll` — `5D0CF03E5F52C811797CAEB31B15121225788819C3988BED747A6CE4D0FEED0F`

`unity-build.log` records the fitted gear, three independent animation clips, and six stock control hinge connections. `client-20261204-005448-105.log` records Blueprinter Ready with 658/658 patches and a healthy spawn at Maris. The probe exercised and reversed both parked controls with the brakes held before taxi, then verified 4.0 m/s taxi, takeoff at 100.2 m/s, both in-air gear locks, a three-wheel stop at Agrapol, and respawn from unit 135 to 137 with default canopy and wingtip poses. The rolling, airborne, pause-menu, and map gates passed. The client exited with code 0. The matching loader log and seven captures use the same timestamp.

Physical F7/F8 input, custom remapping, and visual inspection of the parked canopy and wingtip poses remain manual checks. The automated probe calls the command handler and verifies pivot motion directly.

A separate parent retest verified the patched bundle and companion hashes, then reran the parked checks before taxi in stock Free Flight. The Wyvern passed both reversals and menu gates, crossed the prior wheel-failure segment, took off at 100.0 m/s, completed both gear locks, touched down at 64.4 m/s, and respawned with default cosmetic poses. The probe exited with code 0. Its log is `FirstFlight/independent-cosmetics-20261204-091958/client-20261204-091959-069.log` under the private toolchain directory.

## Full wing-fold animation candidate

The `WyvernWingtips` clip (frames 0–50 of `Take 001`, 2.083 s, 80 curves across 20 pivots) now includes all variable-geometry parts alongside the wingtips and winglet slot lips:

- Leading-edge wingtip bay doors (`PortLeadingEdgeTop_36`, `PortLeadingEdgeBtm_37`, `StarLeadingEdgeTop_64`, `StarLeadingEdgeBtm_65`): open ±15° during frames 0–10, stay open while the wingtips sweep (frames 10–40), and close flush at frames 40–50.
- Folding canard tips (`PortCanardTip_54`, `StarCanardTip_57`): transition between 0° (folded) and ±30° (spread) during frames 15–30.
- Folding V-tail stabilizers (`PortElevon_52`, `StarElevon_49`): transition between 0° (folded) and ±45° V-tail (spread) during frames 15–30, composed at runtime with live stock `elevatorHinge_L`/`elevatorHinge_R` deflections.
- Intake pressure relief doors (`PortPressureReliefDoor_77`, `StarPressureReliefDoor_79`): transition during frames 0–15 and sit flush in the default spread pose.

- Landing-gear contact alignment: `castPoint.y` is set to `bounds.min.y + suspensionTravel` for all three gears and `spawnOffset.y` is computed from the leveled tire contact height (`2.254 m`), eliminating the floating gap in the aircraft selection preview and on the ground.

The private build and evidence are in `%TEMP%\NO-X02S-toolchain-26327221\FirstFlight\wing-fold-gear-contact`:

- `X-02S Strike Wyvern_0.1.0.nobp` — `61D7EF2A8E03D92695463D5388C43E8B6B68FB54E0778665C3D3BA0E484C3F56`
- `WyvernFlight.dll` — `D8B1248D766955415B910DFD4608E1F085BF3ED50445D0376C09FD3B7BED83A2`
- `WyvernSinglePlayerProbe.dll` — `E77030214F51C30A4741B5D75346CC4A56423673F721DA0DB7D3DEE188073BB4`

`client-20261204-134608-756.log` and `probe-20261204-134608-756-aircraft-selection.png` verify Maris `airbase_city` selection and flush tire contact in the menu preview. `client-20261204-134701-806.log` (exit code 0) verifies 658/658 patches, Blueprinter Ready, parked endpoints, mid-fold leading-edge bay door opening and endpoint closing, canard/V-tail/intake door travel, mid-transition reversals, menu/map/rolling/airborne rejection, taxi, takeoff, in-air gear cycle, landing at Agrapol, and respawn from unit 135 to 137 with default poses restored.

## Independent first-flight retest

`FirstFlight/first-flight-retest-20261204-091409` contains the exact same bundle, companion, and probe with `SHA256SUMS.txt`. The fresh client applied 658/658 patches, registered the Wyvern, applied its ops, and reached `Ready`. Local evidence: `FirstFlight/first-flight-retest-20261204-091409/client-20261204-091409-610.log`.

The stock Free Flight probe selected the distinct Wyvern at Maris, spawned with all three wheels and both engines healthy, taxied at 4.0 m/s, and took off at 100.2 m/s. It verified `LockedRetracted` and `LockedExtended` in flight. The aircraft touched down at Agrapol at 65.1 m/s, rolled on all three wheels, and braked to 1.0 m/s. The game replaced aircraft 135 with aircraft 137 and restored all three wheel contacts and both engines. The test exited with code 0. The temporary plugin files and matching Blueprinter cache entry were removed. Local evidence: `FirstFlight/first-flight-retest-20261204-091409/bepinex-20261204-091409-610.log`.
