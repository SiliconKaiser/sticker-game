namespace StickerGame.Core
{
    /// <summary>Tunable numbers. Defaults are the values in notes/gdd.md.</summary>
    public sealed class GameConfig
    {
        /// <summary>Size of one wall cell, the unit of all placement rules.</summary>
        public int CellMm = 20;

        // --- Level ---
        /// <summary>Share of all pieces that start correctly placed as anchors (besides the corners), in per mille.</summary>
        public int AnchorPermille = 50;
        /// <summary>The pieces in the four corners of each wall's band start correctly placed (besides the anchors).</summary>
        public bool PreSolveWallCorners = true;
        /// <summary>
        /// Anchors are spread by farthest-point sampling; each is picked at random among the candidates at least this
        /// percentage as far from the nearest correctly placed piece as the farthest one.
        /// </summary>
        public int AnchorSpreadSlackPercent = 10;

        /// <summary>
        /// The band's frame: the pieces along its top and bottom edges each carry the stretch of it along their own
        /// edge, this wide outside the band. Its wall counts as theirs for overlaps, wherever they're stuck.
        /// </summary>
        public int FrameMm = 67;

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
