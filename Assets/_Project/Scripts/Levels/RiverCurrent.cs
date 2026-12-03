using System.Collections.Generic;
using OverSmithed.Items;
using Unity.Netcode;
using UnityEngine;

namespace OverSmithed.Levels
{
    /// <summary>
    /// A river that carries the items falling in it (Forest level). The water is a box in this object's space:
    /// the current flows along +Z (local). Host: free items in the water float at the surface and drift downstream;
    /// at the downstream end they are lost (a special item like the water bucket goes back to its counter).
    /// Every machine: a splash where an item falls in (local look, no network data).
    /// Players never reach the water: the banks have <see cref="Core.PlayerBarrier"/> walls.
    /// </summary>
    public class RiverCurrent : MonoBehaviour
    {
        [Tooltip("The water box, in this object's local space. Its top is the water surface. The current flows to +Z.")]
        [SerializeField] private Vector3 _center = new(0f, -0.6f, 0f);
        [SerializeField] private Vector3 _size = new(2f, 0.6f, 10f);
        [Header("Current (host)")]
        [Tooltip("Speed of the current (m/s).")]
        [SerializeField, Min(0f)] private float _flowSpeed = 1.6f;
        [Tooltip("A floating item's bottom sits this far under the surface (m).")]
        [SerializeField, Min(0f)] private float _floatDepth = 0.12f;
        [Tooltip("How strongly an item is pulled up to its floating height (1/s).")]
        [SerializeField, Min(0f)] private float _buoyancy = 5f;
        [Tooltip("Pull toward the middle of the river (1/s), so items never get stuck along a bank.")]
        [SerializeField, Min(0f)] private float _centerPull = 0.8f;
        [Tooltip("Small up and down bob of floating items (m/s).")]
        [SerializeField, Min(0f)] private float _bob = 0.12f;
        [Header("Look (local)")]
        [Tooltip("Played where an item falls in the water.")]
        [SerializeField] private GameObject _splashPrefab;
        [SerializeField, Min(0.1f)] private float _splashScale = 0.7f;

        private static readonly Collider[] Hits = new Collider[64];
        private readonly HashSet<NetworkItem> _inWater = new();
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

            var surface = SurfaceY;
            var flow = transform.forward * _flowSpeed;
            var count = Overlap();
            for (var i = 0; i < count; i++)
            {
                var item = Hits[i].GetComponentInParent<NetworkItem>();
                if (item == null || !item.IsSpawned || !item.HasPhysics || item.transform.parent != null)
                {
                    continue;
                }
                var local = transform.InverseTransformPoint(item.transform.position) - _center;
                if (local.z < -HalfSize.z || local.z > HalfSize.z)
                {
                    continue;
                }
                // Downstream end: the river took it.
                if (local.z > HalfSize.z - 0.3f)
                {
                    item.FellOff();
                    continue;
                }
                var bottom = Hits[i].bounds.min.y;
                if (bottom > surface)
                {
                    continue; // still flying over the river
                }

                var velocity = flow;
                velocity += transform.right * (-local.x * _centerPull);
                var target = surface - _floatDepth;
                var phase = (item.NetworkObjectId % 7) * 0.9f;
                velocity.y = Mathf.Clamp((target - bottom) * _buoyancy, -2f, 2f)
                             + Mathf.Sin(Time.time * 2.4f + phase) * _bob;
                item.Drift(velocity);
            }
        }

        private void Update()
        {
            if (_splashPrefab == null)
            {
                return;
            }
            // Every machine: a splash once per item that goes under the surface.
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
                if (Hits[i].bounds.min.y < surface && _inWater.Add(item))
                {
                    var point = item.transform.position;
                    point.y = surface;
                    var splash = Instantiate(_splashPrefab, point, Quaternion.identity);
                    splash.transform.localScale *= _splashScale;
                    Destroy(splash, 3f);
                }
            }
            _inWater.RemoveWhere(item => item == null || !_seen.Contains(item));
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
            Gizmos.color = new Color(0.2f, 0.6f, 1f, 0.25f);
            Gizmos.DrawCube(_center, _size);
            Gizmos.color = new Color(0.2f, 0.6f, 1f, 1f);
            Gizmos.DrawWireCube(_center, _size);
            // Flow arrow.
            var from = _center + Vector3.up * HalfSize.y;
            Gizmos.DrawLine(from - Vector3.forward * HalfSize.z, from + Vector3.forward * HalfSize.z);
            Gizmos.DrawLine(from + Vector3.forward * HalfSize.z, from + new Vector3(-0.4f, 0f, HalfSize.z - 0.6f));
            Gizmos.DrawLine(from + Vector3.forward * HalfSize.z, from + new Vector3(0.4f, 0f, HalfSize.z - 0.6f));
        }
#endif
    }
}
