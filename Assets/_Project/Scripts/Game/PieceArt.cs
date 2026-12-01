using System;
using System.Collections.Generic;
using StickerGame.Core;
using UnityEngine;

namespace StickerGame.Game
{
    /// <summary>A wall's image, readable, mapped onto the wall's mural (scaled to cover it, centered).</summary>
    public sealed class MuralImage
    {
        readonly Color32[] _pixels;
        readonly int _width, _height;
        readonly float _pixelsPerCell, _offsetX, _offsetY;

        public MuralImage(WallSpec wall)
        {
            var bytes = Resources.Load<TextAsset>(wall.ImageResource);
            if (bytes == null)
                throw new InvalidOperationException($"Missing image Resources/{wall.ImageResource}.bytes for {wall.Name}.");
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!texture.LoadImage(bytes.bytes))
                throw new InvalidOperationException($"Resources/{wall.ImageResource}.bytes is not a PNG or JPEG.");
            _pixels = texture.GetPixels32();
            _width = texture.width;
            _height = texture.height;
            UnityEngine.Object.Destroy(texture);
            Resources.UnloadAsset(bytes);

            // Cover: the largest scale at which the image still spans the whole mural.
            _pixelsPerCell = Mathf.Min((float)_width / wall.Width, (float)_height / wall.Height);
            _offsetX = (_width - wall.Width * _pixelsPerCell) / 2f;
            _offsetY = (_height - wall.Height * _pixelsPerCell) / 2f;
        }

        /// <summary>Bilinear sample at a mural point, in cells.</summary>
        public Color32 Sample(float cellX, float cellY)
        {
            float x = Mathf.Clamp(_offsetX + cellX * _pixelsPerCell - 0.5f, 0, _width - 1.001f);
            float y = Mathf.Clamp(_offsetY + cellY * _pixelsPerCell - 0.5f, 0, _height - 1.001f);
            int x0 = (int)x, y0 = (int)y;
            float fx = x - x0, fy = y - y0;
            Color32 a = _pixels[y0 * _width + x0], b = _pixels[y0 * _width + x0 + 1];
            Color32 c = _pixels[(y0 + 1) * _width + x0], d = _pixels[(y0 + 1) * _width + x0 + 1];
            return Color32.Lerp(Color32.Lerp(a, b, fx), Color32.Lerp(c, d, fx), fy);
        }

