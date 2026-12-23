using TMPro;
using UnityEngine;

namespace Orbital.UI
{
    /// <summary>
    /// The interface's two typefaces, turned into TextMeshPro fonts at runtime from Resources/Orbital/Fonts:
    /// Chakra Petch for titles and figures, Saira Semi Condensed for everything else. Bold text uses their real bold
    /// cuts. If a file is missing, TextMeshPro's default font is used instead.
    /// </summary>
    public static class UIFonts
    {
        private static TMP_FontAsset _display, _body;

        public static TMP_FontAsset Display => _display != null ? _display : _display = Load("ChakraPetch-SemiBold", "ChakraPetch-Bold");
        public static TMP_FontAsset Body => _body != null ? _body : _body = Load("SairaSemiCondensed-Regular", "SairaSemiCondensed-SemiBold");

        private static TMP_FontAsset Load(string regular, string bold)
        {
            var font = Create(regular);
            if (font == null) return TMP_Settings.defaultFontAsset;
            var heavy = Create(bold);
            if (heavy != null)
            {
                heavy.fallbackFontAssetTable = Fallbacks(regular);
                font.fontWeightTable[7].regularTypeface = heavy; // 7 = 700, what <b> asks for
            }
            font.fallbackFontAssetTable = Fallbacks(regular);
            return font;
        }

        private static System.Collections.Generic.List<TMP_FontAsset> Fallbacks(string name)
        {
            var list = new System.Collections.Generic.List<TMP_FontAsset>();
            if (name.StartsWith("Chakra")) list.Add(Body); // it has no arrows
            if (TMP_Settings.defaultFontAsset != null) list.Add(TMP_Settings.defaultFontAsset);
            return list;
        }

        private static TMP_FontAsset Create(string name)
        {
            var source = Resources.Load<Font>("Orbital/Fonts/" + name);
            var asset = source != null ? TMP_FontAsset.CreateFontAsset(source) : null;
            if (asset == null)
            {
                Debug.LogWarning("[Orbital] Font missing or unreadable: Resources/Orbital/Fonts/" + name);
                return null;
            }
            asset.name = name;
            // Same tight line box for both faces, centred on the capitals, so rows line up whatever font they use.
            var face = asset.faceInfo;
            face.lineHeight = face.pointSize * 1.2f;
            face.ascentLine = face.pointSize * 0.95f;
            face.descentLine = face.pointSize * -0.25f;
            asset.faceInfo = face;
            return asset;
        }
    }
}
