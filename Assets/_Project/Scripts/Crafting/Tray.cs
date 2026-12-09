using System.Collections.Generic;
using OverSmithed.Core;
using OverSmithed.Interaction;
using OverSmithed.Items;
using OverSmithed.Levels;
using Unity.Netcode;
using UnityEngine;

namespace OverSmithed.Crafting
{
    /// <summary>
    /// A forge tray (CR-11), like a plate in Overcooked. It is an item (carried, put on counters, dropped; never
    /// thrown) with two extras:
    /// - parts can be put on a clean single tray; a part that can no longer make an item of the level's menu with the
    ///   others is refused. The tray KEEPS its parts (like a burger in Overcooked): while they match a Tray recipe it
    ///   shows that recipe's item (<see cref="Result"/>, with a pop), and one more part can turn it into another item
    ///   (axe + stick = spear). The delivery point reads <see cref="Result"/>;
    /// - clean empty trays (or worn ones) stack: one networked object shows the whole pile (<see cref="Count"/>),
    ///   and taking from a pile creates a new single tray.
    /// The host decides everything; the parts (item ids) and the pile size travel as network data, and every machine
    /// finds the result and builds the visuals itself under the item's visual (so they follow the hands and light up
    /// with the tray).
    /// </summary>
    [RequireComponent(typeof(NetworkItem))]
    public class Tray : NetworkBehaviour
    {
        [SerializeField] private TrayConfig _config;
        [Tooltip("Height (m) above the tray's pivot where the parts lie (the top of the tray).")]
        [SerializeField] private float _contentsHeight = 0.06f;
        [Tooltip("Height (m) of one tray in a pile.")]
        [SerializeField] private float _stackStep = 0.07f;
        [Tooltip("Distance (m) between two parts lying side by side on the tray (along its width).")]
        [SerializeField] private float _contentsSpacing = 0.2f;
        [Tooltip("The parts never take more than this (m) across the tray: with many parts they get closer.")]
        [SerializeField, Min(0f)] private float _contentsMaxWidth = 0.4f;
        [Header("Pop when the parts make an item")]
        [SerializeField] private float _popScale = 1.3f;
        [SerializeField, Min(0.01f)] private float _popTime = 0.3f;
        [Tooltip("Optional burst of 3D sparks where the final item appears.")]
        [SerializeField] private ParticleSystem _fuseBurst;

        private NetworkList<int> _contents;
        private readonly NetworkVariable<int> _count = new(1);

        private NetworkItem _item;
        private Transform _extras;
        private Transform _contentsRoot;
        private bool _dirty;
        private ItemDefinition _shownDefinition;
        private float _popLeft;
        private bool _popOnRebuild;
        // Local time of the spawn: the first sync (a starting pile) makes no sound.
        private float _spawnedAt;
        private ItemDefinition _result;
        private readonly List<ItemDefinition> _scratch = new();
        // CanAdd: the level whose menu filters the recipes, read by one predicate made once (no new lambda per call).
        private LevelDefinition _menuLevel;
        private System.Predicate<RecipeDefinition> _onMenu;

        /// <summary>Number of trays in this pile (1 = a single tray).</summary>
        public int Count => _count.Value;

        /// <summary>True when nothing lies on the tray.</summary>
        public bool IsEmpty => _contents.Count == 0;

        public bool IsClean => _config != null && _item != null && _item.Definition == _config.CleanTray;
        public bool IsWorn => _config != null && _item != null && _item.Definition == _config.WornTray;

        /// <summary>
        /// Every machine: the item the parts on the tray make (a Tray recipe with exactly these parts, for example the
        /// sword to deliver), or null if they make nothing (yet).
        /// </summary>
        public ItemDefinition Result => _result;

        /// <summary>Number of parts lying on the tray.</summary>
        public int PartCount => _contents.Count;

        private void Awake()
        {
            _item = GetComponent<NetworkItem>();
            // NetworkList must be created before the object is spawned.
            _contents = new NetworkList<int>();
        }

        public override void OnNetworkSpawn()
        {
            _contents.OnListChanged += HandleContentsChanged;
            _count.OnValueChanged += HandleCountChanged;
            _spawnedAt = Time.time;
            _result = FindResult();
            _dirty = true;
        }

        public override void OnNetworkDespawn()
        {
            _contents.OnListChanged -= HandleContentsChanged;
            _count.OnValueChanged -= HandleCountChanged;
        }

        // ---------- Host rules ----------

