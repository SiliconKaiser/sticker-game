using UnityEngine;

namespace StickerGame.Game
{
    /// <summary>What the crosshair tells the player a click would do.</summary>
    public enum ReticleKind
    {
        /// <summary>Not drawn (inspecting).</summary>
        Hidden,
        /// <summary>Nothing to do here: a small dot.</summary>
        Idle,
        /// <summary>Click picks up or peels off what's aimed at: a ring that breathes.</summary>
        Grab,
        /// <summary>
        /// Click puts the held sticker here: on the wall where the ghost is, or down on a floor or table. A ring with
        /// four ticks, like a stamp.
        /// </summary>
        Place,
        /// <summary>Click snaps it into place (its spot, or onto pieces it belongs with): a green ring that pops.</summary>
        Snap,
        /// <summary>It can't go here (or its spot is taken): a red ring with a slash.</summary>
        Blocked,
        /// <summary>Could take this, but the hand is full: an amber ring with a slash.</summary>
        HandFull
    }

    /// <summary>Draws the crosshair with IMGUI from a few textures made at start-up (anti-aliased discs and rings).</summary>
    public static class Reticle
    {
        const int Size = 128;
        static Texture2D _disc, _ring, _ringShadow, _thickRing, _thickRingShadow;
        static readonly Color Shadow = new Color(0f, 0f, 0f, 0.55f);
        public static readonly Color SnapColor = new Color(0.4f, 1f, 0.5f);
        public static readonly Color BlockedColor = new Color(1f, 0.32f, 0.28f);
        static readonly Color FullColor = new Color(1f, 0.75f, 0.25f);

        static void Ensure()
        {
            if (_disc != null)
                return;
            _disc = Make(0f, 1f);
            _ring = Make(0.86f, 1f);
            _ringShadow = Make(0.78f, 1f);
            _thickRing = Make(0.78f, 1f);
            _thickRingShadow = Make(0.7f, 1f);
        }

        /// <summary>A white annulus between inner and outer (shares of the radius).</summary>
        static Texture2D Make(float inner, float outer)
        {
            var texture = new Texture2D(Size, Size, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[Size * Size];
            float radius = Size / 2f - 1f, pixel = 1f / radius;
            for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                float dx = (x + 0.5f - Size / 2f) / radius, dy = (y + 0.5f - Size / 2f) / radius;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01((outer - r) / pixel) * (inner <= 0f ? 1f : Mathf.Clamp01((r - inner) / pixel));
                pixels[y * Size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
            texture.SetPixels32(pixels);
            texture.Apply(true, true);
            return texture;
        }

        /// <param name="age">Seconds since the kind last changed (for the snap pop).</param>
        public static void Draw(ReticleKind kind, Vector2 center, float scale, float time, float age)
        {
            Ensure();
            float pop = 1f + 0.35f * Mathf.Exp(-age * 9f) * Mathf.Cos(age * 22f);
            switch (kind)
            {
                case ReticleKind.Hidden:
                    return;
                case ReticleKind.Idle:
                    Dot(center, 2.6f * scale, Color.white);
                    break;
                case ReticleKind.Grab:
                    Dot(center, 2.2f * scale, Color.white);
                    Ring(center, (9f + 1.2f * Mathf.Sin(time * 5f)) * scale, Color.white, thick: false);
                    break;
                case ReticleKind.Place:
                    Dot(center, 2.2f * scale, Color.white);
                    Ring(center, 9f * scale, Color.white, thick: false);
                    for (int i = 0; i < 4; i++)
                        Bar(center, 90f * i, 11f * scale, 15f * scale, 2f * scale, Color.white);
                    break;
                case ReticleKind.Snap:
                    Dot(center, 2.6f * scale, SnapColor);
                    Ring(center, 11f * scale * pop, SnapColor, thick: true);
                    break;
                case ReticleKind.Blocked:
                    Ring(center, 10f * scale, BlockedColor, thick: true);
                    Bar(center, 135f, -9f * scale, 9f * scale, 2.4f * scale, BlockedColor);
                    break;
                case ReticleKind.HandFull:
                    Ring(center, 10f * scale, FullColor, thick: false);
                    Bar(center, 135f, -9f * scale, 9f * scale, 2f * scale, FullColor);
                    break;
            }
        }

        static void Dot(Vector2 center, float radius, Color color) => Draw(_disc, center, radius, color, radius + 1.2f);

        static void Ring(Vector2 center, float radius, Color color, bool thick)
        {
            Draw(thick ? _thickRingShadow : _ringShadow, center, radius + 0.8f, Shadow, null);
            Draw(thick ? _thickRing : _ring, center, radius, color, null);
        }

        static void Draw(Texture2D texture, Vector2 center, float radius, Color color, float? shadowRadius)
        {
            if (shadowRadius.HasValue)
            {
                GUI.color = Shadow;
                GUI.DrawTexture(new Rect(center.x - shadowRadius.Value, center.y - shadowRadius.Value,
                    2f * shadowRadius.Value, 2f * shadowRadius.Value), _disc);
            }
            GUI.color = color;
            GUI.DrawTexture(new Rect(center.x - radius, center.y - radius, 2f * radius, 2f * radius), texture);
            GUI.color = Color.white;
        }

        /// <summary>A bar along a direction (degrees, 0 = right, clockwise on screen) from one distance to another.</summary>
        static void Bar(Vector2 center, float degrees, float from, float to, float width, Color color)
        {
            Matrix4x4 matrix = GUI.matrix;
            GUIUtility.RotateAroundPivot(degrees, center);
            GUI.color = Shadow;
            GUI.DrawTexture(new Rect(center.x + from - 1f, center.y - width / 2f - 1f, to - from + 2f, width + 2f), Texture2D.whiteTexture);
            GUI.color = color;
            GUI.DrawTexture(new Rect(center.x + from, center.y - width / 2f, to - from, width), Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUI.matrix = matrix;
        }
    }
}
