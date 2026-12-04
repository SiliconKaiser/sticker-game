using System;
using System.Collections.Generic;

namespace StickerGame.Core
{
    /// <summary>
    /// An integer point or vector: in mural cells (cell (x, y) covers [x, x+1) × [y, y+1)) or in wall millimetres,
    /// depending on use. x grows to the right and y upward as seen from inside the room.
    /// </summary>
    public readonly struct Int2 : IEquatable<Int2>
    {
        public readonly int X;
        public readonly int Y;

        public Int2(int x, int y)
        {
            X = x;
            Y = y;
        }

        public static readonly Int2 Zero = new Int2(0, 0);

        public static Int2 operator +(Int2 a, Int2 b) => new Int2(a.X + b.X, a.Y + b.Y);
        public static Int2 operator -(Int2 a, Int2 b) => new Int2(a.X - b.X, a.Y - b.Y);
        public static bool operator ==(Int2 a, Int2 b) => a.X == b.X && a.Y == b.Y;
        public static bool operator !=(Int2 a, Int2 b) => !(a == b);

        /// <summary>Rotates by <paramref name="quarterTurns"/> × 90° counter-clockwise about the origin.</summary>
        public static Int2 Rotate(Int2 p, int quarterTurns)
        {
            switch (quarterTurns & 3)
            {
                case 0: return p;
                case 1: return new Int2(-p.Y, p.X);
                case 2: return new Int2(-p.X, -p.Y);
                default: return new Int2(p.Y, -p.X);
            }
        }

        public long DistanceSquared(Int2 other)
        {
            long dx = X - other.X;
            long dy = Y - other.Y;
            return dx * dx + dy * dy;
        }

        public static IEnumerable<Int2> Neighbors4(Int2 c)
        {
            yield return new Int2(c.X + 1, c.Y);
            yield return new Int2(c.X - 1, c.Y);
            yield return new Int2(c.X, c.Y + 1);
            yield return new Int2(c.X, c.Y - 1);
        }

        /// <summary>Mean point, rounded to the nearest whole point.</summary>
        public static Int2 Centroid(IReadOnlyCollection<Int2> points)
        {
            long sx = 0, sy = 0;
            foreach (Int2 c in points)
            {
                sx += c.X;
                sy += c.Y;
            }
            return new Int2(RoundedDivide(sx, points.Count), RoundedDivide(sy, points.Count));
        }

        /// <summary>Rounds half away from zero.</summary>
        public static int RoundedDivide(long value, long divisor)
        {
            if (divisor <= 0)
                throw new ArgumentException("Divisor must be positive.");
            return value >= 0
                ? (int)((2 * value + divisor) / (2 * divisor))
                : -(int)((-2 * value + divisor) / (2 * divisor));
        }

        public bool Equals(Int2 other) => this == other;
        public override bool Equals(object obj) => obj is Int2 other && this == other;
        public override int GetHashCode() => unchecked(X * 73856093 ^ Y * 19349663);
        public override string ToString() => $"({X}, {Y})";
    }
}
