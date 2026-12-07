using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace OverSmithed.UI
{
    /// <summary>
    /// An item icon on a small dark see-through circle, the same for every item (the icons above the items). The circle
    /// sprite is drawn by code; a drawing too big for the circle is shrunk and centered so it fits inside (measured once
    /// per sprite from its opaque pixels; <see cref="SetIcon"/> also fits the icons of a station's step tiles). Local
    /// look only.
    /// </summary>
    public static class IconCircle
    {
        /// <summary>Tint of the circle: dark and see-through.</summary>
        public static readonly Color CircleColor = new(0.05f, 0.04f, 0.03f, 0.62f);

        private static Sprite _circle;
        // Per icon sprite: its drawing's center and radius in pixels (from the sprite box's bottom-left corner).
        private static readonly Dictionary<Sprite, (Vector2 Center, float Radius)> _drawings = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _circle = null;
            _drawings.Clear();
        }

        /// <summary>A white disc with a soft 1-2 px edge, tinted by the Image color.</summary>
        public static Sprite CircleSprite
        {
            get
            {
                if (_circle == null)
                {
                    _circle = CreateCircleSprite(128);
                }
                return _circle;
            }
        }

        /// <summary>
        /// A circle (<paramref name="circleSize"/> wide, centered on its parent point) with an empty icon image inside.
        /// Set the icon with <see cref="SetIcon"/>.
        /// </summary>
        public static Image Create(Transform parent, float circleSize, out Image icon, string name = "Circle")
        {
            var circleGo = new GameObject(name, typeof(RectTransform), typeof(Image));
            circleGo.transform.SetParent(parent, false);
            var circle = circleGo.GetComponent<Image>();
            circle.sprite = CircleSprite;
            circle.color = CircleColor;
            circle.raycastTarget = false;
            circle.rectTransform.sizeDelta = new Vector2(circleSize, circleSize);

            var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(Image));
            iconGo.transform.SetParent(circleGo.transform, false);
            icon = iconGo.GetComponent<Image>();
            icon.raycastTarget = false;
            return circle;
        }

        /// <summary>
        /// Puts <paramref name="sprite"/> in the icon image of a circle: centered on its drawing, its box at most
        /// <paramref name="maxIconSize"/> wide, and the drawing <paramref name="padding"/> inside the circle's edge.
        /// </summary>
        public static void SetIcon(Image icon, Sprite sprite, float circleSize, float maxIconSize, float padding)
        {
            icon.sprite = sprite;
            icon.enabled = sprite != null;
            if (sprite == null)
            {
                return;
            }
            var rect = sprite.rect.size;
            if (!_drawings.TryGetValue(sprite, out var drawing))
            {
                if (!TryMeasureDrawing(sprite, out drawing.Center, out drawing.Radius))
                {
                    drawing = (rect * 0.5f, rect.magnitude * 0.5f);
                }
                _drawings[sprite] = drawing;
            }
            var scale = Mathf.Min(maxIconSize / Mathf.Max(rect.x, rect.y), (circleSize * 0.5f - padding) / drawing.Radius);
            icon.rectTransform.sizeDelta = rect * scale;
            icon.rectTransform.anchoredPosition = (rect * 0.5f - drawing.Center) * scale;
        }

        private static Sprite CreateCircleSprite(int size)
        {
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "IconCircle",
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

        // The drawing's center and radius in pixels, from its opaque pixels only: some drawn sprites have nearly
        // invisible specks around the drawing, which Unity's Tight mesh counts. The icon textures are not readable:
        // copied through a RenderTexture once per sprite.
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
            Object.Destroy(read);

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
    }
}
