using System.Collections.Generic;
using OverSmithed.Orders;
using OverSmithed.UI;
using UnityEngine;

namespace OverSmithed.Levels
{
    /// <summary>
    /// One level of the game, as an asset (Create > OverSmithed > Level): its number on the world map, its name, its
    /// scene, the preview picture of the world map popup (UI-12), the length of its shift, its order menu and rhythm,
    /// and the coins needed for each star.
    /// A level circle on the map points to it (starting the level loads its scene), and the <c>Shift</c> object of the
    /// level scene points to it too: the shift (ShiftTimer), the orders (OrderManager) and the stars (CR-17) read their
    /// settings here. To add a level: a new asset, a scene whose Shift points to it, a circle on the map. No code.
    /// Scene data, the same on every machine: nothing goes on the network.
    /// </summary>
    [CreateAssetMenu(menuName = "OverSmithed/Level", fileName = "Level_")]
    public class LevelDefinition : ScriptableObject
    {
        [Header("Level")]
        [Tooltip("Number on the world map (1 = first level). Also the key of the level's records in the save.")]
        [SerializeField, Min(1)] private int _number = 1;
        [SerializeField] private string _displayName = "Village";
        [Tooltip("Key of the name in the locale files (UI/Resources/MenuLocales). Empty: the name is never translated.")]
        [SerializeField] private string _nameKey;
        [Tooltip("Scene loaded for this level. It must be in the build list, and its Shift object must point to this " +
                 "asset. Empty: the level is not built yet.")]
        [SerializeField] private string _sceneName;
        [Tooltip("Small picture of the level (16:9) for the world map popup. Empty: the popup shows a big \"?\". " +
                 "Menu OverSmithed/Render Level Previews takes a photo from the level's camera; a drawn picture " +
                 "(outside the Photos folder) is never replaced.")]
        [SerializeField] private Sprite _preview;

        [Header("Shift")]
        [Tooltip("Seconds of play (the timer at the start of the shift).")]
        [SerializeField, Min(1f)] private float _shiftDuration = 180f;

        [Header("Orders")]
        [Tooltip("Items the customers of this level can order, with how often at the start and at the end of the " +
                 "shift. \"Fill weights from recipes\" below sets the weights from the work of each item: simple " +
                 "items first, long ones later.")]
        [SerializeField] private List<OrderMenuEntry> _menu = new();
        [Tooltip("Orders that come in at once when the shift starts (picked at difficulty 0).")]
        [SerializeField, Min(0)] private int _ordersAtStart = 2;
        [Tooltip("How the orders get faster and harder during the shift.")]
        [SerializeField] private OrderRamp _ramp = new();

        [Header("Stars")]
        [Tooltip("Coins needed for 1, 2 and 3 stars (growing). Placeholder values until the recipes are balanced " +
                 "(CR-15 / CR-16).")]
        [SerializeField] private int[] _starCoins = { 60, 120, 180 };

        [Header("Music")]
        [Tooltip("Looping track of this level (FLOW-12). Empty: the default level music of the MusicDirector.")]
        [SerializeField] private AudioClip _music;
        [Tooltip("Looping background sound of this level (river, wind, lava...), at the effects volume (FLOW-11). " +
                 "Empty: none.")]
        [SerializeField] private AudioClip _ambience;

        public int Number => _number;
        public string DisplayName => _displayName;

        /// <summary>The name in the menu language of this machine.</summary>
        public string LocalizedName => MenuLanguage.Text(_nameKey, _displayName);
        public string SceneName => _sceneName;
        public bool IsBuilt => !string.IsNullOrEmpty(_sceneName);
        public Sprite Preview => _preview;

        /// <summary>Music of this level; null: the default level music.</summary>
        public AudioClip Music => _music;

        /// <summary>Ambience loop of this level; null: none.</summary>
        public AudioClip Ambience => _ambience;

        /// <summary>Seconds of play of this level's shift.</summary>
        public float ShiftDuration => _shiftDuration;

        /// <summary>The items customers can order here, with their start / end weights.</summary>
        public IReadOnlyList<OrderMenuEntry> Menu => _menu;

        public int OrdersAtStart => _ordersAtStart;

        /// <summary>How the orders get faster and harder during the shift.</summary>
        public OrderRamp Ramp => _ramp;

        /// <summary>Number of stars a level can give (3).</summary>
        public const int MaxStars = 3;

        /// <summary>Coins needed for <paramref name="stars"/> stars (1 to 3); 0 if not set.</summary>
        public int CoinsForStars(int stars)
        {
            var index = stars - 1;
            return _starCoins != null && index >= 0 && index < _starCoins.Length ? _starCoins[index] : 0;
        }

        /// <summary>Stars earned with <paramref name="coins"/> coins (0 to 3). For CR-17.</summary>
        public int StarsFor(int coins)
        {
            var stars = 0;
            for (var i = 1; i <= MaxStars; i++)
            {
                var needed = CoinsForStars(i);
                if (needed <= 0 || coins < needed)
                {
                    break;
                }
                stars = i;
            }
            return stars;
        }

#if UNITY_EDITOR
        /// <summary>Editor only (preview photo tool).</summary>
        public void EditorSetPreview(Sprite preview)
        {
            _preview = preview;
            UnityEditor.EditorUtility.SetDirty(this);
        }

        private void OnValidate()
        {
            if (_starCoins == null || _starCoins.Length != MaxStars)
            {
                Debug.LogWarning($"[LevelDefinition] '{name}': give exactly {MaxStars} star limits.", this);
            }
            else if (_starCoins[0] <= 0 || _starCoins[1] <= _starCoins[0] || _starCoins[2] <= _starCoins[1])
            {
                Debug.LogWarning($"[LevelDefinition] '{name}': star limits must be above 0 and growing.", this);
            }
            if (string.IsNullOrEmpty(_sceneName))
            {
                return;
            }
            ValidateMenu();
            foreach (var scene in UnityEditor.EditorBuildSettings.scenes)
            {
                if (scene.enabled && System.IO.Path.GetFileNameWithoutExtension(scene.path) == _sceneName)
                {
                    return;
                }
            }
            Debug.LogWarning($"[LevelDefinition] '{name}': scene '{_sceneName}' is not in the build list.", this);
        }

        // Only for built levels: a level not made yet may have no menu.
        private void ValidateMenu()
        {
            if (_menu.Count == 0)
            {
                Debug.LogWarning($"[LevelDefinition] '{name}': the order menu is empty, no order will come.", this);
                return;
            }
            var startWeight = 0f;
            foreach (var entry in _menu)
            {
                if (entry == null || entry.Item == null)
                {
                    Debug.LogWarning($"[LevelDefinition] '{name}': empty entry in the order menu.", this);
                }
                else
                {
                    startWeight += entry.WeightStart;
                }
            }
            if (startWeight <= 0f)
            {
                Debug.LogWarning($"[LevelDefinition] '{name}': every start weight is 0, the first orders are picked at random.", this);
            }
        }
#endif
    }
}
