# X-02S first-flight milestone

Deliver a local X-02S Strike Wyvern bundle that a player can select, spawn, taxi, take off, cycle the gear on, land, and respawn in Nuclear Option single-player. Use the supplied Wyvern model and preserve its animated pivots. Treat custom loadouts, cockpit instrumentation, multiplayer, and release packaging as later milestones.

## Starting point

- The shared checkout already contains the Unity scaffold and pinned Blueprinter editor package. Preserve the existing working tree.
- The verified stack is Nuclear Option `0.34.6`, Steam build `26327221`, Unity `2022.3.62f2`, Blueprinter editor revision `e441cd74993fbeb87d2ec336a9bde8d788f1758e`, Blueprinter runtime `2.1.2`, and BepInEx `5.4.23.6` x64.
- The local work area is `%TEMP%/NO-X02S-toolchain-26327221`. Reuse the configured `Blueprinter-Editor` project and matching game cache if intact. `GameAssets-0.34.6` contains the AssetRipper export, `WyvernInput/X-02S_Strike_Wyvern.glb` is the unchanged source, and `WyvernModelImport` contains the separate glTFast `6.15.1` import proof. If the source staging copy is missing, recover it from the original user-supplied archive.
- The example bundle passed 20/20 runtime reference patches and reached `Ready`. The separate Wyvern import retained 182 meshes, 85,386 triangles, and the 7.833 s `Take 001` clip with 515 float curves. These checks cover authoring and model import.

## Implementation order

1. **Prepare the visuals.** Import the GLB into the local authoring project. Preserve pivots and test glTFast package compatibility with the imported game assemblies. Start around a root scale of 100 and verify nose-to-tail length, orientation, wheel contacts, and cockpit placement in Unity. Set up transparent canopy glass and visually check materials. The supplied diffuse/roughness PNGs have opaque alpha. Use verified metallic maps and a tunable smoothness value when roughness data is unavailable.
2. **Prepare the motion.** Derive independent clips from `Take 001` by selecting binding paths and rebasing time. Start with 1.67–3.33 s for the gear group, 5.83–6.67 s for the canopy, and 0–2.08 s for wingtips and winglets. Include the gear doors and hydraulics. Verify the poses at both ends, confirm retract and extend direction, and check that each clip affects only its intended transforms. Bind live control surfaces to flight input through the aircraft prefab.
3. **Build the aircraft.** Use the KR-67 Ifrit as the flight-system reference. The matching export locates it at `Assets/MonoBehaviour/Multirole1.asset` and `Assets/GameObject/Multirole1.prefab`. Create a distinct aircraft ID, definition, and prefab, with the Wyvern visual hierarchy. Verify its flight components, wheel contacts, colliders, gear state, pilot camera, and the stock references used for HUD and audio. Register it in a stock hangar via `OpAddAircraftToHangars`. Prioritize gear and live control surfaces for the first flight. Wire canopy and wingtip actions once the flight baseline passes.
4. **Build and load.** Validate the prefab references, build a local `.nobp`, and perform a fresh client launch with the exact bundle. Record the new ID, bundle path, and startup log. Confirm successful reference patching and that the hangar operation applies. Remove temporary test installs after verification.
5. **Fly and record.** Verify that the X-02S appears separately in the aircraft list. Spawn it, taxi, take off, extend and retract the gear, land, and respawn. Observe cockpit visibility, wheel contact, animation direction, and control response. If a test cannot be run, identify the missing evidence and record the precise blocker.

Keep original game exports, `_donotship`, generated game assemblies, and the supplied model and model-bearing outputs in the private local work area. Preserve reproducible project code and setup instructions in the shared checkout. Keep external publication out of scope until redistribution terms are verified.