        /// <summary>
        /// Host: true if <paramref name="incoming"/> can go onto this tray: a part that still fits a recipe with the
        /// parts already here (single clean tray only), or a tray of the same kind to pile up (both empty).
        /// </summary>
        public bool CanAbsorb(NetworkItem incoming)
        {
            if (incoming == null || incoming == _item || !incoming.IsSpawned || _config == null)
            {
                return false;
            }
            if (incoming.TryGetComponent<Tray>(out var other))
            {
                return other.IsEmpty && IsEmpty && incoming.Definition == _item.Definition;
            }
            return CanAdd(incoming.Definition);
        }

        /// <summary>
        /// Host: true if this part can be put on the tray now: with the parts already here, it can still make an item
        /// of the level's menu (any Tray recipe in a scene with no level).
        /// </summary>
        public bool CanAdd(ItemDefinition part)
        {
            if (part == null || !IsClean || Count != 1 || _config.Recipes == null)
            {
                return false;
            }
            FillContents(_scratch);
            _scratch.Add(part);
            var level = ShiftTimer.Current != null ? ShiftTimer.Current.Level : null;
            if (level == null)
            {
                return _config.Recipes.CanStillMake(StationKind.Tray, _scratch);
            }
            _menuLevel = level;
            _onMenu ??= recipe => IsOnMenu(_menuLevel, recipe.Output);
            return _config.Recipes.CanStillMake(StationKind.Tray, _scratch, _onMenu);
        }

