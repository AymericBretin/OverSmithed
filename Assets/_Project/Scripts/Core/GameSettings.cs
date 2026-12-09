using System;
using System.Collections.Generic;
using UnityEngine;

namespace OverSmithed.Core
{
    /// <summary>
    /// Graphics quality of this machine. Each value is a Unity quality level (Project Settings > Quality) with its own
    /// URP asset: High = the full look (8192 shadow map, full SSAO), Medium = 4096 shadows + SSAO at half resolution
    /// (looks the same, lighter), Low = 2048 shadows, no SSAO, 3D drawn at 80 % of the screen size (weak PCs).
    /// </summary>
    public enum GraphicsQuality
    {
        Low = 0,
        Medium = 1,
        High = 2,
    }

    /// <summary>
    /// Player settings of this machine (sound volumes, display), saved in PlayerPrefs so they are still there after
    /// a restart. Local only: nothing goes on the network. Loaded and applied once when the game starts.
    /// The volumes are only stored here; the audio manager (FLOW-10) reads them and listens to <see cref="Changed"/>.
    /// </summary>
    public static class GameSettings
    {
        public const float DefaultVolume = 0.8f;

        private const string MusicKey = "settings.musicVolume";
        private const string EffectsKey = "settings.effectsVolume";
        private const string FullscreenKey = "settings.fullscreen";
        private const string WidthKey = "settings.resolutionWidth";
        private const string HeightKey = "settings.resolutionHeight";
        private const string GraphicsKey = "settings.graphicsQuality";

        private static bool _loaded;
        private static float _musicVolume;
        private static float _effectsVolume;
        private static bool _fullscreen;
        private static Vector2Int _resolution;
        private static GraphicsQuality _graphics;

        /// <summary>Raised after any setting changed (also after a reset).</summary>
        public static event Action Changed;

        /// <summary>Music volume, 0 (silent) to 1.</summary>
        public static float MusicVolume
        {
            get { EnsureLoaded(); return _musicVolume; }
            set { EnsureLoaded(); SetVolume(ref _musicVolume, MusicKey, value); }
        }

        /// <summary>Sound effects volume, 0 (silent) to 1.</summary>
        public static float EffectsVolume
        {
            get { EnsureLoaded(); return _effectsVolume; }
            set { EnsureLoaded(); SetVolume(ref _effectsVolume, EffectsKey, value); }
        }

        /// <summary>True: fullscreen (borderless window over the whole screen). False: a normal window.</summary>
        public static bool Fullscreen
        {
            get { EnsureLoaded(); return _fullscreen; }
            set
            {
                EnsureLoaded();
                if (_fullscreen == value)
                {
                    return;
                }
                _fullscreen = value;
                PlayerPrefs.SetInt(FullscreenKey, value ? 1 : 0);
                SaveAndApplyDisplay();
            }
        }

        /// <summary>Screen size in pixels (width, height).</summary>
        public static Vector2Int Resolution
        {
            get { EnsureLoaded(); return _resolution; }
            set
            {
                EnsureLoaded();
                if (_resolution == value || value.x <= 0 || value.y <= 0)
                {
                    return;
                }
                _resolution = value;
                PlayerPrefs.SetInt(WidthKey, value.x);
                PlayerPrefs.SetInt(HeightKey, value.y);
                SaveAndApplyDisplay();
            }
        }

        /// <summary>Graphics quality (shadows, ambient occlusion, 3D resolution). Chosen from the graphics card the first time.</summary>
        public static GraphicsQuality Graphics
        {
            get { EnsureLoaded(); return _graphics; }
            set
            {
                EnsureLoaded();
                if (_graphics == value)
                {
                    return;
                }
                _graphics = value;
                PlayerPrefs.SetInt(GraphicsKey, (int)value);
                PlayerPrefs.Save();
                ApplyGraphics();
                Changed?.Invoke();
            }
        }

        /// <summary>
        /// Sizes the screen supports, biggest first, each size once (the same size at several refresh rates is
        /// listed only once). Always contains the current setting.
        /// </summary>
        public static List<Vector2Int> AvailableResolutions()
        {
            var sizes = new List<Vector2Int>();
            foreach (var resolution in Screen.resolutions)
            {
                var size = new Vector2Int(resolution.width, resolution.height);
                if (!sizes.Contains(size))
                {
                    sizes.Add(size);
                }
            }
            var current = Resolution;
            if (!sizes.Contains(current))
            {
                sizes.Add(current);
            }
            sizes.Sort((a, b) => b.x != a.x ? b.x.CompareTo(a.x) : b.y.CompareTo(a.y));
            return sizes;
        }

        /// <summary>Puts every setting back to its default value, saves and applies it.</summary>
        public static void ResetToDefaults()
        {
            EnsureLoaded();
            _musicVolume = DefaultVolume;
            _effectsVolume = DefaultVolume;
            _fullscreen = true;
            _resolution = NativeResolution();
            _graphics = DetectGraphics();
            PlayerPrefs.SetInt(GraphicsKey, (int)_graphics);
            PlayerPrefs.SetFloat(MusicKey, _musicVolume);
            PlayerPrefs.SetFloat(EffectsKey, _effectsVolume);
            PlayerPrefs.SetInt(FullscreenKey, 1);
            PlayerPrefs.SetInt(WidthKey, _resolution.x);
            PlayerPrefs.SetInt(HeightKey, _resolution.y);
            ApplyGraphics();
            SaveAndApplyDisplay();
        }

