# Milestone 6 — Wyvern cockpit and afterburners

Make the X-02S recognizable from the pilot seat and from behind at full burner. Use the original Wyvern screenshots for proportions, sightlines, and exhaust appearance. Adapt the instruments to Nuclear Option’s HUD, tactical display, and aircraft state. Start from the verified Milestone 5 build at `227fabf`. [Baseline and regression evidence](milestone-5-hitboxes-and-eml-plan.md)

## 1. Establish the visual baseline

- Capture the current Wyvern cockpit at the default field of view with the seat centered, then capture the full panel and ordinary left and right head turns. Compare `IMG_9724.png` for the canopy arch, low instrument hood, and forward sightline, and `IMG_9723.jpeg` for the panel proportions and instrument grouping. Capture the rear and rear-quarter exhaust against `IMG_9726.jpeg`. Use the stock Ifrit in the same lighting to check how Nuclear Option transitions into and out of afterburner.
- Inspect the supplied model’s `Cockpit_26`, `dash.002_22`, and `dash.003_25` in Unity and identify the pilot-visible dash and its usable display surfaces. The dash material has a base-color texture and no assigned emissive texture. Check where the existing `helmetCamPoint` and `tacScreen` land relative to the panel before adjusting either. [Current cockpit fit](../tools/first-flight/Editor/WyvernAircraftBuilder.cs)
- Use the Block.1 addon as a secondary in-game reference for the canopy and pilot sightline. Its readme identifies the same cockpit as the standard X-02S. Use the ModDB skin template as a reference for exterior canopy-surround and nose finishes. The listings document an Ace Combat 7 `.pak` addon and a PSD/XCF skin template. Archive contents and reuse permissions for the Nuclear Option build have not been verified. [Block.1 readme](https://www.nexusmods.com/acecombat7skiesunknown/mods/2623?tab=docs) · [ModDB template](https://www.moddb.com/addons/x-02s-template)

## 2. Fit the cockpit and wire the instruments

1. **Fit the camera and panel together.** Start with the supplied canopy, dash, and pilot seat. Match the visible canopy arch and low panel silhouette at normal field of view. Choose the smallest changes to the eye point or dash placement that keep the runway visible during taxi and final approach. Check that the HUD remains aligned during camera movement and that usual head turns clear the frame and seat.
2. **Prototype the display layout.** Use a wide dark panel with subdued green backlighting and three instrument areas. Put flight and engine readings on the left, the stock tactical display in the center, and a Wyvern status display on the right. Verify that the tactical display fits within its bezel and the labels read at gameplay distance before detailing the panel.
3. **Connect live data.** Keep speed, altitude, flight-path and targeting cues on the stock HUD. Drive the status display from gear, wing-fold, and selected loadout state. Use existing game data for engine and flight readings where available. Author original instrument graphics and omit readouts with no reliable live data source. Check brightness in daylight and at night, and confirm that camera switching and respawn restore the displays.

## 3. Fit the two afterburners and remaining effects

1. **Use the rear reference for the burner shape.** Fit a recessed, segmented amber-orange ring to each nozzle throat. Keep the bright inner edge and nozzle petals readable from directly aft and from a rear quarter. Align any stock plume with the animated nozzle exit and tune its size and intensity with the ring in view.
2. **Drive each side independently.** Read the corresponding engine’s stock afterburner state for ignition and fade-out, and follow the animated nozzle transform. Verify idle, maximum dry power, afterburner, throttle reduction, and one engine off. Capture both daylight and dusk views and check for clipping or glow leaking through the airframe. [Existing nozzle animation](../tools/first-flight/Runtime/WyvernFlightPlugin.cs)
3. **Check the other stock attachment points.** Inspect navigation and strobe lights, landing lights, vortices and contrails, and the ejection seat. Correct displaced anchors. Where an attachment moves with gear or wing fold, verify it at both endpoints. Verify the ejection origin against the pilot seat in a separate run.

## 4. Sign off on one build

- **Cockpit and exhaust.** Save matched before-and-after views at the same field of view and lighting. The cockpit must preserve runway visibility, stock HUD alignment, and legible panel indications. Both afterburners must stay centered through nozzle movement, respond independently, and extinguish when their engines leave afterburner.
- **Airborne loadouts.** Extend the existing single-player probe with a separate in-flight EML check through the normal game input path. Verify one shot consumes one round, the muzzle and tracer effects originate at the deployed barrel, recoil is observable, and the firing aircraft takes no self-hit damage. Verify reload and stow. In a separate stock-loadout run, verify a representative internal-bay release and side-bay launch clear the doors and airframe. [Existing single-player probe](../tools/first-flight/Test/WyvernSinglePlayerProbe.cs)
- **Regression.** On the same `.nobp` and `WyvernFlight.dll` pair, rerun Blueprinter startup, Maris stock-menu availability, FleetCarrier1 rear-elevator spawn, and the full Free Flight run through taxi, takeoff, gear cycling, wing fold, landing, and respawn. Record bundle and DLL hashes, test logs, and matched captures in the private build folder. [Build and test procedure](first-flight-build.md)

Milestone 6 is complete when a single candidate passes the visual checks, airborne loadout checks, and baseline regressions with its evidence recorded.

## Reproduce the checks

The recessed live display and raised keys, knobs, and switches mount to the Wyvern's own dash and side consoles. For the private donor variant, pass `-Cockpit` to `Build-FirstFlight.ps1` with the prepared GLB containing `x02s_00_CP_Inst` and its embedded PNG. The builder extracts the two front-station control assemblies, retains their atlas UVs, and mounts them individually inside the original cockpit. Omitting the option gives the same playable layout with the generated hardware. The donor asset stays outside the repository.

Build the candidate with the standard private Blueprinter project. Run `Test-FirstFlight.ps1 -AutomatedFlight` separately for each probe setting and clear the setting between runs.

- `X02S_PROBE_PRESENTATION=1` captures the forward view, panel, and side views. In flight it checks dry power, full afterburner, left-engine shutdown, throttle cut, and a stock ejection. `X02S_PROBE_TIME_OF_DAY` sets the mission hour for a matched dusk or night run.
- `X02S_PROBE_AIRBORNE_LOADOUT=EML` fires through the stock pilot and weapon manager. It checks ammo, recoil, reload readiness, stow, and aircraft health. The EML uses the stock gun’s single-source audio path and a separate reload source.
- `X02S_PROBE_AIRBORNE_LOADOUT=stock` checks a PAB-250 internal release and an IRM-S2 side-bay launch. The stock logic reserves ammo before the release, so the probe follows the doors and looks for a separated projectile owned by the test aircraft.
- Use the existing menu and spawn probes for `airbase_city` and `FleetCarrier1`, then run `-Cosmetics` for the full flight and respawn check. [Build and test procedure](first-flight-build.md)

## Verification evidence (`milestone-6-final-signoff`)

Private build and matched captures in `%TEMP%\NO-X02S-toolchain-26327221\FirstFlight\milestone-6-final-signoff`:

- `X-02S Strike Wyvern_0.1.0.nobp` — `96F9DA7AFDE16EB5CC95D26081620E8271CEDF5AE33DD17C31BE7877F324DBBD` (`662/662` patches; `6` URP Lit presentation/canopy shaders rebound; `EncyclopediaLoader` loaded `X02S_EML_Railgun` and `X02S_Strike_Wyvern`)
- `WyvernFlight.dll` (`0.7.0`) — `CDA47BA67922B2AB1B5D4D8FFE8CB3D8E67CF477F3D94CDDFC9061C37592DF94`
- `WyvernSinglePlayerProbe.dll` — `A6ADE4CA5C3C51A7425D58A65124A9950501388BD1263B7A641C195A2863FD59`

Verified automated checks on the locked candidate (all `exit code 0`, zero spawn overlaps):
- **Daylight presentation (`X02S_PROBE_PRESENTATION=1`)** (`client-20261204-212927-439.log`): `Presentation verified: live control board, dry power, two burners, independent engine shutdown, throttle cut, and ejection from fitted seat.` Visually confirmed unobstructed X-02S glare shield and HUD projector glass, framed 3-display cockpit panel (`FLIGHT`, live `tacScreen`, `X-02S SYSTEMS`), and segmented amber-orange afterburner rings responding independently per engine.
- **Dusk/night presentation (`X02S_PROBE_PRESENTATION=1; X02S_PROBE_TIME_OF_DAY=18.75`)** (`client-20261204-212729-509.log`): verified night-vision burner rings, wingtip nav lights, nose-gear landing light, and single-engine burner shutdown on the same `.nobp`.
- **Airborne EML live-fire (`X02S_PROBE_AIRBORNE_LOADOUT=EML`)** (`client-20261204-213205-581.log`): `EML airborne release: ammo 20->19, door=91.1°, recoil=1.00, own-aircraft health intact`, followed by reload readiness and clean stow.
- **Airborne stock bay release (`X02S_PROBE_AIRBORNE_LOADOUT=stock`)** (`client-20261204-213534-617.log`): `PAB-250 airborne release: ammo 3->2, door=37.0°` and `IRM-S2 airborne release: ammo 2->1, door=110.0°`, own-aircraft health intact.
- **Parked weapons & hitboxes (`X02S_PROBE_WEAPONS=1`)** (`client-20261204-213710-611.log`): EML deploy/stow, gun hatch open, 14 fitted hitboxes, dynamic wingtip collider sync, and 85% armor tuning.
- **FleetCarrier1 rear-elevator spawn** (`client-20261204-213734-295.log`): spawned on `FleetCarrier1/hangar_R1` (`elevator_R`) with zero overlaps and all three wheels settled.
- **Maris `airbase_city` menu check** (`client-20261204-213755-316.log`): verified stock aircraft selection availability.
- **Full `-Cosmetics` flight & respawn** (`client-20261204-213941-263.log`): parked F7/F8 checks, takeoff, gear cycling, live nozzles, high-speed auto wing fold, low-speed unfold, Agrapol landing, and respawn.