        /// <summary>0xRRGGBB per cell, for the core's look-alike rule.</summary>
        public int[] CellColors(WallSpec wall)
        {
            var colors = new int[wall.CellCount];
            for (int y = 0; y < wall.Height; y++)
            for (int x = 0; x < wall.Width; x++)
            {
                Color32 c = Sample(x + 0.5f, y + 0.5f);
                colors[wall.Index(x, y)] = (c.r << 16) | (c.g << 8) | c.b;
            }
            return colors;
        }
    }

    /// <summary>
    /// A piece's texture and meshes. Both live in mural space (meters, wall cell (0, 0) at the origin, the sticker facing
    /// −z), so placing a piece is just positioning its group.
    /// </summary>
    public sealed class PieceArt
    {
        public const int PixelsPerCell = 8;
        /// <summary>How far the cut lines are pulled in, in cells, so neighbors show a hairline seam.</summary>
        const float SeamInset = 0.07f;
        const int GridSteps = 14;
        const float CurlDepth = 0.03f;
        const float LooseCurlDepth = 0.008f;

        public readonly Texture2D Texture;
        public readonly Mesh Flat;
        public readonly Mesh Curled;
        /// <summary>Barely curled, for pieces lying around (so overlapping piles don't poke through each other).</summary>
        public readonly Mesh Loose;
        /// <summary>The texture quad's lower-left corner and size, in mural meters.</summary>
        public readonly Vector2 QuadMin;
        public readonly Vector2 QuadSize;
        /// <summary>The piece's cell bounds, in mural meters (for colliders).</summary>
        public readonly Vector2 BoundsMin;
        public readonly Vector2 BoundsMax;
        readonly byte[] _alpha;
        readonly int _pixelWidth, _pixelHeight;

        PieceArt(Texture2D texture, byte[] alpha, Vector2 quadMin, Vector2 quadSize, Vector2 boundsMin, Vector2 boundsMax,
            Mesh flat, Mesh curled, Mesh loose)
        {
            Texture = texture;
            _alpha = alpha;
            _pixelWidth = texture.width;
            _pixelHeight = texture.height;
            QuadMin = quadMin;
            QuadSize = quadSize;
            BoundsMin = boundsMin;
            BoundsMax = boundsMax;
            Flat = flat;
            Curled = curled;
            Loose = loose;
        }

        /// <summary>Whether a point in mural meters is on the sticker (not on the transparent margin).</summary>
        public bool IsOpaqueAt(Vector2 muralMeters)
        {
            int px = Mathf.FloorToInt((muralMeters.x - QuadMin.x) / QuadSize.x * _pixelWidth);
            int py = Mathf.FloorToInt((muralMeters.y - QuadMin.y) / QuadSize.y * _pixelHeight);
            return px >= 0 && py >= 0 && px < _pixelWidth && py < _pixelHeight && _alpha[py * _pixelWidth + px] > 127;
        }

        public static PieceArt Build(Piece piece, int pieceIndexInWall, CutResult cut, int firstPieceIdOfWall,
            MuralImage image, float cellMeters)
        {
            WallSpec wall = cut.Wall;
            // Seeds that can claim pixels near this piece: itself and its neighbors.
            var rivals = new List<int>();
            foreach (int neighbor in piece.Neighbors)
                rivals.Add(neighbor - firstPieceIdOfWall);
            Vector2 self = SeedPoint(cut, pieceIndexInWall);
            float selfWeight = cut.Weights[pieceIndexInWall];

            int minX = piece.Min.X - 1, minY = piece.Min.Y - 1;
            int cellsWide = piece.Max.X - piece.Min.X + 3, cellsHigh = piece.Max.Y - piece.Min.Y + 3;
            int width = cellsWide * PixelsPerCell, height = cellsHigh * PixelsPerCell;
            var pixels = new Color32[width * height];
            var alpha = new byte[width * height];

            for (int py = 0; py < height; py++)
            for (int px = 0; px < width; px++)
            {
                float x = minX + (px + 0.5f) / PixelsPerCell;
                float y = minY + (py + 0.5f) / PixelsPerCell;
                int i = py * width + px;
                int cellX = Mathf.FloorToInt(x), cellY = Mathf.FloorToInt(y);
                Color32 color = image.Sample(x, y);
                int owner = cut.OwnerAt(cellX, cellY);
                if (owner < 0 || (owner != pieceIndexInWall && !rivals.Contains(owner)))
                {
                    pixels[i] = new Color32(color.r, color.g, color.b, 0);
                    continue;
                }

                // Signed distance (in cells) to the nearest power-diagram cut line; negative = a rival owns it.
                var point = new Vector2(x, y);
                float ownPower = (point - self).sqrMagnitude - selfWeight;
                float distance = float.MaxValue;
                foreach (int rival in rivals)
                {
                    Vector2 other = SeedPoint(cut, rival);
                    float otherPower = (point - other).sqrMagnitude - cut.Weights[rival];
                    float d = (otherPower - ownPower) / (2f * Vector2.Distance(self, other));
                    distance = Mathf.Min(distance, d);
                }
                float a = Mathf.Clamp01((distance - SeamInset) * PixelsPerCell + 0.5f);
                byte a8 = (byte)Mathf.RoundToInt(a * 255f);
                alpha[i] = a8;
                pixels[i] = new Color32(color.r, color.g, color.b, a8);
            }

            var texture = new Texture2D(width, height, TextureFormat.RGBA32, true)
            {
                name = $"Piece {piece.Id}",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 4
            };
            texture.SetPixels32(pixels);
            texture.Apply(true, true);

            var quadMin = new Vector2(minX, minY) * cellMeters;
            var quadSize = new Vector2(cellsWide, cellsHigh) * cellMeters;
            var centroid = new Vector2(piece.Centroid.X + 0.5f, piece.Centroid.Y + 0.5f) * cellMeters;
            float radius = 0f;
            foreach (Int2 c in piece.Cells)
                radius = Mathf.Max(radius, Vector2.Distance(new Vector2(c.X + 0.5f, c.Y + 0.5f) * cellMeters, centroid));
            radius += 0.7f * cellMeters;

            return new PieceArt(texture, alpha, quadMin, quadSize,
                new Vector2(piece.Min.X, piece.Min.Y) * cellMeters,
                new Vector2(piece.Max.X + 1, piece.Max.Y + 1) * cellMeters,
                BuildMesh(piece.Id, "flat", quadMin, quadSize, centroid, radius, 0f),
                BuildMesh(piece.Id, "curled", quadMin, quadSize, centroid, radius, CurlDepth),
                BuildMesh(piece.Id, "loose", quadMin, quadSize, centroid, radius, LooseCurlDepth));
        }

        static Vector2 SeedPoint(CutResult cut, int index) =>
            new Vector2(cut.Seeds[index].X + 0.5f, cut.Seeds[index].Y + 0.5f);

        /// <summary>
        /// A grid over the texture quad. Curled: the edges lift off the surface (toward −z), more the farther they are
        /// from the piece's middle, like a sticker that isn't pressed flat.
        /// </summary>
        static Mesh BuildMesh(int id, string kind, Vector2 min, Vector2 size, Vector2 centroid, float radius, float curl)
        {
            int n = GridSteps;
            var vertices = new Vector3[(n + 1) * (n + 1)];
            var uvs = new Vector2[vertices.Length];
            for (int j = 0; j <= n; j++)
            for (int i = 0; i <= n; i++)
            {
                var uv = new Vector2((float)i / n, (float)j / n);
                Vector2 p = min + Vector2.Scale(uv, size);
                float z = 0f;
                if (curl > 0f)
                {
                    float t = Mathf.Max(0f, (Vector2.Distance(p, centroid) / radius - 0.55f) / 0.45f);
                    z = -curl * t * t;
                }
                vertices[j * (n + 1) + i] = new Vector3(p.x, p.y, z);
                uvs[j * (n + 1) + i] = uv;
            }
            var triangles = new int[n * n * 6];
            int k = 0;
            for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                int v00 = j * (n + 1) + i, v10 = v00 + 1, v01 = v00 + n + 1, v11 = v01 + 1;
                // Clockwise as seen from −z, so the front faces into the room.
                triangles[k++] = v00; triangles[k++] = v01; triangles[k++] = v11;
                triangles[k++] = v00; triangles[k++] = v11; triangles[k++] = v10;
            }
            var mesh = new Mesh { name = $"Piece {id} {kind}" };
            mesh.vertices = vertices;
            mesh.uv = uvs;
            mesh.triangles = triangles;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
