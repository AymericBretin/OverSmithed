using System;
using System.Collections.Generic;
using UnityEngine;

namespace OverSmithed.UI
{
    /// <summary>Current device's menu language. Locale codes are saved locally and never sent over the network.</summary>
    public static class MenuLanguage
    {
        private const string PreferenceKey = "settings.menuLanguage";
        private const string DefaultCode = "en";
        private const string ResourcePath = "MenuLocales";

        private static List<Locale> _locales;
        private static int _selectedIndex;

        public static event Action Changed;

        public static int SelectedIndex
        {
            get { EnsureLoaded(); return _selectedIndex; }
        }

        public static List<string> GetDisplayNames()
        {
            EnsureLoaded();
            var names = new List<string>(_locales.Count);
            foreach (var locale in _locales)
            {
                names.Add(locale.DisplayName);
            }
            return names;
        }

        public static void Select(int index)
        {
            EnsureLoaded();
            if (index < 0 || index >= _locales.Count || index == _selectedIndex)
            {
                return;
            }
            _selectedIndex = index;
            PlayerPrefs.SetString(PreferenceKey, _locales[index].Code);
            PlayerPrefs.Save();
            Changed?.Invoke();
        }

        /// <summary>Looks up a UI key, preserving its authored English text if a translation is missing.</summary>
        public static string Text(string key, string english)
        {
            EnsureLoaded();
            return _locales[_selectedIndex].Strings.TryGetValue(key, out var value) ? value : english;
        }

        internal static string LevelName(string english) => english switch
        {
            "Village" => Text("map.level.village", english),
            "Forest" => Text("map.level.forest", english),
            "Floating Islands" => Text("map.level.islands", english),
            "Castle Forge" => Text("map.level.castle", english),
            _ => english,
        };

        internal static string SkinName(string english) => english switch
        {
            "Barbarian" => Text("lobby.skin.barbarian", english),
            "Knight" => Text("lobby.skin.knight", english),
            "Mage" => Text("lobby.skin.mage", english),
            "Ranger" => Text("lobby.skin.ranger", english),
            "Rogue" => Text("lobby.skin.rogue", english),
            _ => english,
        };

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _locales = null;
            _selectedIndex = 0;
            Changed = null;
        }

        private static void EnsureLoaded()
        {
            if (_locales != null)
            {
                return;
            }

            _locales = new List<Locale> { new Locale(DefaultCode, "English") };
            var codes = new HashSet<string>(StringComparer.Ordinal) { DefaultCode };
            var assets = Resources.LoadAll<TextAsset>(ResourcePath);
            Array.Sort(assets, (left, right) => string.CompareOrdinal(left.name, right.name));

            foreach (var asset in assets)
            {
                LocaleFile file;
                try
                {
                    file = JsonUtility.FromJson<LocaleFile>(asset.text);
                }
                catch (ArgumentException)
                {
                    Debug.LogWarning($"Ignoring invalid menu locale: {asset.name}", asset);
                    continue;
                }

                var code = file?.code?.Trim();
                var name = file?.displayName?.Trim();
                if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(name) || !codes.Add(code))
                {
                    Debug.LogWarning($"Ignoring menu locale with a missing or duplicate code/name: {asset.name}", asset);
                    continue;
                }

                var locale = new Locale(code, name);
                foreach (var entry in file.strings ?? Array.Empty<Translation>())
                {
                    if (!string.IsNullOrEmpty(entry?.key) && !string.IsNullOrEmpty(entry.text))
                    {
                        locale.Strings[entry.key] = entry.text;
                    }
                }
                _locales.Add(locale);
            }

            var saved = PlayerPrefs.GetString(PreferenceKey, DefaultCode);
            _selectedIndex = Math.Max(0, _locales.FindIndex(locale => locale.Code == saved));
        }

        private sealed class Locale
        {
            public readonly string Code;
            public readonly string DisplayName;
            public readonly Dictionary<string, string> Strings = new(StringComparer.Ordinal);

            public Locale(string code, string displayName)
            {
                Code = code;
                DisplayName = displayName;
            }
        }

        [Serializable]
        private sealed class LocaleFile
        {
            public string code = string.Empty;
            public string displayName = string.Empty;
            public Translation[] strings = Array.Empty<Translation>();
        }

        [Serializable]
        private sealed class Translation
        {
            public string key = string.Empty;
            public string text = string.Empty;
        }
    }
}
