using System.Collections.Generic;
using UnityEngine;

namespace OverSmithed.Core
{
    /// <summary>
    /// Local 2D playback for background music, ambience loops and sound effects. Music changes cross-fade: the old
    /// track fades out while the new one fades in (two music sources). Fades use unscaled time, so they also run while a
    /// local game is paused (time scale 0).
    /// Sound effects (FLOW-11): <see cref="Play"/> / <see cref="PlayAt"/> take a <see cref="Sfx"/> whose clips and mix
    /// are in the <see cref="SoundLibrary"/>. A sound played at a world position comes a bit more from the left or the
    /// right speaker depending on where it is on the screen (light stereo). Looping sounds (a furnace burning) are
    /// started with <see cref="StartLoop"/> and follow their object. Game sounds pause with a local pause; menu sounds
    /// don't. Everything is local: each machine plays its own sounds from what it sees, nothing goes on the network.
    /// </summary>
    public sealed class AudioManager : MonoBehaviour
    {
        /// <summary>Default fade-in of a new track, in seconds.</summary>
        public const float DefaultFadeIn = 1.5f;

        /// <summary>Default fade-out of the old track, in seconds.</summary>
        public const float DefaultFadeOut = 1f;

        // Sound effects playing at the same time, at most (the oldest is cut when all are busy).
        private const int EffectVoices = 24;

        // How far to the side a sound at the edge of the screen goes (0 = always centered, 1 = only one speaker).
        private const float StereoWidth = 0.6f;

        // Ambience loops sit under the music and the effects (part of the effects volume).
        private const float AmbienceLevel = 0.4f;

        // One looping source with its own fade gain (0..1), multiplied by its volume setting.
        private sealed class Channel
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

        // Two channels that cross-fade: the music, the ambience.
        private sealed class TrackPlayer
        {
            public Channel Current;   // the track asked for (fading in or playing)
            public Channel Previous;  // the track being replaced (fading out)

            public void Play(AudioClip clip, float fadeIn, float fadeOut)
            {
                if (Current.Source.clip == clip && Current.IsPlaying)
                {
                    Current.FadeTo(1f, fadeIn);
                    return;
                }
                if (Previous.Source.clip == clip && Previous.IsPlaying)
                {
                    // Coming back to the track that was fading out: swap, it fades back in from where it is.
                    (Current, Previous) = (Previous, Current);
                    Current.FadeTo(1f, fadeIn);
                    Previous.FadeTo(0f, fadeOut);
                    return;
                }

                // The current track becomes the previous one and fades out (a track still fading out is cut: it is
                // already almost silent).
                Previous.Source.Stop();
                (Current, Previous) = (Previous, Current);
                Previous.FadeTo(0f, fadeOut);

                Current.Source.clip = clip;
                Current.Gain = 0f;
                Current.FadeTo(1f, fadeIn);
                Current.Source.volume = 0f;
                Current.Source.Play();
            }

            public void Update(float volume)
            {
                UpdateChannel(Current, volume);
                UpdateChannel(Previous, volume);
            }

            public void Apply(float volume)
            {
                Current.Source.volume = volume * Current.Gain * Current.Gain;
                Previous.Source.volume = volume * Previous.Gain * Previous.Gain;
            }

            private static void UpdateChannel(Channel channel, float volume)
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
                channel.Source.volume = volume * channel.Gain * channel.Gain;
            }
        }

        // One sound effect source.
        private sealed class Voice
        {
            public AudioSource Source;
            public SoundLibrary.Entry Entry;
            public float StartedAt;
            public bool Paused;

            public bool Busy => Source.isPlaying || Paused;
        }

        /// <summary>
        /// A looping sound started by <see cref="StartLoop"/>. Change <see cref="Volume"/> / <see cref="Pitch"/> any
        /// time; <see cref="Stop"/> fades it out (the handle is then dead: start a new loop to play it again).
        /// </summary>
        public sealed class SoundLoop
        {
            internal AudioSource Source;
            internal SoundLibrary.Entry Entry;
            internal Transform Follow;
            internal float Gain;
            internal float Target = 1f;
            internal float Speed;
            internal bool Paused;

