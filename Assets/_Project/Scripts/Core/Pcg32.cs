using System;

namespace StickerGame.Core
{
    /// <summary>PCG32 (XSH RR): the core's only source of randomness, so a seed always replays the same game.</summary>
    public sealed class Pcg32
    {
        const ulong Multiplier = 6364136223846793005UL;
        ulong _state;
        readonly ulong _increment;

        public Pcg32(ulong seed, ulong sequence = 54)
        {
            _increment = (sequence << 1) | 1UL;
            _state = 0;
            NextUInt();
            _state += seed;
            NextUInt();
        }

        public uint NextUInt()
        {
            ulong old = _state;
            _state = unchecked(old * Multiplier + _increment);
            uint xorShifted = (uint)(((old >> 18) ^ old) >> 27);
            int rotation = (int)(old >> 59);
            return (xorShifted >> rotation) | (xorShifted << ((-rotation) & 31));
        }

        /// <summary>Uniform integer in [minInclusive, maxExclusive), without modulo bias.</summary>
        public int Range(int minInclusive, int maxExclusive)
        {
            if (maxExclusive <= minInclusive)
                throw new ArgumentException($"Empty range [{minInclusive}, {maxExclusive}).");
            uint span = (uint)(maxExclusive - minInclusive);
            uint threshold = unchecked(0u - span) % span;
            uint r;
            do
            {
                r = NextUInt();
            } while (r < threshold);
            return minInclusive + (int)(r % span);
        }
    }
}
