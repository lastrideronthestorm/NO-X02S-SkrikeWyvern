X-02S Strike Wyvern | Dynamic music

Place local MP3, OGG Vorbis or WAV tracks in
BepInEx\config\X02S_Strike_Wyvern\WyvernMusic\
The mod creates these folders on launch. On first launch it also copies
tracks from the old plugin music folders if they still exist. Existing
files in config take priority. Keep a backup before your first update.
Music is optional. No soundtracks are included.

Takeoff
Place optional takeoff tracks in the Takeoff subfolder. One is chosen per
Wyvern spawn. The game triggers it at normal takeoff and handles the fade.
If none load, or custom music is disabled, the Ifrit cue remains in place.
The game music slider controls this cue. StartOn and the custom volume
slider apply to the dynamic playlist.

The game measures flight and combat intensity and controls the fades.
The Wyvern uses five bands with a small buffer to avoid rapid changes.

Calm       0-20%     cruising
Tension   20-40%     approaching threats
Combat    40-60%     engagement
Intense   60-80%     heavy fighting
Critical  80-100%    highest intensity

Tracks in each folder play in shuffled order. Files directly in WyvernMusic
form a fallback playlist for empty bands. A file named soundtrack.mp3,
soundtrack.ogg or soundtrack.wav plays first, followed by other filenames
in alphabetical order. Without a matching track the game uses its own music.
Takeoff, mission and other priority cues remain under game control.

In BepInEx Configuration Manager open X-02S Wyvern flight visuals > Music.
Enabled switches custom music on or off. Volume sets its level from 0 to 1
within the game's music mixer. StartOn selects Spawn or Takeoff. Loop repeats
the playlists after all tracks have played. No keyboard shortcut is required.
Restart the game to scan for new tracks.
