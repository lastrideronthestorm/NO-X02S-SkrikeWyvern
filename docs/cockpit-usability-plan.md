# Next milestone: cockpit usability

Make the Wyvern usable from the pilot seat in stock Free Flight. Preserve the verified flight and gear behavior. Use the stock HUD for this milestone and defer custom instruments.

## 1. Close out canopy and wingtip verification

- At Maris, test the physical F7 and F8 keys, both endpoints, and mid-motion reversal from an external view. Confirm the keys are ignored with flight input blocked, while rolling, and airborne.
- Remap both controls, relaunch, and verify that only the replacement keys work. Restore the original settings after testing.
- Capture the open and closed canopy and both wingtip poses. Verify that respawn restores the closed canopy and spread wingtips. Record which checks were manual and which were automated. [Control test steps](canopy-wingtip-plan.md)

## 2. Establish a cockpit baseline

- Run the currently verified bundle and paired companion in a fresh Free Flight client. Capture the cockpit parked, taxiing, and on final approach with the same field of view and resolution. Include a forward view and left and right head turns.
- Check eye height, view through the windscreen, runway visibility over the nose, and clipping through the seat, canopy frame, or airframe. Compare the stock HUD's boresight and flight-path marker with the aircraft and runway view. Use the stock Ifrit as a reference when a behavior could belong to the game itself.
- Record each reproducible problem with its view mode and phase of flight before changing offsets or materials.

## 3. Fix and verify

- Make the smallest changes needed in the cockpit fitting, canopy material, or HUD setup. Put adjustments in the build source so a clean build reproduces them. Keep flight physics, gear, and wingtip behavior at the verified baseline.
- Build the candidate in a separate private directory. Compare the same cockpit views against the baseline. Check that the runway stays visible during taxi and approach, normal head turns avoid clipping, the HUD remains readable and aligned, and switching cameras and respawning restore the cockpit correctly.
- Repeat the stock Free Flight sequence from Maris through taxi, takeoff, gear cycling, landing at Agrapol, and respawn. Record the exact candidate hash, flight log, and before-and-after captures. Keep the model, builds, and captures private.

The milestone is complete when the cockpit findings are resolved or documented, the manual control checks pass, and the exact candidate passes the existing flight regression. [Build and regression procedure](first-flight-build.md)