        // Domain reload is off: forget the loaded values when Play Mode starts, so they are read again.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _loaded = false;
            Changed = null;
        }

        // Applies the saved display settings when the game starts (before the first scene shows).
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void LoadAtStart()
        {
            EnsureLoaded();
            ApplyGraphics();
            ApplyDisplay();
        }

        private static void EnsureLoaded()
        {
            if (_loaded)
            {
                return;
            }
            _loaded = true;
            _musicVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(MusicKey, DefaultVolume));
            _effectsVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(EffectsKey, DefaultVolume));
            _fullscreen = PlayerPrefs.GetInt(FullscreenKey, 1) == 1;
            var native = NativeResolution();
            _resolution = new Vector2Int(PlayerPrefs.GetInt(WidthKey, native.x), PlayerPrefs.GetInt(HeightKey, native.y));
            _graphics = PlayerPrefs.HasKey(GraphicsKey)
                ? (GraphicsQuality)Mathf.Clamp(PlayerPrefs.GetInt(GraphicsKey), (int)GraphicsQuality.Low, (int)GraphicsQuality.High)
                : DetectGraphics();
        }

        // First launch: a guess from the graphics card's memory (integrated chips report little memory). The player
        // can change it in the settings. Unified-memory Macs report a lot and get High.
        private static GraphicsQuality DetectGraphics()
        {
            var megabytes = SystemInfo.graphicsMemorySize;
            if (megabytes >= 3500)
            {
                return GraphicsQuality.High;
            }
            return megabytes >= 1800 ? GraphicsQuality.Medium : GraphicsQuality.Low;
        }

        // The quality level with the same name as the setting (Project Settings > Quality: High, Medium, Low).
        private static void ApplyGraphics()
        {
            var index = System.Array.IndexOf(QualitySettings.names, _graphics.ToString());
            if (index < 0)
            {
                Debug.LogWarning($"[GameSettings] No quality level named '{_graphics}'.");
                return;
            }
#if UNITY_EDITOR
            RememberEditorQuality();
#endif
            if (QualitySettings.GetQualityLevel() != index)
            {
                QualitySettings.SetQualityLevel(index, true);
            }
            // A quality level carries its own VSync: put the frame rate limit back.
            ApplyFrameRate();
        }

#if UNITY_EDITOR
        // In the editor the quality level is a project setting: Play Mode must not leave the player's choice in it.
        private static int _editorQuality = -1;

        private static void RememberEditorQuality()
        {
            if (_editorQuality >= 0)
            {
                return;
            }
            _editorQuality = QualitySettings.GetQualityLevel();
            UnityEditor.EditorApplication.playModeStateChanged += RestoreEditorQuality;
        }

        private static void RestoreEditorQuality(UnityEditor.PlayModeStateChange change)
        {
            if (change != UnityEditor.PlayModeStateChange.EnteredEditMode)
            {
                return;
            }
            UnityEditor.EditorApplication.playModeStateChanged -= RestoreEditorQuality;
            if (_editorQuality >= 0 && QualitySettings.GetQualityLevel() != _editorQuality)
            {
                QualitySettings.SetQualityLevel(_editorQuality, true);
            }
            _editorQuality = -1;
        }
#endif

        private static void SetVolume(ref float field, string key, float value)
        {
            value = Mathf.Clamp01(value);
            if (Mathf.Approximately(field, value))
            {
                return;
            }
            field = value;
            PlayerPrefs.SetFloat(key, value);
            PlayerPrefs.Save();
            Changed?.Invoke();
        }

        private static void SaveAndApplyDisplay()
        {
            PlayerPrefs.Save();
            ApplyDisplay();
            Changed?.Invoke();
        }

        /// <summary>Frames per second the game aims for (performance, polish #157): enough for a smooth game.</summary>
        public const int TargetFrameRate = 60;

        // In the editor the Game view ignores the resolution: test display settings in a build.
        private static void ApplyDisplay()
        {
            var mode = _fullscreen ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed;
            Screen.SetResolution(_resolution.x, _resolution.y, mode);
            ApplyFrameRate();
        }

        // Without a limit the game drew as many frames as the machine could (hundreds per second on a small level),
        // using the GPU and CPU at full power for nothing. VSync waits for the screen: every frame on a 60 Hz
        // screen, every 2nd frame on a 120 Hz one, so about 60 frames per second. targetFrameRate is the fallback
        // when the driver ignores VSync (and in the Editor's Game view).
        private static void ApplyFrameRate()
        {
            var refresh = Screen.currentResolution.refreshRateRatio.value;
            var interval = refresh > TargetFrameRate * 1.5 ? Mathf.Clamp(Mathf.RoundToInt((float)(refresh / TargetFrameRate)), 1, 4) : 1;
            QualitySettings.vSyncCount = interval;
            Application.targetFrameRate = TargetFrameRate;
        }

        // The monitor's own size: the best default.
        private static Vector2Int NativeResolution()
        {
            var display = Screen.currentResolution;
            return display.width > 0 && display.height > 0
                ? new Vector2Int(display.width, display.height)
                : new Vector2Int(1920, 1080);
        }
    }
}
