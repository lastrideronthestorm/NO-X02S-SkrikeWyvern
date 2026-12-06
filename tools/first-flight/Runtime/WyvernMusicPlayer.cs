using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using Rewired;
using UnityEngine;
using UnityEngine.Networking;

namespace Wyvern
{
    internal sealed class WyvernMusicController : MonoBehaviour
    {
        private const float FadeSeconds = 1.5f;
        private static readonly AccessTools.FieldRef<Aircraft, bool> AircraftAirborne =
            AccessTools.FieldRefAccess<Aircraft, bool>("airborne");
        private static WyvernMusicController instance;

        private readonly List<(string Path, AudioType Type)> discoveredFiles = new List<(string Path, AudioType Type)>();
        private readonly List<AudioClip> loadedClips = new List<AudioClip>();
        private AudioSource source;
        private Aircraft activeLocalWyvern;
        private int trackIndex;
        private float currentVolume;
        private bool userMuted;
        private bool playlistFinished;
        private bool wasPlaying;
        private bool stockFadeTriggered;

        internal static bool HasConfiguredTracks => instance != null && instance.discoveredFiles.Count > 0;

        internal static bool IsSuppressingStockMusic =>
            instance != null &&
            instance.discoveredFiles.Count > 0 &&
            (WyvernFlightPlugin.MusicEnabled == null || WyvernFlightPlugin.MusicEnabled.Value) &&
            !instance.userMuted &&
            instance.activeLocalWyvern != null &&
            !instance.activeLocalWyvern.disabled &&
            GameManager.IsLocalAircraft(instance.activeLocalWyvern);

        internal int LoadedTrackCount => loadedClips.Count;
        internal bool IsPlayingCustomTrack => source != null && source.isPlaying && currentVolume > 0.01f;
        internal float CurrentClipLength => source != null && source.clip != null ? source.clip.length : 0f;
        internal bool HasMusicMixer => source != null && source.outputAudioMixerGroup != null;

        internal static void Initialize(GameObject host)
        {
            if (instance != null || host == null)
                return;

            instance = host.AddComponent<WyvernMusicController>();
        }

        internal static void ReportLocalWyvern(Aircraft aircraft)
        {
            if (instance == null || aircraft == null)
                return;

            if (instance.activeLocalWyvern != aircraft)
            {
                instance.activeLocalWyvern = aircraft;
                instance.trackIndex = 0;
                instance.playlistFinished = false;
                instance.stockFadeTriggered = false;
                if (instance.source != null && instance.source.isPlaying)
                {
                    instance.source.Stop();
                    instance.wasPlaying = false;
                }
            }
        }

        internal static void ClearLocalWyvern(Aircraft aircraft)
        {
            if (instance == null || aircraft == null || instance.activeLocalWyvern != aircraft)
                return;
            instance.activeLocalWyvern = null;
            instance.stockFadeTriggered = false;
        }

        private void Awake()
        {
            DiscoverTracks();
            if (discoveredFiles.Count == 0)
            {
                WyvernFlightPlugin.FlightLog?.LogInfo("No custom audio tracks found in WyvernMusic; using stock game music.");
            }
        }

        private void Start()
        {
            source = gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0f;
            source.ignoreListenerPause = true;
            source.volume = 0f;

            if (discoveredFiles.Count > 0)
                StartCoroutine(LoadDiscoveredTracks());
        }

