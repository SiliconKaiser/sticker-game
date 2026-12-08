using UnityEngine;

namespace StickerGame.Game
{
    /// <summary>
    /// The game's text font, Noto Serif (Resources/Fonts, SIL Open Font License alongside), for every in-game text
    /// except the title screen's (Italianno) and the build label.
    /// </summary>
    public static class Fonts
    {
        static Font _regular, _bold;

        public static Font Regular => _regular != null ? _regular : _regular = Load("NotoSerif-Regular");
        public static Font Bold => _bold != null ? _bold : _bold = Load("NotoSerif-Bold");

        /// <summary>Gives a style the game's font: its bold cut where the style is bold (not a faked bold).</summary>
        public static GUIStyle Use(GUIStyle style)
        {
            style.font = style.fontStyle == FontStyle.Bold ? Bold : Regular;
            style.fontStyle = FontStyle.Normal;
            return style;
        }

        static Font Load(string name) =>
            Resources.Load<Font>("Fonts/" + name) ?? throw new MissingReferenceException($"No font Resources/Fonts/{name}.");
    }
}
