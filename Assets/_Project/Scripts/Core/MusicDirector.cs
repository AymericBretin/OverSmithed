using OverSmithed.Levels;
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

        private void OnEnable()
        {
            SceneManager.activeSceneChanged += HandleActiveSceneChanged;
            ShiftTimer.CurrentChanged += HandleShiftChanged;
        }

        private void OnDisable()
        {
            SceneManager.activeSceneChanged -= HandleActiveSceneChanged;
            ShiftTimer.CurrentChanged -= HandleShiftChanged;
        }

        private void Start()
        {
            PlayFor(SceneManager.GetActiveScene().name);
        }

        private void HandleActiveSceneChanged(Scene previous, Scene next)
        {
            PlayFor(next.name);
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
        }

        private void PlayFor(string sceneName)
        {
            switch (sceneName)
            {
                case SceneNames.Bootstrap:
                    // Goes to the menu right away.
                    return;
                case SceneNames.Menu:
                case SceneNames.Lobby:
                    AudioManager.PlayMusic(_menuMusic);
                    return;
                case SceneNames.WorldMap:
                    AudioManager.PlayMusic(_worldMapMusic);
                    return;
                case SceneNames.StoryIntro:
                    AudioManager.PlayMusic(_storyIntroMusic != null ? _storyIntroMusic : _worldMapMusic);
                    return;
                default:
                    // A level: its Shift may already be there (otherwise HandleShiftChanged plays it when it spawns).
                    // A scene without a Shift (test scene) keeps the current music.
                    var shift = ShiftTimer.Current;
                    if (shift != null && shift.gameObject.scene.name == sceneName)
                    {
                        HandleShiftChanged(shift);
                    }
                    return;
            }
        }
    }
}
