using System.Collections.Generic;
using OverSmithed.Items;
using Unity.Netcode;
using UnityEngine;

namespace OverSmithed.Levels
{
    /// <summary>
    /// A pool of molten metal (Castle Forge level: the basin in front of the hearth). The metal is a box in this object's space; its top is the
    /// surface. Host: a free item that sinks under the surface melts (lost; a special item goes back to its counter).
    /// Every machine: a hiss of smoke and sparks where an item falls in (local look, no network data).
    /// Players never reach the metal: the edges have <see cref="Core.PlayerBarrier"/> walls.
    /// </summary>
    public class MoltenMetal : MonoBehaviour
    {
        [Tooltip("The metal box, in this object's local space. Its top is the surface.")]
        [SerializeField] private Vector3 _center = new(0f, -0.5f, 0f);
        [SerializeField] private Vector3 _size = new(2f, 0.6f, 10f);
        [Tooltip("An item melts once its bottom is this far under the surface (m).")]
        [SerializeField, Min(0f)] private float _meltDepth = 0.15f;
        [Header("Look (local)")]
        [Tooltip("Played where an item falls in.")]
        [SerializeField] private GameObject[] _hissPrefabs;
        [SerializeField, Min(0.1f)] private float _hissScale = 0.8f;

        private static readonly Collider[] Hits = new Collider[64];
        private readonly HashSet<NetworkItem> _inMetal = new();
        private readonly HashSet<NetworkItem> _seen = new();

        private Vector3 HalfSize => _size * 0.5f;

        private float SurfaceY => transform.TransformPoint(_center + Vector3.up * HalfSize.y).y;

        private void FixedUpdate()
        {
            var networkManager = NetworkManager.Singleton;
            if (networkManager == null || !networkManager.IsServer)
            {
                return;
            }
            var limit = SurfaceY - _meltDepth;
            var count = Overlap();
            for (var i = 0; i < count; i++)
            {
                var item = Hits[i].GetComponentInParent<NetworkItem>();
                if (item == null || !item.IsSpawned || !item.HasPhysics || item.transform.parent != null)
                {
                    continue;
                }
                if (Hits[i].bounds.min.y < limit)
                {
                    item.FellOff();
                }
            }
        }

        private void Update()
        {
            if (_hissPrefabs == null || _hissPrefabs.Length == 0)
            {
                return;
            }
            // Every machine: a hiss once per item that touches the surface.
            var surface = SurfaceY;
            _seen.Clear();
            var count = Overlap();
            for (var i = 0; i < count; i++)
            {
                var item = Hits[i].GetComponentInParent<NetworkItem>();
                if (item == null || item.transform.parent != null || !_seen.Add(item))
                {
                    continue;
                }
                if (Hits[i].bounds.min.y < surface && _inMetal.Add(item))
                {
                    var point = item.transform.position;
                    point.y = surface;
                    foreach (var prefab in _hissPrefabs)
                    {
                        if (prefab == null)
                        {
                            continue;
                        }
                        var hiss = Instantiate(prefab, point, Quaternion.identity);
                        hiss.transform.localScale *= _hissScale;
                        Destroy(hiss, 3f);
                    }
                }
            }
            _inMetal.RemoveWhere(item => item == null || !_seen.Contains(item));
        }

        private int Overlap()
        {
            var center = transform.TransformPoint(_center);
            var halfSize = Vector3.Scale(HalfSize + Vector3.up * 0.5f, transform.lossyScale);
            return Physics.OverlapBoxNonAlloc(center, halfSize, Hits, transform.rotation, ~0,
                QueryTriggerInteraction.Ignore);
        }

#if UNITY_EDITOR
        private void OnDrawGizmos()
        {
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = new Color(1f, 0.45f, 0.1f, 0.25f);
            Gizmos.DrawCube(_center, _size);
            Gizmos.color = new Color(1f, 0.45f, 0.1f, 1f);
            Gizmos.DrawWireCube(_center, _size);
        }
#endif
    }
}
