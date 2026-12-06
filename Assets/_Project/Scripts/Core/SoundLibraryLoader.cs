using UnityEngine;

namespace OverSmithed.Core
{
    /// <summary>
    /// Gives the <see cref="SoundLibrary"/> to the <see cref="AudioManager"/>. Lives on App in the Bootstrap scene
    /// (kept for the whole session), like the <see cref="MusicDirector"/>.
    /// </summary>
    public class SoundLibraryLoader : MonoBehaviour
    {
        [SerializeField] private SoundLibrary _library;

        private void Awake()
        {
            if (_library != null)
            {
                AudioManager.Library = _library;
            }
        }
    }
}
