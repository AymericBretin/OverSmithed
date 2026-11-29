using OverSmithed.Interaction;
using OverSmithed.Items;
using Unity.Netcode.Components;
using UnityEngine;

namespace OverSmithed.Counters
{
    /// <summary>A one-item counter with a moving surface. Only the host moves the existing network item.</summary>
    [DisallowMultipleComponent]
    public sealed class ConveyorBelt : Counter
    {
        [SerializeField, Min(0f), Tooltip("Item travel speed in world metres per second.")]
        private float _speed = 0.85f;

        [SerializeField, Tooltip("Where the item stops. Item Point on the counter is the belt entrance.")]
        private Transform _endPoint;

        protected override bool AcceptsOntoItem => false;

        protected override void Awake()
        {
            base.Awake();
            GetComponent<Interactable>().InteractionAnchor = () =>
            {
                var item = Item;
                return item != null ? item.transform.position : ItemPoint.position;
            };
        }

        // A player loads the entrance; a free item landing from above joins where it landed.
        protected override void PlaceItemAtSurface(NetworkItem item)
        {
            var position = GetPlacementPosition(item);
            item.StopPhysics();
            var pose = item.transform;
            if (item.TryGetComponent<NetworkTransform>(out var sync))
            {
                // The item may have just left a player's local transform space. Send a full world pose before
                // forward-only travel, or the client can retain an offset along the axes the belt never changes.
                sync.Teleport(position, ItemPoint.rotation, pose.localScale);
            }
            else
            {
                pose.SetPositionAndRotation(position, ItemPoint.rotation);
            }
        }

        private Vector3 GetPlacementPosition(NetworkItem item)
        {
            var start = ItemPoint.position;
            if (!item.HasPhysics || _endPoint == null)
            {
                return start;
            }
            var track = _endPoint.position - start;
            var lengthSquared = track.sqrMagnitude;
            return lengthSquared > 0.000001f
                ? start + track * Mathf.Clamp01(Vector3.Dot(item.transform.position - start, track) / lengthSquared)
                : start;
        }

        private void FixedUpdate()
        {
            if (!IsServer || !IsSpawned || _endPoint == null || _speed <= 0f)
            {
                return;
            }
            var item = Item;
            if (item == null)
            {
                return;
            }
            var current = item.transform.position;
            var next = Vector3.MoveTowards(current, _endPoint.position, _speed * Time.fixedDeltaTime);
            if (!current.Equals(next))
            {
                item.transform.position = next;
            }
        }

        private void OnDrawGizmosSelected()
        {
            if (_endPoint == null)
            {
                return;
            }
            Gizmos.color = Color.yellow;
            Gizmos.DrawLine(ItemPoint.position, _endPoint.position);
            Gizmos.DrawWireSphere(_endPoint.position, 0.12f);
        }
    }
}
