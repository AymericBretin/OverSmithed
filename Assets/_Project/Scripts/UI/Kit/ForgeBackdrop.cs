using UnityEngine;
using UnityEngine.UI;

namespace OverSmithed.UI
{
    /// <summary>
    /// The animated forge background of the loading screen, for other full screens (results screen, UI-11): a slowly
    /// scrolling wallpaper of forge pictograms, a pulsing glow, embers rising and a floating logo. Looks only, real
    /// time (keeps moving while the game is paused).
    /// </summary>
    public class ForgeBackdrop : MonoBehaviour
    {
        [Header("Background pattern")]
        [Tooltip("Tiled silhouettes of forge pictograms (RawImage, texture in Repeat mode).")]
        [SerializeField] private RawImage _pattern;
        [Tooltip("Size of one pattern tile on screen (canvas pixels).")]
        [SerializeField, Min(16f)] private float _patternTileSize = 640f;
        [Tooltip("Scroll speed in canvas pixels per second (diagonal: right and down).")]
        [SerializeField] private Vector2 _patternSpeed = new(28f, -28f);

        [Header("Glow and logo")]
        [SerializeField] private Image _glow;
        [SerializeField, Range(0f, 1f)] private float _glowAlpha = 0.22f;
        [Tooltip("Floats gently up and down.")]
        [SerializeField] private RectTransform _logo;

        [Header("Embers")]
        [SerializeField] private RectTransform _embersArea;
        [SerializeField] private RectTransform[] _embers;

        private Vector2 _logoRest;
        private Vector2[] _emberSpeed;
        private float[] _emberPhase;
        private float _clock;

        private void Awake()
        {
            if (_logo != null)
            {
                _logoRest = _logo.anchoredPosition;
            }
            _emberSpeed = new Vector2[_embers.Length];
            _emberPhase = new float[_embers.Length];
        }

        private void OnEnable()
        {
            _clock = 0f;
            for (var i = 0; i < _embers.Length; i++)
            {
                SpawnEmber(i, true);
            }
        }

        private void Update()
        {
            var deltaTime = Time.unscaledDeltaTime;
            _clock += deltaTime;

            if (_pattern != null)
            {
                var size = _pattern.rectTransform.rect.size / _patternTileSize;
                var offset = -_patternSpeed * (Time.unscaledTime / _patternTileSize);
                offset.x -= Mathf.Floor(offset.x);
                offset.y -= Mathf.Floor(offset.y);
                _pattern.uvRect = new Rect(offset, size);
            }
            if (_glow != null)
            {
                var color = _glow.color;
                color.a = _glowAlpha * (0.85f + 0.15f * Mathf.Sin(_clock * 2.2f));
                _glow.color = color;
            }
            if (_logo != null)
            {
                _logo.anchoredPosition = _logoRest + Vector2.up * (Mathf.Sin(_clock * 1.6f) * 6f);
            }
            AnimateEmbers(deltaTime);
        }

        private void AnimateEmbers(float deltaTime)
        {
            if (_embersArea == null)
            {
                return;
            }
            var height = _embersArea.rect.height;
            for (var i = 0; i < _embers.Length; i++)
            {
                var ember = _embers[i];
                var position = ember.anchoredPosition;
                position.y += _emberSpeed[i].y * deltaTime;
                position.x += Mathf.Sin(_clock * 1.3f + _emberPhase[i]) * _emberSpeed[i].x * deltaTime;
                ember.anchoredPosition = position;
                // Fades out toward the top.
                var graphic = ember.GetComponent<Graphic>();
                var color = graphic.color;
                color.a = Mathf.Clamp01(1.2f - position.y / height) * 0.8f;
                graphic.color = color;
                if (position.y > height)
                {
                    SpawnEmber(i, false);
                }
            }
        }

        private void SpawnEmber(int index, bool anywhere)
        {
            if (_embersArea == null)
            {
                return;
            }
            var rect = _embersArea.rect;
            var ember = _embers[index];
            ember.anchoredPosition = new Vector2(Random.Range(0f, rect.width), anywhere ? Random.Range(0f, rect.height) : -20f);
            ember.localScale = Vector3.one * Random.Range(0.6f, 1.3f);
            ember.localRotation = Quaternion.Euler(0f, 0f, Random.Range(0f, 90f));
            _emberSpeed[index] = new Vector2(Random.Range(10f, 30f), Random.Range(35f, 80f));
            _emberPhase[index] = Random.Range(0f, 6.3f);
        }
    }
}
