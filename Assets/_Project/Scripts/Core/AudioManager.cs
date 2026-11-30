using UnityEngine;

namespace OverSmithed.Core
{
    /// <summary>Local 2D playback for background music and overlapping sound effects.</summary>
    public sealed class AudioManager : MonoBehaviour
    {
        private static AudioManager _instance;
        private AudioSource _music;
        private AudioSource _effects;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _instance = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Initialize()
        {
            if (_instance == null)
            {
                new GameObject(nameof(AudioManager)).AddComponent<AudioManager>();
            }
        }

        /// <summary>Plays a local one-shot without interrupting music or other effects.</summary>
        public static void PlaySound(AudioClip clip)
        {
            if (clip != null && _instance != null)
            {
                _instance._effects.PlayOneShot(clip);
            }
        }

        /// <summary>Loops a track, replacing the current one. An already-playing track is left alone.</summary>
        public static void PlayMusic(AudioClip clip)
        {
            if (clip == null || _instance == null)
            {
                return;
            }

            var source = _instance._music;
            if (source.clip == clip && source.isPlaying)
            {
                return;
            }

            source.clip = clip;
            source.Play();
        }

        /// <summary>Stops the current track without affecting sound effects.</summary>
        public static void StopMusic()
        {
            if (_instance == null)
            {
                return;
            }

            _instance._music.Stop();
            _instance._music.clip = null;
        }

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(this);
                return;
            }

            _instance = this;
            DontDestroyOnLoad(gameObject);
            // Current playback is 2D. One listener covers every scene, including those without a camera listener.
            gameObject.AddComponent<AudioListener>();
            _music = CreateSource(loop: true);
            _effects = CreateSource(loop: false);
            GameSettings.Changed += ApplyVolumes;
            ApplyVolumes();
        }

        private AudioSource CreateSource(bool loop)
        {
            var source = gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0f;
            source.loop = loop;
            return source;
        }

        private void ApplyVolumes()
        {
            _music.volume = GameSettings.MusicVolume;
            _effects.volume = GameSettings.EffectsVolume;
        }

        private void OnDestroy()
        {
            GameSettings.Changed -= ApplyVolumes;
            if (_instance == this)
            {
                _instance = null;
            }
        }
    }
}
