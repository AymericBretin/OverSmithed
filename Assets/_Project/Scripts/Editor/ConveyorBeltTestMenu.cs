using System.Collections.Generic;
using OverSmithed.Core;
using OverSmithed.Counters;
using OverSmithed.Items;
using OverSmithed.Players;
using Unity.Netcode;
using UnityEditor;
using UnityEngine;

namespace OverSmithed.Editor
{
    /// <summary>
    /// Debug menu "OverSmithed/Test/Spawn Conveyor Belts (host)": in Play Mode, in a level, the host spawns two rows of
    /// conveyor belts on free floor near the first player:
    /// - an L row (3 belts, a corner, 2 belts) whose end drops the items on the floor;
    /// - a straight row of 3 belts that feeds a counter or a station.
    /// They are real network objects, so online clients see them too. Nothing is saved: they go away when Play Mode
    /// stops. To test a precise layout, drag the ConveyorBelt prefab into the scene instead (and don't save it).
    /// </summary>
    internal static class ConveyorBeltTestMenu
    {
        private const string MenuPath = "OverSmithed/Test/Spawn Conveyor Belts (host)";
        private const string BeltPrefabPath = "Assets/_Project/Prefabs/Stations/ConveyorBelt.prefab";

        private static readonly Vector3[] Directions = { Vector3.forward, Vector3.right, Vector3.back, Vector3.left };

        [MenuItem(MenuPath, priority = 140)]
        private static void SpawnBelts()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(BeltPrefabPath);
            var area = Object.FindAnyObjectByType<PlayArea>();
            if (prefab == null || area == null)
            {
                Debug.LogWarning("[ConveyorBeltTest] Open a level first (no PlayArea found), or the belt prefab moved.");
                return;
            }
            var around = NetworkPlayer.Spawned.Count > 0 ? NetworkPlayer.Spawned[0].transform.position : area.transform.position;
            SpawnLRow(prefab, area.Bounds, around);
            SpawnFeedRow(prefab, around);
        }

        [MenuItem(MenuPath, true)]
        private static bool SpawnBeltsValidate()
        {
            return EditorApplication.isPlaying && NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer;
        }

        // 3 belts along a direction, then 2 after a right turn. Needs a free cell before the first one (to load it)
        // and after the last one (where items fall).
        private static void SpawnLRow(GameObject prefab, Bounds area, Vector3 around)
        {
            var bestDistance = float.MaxValue;
            List<(Vector3, Vector3)> best = null;
            for (var x = Mathf.Floor(area.min.x) + 0.5f; x < area.max.x; x++)
            {
                for (var z = Mathf.Floor(area.min.z) + 0.5f; z < area.max.z; z++)
                {
                    var start = new Vector3(x, area.min.y, z);
                    foreach (var first in Directions)
                    {
                        var distance = (start - around).sqrMagnitude;
                        if (distance >= bestDistance)
                        {
                            continue;
                        }
                        var turn = Vector3.Cross(Vector3.up, first);
                        var row = new List<(Vector3, Vector3)>();
                        var cell = start;
                        for (var i = 0; i < 3; i++, cell += first)
                        {
                            row.Add((cell, first));
                        }
                        for (var i = 0; i < 2; i++, cell += turn)
                        {
                            row.Add((cell, turn));
                        }
                        if (IsFreeCell(start - first) && IsFreeCell(cell) && AreFree(row))
                        {
                            best = row;
                            bestDistance = distance;
                        }
                    }
                }
            }
            Spawn(prefab, best, "an L row whose end drops items on the floor");
        }

        // 3 belts in a line that end against a 1 x 1 counter or station (not a belt), and a free cell to load them.
        private static void SpawnFeedRow(GameObject prefab, Vector3 around)
        {
            var bestDistance = float.MaxValue;
            List<(Vector3, Vector3)> best = null;
            Counter bestTarget = null;
            foreach (var counter in Object.FindObjectsByType<Counter>())
            {
                if (counter is ConveyorBelt || !counter.TryGetComponent<BoxCollider>(out var box)
                    || box.size.x > 1.1f || box.size.z > 1.1f)
                {
                    continue;
                }
                var position = counter.transform.position;
                foreach (var away in Directions)
                {
                    var distance = (position - around).sqrMagnitude;
                    if (distance >= bestDistance)
                    {
                        continue;
                    }
                    var row = new List<(Vector3, Vector3)>();
                    for (var i = 3; i >= 1; i--)
                    {
                        row.Add((position + away * i, -away));
                    }
                    if (IsFreeCell(position + away * 4) && AreFree(row))
                    {
                        best = row;
                        bestTarget = counter;
                        bestDistance = distance;
                    }
                }
            }
            Spawn(prefab, best, bestTarget != null ? "a row that feeds " + bestTarget.name : "");
        }

        private static void Spawn(GameObject prefab, List<(Vector3 cell, Vector3 forward)> row, string what)
        {
            if (row == null)
            {
                Debug.LogWarning("[ConveyorBeltTest] No free floor for " + (string.IsNullOrEmpty(what) ? "a row that feeds a counter" : what) + ".");
                return;
            }
            foreach (var (cell, forward) in row)
            {
                var belt = Object.Instantiate(prefab, cell, Quaternion.LookRotation(forward));
                belt.name = "ConveyorBelt_Test";
                belt.GetComponent<NetworkObject>().Spawn(destroyWithScene: true);
            }
            // The next search must see these belts.
            Physics.SyncTransforms();
            Debug.Log($"[ConveyorBeltTest] Spawned {what}, starting at {row[0].cell}.");
        }

        private static bool AreFree(List<(Vector3 cell, Vector3 forward)> row)
        {
            foreach (var (cell, _) in row)
            {
                if (!IsFreeCell(cell))
                {
                    return false;
                }
            }
            return true;
        }

        private static bool IsFreeCell(Vector3 cell)
        {
            // Floor under the cell.
            if (!Physics.Raycast(cell + Vector3.up * 1.5f, Vector3.down, out var hit, 2f, ~0, QueryTriggerInteraction.Ignore)
                || hit.point.y > cell.y + 0.15f)
            {
                return false;
            }
            // Nothing standing on it (players and loose items do not count).
            var hits = Physics.OverlapBox(cell + Vector3.up * 0.6f, new Vector3(0.45f, 0.45f, 0.45f), Quaternion.identity,
                ~0, QueryTriggerInteraction.Ignore);
            foreach (var collider in hits)
            {
                if (collider.GetComponentInParent<NetworkPlayer>() == null && collider.GetComponentInParent<NetworkItem>() == null)
                {
                    return false;
                }
            }
            return true;
        }
    }
}
