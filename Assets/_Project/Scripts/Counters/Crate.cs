using OverSmithed.Core;
using OverSmithed.Effects;
using OverSmithed.Interaction;
using OverSmithed.Items;
using Unity.Netcode;
using UnityEngine;

namespace OverSmithed.Counters
{
    /// <summary>
    /// A crate of one material (metal ore, wood…): a player with empty hands takes a new one each time.
    /// It never runs out, but it refuses (a small "no" shake) while <see cref="_maxOnFloor"/> items of its material
    /// already lie loose on the floor, so nobody can flood the level. Only the host creates items (<see cref="CreateItem"/>). The crate has no network state:
    /// its material is scene data, the same on every machine. It is a NetworkObject so a player's request can
    /// name it, and so the host can tell every machine "an item was taken from me" (bounce + the item flies out).
    /// Nothing can be put on a crate.
    /// </summary>
    [RequireComponent(typeof(Interactable))]
    public class Crate : NetworkBehaviour
    {
        [Tooltip("The material this crate gives.")]
        [SerializeField] private ItemDefinition _material;
        [Tooltip("Prefab used to create the items.")]
        [SerializeField] private NetworkItem _itemPrefab;
        [Tooltip("Where a new item comes out of the crate. Empty = the crate's pivot.")]
        [SerializeField] private Transform _takePoint;
        [Tooltip("Optional: squashes the crate when a player takes from it.")]
        [SerializeField] private SquashBounce _bounce;
        [Tooltip("The crate refuses to give a new item while this many items of its material lie loose on the floor " +
                 "(in hands or on counters they don't count).")]
        [SerializeField, Min(1)] private int _maxOnFloor = 6;
        [Tooltip("Optional: small 3D chips (world space, no emission of its own) that jump out when an item is taken.")]
        [SerializeField] private ParticleSystem _chips;
        [Tooltip("Color of the chips: the crate's material (wood brown, ore gray...).")]
        [SerializeField] private Color _chipColor = new(0.62f, 0.44f, 0.28f);
        [SerializeField, Min(0)] private int _chipCount = 6;
        [Tooltip("Shaken left-right when the crate refuses. Empty = the child named Model.")]
        [SerializeField] private Transform _shakeTarget;
        [SerializeField] private float _shakeAngle = 7f;
        [SerializeField, Min(0.01f)] private float _shakeTime = 0.35f;

        private Quaternion _shakeRest;
        private float _shakeTimer = -1f;
        // Host: game time of the last refusal (a held button must not send one shake per frame).
        private float _lastRefusal = float.MinValue;

        public ItemDefinition Material => _material;

        private Transform TakePoint => _takePoint != null ? _takePoint : transform;

        /// <summary>
        /// Host only: creates a new item of this crate's material, coming out of the crate (every machine sees
        /// it fly to where the caller then moves it, for example a player's hands).
        /// Returns null if not allowed or if the crate has no material.
        /// </summary>
        public NetworkItem CreateItem()
        {
            if (!IsServer || !IsSpawned)
            {
                Debug.LogWarning("[Crate] Only the host can take items from a crate.", this);
                return null;
            }
            if (_material == null)
            {
                Debug.LogWarning("[Crate] No material set on this crate.", this);
                return null;
            }
            if (CountOnFloor() >= _maxOnFloor)
            {
                if (Time.time - _lastRefusal > _shakeTime)
                {
                    _lastRefusal = Time.time;
                    RefusedRpc();
                }
                return null;
            }
            var point = TakePoint;
            var item = NetworkItem.Create(_itemPrefab, _material, point.position, point.rotation);
            if (item != null)
            {
                TakenRpc(item.NetworkObject);
            }
            return item;
        }

        /// <summary>
        /// Host only: a player holding a forge tray takes from the crate: the material goes straight onto the tray (no
        /// new item on the network). False if the tray can't take it (wrong part for the recipes, a pile, worn...).
        /// Not limited by the floor count: nothing new lies on the floor.
        /// </summary>
        public bool TryGiveOnto(Crafting.Tray tray)
        {
            if (!IsServer || !IsSpawned || tray == null || _material == null || !tray.AddPart(_material))
            {
                return false;
            }
            // Same looks as a normal take (bounce, sound, chips); no item to fly.
            TakenRpc(new NetworkObjectReference((NetworkObject)null));
            return true;
        }

        // Host: items of this crate's material lying free in the level (on the floor, sliding, in the river).
        private int CountOnFloor()
        {
            var count = 0;
            foreach (var item in FindObjectsByType<NetworkItem>())
            {
                if (item.IsSpawned && item.HasPhysics && item.transform.parent == null && item.Definition == _material)
                {
                    count++;
                }
            }
            return count;
        }

        private void Awake()
        {
            if (_shakeTarget == null)
            {
                _shakeTarget = transform.Find("Model");
            }
            if (_shakeTarget != null)
            {
                _shakeRest = _shakeTarget.localRotation;
            }
        }

        private void Update()
        {
            if (_shakeTimer < 0f || _shakeTarget == null)
            {
                return;
            }
            _shakeTimer += Time.deltaTime;
            var t = Mathf.Clamp01(_shakeTimer / _shakeTime);
            // Two quick swings left-right that fade out: "no".
            var angle = Mathf.Sin(t * Mathf.PI * 4f) * _shakeAngle * (1f - t);
            _shakeTarget.localRotation = _shakeRest * Quaternion.Euler(0f, angle, 0f);
            if (t >= 1f)
            {
                _shakeTarget.localRotation = _shakeRest;
                _shakeTimer = -1f;
            }
        }

        // Every machine: the crate said no (too many of its items on the floor).
        [Rpc(SendTo.ClientsAndHost)]
        private void RefusedRpc()
        {
            _shakeTimer = 0f;
            AudioManager.PlayAt(Sfx.CrateRefused, TakePoint.position);
        }

        public override void OnNetworkSpawn()
        {
            // Checked when the level starts (not in OnValidate: the base Crate prefab has no material on purpose).
            if (IsServer && _material == null)
            {
                Debug.LogWarning($"[Crate] '{name}' has no material.", this);
            }
        }

        // Sent by the host, run on every machine (host included): a one-time event, only for looks.
        [Rpc(SendTo.ClientsAndHost)]
        private void TakenRpc(NetworkObjectReference item)
        {
            if (_bounce != null)
            {
                _bounce.Play();
            }
            AudioManager.PlayAt(Sfx.CrateTake, TakePoint.position);
            if (_chips != null && _chipCount > 0)
            {
                // Each chip a slightly different shade of the material.
                for (var i = 0; i < _chipCount; i++)
                {
                    var shade = Random.Range(0.8f, 1.15f);
                    _chips.Emit(new ParticleSystem.EmitParams
                    {
                        position = TakePoint.position + Vector3.up * 0.1f,
                        applyShapeToPosition = true,
                        startColor = new Color(_chipColor.r * shade, _chipColor.g * shade, _chipColor.b * shade, 1f)
                    }, 1);
                }
            }
            // A client may create the item directly in the player's hands: this makes it fly out of the crate
            // there too. If the item is already gone, there is nothing to show.
            if (item.TryGet(out var networkObject) && networkObject.TryGetComponent<ItemVisualMotion>(out var motion))
            {
                motion.FlyFrom(TakePoint.position);
            }
        }
    }
}
