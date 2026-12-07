using OverSmithed.Core;
using OverSmithed.Effects;
using OverSmithed.Interaction;
using OverSmithed.Items;
using Unity.Netcode;
using UnityEngine;

namespace OverSmithed.Counters
{
    /// <summary>
    /// A networked trash bin. The host despawns the item put in it, so the same item disappears on every machine.
    /// Looks (every machine, local, polish #157): a copy of the thrown item's model drops into the bin spinning and
    /// shrinking, the bin squashes, and a small dust puff comes out of it.
    /// </summary>
    [RequireComponent(typeof(NetworkObject), typeof(Interactable))]
    public class TrashBin : NetworkBehaviour
    {
        [Header("Looks")]
        [Tooltip("Turns the item id sent with the discard back into its model (the same database as the items).")]
        [SerializeField] private ItemDatabase _items;
        [Tooltip("Where the item enters the bin (the top of the tub).")]
        [SerializeField] private Transform _mouth;
        [Tooltip("Optional: squashes the bin when something is thrown away.")]
        [SerializeField] private SquashBounce _bounce;
        [Tooltip("Optional: 3D dust puff (world space, no emission of its own) out of the bin.")]
        [SerializeField] private ParticleSystem _puff;
        [SerializeField, Min(0)] private int _puffCount = 10;
        [Tooltip("Seconds of the item's fall into the bin.")]
        [SerializeField, Min(0.05f)] private float _dropTime = 0.35f;
        [Tooltip("The item model starts this high (m) above the mouth.")]
        [SerializeField] private float _dropHeight = 0.45f;
        [SerializeField] private float _dropSpin = 540f;

        private GameObject _dropping;
        private Vector3 _droppingScale;
        private float _dropTimer = -1f;

        private Transform Mouth => _mouth != null ? _mouth : transform;

        /// <summary>Host only: permanently removes <paramref name="item"/> from the network.</summary>
        public bool TryDiscard(NetworkItem item)
        {
            if (!IsServer || !IsSpawned)
            {
                Debug.LogWarning("[TrashBin] Only the host can discard items.", this);
                return false;
            }
            if (item == null || !item.IsSpawned)
            {
                return false;
            }

            var itemId = item.Definition != null ? item.Definition.Id : ItemDefinition.NoneId;
            item.NetworkObject.Despawn();
            NotifyDiscarded(itemId);
            return true;
        }

        /// <summary>
        /// Host only: something was thrown away here (also a tray emptied over the bin): every machine sees and hears
        /// it. <paramref name="itemId"/> = what falls in (none: only the puff and the bounce).
        /// </summary>
        public void NotifyDiscarded(int itemId = ItemDefinition.NoneId)
        {
            if (IsServer && IsSpawned)
            {
                DiscardedRpc(itemId);
            }
        }

        // Sent by the host to every machine (host included): a one-time event, only for looks.
        [Rpc(SendTo.ClientsAndHost)]
        private void DiscardedRpc(int itemId)
        {
            AudioManager.PlayAt(Sfx.Trash, transform.position);
            if (_bounce != null)
            {
                _bounce.Play(_dropTime * 0.8f);
            }
            if (_puff != null && _puffCount > 0)
            {
                _puff.Emit(new ParticleSystem.EmitParams { position = Mouth.position, applyShapeToPosition = true },
                    _puffCount);
            }
            StartDrop(_items != null ? _items.Get(itemId) : null);
        }

        // A local copy of the item's model falls into the bin (the real item is already gone).
        private void StartDrop(ItemDefinition definition)
        {
            ClearDrop();
            if (definition == null || definition.Prefab == null)
            {
                return;
            }
            _dropping = Instantiate(definition.Prefab, Mouth.position + Vector3.up * _dropHeight,
                Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
            _droppingScale = _dropping.transform.localScale;
            // Looks only: no physics, no shadow flicker from colliders.
            foreach (var collider in _dropping.GetComponentsInChildren<Collider>())
            {
                collider.enabled = false;
            }
            _dropTimer = 0f;
        }

        private void Update()
        {
            if (_dropTimer < 0f || _dropping == null)
            {
                return;
            }
            _dropTimer += Time.deltaTime;
            var t = Mathf.Clamp01(_dropTimer / _dropTime);
            // Falls faster and faster into the mouth, spins, and shrinks to nothing inside.
            var position = Mouth.position + Vector3.up * (_dropHeight * (1f - t * t)) - Vector3.up * (0.25f * t * t);
            _dropping.transform.position = position;
            _dropping.transform.Rotate(Vector3.up, _dropSpin * Time.deltaTime, Space.World);
            _dropping.transform.localScale = _droppingScale * Mathf.Lerp(1f, 0.2f, t * t);
            if (t >= 1f)
            {
                ClearDrop();
            }
        }

        private void ClearDrop()
        {
            if (_dropping != null)
            {
                Destroy(_dropping);
            }
            _dropping = null;
            _dropTimer = -1f;
        }

        public override void OnDestroy()
        {
            ClearDrop();
            base.OnDestroy();
        }
    }
}
