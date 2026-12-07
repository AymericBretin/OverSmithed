using System.Collections.Generic;
using OverSmithed.Core;
using OverSmithed.Interaction;
using OverSmithed.Items;
using OverSmithed.UI;
using UnityEngine;
using UnityEngine.UI;

namespace OverSmithed.Crafting
{
    /// <summary>
    /// The progress bar above a station (World Space canvas turned to the camera, kit <see cref="ProgressBar"/>).
    /// Hidden while nothing is being worked; pops in when the work starts, follows <see cref="Station.Progress"/>, and
    /// on completion gives a last pop at full and shrinks away. Local look only, every machine reads the station.
    /// STEPS: when the item on a tap station makes several parts (<see cref="Station.Steps"/>: hot ingot → hammer head
    /// → axe head → blade), the bar shows as soon as the item is put down, with a mark at each step and, above it, a kit
    /// tile (purple button art) with the part's icon and a small arrow pointing at the mark. Parts not reached yet are
    /// dark and smaller, the part the item is now has the gold focus frame, steps passed get a check; reaching a step
    /// pops its tile with a sound.
    /// SIZE: the bar is COMPACT (about one cell wide, so two stations side by side never overlap) unless one of this
    /// machine's players targets the station (<see cref="Interactable.IsHighlighted"/>): then it grows to its full size
    /// and shows the step tiles. Untargeted, a station with steps shows its bar only once the work started. The furnace
    /// stays compact (<see cref="_expandWhenTargeted"/> off: it only tells the cooking time).
    /// ROUND GAUGE (<see cref="_roundGauge"/>, furnace): instead of the bar, a disc that fills like a clock (kit colors,
    /// drawn by code) with the icon of what is being made in the middle: readable in one cell.
    /// </summary>
    public class StationProgressBar : MonoBehaviour
    {
        [SerializeField] private Station _station;
        [SerializeField] private ProgressBar _bar;
        [Tooltip("What grows and shrinks (the bar itself).")]
        [SerializeField] private RectTransform _scaled;
        [SerializeField, Min(0.01f)] private float _showTime = 0.18f;
        [SerializeField, Min(0.01f)] private float _hideTime = 0.12f;
        [SerializeField, Min(0.01f)] private float _doneTime = 0.35f;
        [SerializeField, Min(1f)] private float _donePop = 1.25f;

        [Header("Size")]
        [Tooltip("Size of the bar while no local player targets the station (about one cell: 100 = 1 m).")]
        [SerializeField] private Vector2 _compactSize = new(90f, 30f);
        [Tooltip("On: the bar grows to its full size (and shows the step tiles) while a player of this machine targets " +
                 "the station. Off (furnace): always compact.")]
        [SerializeField] private bool _expandWhenTargeted = true;
        [SerializeField, Min(0.01f)] private float _expandTime = 0.15f;

        [Header("Round gauge (furnace)")]
        [Tooltip("On: a round gauge that fills like a clock replaces the bar (its size = Compact Size).")]
        [SerializeField] private bool _roundGauge;
        [SerializeField] private Color _gaugeRimColor = new(0.86f, 0.58f, 0.82f, 1f);
        [SerializeField] private Color _gaugeBackColor = new(0.24f, 0.08f, 0.2f, 1f);
        [SerializeField] private Color _gaugeFillColor = new(1f, 0.78f, 0.18f, 1f);
        [Tooltip("Rim width, and the gap between the back and the fill (canvas units).")]
        [SerializeField] private float _gaugeRim = 5f;
        [SerializeField] private float _gaugeGap = 4f;
        [Tooltip("The icon of what is being made, in the middle (part of the gauge's size). 0 = none.")]
        [SerializeField, Range(0f, 1f)] private float _gaugeIcon = 0.55f;

