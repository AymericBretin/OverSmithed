using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

namespace OverSmithed.UI
{
    /// <summary>Supplies Hangul without replacing the original Latin menu fonts.</summary>
    internal static class MenuHangulFallback
    {
        private const string AssetName = "OverSmithed Hangul (Menu Fallback)";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Register()
        {
            var fallbacks = TMP_Settings.fallbackFontAssets;
            if (fallbacks != null && fallbacks.Exists(font => font != null && font.name == AssetName))
            {
                return;
            }

            var source = Resources.Load<Font>("MenuFonts/OverSmithedHangul");
            if (source == null)
            {
                Debug.LogWarning("The Hangul menu font is missing.");
                return;
            }

            var font = TMP_FontAsset.CreateFontAsset(source, 72, 8, GlyphRenderMode.SDFAA,
                1024, 1024, AtlasPopulationMode.Dynamic, enableMultiAtlasSupport: true);
            if (font == null)
            {
                Debug.LogWarning("Could not initialize the Hangul menu font.");
                return;
            }

            font.name = AssetName;
            if (fallbacks == null)
            {
                fallbacks = new List<TMP_FontAsset>();
                TMP_Settings.fallbackFontAssets = fallbacks;
            }
            fallbacks.Add(font);
        }
    }
}
