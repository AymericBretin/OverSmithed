using System;
using System.Collections.Generic;
using UnityEngine;

namespace OverSmithed.Core
{
    /// <summary>
    /// The clips and mix of every sound effect (<see cref="Sfx"/>). One asset (Settings/Audio/SoundLibrary), given
    /// to the <see cref="AudioManager"/> by the <see cref="SoundLibraryLoader"/> on App in the Bootstrap scene.
    /// Each sound: several clips (one picked at random, never the same twice in a row), a volume, a small random
    /// pitch change, and limits so a sound played very often (4 players hammering) stays pleasant.
    /// </summary>
    [CreateAssetMenu(menuName = "OverSmithed/Sound Library", fileName = "SoundLibrary")]
    public class SoundLibrary : ScriptableObject
    {
        [Serializable]
        public class Entry
        {
            public Sfx Id;
            [Tooltip("One is picked at random each time (never the same one twice in a row).")]
            public AudioClip[] Clips = Array.Empty<AudioClip>();
            [Range(0f, 1.5f)] public float Volume = 0.7f;
            [Tooltip("Random pitch change, ± this part (0.05 = ±5 %): the same sound played often does not sound like a machine.")]
            [Range(0f, 0.3f)] public float PitchJitter = 0.05f;
            [Tooltip("Shortest time (seconds) between two starts of this sound. Closer requests are skipped.")]
            [Min(0f)] public float MinInterval = 0.05f;
            [Tooltip("At most this many copies of this sound playing at the same time.")]
            [Min(1)] public int MaxVoices = 4;
            [Tooltip("Menu sounds: off, they still play while a local game is paused.")]
            public bool PausesWithGame = true;

            [NonSerialized] public int LastClip = -1;
        }

        [SerializeField] private List<Entry> _entries = new();

        private Dictionary<Sfx, Entry> _byId;

        public IReadOnlyList<Entry> Entries => _entries;

        /// <summary>The settings of <paramref name="id"/>, or null if it has no clip.</summary>
        public Entry Get(Sfx id)
        {
            if (_byId == null)
            {
                _byId = new Dictionary<Sfx, Entry>();
                foreach (var entry in _entries)
                {
                    if (entry != null && entry.Clips != null && entry.Clips.Length > 0)
                    {
                        _byId[entry.Id] = entry;
                    }
                }
            }
            return _byId.TryGetValue(id, out var found) ? found : null;
        }

        /// <summary>A random clip of <paramref name="entry"/>, not the one played last time when there are several.</summary>
        public static AudioClip PickClip(Entry entry)
        {
            var count = entry.Clips.Length;
            if (count == 1)
            {
                return entry.Clips[0];
            }
            var index = UnityEngine.Random.Range(0, count - 1);
            if (index >= entry.LastClip && entry.LastClip >= 0)
            {
                index++;
            }
            entry.LastClip = index;
            return entry.Clips[index];
        }

        private void OnEnable()
        {
            _byId = null;
        }

        private void OnValidate()
        {
            _byId = null;
            var seen = new HashSet<Sfx>();
            foreach (var entry in _entries)
            {
                if (entry != null && !seen.Add(entry.Id))
                {
                    Debug.LogWarning($"[SoundLibrary] '{entry.Id}' is in the list twice: only the last one is used.", this);
                }
            }
        }
    }
}
