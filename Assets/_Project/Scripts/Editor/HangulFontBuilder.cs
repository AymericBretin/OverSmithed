using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

namespace OverSmithed.Editor
{
    /// <summary>
    /// Menu OverSmithed/Rebuild Hangul Font: builds the STATIC font asset <c>UI/Fonts/OverSmithedHangul SDF</c> with
    /// every character of the locale files (<c>UI/Resources/MenuLocales/*.json</c>) that our two fonts (Lilita One,
    /// Fredoka) do not have, and makes it their fallback. Static like our other fonts: nothing changes in the asset
    /// while playing (no git noise). Run it again after changing a translation; it warns about a character no font has.
    /// </summary>
    internal static class HangulFontBuilder
    {
        private const string FontFolder = "Assets/_Project/UI/Fonts/";
        private const string SourcePath = FontFolder + "OverSmithedHangul.ttf";
        private const string AssetPath = FontFolder + "OverSmithedHangul SDF.asset";
        private const string LocaleFolder = "Assets/_Project/UI/Resources/MenuLocales";
        private static readonly string[] MainFonts =
        {
            FontFolder + "LilitaOne SDF.asset",
            FontFolder + "Fredoka-SemiBold SDF.asset",
        };

        // Same padding / size ratio as our fonts (12 / 90), so outlines and shadows look the same on Hangul.
        private const int PointSize = 48;
        private const int Padding = 6;
        private const int AtlasSize = 1024;

        [MenuItem("OverSmithed/Rebuild Hangul Font")]
        private static void Rebuild()
        {
            var source = AssetDatabase.LoadAssetAtPath<Font>(SourcePath);
            var mainFonts = MainFonts.Select(AssetDatabase.LoadAssetAtPath<TMP_FontAsset>).ToArray();
            if (source == null || mainFonts.Any(font => font == null))
            {
                Debug.LogError("[Hangul font] The source font or one of our TMP fonts is missing.");
                return;
            }

            var characters = CharactersMissingFrom(mainFonts);
            var built = TMP_FontAsset.CreateFontAsset(source, PointSize, Padding, GlyphRenderMode.SDFAA, AtlasSize,
                AtlasSize, AtlasPopulationMode.Dynamic, enableMultiAtlasSupport: true);
            built.TryAddCharacters(characters, out var missing);
            built.atlasPopulationMode = AtlasPopulationMode.Static;

            var asset = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(AssetPath);
            if (asset == null)
            {
                built.name = Path.GetFileNameWithoutExtension(AssetPath);
                AssetDatabase.CreateAsset(built, AssetPath);
                asset = built;
            }
            else
            {
                // Keep the asset (and the fallback links to it): replace its data and its atlas / material sub-assets.
                foreach (var old in AssetDatabase.LoadAllAssetRepresentationsAtPath(AssetPath))
                {
                    AssetDatabase.RemoveObjectFromAsset(old);
                    Object.DestroyImmediate(old, true);
                }
                var name = asset.name;
                EditorUtility.CopySerialized(built, asset);
                asset.name = name;
            }

            var textures = asset.atlasTextures;
            for (var i = 0; i < textures.Length; i++)
            {
                textures[i].name = $"{asset.name} Atlas{(i == 0 ? "" : " " + i)}";
                AssetDatabase.AddObjectToAsset(textures[i], asset);
            }
            asset.material.name = asset.name + " Material";
            AssetDatabase.AddObjectToAsset(asset.material, asset);
            if (asset != built)
            {
                // The atlas and material now belong to the asset: the temporary copy must not destroy them with it.
                built.atlasTextures = new Texture2D[0];
                built.material = null;
                Object.DestroyImmediate(built);
            }
            EditorUtility.SetDirty(asset);

            foreach (var font in mainFonts)
            {
                font.fallbackFontAssetTable ??= new List<TMP_FontAsset>();
                if (!font.fallbackFontAssetTable.Contains(asset))
                {
                    font.fallbackFontAssetTable.Add(asset);
                    EditorUtility.SetDirty(font);
                }
            }
            AssetDatabase.SaveAssets();
            AssetDatabase.ImportAsset(AssetPath);

            Debug.Log($"[Hangul font] {characters.Length} characters, {textures.Length} atlas texture(s).");
            if (!string.IsNullOrEmpty(missing))
            {
                Debug.LogWarning($"[Hangul font] No font has these characters (they will show as squares): {missing}");
            }
        }

        // Every non-ASCII character of the translations that one of our fonts cannot show.
        private static string CharactersMissingFrom(TMP_FontAsset[] fonts)
        {
            var result = new StringBuilder();
            var seen = new HashSet<char>();
            foreach (var file in Directory.GetFiles(LocaleFolder, "*.json"))
            {
                foreach (var c in File.ReadAllText(file))
                {
                    if (c > 0x7F && !char.IsSurrogate(c) && seen.Add(c)
                        && fonts.Any(font => !font.characterLookupTable.ContainsKey(c)))
                    {
                        result.Append(c);
                    }
                }
            }
            return result.ToString();
        }
    }
}
