# Milestone 7: Battle-Damage Visuals, Canopy Jettison, Slime Lights & Liveries

Synchronize the X-02S Strike Wyvern visual hierarchy with combat part detachment, landing-gear breaks, and ejection canopy jettison; activate the 5 Ace Combat formation slime-light strips; wire multiplayer-synced alternate liveries to `NetworkLiveryKey.Index`; and display live arresting-hook and combat-caution status on the right cockpit MFD.

## Changes

- **Battle-damage & canopy-jettison visuals** ([WyvernDamageVisuals.cs](../tools/first-flight/Runtime/WyvernDamageVisuals.cs), [WyvernFlightPlugin.cs](../tools/first-flight/Runtime/WyvernFlightPlugin.cs) `0.8.0`):
  - Maps detachable stock `UnitPart`s to their exact X-02S visual subtrees (`wingtip_L/R` & `wing2_L/R` -> `PortWingGroup_47` / `StarWingGroup_75`, `wing1_L/R` -> inner flaps + leading-edge bay doors + outer wing, `wingRoot_L/R` -> `PortCanardGroup_55` / `StarCanardGroup_58`, `elevator_L/R` -> `PortElevonROT_53` / `StarElevonROT_50`, `nozzle_L/R` -> `PortEngineGroup_139` / `StarEngineGroup_191`) via `UnitPart.onPartDetached` plus a `LateUpdate` fallback check.
  - Subscribes to `LandingGear.onGearBreak` to hide broken visual gear struts (`NoseGearMain_214`, `PortGearMain_232`, `StarGearMain_222`).
  - Hooks `Aircraft.RpcJettisonCanopy` and `Aircraft.onEject` / `HasEjected()` to blow off `Canopy_18` cleanly on ejection while keeping the windscreen intact.
- **Formation slime lights** ([WyvernPresentationBuilder.cs](../tools/first-flight/Editor/WyvernPresentationBuilder.cs), [WyvernPresentation.cs](../tools/first-flight/Runtime/WyvernPresentation.cs)):
  - Rebound all 5 `*SlimeLight_mat_sevtf_glow*` strips (fuselage sides, V-tail elevons, and forward-swept wingtips) to a URP Lit emissive material (`WyvernSlimeLight`), driven ON/OFF dynamically by `NavLights`.
- **Multiplayer-synced alternate liveries** ([WyvernPresentation.cs](../tools/first-flight/Runtime/WyvernPresentation.cs)):
  - Reads `Aircraft.NetworkLiveryKey.Index` and applies per-instance exterior `baseColorFactor` tints via `MaterialPropertyBlock` across `mat_Wyvern_ext1` / `mat_Wyvern_ext2`: `0` Sol 1 / Mihaly default, `1` Osea Low-Vis Tactical, `2` Erusea Naval / Night Ops, `3` Arid Strike.
- **Live MFD hook & caution status** ([WyvernPresentation.cs](../tools/first-flight/Runtime/WyvernPresentation.cs)):
  - Updated the right `X-02S SYSTEMS` MFD to show `GEAR`, `WING`, `SEL` with live ammo count, `HOOK` (`UP` / `DOWN`), and `STAT` (`NOMINAL`, `ENG L FAIL`, `ENG R FAIL`, `DUAL ENG`, `WING DMG`, `CANARD DMG`, `TAIL DMG`, `GEAR DMG`, or `EJECTED`).
- **Automated Milestone 7 probe** ([WyvernSinglePlayerProbe.cs](../tools/first-flight/Test/WyvernSinglePlayerProbe.cs), [Test-FirstFlight.ps1](../tools/first-flight/Test-FirstFlight.ps1)):
  - Added `X02S_PROBE_DAMAGE_AND_LIVERY=1` to assert all 5 formation slime lights, `NetworkLiveryKey` tint switching & restoration, `wingtip_L` + `elevator_R` visual detachment hiding, MFD caution transitions, and ejection canopy jettison.

## Verification evidence (`milestone-7-damage-liveries`)

Private build and captures in `%TEMP%\NO-X02S-toolchain-26327221\FirstFlight\milestone-7-damage-liveries`:

- `X-02S Strike Wyvern_0.1.0.nobp` — `BF8D69777FF2B3C09F410AD7620605A010D2BE30E7F926C60F16F8536723C392` (`662/662` patches; `7` URP Lit shaders rebound; `EncyclopediaLoader` loaded `X02S_EML_Railgun` and `X02S_Strike_Wyvern`)
- `WyvernFlight.dll` (`0.8.0`) — `78F0223974C1CC1E4FA372B1F2ECABB2BA4F3AB91D5ACBD4EA7CEA66FBF260D4`
- `WyvernSinglePlayerProbe.dll` — `1AF77CBB32793BF9948170C760B827B093BF5B4B04ADD2A4274DDF26D2BB1996`

Verified automated checks on the locked candidate (all `exit code 0`, zero spawn overlaps):
- **Damage, canopy jettison, slime lights & livery (`X02S_PROBE_DAMAGE_AND_LIVERY=1`)** (`client-20261204-221236-673.log`): `Damage and livery verified: slime lights=5, night-ops tint=0.44, detached PortWingGroup_47 & StarElevonROT_50, MFD status updated, canopy jettisoned.` Visually verified in `control-board.png`, `livery-night-ops.png`, `battle-damage.png`, and `canopy-jettison.png`.
- **Daylight presentation (`X02S_PROBE_PRESENTATION=1`)** (`client-20261204-221517-801.log`): live 6-line MFD board, dry power, twin burners, independent engine shutdown, throttle cut, and fitted-seat ejection.
- **Weapons & hitboxes (`X02S_PROBE_WEAPONS=1`)** (`client-20261204-221619-803.log`): EML deploy/stow, gun hatch, 14 fitted hitboxes, dynamic wingtip colliders, and 85% armor tuning.
- **FleetCarrier1 rear-elevator spawn** (`client-20261204-221643-129.log`): `hangar_R1` (`elevator_R`), zero overlaps, all three wheels settled.
- **Maris `airbase_city` menu check** (`client-20261204-221704-496.log`): stock aircraft selection verified.
- **Full `-Cosmetics` flight & respawn** (`client-20261204-221751-624.log`): parked F7/F8 checks, takeoff, gear cycling, live nozzles, high-speed auto wing fold, low-speed unfold, Agrapol landing, and respawn.
