using OverSmithed.Core;
using OverSmithed.Levels;
using OverSmithed.WorldMap;
using UnityEditor;
using UnityEngine;

namespace OverSmithed.Editor
{
    /// <summary>Editor menu to go back to a new save (e.g. to see the story intro again), or to open every level.</summary>
    public static class SaveMenu
    {
        [MenuItem("OverSmithed/Reset Save (story intro plays again)", priority = 200)]
        private static void ResetSave()
        {
            GameProgress.ResetAll();
            Debug.Log("[Save] Back to a new save: the story intro plays again before level 1.");
        }

        [MenuItem("OverSmithed/Reset Best Stars and Coins", priority = 201)]
        private static void ResetRecords()
        {
            GameProgress.ResetRecords();
            Debug.Log("[Save] Best stars and coins of every level forgotten.");
        }

        /// <summary>
        /// Debug: every level can be played right away. A level opens when the one before it has a result, so every
        /// level not played yet (but the last one) gets a 0-star, 0-coin result: real best results are kept, and
        /// "Reset Best Stars and Coins" locks them again. Works in Edit Mode and in Play Mode (the map updates at once).
        /// </summary>
        [MenuItem("OverSmithed/Unlock All Levels", priority = 202)]
        private static void UnlockAllLevels()
        {
            var last = 0;
            foreach (var guid in AssetDatabase.FindAssets("t:" + nameof(LevelDefinition)))
            {
                var level = AssetDatabase.LoadAssetAtPath<LevelDefinition>(AssetDatabase.GUIDToAssetPath(guid));
                if (level != null)
                {
                    last = Mathf.Max(last, level.Number);
                }
            }
            if (last <= 1)
            {
                Debug.LogWarning("[Save] No level after level 1: nothing to unlock.");
                return;
            }

            var opened = 0;
            for (var number = 1; number < last; number++)
            {
                if (!GameProgress.TryGetBest(number, out _, out _))
                {
                    // RecordResult keeps the best of the old and new values: a real result is never lowered.
                    GameProgress.RecordResult(number, 0, 0);
                    opened++;
                }
            }

            // Play Mode on the world map: the host sends the new records to every machine right away.
            if (Application.isPlaying && LevelRecords.Current != null)
            {
                LevelRecords.Current.HostRefresh();
            }
            Debug.Log($"[Save] Levels 1 to {last} unlocked ({opened} level(s) marked as played with 0 stars).");
        }
    }
}