        private void DiscoverTracks()
        {
            discoveredFiles.Clear();
            var pluginDir = Path.GetDirectoryName(typeof(WyvernFlightPlugin).Assembly.Location);
            if (string.IsNullOrEmpty(pluginDir))
                return;

            var candidates = new List<string> { Path.Combine(pluginDir, "WyvernMusic") };
            var parentDir = Directory.GetParent(pluginDir)?.FullName;
            if (!string.IsNullOrEmpty(parentDir))
            {
                var parentMusic = Path.Combine(parentDir, "WyvernMusic");
                if (!string.Equals(parentMusic, candidates[0], StringComparison.OrdinalIgnoreCase))
                    candidates.Add(parentMusic);
            }

            var collected = new List<(string Path, AudioType Type)>();
            foreach (var dir in candidates)
            {
                if (!Directory.Exists(dir))
                    continue;
                foreach (var file in Directory.GetFiles(dir))
                {
                    var ext = Path.GetExtension(file);
                    if (TryAudioType(ext, out var type))
                        collected.Add((file, type));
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

        private IEnumerator LoadDiscoveredTracks()
        {
            foreach (var entry in discoveredFiles)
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
                    loadedClips.Add(clip);
                    WyvernFlightPlugin.FlightLog?.LogInfo(
                        $"Loaded custom X-02S soundtrack '{Path.GetFileName(entry.Path)}' ({clip.length:F1}s).");
                }
            }
        }

        private void Update()
        {
            if (source == null)
                return;
            if (activeLocalWyvern == null)
            {
                activeLocalWyvern = null;
                stockFadeTriggered = false;
            }

            if (source.outputAudioMixerGroup == null && SoundManager.i != null)
                source.outputAudioMixerGroup = SoundManager.i.MusicMixer;

            if (discoveredFiles.Count == 0)
                return;

            var localActive = activeLocalWyvern != null && !activeLocalWyvern.disabled &&
                GameManager.IsLocalAircraft(activeLocalWyvern);
            if (!localActive)
                stockFadeTriggered = false;

            var toggleKey = WyvernFlightPlugin.MusicToggleKey != null ? WyvernFlightPlugin.MusicToggleKey.Value : KeyCode.F9;
            if (localActive && toggleKey != KeyCode.None && Application.isFocused &&
                !GameplayUI.GameIsPaused && CursorManager.GetFlags() == CursorFlags.None &&
                ReInput.isReady && ReInput.controllers.Keyboard.enabled &&
                ReInput.controllers.Keyboard.GetKeyDown(toggleKey))
            {
                userMuted = !userMuted;
                WyvernFlightPlugin.FlightLog?.LogInfo(
                    $"Custom X-02S soundtrack {(userMuted ? "muted" : "unmuted")} via {toggleKey}.");
            }

            var enabled = WyvernFlightPlugin.MusicEnabled == null || WyvernFlightPlugin.MusicEnabled.Value;
            var startMode = WyvernFlightPlugin.MusicStartOn != null ? WyvernFlightPlugin.MusicStartOn.Value : "Spawn";
            var startOnSpawn = !string.Equals((startMode ?? "Spawn").Trim(), "Takeoff", StringComparison.OrdinalIgnoreCase);
            var loop = WyvernFlightPlugin.MusicLoop == null || WyvernFlightPlugin.MusicLoop.Value;
            var configuredVolume = WyvernFlightPlugin.MusicVolume != null ? WyvernFlightPlugin.MusicVolume.Value : 1.0f;

            var shouldPlay = enabled && !userMuted && loadedClips.Count > 0 && localActive &&
                !playlistFinished && (startOnSpawn || AircraftAirborne(activeLocalWyvern));

            if (IsSuppressingStockMusic && !stockFadeTriggered)
            {
                stockFadeTriggered = true;
                if (MusicManager.i != null && MusicManager.i.IsPlaying())
                    MusicManager.i.FadeOut(1.0f);
            }

            var dt = Time.unscaledDeltaTime;
            var targetVolume = shouldPlay
                ? Mathf.Clamp(configuredVolume, 0f, 1.5f) * (GameplayUI.GameIsPaused ? 0.35f : 1f)
                : 0f;

            if (shouldPlay)
            {
                if (!source.isPlaying)
                {
                    if (wasPlaying && source.clip != null && loadedClips.Contains(source.clip))
                    {
                        if (trackIndex + 1 < loadedClips.Count)
                        {
                            StartTrack(trackIndex + 1, loadedClips.Count == 1 && loop);
                        }
                        else if (loop)
                        {
                            StartTrack(0, loadedClips.Count == 1);
                        }
                        else
                        {
                            playlistFinished = true;
                            wasPlaying = false;
                        }
                    }
                    else
                    {
                        StartTrack(trackIndex < loadedClips.Count ? trackIndex : 0, loadedClips.Count == 1 && loop);
                    }
                }
                else
                {
                    source.loop = loadedClips.Count == 1 && loop;
                }
            }

            var fadeStep = FadeSeconds > 0f ? dt / FadeSeconds : 1f;
            currentVolume = Mathf.MoveTowards(currentVolume, targetVolume, fadeStep * Mathf.Max(1f, Mathf.Clamp(configuredVolume, 0f, 1.5f)));
            source.volume = currentVolume;

            if (!shouldPlay && currentVolume <= 0.001f && source.isPlaying)
            {
                currentVolume = 0f;
                source.volume = 0f;
                if (localActive && userMuted)
                    source.Pause();
                else
                    source.Stop();
                wasPlaying = false;
            }
        }

        private void StartTrack(int index, bool loopSingle)
        {
            if (loadedClips.Count == 0)
                return;
            trackIndex = Mathf.Clamp(index, 0, loadedClips.Count - 1);
            source.clip = loadedClips[trackIndex];
            source.loop = loopSingle;
            if (!source.isPlaying && source.time <= 0f)
                source.Play();
            else
                source.UnPause();
            if (!source.isPlaying)
                source.Play();
            wasPlaying = true;
        }
    }
}
