using System;
using System.Collections.Generic;
using StickerGame.Core;
using UnityEngine;

namespace StickerGame.Game
{
    /// <summary>
    /// A wall's art, readable: its image and its label map (which piece every pixel belongs to), both a whole number of
    /// pixels per cell, row 0 at the bottom like the cell grid.
    /// </summary>
    public sealed class MuralArt
    {
        public readonly int PixelsPerCell;
        readonly Color32[] _pixels;
        readonly int[] _labels;
        readonly int _width, _height;

        public MuralArt(WallSpec wall)
        {
            Texture2D image = Load(wall.Art + "-image");
            Texture2D labels = Load(wall.Art + "-labels");
            _width = image.width;
            _height = image.height;
            PixelsPerCell = _width / wall.Width;
            if (_width != wall.Width * PixelsPerCell || _height != wall.Height * PixelsPerCell)
                throw new InvalidOperationException(
                    $"{wall.Name}: the image is {_width}x{_height} px, not a whole number of pixels per cell for {wall.Width}x{wall.Height} cells.");
            if (labels.width != _width || labels.height != _height)
                throw new InvalidOperationException($"{wall.Name}: the label map is {labels.width}x{labels.height} px, the image {_width}x{_height}.");

            _pixels = image.GetPixels32();
            Color32[] encoded = labels.GetPixels32();
            _labels = new int[encoded.Length];
            for (int i = 0; i < encoded.Length; i++)
            {
                Color32 c = encoded[i];
                if (c.b != 255)
                    throw new InvalidOperationException($"{wall.Name}: label pixel {i} isn't a label.");
                _labels[i] = c.r | (c.g << 8);
                if (_labels[i] >= wall.PieceCount)
                    throw new InvalidOperationException($"{wall.Name}: label {_labels[i]} but only {wall.PieceCount} pieces.");
            }
            UnityEngine.Object.Destroy(image);
            UnityEngine.Object.Destroy(labels);
        }

        static Texture2D Load(string resource)
        {
            var bytes = Resources.Load<TextAsset>(resource);
            if (bytes == null)
                throw new InvalidOperationException($"Missing Resources/{resource}.bytes.");
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!texture.LoadImage(bytes.bytes))
                throw new InvalidOperationException($"Resources/{resource}.bytes is not a PNG or JPEG.");
            Resources.UnloadAsset(bytes);
            return texture;
        }

