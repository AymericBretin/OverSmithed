using System.Collections.Generic;
using OverSmithed.Crafting;
using OverSmithed.Items;
using OverSmithed.Levels;
using UnityEngine;
using UnityEngine.UI;

namespace OverSmithed.UI
{
    /// <summary>
    /// Small icons above the items in a level (Aymeric, polish #157), so everyone sees at a glance what lies where or
    /// what a teammate carries:
    /// <list type="bullet">
    /// <item>a forged item (anything a station makes: ingot, blade, stick...) or a part that goes onto a forge tray as
    /// it is (a crystal...): its own icon;</item>
    /// <item>a forge tray with parts on it: the icons of its parts, side by side;</item>
    /// <item>nothing on raw materials that still need a station (wood, ore...), empty / worn trays and piles, or an item
    /// lying on a station (its progress bar is already there).</item>
    /// </list>
    /// Shown on the floor, on counters, in flight and in a player's hands. Each icon on a small dark see-through circle, on one screen
    /// overlay under the HUD, following each item every frame. Created by itself, local look only (no network data):
    /// every machine reads the synced items.
    /// </summary>
    public class ItemIcons : MonoBehaviour
    {
        // Biggest size of an icon's box (its drawing never grows past what it was before the circles).
        private const float IconSize = 54f;
        // The dark see-through circle behind each icon, the same for every item. A drawing too big for it is shrunk
        // (and centered) so it fits inside, CirclePadding from the edge.
        private const float CircleSize = 52f;
        private const float CirclePadding = 1f;
        private const float Spacing = 4f;
        // Above the top of the item (m).
        private const float WorldLift = 0.3f;
        private const float PopTime = 0.18f;

        private sealed class Group
        {
            public RectTransform Root;
            public readonly List<Image> Circles = new();
            public readonly List<Image> Images = new();
            public NetworkItem Item;
            public int Signature;
            public float ShownFor;
            public bool Used;
        }

        private static ItemIcons _instance;

        private readonly Dictionary<NetworkItem, Group> _groups = new();
        private readonly Stack<Group> _pool = new();
        private readonly List<NetworkItem> _gone = new();
        private readonly List<ItemDefinition> _parts = new();
        private readonly HashSet<ItemDefinition> _iconItems = new();
        private readonly HashSet<NetworkItem> _onStations = new();
        private readonly List<Station> _stations = new();
        private RecipeDatabase _partsFrom;
        private ShiftTimer _shift;
        private RectTransform _root;
        private Canvas _canvas;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _instance = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Initialize()
        {
            if (_instance == null)
            {
                new GameObject(nameof(ItemIcons)).AddComponent<ItemIcons>();
            }
        }

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }
            _instance = this;
            DontDestroyOnLoad(gameObject);

