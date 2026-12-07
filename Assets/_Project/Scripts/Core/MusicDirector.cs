using OverSmithed.Levels;
using OverSmithed.UI;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OverSmithed.Core
{
    /// <summary>
    /// Picks the background music for the scene (FLOW-12). Lives on App in the Bootstrap scene (kept for the whole
    /// session). Menu and lobby share one track, the world map has its own, and a level plays the music of its
    /// <see cref="LevelDefinition"/> (or the default level track). Local only: every machine picks the same track from
    /// the scene it is in, nothing goes on the network. Playback, looping and volume are done by the
    /// <see cref="AudioManager"/>; the same track is not restarted when the next scene uses it too (menu → lobby).
    /// Transitions: when the loading screen drops for a scene with other music, the track fades out under the shutter,
    /// and the next scene's track fades in. Scene changes without the loading screen cross-fade.
    /// </summary>
    public class MusicDirector : MonoBehaviour
    {
        [Tooltip("Main menu and lobby.")]
        [SerializeField] private AudioClip _menuMusic;
        [Tooltip("World map.")]
        [SerializeField] private AudioClip _worldMapMusic;
        [Tooltip("Story intro cutscene. Empty: the world map music.")]
        [SerializeField] private AudioClip _storyIntroMusic;
        [Tooltip("Levels whose LevelDefinition has no music of its own.")]
        [SerializeField] private AudioClip _defaultLevelMusic;
        [Tooltip("Ambience loop of the main menu and lobby (the forge fire). Empty: none. Levels take theirs from " +
                 "their LevelDefinition (FLOW-11).")]
        [SerializeField] private AudioClip _menuAmbience;
        [Tooltip("Seconds for the music to fade out when the loading screen starts to cover the screen.")]
        [SerializeField, Min(0f)] private float _fadeOutUnderLoading = 0.6f;
        [Header("Hurry (end of the shift)")]
        [Tooltip("In the last seconds of a shift, the music speeds up little by little (\"hurry!\").")]
        [SerializeField, Min(0f)] private float _hurryFrom = 30f;
        [Tooltip("Music speed when the time is up (1.12 = 12 % faster).")]
        [SerializeField, Range(1f, 1.5f)] private float _hurryPitch = 1.12f;

        private void OnEnable()
        {
            SceneManager.activeSceneChanged += HandleActiveSceneChanged;
            ShiftTimer.CurrentChanged += HandleShiftChanged;
            LoadingScreen.CoverStarted += HandleCoverStarted;
        }

        // Every machine reads the synced shift time: the music speeds up during the last seconds, and comes back to
        // normal when the shift ends or the level is left.
        private void Update()
        {
            var shift = ShiftTimer.Current;
            var pitch = 1f;
            if (shift != null && shift.State == ShiftState.Playing && _hurryFrom > 0f && shift.TimeLeft < _hurryFrom)
            {
                pitch = Mathf.Lerp(1f, _hurryPitch, 1f - shift.TimeLeft / _hurryFrom);
            }
            AudioManager.MusicPitch = pitch;
        }

        private void OnDisable()
        {
            AudioManager.MusicPitch = 1f;
            SceneManager.activeSceneChanged -= HandleActiveSceneChanged;
            ShiftTimer.CurrentChanged -= HandleShiftChanged;
            LoadingScreen.CoverStarted -= HandleCoverStarted;
        }

        private void Start()
        {
            PlayFor(SceneManager.GetActiveScene().name);
        }

        private void HandleActiveSceneChanged(Scene previous, Scene next)
        {
            PlayFor(next.name);
        }

        // The loading screen drops: fade out now unless the next scene keeps this track (menu → lobby). A level's
        // track is only known once its Shift spawns, so the music always fades out before a level.
        private void HandleCoverStarted(string nextScene)
        {
            var next = SceneMusic(nextScene);
            if (next == null || next != AudioManager.CurrentMusic)
            {
                AudioManager.StopMusic(_fadeOutUnderLoading);
            }
            if (SceneAmbience(nextScene) != AudioManager.CurrentAmbience)
            {
                AudioManager.StopAmbience(_fadeOutUnderLoading);
            }
        }

        // A level's Shift spawns (on every machine) a moment after its scene is loaded: it tells which level this is.
        private void HandleShiftChanged(ShiftTimer shift)
        {
            if (shift == null)
            {
                // Leaving the level: the next scene picks its own music.
                return;
            }
            var level = shift.Level;
            AudioManager.PlayMusic(level != null && level.Music != null ? level.Music : _defaultLevelMusic);
            AudioManager.PlayAmbience(level != null ? level.Ambience : null);
        }

        private void PlayFor(string sceneName)
        {
            var ambience = SceneAmbience(sceneName);
            if (ambience != null)
            {
                AudioManager.PlayAmbience(ambience);
            }
            else if (sceneName != SceneNames.Bootstrap && SceneMusic(sceneName) != null)
            {
                // A menu scene without ambience (world map): silence the last one. Levels set theirs with their Shift.
                AudioManager.StopAmbience();
            }
            var music = SceneMusic(sceneName);
            if (music != null)
            {
                AudioManager.PlayMusic(music);
                return;
            }
            if (sceneName == SceneNames.Bootstrap)
            {
                // Goes to the menu right away.
                return;
            }
            // A level: its Shift may already be there (otherwise HandleShiftChanged plays it when it spawns).
            // A scene without a Shift (test scene) keeps the current music.
            var shift = ShiftTimer.Current;
            if (shift != null && shift.gameObject.scene.name == sceneName)
            {
                HandleShiftChanged(shift);
            }
        }

        // The ambience of a menu scene (levels: from their LevelDefinition, see HandleShiftChanged).
        private AudioClip SceneAmbience(string sceneName)
        {
            return sceneName == SceneNames.Menu || sceneName == SceneNames.Lobby ? _menuAmbience : null;
        }

        // The track of a menu scene; null for Bootstrap and the levels (their track comes from their Shift).
        private AudioClip SceneMusic(string sceneName)
        {
            switch (sceneName)
            {
                case SceneNames.Menu:
                case SceneNames.Lobby:
                    return _menuMusic;
                case SceneNames.WorldMap:
                    return _worldMapMusic;
                case SceneNames.StoryIntro:
                    return _storyIntroMusic != null ? _storyIntroMusic : _worldMapMusic;
                default:
                    return null;
            }
        }
    }
}
