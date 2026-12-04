namespace StickerGame.Core
{
    /// <summary>Tunable numbers. Defaults are the values in notes/gdd.md.</summary>
    public sealed class GameConfig
    {
        /// <summary>Size of one wall cell, the unit of all placement rules.</summary>
        public int CellMm = 20;

        // --- Cutting ---
        /// <summary>Target side of a piece; the piece count per wall is the mural area over this squared.</summary>
        public int TargetPieceSideMm = 400;
        /// <summary>Piece areas stay within ± this percentage of the wall's mean piece area.</summary>
        public int AreaTolerancePercent = 30;
        /// <summary>Longest/shortest axis of a piece (from its second moments), in percent. 200 = at most 2:1.</summary>
        public int MaxAspectPercent = 200;
        /// <summary>Lloyd relaxation passes that even out piece sizes before validation.</summary>
        public int LloydIterations = 5;
        /// <summary>
        /// A piece "looks alike" under a 90° rotation when its rotated shape and colors differ from the original by less
        /// than this, on average per cell (summed |ΔR|+|ΔG|+|ΔB|; a cell outside the shape counts as 765).
        /// </summary>
        public int LookAlikeThreshold = 60;
        public int CutAttemptsPerRestart = 60;
        public int CutRestarts = 10;

        // --- Level ---
        /// <summary>Share of each wall's pieces that start correctly placed as anchors, in per mille.</summary>
        public int AnchorPermille = 50;

        // --- Placing ---
        /// <summary>The snap hint needs the aim within this percentage of the held item's piece width.</summary>
        public int SnapTolerancePercentOfWidth = 50;
        /// <summary>
        /// Arm's reach: the farthest the aimed wall point can be from the player's body, measured across the floor
        /// (so the top and bottom of the mural are as reachable as eye level).
        /// </summary>
        public int ReachMm = 1500;
        /// <summary>The farthest the player can pick up or set down a loose piece.</summary>
        public int PickupReachMm = 2200;
        /// <summary>A group can't grow beyond this diameter (farthest two cells).</summary>
        public int MaxGroupDiameterMm = 1500;

        // --- Player ---
        public int HandCapacity = 5;

        public int CellsFromMm(int mm) => mm / CellMm;
    }
}
