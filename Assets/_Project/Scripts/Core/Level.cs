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

    /// <summary>What breaks up a wall's mural. The Unity layer builds the matching furniture from the rectangle.</summary>
    public enum ObstacleKind
    {
        Bed,
        Desk,
        Window
    }

    public readonly struct CellRect
    {
        public readonly int X, Y, Width, Height;

        public CellRect(int x, int y, int width, int height)
        {
            if (width <= 0 || height <= 0)
                throw new ArgumentException($"Empty rect {width}x{height}.");
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }

        public bool Contains(int x, int y) => x >= X && x < X + Width && y >= Y && y < Y + Height;
    }

    public sealed class Obstacle
    {
        public readonly ObstacleKind Kind;
        public readonly CellRect Rect;

        public Obstacle(ObstacleKind kind, CellRect rect)
        {
            Kind = kind;
            Rect = rect;
        }
    }

    /// <summary>
    /// One wall's mural: a grid of cells (origin bottom-left as seen from inside the room) minus its obstacles. Every
    /// mural wall shows one image, which is also one section.
    /// </summary>
    public sealed class WallSpec
    {
        public readonly string Name;
        public readonly string ImageResource;
        public readonly StickerTexture Texture;
        public readonly int Width;
        public readonly int Height;
        public readonly IReadOnlyList<Obstacle> Obstacles;

        public WallSpec(string name, string imageResource, StickerTexture texture, int width, int height,
            params Obstacle[] obstacles)
        {
            if (width <= 0 || height <= 0)
                throw new ArgumentException($"Wall {name} is empty.");
            Name = name;
            ImageResource = imageResource;
            Texture = texture;
            Width = width;
            Height = height;
            Obstacles = obstacles;
        }

        public int CellCount => Width * Height;
        public int Index(int x, int y) => y * Width + x;
        public bool InBounds(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;

        /// <summary>True for cells that are part of the mural (stickers can go there).</summary>
        public bool IsMural(int x, int y)
        {
            if (!InBounds(x, y))
                return false;
            foreach (Obstacle obstacle in Obstacles)
                if (obstacle.Rect.Contains(x, y))
                    return false;
            return true;
        }

        public bool IsMural(Int2 cell) => IsMural(cell.X, cell.Y);
    }

    public static class Levels
    {
        /// <summary>
        /// The vertical slice: a children's room, 4.0 m × 3.6 m, 2.5 m high. Murals run from 0.10 m to 2.40 m above the
        /// floor and stop 5 cm short of each corner. Cells are 20 mm (GameConfig.CellMm).
        /// Wall 0 is the north wall (bed below), 1 the east wall (window), 2 the west wall (desk).
        /// </summary>
        public static WallSpec[] ChildrensRoom() => new[]
        {
            new WallSpec("The Great Wave", "Murals/wave", StickerTexture.Matte, 195, 115,
                new Obstacle(ObstacleKind.Bed, new CellRect(12, 0, 100, 25))),
            new WallSpec("Starry Night", "Murals/starry", StickerTexture.Glossy, 175, 115,
                new Obstacle(ObstacleKind.Window, new CellRect(62, 40, 56, 50))),
            new WallSpec("Composition 8", "Murals/kandinsky", StickerTexture.Holographic, 175, 115,
                new Obstacle(ObstacleKind.Desk, new CellRect(55, 0, 60, 35)))
        };
    }
}
