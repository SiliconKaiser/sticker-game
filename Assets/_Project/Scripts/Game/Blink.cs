using UnityEngine;

namespace StickerGame.Game
{
    /// <summary>
    /// The one rhythm every pulsing glow shares (the ghost's snap tint, the snap's border glow, stickers in the way), so
    /// they rise and fall together.
    /// </summary>
    public static class Blink
    {
        public const float Hz = 0.8f;

        /// <summary>0..1, a sine wave at Hz.</summary>
        public static float Wave => 0.5f + 0.5f * Mathf.Sin(Time.time * (2f * Mathf.PI * Hz));
    }
}
