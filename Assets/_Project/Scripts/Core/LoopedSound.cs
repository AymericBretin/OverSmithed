using UnityEngine;

namespace OverSmithed.Core
{
    /// <summary>
    /// A looping sound that plays while something is true (a furnace burning, a wheel spinning). Call
    /// <see cref="Update"/> every frame with the condition; call <see cref="Stop"/> in OnDisable.
    /// </summary>
    public sealed class LoopedSound
    {
        private readonly Sfx _id;
        private AudioManager.SoundLoop _loop;

        public LoopedSound(Sfx id)
        {
            _id = id;
        }

        public bool IsPlaying => _loop != null && _loop.IsActive;

        public void Update(bool on, Transform follow, float volume = 1f, float pitch = 1f, float fadeIn = 0.25f,
            float fadeOut = 0.35f)
        {
            if (!on)
            {
                Stop(fadeOut);
                return;
            }
            if (!IsPlaying)
            {
                _loop = AudioManager.StartLoop(_id, follow, volume, fadeIn);
            }
            if (_loop != null)
            {
                _loop.Volume = volume;
                _loop.Pitch = pitch;
            }
        }

        public void Stop(float fadeOut = 0.35f)
        {
            if (_loop != null)
            {
                _loop.Stop(fadeOut);
                _loop = null;
            }
        }
    }
}