        [Header("Steps (several parts from one item)")]
        [Tooltip("Kit art of a step: the tile (purple button, 9-sliced), the gold frame of the current part (same " +
                 "rect), the check of a step passed, and the arrow from the tile down to its mark.")]
        [SerializeField] private Sprite _tileSprite;
        [SerializeField] private Sprite _frameSprite;
        [SerializeField] private Sprite _checkSprite;
        [SerializeField] private Sprite _pointerSprite;
        [Tooltip("Width of the bar when it shows steps (wider so the tiles do not touch). Its own width otherwise.")]
        [SerializeField] private float _stepsBarWidth = 420f;
        [Tooltip("Size of a step tile (canvas units) and how thin its 9-sliced border is (higher = thinner).")]
        [SerializeField] private float _tileSize = 116f;
        [SerializeField] private float _tileSlice = 2f;
        [Tooltip("The part's drawing fits in a circle this wide inside the tile; its box is never bigger than the max.")]
        [SerializeField] private float _iconFit = 100f;
        [SerializeField] private float _iconMax = 124f;
        [Tooltip("The arrow under the tile, pointing at the bar (canvas units). Its tip sits this far above the bar.")]
        [SerializeField] private Vector2 _pointerSize = new(30f, 18f);
        [SerializeField] private float _pointerGap = 2f;
        [Tooltip("The check on a step passed, at the tile's top-right corner.")]
        [SerializeField] private Vector2 _checkSize = new(46f, 37f);
        [Tooltip("Width of the mark across the bar at each step but the last (the end of the bar).")]
        [SerializeField] private float _markWidth = 5f;
        [SerializeField] private Color _markColor = new(0.17f, 0.11f, 0.07f, 0.9f);
        [Tooltip("A part not reached yet: darker tile, faded icon, a bit smaller.")]
        [SerializeField] private Color _aheadTint = new(0.55f, 0.5f, 0.6f, 1f);
        [SerializeField, Range(0f, 1f)] private float _aheadAlpha = 0.55f;
        [SerializeField] private float _aheadScale = 0.85f;
        [Tooltip("The part the item is now (the last step reached).")]
        [SerializeField] private float _currentScale = 1f;
        [Tooltip("A step reached before the current one.")]
        [SerializeField] private float _passedScale = 0.85f;
        [Tooltip("Extra size of a step's tile when it is reached, and how long the pop lasts (seconds).")]
        [SerializeField] private float _stepPopScale = 0.35f;
        [SerializeField, Min(0.01f)] private float _stepPopTime = 0.28f;

        private sealed class StepMark
        {
            public RectTransform Root;   // at the arrow's tip, above the bar: the tile grows from there
            public Image Tile;
            public Image Icon;
            public Image Frame;
            public Image Check;
            public Image Pointer;
            public Image Mark;
            public float Fraction;       // where its mark is along the fill, 0..1
            public float Pop;
        }

        private readonly List<StepMark> _marks = new();
        // What the marks show now (outputs and strikes), to rebuild only on a change.
        private readonly List<(ItemDefinition Output, int Strikes)> _shownSteps = new();
        private float _shown;      // 0 hidden .. 1 fully shown
        private float _doneTimer;  // > 0 while the "done" pop plays
        private float _value;      // shown value: slides up to the real progress (a strike adds a step)
        private int _reached;      // steps reached, as shown (all of them during the done pop)
        private Vector2 _fullSize;  // the bar's own size in the prefab (full size without steps)
        private float _expand;      // 0 compact .. 1 full size
        private Interactable _interactable;
        private Image _gaugeFill;
        private Image _gaugeIconImage;
        private ItemDefinition _gaugeIconItem;

        private void Awake()
        {
            if (_scaled != null)
            {
                _scaled.localScale = Vector3.zero;
            }
            if (_bar != null)
            {
                _fullSize = ((RectTransform)_bar.transform).sizeDelta;
            }
            if (_station != null)
            {
                _interactable = _station.GetComponent<Interactable>();
            }
            if (_roundGauge && _bar != null)
            {
                BuildGauge();
            }
        }

