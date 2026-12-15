# NO-X02S-SkrikeWyvern

**Model & asset credits (this is an strictly non-commercial fan project)** —
- Exterior X-02S Strike Wyvern 3D model: **BorisBC** ([Original model listing](https://sketchfab.com/3d-models/x-02s-strike-wyvern-2e0fc9ab03e44b30817d53ff9c3c2d21)).
- X-02S Strike Wyvern original design and first-person cockpit reference assets: **Bandai Namco Entertainment / Project Aces** (*Ace Combat 7: Skies Unknown*). All models, textures, and IP remain the property of their respective owners.

**Redistribution and sale are explicitely forbidden, all original assets belong to their original owners.** This applies to the original mod contributions and to any model-bearing build, subject to the applicable rights holders’ terms. [Project license](LICENSE.md)

An **X-02S Strike Wyvern** playable aircraft mod for *Nuclear Option* (`0.34.6`, Steam build `26327221`), packaged as a Blueprinter bundle (`X-02S Strike Wyvern_0.1.0.nobp`) paired with its runtime companion plugin (`WyvernFlight.dll` `0.9.0`).

## Features

- **Variable-geometry airframe**: full 20-pivot wingtip, leading-edge bay door, canard-tip, canted V-tail, and intake pressure-relief fold animation. Automatically folds at `>= 220 m/s` with gear retracted (`-25%` RCS, `-15%` wing drag, outer wingtip hitboxes disabled) and unfolds `<= 185 m/s` or on gear extension. Manual parked toggle via `F7` (canopy) and `F8` (wings & V-tail).
- **Carrier & ground airbase operations**: registered in `revetment1`, `hangar_med`, `shelter1`, and `FleetCarrier1` rear elevators (`hangar_R1`–`R3`), with live `TailHook` arresting-hook deployment.
- **Playable EML Railgun & live weapons bays**: Mach 7 (`2380 m/s`) 20-round ventral EML Railgun option in the `Forward Weapon Bay` with cyan-blue tracers, recoil, stock railgun audio, ventral bay doors, retractable under-intake missile pylons, and dorsal 27 mm cannon hatch.
- **Fitted hitboxes & scaled-back armor**: 14 non-overlapping airframe hitboxes fitted within `8 cm` of the visual silhouette (`18.19 m × 22.00 m` spread, `12.95 m` folded) with `85%` airframe armor tolerances.
- **Cockpit MFD board, twin afterburners & visual FX**: 3-display cockpit panel (`FLIGHT`, live stock `tacScreen`, `X-02S SYSTEMS` with gear/wing/weapon/hook/caution status), independent ERG-1000 nozzles & segmented amber-orange afterburner rings, aligned wingtip nav/vortex anchors, nose landing light, strobe, and 5 formation slime-light strips.
- **Battle-damage visuals, canopy jettison & drop-in custom liveries**: hides detached visual wing, canard, V-tail, nozzle, broken gear strut, and jettisoned canopy assemblies. The Wyvern menu includes four built-in color tints (Sol 1 / Mihaly, Osea Low-Vis Tactical, Erusea Naval / Night Ops, and Arid Strike) and an editable base-texture template in slot 4. Custom PNG packs in `BepInEx\plugins\X02S_Strike_Wyvern\WyvernLiveries\` appear by their configured names and take precedence over a preset when assigned its slot. These presets tint the base textures; they are not separately painted skins.

## Installing a Private Test Build

1. Install [BepInEx `5.4.23.6` Windows x64](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.6) and [Blueprinter runtime `2.1.2`](https://github.com/nikkorap/NOBlueprinter-Releases/releases/tag/2.1.2) (`Blueprinter_2.1.2.dll` in `<Nuclear Option>\BepInEx\plugins\`).
2. Copy the `X02S_Strike_Wyvern\` folder (containing `meta.json`, `X-02S Strike Wyvern_0.1.0.nobp`, `WyvernFlight.dll`, and `WyvernLiveries\1_Test_Prototype\`) into `<Nuclear Option>\BepInEx\plugins\`, or extract the private test zip directly into `<Nuclear Option>\`.
3. Launch *Nuclear Option* `0.34.6` via Steam and select **X-02S Strike Wyvern** at Maris, Boscali, or the Fleet Carrier.

To package a private test archive from a verified local build (always written outside the Git checkout):

```powershell
& .\tools\first-flight\Package-Release.ps1 `
    -Source "$env:TEMP\NO-X02S-toolchain-26327221\FirstFlight\milestone-9-custom-liveries" `
    -Destination "$env:TEMP\NO-X02S-toolchain-26327221\FirstFlight\release\X-02S_Strike_Wyvern_v0.9.0_private-test.zip"
```

## Documentation & Milestone History

- [Design specifications](docs/x02s-design-spec.md) · [Build & test guide](docs/first-flight-build.md)
- [M1 First flight & canopy/wingtip](docs/first-flight-plan.md) · [M2 Cockpit, wing fold & nozzles](docs/milestone-2-flight-and-cockpit-plan.md) · [M3 Carrier & hook](docs/milestone-3-carrier-plan.md) · [M4 Weapons bays & EML](docs/milestone-4-weapons-plan.md) · [M5 Hitboxes & EML polish](docs/milestone-5-hitboxes-and-eml-plan.md) · [M6 Cockpit MFD & afterburners](docs/milestone-6-cockpit-and-afterburners-plan.md) · [M7 Battle damage, slime lights & liveries](docs/milestone-7-damage-and-liveries-plan.md) · [M8 Release readiness & sign-off checklist](docs/milestone-8-release-readiness.md) · [M9 Drop-in custom liveries & template](docs/milestone-9-custom-liveries.md)

## Toolchain

- Nuclear Option `0.34.6`, Steam build `26327221` (`3f729f837227`).
- Unity Editor `2022.3.62f2` (`7670c08855a9`), [Blueprinter Editor template `0.1.0`](https://github.com/nikkorap/NOBlueprinter-Editor/releases/tag/0.1.0), and [editor package revision `e441cd7`](https://github.com/nikkorap/NOBlueprinter-Editor/commit/e441cd74993fbeb87d2ec336a9bde8d788f1758e).
- [BepInEx `5.4.23.6` Windows x64](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.6), [Blueprinter runtime `2.1.2`](https://github.com/nikkorap/NOBlueprinter-Releases/releases/tag/2.1.2), and [AssetRipper `2.0.0`](https://github.com/AssetRipper/AssetRipper/releases/tag/2.0.0).

The game client loaded Aryx's MiG-15 `1.1.4` reference bundle, applied all 383 recorded patch locations, registered its aircraft definition, and reached Blueprinter's `Ready` state. This smoke test covered startup and asset references. Selectability and flight still need an in-game test. [Reference bundle release](https://github.com/Aryx3D/Aryx-MiG-15/releases/tag/1.14)

The end-to-end authoring smoke test imported the local game assemblies and placeholders in Unity, then built Blueprinter's bundled `myfirstmod` example as `X02S-Toolchain-Smoke-Test_0.0.1.nobp`. The Nuclear Option `0.34.6` client loaded that bundle, applied all 20 patch locations, applied its operations, and reached `Ready`. The example bundle was removed from the game after the test.

Open the repository root as a Unity project. The initial `Assets`, `Packages`, and `ProjectSettings` come from the Blueprinter template. [Template license](LICENSE-Blueprinter.txt)

On Windows, use a short local path for the AssetRipper export. Unity's Mono editor failed to read an existing `.meta` file at 260 characters. Mapping the export folder to a temporary drive let Blueprinter finish importing the placeholders.

## First X-02S build

1. Set up the authoring project from the local game assemblies and AssetRipper export. The bundled `myfirstmod` build and runtime load have been verified in a separate local project. [Blueprinter Editor guide](https://github.com/nikkorap/NOBlueprinter-Editor/blob/main/GUIDE.md)
2. Import the supplied hierarchy with local transforms intact. In the GLB's default pose, the conservative bounds are about 0.221 units nose-to-tail and 0.126 units tip-to-tip. A root scale of 100 gives a starting length of 22.1 m and span of 12.6 m. Verify dimensions and contact points against the imported prefab. Set the canopy glass up for transparency. The seven diffuse/roughness PNGs have fully opaque alpha channels. Use the separate grayscale metallic maps and tune smoothness in Unity if usable roughness maps are unavailable.
   - An isolated Unity `2022.3.62f2` import with glTFast `6.15.1` retained all 182 mesh instances, 85,386 triangles, and the 7.833-second `Take 001` animation. The imported clip has 515 float curves and targets all three main gear pivots, both wingtips, and the canopy. Material appearance still needs a visual check. [Unity glTFast](https://github.com/Unity-Technologies/com.unity.cloud.gltfast)
3. Separate gear, canopy, and wingtip tracks by node. Start the gear clip at 1.67 s to include the doors, which move before the main gear rotations at 1.88–3.33 s. The `NoseGearDoor3_192` track holds its final value through the end of the showcase. The canopy group spans 5.83–6.67 s. Include the winglets in the wingtip clip, whose group spans 0–2.08 s. Check the finished endpoints and bind the live control surfaces separately.
4. Use the KR-67 Ifrit as the starting reference for the aircraft definition and prefab. In the build `26327221` export, those assets are `Assets/MonoBehaviour/Multirole1.asset` and `Assets/GameObject/Multirole1.prefab`. Fit wheel contacts, colliders, and the pilot camera. Register the X-02S with `OpAddAircraftToHangars`, validate prefab references, and run the single-player flight test.

Keep `_donotship` and game exports local. Keep BorisBC's model and model-bearing bundles local until redistribution terms are verified. [Model listing](https://sketchfab.com/3d-models/x-02s-strike-wyvern-2e0fc9ab03e44b30817d53ff9c3c2d21)