            // Its own overlay, scaled like the HUD canvas (1920 × 1080 reference), drawn under it.
            _canvas = gameObject.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = -10;
            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            _root = (RectTransform)transform;
        }

        private void LateUpdate()
        {
            var shift = ShiftTimer.Current;
            var camera = Camera.main;
            if (shift != _shift)
            {
                // New level (or none): find its stations again.
                _shift = shift;
                _stations.Clear();
                if (shift != null)
                {
                    _stations.AddRange(FindObjectsByType<Station>());
                }
            }
            if (shift == null || camera == null)
            {
                HideAll();
                return;
            }

            _onStations.Clear();
            foreach (var station in _stations)
            {
                if (station != null && station.IsSpawned && station.Item != null)
                {
                    _onStations.Add(station.Item);
                }
            }

            foreach (var group in _groups.Values)
            {
                group.Used = false;
            }
            var items = NetworkItem.Spawned;
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (item == null || !item.IsSpawned || _onStations.Contains(item) || !CollectIcons(item))
                {
                    continue;
                }
                if (!TryScreenPoint(camera, item, out var local))
                {
                    continue;
                }
                var group = GroupFor(item);
                group.Used = true;
                Show(group, local);
            }

            // Items gone or without icons any more.
            _gone.Clear();
            foreach (var pair in _groups)
            {
                if (!pair.Value.Used)
                {
                    _gone.Add(pair.Key);
                }
            }
            foreach (var item in _gone)
            {
                Release(item);
            }
        }

        // The icons this item shows, in _parts. False if none.
        private bool CollectIcons(NetworkItem item)
        {
            _parts.Clear();
            if (item.TryGetComponent<Tray>(out var tray))
            {
                if (tray.Count == 1 && !tray.IsWorn && !tray.IsEmpty)
                {
                    tray.CopyParts(_parts);
                }
                RefreshTrayParts(tray);
            }
            else
            {
                var definition = item.Definition;
                if (definition != null && ShowsIcon(definition))
                {
                    _parts.Add(definition);
                }
            }
            for (var i = _parts.Count - 1; i >= 0; i--)
            {
                if (_parts[i] == null || _parts[i].Icon == null)
                {
                    _parts.RemoveAt(i);
                }
            }
            return _parts.Count > 0;
        }

        // Made by a station, or a part used as it is by a Tray recipe (it goes onto the forge tray without another
        // station). Not the raw materials that still need a station.
        private bool ShowsIcon(ItemDefinition definition)
        {
            if (_partsFrom == null)
            {
                // The recipes come with the trays: any tray of the level gives them.
                foreach (var item in NetworkItem.Spawned)
                {
                    if (item != null && item.TryGetComponent<Tray>(out var tray))
                    {
                        RefreshTrayParts(tray);
                        break;
                    }
                }
            }
            return _iconItems.Contains(definition);
        }

        private void RefreshTrayParts(Tray tray)
        {
            var recipes = tray.Config != null ? tray.Config.Recipes : null;
            if (recipes == null || recipes == _partsFrom)
            {
                return;
            }
            _partsFrom = recipes;
            _iconItems.Clear();
            foreach (var recipe in recipes.Recipes)
            {
                if (recipe == null)
                {
                    continue;
                }
                if (recipe.Station != StationKind.Tray)
                {
                    // Forged by a station (hot ingot, blade, stick...).
                    if (recipe.Output != null)
                    {
                        _iconItems.Add(recipe.Output);
                    }
                    continue;
                }
                foreach (var input in recipe.Inputs)
                {
                    if (input != null)
                    {
                        _iconItems.Add(input);
                    }
                }
            }
        }

        // Above the top of the item, in the overlay's space. False if behind the camera.
        private bool TryScreenPoint(Camera camera, NetworkItem item, out Vector2 local)
        {
            var top = item.transform.position;
            if (item.TryGetComponent<Collider>(out var collider) && collider.enabled)
            {
                var bounds = collider.bounds;
                top = new Vector3(bounds.center.x, bounds.max.y, bounds.center.z);
            }
            // Carried: above the carrier's head, not on its face.
            var parent = item.transform.parent;
            if (parent != null && parent.TryGetComponent<CharacterController>(out var body))
            {
                // Clear of the helmet / hat seen from the tilted camera.
                top.y = Mathf.Max(top.y, body.bounds.max.y + 0.45f);
            }
            var screen = camera.WorldToScreenPoint(top + Vector3.up * WorldLift);
            local = default;
            if (screen.z <= 0f)
            {
                return false;
            }
            return RectTransformUtility.ScreenPointToLocalPointInRectangle(_root, screen, null, out local);
        }

        private Group GroupFor(NetworkItem item)
        {
            if (_groups.TryGetValue(item, out var group))
            {
                return group;
            }
            group = _pool.Count > 0 ? _pool.Pop() : CreateGroup();
            group.Item = item;
            group.Signature = 0;
            group.ShownFor = 0f;
            group.Root.gameObject.SetActive(true);
            _groups[item] = group;
            return group;
        }

        private Group CreateGroup()
        {
            var go = new GameObject("Icons", typeof(RectTransform));
            go.transform.SetParent(_root, false);
            var group = new Group { Root = (RectTransform)go.transform };
            group.Root.sizeDelta = Vector2.zero;
            return group;
        }

        private void Show(Group group, Vector2 local)
        {
            // Rebuild the images only when the icons change (a part added to the tray).
            var signature = 17;
            foreach (var part in _parts)
            {
                signature = signature * 31 + part.Id;
            }
            if (signature != group.Signature)
            {
                if (group.Signature != 0)
                {
                    group.ShownFor = 0f; // a new part: pop again
                }
                group.Signature = signature;
                SetIcons(group);
            }
            group.ShownFor += Time.unscaledDeltaTime;
            var t = Mathf.Clamp01(group.ShownFor / PopTime);
            var pop = t >= 1f ? 1f : 1f + 1.7f * Mathf.Pow(t - 1f, 3f) + 0.7f * Mathf.Pow(t - 1f, 2f);
            group.Root.localScale = Vector3.one * Mathf.Max(0f, pop);
            group.Root.anchoredPosition = local;
        }

        private void SetIcons(Group group)
        {
            while (group.Images.Count < _parts.Count)
            {
                // Circle first, the icon as its child (drawn on top, centered).
                group.Circles.Add(IconCircle.Create(group.Root, CircleSize, out var image));
                group.Images.Add(image);
            }
            var width = _parts.Count * CircleSize + (_parts.Count - 1) * Spacing;
            for (var i = 0; i < group.Images.Count; i++)
            {
                var circle = group.Circles[i];
                var used = i < _parts.Count;
                circle.gameObject.SetActive(used);
                if (!used)
                {
                    continue;
                }
                IconCircle.SetIcon(group.Images[i], _parts[i].Icon, CircleSize, IconSize, CirclePadding);
                // Centered row, its bottom on the anchor point (the circles sit above the item).
                circle.rectTransform.anchoredPosition = new Vector2(
                    -width * 0.5f + CircleSize * 0.5f + i * (CircleSize + Spacing), CircleSize * 0.5f);
            }
        }

        private void Release(NetworkItem item)
        {
            if (!_groups.TryGetValue(item, out var group))
            {
                return;
            }
            _groups.Remove(item);
            group.Item = null;
            group.Root.gameObject.SetActive(false);
            _pool.Push(group);
        }

        private void HideAll()
        {
            if (_groups.Count == 0)
            {
                return;
            }
            _gone.Clear();
            _gone.AddRange(_groups.Keys);
            foreach (var item in _gone)
            {
                Release(item);
            }
        }
    }
}
