using System.Collections.Generic;
using UnityEngine;

namespace StickerGame.Game
{
    /// <summary>
    /// Input icons (Kenney's Input Prompts, CC0, in Resources/Prompts: keyboard and mouse, Xbox controller) and lines
    /// that mix them with text, for the hints and the menu's list of controls. A line is a list of parts: an icon is
    /// written "[name]" (the file's name, e.g. "[keyboard_q]"), anything else is text.
    /// </summary>
    public static class Prompts
    {
        static readonly Dictionary<string, Texture2D> Icons = new Dictionary<string, Texture2D>();

        /// <summary>The icon a part names, or null for a text part. A name with no icon throws.</summary>
        static Texture2D Icon(string part)
        {
            if (part.Length < 3 || part[0] != '[' || part[part.Length - 1] != ']')
                return null;
            string name = part.Substring(1, part.Length - 2);
            if (!Icons.TryGetValue(name, out Texture2D icon))
                Icons[name] = icon = Resources.Load<Texture2D>("Prompts/" + name)
                                     ?? throw new MissingReferenceException($"No input icon Resources/Prompts/{name}.");
            return icon;
        }

        /// <summary>
        /// Alternative bindings as one line, "[q] or [e]" (<paramref name="between"/> " or "), or in the menu's list
        /// "[keyboard_w][keyboard_a] / [keyboard_arrows]": the parts of each, with the separator text between them.
        /// </summary>
        public static List<string> Join(IEnumerable<string[]> alternatives, string between)
        {
            var parts = new List<string>();
            foreach (string[] alternative in alternatives)
            {
                if (parts.Count > 0)
                    parts.Add(between);
                parts.AddRange(alternative);
            }
            return parts;
        }

        /// <summary>The line's width: text in <paramref name="style"/>, icons <paramref name="icon"/> square.</summary>
        public static float Width(IReadOnlyList<string> parts, GUIStyle style, float icon)
        {
            float width = 0f;
            foreach (string part in parts)
                width += Icon(part) != null ? icon : style.CalcSize(new GUIContent(part)).x;
            return width;
        }

        /// <summary>
        /// Draws a line in <paramref name="rect"/>, centred vertically, starting at its left or centred across it.
        /// GUI.color tints it all (fades); <paramref name="shadow"/> puts a soft drop shadow under text and icons,
        /// for lines over the room.
        /// </summary>
        public static void Draw(Rect rect, IReadOnlyList<string> parts, GUIStyle style, float icon, bool centred, bool shadow)
        {
            float x = centred ? rect.center.x - Width(parts, style, icon) / 2f : rect.x;
            Color tint = GUI.color;
            foreach (string part in parts)
            {
                Texture2D texture = Icon(part);
                float width = texture != null ? icon : style.CalcSize(new GUIContent(part)).x;
                var at = texture != null ? new Rect(x, rect.center.y - icon / 2f, icon, icon) : new Rect(x, rect.y, width, rect.height);
                if (shadow)
                {
                    GUI.color = new Color(0f, 0f, 0f, 0.7f * tint.a);
                    Part(new Rect(at.x + 1f, at.y + 1f, at.width, at.height), part, texture, style);
                    GUI.color = tint;
                }
                Part(at, part, texture, style);
                x += width;
            }
        }

        static void Part(Rect rect, string part, Texture2D texture, GUIStyle style)
        {
            if (texture != null)
                GUI.DrawTexture(rect, texture, ScaleMode.ScaleToFit, true);
            else
                GUI.Label(rect, part, style);
        }
    }
}
