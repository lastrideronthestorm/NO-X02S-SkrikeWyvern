using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using System.Reflection;
using UnityEngine;
using UnityEngine.Networking;

namespace Wyvern
{
    internal sealed class WyvernMusicController : MonoBehaviour
    {
        static readonly string[] Bands = { "Calm", "Tension", "Combat", "Intense", "Critical" };
        static readonly FieldInfo Layers = AccessTools.Field(typeof(DynamicMusic),"layers");
        static readonly FieldInfo Clip = AccessTools.Field(Layers.FieldType.GetElementType(),"clip");
        static readonly AccessTools.FieldRef<DynamicMusic, Dictionary<AudioClip,AudioSource>> Sources =
            AccessTools.FieldRefAccess<DynamicMusic, Dictionary<AudioClip,AudioSource>>("sources");
        static readonly AccessTools.FieldRef<DynamicMusic,float> Intensity =
            AccessTools.FieldRefAccess<DynamicMusic,float>("intensity");
        static readonly AccessTools.FieldRef<DynamicMusic,bool> Playing =
            AccessTools.FieldRefAccess<DynamicMusic,bool>("playing");
        static readonly AccessTools.FieldRef<Aircraft,bool> Airborne =
            AccessTools.FieldRefAccess<Aircraft,bool>("airborne");
        static WyvernMusicController instance;
        readonly List<(string Path, AudioType Type)> discoveredFiles = new List<(string, AudioType)>();
        readonly Dictionary<int,List<AudioClip>> playlists = new Dictionary<int,List<AudioClip>>();
        readonly System.Random random = new System.Random();
        readonly HashSet<AudioClip> played = new HashSet<AudioClip>();
        readonly List<AudioSource> voices = new List<AudioSource>();
        readonly List<AudioClip> takeoffTracks = new List<AudioClip>();
        AircraftParameters takeoffParameters;
        AudioClip stockTakeoff, customTakeoff;
        Aircraft activeLocalWyvern;
        DynamicMusic owner;
        AudioSource current;
        Array original, replacement;
        AudioClip selected;
        int band = -1, playlist = -2;
        bool tookOff, faulted;
        internal int LoadedTrackCount { get; private set; }
        internal bool IsPlayingCustomTrack => current != null && current.isPlaying && current.volume > .01f;
        internal float CurrentClipLength => current != null && current.clip != null ? current.clip.length : 0f;
        internal bool HasMusicMixer => current != null && current.outputAudioMixerGroup != null;

        internal static void Initialize(GameObject host, Harmony harmony)
        {
            if (instance != null) return;
            instance = host.AddComponent<WyvernMusicController>();
            if (instance.discoveredFiles.All(e => IsTakeoff(e.Path))) return;
            harmony.Patch(AccessTools.DeclaredMethod(typeof(DynamicMusic),"Update"),
                prefix: new HarmonyMethod(typeof(WyvernMusicController),nameof(BeforeMix)),
                finalizer: new HarmonyMethod(typeof(WyvernMusicController),nameof(AfterMix)));
        }

        internal static void ReportLocalWyvern(Aircraft aircraft)
        {
            if (instance == null) return;
            if (instance.activeLocalWyvern == aircraft)
            {
                instance.UpdateTakeoff(aircraft);
                return;
            }
            instance.RestoreTakeoff();
            instance.UpdateTakeoff(aircraft);
            instance.activeLocalWyvern = aircraft;
            instance.tookOff = false;
            instance.played.Clear();
            instance.band = -1;
            instance.playlist = -2;
        }

        internal static void ClearLocalWyvern(Aircraft aircraft)
        {
            if (instance != null && instance.activeLocalWyvern == aircraft)
            {
                instance.RestoreTakeoff();
                instance.activeLocalWyvern = null;
            }
        }

        void UpdateTakeoff(Aircraft aircraft)
        {
            // Never modify the shared stock profile or the menu preview.
            var profile = aircraft.definition?.aircraftParameters;
            if (profile == null || profile.name != Bindings.AircraftId + "_parameters" ||
                !WyvernFlightPlugin.MusicEnabled.Value || takeoffTracks.Count == 0)
            {
                RestoreTakeoff();
                return;
            }
            if (takeoffParameters == profile) return;
            RestoreTakeoff();
            takeoffParameters = profile;
            stockTakeoff = profile.takeoffMusic;
            customTakeoff = takeoffTracks[random.Next(takeoffTracks.Count)];
            profile.takeoffMusic = customTakeoff;
        }

