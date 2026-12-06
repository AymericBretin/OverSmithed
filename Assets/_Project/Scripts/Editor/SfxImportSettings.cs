using UnityEditor;
using UnityEngine;

namespace OverSmithed.Editor
{
    /// <summary>
    /// Import settings of the sound effects (Audio/Sfx, FLOW-11): short sounds are decompressed when loaded (no delay
    /// or CPU cost when played, they are tiny); long loops and ambiences stay compressed in memory. The files are
    /// already mono and at the same loudness (made by the sound script), so nothing else changes.
    /// </summary>
    public class SfxImportSettings : AssetPostprocessor
    {
        private const string Folder = "Assets/_Project/Audio/Sfx/";

        private void OnPreprocessAudio()
        {
            if (!assetPath.StartsWith(Folder))
            {
                return;
            }
            var importer = (AudioImporter)assetImporter;
            var isLong = assetPath.Contains("/Ambience/") || assetPath.EndsWith("_Loop.ogg");
            var settings = importer.defaultSampleSettings;
            settings.loadType = isLong ? AudioClipLoadType.CompressedInMemory : AudioClipLoadType.DecompressOnLoad;
            settings.compressionFormat = AudioCompressionFormat.Vorbis;
            settings.quality = 0.7f;
            settings.preloadAudioData = true;
            importer.defaultSampleSettings = settings;
            importer.loadInBackground = false;
        }
    }
}
