# Milestone 9: Drop-In Custom Texture Liveries & Test Prototype Template

Enable full PNG texture liveries loaded dynamically at runtime from `BepInEx\plugins\X02S_Strike_Wyvern\WyvernLiveries\` without rebuilding Unity (with `<BepInEx>\plugins\WyvernLiveries\` also supported as a fallback), and ship a 100% original procedural test livery (`1_Test_Prototype`) with labeled `A0..P15` UV coordinate cells to serve as a practical basis for painting more X-02S liveries.

## Changes

- **Runtime custom livery loader** ([WyvernLiveryLoader.cs](../tools/first-flight/Runtime/WyvernLiveryLoader.cs), [WyvernPresentation.cs](../tools/first-flight/Runtime/WyvernPresentation.cs), [WyvernFlightPlugin.cs](../tools/first-flight/Runtime/WyvernFlightPlugin.cs) `0.9.0`):
  - Scans `<BepInEx>\plugins\WyvernLiveries\` (fallback) and `<BepInEx>\plugins\X02S_Strike_Wyvern\WyvernLiveries\` (primary plugin-local folder) on startup, binding each subfolder to its `slotIndex` (`livery.json` or leading folder number).
  - Supports independent PNG texture overrides for all four exterior material sheets via `MaterialPropertyBlock.SetTexture("baseColorTexture", ...)`, preserving every PBR normal, metallic, roughness, AO, and formation slime-light map:
    - `ext1.png` -> `mat_Wyvern_ext1` (fuselage & canopy frame)
    - `ext2.png` -> `mat_Wyvern_ext2` (wings, canted V-tail, canards, flaps, gear, pylons)
    - `ext3.png` -> `mat_Wyvern_ext3` (EML railgun pod & auxiliary exterior)
    - `engine.png` -> `mat_Wyvern_Engine` (ERG-1000 nozzles & engine shrouds)
  - Supports optional per-sheet hex tint overrides (`ext1Tint`..`engineTint` in `livery.json`). Switching back to slot `0` (or any slot without a custom folder) clears custom textures and restores the default Sol 1 / Mihaly textures or built-in tint presets cleanly.
- **Procedural test livery generator** ([New-TestLivery.ps1](../tools/first-flight/New-TestLivery.ps1)):
  - Generates the `1_Test_Prototype` sample livery (`ext1.png`, `ext2.png`, `ext3.png`, `livery.json`, `README.txt`) procedurally with zero copyrighted model assets: dark navy-slate base, `A0..P15` UV coordinate grid, cyan fuselage (`EXT1`) accents, amber wing/V-tail (`EXT2`) accents, and yellow EML (`EXT3`) accents.
  - Optional `-ExportBaseFromProject <privateUnityProject>` exports local `ext1/2/3/engine` base textures into a private `_local_uv_reference` folder (enforcing outside-repo output) for authors who own the model locally and want to paint directly over its panel lines.
- **Test harness & release packager integration** ([Compile-FlightPlugin.ps1](../tools/first-flight/Compile-FlightPlugin.ps1), [Test-FirstFlight.ps1](../tools/first-flight/Test-FirstFlight.ps1), [Package-Release.ps1](../tools/first-flight/Package-Release.ps1), [WyvernSinglePlayerProbe.cs](../tools/first-flight/Test/WyvernSinglePlayerProbe.cs)):
  - Added `UnityEngine.ImageConversionModule.dll` reference for runtime PNG decoding.
  - Stages and cleans up `WyvernLiveries` automatically during automated probe runs.
  - Automatically bundles `BepInEx\plugins\X02S_Strike_Wyvern\` (including `meta.json`, `X-02S Strike Wyvern_0.1.0.nobp`, `WyvernFlight.dll`, and `WyvernLiveries\1_Test_Prototype\`) inside `X-02S_Strike_Wyvern_v0.9.0_private-test.zip`.
  - Extended `X02S_PROBE_DAMAGE_AND_LIVERY=1` to assert custom PNG texture binding on slot `1`, Night Ops tint on slot `2`, and clean default restoration on slot `0`.

## Creating New Liveries

1. Duplicate `BepInEx\plugins\X02S_Strike_Wyvern\WyvernLiveries\1_Test_Prototype\` to a new folder such as `2_My_Custom_Skin\`.
2. Edit `livery.json` and change `"slotIndex"` (e.g. `2`), `"name"`, and `"author"`.
3. Select slot `1` (`1_Test_Prototype`) in-game to read the `A0..P15` UV coordinates directly on the fuselage, wings, canards, V-tail, and railgun pod.
4. Paint your own `ext1.png` / `ext2.png` / `ext3.png` / `engine.png` (1024×1024 or 2048×2048 PNG) in Photoshop, GIMP, or Krita — omit any sheet you want to leave at default.
5. Restart *Nuclear Option* and select your slot in the aircraft customization menu (syncs across multiplayer via `NetworkLiveryKey.Index` for players who have the same livery pack installed).

## Verification evidence (`milestone-9-custom-liveries`)

Private build and captures in `%TEMP%\NO-X02S-toolchain-26327221\FirstFlight\milestone-9-custom-liveries`:

- `X-02S Strike Wyvern_0.1.0.nobp` — `BF8D69777FF2B3C09F410AD7620605A010D2BE30E7F926C60F16F8536723C392` (`662/662` patches; `7` URP Lit shaders rebound)
- `WyvernFlight.dll` (`0.9.0`) — `80E1D712DF85273830AE2EE06DB0ADAA8530DCB69C5D8660E41A88FF8AA82346`
- `WyvernSinglePlayerProbe.dll` — `6AC52E1179E914172CDFE82A25B03D4CC953875F1DE77CA053D5F74997CF61C2`

Verified automated checks (all `exit code 0`, zero spawn overlaps):
- **Subfolder layout (`BepInEx\plugins\X02S_Strike_Wyvern\` + `meta.json`), custom livery, damage, slime lights & canopy jettison (`X02S_PROBE_DAMAGE_AND_LIVERY=1`)** (`client-20261206-003355-699.log`): `Loaded custom X-02S livery slot 1: 'X-02S Test Prototype' (ext1=True, ext2=True, ext3=True, engine=False)`, `[BundleRegistry] Loaded x02s-strike-wyvern 0.1.0 from ...\BepInEx\plugins\X02S_Strike_Wyvern\X-02S Strike Wyvern_0.1.0.nobp`, custom PNG textures bound on slot 1, Night Ops tint verified on slot 2, clean default restoration on slot 0, detached `PortWingGroup_47` & `StarElevonROT_50`, MFD caution update, and canopy jettison.
- **Daylight presentation (`X02S_PROBE_PRESENTATION=1`)** (`client-20261205-004932-343.log`): verified live MFD, twin burners, single-engine shutdown, and ejection.
- **Weapons & hitboxes (`X02S_PROBE_WEAPONS=1`)**: EML, gun hatch, 14 fitted hitboxes, dynamic wingtip colliders, 85% armor.
- **FleetCarrier1 spawn** (`bepinex-20261205-005058-108.log`): `FleetCarrier1/hangar_R1` (`elevator_R`), zero overlaps.
- **Maris `airbase_city` menu check** (`client-20261205-005119-542.log`): stock selection verified.
