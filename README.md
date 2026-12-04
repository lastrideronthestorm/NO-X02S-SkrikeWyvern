# NO-X02S-SkrikeWyvern

**Model credit** — BorisBC created the X-02S Strike Wyvern model used by this project. [Original model listing](https://sketchfab.com/3d-models/x-02s-strike-wyvern-2e0fc9ab03e44b30817d53ff9c3c2d21)

**Redistribution and sale require permission.** This applies to the original mod contributions and to any model-bearing build, subject to the applicable rights holders’ terms. [Project license](LICENSE.md)

An X-02S Strike Wyvern aircraft mod for Nuclear Option. The first-flight prototype passed stock Free Flight on version `0.34.6`. The test verified separate aircraft selection, spawn, taxi, takeoff, in-air gear cycling, landing, and respawn. The local prototype uses a `.nobp` and its paired `WyvernFlight.dll`. [Build and flight-test notes](docs/first-flight-build.md)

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
