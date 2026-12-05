using System;
using System.Collections.Generic;

namespace StickerGame.Core
{
    public enum StickerTexture
    {
        Matte,
        Glossy,
        Holographic
    }

    /// <summary>
    /// A stretch of the mural strip with its own theme and sticker finish. A piece belongs to the section its centroid
    /// lies in, so section borders follow the pieces' outlines. A section can run around a corner.
    /// </summary>
    public sealed class Section
    {
        public readonly string Name;
        public readonly StickerTexture Texture;
        /// <summary>The first strip column (cells from the strip's left end) of the section.</summary>
        public readonly int Start;

        public Section(string name, StickerTexture texture, int start)
        {
            Name = name;
            Texture = texture;
            Start = start;
        }
    }

    /// <summary>A level: walls that together make one strip, left to right, and the strip's sections.</summary>
    public sealed class Level
    {
        public readonly WallSpec[] Walls;
        public readonly Section[] Sections;
        readonly int[] _stripStart;

        public Level(WallSpec[] walls, Section[] sections)
        {
            if (walls.Length == 0 || sections.Length == 0)
                throw new ArgumentException("A level needs walls and sections.");
            Walls = walls;
            Sections = sections;
            _stripStart = new int[walls.Length];
            int length = 0;
            for (int w = 0; w < walls.Length; w++)
            {
                _stripStart[w] = length;
                length += walls[w].Width;
            }
            if (sections[0].Start != 0)
                throw new ArgumentException($"The first section, {sections[0].Name}, must start at column 0.");
            for (int s = 1; s < sections.Length; s++)
                if (sections[s].Start <= sections[s - 1].Start || sections[s].Start >= length)
                    throw new ArgumentException($"Section {sections[s].Name} starts at {sections[s].Start}, out of order or past the strip's {length} columns.");
        }

        /// <summary>The strip column of a wall's column 0.</summary>
        public int StripStart(int wall) => _stripStart[wall];

        /// <summary>The section a strip column is in.</summary>
        public int SectionAt(int stripColumn)
        {
            int section = 0;
            while (section + 1 < Sections.Length && Sections[section + 1].Start <= stripColumn)
                section++;
            return section;
        }
    }

    /// <summary>
    /// One wall's mural, already cut into pieces: a grid of cells (origin bottom-left as seen from inside the room),
    /// each owned by one of the wall's pieces (0 .. PieceCount − 1) or by none (−1, not mural). Every piece owns at least
    /// one cell and its cells are 4-connected.
    /// </summary>
    public sealed class WallSpec
    {
        public readonly string Name;
        /// <summary>Where the wall's art lives (the Unity layer loads "&lt;Art&gt;-image" and "&lt;Art&gt;-labels").</summary>
        public readonly string Art;
        public readonly int Width;
        public readonly int Height;
        public readonly int PieceCount;
        readonly int[] _owner;

        public WallSpec(string name, string art, int width, int height, int[] owner, int pieceCount)
        {
            if (width <= 0 || height <= 0)
                throw new ArgumentException($"Wall {name} is empty.");
            if (owner.Length != width * height)
                throw new ArgumentException($"Wall {name}: {owner.Length} owners for {width}x{height} cells.");
            if (pieceCount <= 0)
                throw new ArgumentException($"Wall {name} has no pieces.");
            Name = name;
            Art = art;
            Width = width;
            Height = height;
            PieceCount = pieceCount;
            _owner = (int[])owner.Clone();
            Validate();
        }

        /// <summary>
        /// Reads a cell grid exported by tools/cutter/export.py: "STKP", int32 width, height and piece count (little
        /// endian), then a uint16 owner per cell, row-major from the bottom row, 0xFFFF for none.
        /// </summary>
        public static WallSpec FromCells(string name, string art, byte[] data)
        {
            const int header = 16;
            if (data.Length < header || data[0] != 'S' || data[1] != 'T' || data[2] != 'K' || data[3] != 'P')
                throw new ArgumentException($"Wall {name}: not a cell grid.");
            int width = ReadInt(data, 4), height = ReadInt(data, 8), pieces = ReadInt(data, 12);
            if (width <= 0 || height <= 0 || data.Length != header + 2 * width * height)
                throw new ArgumentException($"Wall {name}: {data.Length} bytes don't hold {width}x{height} cells.");
            var owner = new int[width * height];
            for (int i = 0; i < owner.Length; i++)
            {
                int value = data[header + 2 * i] | (data[header + 2 * i + 1] << 8);
                owner[i] = value == 0xFFFF ? -1 : value;
            }
            return new WallSpec(name, art, width, height, owner, pieces);
        }

        static int ReadInt(byte[] data, int at) =>
            data[at] | (data[at + 1] << 8) | (data[at + 2] << 16) | (data[at + 3] << 24);

