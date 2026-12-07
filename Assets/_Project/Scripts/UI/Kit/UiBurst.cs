using System.Collections.Generic;
using OverSmithed.Core;
using UnityEngine;
using UnityEngine.UI;

namespace OverSmithed.UI
{
    /// <summary>
    /// A celebration burst in the UI (<see cref="Play"/>): a gold flash, slow turning light rays, two waves of little
    /// stars and sparks flying out and falling, a shake of a target, and an optional sound. Used by the results screen
    /// when the third star lands ("wow, 3 stars!") and by the "Go!" of the shift. Pure uGUI, local, real time (the
    /// game may be paused). The ray and glow textures are made in code (no extra asset). Put it behind what it
    /// celebrates, centered on it.
    /// </summary>
    public class UiBurst : MonoBehaviour
    {
        [Tooltip("Sprite of the flying little stars (the full star of the UI kit).")]
        [SerializeField] private Sprite _starSprite;
        [Tooltip("Shaken when the burst starts (the stars row). Empty = no shake.")]
        [SerializeField] private RectTransform _shakeTarget;
        [Tooltip("Played with the burst.")]
        [SerializeField] private Sfx _sound = Sfx.ResultsThreeStars;
        [Tooltip("0 = the rays keep turning until Stop. Above 0: they fade out after this many seconds.")]
        [SerializeField, Min(0f)] private float _raysFadeAfter;

        [Header("Sparks")]
        [SerializeField, Min(0)] private int _firstWave = 34;
        [SerializeField, Min(0)] private int _secondWave = 18;
        [SerializeField, Min(0f)] private float _secondWaveDelay = 0.22f;
        [SerializeField] private Vector2 _speed = new(450f, 1150f);
        [SerializeField] private Vector2 _size = new(16f, 46f);
        [SerializeField] private Vector2 _life = new(0.9f, 1.6f);
        [SerializeField] private float _gravity = 1400f;
        [SerializeField] private Color[] _colors =
        {
            new(1f, 0.84f, 0.3f), new(1f, 0.95f, 0.7f), new(1f, 0.63f, 0.2f), Color.white,
        };

        [Header("Rays and flash")]
        [SerializeField] private float _raysSize = 760f;
        [SerializeField] private Color _raysColor = new(1f, 0.85f, 0.45f, 0.45f);
        [SerializeField] private float _raysTurnSpeed = 18f;
        [SerializeField] private float _flashSize = 900f;
        [SerializeField] private Color _flashColor = new(1f, 0.93f, 0.65f, 0.9f);
        [SerializeField, Min(0.05f)] private float _flashTime = 0.45f;

        [Header("Shake")]
        [SerializeField] private float _shakeAmount = 14f;
        [SerializeField, Min(0.05f)] private float _shakeTime = 0.4f;

        private struct Spark
        {
            public RectTransform Rect;
            public Image Image;
            public Vector2 Velocity;
            public float Spin;
            public float Age;
            public float Life;
            public float Size;
            public Color Color;
        }

        private static Texture2D _raysTexture;
        private static Texture2D _glowTexture;

        private readonly List<Spark> _sparks = new();
        private readonly Stack<Image> _pool = new();
        private RawImage _rays;
        private RawImage _flash;
        private float _playingFor = -1f;
        private bool _secondWaveDone;
        private Vector2 _shakeRest;

        /// <summary>Starts the celebration (sound included).</summary>
        public void Play()
        {
            EnsureObjects();
            Stop();
            _playingFor = 0f;
            _secondWaveDone = false;
            if (_shakeTarget != null)
            {
                _shakeRest = _shakeTarget.anchoredPosition;
            }
            _rays.gameObject.SetActive(true);
            _flash.gameObject.SetActive(true);
            Burst(_firstWave, 1f);
            if (_sound != Sfx.None)
            {
                AudioManager.Play(_sound);
            }
        }

        /// <summary>Hides everything at once (the screen closes).</summary>
        public void Stop()
        {
            if (_shakeTarget != null && _playingFor >= 0f)
            {
                _shakeTarget.anchoredPosition = _shakeRest;
            }
            _playingFor = -1f;
            foreach (var spark in _sparks)
            {
                spark.Image.gameObject.SetActive(false);
                _pool.Push(spark.Image);
            }
            _sparks.Clear();
            if (_rays != null)
            {
                _rays.gameObject.SetActive(false);
                _flash.gameObject.SetActive(false);
            }
        }

        private void OnDisable()
        {
            Stop();
        }

        private void Update()
        {
            if (_playingFor < 0f)
            {
                return;
            }
            var dt = Time.unscaledDeltaTime;
            _playingFor += dt;

            if (!_secondWaveDone && _playingFor >= _secondWaveDelay)
            {
                _secondWaveDone = true;
                Burst(_secondWave, 0.7f);
            }

            // Rays: grow in with a small overshoot, then keep turning slowly while the screen is open.
            var grow = Mathf.Clamp01(_playingFor / 0.5f);
            var scale = 1f + 2.2f * Mathf.Pow(grow - 1f, 3f) + 1.2f * Mathf.Pow(grow - 1f, 2f);
            _rays.rectTransform.localScale = Vector3.one * Mathf.Max(0f, scale);
            _rays.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -_playingFor * _raysTurnSpeed);
            var pulse = 0.85f + 0.15f * Mathf.Sin(_playingFor * 2.4f);
            if (_raysFadeAfter > 0f)
            {
                pulse *= 1f - Mathf.Clamp01((_playingFor - _raysFadeAfter) / 0.4f);
            }
            _rays.color = new Color(_raysColor.r, _raysColor.g, _raysColor.b, _raysColor.a * pulse);

