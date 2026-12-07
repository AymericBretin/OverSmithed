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
    /// lying on a station (the progress bar and the choice menu are already there).</item>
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
        private static readonly Color CircleColor = new(0.05f, 0.04f, 0.03f, 0.62f);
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
        private Sprite _circle;
        // Per icon sprite: its size in the circle and the offset that centers its drawing.
        private readonly Dictionary<Sprite, (Vector2 Size, Vector2 Offset)> _fits = new();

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
            _circle = CreateCircleSprite(128);
        }

        private void OnDestroy()
        {
            if (_circle != null)
            {
                Destroy(_circle.texture);
                Destroy(_circle);
            }
        }

        // A white disc with a soft 1-2 px edge, tinted by the Image color.
        private static Sprite CreateCircleSprite(int size)
        {
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "ItemIconCircle",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.DontSave,
            };
            var pixels = new Color32[size * size];
            var radius = size * 0.5f;
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var dx = x + 0.5f - radius;
                    var dy = y + 0.5f - radius;
                    var distance = Mathf.Sqrt(dx * dx + dy * dy);
                    var alpha = Mathf.Clamp01((radius - 1f - distance) / 1.5f);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            var sprite = Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
            sprite.hideFlags = HideFlags.DontSave;
            return sprite;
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
                var circleGo = new GameObject("Circle", typeof(RectTransform), typeof(Image));
                circleGo.transform.SetParent(group.Root, false);
                var circle = circleGo.GetComponent<Image>();
                circle.sprite = _circle;
                circle.color = CircleColor;
                circle.raycastTarget = false;
                circle.rectTransform.sizeDelta = new Vector2(CircleSize, CircleSize);
                group.Circles.Add(circle);

                var go = new GameObject("Icon", typeof(RectTransform), typeof(Image));
                go.transform.SetParent(circleGo.transform, false);
                var image = go.GetComponent<Image>();
                image.raycastTarget = false;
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
                var icon = group.Images[i];
                icon.sprite = _parts[i].Icon;
                var fit = FitInCircle(icon.sprite);
                icon.rectTransform.sizeDelta = fit.Size;
                icon.rectTransform.anchoredPosition = fit.Offset;
                // Centered row, its bottom on the anchor point (the circles sit above the item).
                circle.rectTransform.anchoredPosition = new Vector2(
                    -width * 0.5f + CircleSize * 0.5f + i * (CircleSize + Spacing), CircleSize * 0.5f);
            }
        }

        // Size and offset of the sprite's box so its drawing sits centered inside the circle. A drawing that already
        // fits keeps its old size (IconSize box); a bigger one (a long stick seen from the side) is shrunk to fit.
        private (Vector2 Size, Vector2 Offset) FitInCircle(Sprite sprite)
        {
            if (_fits.TryGetValue(sprite, out var fit))
            {
                return fit;
            }
            var rect = sprite.rect.size;
            if (!TryMeasureDrawing(sprite, out var center, out var radius))
            {
                center = rect * 0.5f;
                radius = rect.magnitude * 0.5f;
            }
            var scale = Mathf.Min(IconSize / Mathf.Max(rect.x, rect.y), (CircleSize * 0.5f - CirclePadding) / radius);
            fit = (rect * scale, (rect * 0.5f - center) * scale);
            _fits[sprite] = fit;
            return fit;
        }

        // The drawing's center and radius in pixels (from the sprite box's bottom-left corner), from its opaque pixels
        // only: some drawn sprites have nearly invisible specks around the drawing, which Unity's Tight mesh counts.
        // The icon textures are not readable: copied through a RenderTexture once per sprite.
        private static bool TryMeasureDrawing(Sprite sprite, out Vector2 center, out float radius)
        {
            center = default;
            radius = 0f;
            var source = sprite.textureRect;
            var width = Mathf.RoundToInt(source.width);
            var height = Mathf.RoundToInt(source.height);
            if (width <= 0 || height <= 0)
            {
                return false;
            }
            var texture = sprite.texture;
            var copy = RenderTexture.GetTemporary(texture.width, texture.height, 0, RenderTextureFormat.ARGB32,
                RenderTextureReadWrite.Linear);
            var previous = RenderTexture.active;
            Graphics.Blit(texture, copy);
            RenderTexture.active = copy;
            var read = new Texture2D(width, height, TextureFormat.RGBA32, false, true);
            read.ReadPixels(new Rect(source.x, source.y, width, height), 0, 0, false);
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(copy);
            var pixels = read.GetPixels32();
            Destroy(read);

            const byte opaque = 128;
            int minX = width, minY = height, maxX = -1, maxY = -1;
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    if (pixels[y * width + x].a > opaque)
                    {
                        minX = Mathf.Min(minX, x);
                        maxX = Mathf.Max(maxX, x);
                        minY = Mathf.Min(minY, y);
                        maxY = Mathf.Max(maxY, y);
                    }
                }
            }
            if (maxX < 0)
            {
                return false;
            }
            var middle = new Vector2(minX + maxX + 1, minY + maxY + 1) * 0.5f;
            var farthest = 0f;
            for (var y = minY; y <= maxY; y++)
            {
                for (var x = minX; x <= maxX; x++)
                {
                    if (pixels[y * width + x].a > opaque)
                    {
                        farthest = Mathf.Max(farthest, (new Vector2(x + 0.5f, y + 0.5f) - middle).sqrMagnitude);
                    }
                }
            }
            // textureRect may be trimmed inside the sprite's box: back to box pixels.
            center = middle + sprite.textureRectOffset;
            radius = Mathf.Sqrt(farthest) + 0.5f;
            return true;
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
