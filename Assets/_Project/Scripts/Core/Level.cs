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
    /// One wall's mural, already cut into pieces: a grid of cells (origin bottom-left as seen from inside the room),
    /// each owned by one of the wall's pieces (0 .. PieceCount − 1) or by none (−1, not mural). Every piece owns at least
    /// one cell and its cells are 4-connected. Every wall shows one image and is one section.
    /// </summary>
    public sealed class WallSpec
    {
        public readonly string Name;
        /// <summary>Where the wall's art lives (the Unity layer loads "&lt;Art&gt;-image" and "&lt;Art&gt;-labels").</summary>
        public readonly string Art;
        public readonly StickerTexture Texture;
        public readonly int Width;
        public readonly int Height;
        public readonly int PieceCount;
        readonly int[] _owner;

        public WallSpec(string name, string art, StickerTexture texture, int width, int height, int[] owner,
            int pieceCount)
        {
            if (width <= 0 || height <= 0)
                throw new ArgumentException($"Wall {name} is empty.");
            if (owner.Length != width * height)
                throw new ArgumentException($"Wall {name}: {owner.Length} owners for {width}x{height} cells.");
            if (pieceCount <= 0)
                throw new ArgumentException($"Wall {name} has no pieces.");
            Name = name;
            Art = art;
            Texture = texture;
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
        public static WallSpec FromCells(string name, string art, StickerTexture texture, byte[] data)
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
            return new WallSpec(name, art, texture, width, height, owner, pieces);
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

    public static class Levels
    {
        /// <summary>
        /// The mural room: one 21.24 m strip (tools/cutter/export.py; notes/mural.md) wrapped around four walls in reading
        /// order, starting beside the door: south, west, north, east. The band is 1.2 m tall; cells are 20 mm
        /// (GameConfig.CellMm).
        /// </summary>
        /// <param name="cellsOf">The exported cell grid for an art path such as "Murals/south".</param>
        public static WallSpec[] MuralRoom(Func<string, byte[]> cellsOf)
        {
            WallSpec Wall(string name, string art, StickerTexture texture) =>
                WallSpec.FromCells(name, art, texture, cellsOf(art));

            return new[]
            {
                Wall("Coral reef & beach", "Murals/south", StickerTexture.Glossy),
                Wall("Harbour & jungle", "Murals/west", StickerTexture.Matte),
                Wall("Desert market", "Murals/north", StickerTexture.Matte),
                Wall("Snowy mountains", "Murals/east", StickerTexture.Holographic)
            };
        }
    }
}