        // The round gauge, in place of the bar's art: rim, back, fill (radial, from the top, clockwise), icon. Stretched
        // on the bar's rect, so it grows and pops with it.
        private void BuildGauge()
        {
            var barRect = (RectTransform)_bar.transform;
            if (barRect.TryGetComponent<Image>(out var barArt))
            {
                barArt.enabled = false;
            }
            foreach (Transform child in barRect)
            {
                child.gameObject.SetActive(false);
            }
            barRect.sizeDelta = _compactSize;
            GaugeDisc("GaugeRim", barRect, 0f, _gaugeRimColor);
            GaugeDisc("GaugeBack", barRect, _gaugeRim, _gaugeBackColor);
            _gaugeFill = GaugeDisc("GaugeFill", barRect, _gaugeRim + _gaugeGap, _gaugeFillColor);
            _gaugeFill.type = Image.Type.Filled;
            _gaugeFill.fillMethod = Image.FillMethod.Radial360;
            _gaugeFill.fillOrigin = (int)Image.Origin360.Top;
            _gaugeFill.fillClockwise = true;
            _gaugeFill.fillAmount = 0f;
            if (_gaugeIcon > 0f)
            {
                var iconGo = new GameObject("GaugeIcon", typeof(RectTransform), typeof(Image));
                iconGo.transform.SetParent(barRect, false);
                _gaugeIconImage = iconGo.GetComponent<Image>();
                _gaugeIconImage.raycastTarget = false;
                _gaugeIconImage.enabled = false;
                WorldUiOnTop.ApplyIfOnTop(_gaugeIconImage);
            }
        }

        private static Image GaugeDisc(string name, RectTransform parent, float inset, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var image = go.GetComponent<Image>();
            image.sprite = IconCircle.CircleSprite;
            image.color = color;
            image.raycastTarget = false;
            var rect = image.rectTransform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(inset, inset);
            rect.offsetMax = new Vector2(-inset, -inset);
            WorldUiOnTop.ApplyIfOnTop(image);
            return image;
        }

        // Round gauge: the fill follows the bar's value; the icon shows what the work makes.
        private void UpdateGauge(float value)
        {
            if (_gaugeFill == null)
            {
                return;
            }
            _gaugeFill.fillAmount = value;
            if (_gaugeIconImage == null)
            {
                return;
            }
            var recipe = _station != null && _station.IsSpawned ? _station.CurrentRecipe : null;
            var output = recipe != null ? recipe.Output : null;
            if (output != null && output != _gaugeIconItem)
            {
                _gaugeIconItem = output;
                var size = _compactSize.x * _gaugeIcon;
                IconCircle.SetIcon(_gaugeIconImage, output.Icon, size, size * 1.2f, 0f);
            }
        }

        private void OnEnable()
        {
            if (_station != null)
            {
                _station.WorkCompleted += HandleWorkCompleted;
                _station.StepReached += HandleStepReached;
            }
        }

        private void OnDisable()
        {
            if (_station != null)
            {
                _station.WorkCompleted -= HandleWorkCompleted;
                _station.StepReached -= HandleStepReached;
            }
        }

        private void HandleWorkCompleted(Station station)
        {
            _doneTimer = _doneTime;
            // The last step's icon pops with the bar.
            if (_marks.Count > 0)
            {
                _reached = _marks.Count;
                _marks[_marks.Count - 1].Pop = _stepPopTime;
            }
        }

        private void HandleStepReached(Station station, int step)
        {
            if (step >= 0 && step < _marks.Count)
            {
                _marks[step].Pop = _stepPopTime;
            }
            AudioManager.PlayAt(Sfx.StationStep, station.ItemPoint.position);
        }