        private static bool IsOnMenu(LevelDefinition level, ItemDefinition item)
        {
            foreach (var entry in level.Menu)
            {
                if (entry != null && entry.Item == item)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Host: puts <paramref name="incoming"/> onto this tray (a part, or a pile of trays) and removes it from the
        /// network. False if it can't go here.
        /// </summary>
        public bool Absorb(NetworkItem incoming)
        {
            if (!IsServer || !IsSpawned || !CanAbsorb(incoming))
            {
                return false;
            }
            if (incoming.TryGetComponent<Tray>(out var other))
            {
                _count.Value += other.Count;
            }
            else
            {
                _contents.Add(incoming.Definition.Id);
            }
            incoming.NetworkObject.Despawn();
            return true;
        }

        /// <summary>
        /// Host: puts a part straight onto this tray, without an item on the network (a player holding the tray takes
        /// from a crate). False if <see cref="CanAdd"/> refuses it.
        /// </summary>
        public bool AddPart(ItemDefinition part)
        {
            if (!IsServer || !IsSpawned || !CanAdd(part))
            {
                return false;
            }
            _contents.Add(part.Id);
            return true;
        }

        /// <summary>
        /// Host: takes the top tray off this pile and returns it as a new single tray (created on the pile, so it
        /// flies from there to the hands). Null if this is a single tray.
        /// </summary>
        public NetworkItem TakeTop()
        {
            if (!IsServer || !IsSpawned || Count <= 1 || _config == null || _config.TrayPrefab == null)
            {
                return null;
            }
            var top = transform.position + transform.up * (_stackStep * (Count - 1));
            _count.Value -= 1;
            var single = NetworkItem.Create(_config.TrayPrefab, _item.Definition, top, transform.rotation);
            if (single != null)
            {
                // Trays are limited: after a fall it comes back where its pile started, never destroyed.
                single.Home = _item.Home;
            }
            return single;
        }

        /// <summary>Host: sets the pile size (for example the starting pile of a level).</summary>
        public void SetCount(int count)
        {
            if (IsServer && IsSpawned)
            {
                _count.Value = Mathf.Max(1, count);
            }
        }

        /// <summary>Host: throws away what lies on the tray (the trash bin keeps the tray). False if it was empty.</summary>
        public bool ClearContents()
        {
            if (!IsServer || !IsSpawned || IsEmpty)
            {
                return false;
            }
            _contents.Clear();
            return true;
        }

        // Every machine: the item of the Tray recipe made of exactly these parts (null: none, or a single part).
        private ItemDefinition FindResult()
        {
            if (_contents.Count < 2 || _config == null || _config.Recipes == null)
            {
                return null;
            }
            FillContents(_scratch);
            return _config.Recipes.TryFind(StationKind.Tray, _scratch, out var recipe) ? recipe.Output : null;
        }

        // Every machine: the parts now make a (new) item → pop + burst.
        private void PlayMadeEffect()
        {
            Debug.Log($"[Tray] The parts make {_result.DisplayName}.", this);
            _popOnRebuild = true;
            if (_fuseBurst != null)
            {
                var height = _contentsHeight + _stackStep * (Count - 1);
                Instantiate(_fuseBurst, transform.position + transform.up * height, Quaternion.identity);
            }
        }

        /// <summary>The tray settings (clean / worn trays, the recipes that use trays).</summary>
        public TrayConfig Config => _config;

        /// <summary>Every machine: the parts lying on this tray, in the order they were put on.</summary>
        public void CopyParts(List<ItemDefinition> into) => FillContents(into);

        private void FillContents(List<ItemDefinition> into)
        {
            into.Clear();
            if (_config == null || _config.Items == null)
            {
                return;
            }
            foreach (var id in _contents)
            {
                var part = _config.Items.Get(id);
                if (part != null)
                {
                    into.Add(part);
                }
            }
        }

        // ---------- Looks (every machine) ----------

        private void HandleContentsChanged(NetworkListEvent<int> change)
        {
            _dirty = true;
            var previous = _result;
            _result = FindResult();
            if (_result != null && _result != previous)
            {
                PlayMadeEffect();
                AudioManager.PlayAt(Sfx.TrayComplete, transform.position);
            }
            else if (change.Type == NetworkListEvent<int>.EventType.Add && CanPlaySounds())
            {
                // A part lands on the tray: the sound of what it is made of.
                var part = _config != null && _config.Items != null ? _config.Items.Get(change.Value) : null;
                AudioManager.PlayAt(part != null ? part.ImpactSound : Sfx.ItemPlate, transform.position, 0.8f);
            }
        }

        private void HandleCountChanged(int previous, int current)
        {
            _dirty = true;
            // A tray put on the pile, or taken from it.
            if (previous != current && CanPlaySounds())
            {
                AudioManager.PlayAt(Sfx.ItemPlate, transform.position, 0.8f);
            }
        }

        private bool CanPlaySounds() => Time.time - _spawnedAt > 0.5f;

        private void LateUpdate()
        {
            if (!IsSpawned)
            {
                return;
            }
            // The tray's own visual is made by NetworkItem: rebuild the extras when it changes too (worn <-> clean).
            if (_dirty || _shownDefinition != _item.Definition)
            {
                Rebuild();
            }
            if (_popOnRebuild)
            {
                // After the rebuild: the pop scales the new contents.
                _popOnRebuild = false;
                _popLeft = _popTime;
            }
            if (_contentsRoot != null && _popLeft > 0f)
            {
                _popLeft = Mathf.Max(0f, _popLeft - Time.deltaTime);
                var t = 1f - _popLeft / _popTime;
                // Up fast, then back with a small wobble.
                var scale = 1f + (_popScale - 1f) * Mathf.Sin(t * Mathf.PI) * (1f - t * 0.5f);
                _contentsRoot.localScale = Vector3.one * scale;
            }
        }

        private void Rebuild()
        {
            _dirty = false;
            _shownDefinition = _item.Definition;
            if (_extras != null)
            {
                Destroy(_extras.gameObject);
            }
            var parent = _item.VisualRoot != null ? _item.VisualRoot : transform;
            _extras = new GameObject("TrayExtras").transform;
            _extras.SetParent(parent, false);

            // The pile: copies of the tray's model above the first one (made by NetworkItem).
            var trayModel = _shownDefinition != null ? _shownDefinition.Prefab : null;
            if (trayModel != null)
            {
                for (var i = 1; i < Count; i++)
                {
                    var copy = Instantiate(trayModel, _extras, false);
                    copy.transform.localPosition = Vector3.up * (_stackStep * i);
                }
            }

            // On top of the pile: the item the parts make, or else the parts side by side across the tray (centered).
            _contentsRoot = new GameObject("Contents").transform;
            _contentsRoot.SetParent(_extras, false);
            _contentsRoot.localPosition = Vector3.up * (_contentsHeight + _stackStep * (Count - 1));
            if (_result != null)
            {
                if (_result.Prefab != null)
                {
                    Instantiate(_result.Prefab, _contentsRoot, false);
                }
            }
            else
            {
                FillContents(_scratch);
                var spacing = _scratch.Count > 1
                    ? Mathf.Min(_contentsSpacing, _contentsMaxWidth / (_scratch.Count - 1)) : 0f;
                for (var i = 0; i < _scratch.Count; i++)
                {
                    if (_scratch[i].Prefab == null)
                    {
                        continue;
                    }
                    var part = Instantiate(_scratch[i].Prefab, _contentsRoot, false);
                    part.transform.localPosition = Vector3.forward * ((i - (_scratch.Count - 1) * 0.5f) * spacing);
                }
            }

            if (TryGetComponent<Interactable>(out var interactable))
            {
                interactable.RefreshHighlight();
            }
        }
    }
}
