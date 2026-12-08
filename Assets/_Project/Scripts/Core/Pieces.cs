using System.Collections.Generic;

namespace StickerGame.Core
{
    /// <summary>One sticker piece: its cells in its home wall's mural coordinates.</summary>
    public sealed class Piece
    {
        public readonly int Id;
        public readonly int HomeWall;
        /// <summary>Its owner number in the home wall's cell grid (and label map).</summary>
        public readonly int IndexInWall;
        /// <summary>The level section it belongs to.</summary>
        public readonly int Section;
        public readonly Int2[] Cells;
        /// <summary>
        /// The cells its stretch of the band's frame covers (GameConfig.FrameMm), in the same coordinates: the rows
        /// just above the band over its top-row cells, just below it under its bottom-row cells. Empty off the edges.
        /// </summary>
        public readonly Int2[] FrameCells;
        public readonly Int2 Centroid;
        public readonly Int2 Min;
        public readonly Int2 Max;
        /// <summary>True when the piece touches the mural's border or an obstacle.</summary>
        public readonly bool IsEdge;
        /// <summary>Ids of the pieces that share a cell edge with this one in the finished mural.</summary>
        public readonly int[] Neighbors;

        public Piece(int id, int homeWall, int indexInWall, int section, Int2[] cells, Int2[] frameCells, bool isEdge, int[] neighbors)
        {
            FrameCells = frameCells;
            Id = id;
            HomeWall = homeWall;
            IndexInWall = indexInWall;
            Section = section;
            Cells = cells;
            IsEdge = isEdge;
            Neighbors = neighbors;
            Centroid = Int2.Centroid(cells);
            int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
            foreach (Int2 c in cells)
            {
                if (c.X < minX) minX = c.X;
                if (c.Y < minY) minY = c.Y;
                if (c.X > maxX) maxX = c.X;
                if (c.Y > maxY) maxY = c.Y;
            }
            Min = new Int2(minX, minY);
            Max = new Int2(maxX, maxY);
        }
    }

    public enum GroupState
    {
        /// <summary>Lying on the floor or a surface.</summary>
        Loose,
        Held,
        /// <summary>On a wall in the wrong place: curled edges, can be peeled off.</summary>
        Misplaced,
        /// <summary>On its own spot: flush and permanent.</summary>
        Correct
    }

    /// <summary>
    /// One or more pieces that move as one. A single loose piece is a group of one; groups only grow on a wall and
    /// never split. All pieces of a group share one pose: a mural cell's centre goes to
    /// Rotate(its centre in mm, Rotation) + Offset, in wall mm (Session.PosedCenter).
    /// </summary>
    public sealed class Group
    {
        public readonly int Id;
        public readonly int HomeWall;
        readonly List<int> _pieces = new List<int>();
        long _sumX, _sumY;

        public GroupState State;
        /// <summary>Quarter turns counter-clockwise; kept while loose and held, so a peeled group keeps its turn.</summary>
        public int Rotation;
        /// <summary>The wall it's on (Misplaced or Correct); -1 otherwise.</summary>
        public int Wall = -1;
        /// <summary>In wall mm; zero for a group in its own spot.</summary>
        public Int2 Offset;

        public Group(int id, int homeWall)
        {
            Id = id;
            HomeWall = homeWall;
        }

        public IReadOnlyList<int> Pieces => _pieces;
        public int CellCount { get; private set; }
        /// <summary>Mean of all cells in mural coordinates, rounded to a cell.</summary>
        public Int2 Centroid => new Int2(Int2.RoundedDivide(_sumX, CellCount),
            Int2.RoundedDivide(_sumY, CellCount));

        public void Add(Piece piece)
        {
            _pieces.Add(piece.Id);
            foreach (Int2 c in piece.Cells)
            {
                _sumX += c.X;
                _sumY += c.Y;
            }
            CellCount += piece.Cells.Length;
        }

        public bool IsOnWall => State == GroupState.Misplaced || State == GroupState.Correct;
    }
}
