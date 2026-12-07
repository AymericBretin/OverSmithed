using System.Collections.Generic;
using OverSmithed.Core;
using OverSmithed.Counters;
using OverSmithed.Items;
using OverSmithed.Players;
using OverSmithed.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OverSmithed.Crafting
{
    /// <summary>
    /// The small menu above a station when the item on it can become several things (a hot ingot on the anvil: blade,
    /// axe head or hammer head). It sits where the progress bar appears (World Space canvas turned to the camera, drawn
    /// over the decor by <see cref="WorldUiOnTop"/>): one small kit button per choice with the item's icon, the gold
    /// focus frame on the chosen one, and a badge with the key that changes it (Throw, this machine's own keys). Pops
    /// in when the item arrives, pops the chosen button when the choice changes, and goes away at the first strike (the
    /// progress bar takes its place). Local look only: every machine reads the station.
    /// </summary>
    public class StationChoiceMenu : MonoBehaviour
    {
        private const string ThrowActionName = "Player/Throw";

        [SerializeField] private Station _station;
        [Tooltip("What grows and shrinks (the row of buttons and the key badge).")]
        [SerializeField] private RectTransform _scaled;
        [Tooltip("Row that holds one button per choice.")]
        [SerializeField] private RectTransform _slotsParent;
        [Tooltip("Inactive button copied for each choice: children \"Icon\" (the item) and \"FocusFrame\" (shown on " +
                 "the chosen one).")]
        [SerializeField] private RectTransform _slotTemplate;
        [Tooltip("Text in the key badge: the Throw keys of this machine's players.")]
        [SerializeField] private TMP_Text _keyText;
        [Tooltip("Font size of the key name with one key, and with several keys (\"Y / F\": local players on one " +
                 "machine). The badge grows with the text, the arrow stays next to it.")]
        [SerializeField] private float _oneKeySize = 40f;
        [SerializeField] private float _severalKeysSize = 30f;

        [Header("Looks")]
        [SerializeField] private float _selectedScale = 1.1f;
        [SerializeField] private float _otherScale = 0.9f;
        [Tooltip("Icons of the buttons not chosen are a bit faded.")]
        [SerializeField, Range(0f, 1f)] private float _otherIconAlpha = 0.55f;
        [SerializeField, Min(0.01f)] private float _showTime = 0.18f;
        [SerializeField, Min(0.01f)] private float _hideTime = 0.12f;
        [Tooltip("Extra size of the chosen icon when the choice changes, and how long the pop lasts (seconds).")]
        [SerializeField] private float _popScale = 0.3f;
        [SerializeField, Min(0.01f)] private float _popTime = 0.22f;

        private readonly List<RectTransform> _slots = new();
        private readonly List<GameObject> _frames = new();
        private readonly List<Image> _icons = new();
        private readonly List<ItemDefinition> _slotItems = new();
        private readonly List<string> _keyNames = new();
        private float _shown;
        private float _popTimer;
        // Local time an item last arrived on the station: its first choice is picked by the host, no tick then.
        private float _itemArrivedAt = float.MinValue;
        private bool _wasWanted;

        private void Awake()
        {
            if (_scaled != null)
            {
                _scaled.localScale = Vector3.zero;
            }
            if (_slotTemplate != null)
            {
                _slotTemplate.gameObject.SetActive(false);
            }
        }

        private void OnEnable()
        {
            if (_station != null)
            {
                _station.ChoiceChanged += HandleChoiceChanged;
                _station.ItemChanged += HandleItemChanged;
            }
        }

        private void HandleItemChanged(Counter counter)
        {
            _itemArrivedAt = Time.time;
        }

        private void OnDisable()
        {
            if (_station != null)
            {
                _station.ChoiceChanged -= HandleChoiceChanged;
                _station.ItemChanged -= HandleItemChanged;
            }
        }

        private void HandleChoiceChanged(Station station)
        {
            _popTimer = _popTime;
            // A player cycled the choice (not the host's first pick when the item was put down).
            if (Time.time - _itemArrivedAt > 0.3f)
            {
                AudioManager.PlayAt(Sfx.StationChoice, station.ItemPoint.position);
            }
        }

        private void LateUpdate()
        {
            if (_station == null || _scaled == null)
            {
                return;
            }
            var deltaTime = Time.unscaledDeltaTime;
            var wanted = _station.CanChoose;
            if (wanted)
            {
                RefreshSlots();
                if (!_wasWanted)
                {
                    RefreshHint();
                    // A new item: no pop on top of the show animation.
                    _popTimer = 0f;
                }
            }
            _wasWanted = wanted;
            _shown = Mathf.MoveTowards(_shown, wanted ? 1f : 0f, deltaTime / (wanted ? _showTime : _hideTime));
            // Back ease on the way in (small overshoot), straight on the way out.
            var shown = wanted ? 1f + 2.4f * Mathf.Pow(_shown - 1f, 3f) + 1.4f * Mathf.Pow(_shown - 1f, 2f) : _shown;
            _scaled.localScale = Vector3.one * Mathf.Max(0f, shown);
            if (_shown <= 0f)
            {
                return;
            }

            _popTimer = Mathf.Max(0f, _popTimer - deltaTime);
            var pop = _popTimer > 0f ? Mathf.Sin((1f - _popTimer / _popTime) * Mathf.PI) * _popScale : 0f;
            var chosen = wanted ? _station.ChosenOutput : null;
            for (var i = 0; i < _slots.Count; i++)
            {
                var selected = _slotItems[i] == chosen;
                if (_frames[i] != null)
                {
                    _frames[i].SetActive(selected);
                }
                if (_icons[i] != null)
                {
                    var color = _icons[i].color;
                    color.a = selected ? 1f : _otherIconAlpha;
                    _icons[i].color = color;
                }
                var scale = selected ? _selectedScale + pop : _otherScale;
                _slots[i].localScale = Vector3.one * scale;
            }
        }

        // One slot per choice; rebuilt only when the choices change.
        private void RefreshSlots()
        {
            var choices = _station.Choices;
            var same = choices.Count == _slotItems.Count;
            for (var i = 0; same && i < choices.Count; i++)
            {
                same = choices[i].Output == _slotItems[i];
            }
            if (same || _slotTemplate == null || _slotsParent == null)
            {
                return;
            }
            foreach (var slot in _slots)
            {
                if (slot != null)
                {
                    Destroy(slot.gameObject);
                }
            }
            _slots.Clear();
            _frames.Clear();
            _icons.Clear();
            _slotItems.Clear();
            foreach (var recipe in choices)
            {
                var slot = Instantiate(_slotTemplate, _slotsParent, false);
                slot.gameObject.SetActive(true);
                slot.name = "Slot_" + (recipe.Output != null ? recipe.Output.name : "?");
                var icon = slot.Find("Icon");
                Image image = null;
                if (icon != null && icon.TryGetComponent(out image))
                {
                    image.sprite = recipe.Output != null ? recipe.Output.Icon : null;
                    image.enabled = image.sprite != null;
                }
                var frame = slot.Find("FocusFrame");
                _slots.Add(slot);
                _frames.Add(frame != null ? frame.gameObject : null);
                _icons.Add(image);
                _slotItems.Add(recipe.Output);
            }
        }

        // The Throw keys of this machine's joined players, each name once ("Y / F").
        private void RefreshHint()
        {
            if (_keyText == null)
            {
                return;
            }
            _keyNames.Clear();
            var localPlayers = LocalPlayersManager.Instance;
            if (localPlayers != null)
            {
                foreach (var slot in localPlayers.Slots)
                {
                    if (slot == null || slot.State != LocalPlayerSlot.SlotState.Joined)
                    {
                        continue;
                    }
                    var key = ControlHints.KeyName(slot.Input.actions, ThrowActionName, slot.ControlScheme, slot.Device);
                    if (!_keyNames.Contains(key))
                    {
                        _keyNames.Add(key);
                    }
                }
            }
            _keyText.text = _keyNames.Count > 0 ? string.Join(" / ", _keyNames) : "Throw";
            // A fixed size (no auto size): an auto-sized text asks the layout for its widest size and pushed the arrow
            // out of the badge with two keys.
            _keyText.enableAutoSizing = false;
            _keyText.textWrappingMode = TextWrappingModes.NoWrap;
            _keyText.fontSize = _keyNames.Count > 1 || _keyNames.Count == 0 ? _severalKeysSize : _oneKeySize;
        }
    }
}
