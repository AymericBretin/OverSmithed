using OverSmithed.Items;
using OverSmithed.Orders;
using OverSmithed.Players;
using Unity.Netcode.Components;
using UnityEngine;

namespace OverSmithed.Counters
{
    /// <summary>
    /// One conveyor belt cell (1 x 1 m): a counter that carries its item toward its front (+Z). Put several in a row
    /// (turned to make corners). At the front edge the item goes onto what is in front:
    /// - another belt, a counter or a station that takes it (a tray takes a part, the delivery point a finished tray,
    ///   the trash bin anything);
    /// - something that refuses it (full counter, wall, crate): the item waits, and the belts behind fill up and wait;
    /// - nothing (floor): the item falls off.
    /// Players use it like a counter (put, take, throw onto it). Only the host moves the items; their NetworkTransform
    /// shows them on the other machines (no extra network data). <see cref="ConveyorBeltVisual"/> scrolls the slats.
    /// Test it in a level with the menu OverSmithed/Test/Spawn Conveyor Belts (host).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ConveyorBelt : Counter
    {
        private const float HalfCell = 0.5f;
        private const float OnLine = 0.001f;

        [SerializeField, Min(0f), Tooltip("Item speed in meters per second (1 = one cell per second). 0 = stopped.")]
        private float _speed = 1f;
        [Tooltip("Speed (m/s) of an item that falls off the end of the row.")]
        [SerializeField, Min(0f)] private float _fallOffSpeed = 1.2f;
        [Tooltip("A landing item stays at least this far (m) from the belt's sides, so it never hangs over the edge.")]
        [SerializeField, Range(0f, 0.5f)] private float _landingMargin = 0.15f;

        private static readonly Collider[] Hits = new Collider[16];

        // The item comes from the belt behind: it keeps its place and turn (no jump to the item point).
        private bool _receivingFromBelt;
        // The item that just fell off: it must not land straight back on this belt.
        private NetworkItem _droppedItem;
        private float _droppedTime;

        /// <summary>Item speed (m/s). The slats scroll at this speed.</summary>
        public float Speed => _speed;

        protected override bool AcceptsOntoItem => false;

        // Items roll from belt to belt: no "put down" sound on each cell.
        protected override bool PlaysPlaceSound => false;

        protected override bool Accepts(NetworkItem item)
        {
            return item != _droppedItem || Time.time - _droppedTime > 0.6f;
        }

        protected override void PlaceItemAtSurface(NetworkItem item)
        {
            var landed = item.HasPhysics;
            item.StopPhysics();
            var point = ItemPoint;
            var pose = item.transform;
            if (_receivingFromBelt)
            {
                var position = pose.position;
                position.y = point.position.y;
                pose.position = position;
                return;
            }
            var target = point.position;
            if (landed)
            {
                // A thrown or dropped item stays where it landed (inside the belt), then joins the middle line.
                var local = transform.InverseTransformPoint(pose.position);
                var limit = HalfCell - _landingMargin;
                local.x = Mathf.Clamp(local.x, -limit, limit);
                local.z = Mathf.Clamp(local.z, -limit, limit);
                local.y = transform.InverseTransformPoint(point.position).y;
                target = transform.TransformPoint(local);
            }
            if (item.TryGetComponent<NetworkTransform>(out var sync))
            {
                // The item may have just left a player's local space: send a full world pose, or a client can keep an
                // offset along the axes the belt never changes.
                sync.Teleport(target, point.rotation, pose.localScale);
            }
            else
            {
                pose.SetPositionAndRotation(target, point.rotation);
            }
        }

        private void FixedUpdate()
        {
            if (!IsServer || !IsSpawned || _speed <= 0f)
            {
                return;
            }
            var item = Item;
            if (item == null)
            {
                return;
            }
            // In the belt's space: first back to the middle line (an item that landed on a side, or came in from the
            // side at a corner), then forward to the front edge.
            var local = transform.InverseTransformPoint(item.transform.position);
            var height = transform.InverseTransformPoint(ItemPoint.position).y;
            var target = Mathf.Abs(local.x) > OnLine
                ? new Vector3(0f, height, Mathf.Max(local.z, 0f))
                : new Vector3(0f, height, HalfCell);
            var next = Vector3.MoveTowards(local, target, _speed * Time.fixedDeltaTime);
            if (next != local)
            {
                item.transform.position = transform.TransformPoint(next);
            }
            if (Mathf.Abs(next.x) <= OnLine && next.z >= HalfCell - OnLine)
            {
                TryPassOn(item);
            }
        }

        // The item is at the front edge: onto what is in front, or off the belt, or it waits.
        private void TryPassOn(NetworkItem item)
        {
            var front = transform.position + transform.forward;
            var count = Physics.OverlapBoxNonAlloc(front + Vector3.up * 0.45f, new Vector3(0.4f, 0.35f, 0.4f), Hits,
                transform.rotation, ~0, QueryTriggerInteraction.Ignore);
            var blocked = false;
            for (var i = 0; i < count; i++)
            {
                var hit = Hits[i];
                // Players and loose items never stop a belt (the item falls on them).
                if (hit.transform.IsChildOf(transform) || hit.GetComponentInParent<NetworkItem>() != null
                    || hit.GetComponentInParent<NetworkPlayer>() != null)
                {
                    continue;
                }
                var counter = hit.GetComponentInParent<Counter>();
                if (counter != null)
                {
                    HandTo(item, counter);
                    return;
                }
                var trash = hit.GetComponentInParent<TrashBin>();
                if (trash != null)
                {
                    trash.TryDiscard(Take());
                    return;
                }
                var delivery = hit.GetComponentInParent<DeliveryPoint>();
                if (delivery != null)
                {
                    if (delivery.CanTake(item))
                    {
                        delivery.TryDeliver(Take());
                    }
                    return;
                }
                // A wall, a crate, decor: the item waits.
                blocked = true;
            }
            if (!blocked)
            {
                FallOff(item);
            }
        }

        private void HandTo(NetworkItem item, Counter counter)
        {
            var belt = counter as ConveyorBelt;
            // Two belts facing each other would pass the item back and forth: the item waits.
            if (!counter.IsSpawned || !counter.CanAccept(item)
                || (belt != null && Vector3.Dot(belt.transform.forward, transform.forward) < -0.5f))
            {
                return;
            }
            Take();
            if (belt != null)
            {
                belt._receivingFromBelt = true;
            }
            var placed = counter.TryPlace(item);
            if (belt != null)
            {
                belt._receivingFromBelt = false;
            }
            if (!placed)
            {
                // Should not happen (asked first): keep it here.
                _receivingFromBelt = true;
                TryPlace(item);
                _receivingFromBelt = false;
            }
        }

        private void FallOff(NetworkItem item)
        {
            Take();
            _droppedItem = item;
            _droppedTime = Time.time;
            // Starts just past the edge: it must not touch the top of the belt again (a counter would take it back
            // or push it away).
            var collider = item.GetComponentInChildren<Collider>();
            if (collider != null)
            {
                var extents = collider.bounds.extents;
                var forward = transform.forward;
                var reach = Mathf.Abs(forward.x) * extents.x + Mathf.Abs(forward.z) * extents.z;
                item.transform.position += forward * (reach + 0.02f);
            }
            item.StartPhysics(transform.forward * _fallOffSpeed);
        }

        private void OnDrawGizmosSelected()
        {
            // Which way the items go.
            var start = ItemPoint.position - transform.forward * 0.35f;
            var end = ItemPoint.position + transform.forward * 0.45f;
            Gizmos.color = Color.yellow;
            Gizmos.DrawLine(start, end);
            Gizmos.DrawLine(end, end - transform.forward * 0.15f + transform.right * 0.12f);
            Gizmos.DrawLine(end, end - transform.forward * 0.15f - transform.right * 0.12f);
        }
    }
}
