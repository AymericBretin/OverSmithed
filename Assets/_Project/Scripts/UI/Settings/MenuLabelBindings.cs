using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace OverSmithed.UI
{
    /// <summary>Binds only whitelisted prefab labels, preserving their authored English for fallback.</summary>
    internal sealed class MenuLabelBindings
    {
        private readonly List<(TMP_Text label, string key, string english)> _entries = new();

        // Capture once before translating. Include closed panels and placeholders but never editable text.
        public void Capture(GameObject root, IReadOnlyDictionary<string, string> keys, TMP_Text editable = null)
        {
            foreach (var label in root.GetComponentsInChildren<TMP_Text>(true))
            {
                if (label != editable && !string.IsNullOrEmpty(label.text) && keys.TryGetValue(label.text, out var key))
                {
                    _entries.Add((label, key, label.text));
                }
            }
        }

        public void Refresh()
        {
            foreach (var (label, key, english) in _entries)
            {
                label.text = MenuLanguage.Text(key, english);
            }
        }
    }
}