        void RestoreTakeoff()
        {
            if (takeoffParameters != null && takeoffParameters.takeoffMusic == customTakeoff)
                takeoffParameters.takeoffMusic = stockTakeoff;
            takeoffParameters = null;
            stockTakeoff = customTakeoff = null;
        }

        private void Awake() => DiscoverTracks();
        private void Start()
        {
            if (discoveredFiles.Count > 0) StartCoroutine(LoadDiscoveredTracks());
        }

        private static IEnumerable<string> MusicFolders()
        {
            yield return "";
            yield return "Takeoff";
            foreach (var band in Bands) yield return band;
        }

        private static IEnumerable<string> LegacyRoots()
        {
            var plugin = Path.GetDirectoryName(typeof(WyvernFlightPlugin).Assembly.Location);
            if (string.IsNullOrEmpty(plugin)) yield break;
            yield return Path.Combine(plugin, "WyvernMusic");
            var parent = Directory.GetParent(plugin);
            if (parent != null) yield return Path.Combine(parent.FullName, "WyvernMusic");
        }

        private static void PrepareMusic(string root)
        {
            foreach (var band in MusicFolders())
                Directory.CreateDirectory(Path.Combine(root, band));

            // Import once so removing a track from config stays effective on restart.
            var marker = Path.Combine(root, ".legacy-imported");
            if (File.Exists(marker)) return;
            int copied = 0;
            foreach (var legacy in LegacyRoots())
            foreach (var band in MusicFolders())
            {
                var folder = Path.Combine(legacy, band);
                if (!Directory.Exists(folder)) continue;
                foreach (var file in Directory.GetFiles(folder))
                {
                    if (!TryAudioType(Path.GetExtension(file), out _)) continue;
                    var target = Path.Combine(root, band, Path.GetFileName(file));
                    if (File.Exists(target)) continue;
                    var temp = Path.Combine(root, Path.GetRandomFileName() + ".importing");
                    try
                    {
                        File.Copy(file, temp);
                        File.Move(temp, target);
                    }
                    finally { if (File.Exists(temp)) File.Delete(temp); }
                    copied++;
                }
            }
            if (copied > 0)
                WyvernFlightPlugin.FlightLog?.LogInfo($"Copied {copied} music tracks to {root}.");
            File.WriteAllText(marker, "Legacy music import complete.");
        }

        private void DiscoverTracks()
        {
            discoveredFiles.Clear();
            var root = Path.Combine(BepInEx.Paths.ConfigPath, "X02S_Strike_Wyvern", "WyvernMusic");
            var candidates = new List<string> { root };
            try { PrepareMusic(root); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                WyvernFlightPlugin.FlightLog?.LogWarning($"Could not prepare {root}, checking legacy tracks too. {e.Message}");
                candidates.AddRange(LegacyRoots());
            }

            var collected = new List<(string Path, AudioType Type)>();
            var tracks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var dir in candidates)
            {
                foreach (var band in MusicFolders())
                {
                    var folder = Path.Combine(dir, band);
                    if (!Directory.Exists(folder)) continue;
                    string[] files;
                    try { files = Directory.GetFiles(folder); }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                    {
                        WyvernFlightPlugin.FlightLog?.LogWarning($"Skipping music folder {folder}. {e.Message}");
                        continue;
                    }
                    foreach (var file in files)
                    {
                        var ext = Path.GetExtension(file);
                        if (TryAudioType(ext, out var type) && tracks.Add(Path.Combine(band, Path.GetFileName(file))))
                            collected.Add((file, type));
                    }
                }
            }

            if (collected.Count == 0)
                return;

            var preferredOrder = new[] { "soundtrack.mp3", "soundtrack.ogg", "soundtrack.wav" };
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var preferred in preferredOrder)
            {
                foreach (var item in collected)
                {
                    if (string.Equals(Path.GetFileName(item.Path), preferred, StringComparison.OrdinalIgnoreCase) &&
                        seen.Add(item.Path))
                    {
                        discoveredFiles.Add(item);
                    }
                }
            }

