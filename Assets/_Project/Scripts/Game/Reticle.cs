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
        /// <summary>Click sticks the held sticker where the ghost is: a ring with four ticks, like a stamp.</summary>
        Place,
        /// <summary>Click snaps it into place (its spot, or onto pieces it belongs with): a green ring that pops.</summary>
        Snap,
        /// <summary>It can't go here (or its spot is taken): a red ring with a slash.</summary>
        Blocked,
        /// <summary>Too far away: a dashed ring with arrows drawing in (step closer).</summary>
        Far,
        /// <summary>Click sets the held sticker down here: a dot with a bobbing arrow pointing down at it.</summary>
        SetDown,
        /// <summary>Could take this, but the hand is full: an amber ring with a slash.</summary>
        HandFull
    }

    /// <summary>Draws the crosshair with IMGUI from a few textures made at start-up (anti-aliased discs and rings).</summary>
    public static class Reticle
    {
        const int Size = 128;
        static Texture2D _disc, _ring, _ringShadow, _thickRing, _thickRingShadow, _dashed;
        static readonly Color Shadow = new Color(0f, 0f, 0f, 0.55f);
        public static readonly Color SnapColor = new Color(0.4f, 1f, 0.5f);
        public static readonly Color BlockedColor = new Color(1f, 0.32f, 0.28f);
        static readonly Color FullColor = new Color(1f, 0.75f, 0.25f);

        static void Ensure()
        {
            if (_disc != null)
                return;
            _disc = Make(0f, 1f, 0);
            _ring = Make(0.86f, 1f, 0);
            _ringShadow = Make(0.78f, 1f, 0);
            _thickRing = Make(0.78f, 1f, 0);
            _thickRingShadow = Make(0.7f, 1f, 0);
            _dashed = Make(0.86f, 1f, 12);
        }

        /// <summary>A white annulus between inner and outer (shares of the radius), optionally cut into dashes.</summary>
        static Texture2D Make(float inner, float outer, int dashes)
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
                if (dashes > 0)
                {
                    float phase = Mathf.Repeat(Mathf.Atan2(dy, dx) / (2f * Mathf.PI) * dashes, 1f);
                    a *= phase < 0.55f ? 1f : 0f;
                }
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
                case ReticleKind.Far:
                {
                    var dim = new Color(1f, 1f, 1f, 0.75f);
                    Dot(center, 2f * scale, dim);
                    Draw(_dashed, center, 13f * scale, dim, null);
                    float t = Mathf.Repeat(time * 1.4f, 1f);
                    var arrow = new Color(1f, 1f, 1f, 0.9f * Mathf.Sin(t * Mathf.PI));
                    for (int i = 0; i < 4; i++)
                        Chevron(center, 90f * i + 45f, (25f - 8f * t) * scale, 6f * scale, arrow);
                    break;
                }
                case ReticleKind.SetDown:
                    Dot(center, 2.4f * scale, Color.white);
                    // Above the dot, pointing down at it: "put it down here".
                    Chevron(center, 270f, (9f + 2.5f * Mathf.Sin(time * 5f)) * scale, 5f * scale, Color.white);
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

        /// <summary>A chevron pointing back toward the centre, its tip at a distance along a direction.</summary>
        static void Chevron(Vector2 center, float degrees, float distance, float arm, Color color)
        {
            float radians = degrees * Mathf.Deg2Rad;
            Vector2 tip = center + new Vector2(Mathf.Cos(radians), Mathf.Sin(radians)) * distance;
            float width = Mathf.Max(2f, arm * 0.4f);
            // Both arms run from the tip away from the centre, 45° either side; shadows first, so they don't cross the arms.
            var shadow = new Color(Shadow.r, Shadow.g, Shadow.b, Shadow.a * color.a);
            foreach (float side in new[] { -45f, 45f })
                Segment(tip, degrees + side, arm * 1.4f, width + 2f, shadow);
            foreach (float side in new[] { -45f, 45f })
                Segment(tip, degrees + side, arm * 1.4f, width, color);
        }

        /// <summary>A bar from a screen point along an angle (degrees, clockwise from the right).</summary>
        static void Segment(Vector2 start, float degrees, float length, float width, Color color)
        {
            Matrix4x4 matrix = GUI.matrix;
            GUIUtility.RotateAroundPivot(degrees, start);
            GUI.color = color;
            GUI.DrawTexture(new Rect(start.x - width / 2f, start.y - width / 2f, length + width / 2f, width), Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUI.matrix = matrix;
        }
    }
}
