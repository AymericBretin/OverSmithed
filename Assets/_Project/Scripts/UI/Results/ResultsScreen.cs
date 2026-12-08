using System.Collections.Generic;
using OverSmithed.Core;
using OverSmithed.Levels;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace OverSmithed.UI
{
    /// <summary>
    /// Results screen at the end of a shift (UI-11; prefab UI/Prefabs/Screens/ResultsScreen, under the level's HUD
    /// canvas, below the pause menu). Same look as the loading screen: the forge shutter drops from the top with a
    /// small bounce over the forge background (<see cref="ForgeBackdrop"/>), the logo, then in the middle the stars and
    /// the coins instead of the little forge, the level name, and Back to map at the bottom.
    /// Opens on every machine a moment after "Time's up!" and shows the <see cref="ShiftTimer.Result"/> the host sent
    /// (CR-17). Coins count up, then the stars pop in one by one.
    /// Only the host goes back to the map: clients see a waiting line instead, and follow the host's scene load (the
    /// loading screen drops over this one). No network data of its own.
    /// </summary>
    public class ResultsScreen : MonoBehaviour
    {
        [Tooltip("Everything shown while the screen is open. Hidden when closed.")]
        [SerializeField] private GameObject _content;
        [SerializeField] private KeepSelection _keepSelection;

        [Header("Shutter (seconds, real time)")]
        [Tooltip("Everything that slides: background, beam and content. Its rest position is 0 (covering).")]
        [SerializeField] private RectTransform _curtain;
        [Tooltip("Extra height below the screen (the beam), so the curtain starts fully out.")]
        [SerializeField, Min(0f)] private float _beamHeight = 60f;
        [SerializeField, Min(0.05f)] private float _dropTime = 0.38f;
        [SerializeField, Min(0f)] private float _bounceHeight = 22f;
        [SerializeField, Min(0.01f)] private float _bounceTime = 0.22f;
        [Tooltip("Pop in one after the other once the shutter starts dropping (logo, stars, coins, texts, button).")]
        [SerializeField] private RectTransform[] _popIns;
        [SerializeField, Min(0f)] private float _popDelay = 0.08f;
        [SerializeField, Min(0f)] private float _popStep = 0.05f;
        [SerializeField, Min(0.05f)] private float _popTime = 0.3f;

        [Header("Result")]
        [SerializeField] private TMP_Text _title;
        [SerializeField] private StarRating _stars;
        [Tooltip("The 3 star images, in order: each pops when it fills.")]
        [SerializeField] private RectTransform[] _starPops = new RectTransform[3];
        [SerializeField] private TMP_Text _coinsText;
        [Tooltip("Big burst played when the third star lands.")]
        [SerializeField] private UiBurst _threeStars;

        [Header("Choice")]
        [Tooltip("Shown on the host only.")]
        [SerializeField] private Button _backToMapButton;
        [Tooltip("Shown on the other machines instead of the buttons.")]
        [SerializeField] private GameObject _waitingNote;

        [Header("Timing (seconds, real time)")]
        [Tooltip("Wait after the end of the shift, so \"Time's up!\" is seen first.")]
        [SerializeField, Min(0f)] private float _showDelay = 2.6f;
        [Tooltip("Coins start counting this long after the shutter starts dropping.")]
        [SerializeField, Min(0f)] private float _coinsStart = 0.7f;
        [SerializeField, Min(0.01f)] private float _coinsCountTime = 1f;
        [SerializeField, Min(0.01f)] private float _starInterval = 0.4f;
        [SerializeField, Min(0.01f)] private float _starPopTime = 0.3f;
        [Tooltip("Size at the start of a star pop (1 = normal size).")]
        [SerializeField] private float _starPopFrom = 1.8f;

        private static readonly Dictionary<string, string> LabelKeys = new()
        {
            { "Shift over!", "results.shiftOver" },
            { "Back to map", "pause.map" },
            { "Waiting for the host...", "results.waitForHost" },
        };

        private readonly MenuLabelBindings _labels = new();
        private ShiftTimer _shift;
        private ShiftResult _result;
        private float _endedFor = -1f; // real seconds since the shift ended (-1: not ended)
        private float _openFor;        // real seconds since the screen opened
        private int _shownStars;
        private int _shownCoins;
        private bool _shutterLanded;
        private bool _open;
        private bool _leaving;

        /// <summary>True while the screen is shown.</summary>
        public bool IsOpen => _open;

        private void Awake()
        {
            _labels.Capture(_content, LabelKeys);
            _backToMapButton.onClick.AddListener(BackToMap);
            _content.SetActive(false);
        }

        private void Update()
        {
            var shift = ShiftTimer.Current;
            if (shift != _shift)
            {
                _shift = shift;
                Close();
            }
            if (shift == null || !shift.HasResult)
            {
                // A shift started again (or no shift): nothing to show.
                _endedFor = -1f;
                Close();
                return;
            }

            var deltaTime = Time.unscaledDeltaTime;
            if (!_open)
            {
                _endedFor = _endedFor < 0f ? 0f : _endedFor + deltaTime;
                if (_endedFor >= _showDelay)
                {
                    Open(shift);
                }
                return;
            }
            _openFor += deltaTime;
            AnimateShutter();
            AnimatePopIns();
            AnimateResult();
        }

        // ---------- Open / close ----------

        private void Open(ShiftTimer shift)
        {
            _open = true;
            _leaving = false;
            _openFor = 0f;
            _shownStars = 0;
            _shutterLanded = false;
            _shownCoins = 0;
            AudioManager.Play(Sfx.UiOpen);
            _result = shift.Result;

            var level = shift.Level;
            _labels.Refresh();
            _title.text = level != null
                ? MenuLanguage.LevelName(level.DisplayName)
                : MenuLanguage.Text("results.shiftOver", "Shift over");
            _stars.Value = 0;
            _coinsText.text = "0";
            foreach (var star in _starPops)
            {
                if (star != null)
                {
                    star.localScale = Vector3.one;
                }
            }

            var isHost = NetworkManager.Singleton != null && NetworkManager.Singleton.IsHost;
            _backToMapButton.gameObject.SetActive(isHost);
            _backToMapButton.interactable = true;
            _waitingNote.SetActive(!isHost);

            _content.SetActive(true);
            // A menu: the mouse cursor shows (hidden again when the screen closes or the level unloads).
            GameCursor.SetMenuOpen(this, true);
            AnimateShutter();
            AnimatePopIns();
            var selected = isHost ? _backToMapButton.gameObject : null;
            _keepSelection.DefaultSelection = selected;
            _keepSelection.Select(selected);
            Debug.Log($"[Results] {_result}");
        }

        private void Close()
        {
            if (!_open)
            {
                return;
            }
            _open = false;
            GameCursor.SetMenuOpen(this, false);
            if (_threeStars != null)
            {
                _threeStars.Stop();
            }
            _content.SetActive(false);
            if (EventSystem.current != null)
            {
                EventSystem.current.SetSelectedGameObject(null);
            }
        }

        // ---------- Animation ----------

        // Drop: fast then soft landing, then a small bounce (the beam hits the floor). Same as the loading screen.
        private void AnimateShutter()
        {
            var bounce = 0f;
            var t = Mathf.Clamp01(_openFor / _dropTime);
            var cover = 1f - (1f - t) * (1f - t) * (1f - t);
            if (t >= 1f)
            {
                var u = (_openFor - _dropTime) / _bounceTime;
                bounce = u < 1f ? Mathf.Sin(u * Mathf.PI) * _bounceHeight * (1f - u) : 0f;
            }
            if (t >= 1f && !_shutterLanded)
            {
                _shutterLanded = true;
                AudioManager.Play(Sfx.UiShutter);
            }
            var height = ((RectTransform)transform).rect.height + _beamHeight;
            _curtain.anchoredPosition = new Vector2(0f, (1f - cover) * height - bounce);
        }

        // One after the other (back ease), timed from the start of the drop.
        private void AnimatePopIns()
        {
            for (var i = 0; i < _popIns.Length; i++)
            {
                if (_popIns[i] == null)
                {
                    continue;
                }
                var t = Mathf.Clamp01((_openFor - _popDelay - i * _popStep) / _popTime);
                const float overshoot = 1.9f;
                var scale = t <= 0f ? 0f : 1f + (overshoot + 1f) * Mathf.Pow(t - 1f, 3f) + overshoot * Mathf.Pow(t - 1f, 2f);
                _popIns[i].localScale = Vector3.one * scale;
            }
        }

        // Coins count up, then the stars fill one by one with a pop.
        private void AnimateResult()
        {
            var countT = Mathf.Clamp01((_openFor - _coinsStart) / _coinsCountTime);
            var eased = 1f - (1f - countT) * (1f - countT);
            var coins = Mathf.RoundToInt(Mathf.Lerp(0f, _result.Coins, eased));
            _coinsText.text = coins.ToString();
            if (coins != _shownCoins)
            {
                // Clicks while the coins count up (the sound's min interval keeps them apart).
                _shownCoins = coins;
                AudioManager.Play(Sfx.ResultsCoin, 0.8f, 0.9f + 0.3f * countT);
            }

            var starsStart = _coinsStart + _coinsCountTime;
            var stars = _openFor < starsStart ? 0 : Mathf.Min(_result.Stars, 1 + (int)((_openFor - starsStart) / _starInterval));
            if (stars != _shownStars)
            {
                if (stars > _shownStars)
                {
                    // Each star a bit higher.
                    AudioManager.Play(Sfx.ResultsStar, 1f, 1f + 0.12f * (stars - 1));
                    if (stars >= 3 && _threeStars != null)
                    {
                        _threeStars.Play();
                    }
                }
                _shownStars = stars;
                _stars.Value = stars;
            }
            for (var i = 0; i < _starPops.Length; i++)
            {
                if (_starPops[i] == null || i >= _shownStars)
                {
                    continue;
                }
                var age = _openFor - (starsStart + i * _starInterval);
                var popT = Mathf.Clamp01(age / _starPopTime);
                _starPops[i].localScale = Vector3.one * Mathf.Lerp(_starPopFrom, 1f, 1f - (1f - popT) * (1f - popT));
            }
        }

        // ---------- Host choice ----------

        // The screen stays (players stay still) until the loading screen covers it and the level unloads.
        private void BackToMap()
        {
            if (_leaving)
            {
                return;
            }
            _leaving = true;
            _backToMapButton.interactable = false;
            // A scene must not load with time stopped (local pause).
            GamePause.SetTimeStopped(false);
            if (!SceneFlow.GoToWorldMap())
            {
                _leaving = false;
                _backToMapButton.interactable = true;
                _keepSelection.Select(_backToMapButton.gameObject);
            }
        }
    }
}
