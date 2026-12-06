X-02S Strike Wyvern Custom Soundtrack Folder (WyvernMusic)
========================================================

Why this folder starts empty
----------------------------
This mod ships with NO music files so copyrighted audio tracks are never
redistributed in the mod archive. Instead, the plugin automatically loads any
audio file you place in this folder while you fly the X-02S Strike Wyvern.

How to add your soundtrack
--------------------------
1. Place your MP3 (or OGG / WAV) file directly into this folder:
      <Nuclear Option>\BepInEx\plugins\X02S_Strike_Wyvern\WyvernMusic\
2. Name your main track:
      soundtrack.mp3
   (soundtrack.ogg and soundtrack.wav are also supported if you prefer.)
3. Optional playlist: any additional .mp3, .ogg, or .wav files placed in this
   folder play in alphabetical order after soundtrack.mp3 (or alphabetically
   if no soundtrack.* file is present).

Behavior & controls
-------------------
- If this folder contains no audio files, Nuclear Option plays its stock
  music normally.
- When at least one valid audio file is loaded and you enter the cockpit of
  an X-02S Strike Wyvern, the mod smoothly fades out stock game music and
  plays your custom soundtrack routed through the game's Music volume slider.
- Press F9 in flight to mute / unmute the custom soundtrack at any time.

Configuration (BepInEx\config\local.x02s.wyvern.flight.cfg)
------------------------------------------------------------
After launching once, you can customize these settings:
- [Controls] MusicToggle = F9      (keymap to mute/unmute during flight)
- [Music] Enabled        = true    (master enable for custom soundtrack)
- [Music] Volume         = 1.0     (0.0 to 1.5 multiplier inside MusicMixer)
- [Music] StartOn        = Spawn   ("Spawn" on cockpit entry, or "Takeoff")
- [Music] Loop           = true    (loop single track or wrap playlist)
