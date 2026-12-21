# X-02S Strike Wyvern for Nuclear Option

This mod adds the X-02S Strike Wyvern from *Ace Combat 7: Skies Unknown* as a playable aircraft in *Nuclear Option*.

<img width="1694" height="854" alt="Captura de pantalla 2026-12-15 145333" src="https://github.com/user-attachments/assets/c5d9ce3f-8a90-48f2-ab2a-39e071b532e0" />

## Requirements

- Nuclear Option 0.35 (Steam build 27462665)
- BepInEx 5.4.23.6 (Windows x64)
- Blueprinter Runtime 2.2.1

## Installation

1. Extract BepInEx into the game folder. Launch the game once, then close it so BepInEx can create its folders.
2. Move older Blueprinter DLLs outside the plugins folder. Place [Blueprinter_2.2.1.dll](https://github.com/nikkorap/NOBlueprinter-Releases/releases/tag/2.2.1) in `BepInEx\plugins\`.
3. Move any earlier Wyvern folder outside BepInEx. Extract the release ZIP into `BepInEx\plugins\` so the `X02S_Strike_Wyvern` folder sits directly inside it. Copy any personal music and liveries from your backup.
4. Check that `BepInEx\plugins\X02S_Strike_Wyvern\` contains `WyvernFlight.dll` and the `WyvernLiveries` folder. The aircraft bundle is embedded in the DLL. Launch the game through Steam.

## Source and assets

The [runtime source](tools/first-flight/Runtime) includes [WyvernVault.cs](tools/first-flight/Runtime/WyvernVault.cs) and [WyvernProtectedBundle.cs](tools/first-flight/Runtime/WyvernProtectedBundle.cs). The mod checks and decrypts the packaged aircraft in memory. It skips Blueprinter’s disk cache only for its own embedded bundle. The loader works offline, so this protection can deter casual copying but cannot prevent extraction.

The original models, textures and private packaging tools are excluded from the repository. The source alone cannot recreate the release assets.

## Credits

**Boris Chung (BorisBC)** gave permission to use his [exterior model](https://sketchfab.com/3d-models/x-02s-strike-wyvern-2e0fc9ab03e44b30817d53ff9c3c2d21) **in this mod**, sale or redistribution is prohibited, support his work trough the link. The original X-02S design and cockpit assets are credited to **Bandai Namco Entertainment / Project Aces**.

**HUD damage-UI, Some internal parts** were made in part using AI.

This is a non-commercial fan project. All assets belong to their respective owners. Redistribution and sale are prohibited. [Project license](LICENSE.md)

## AI disclosure

AI was used to help write the mod’s code. None of the models, textures were AI-generated. All assets belong to their respective owners, as noted in the credits above.
