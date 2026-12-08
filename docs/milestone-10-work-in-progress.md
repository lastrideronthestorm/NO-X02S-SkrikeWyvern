# Milestone 10: work in progress

Milestone 10 is not fully accepted. The private candidate tested by the parent is `%TEMP%\NO-X02S-toolchain-26327221\FirstFlight\v0.9.11-m10-radar-mid`, with bundle SHA-256 `09216B24F670AA7E8CECA6FB16D15768BFD6E7232352EE5120CBF0563FB0D0CC` and runtime SHA-256 `760530F02E3DA9392519C8E19334CBA00052B684F75028639A50238BF91AD93D`. The parent identified the probe as `24F126...` (prefix only).

## Parent test evidence

- Day and dusk spawn probes exited 0. `probe-20261207-213901-154-control-board-mfd.png` and `probe-20261207-213957-117-control-board-mfd.png` show the radar without daylight bloom. The dusk capture uses a night-vision visual effect; in the normal forward view the main panel is below the frame. These captures do not establish all lighting and viewing conditions.
- The full normal probe `client-20261207-214054-066.log` exited 0 and verified takeoff, gear retraction and extension, landing, and respawn.
- The earlier presentation probe `client-20261207-213347-237.log` exited 0 and exercised full throttle, afterburner and ejection. It used the same bundle but a different radar runtime, so it is not a full test of the final runtime.
- Earlier controlled roll runs in `v0.9.11-m10-clean`, Wyvern `client-20261207-171715-154` and Ifrit `client-20261207-172013-133`, exited 0. In those 10-second scenarios the Wyvern bank was -0.07 to 0.09 degrees, with no sustained roll observed. Actual input was not exactly zero because of FBW; `wings=[]` telemetry was missing, and mass and engine conditions may differ. These runs do not establish a cause or rule out a left-roll issue under other conditions.

## Remaining acceptance limits

Analog needles are hidden pending calibration; baked markings and dial calibration need validation. Do not represent unsupported mass, thrust-to-weight, or time values as available. The reported left roll remains unconfirmed and requires further representative investigation. The damage icon is deferred. More cockpit viewing and lighting checks are needed, including an unobstructed normal dusk view. Preserve the pre-test installation and user backup until acceptance is coordinated.