        public bool InBounds(int px, int py) => px >= 0 && py >= 0 && px < _width && py < _height;
        public Color32 Pixel(int px, int py) => _pixels[py * _width + px];
        /// <summary>The piece (index within the wall) a pixel belongs to; −1 off the mural.</summary>
        public int Label(int px, int py) => InBounds(px, py) ? _labels[py * _width + px] : -1;
    }

    /// <summary>
    /// A piece's texture and meshes. Both live in mural space (meters, wall cell (0, 0) at the origin, the sticker facing
    /// −z), so placing a piece is just positioning its group.
    /// </summary>
    public sealed class PieceArt
    {
        /// <summary>
        /// Edge pixels with at most this share of their 3×3 neighbourhood in the piece are clear; it pulls the edge in by
        /// about half a pixel, so neighbors show a hairline seam.
        /// </summary>
        const float EdgeShareHidden = 0.4f;
        const int GridSteps = 20;
        /// <summary>Misplaced: every edge lifts a little, and the piece's tip peels well off the wall.</summary>
        const float CurlDepth = 0.008f;
        const float PeelDepth = 0.04f;
        /// <summary>The peel starts this far along the way from the middle to the tip.</summary>
        const float PeelStart = 0.35f;
        const float LooseCurlDepth = 0.008f;

        public readonly Texture2D Texture;
        public readonly Mesh Flat;
        public readonly Mesh Curled;
        /// <summary>
        /// Barely curled, for pieces lying around or in the hand (so overlapping piles don't poke through each other).
        /// </summary>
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

        /// <summary>
        /// Cuts the piece out of its wall's art along the label map. Edge pixels get the share of their 3×3 neighbourhood
        /// that is the piece's own, pulled in a little, so neighbors show a soft hairline seam; the mural's outer edge
        /// stays crisp.
        /// </summary>
        public static PieceArt Build(Piece piece, MuralArt mural, float cellMeters)
        {
            int ppc = mural.PixelsPerCell;
            int minX = piece.Min.X - 1, minY = piece.Min.Y - 1;
            int cellsWide = piece.Max.X - piece.Min.X + 3, cellsHigh = piece.Max.Y - piece.Min.Y + 3;
            int width = cellsWide * ppc, height = cellsHigh * ppc;
            int originX = minX * ppc, originY = minY * ppc;
            var pixels = new Color32[width * height];
            var alpha = new byte[width * height];

            for (int py = 0; py < height; py++)
            for (int px = 0; px < width; px++)
            {
                int mx = originX + px, my = originY + py;
                // Past the mural's own edge (a corner, the band's top or bottom) counts as the piece's, so the art
                // runs crisply right up to the edge instead of fading out.
                bool inside = mural.InBounds(mx, my);
                int own = 0;
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    if (mural.Label(mx + dx, my + dy) == piece.IndexInWall || (inside && !mural.InBounds(mx + dx, my + dy)))
                        own++;
                float a = Mathf.Clamp01((own / 9f - EdgeShareHidden) / (1f - EdgeShareHidden));
                byte a8 = (byte)Mathf.RoundToInt(a * 255f);
                Color32 color = mural.InBounds(mx, my) ? mural.Pixel(mx, my) : new Color32(0, 0, 0, 0);
                int i = py * width + px;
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
            // The tip that peels: the cell farthest from the middle.
            Vector2 tip = centroid;
            foreach (Int2 c in piece.Cells)
            {
                var point = new Vector2(c.X + 0.5f, c.Y + 0.5f) * cellMeters;
                if ((point - centroid).sqrMagnitude > (tip - centroid).sqrMagnitude)
                    tip = point;
            }
            var peel = new Peel((tip - centroid).normalized, Vector2.Distance(tip, centroid) + 0.5f * cellMeters);

            return new PieceArt(texture, alpha, quadMin, quadSize,
                new Vector2(piece.Min.X, piece.Min.Y) * cellMeters,
                new Vector2(piece.Max.X + 1, piece.Max.Y + 1) * cellMeters,
                BuildMesh(piece.Id, "flat", quadMin, quadSize, centroid, radius, 0f, default, 0f),
                BuildMesh(piece.Id, "curled", quadMin, quadSize, centroid, radius, CurlDepth, peel, PeelDepth),
                BuildMesh(piece.Id, "loose", quadMin, quadSize, centroid, radius, LooseCurlDepth, default, 0f));
        }

        readonly struct Peel
        {
            public readonly Vector2 Direction;
            public readonly float Reach;

            public Peel(Vector2 direction, float reach)
            {
                Direction = direction;
                Reach = reach;
            }
        }

        /// <summary>
        /// A grid over the texture quad. Curled: the edges lift off the surface (toward −z), more the farther they are
        /// from the piece's middle, like a sticker that isn't pressed flat; peeled: past PeelStart of the way toward the
        /// tip the surface rises quadratically, up to <paramref name="peelDepth"/> at the tip.
        /// </summary>
        static Mesh BuildMesh(int id, string kind, Vector2 min, Vector2 size, Vector2 centroid, float radius, float curl,
            Peel peel, float peelDepth)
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
                if (peelDepth > 0f)
                {
                    float along = Vector2.Dot(p - centroid, peel.Direction) / peel.Reach;
                    float s = Mathf.Max(0f, (along - PeelStart) / (1f - PeelStart));
                    z -= peelDepth * s * s;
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
