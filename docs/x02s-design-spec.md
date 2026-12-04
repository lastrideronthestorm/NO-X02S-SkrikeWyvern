# X-02S Strike Wyvern — Design Specifications & Mod Target Notes

Reference specifications from the [Ace Combat Wiki — X-02 Wyvern Design](https://acecombat.fandom.com/wiki/X-02_Wyvern#Design) to guide upcoming flight-model, stealth, carrier, and loadout milestones.

## Physical dimensions & current model fit

| Spec | Reference (Wiki) | Current Wyvern build |
| --- | --- | --- |
| Length | 21.84 m (71.65 ft) | 22.08 m |
| Wingspan (deployed) | 18.30 m (60.04 ft) | 18.27 m |
| Wingspan (stowed) | 11.54 m (37.86 ft) | 12.56 m |
| Height (deployed) | 4.36 m (14.30 ft) | ~4.49 m (gear extended) |
| Height (stowed) | 3.42 m (11.22 ft) | ~3.82 m (gear extended) |
| Weight | 16,800 kg (37,000 lb) | Stock Ifrit baseline (to be tuned) |
| Engines | 2× ERG-1000 (3D thrust vectoring) | Stock Ifrit baseline (to be tuned) |
| Combat radius | 1,050 km (650 mi) | Stock Ifrit baseline (to be tuned) |
| Top speed | Mach 2.5 (3,063 km/h; 1,903 mph; 1,654 kn) | Stock Ifrit baseline (to be tuned) |

## Design behavior targets for upcoming milestones

1. **Speed-driven variable geometry & stealth**
   - Forward-swept outer wingtips fold inward, V-tails (`PortElevon_52`, `StarElevon_49`) and canard tips (`PortCanardTip_54`, `StarCanardTip_57`) fold flat at high speed to reduce aerodynamic drag and radar cross-section (stealth), then unfold back to their neutral high-lift configuration as speed drops.
   - Keep manual ground stowing (e.g., parked/carrier deck) alongside future airspeed-driven transitions and drag/RCS adjustments.

2. **Flight performance & trade-offs**
   - Tune mass toward ~16,800 kg, propulsion toward twin 3D thrust-vectoring ERG-1000 engines, and top speed toward Mach 2.5.
   - Reflect the canonical trade-off: extreme agility and 3D TVC maneuverability balanced by lighter armor and reduced internal fuel capacity compared to heavier fighters.
   - Wire engine nozzle animation channels (`PortNozzleRing_136`, `StarNozzleRing_188`, and the 48 inner/outer nozzle petal channels) to throttle/afterburner and TVC.

3. **Carrier & airfield operations**
   - Support both standard airfields and aircraft carriers (carrier hangars, catapult/deck launch, and carrier recovery).
   - Wire the model's arresting hook animation (`LandingHookDoor_83`, `landingHook_81`) to tailhook/carrier recovery.

4. **Internal weapons bays & pylons**
   - **Centerline ventral weapons bay** (between the intakes): carries special weapons (air-to-air, air-to-surface, bomblet dispensers, or EML railgun) using the model's bay doors (`BarDoor1_250`–`BarDoor4_252`) and railgun bay (`Railgun*`).
   - **Under-intake retractable launchers**: launch standard missiles from downwards-retractable holders beneath each intake (`PortOuterPylon_262`, `StarOuterPylon_259`, `PortCMDoor_273`, `StarCMDoor_271`).
   - **Internal gun**: animate `GunHatch_85` with `Gun_87`.
