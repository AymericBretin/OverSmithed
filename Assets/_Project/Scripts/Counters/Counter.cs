using System;
using System.Collections.Generic;
using OverSmithed.Core;
using OverSmithed.Crafting;
using OverSmithed.Effects;
using OverSmithed.Interaction;
using OverSmithed.Items;
using OverSmithed.Levels;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OverSmithed.Counters
{
    /// <summary>
    /// A surface that holds one item, or nothing. The host decides what is on it: only the host calls
    /// <see cref="TryPlace"/> and <see cref="Take"/>, and every machine reads <see cref="Item"/>.
    /// Only a reference to the item travels on the network; the item's position is already synced by its
    /// NetworkTransform. On every machine the item is attached to the counter's <see cref="Interactable"/>:
    /// players aim at the counter, and the item lights up with it.
    /// A counter holding a forge tray (CR-11) also takes items that go ONTO the tray: a part to assemble, or an empty
    /// tray to pile up (<see cref="Tray.Absorb"/>).
    /// </summary>
    [RequireComponent(typeof(Interactable))]
    public class Counter : NetworkBehaviour
    {
        [Tooltip("Where the bottom of the held item is placed (and how it is turned). Empty = the counter's pivot.")]
        [SerializeField] private Transform _itemPoint;
        [Tooltip("Optional: item already on the counter when the level starts (created by the host).")]
        [SerializeField] private ItemDefinition _startingItem;
        [Tooltip("Prefab used to create the starting item (the tray prefab for a pile of trays).")]
        [SerializeField] private NetworkItem _itemPrefab;
        [Tooltip("If the starting item is a tray: how many trays start piled here (a pile of clean trays).")]
        [SerializeField, Min(1)] private int _startingStack = 1;
        [Tooltip("Optional: squashes the counter when an item is taken from it or lands on it.")]
        [SerializeField] private SquashBounce _bounce;
        [Tooltip("When an item is put on the counter, the bounce waits this long (seconds): the item's flight time.")]
        [SerializeField] private float _landBounceDelay = 0.15f;

        // NGO's "no object" reference (a default struct would point at id 0 instead).
        private static readonly NetworkObjectReference NoItem = new((NetworkObject)null);

        private readonly NetworkVariable<NetworkObjectReference> _item = new(NoItem);
        private readonly NetworkItemLookup _itemLookup = new();

        private static readonly List<Counter> SpawnedCounters = new();

        /// <summary>Every machine: the counters (and stations, belts...) spawned right now. No scene search needed.</summary>
        public static IReadOnlyList<Counter> Spawned => SpawnedCounters;

        // Domain reload is off: empty the list by hand when Play Mode starts.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            SpawnedCounters.Clear();
        }

        private Interactable _interactable;
        private NetworkItem _attachedItem;
        private NetworkItem _watchedItem;
        private bool _needsResolve;
        private bool _startingItemSpawned;

        /// <summary>Every machine: the held item changed (it can be null). For example a station starts working.</summary>
        public event Action<Counter> ItemChanged;

        /// <summary>The item on this counter, or null. Valid on every machine (null once the network has stopped).</summary>
        public NetworkItem Item => IsSpawned ? _itemLookup.Resolve(_item.Value, NetworkManager) : null;

        public bool IsEmpty => Item == null;

        /// <summary>Where an item's bottom sits on this counter.</summary>
        public Transform ItemPoint => _itemPoint != null ? _itemPoint : transform;

        protected virtual void Awake()
        {
            _interactable = GetComponent<Interactable>();

            // Awake (not OnNetworkSpawn): the load event can complete in the same frame as the scene load on a
            // lone host. The starting item is created once every machine has loaded the scene.
            var networkManager = NetworkManager.Singleton;
            if (_startingItem != null && networkManager != null && networkManager.IsServer)
            {
                networkManager.SceneManager.OnLoadEventCompleted += HandleLoadEventCompleted;
            }
        }

        public override void OnDestroy()
        {
            var networkManager = NetworkManager.Singleton;
            if (networkManager != null && networkManager.SceneManager != null)
            {
                networkManager.SceneManager.OnLoadEventCompleted -= HandleLoadEventCompleted;
            }
            base.OnDestroy();
        }

        public override void OnNetworkSpawn()
        {
            SpawnedCounters.Add(this);
            _item.OnValueChanged += HandleItemChanged;
            Resolve();
        }

        public override void OnNetworkDespawn()
        {
            SpawnedCounters.Remove(this);
            _item.OnValueChanged -= HandleItemChanged;
            Watch(null);
            SetAttached(null);
        }

        /// <summary>
        /// True if <paramref name="item"/> could be put here now: the counter is empty and takes this kind of item
        /// (a station only takes items it has a recipe for). Ask before letting go of an item.
        /// </summary>
        public bool CanAccept(NetworkItem item)
        {
            if (item == null)
            {
                return false;
            }
            if (IsEmpty)
            {
                return Accepts(item);
            }
            // Not empty: the item can still go onto the tray lying here.
            var held = Item;
            return AcceptsOntoItem && held != null && held.TryGetComponent<Tray>(out var tray) && tray.CanAbsorb(item);
        }

        /// <summary>
        /// False when nothing may go ONTO the item lying here (a station: no parts or trays piled on its item).
        /// </summary>
        protected virtual bool AcceptsOntoItem => true;

        /// <summary>
        /// Every machine: an item arriving here makes its "put down" sound (FLOW-11). Off where items arrive by
        /// themselves (belts, the tray return hatch has its own sound).
        /// </summary>
        protected virtual bool PlaysPlaceSound => true;

        /// <summary>Which items this counter takes. A plain counter takes any item.</summary>
        protected virtual bool Accepts(NetworkItem item)
        {
            return true;
        }

        /// <summary>
        /// Host only: puts <paramref name="item"/> on this counter (moved onto the item point).
        /// Returns false if the counter is not empty or does not take this item.
        /// </summary>
        public bool TryPlace(NetworkItem item)
        {
            if (!IsServer || !IsSpawned)
            {
                Debug.LogWarning("[Counter] Only the host can place items.", this);
                return false;
            }
            if (item == null || !item.IsSpawned || !CanAccept(item))
            {
                return false;
            }

            // Onto the tray lying here: the tray takes it in (the item leaves the network).
            var held = Item;
            if (held != null)
            {
                item.StopPhysics();
                return held.TryGetComponent<Tray>(out var tray) && tray.Absorb(item);
            }

            PlaceItemAtSurface(item);
            Watch(item);
            _item.Value = item.NetworkObject;
            return true;
        }

        protected virtual void PlaceItemAtSurface(NetworkItem item)
        {
            var point = ItemPoint;
            item.StopPhysics();
            item.transform.SetPositionAndRotation(point.position, point.rotation);
        }

        /// <summary>False while the item lying here may not be taken (a furnace on fire). True for a plain counter.</summary>
        public virtual bool AllowsTake => true;

        /// <summary>
        /// Host only: the item leaves this counter (it is not moved: the caller does it, for example a player
        /// picks it up). Returns the item, or null if the counter was empty or locked (<see cref="AllowsTake"/>).
        /// </summary>
        public NetworkItem Take()
        {
            if (!IsServer || !IsSpawned)
            {
                Debug.LogWarning("[Counter] Only the host can take items.", this);
                return null;
            }
            if (!AllowsTake)
            {
                return null;
            }
            var item = Item;
            Clear();
            return item;
        }

        private void Clear()
        {
            Watch(null);
            _item.Value = NoItem;
        }

        // Host: a held item that is destroyed (trash, end of level) frees the counter. Without this the
        // reference would stay, and network ids are reused for new objects later.
        private void Watch(NetworkItem item)
        {
            if (_watchedItem != null)
            {
                _watchedItem.Despawned -= HandleItemDespawned;
            }
            _watchedItem = item;
            if (_watchedItem != null)
            {
                _watchedItem.Despawned += HandleItemDespawned;
            }
        }

        private void HandleItemDespawned(NetworkItem item)
        {
            if (IsServer && IsSpawned && item == _watchedItem)
            {
                Clear();
            }
        }

        private void HandleItemChanged(NetworkObjectReference previous, NetworkObjectReference current)
        {
            Resolve();
        }

        // On a client the counter's new value can arrive before the item itself: try again every frame.
        protected virtual void Update()
        {
            if (_needsResolve)
            {
                Resolve();
            }
        }

        private void Resolve()
        {
            var hasReference = _item.Value.TryGet(out var networkObject, NetworkManager);
            var item = hasReference ? networkObject.GetComponent<NetworkItem>() : null;
            _needsResolve = !hasReference && !_item.Value.Equals(NoItem);
            SetAttached(item);
        }

        private void SetAttached(NetworkItem item)
        {
            if (item == _attachedItem)
            {
                return;
            }
            if (_attachedItem != null && _attachedItem.TryGetComponent<Interactable>(out var oldInteractable))
            {
                _interactable.Detach(oldInteractable);
            }
            _attachedItem = item;
            if (_attachedItem != null && _attachedItem.TryGetComponent<Interactable>(out var newInteractable))
            {
                _interactable.Attach(newInteractable);
            }
            if (_bounce != null)
            {
                _bounce.Play(item != null ? _landBounceDelay : 0f);
            }
            if (item != null && PlaysPlaceSound && item.Definition != null && IsShiftPlaying())
            {
                // With the bounce: when the item lands.
                AudioManager.PlayAt(item.Definition.ImpactSound, ItemPoint.position, 0.8f, 1f, _landBounceDelay);
            }
            ItemChanged?.Invoke(this);
        }

        // Starting items (placed while the level loads) make no sound. A scene without a shift: after 2 seconds.
        private static bool IsShiftPlaying()
        {
            var shift = ShiftTimer.Current;
            return shift != null ? shift.State == ShiftState.Playing : Time.timeSinceLevelLoad > 2f;
        }

        private void HandleLoadEventCompleted(string sceneName, LoadSceneMode mode,
            List<ulong> clientsCompleted, List<ulong> clientsTimedOut)
        {
            if (sceneName != gameObject.scene.name || _startingItemSpawned || !IsSpawned)
            {
                return;
            }
            _startingItemSpawned = true;
            NetworkManager.SceneManager.OnLoadEventCompleted -= HandleLoadEventCompleted;

            var point = ItemPoint;
            var item = NetworkItem.Create(_itemPrefab, _startingItem, point.position, point.rotation);
            if (item != null)
            {
                // A special item (water bucket...) comes back here if it falls off the map.
                item.Home = this;
                TryPlace(item);
                if (_startingStack > 1 && item.TryGetComponent<Tray>(out var tray))
                {
                    tray.SetCount(_startingStack);
                }
            }
        }

        private void OnDrawGizmos()
        {
            if (_startingItem == null)
            {
                return;
            }
            // Shows in the Scene view which counters start with an item.
            Gizmos.color = new Color(1f, 0.8f, 0.2f, 0.9f);
            Gizmos.DrawWireCube(ItemPoint.position + Vector3.up * 0.2f, Vector3.one * 0.4f);
        }
    }
}