        private void LateUpdate()
        {
            if (_station == null || _bar == null || _scaled == null)
            {
                return;
            }
            var deltaTime = Time.unscaledDeltaTime;
            if (_doneTimer > 0f)
            {
                // Full bar: a quick swell, then it shrinks away (the step marks stay as they were).
                _doneTimer = Mathf.Max(0f, _doneTimer - deltaTime);
                var t = 1f - _doneTimer / _doneTime;
                _bar.Value = 1f;
                UpdateGauge(1f);
                _value = 0f;
                var scale = t < 0.35f
                    ? Mathf.Lerp(1f, _donePop, t / 0.35f)
                    : Mathf.Lerp(_donePop, 0f, (t - 0.35f) / 0.65f);
                _scaled.localScale = Vector3.one * scale;
                _shown = 0f;
                UpdateMarks(deltaTime);
                return;
            }

            // Not spawned (scene unloading, network stopped): nothing to show.
            var spawned = _station.IsSpawned;
            var steps = spawned ? _station.Steps : null;
            var hasSteps = spawned && _station.UsesTaps && steps.Count > 1;
            var targeted = spawned && _expandWhenTargeted && _interactable != null && _interactable.IsHighlighted;
            var wanted = spawned && _station.CurrentRecipe != null
                && (_station.IsWorking || _station.Progress > 0f || (hasSteps && targeted));
            if (wanted)
            {
                RefreshMarks(hasSteps ? steps : null);
                _reached = 0;
                var strikes = _station.ItemStrikes;
                for (var i = 0; i < _shownSteps.Count; i++)
                {
                    if (strikes >= _shownSteps[i].Strikes)
                    {
                        _reached = i + 1;
                    }
                }
            }
            _shown = Mathf.MoveTowards(_shown, wanted ? 1f : 0f, deltaTime / (wanted ? _showTime : _hideTime));
            // Keep the size while the bar hides (no shrink on its way out).
            if (wanted && !_roundGauge)
            {
                _expand = Mathf.MoveTowards(_expand, targeted ? 1f : 0f, deltaTime / _expandTime);
                var full = hasSteps ? new Vector2(_stepsBarWidth, _fullSize.y) : _fullSize;
                var barRect = (RectTransform)_bar.transform;
                barRect.sizeDelta = Vector2.Lerp(_compactSize, full, Mathf.SmoothStep(0f, 1f, _expand));
            }
            var progress = spawned ? _station.Progress : 0f;
            // Going up: slide there quickly (a strike at the anvil jumps one step). Going down (new item): at once.
            _value = progress < _value ? progress : Mathf.Lerp(_value, progress, 1f - Mathf.Exp(-deltaTime * 20f));
            _bar.Value = _value;
            UpdateGauge(_value);
            // Back ease on the way in (small overshoot), straight on the way out.
            var shown = wanted ? 1f + 2.4f * Mathf.Pow(_shown - 1f, 3f) + 1.4f * Mathf.Pow(_shown - 1f, 2f) : _shown;
            _scaled.localScale = Vector3.one * Mathf.Max(0f, shown);
            UpdateMarks(deltaTime);
        }

        // One mark per step (none with a single recipe); rebuilt only when the steps change.
        private void RefreshMarks(IReadOnlyList<RecipeDefinition> steps)
        {
            var count = steps != null ? steps.Count : 0;
            var same = count == _shownSteps.Count;
            for (var i = 0; same && i < count; i++)
            {
                same = steps[i].Output == _shownSteps[i].Output && steps[i].Strikes == _shownSteps[i].Strikes;
            }
            if (same)
            {
                return;
            }
            _shownSteps.Clear();
            for (var i = 0; i < count; i++)
            {
                _shownSteps.Add((steps[i].Output, steps[i].Strikes));
            }
            var barRect = (RectTransform)_bar.transform;
            var fillArea = barRect.Find("Fill Area") as RectTransform;
            while (_marks.Count < count)
            {
                _marks.Add(CreateMark(barRect, fillArea != null ? fillArea : barRect));
            }
            var total = count > 0 ? Mathf.Max(1, _shownSteps[count - 1].Strikes) : 1;
            for (var i = 0; i < _marks.Count; i++)
            {
                var mark = _marks[i];
                var used = i < count;
                mark.Root.gameObject.SetActive(used);
                if (mark.Mark != null)
                {
                    mark.Mark.gameObject.SetActive(used && i < count - 1);
                }
                if (!used)
                {
                    continue;
                }
                var fraction = _shownSteps[i].Strikes / (float)total;
                mark.Fraction = fraction;
                IconCircle.SetIcon(mark.Icon, _shownSteps[i].Output != null ? _shownSteps[i].Output.Icon : null,
                    _iconFit, _iconMax, 0f);
                // The icon's offset centers its drawing: on top of the tile's center.
                mark.Icon.rectTransform.anchoredPosition += TileCenter;
                if (mark.Mark != null)
                {
                    mark.Mark.rectTransform.anchorMin = new Vector2(fraction, 0f);
                    mark.Mark.rectTransform.anchorMax = new Vector2(fraction, 1f);
                    mark.Mark.rectTransform.anchoredPosition = Vector2.zero;
                }
                mark.Pop = 0f;
            }
        }

