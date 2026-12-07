using System;

namespace StickerGame.Core
{
    public enum GameEventKind
    {
        PickedUp,
        Peeled,
        Released,
        /// <summary>A held item was stuck somewhere it doesn't belong.</summary>
        PlacedMisplaced,
        /// <summary>A held item joined misplaced groups on the wall; Group is the surviving group.</summary>
        Joined,
        PlacedCorrect,
        /// <summary>A misplaced group was knocked off its wall (Wall) by a sticker snapping into its spot; it's loose now.</summary>
        KnockedOff,
        SectionCompleted,
        AllCompleted,
        /// <summary>The selection or a held item's rotation changed.</summary>
        HandChanged
    }

    public readonly struct GameEvent
    {
        public readonly GameEventKind Kind;
        public readonly int Group;
        /// <summary>For Joined: the groups that were merged into Group (they no longer exist).</summary>
        public readonly int[] Merged;
        public readonly int Wall;
        /// <summary>For SectionCompleted: the section.</summary>
        public readonly int Section;

        public GameEvent(GameEventKind kind, int group = -1, int wall = -1, int[] merged = null, int section = -1)
        {
            Kind = kind;
            Group = group;
            Wall = wall;
            Section = section;
            Merged = merged ?? Array.Empty<int>();
        }

        public override string ToString() =>
            $"{Kind} group={Group} wall={Wall} section={Section} merged=[{string.Join(",", Merged)}]";
    }

    /// <summary>Where a loose group starts: a surface index (as given to Session.Create), a spot on it and a yaw.</summary>
    public readonly struct ScatterSpot
    {
        public readonly int Group;
        public readonly int Surface;
        /// <summary>Position across the surface, 0..1000 on each axis.</summary>
        public readonly int UPermille;
        public readonly int VPermille;
        public readonly int YawDegrees;

        public ScatterSpot(int group, int surface, int uPermille, int vPermille, int yawDegrees)
        {
            Group = group;
            Surface = surface;
            UPermille = uPermille;
            VPermille = vPermille;
            YawDegrees = yawDegrees;
        }
    }
}