            /// <summary>0..1 (or a bit more), on top of the library volume.</summary>
            public float Volume = 1f;

            public float Pitch = 1f;

            /// <summary>False once stopped (faded out or not).</summary>
            public bool IsActive { get; internal set; } = true;

            /// <summary>Fades the loop out, then frees it.</summary>
            public void Stop(float fadeOut = 0.3f)
            {
                Target = 0f;
                Speed = fadeOut > 0f ? 1f / fadeOut : float.PositiveInfinity;
                IsActive = false;
            }
        }

        private static AudioManager _instance;

        /// <summary>The sound effects (set by <see cref="SoundLibraryLoader"/> in the Bootstrap scene).</summary>
        public static SoundLibrary Library { get; set; }

        private TrackPlayer _music;
        private TrackPlayer _ambience;
        private readonly List<Voice> _voices = new();
        private readonly List<SoundLoop> _loops = new();
        private readonly Stack<AudioSource> _freeLoopSources = new();
        private readonly Dictionary<Sfx, float> _lastStart = new();
        private float _musicVolume;
        private float _effectsVolume;
        private bool _gamePaused;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _instance = null;
            Library = null;
            MusicPitch = 1f;
        }

        /// <summary>
        /// Speed of the music (1 = normal; 1.1 = 10 % faster and a bit higher). The music sources follow it smoothly.
        /// Set by <see cref="MusicDirector"/> at the end of a shift ("hurry!").
        /// </summary>
        public static float MusicPitch { get; set; } = 1f;

        private float _shownMusicPitch = 1f;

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
            _instance != null && _instance._music.Current.Target > 0f ? _instance._music.Current.Source.clip : null;

        /// <summary>
        /// Turns a volume setting (slider 0..1) into a source volume. Ears hear volume on a log scale: a straight
        /// line would put all the useful range in the bottom of the slider. Squared ≈ −12 dB at half the slider.
        /// </summary>
        public static float SliderToVolume(float slider)
        {
            slider = Mathf.Clamp01(slider);
            return slider * slider;
        }

        // ---------- Sound effects ----------

        /// <summary>Plays a local one-shot without interrupting music or other effects.</summary>
        public static void PlaySound(AudioClip clip)
        {
            if (clip != null && _instance != null)
            {
                _instance.StartVoice(null, clip, 1f, 1f, 0f, 0f);
            }
        }

        /// <summary>Plays a sound effect in the middle (menus, HUD).</summary>
        public static void Play(Sfx id, float volume = 1f, float pitch = 1f)
        {
            if (_instance != null)
            {
                _instance.PlayEffect(id, 0f, volume, pitch, 0f);
            }
        }

        /// <summary>
        /// Plays a sound effect made at <paramref name="worldPosition"/>: it comes a bit more from the side of the
        /// screen where it is. <paramref name="delay"/> (seconds) waits before playing (to land with an animation).
        /// </summary>
        public static void PlayAt(Sfx id, Vector3 worldPosition, float volume = 1f, float pitch = 1f, float delay = 0f)
        {
            if (_instance != null)
            {
                _instance.PlayEffect(id, PanFor(worldPosition), volume, pitch, delay);
            }
        }

        /// <summary>
        /// Starts a looping sound that follows <paramref name="follow"/> (its stereo side). Null if the sound has no
        /// clip. Stop it with <see cref="SoundLoop.Stop"/> (for example in OnDisable).
        /// </summary>
        public static SoundLoop StartLoop(Sfx id, Transform follow, float volume = 1f, float fadeIn = 0.25f)
        {
            var entry = Library != null ? Library.Get(id) : null;
            if (_instance == null || entry == null)
            {
                return null;
            }
            return _instance.CreateLoop(entry, follow, volume, fadeIn);
        }

        // ---------- Ambience ----------

        /// <summary>The ambience asked for last (null after <see cref="StopAmbience"/>).</summary>
        public static AudioClip CurrentAmbience =>
            _instance != null && _instance._ambience.Current.Target > 0f ? _instance._ambience.Current.Source.clip : null;

        /// <summary>Loops an ambience (river, wind...) at the effects volume, cross-fading from the current one.</summary>
        public static void PlayAmbience(AudioClip clip, float fadeIn = 2f, float fadeOut = DefaultFadeOut)
        {
            if (_instance == null)
            {
                return;
            }
            if (clip == null)
            {
                StopAmbience(fadeOut);
                return;
            }
            _instance._ambience.Play(clip, fadeIn, fadeOut);
        }

        /// <summary>Fades the ambience out, then stops it.</summary>
        public static void StopAmbience(float fadeOut = DefaultFadeOut)
        {
            if (_instance != null)
            {
                _instance._ambience.Current.FadeTo(0f, fadeOut);
            }
        }

        // ---------- Music ----------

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
            _instance._music.Play(clip, fadeIn, fadeOut);
        }

        /// <summary>Fades the current track out, then stops it. Sound effects are not affected.</summary>
        public static void StopMusic(float fadeOut = DefaultFadeOut)
        {
            if (_instance == null)
            {
                return;
            }
            // The previous track (if any) is already fading out on its own.
            _instance._music.Current.FadeTo(0f, fadeOut);
        }

        // ---------- Inside ----------

        // -StereoWidth (left) .. +StereoWidth (right), from where the position is on the screen.
        private static float PanFor(Vector3 worldPosition)
        {
            var camera = Camera.main;
            if (camera == null)
            {
                return 0f;
            }
            var viewport = camera.WorldToViewportPoint(worldPosition);
            if (viewport.z <= 0f)
            {
                return 0f;
            }
            return Mathf.Clamp((viewport.x - 0.5f) * 2f, -1f, 1f) * StereoWidth;
        }

        private void PlayEffect(Sfx id, float pan, float volume, float pitch, float delay)
        {
            var entry = Library != null ? Library.Get(id) : null;
            if (entry == null || volume <= 0f)
            {
                return;
            }
            // Too soon after the last one, or too many already playing: skipped (a burst of the same sound is noise).
            var now = Time.unscaledTime;
            if (_lastStart.TryGetValue(id, out var last) && now - last < entry.MinInterval)
            {
                return;
            }
            var playing = 0;
            foreach (var voice in _voices)
            {
                if (voice.Entry == entry && voice.Busy)
                {
                    playing++;
                }
            }
            if (playing >= entry.MaxVoices)
            {
                return;
            }
            _lastStart[id] = now;
            var jitter = entry.PitchJitter > 0f ? Random.Range(-entry.PitchJitter, entry.PitchJitter) : 0f;
            StartVoice(entry, SoundLibrary.PickClip(entry), entry.Volume * volume, pitch * (1f + jitter), pan, delay);
        }

        private void StartVoice(SoundLibrary.Entry entry, AudioClip clip, float volume, float pitch, float pan, float delay)
        {
            // A free source, else the one that started first (the most likely to be almost over).
            Voice chosen = null;
            foreach (var voice in _voices)
            {
                if (!voice.Busy)
                {
                    chosen = voice;
                    break;
                }
                if (chosen == null || voice.StartedAt < chosen.StartedAt)
                {
                    chosen = voice;
                }
            }
            var source = chosen.Source;
            source.Stop();
            chosen.Entry = entry;
            chosen.StartedAt = Time.unscaledTime;
            chosen.Paused = false;
            source.clip = clip;
            source.volume = _effectsVolume * volume;
            source.pitch = pitch;
            source.panStereo = pan;
            if (delay > 0f)
            {
                source.PlayDelayed(delay);
            }
            else
            {
                source.Play();
            }
            // A game sound started while a local game is paused waits for the end of the pause.
            if (_gamePaused && PausesWithGame(entry))
            {
                source.Pause();
                chosen.Paused = true;
            }
        }

        private static bool PausesWithGame(SoundLibrary.Entry entry) => entry != null && entry.PausesWithGame;

        private SoundLoop CreateLoop(SoundLibrary.Entry entry, Transform follow, float volume, float fadeIn)
        {
            var source = _freeLoopSources.Count > 0 ? _freeLoopSources.Pop() : CreateSource(loop: true);
            var loop = new SoundLoop
            {
                Source = source,
                Entry = entry,
                Follow = follow,
                Volume = volume,
                Gain = 0f,
                Speed = fadeIn > 0f ? 1f / fadeIn : float.PositiveInfinity,
            };
            var clip = SoundLibrary.PickClip(entry);
            source.clip = clip;
            source.volume = 0f;
            source.pitch = 1f;
            source.panStereo = follow != null ? PanFor(follow.position) : 0f;
            source.Play();
            // Two furnaces started together must not play the exact same crackles.
            source.time = Random.Range(0f, clip.length * 0.9f);
            if (_gamePaused && entry.PausesWithGame)
            {
                source.Pause();
                loop.Paused = true;
            }
            _loops.Add(loop);
            return loop;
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
            _music = new TrackPlayer
            {
                Current = new Channel { Source = CreateSource(loop: true) },
                Previous = new Channel { Source = CreateSource(loop: true) },
            };
            _ambience = new TrackPlayer
            {
                Current = new Channel { Source = CreateSource(loop: true) },
                Previous = new Channel { Source = CreateSource(loop: true) },
            };
            for (var i = 0; i < EffectVoices; i++)
            {
                _voices.Add(new Voice { Source = CreateSource(loop: false) });
            }
            GameSettings.Changed += ApplyVolumes;
            ApplyVolumes();
        }

        private void Update()
        {
            _music.Update(_musicVolume);
            UpdateMusicPitch();
            _ambience.Update(_effectsVolume * AmbienceLevel);
            UpdatePause();
            UpdateLoops();
        }

        // The music speeds up / slows down smoothly (no jump), in real time.
        private void UpdateMusicPitch()
        {
            var target = Mathf.Clamp(MusicPitch, 0.5f, 2f);
            if (Mathf.Approximately(_shownMusicPitch, target))
            {
                return;
            }
            _shownMusicPitch = Mathf.MoveTowards(_shownMusicPitch, target, 0.25f * Time.unscaledDeltaTime);
            _music.Current.Source.pitch = _shownMusicPitch;
            _music.Previous.Source.pitch = _shownMusicPitch;
        }

        // A local pause (time stopped) pauses the game sounds; menu sounds keep playing.
        private void UpdatePause()
        {
            var paused = GamePause.IsTimeStopped;
            if (paused == _gamePaused)
            {
                return;
            }
            _gamePaused = paused;
            foreach (var voice in _voices)
            {
                if (paused && voice.Source.isPlaying && PausesWithGame(voice.Entry))
                {
                    voice.Source.Pause();
                    voice.Paused = true;
                }
                else if (!paused && voice.Paused)
                {
                    voice.Source.UnPause();
                    voice.Paused = false;
                }
            }
            foreach (var loop in _loops)
            {
                if (paused && loop.Entry.PausesWithGame && !loop.Paused)
                {
                    loop.Source.Pause();
                    loop.Paused = true;
                }
                else if (!paused && loop.Paused)
                {
                    loop.Source.UnPause();
                    loop.Paused = false;
                }
            }
        }

        private void UpdateLoops()
        {
            for (var i = _loops.Count - 1; i >= 0; i--)
            {
                var loop = _loops[i];
                if (loop.Paused)
                {
                    continue;
                }
                // The object went away without stopping its loop: fade out.
                if (loop.IsActive && loop.Follow == null && !ReferenceEquals(loop.Follow, null))
                {
                    loop.Stop();
                }
                loop.Gain = Mathf.MoveTowards(loop.Gain, loop.Target, loop.Speed * Time.unscaledDeltaTime);
                if (loop.Gain <= 0f && loop.Target <= 0f)
                {
                    loop.Source.Stop();
                    loop.Source.clip = null;
                    _freeLoopSources.Push(loop.Source);
                    _loops.RemoveAt(i);
                    continue;
                }
                var source = loop.Source;
                source.volume = _effectsVolume * loop.Entry.Volume * Mathf.Max(0f, loop.Volume) * loop.Gain * loop.Gain;
                source.pitch = loop.Pitch;
                if (loop.Follow != null)
                {
                    source.panStereo = PanFor(loop.Follow.position);
                }
            }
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
            _effectsVolume = SliderToVolume(GameSettings.EffectsVolume);
            _music.Apply(_musicVolume);
            _ambience.Apply(_effectsVolume * AmbienceLevel);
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