        // Center of a tile from its step's root (the arrow's tip): the arrow, then the tile above it.
        private Vector2 TileCenter => new(0f, _pointerSize.y - 4f + _tileSize * 0.5f);

        private StepMark CreateMark(RectTransform barRect, RectTransform fillArea)
        {
            var mark = new StepMark();
            var rootGo = new GameObject("Step", typeof(RectTransform));
            rootGo.transform.SetParent(barRect, false);
            mark.Root = (RectTransform)rootGo.transform;
            mark.Root.sizeDelta = Vector2.zero;

            mark.Pointer = CreateImage("Pointer", mark.Root, _pointerSprite, _pointerSize,
                new Vector2(0f, _pointerSize.y * 0.5f));
            mark.Tile = CreateImage("Tile", mark.Root, _tileSprite, Vector2.one * _tileSize, TileCenter);
            mark.Tile.type = Image.Type.Sliced;
            mark.Tile.pixelsPerUnitMultiplier = _tileSlice;
            mark.Icon = CreateImage("Icon", mark.Root, null, Vector2.zero, TileCenter);
            mark.Frame = CreateImage("Frame", mark.Root, _frameSprite, Vector2.one * _tileSize, TileCenter);
            mark.Frame.type = Image.Type.Sliced;
            mark.Frame.pixelsPerUnitMultiplier = _tileSlice;
            mark.Check = CreateImage("Check", mark.Root, _checkSprite, _checkSize,
                TileCenter + new Vector2(_tileSize * 0.5f - 8f, _tileSize * 0.5f - 8f));
            mark.Check.preserveAspect = true;

            // The line across the fill, drawn over it.
            mark.Mark = CreateImage("StepMark", fillArea, null, new Vector2(_markWidth, 0f), Vector2.zero);
            mark.Mark.color = _markColor;
            return mark;
        }

        private static Image CreateImage(string name, RectTransform parent, Sprite sprite, Vector2 size, Vector2 position)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var image = go.GetComponent<Image>();
            image.sprite = sprite;
            image.raycastTarget = false;
            image.rectTransform.sizeDelta = size;
            image.rectTransform.anchoredPosition = position;
            // Made after the canvas' Awake: over the decor like the bar.
            WorldUiOnTop.ApplyIfOnTop(image);
            return image;
        }

        private void UpdateMarks(float deltaTime)
        {
            if (_marks.Count == 0)
            {
                return;
            }
            // The bar's size changes (compact / full): the tiles follow their marks. The fill area is inset in the bar.
            var barRect = (RectTransform)_bar.transform;
            var size = barRect.sizeDelta;
            var fillArea = _marks[0].Mark != null ? _marks[0].Mark.rectTransform.parent as RectTransform : null;
            var inset = fillArea != null && fillArea != barRect ? -fillArea.sizeDelta.x * 0.5f : 0f;
            // The tiles only show at full size (they grow from their arrow's tip).
            var tiles = Mathf.SmoothStep(0f, 1f, _expand);
            for (var i = 0; i < _marks.Count && i < _shownSteps.Count; i++)
            {
                var mark = _marks[i];
                var x = Mathf.Lerp(-size.x * 0.5f + inset, size.x * 0.5f - inset, mark.Fraction);
                mark.Root.anchoredPosition = new Vector2(x, size.y * 0.5f + _pointerGap);
                mark.Pop = Mathf.Max(0f, mark.Pop - deltaTime);
                var pop = mark.Pop > 0f ? Mathf.Sin((1f - mark.Pop / _stepPopTime) * Mathf.PI) * _stepPopScale : 0f;
                var reached = i < _reached;
                var current = i == _reached - 1;
                var scale = current ? _currentScale : reached ? _passedScale : _aheadScale;
                mark.Root.localScale = Vector3.one * ((scale + pop) * tiles);
                var tint = reached ? Color.white : _aheadTint;
                mark.Tile.color = tint;
                mark.Pointer.color = tint;
                mark.Icon.color = new Color(1f, 1f, 1f, reached ? 1f : _aheadAlpha);
                mark.Frame.enabled = current && _frameSprite != null;
                mark.Check.enabled = reached && !current && _checkSprite != null;
            }
        }
    }
}
