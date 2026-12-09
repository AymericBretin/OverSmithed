using TMPro;
using UnityEngine;

namespace OverSmithed.UI
{
    /// <summary>
    /// Shows a fixed UI text in the menu language of this machine. The text written in the editor is the English
    /// text (used when the language has no translation for the key); the translations are in
    /// <c>UI/Resources/MenuLocales/*.json</c>. For texts set by code, call <see cref="MenuLanguage.Text"/> instead.
    /// </summary>
    [RequireComponent(typeof(TMP_Text))]
    public sealed class LocalizedLabel : MonoBehaviour
    {
        [Tooltip("Key in the locale files, for example \"menu.playLocal\".")]
        [SerializeField] private string _key;

        private TMP_Text _text;
        private string _english;

        public string Key => _key;

        private void Awake()
        {
            _text = GetComponent<TMP_Text>();
            _english = _text.text;
        }

        private void OnEnable()
        {
            MenuLanguage.Changed += Refresh;
            Refresh();
        }

        private void OnDisable()
        {
            MenuLanguage.Changed -= Refresh;
        }

        private void Refresh()
        {
            _text.text = MenuLanguage.Text(_key, _english);
        }
    }
}
