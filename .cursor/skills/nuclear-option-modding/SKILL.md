---
name: nuclear-option-modding
description: Builds and verifies Nuclear Option aircraft mods with Unity, Blueprinter, AssetRipper, and BepInEx. Use for aircraft definitions, animated models, hangar registration, and local .nobp builds.
disable-model-invocation: true
---

# Nuclear Option aircraft modding

1. Read the repository README and active milestone plan. Verify the Steam build, Unity editor, Blueprinter editor revision, Blueprinter runtime, and BepInEx version before changing a working toolchain.
2. Reuse the local game assemblies, AssetRipper export, and Blueprinter cache when their game build matches. Work in a short, private local project path. On Windows, an existing export entry can fail to open in Unity's Mono editor at 260 characters. Use a short export path or a temporary drive mapping.
3. Establish an authoring baseline by building Blueprinter's example and loading it in a fresh game client. Use `_donotship` placeholders for stock references and keep generated game files outside version control. Keep source models and model-bearing bundles local until redistribution permission is verified.
4. Import the supplied model with its transform hierarchy intact. Inspect dimensions, axes, materials, and named pivots in Unity. Slice showcase animations by binding path and time. Preserve endpoint poses, include dependent doors and hydraulics, and keep live control surfaces independent of gear and cosmetic clips.
5. Create a distinct aircraft definition and prefab. Use the selected stock aircraft to understand the required components and references. Fit the wheel contacts, collision geometry, and pilot camera to the imported model. Add the aircraft to an existing hangar through `OpAddAircraftToHangars` and run Blueprinter's reference validation.
6. Build a local `.nobp` and check a fresh client log for bundle registration, reference patching, operations, and the `Ready` state. Verify selection, spawn, taxi, takeoff, gear cycling, landing, and respawn in single-player. Record the exact game build, bundle path, and checks actually performed. Startup evidence verifies loading. Flight evidence comes from the in-game test.

For the current aircraft and acceptance criteria, read [the X-02S first-flight plan](../../../docs/first-flight-plan.md). For source import, prefab validation, and bundle build procedures, read the [Blueprinter Editor guide](https://github.com/nikkorap/NOBlueprinter-Editor/blob/main/GUIDE.md).