        public int CellCount => Width * Height;
        public int Index(int x, int y) => y * Width + x;
        public bool InBounds(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;

        /// <summary>The piece (index within this wall) that owns a cell; −1 off the mural.</summary>
        public int OwnerAt(int x, int y) => InBounds(x, y) ? _owner[Index(x, y)] : -1;

        /// <summary>True for cells that are part of the mural (stickers can go there).</summary>
        public bool IsMural(int x, int y) => OwnerAt(x, y) >= 0;

        public bool IsMural(Int2 cell) => IsMural(cell.X, cell.Y);

        void Validate()
        {
            var first = new int[PieceCount];
            var count = new int[PieceCount];
            for (int i = 0; i < PieceCount; i++)
                first[i] = -1;
            for (int i = 0; i < _owner.Length; i++)
            {
                int o = _owner[i];
                if (o < -1 || o >= PieceCount)
                    throw new ArgumentException($"Wall {Name}: cell {i} has owner {o}, but there are {PieceCount} pieces.");
                if (o < 0)
                    continue;
                if (first[o] < 0)
                    first[o] = i;
                count[o]++;
            }

            var reached = new bool[_owner.Length];
            var queue = new Queue<int>();
            for (int p = 0; p < PieceCount; p++)
            {
                if (first[p] < 0)
                    throw new ArgumentException($"Wall {Name}: piece {p} has no cells.");
                int found = 0;
                reached[first[p]] = true;
                queue.Enqueue(first[p]);
                while (queue.Count > 0)
                {
                    int i = queue.Dequeue();
                    found++;
                    var cell = new Int2(i % Width, i / Width);
                    foreach (Int2 n in Int2.Neighbors4(cell))
                    {
                        if (OwnerAt(n.X, n.Y) != p || reached[Index(n.X, n.Y)])
                            continue;
                        reached[Index(n.X, n.Y)] = true;
                        queue.Enqueue(Index(n.X, n.Y));
                    }
                }
                if (found != count[p])
                    throw new ArgumentException($"Wall {Name}: piece {p} is in more than one part.");
            }
        }
    }

    /// <summary>
    /// The part of a wall stickers can be stuck on: the mural band (its mural cells) plus free wall in whole rows below
    /// and above it, where only misplaced stickers can go. Rows are wall cell rows: 0 is the band's bottom row, so the
    /// area runs from row −Below to row Height + Above − 1, across the mural's columns.
    /// </summary>
    public sealed class WallArea
    {
        public readonly int Width;
        /// <summary>The band's height in cells (the wall's Height).</summary>
        public readonly int Height;
        public readonly int Below;
        public readonly int Above;
        readonly bool[] _open;

        /// <param name="isFree">Whether a cell outside the band (row &lt; 0 or ≥ Height) is clear wall; asked once per cell.</param>
        public WallArea(WallSpec wall, int below, int above, Func<int, int, bool> isFree)
        {
            if (below < 0 || above < 0)
                throw new ArgumentException($"Wall {wall.Name}: negative margins ({below} below, {above} above).");
            Width = wall.Width;
            Height = wall.Height;
            Below = below;
            Above = above;
            _open = new bool[CellCount];
            for (int y = -below; y < Height + above; y++)
            for (int x = 0; x < Width; x++)
                _open[Index(x, y)] = y >= 0 && y < Height ? wall.IsMural(x, y) : isFree(x, y);
        }

        /// <summary>Just the band: nothing sticks above or below it.</summary>
        public static WallArea BandOnly(WallSpec wall) => new WallArea(wall, 0, 0, (x, y) => false);

        public int CellCount => Width * (Below + Height + Above);
        public bool InBounds(int x, int y) => x >= 0 && x < Width && y >= -Below && y < Height + Above;
        public int Index(int x, int y) => (y + Below) * Width + x;

        /// <summary>True where a sticker can cover the cell.</summary>
        public bool IsOpen(int x, int y) => InBounds(x, y) && _open[Index(x, y)];
    }

    public static class Levels
    {
        /// <summary>
        /// The mural room: one 21.24 m strip (tools/cutter/export.py; notes/mural.md) wrapped around four walls in reading
        /// order, starting beside the door: south (262 columns), west (245), north (310), east (245). The band is 1.2 m
        /// tall; cells are 20 mm (GameConfig.CellMm). Ten sections follow the strip's scenes, ~40 pieces each. Where a scene
        /// change is near a corner the section starts at the corner, so each section can be finished from its own
        /// anchors (pieces only touch pieces on their own wall).
        /// </summary>
        /// <param name="cellsOf">The exported cell grid for an art path such as "Murals/south".</param>
        public static Level MuralRoom(Func<string, byte[]> cellsOf)
        {
            WallSpec Wall(string name, string art) => WallSpec.FromCells(name, art, cellsOf(art));

            return new Level(
                new[]
                {
                    Wall("South wall", "Murals/south"),
                    Wall("West wall", "Murals/west"),
                    Wall("North wall", "Murals/north"),
                    Wall("East wall", "Murals/east")
                },
                new[]
                {
                    new Section("Octopus cave", StickerTexture.Glossy, 0),
                    new Section("Yellow submarine", StickerTexture.Glossy, 85),
                    new Section("Sunny beach", StickerTexture.Matte, 170),
                    new Section("Fishing harbour", StickerTexture.Glossy, 262),
                    new Section("Jungle river", StickerTexture.Matte, 395),
                    new Section("Gorilla grove", StickerTexture.Matte, 507),
                    new Section("Desert market", StickerTexture.Matte, 605),
                    new Section("Desert fort", StickerTexture.Holographic, 705),
                    new Section("Snow village", StickerTexture.Glossy, 817),
                    new Section("Northern lights", StickerTexture.Holographic, 920)
                });
        }
    }
}
