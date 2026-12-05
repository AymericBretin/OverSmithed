using UnityEngine;

namespace OverSmithed.Core
{
    /// <summary>
    /// Local 2D playback for background music and overlapping sound effects. Music changes cross-fade: the old track
    /// fades out while the new one fades in (two music sources). Fades use unscaled time, so they also run while a
    /// local game is paused (time scale 0).
    /// </summary>
    public sealed class AudioManager : MonoBehaviour
    {
        /// <summary>Default fade-in of a new track, in seconds.</summary>
        public const float DefaultFadeIn = 1.5f;

        /// <summary>Default fade-out of the old track, in seconds.</summary>
        public const float DefaultFadeOut = 1f;

        // One music source with its own fade gain (0..1), multiplied by the music volume setting.
        private sealed class MusicChannel
        {
            public AudioSource Source;
            public float Gain;
            public float Target;
            public float Speed;

            public bool IsPlaying => Source.isPlaying;

            public void FadeTo(float target, float seconds)
            {
                Target = target;
                Speed = seconds > 0f ? 1f / seconds : float.PositiveInfinity;
            }
        }

        private static AudioManager _instance;
        private MusicChannel _music;      // the track asked for (fading in or playing)
        private MusicChannel _previous;   // the track being replaced (fading out)
        private AudioSource _effects;
        private float _musicVolume;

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

        /// <summary>The track asked for last (null after <see cref="StopMusic"/>).</summary>
        public static AudioClip CurrentMusic =>
            _instance != null && _instance._music.Target > 0f ? _instance._music.Source.clip : null;

        /// <summary>
        /// Turns a volume setting (slider 0..1) into a source volume. Ears hear volume on a log scale: a straight
        /// line would put all the useful range in the bottom of the slider. Squared ≈ −12 dB at half the slider.
        /// </summary>
        public static float SliderToVolume(float slider)
        {
            slider = Mathf.Clamp01(slider);
            return slider * slider;
        }

        /// <summary>Plays a local one-shot without interrupting music or other effects.</summary>
        public static void PlaySound(AudioClip clip)
        {
            if (clip != null && _instance != null)
            {
                _instance._effects.PlayOneShot(clip);
            }
        }

        /// <summary>
        /// Loops a track and cross-fades from the current one. The same track is not restarted: if it was fading
        /// out, it comes back up from where it is.
        /// </summary>
        public static void PlayMusic(AudioClip clip, float fadeIn = DefaultFadeIn, float fadeOut = DefaultFadeOut)
        {
            if (clip == null || _instance == null)
            {
                return;
            }
            _instance.Play(clip, fadeIn, fadeOut);
        }

        /// <summary>Fades the current track out, then stops it. Sound effects are not affected.</summary>
        public static void StopMusic(float fadeOut = DefaultFadeOut)
        {
            if (_instance == null)
            {
                return;
            }
            // The previous track (if any) is already fading out on its own.
            _instance._music.FadeTo(0f, fadeOut);
        }

        private void Play(AudioClip clip, float fadeIn, float fadeOut)
        {
            if (_music.Source.clip == clip && _music.IsPlaying)
            {
                _music.FadeTo(1f, fadeIn);
                return;
            }
            if (_previous.Source.clip == clip && _previous.IsPlaying)
            {
                // Coming back to the track that was fading out: swap, it fades back in from where it is.
                (_music, _previous) = (_previous, _music);
                _music.FadeTo(1f, fadeIn);
                _previous.FadeTo(0f, fadeOut);
                return;
            }

            // The current track becomes the previous one and fades out (a track still fading out is cut: it is
            // already almost silent).
            _previous.Source.Stop();
            (_music, _previous) = (_previous, _music);
            _previous.FadeTo(0f, fadeOut);

            _music.Source.clip = clip;
            _music.Gain = 0f;
            _music.FadeTo(1f, fadeIn);
            _music.Source.volume = 0f;
            _music.Source.Play();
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
            _music = new MusicChannel { Source = CreateSource(loop: true) };
            _previous = new MusicChannel { Source = CreateSource(loop: true) };
            _effects = CreateSource(loop: false);
            GameSettings.Changed += ApplyVolumes;
            ApplyVolumes();
        }

        private void Update()
        {
            UpdateChannel(_music);
            UpdateChannel(_previous);
        }

        private void UpdateChannel(MusicChannel channel)
        {
            if (!channel.IsPlaying)
            {
                return;
            }
            channel.Gain = Mathf.MoveTowards(channel.Gain, channel.Target, channel.Speed * Time.unscaledDeltaTime);
            if (channel.Gain <= 0f && channel.Target <= 0f)
            {
                channel.Source.Stop();
                channel.Source.clip = null;
                return;
            }
            // Fade on the squared gain too: a linear gain sounds like it drops fast, then lingers.
            channel.Source.volume = _musicVolume * channel.Gain * channel.Gain;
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
            _musicVolume = SliderToVolume(GameSettings.MusicVolume);
            _effects.volume = SliderToVolume(GameSettings.EffectsVolume);
            _music.Source.volume = _musicVolume * _music.Gain * _music.Gain;
            _previous.Source.volume = _musicVolume * _previous.Gain * _previous.Gain;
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