            // Flash: a quick bright disc that grows and fades.
            var flashT = Mathf.Clamp01(_playingFor / _flashTime);
            _flash.rectTransform.localScale = Vector3.one * Mathf.Lerp(0.3f, 1.2f, 1f - (1f - flashT) * (1f - flashT));
            _flash.color = new Color(_flashColor.r, _flashColor.g, _flashColor.b, _flashColor.a * (1f - flashT));

            if (_shakeTarget != null)
            {
                var shakeT = _playingFor / _shakeTime;
                _shakeTarget.anchoredPosition = shakeT < 1f
                    ? _shakeRest + Random.insideUnitCircle * (_shakeAmount * (1f - shakeT))
                    : _shakeRest;
            }

            for (var i = _sparks.Count - 1; i >= 0; i--)
            {
                var spark = _sparks[i];
                spark.Age += dt;
                if (spark.Age >= spark.Life)
                {
                    spark.Image.gameObject.SetActive(false);
                    _pool.Push(spark.Image);
                    _sparks.RemoveAt(i);
                    continue;
                }
                spark.Velocity.y -= _gravity * dt;
                spark.Velocity *= 1f - 1.6f * dt; // air drag: they fan out, then float down
                spark.Rect.anchoredPosition += spark.Velocity * dt;
                spark.Rect.localRotation *= Quaternion.Euler(0f, 0f, spark.Spin * dt);
                var t = spark.Age / spark.Life;
                // Pop in, then shrink and fade at the end of the life.
                var size = spark.Size * (t < 0.1f ? t / 0.1f : 1f - Mathf.Max(0f, t - 0.6f) / 0.4f * 0.6f);
                spark.Rect.sizeDelta = new Vector2(size, size);
                var color = spark.Color;
                color.a *= t < 0.7f ? 1f : 1f - (t - 0.7f) / 0.3f;
                spark.Image.color = color;
                _sparks[i] = spark;
            }
        }

        private void Burst(int count, float power)
        {
            for (var i = 0; i < count; i++)
            {
                var image = _pool.Count > 0 ? _pool.Pop() : CreateSparkImage();
                image.gameObject.SetActive(true);
                image.transform.SetAsLastSibling();
                var angle = Random.Range(0f, Mathf.PI * 2f);
                var direction = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle) * 0.8f + 0.35f).normalized;
                var spark = new Spark
                {
                    Rect = (RectTransform)image.transform,
                    Image = image,
                    Velocity = direction * Random.Range(_speed.x, _speed.y) * power,
                    Spin = Random.Range(-360f, 360f),
                    Life = Random.Range(_life.x, _life.y),
                    Size = Random.Range(_size.x, _size.y) * Mathf.Lerp(0.7f, 1f, power),
                    Color = _colors.Length > 0 ? _colors[Random.Range(0, _colors.Length)] : Color.white,
                };
                spark.Rect.anchoredPosition = direction * Random.Range(10f, 60f);
                spark.Rect.localRotation = Quaternion.Euler(0f, 0f, Random.Range(0f, 360f));
                spark.Rect.sizeDelta = Vector2.zero;
                _sparks.Add(spark);
            }
        }

        private Image CreateSparkImage()
        {
            var go = new GameObject("Spark", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(transform, false);
            var image = go.GetComponent<Image>();
            image.sprite = _starSprite;
            image.preserveAspect = true;
            image.raycastTarget = false;
            return image;
        }

        private void EnsureObjects()
        {
            if (_rays != null)
            {
                return;
            }
            // Unity null check (not ??=): a texture made in an earlier Play session may be destroyed.
            if (_raysTexture == null)
            {
                _raysTexture = MakeRaysTexture();
            }
            if (_glowTexture == null)
            {
                _glowTexture = MakeGlowTexture();
            }
            _rays = CreateRaw("Rays", _raysTexture, _raysSize);
            _flash = CreateRaw("Flash", _glowTexture, _flashSize);
        }

        private RawImage CreateRaw(string objectName, Texture texture, float size)
        {
            var go = new GameObject(objectName, typeof(RectTransform), typeof(RawImage));
            go.transform.SetParent(transform, false);
            go.transform.SetAsFirstSibling();
            var raw = go.GetComponent<RawImage>();
            raw.texture = texture;
            raw.raycastTarget = false;
            raw.rectTransform.sizeDelta = new Vector2(size, size);
            go.SetActive(false);
            return raw;
        }

        // 14 soft light rays fading out from the center.
        private static Texture2D MakeRaysTexture()
        {
            const int size = 256;
            const int rays = 14;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[size * size];
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var dx = (x + 0.5f) / size * 2f - 1f;
                    var dy = (y + 0.5f) / size * 2f - 1f;
                    var radius = Mathf.Sqrt(dx * dx + dy * dy);
                    var angle = Mathf.Atan2(dy, dx);
                    var ray = Mathf.Pow(Mathf.Max(0f, Mathf.Cos(angle * rays * 0.5f)), 6f);
                    var fade = Mathf.Clamp01(1f - radius) * Mathf.Clamp01(radius * 4f);
                    var a = ray * fade * fade + Mathf.Clamp01(1f - radius * 2.2f) * 0.35f;
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(a) * 255f));
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }

        // A soft round glow.
        private static Texture2D MakeGlowTexture()
        {
            const int size = 128;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[size * size];
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var dx = (x + 0.5f) / size * 2f - 1f;
                    var dy = (y + 0.5f) / size * 2f - 1f;
                    var a = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)(a * a * 255f));
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }
    }
}