            foreach (var item in collected.OrderBy(entry => Path.GetFileName(entry.Path), StringComparer.OrdinalIgnoreCase))
            {
                if (seen.Add(item.Path))
                    discoveredFiles.Add(item);
            }
        }

        private static bool TryAudioType(string extension, out AudioType audioType)
        {
            if (string.Equals(extension, ".mp3", StringComparison.OrdinalIgnoreCase))
            {
                audioType = AudioType.MPEG;
                return true;
            }
            if (string.Equals(extension, ".ogg", StringComparison.OrdinalIgnoreCase))
            {
                audioType = AudioType.OGGVORBIS;
                return true;
            }
            if (string.Equals(extension, ".wav", StringComparison.OrdinalIgnoreCase))
            {
                audioType = AudioType.WAV;
                return true;
            }
            audioType = AudioType.UNKNOWN;
            return false;
        }

        static bool IsTakeoff(string path) => string.Equals(
            Path.GetFileName(Path.GetDirectoryName(path)), "Takeoff", StringComparison.OrdinalIgnoreCase);

        private IEnumerator LoadDiscoveredTracks()
        {
            foreach (var entry in discoveredFiles.OrderByDescending(e => IsTakeoff(e.Path)))
            {
                var uri = new Uri(entry.Path).AbsoluteUri;
                using (var request = UnityWebRequestMultimedia.GetAudioClip(uri, entry.Type))
                {
                    if (request.downloadHandler is DownloadHandlerAudioClip clipHandler)
                        clipHandler.streamAudio = false;
                    yield return request.SendWebRequest();

                    if (request.result != UnityWebRequest.Result.Success)
                    {
                        WyvernFlightPlugin.FlightLog?.LogWarning(
                            $"Could not load custom X-02S soundtrack '{entry.Path}': {request.error}");
                        continue;
                    }

                    var clip = DownloadHandlerAudioClip.GetContent(request);
                    if (clip == null || clip.length <= 0.05f)
                    {
                        WyvernFlightPlugin.FlightLog?.LogWarning(
                            $"Skipped empty/unreadable custom X-02S soundtrack '{entry.Path}'.");
                        if (clip != null)
                            Destroy(clip);
                        continue;
                    }

                    clip.name = Path.GetFileNameWithoutExtension(entry.Path);
                    if (IsTakeoff(entry.Path))
                    {
                        takeoffTracks.Add(clip);
                        continue;
                    }
                    var folder = Path.GetFileName(Path.GetDirectoryName(entry.Path));
                    int index = Array.FindIndex(Bands, b => string.Equals(b,folder,StringComparison.OrdinalIgnoreCase));
                    if (!playlists.TryGetValue(index,out var list))
                        playlists[index] = list = new List<AudioClip>();
                    list.Add(clip);
                    LoadedTrackCount++;
                    WyvernFlightPlugin.FlightLog?.LogInfo(
                        $"Loaded custom X-02S soundtrack '{Path.GetFileName(entry.Path)}' ({clip.length:F1}s).");
                }
            }
        }

        // Only lend the mixer our clips for this Update. Native startup schedules
        // synchronized stems at a common sample offset, unsafe for unrelated songs.
        static void BeforeMix(DynamicMusic __instance, out WyvernMusicController __state)
        {
            __state = null;
            var player = instance;
            if (player == null || player.faulted || player.LoadedTrackCount == 0) return;
            try
            {
                if (player.owner != __instance)
                {
                    player.ResetMix();
                    player.owner = __instance;
                }
                __state = player;
                player.Prepare(__instance);
            }
            catch (Exception error)
            {
                player.faulted = true;
                player.Restore(__instance);
                player.ResetMix();
                __state = null;
                WyvernFlightPlugin.FlightLog.LogWarning("Returning to native music: " + error);
            }
        }

        static void AfterMix(DynamicMusic __instance, WyvernMusicController __state)
        {
            if (__state != null) __state.Restore(__instance);
        }

        void Prepare(DynamicMusic music)
        {
            var sources = Sources(music);
            if (sources == null || sources.Count == 0) return;
            var plane = activeLocalWyvern;
            bool eligible = plane != null && !plane.disabled && GameManager.IsLocalAircraft(plane)
                && WyvernFlightPlugin.MusicEnabled.Value && WyvernFlightPlugin.MusicVolume.Value > 0;
            if (eligible)
            {
                tookOff |= Airborne(plane);
                eligible = tookOff || WyvernFlightPlugin.MusicStartOn.Value != "Takeoff";
            }
            if (!eligible)
            {
                current = null;
                playlist = -2;
            }
            else if (Playing(music) && MusicManager.i != null && !MusicManager.i.IsPlaying())
            {
                float level = Mathf.Clamp01(Intensity(music));
                // Keep the current band near a boundary to avoid repeated changes.
                if (band < 0 || level < band*.2f-.035f || level >= (band+1)*.2f+.035f)
                    band = Mathf.Min(4,(int)(level*5));
                int next = playlists.ContainsKey(band) ? band : -1;
                if (next != playlist || current == null || !current.isPlaying)
                {
                    playlist = next;
                    current = Choose(next,music);
                }
            }

            if (current != null && current.isPlaying)
            {
                original = (Array)Layers.GetValue(music);
                if (selected != current.clip || replacement == null || replacement.Length != original.Length)
                {
                    replacement = (Array)original.Clone();
                    for (int i=0; i<replacement.Length; i++)
                    {
                        var layer = original.GetValue(i);
                        Clip.SetValue(layer,current.clip);
                        replacement.SetValue(layer,i);
                    }
                    selected = current.clip;
                }
                Layers.SetValue(music,replacement);
            }
            foreach (var voice in voices)
                if (voice != null && voice.clip != null) sources.Add(voice.clip,voice);
        }

        AudioSource Choose(int category, DynamicMusic music)
        {
            if (!playlists.TryGetValue(category,out var list)) return null;
            if (!WyvernFlightPlugin.MusicLoop.Value && list.TrueForAll(played.Contains)) return null;
            var available = list.Where(c => c != null && !played.Contains(c)).ToList();
            if (available.Count == 0)
            {
                if (!WyvernFlightPlugin.MusicLoop.Value) return null;
                foreach (var clip in list) played.Remove(clip);
                available.AddRange(list);
                if (available.Count > 1 && current != null) available.Remove(current.clip);
            }
            var choice = available[category < 0 ? 0 : random.Next(available.Count)];
            played.Add(choice);
            var source = voices.FirstOrDefault(v => v != null && v.clip == choice);
            if (source == null)
            {
                source = voices.FirstOrDefault(v => v != null && v.clip == null);
                if (source == null)
                {
                    source = music.gameObject.AddComponent<AudioSource>();
                    source.playOnAwake = false;
                    source.spatialBlend = 0f;
                    source.ignoreListenerPause = true;
                    source.outputAudioMixerGroup = SoundManager.i.MusicMixer;
                    voices.Add(source);
                }
                source.volume = 0f;
                source.clip = choice;
            }
            if (!source.isPlaying) source.Play();
            WyvernFlightPlugin.FlightLog.LogInfo("Dynamic music " +
                (category < 0 ? "playlist" : Bands[category]) + " / " + choice.name);
            return source;
        }

        void Restore(DynamicMusic music)
        {
            if (original != null)
            {
                Layers.SetValue(music,original);
                original = null;
            }
            var sources = Sources(music);
            foreach (var voice in voices)
            {
                if (voice == null || voice.clip == null) continue;
                if (sources != null && sources.TryGetValue(voice.clip,out var registered) && registered == voice)
                    sources.Remove(voice.clip);
                voice.volume = Mathf.Min(voice.volume,WyvernFlightPlugin.MusicVolume.Value);
                if (voice.volume <= 0f && (voice != current || !Playing(music)))
                {
                    if (voice == current) current = null;
                    voice.Stop();
                    voice.clip = null;
                }
            }
        }

        void LateUpdate()
        {
            if (voices.Count > 0 && (owner == null || !owner.isActiveAndEnabled)) ResetMix();
        }

        void ResetMix()
        {
            foreach (var voice in voices)
                if (voice != null) { voice.Stop(); Destroy(voice); }
            voices.Clear();
            current = null;
            replacement = null;
            selected = null;
            playlist = -2;
        }

        void OnDestroy()
        {
            ResetMix();
            RestoreTakeoff();
            foreach (var clip in takeoffTracks) if (clip != null) Destroy(clip);
            foreach (var list in playlists.Values)
                foreach (var clip in list) if (clip != null) Destroy(clip);
            if (instance == this) instance = null;
        }
    }
}
