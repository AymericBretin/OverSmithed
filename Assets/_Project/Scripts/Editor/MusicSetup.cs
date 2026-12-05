using System.Collections.Generic;
using System.Text;
using OverSmithed.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace OverSmithed.Editor
{
    /// <summary>
    /// Menu "OverSmithed/Audio/Set Up Music" (FLOW-12): sets the import settings of the tracks in Audio/Music
    /// (streamed, Vorbis, loaded in the background), adds the MusicDirector to App in the Bootstrap scene and gives it
    /// the tracks, and gives the Village level its track. Tracks are found by file name (RandomMind CC0 loops from
    /// OpenGameArt). Safe to run again: it only fills what it finds.
    /// </summary>
    internal static class MusicSetup
    {
        private const string MusicFolder = "Assets/_Project/Audio/Music";
        private const string BootstrapPath = "Assets/_Project/Scenes/Bootstrap.unity";
        private const string VillageLevelPath = "Assets/_Project/Settings/Levels/Level_1_Village.asset";

        // Part of the file name → what it is used for.
        private const string MenuTrack = "Old_Tower_Inn";
        private const string WorldMapTrack = "Bards_Tale";
        private const string VillageTrack = "Kings_Feast";
        private const string DefaultLevelTrack = "Minstrel_Dance";

        [MenuItem("OverSmithed/Audio/Set Up Music")]
        private static void SetUp()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorUtility.DisplayDialog("Music", "Stop Play Mode first.", "OK");
                return;
            }
            if (!AssetDatabase.IsValidFolder(MusicFolder))
            {
                EditorUtility.DisplayDialog("Music", $"Put the music files in {MusicFolder} first.", "OK");
                return;
            }

            var clips = new Dictionary<string, AudioClip>();
            foreach (var guid in AssetDatabase.FindAssets("t:AudioClip", new[] { MusicFolder }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                ConfigureImport(path);
                var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
                if (clip != null)
                {
                    clips[clip.name] = clip;
                }
            }

            var report = new StringBuilder();
            var menu = Find(clips, MenuTrack, report, "Menu / lobby");
            var worldMap = Find(clips, WorldMapTrack, report, "World map");
            var village = Find(clips, VillageTrack, report, "Level 1 Village");
            var defaultLevel = Find(clips, DefaultLevelTrack, report, "Other levels");

            // The Village level.
            var villageLevel = AssetDatabase.LoadAssetAtPath<ScriptableObject>(VillageLevelPath);
            if (villageLevel != null && village != null)
            {
                var serializedLevel = new SerializedObject(villageLevel);
                serializedLevel.FindProperty("_music").objectReferenceValue = village;
                serializedLevel.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(villageLevel);
                AssetDatabase.SaveAssets();
            }

            // The MusicDirector on App.
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                return;
            }
            var scene = EditorSceneManager.OpenScene(BootstrapPath, OpenSceneMode.Single);
            GameObject app = null;
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name == "App")
                {
                    app = root;
                }
            }
            if (app == null)
            {
                EditorUtility.DisplayDialog("Music", "No 'App' object found in the Bootstrap scene.", "OK");
                return;
            }
            var director = app.GetComponent<MusicDirector>();
            if (director == null)
            {
                director = app.AddComponent<MusicDirector>();
            }
            var serializedDirector = new SerializedObject(director);
            SetIfFound(serializedDirector, "_menuMusic", menu);
            SetIfFound(serializedDirector, "_worldMapMusic", worldMap);
            SetIfFound(serializedDirector, "_defaultLevelMusic", defaultLevel);
            serializedDirector.ApplyModifiedPropertiesWithoutUndo();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Selection.activeGameObject = app;

            EditorUtility.DisplayDialog("Music", "Done!\n\n" + report, "OK");
        }

        private static AudioClip Find(Dictionary<string, AudioClip> clips, string part, StringBuilder report, string use)
        {
            foreach (var pair in clips)
            {
                if (pair.Key.Contains(part))
                {
                    report.AppendLine($"✔ {use}: {pair.Key}");
                    return pair.Value;
                }
            }
            report.AppendLine($"✘ {use}: no file with \"{part}\" in its name");
            return null;
        }

        private static void SetIfFound(SerializedObject target, string property, AudioClip clip)
        {
            if (clip != null)
            {
                target.FindProperty(property).objectReferenceValue = clip;
            }
        }

        // Long tracks: streamed from disk (little memory), compressed, loaded without freezing the game.
        private static void ConfigureImport(string path)
        {
            if (!(AssetImporter.GetAtPath(path) is AudioImporter importer))
            {
                return;
            }
            var settings = importer.defaultSampleSettings;
            if (settings.loadType == AudioClipLoadType.Streaming &&
                settings.compressionFormat == AudioCompressionFormat.Vorbis && importer.loadInBackground)
            {
                return;
            }
            settings.loadType = AudioClipLoadType.Streaming;
            settings.compressionFormat = AudioCompressionFormat.Vorbis;
            settings.quality = 0.6f;
            importer.defaultSampleSettings = settings;
            importer.loadInBackground = true;
            importer.SaveAndReimport();
        }
    }
}
