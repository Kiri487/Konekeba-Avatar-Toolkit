using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace Studio.Validation
{
    // The font of the Editor has no Chinese. Unity then borrows characters from other fonts and remembers them
    // whether bold or not, so a character that a heading used first is bold everywhere.
    public sealed partial class StudioWindow
    {
        // Japanese writes some of the same characters differently.
        static string Family => Words.Language == Language.Japanese ? "Yu Gothic UI" : "Microsoft JhengHei";
        const int Bold = 7;
        // Shared by all windows and kept until scripts load again. Unity lists fonts with characters still to be drawn,
        // for the whole Editor. If a font in that list is destroyed, no text is drawn any more.
        static readonly Dictionary<string, FontAsset> fonts = new Dictionary<string, FontAsset>();

        // Without this font of Windows, the one of the Editor stays.
        void UseFont(VisualElement root)
        {
            var regular = Font("Regular");
            if (!regular) return;
            var bold = Font("Bold");
            if (bold) regular.fontWeightTable[Bold].regularTypeface = bold;
            root.style.unityFontDefinition = FontDefinition.FromSDFFont(regular);
        }

        static FontAsset Font(string style)
        {
            string name = Family + " " + style;
            if (!fonts.TryGetValue(name, out var font) || !font) fonts[name] = font = Load(style);
            return font;
        }

        [InitializeOnLoadMethod]
        static void WatchFonts()
        {
            // Also without an open window.
            EditorApplication.playModeStateChanged += _ => KeepFonts();
            AssemblyReloadEvents.beforeAssemblyReload += ReleaseFonts;
        }

        static FontAsset Load(string style)
        {
            var font = FontAsset.CreateFontAsset(Family, style, 48);
            if (!font) return null;
            font.name = Family + " " + style;
            // Lines stay as high as with the font of the Editor, so everything keeps its place.
            var face = font.faceInfo;
            face.ascentLine = .969f * face.pointSize;
            face.descentLine = -.241f * face.pointSize;
            face.lineHeight = 1.21f * face.pointSize;
            font.faceInfo = face;
            // One texture does not hold all characters of the window.
            font.isMultiAtlasTexturesEnabled = true;
            font.hideFlags = HideFlags.HideAndDontSave;
            font.material.hideFlags = HideFlags.HideAndDontSave;
            Keep(font);
            return font;
        }

        static void Keep(FontAsset font)
        {
            if (!font) return;
            foreach (var texture in font.atlasTextures)
                if (texture) texture.hideFlags = HideFlags.HideAndDontSave;
        }

        // A texture added later for more characters would otherwise be removed with the scene on leaving Play.
        static void KeepFonts()
        {
            foreach (var font in fonts.Values) Keep(font);
        }

        static void ReleaseFonts()
        {
            foreach (var font in fonts.Values)
            {
                if (!font) continue;
                foreach (var texture in font.atlasTextures) DestroyImmediate(texture);
                DestroyImmediate(font.material);
                DestroyImmediate(font);
            }
            fonts.Clear();
        }
    }
}
