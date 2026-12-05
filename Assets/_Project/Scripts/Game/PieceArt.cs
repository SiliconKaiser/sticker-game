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
    /// A piece's texture and flat mesh. Both live in mural space (meters, wall cell (0, 0) at the origin, the sticker
    /// facing −z), so placing a piece is just positioning its group. Curled meshes (misplaced stickers) depend on the
    /// whole group, so they are built per group (<see cref="Curl"/>).
    /// </summary>
    public sealed class PieceArt
    {
        /// <summary>
        /// Edge pixels with at most this share of their 3×3 neighbourhood in the piece are clear; it pulls the edge in by
        /// a little over half a pixel, so neighbours show a thin seam (until their section is finished and goes seamless).
        /// </summary>
        const float EdgeShareHidden = 0.5f;
        /// <summary>How dark the outermost pixel ring along a cut is: the cut edge catches a little shadow.</summary>
        const float EdgeShade = 0.62f;
        /// <summary>A snap's shared-border glow: a Gaussian falloff (in label-map pixels, 2 mm each) to either side.</summary>
        const float GlowSigmaPixels = 1.9f;
        const int GlowReachPixels = 6;

        public readonly Texture2D Texture;
        /// <summary>A single quad: correct pieces, loose ones and the one in the hand.</summary>
        public readonly Mesh Flat;
        /// <summary>The texture quad's lower-left corner and size, in mural meters.</summary>
        public readonly Vector2 QuadMin;
        public readonly Vector2 QuadSize;
        /// <summary>The piece's cell bounds, in mural meters (for colliders).</summary>
        public readonly Vector2 BoundsMin;
        public readonly Vector2 BoundsMax;
        readonly byte[] _alpha;
        readonly int _pixelWidth, _pixelHeight;

        PieceArt(Texture2D texture, byte[] alpha, Vector2 quadMin, Vector2 quadSize, Vector2 boundsMin, Vector2 boundsMax,
            Mesh flat)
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
        /// that is the piece's own, pulled in a little and shaded, so neighbours show a thin seam; the mural's outer edge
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
                if (own < 9)
                    color = Color32.Lerp(new Color32(0, 0, 0, color.a), color, EdgeShade);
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
            return new PieceArt(texture, alpha, quadMin, quadSize,
                new Vector2(piece.Min.X, piece.Min.Y) * cellMeters,
                new Vector2(piece.Max.X + 1, piece.Max.Y + 1) * cellMeters,
                Grid(piece.Id, "flat", quadMin, quadSize, 1, 1, null));
        }

        /// <summary>The pieces (indices in the wall) whose outlines touch this piece's in the label map.</summary>
        public static int[] Touching(Piece piece, MuralArt mural)
        {
            int ppc = mural.PixelsPerCell;
            var touching = new SortedSet<int>();
            for (int my = piece.Min.Y * ppc; my < (piece.Max.Y + 1) * ppc; my++)
            for (int mx = piece.Min.X * ppc; mx < (piece.Max.X + 1) * ppc; mx++)
            {
                if (mural.Label(mx, my) != piece.IndexInWall)
                    continue;
                foreach (int other in new[] { mural.Label(mx + 1, my), mural.Label(mx - 1, my), mural.Label(mx, my + 1), mural.Label(mx, my - 1) })
                    if (other >= 0 && other != piece.IndexInWall)
                        touching.Add(other);
            }
            var result = new int[touching.Count];
            touching.CopyTo(result);
            return result;
        }

        /// <summary>
        /// A glow along the outline this piece shares with some others (indices in the wall), on both sides of it, laid
        /// out like the piece's texture (same quad): white, with the glow in alpha. Shown while a snap would join them.
        /// </summary>
        public static Texture2D BorderGlow(Piece piece, MuralArt mural, ICollection<int> others)
        {
            int ppc = mural.PixelsPerCell;
            int minX = piece.Min.X - 1, minY = piece.Min.Y - 1;
            int width = (piece.Max.X - piece.Min.X + 3) * ppc, height = (piece.Max.Y - piece.Min.Y + 3) * ppc;
            int originX = minX * ppc, originY = minY * ppc;
            int own = piece.IndexInWall;
            var glow = new float[width * height];
            var stamp = new float[(2 * GlowReachPixels + 1) * (2 * GlowReachPixels + 1)];
            for (int dy = -GlowReachPixels; dy <= GlowReachPixels; dy++)
            for (int dx = -GlowReachPixels; dx <= GlowReachPixels; dx++)
                stamp[(dy + GlowReachPixels) * (2 * GlowReachPixels + 1) + dx + GlowReachPixels] =
                    Mathf.Exp(-(dx * dx + dy * dy) / (2f * GlowSigmaPixels * GlowSigmaPixels));

            bool IsOther(int label) => label >= 0 && label != own && others.Contains(label);
            for (int py = 0; py < height; py++)
            for (int px = 0; px < width; px++)
            {
                int mx = originX + px, my = originY + py;
                int label = mural.Label(mx, my);
                bool border = false;
                if (label == own)
                    border = IsOther(mural.Label(mx + 1, my)) || IsOther(mural.Label(mx - 1, my)) ||
                             IsOther(mural.Label(mx, my + 1)) || IsOther(mural.Label(mx, my - 1));
                else if (IsOther(label))
                    border = mural.Label(mx + 1, my) == own || mural.Label(mx - 1, my) == own ||
                             mural.Label(mx, my + 1) == own || mural.Label(mx, my - 1) == own;
                if (!border)
                    continue;
                for (int dy = -GlowReachPixels; dy <= GlowReachPixels; dy++)
                for (int dx = -GlowReachPixels; dx <= GlowReachPixels; dx++)
                {
                    int x = px + dx, y = py + dy;
                    if (x < 0 || y < 0 || x >= width || y >= height)
                        continue;
                    int i = y * width + x;
                    glow[i] = Mathf.Max(glow[i], stamp[(dy + GlowReachPixels) * (2 * GlowReachPixels + 1) + dx + GlowReachPixels]);
                }
            }

            var pixels = new Color32[width * height];
            for (int i = 0; i < pixels.Length; i++)
                pixels[i] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(glow[i] * 255f));
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                name = $"Piece {piece.Id} border glow",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }

        /// <summary>This piece's mesh curled as part of a group (see <see cref="Curl"/>). The caller owns the mesh.</summary>
        public Mesh Curled(int pieceId, Curl curl)
        {
            // About 5 mm between grid lines, so the bend near the tips is smooth.
            int nx = Mathf.Clamp(Mathf.CeilToInt(QuadSize.x / 0.005f), 4, 80);
            int ny = Mathf.Clamp(Mathf.CeilToInt(QuadSize.y / 0.005f), 4, 80);
            return Grid(pieceId, "curled", QuadMin, QuadSize, nx, ny, curl);
        }

        /// <summary>A grid over the texture quad, flat or bent by a curl.</summary>
        static Mesh Grid(int id, string kind, Vector2 min, Vector2 size, int nx, int ny, Curl curl)
        {
            var vertices = new Vector3[(nx + 1) * (ny + 1)];
            var uvs = new Vector2[vertices.Length];
            for (int j = 0; j <= ny; j++)
            for (int i = 0; i <= nx; i++)
            {
                var uv = new Vector2((float)i / nx, (float)j / ny);
                Vector2 p = min + Vector2.Scale(uv, size);
                vertices[j * (nx + 1) + i] = curl != null ? curl.Bend(p) : new Vector3(p.x, p.y, 0f);
                uvs[j * (nx + 1) + i] = uv;
            }
            var triangles = new int[nx * ny * 6];
            int k = 0;
            for (int j = 0; j < ny; j++)
            for (int i = 0; i < nx; i++)
            {
                int v00 = j * (nx + 1) + i, v10 = v00 + 1, v01 = v00 + nx + 1, v11 = v01 + 1;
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

    /// <summary>
    /// How a misplaced sticker (a piece or a whole group) curls off the wall: along its principal axis (the long
    /// direction of its cells, from their covariance), with both tips lifting.
    /// <para>
    /// The model: a sticker curls because its face layer and its adhesive shrink by different amounts (humidity, a
    /// poor press), which gives the sheet a built-in curvature, like a bimetal strip (Timoshenko). In the middle the
    /// adhesive holds it flat; toward a tip the adhesion has less area to resist the bending moment, so the sheet
    /// lets go at a peel front and the free flap bends up. At the front the curvature starts at zero and grows as the
    /// adhesive's hold fades, settling into the built-in curvature further out. So along the flap (arc length u, 0 at
    /// the front, Flap at the tip) the angle off the wall is θ(u) = TipAngle·(u / Flap)^1.3: nothing in the middle,
    /// rising from the front, steepest at the tip, where it reaches TipAngle (85°). The flap is the outer FlapShare
    /// (75%) of each half-length, so only the middle quarter stays flat, but never longer than MaxFlap (8 cm): real
    /// curl has a fixed radius, so a long group lifts only its ends.
    /// </para>
    /// </summary>
    public sealed class Curl
    {
        const float TipAngle = 85f * Mathf.Deg2Rad;
        const float Exponent = 1.3f;
        const float FlapShare = 0.75f;
        const float MaxFlap = 0.08f;
        const int Steps = 48;

        readonly Vector2 _center, _axis, _across;
        readonly Side _plus, _minus;

        /// <summary>One end: where the flap starts (along the axis, from the centre) and the bent flap's shape.</summary>
        sealed class Side
        {
            public readonly float Front;
            public readonly float Flap;
            /// <summary>Distance along the axis and lift off the wall at arc lengths 0, Flap/Steps, ... Flap.</summary>
            public readonly float[] Along = new float[Steps + 1], Lift = new float[Steps + 1];

            public Side(float reach)
            {
                Flap = Mathf.Min(reach * FlapShare, MaxFlap);
                Front = reach - Flap;
                float du = Flap / Steps, along = 0f, lift = 0f;
                for (int k = 1; k <= Steps; k++)
                {
                    float theta = Angle((k - 0.5f) * du);
                    along += Mathf.Cos(theta) * du;
                    lift += Mathf.Sin(theta) * du;
                    Along[k] = along;
                    Lift[k] = lift;
                }
            }

            public float Angle(float u) => TipAngle * Mathf.Pow(Mathf.Clamp01(u / Flap), Exponent);

            /// <summary>Where a point at arc length u past the front ends up: along the axis and off the wall.</summary>
            public Vector2 At(float u)
            {
                if (u >= Flap) // past the tip (the transparent margin): carry straight on
                    return new Vector2(Along[Steps] + Mathf.Cos(TipAngle) * (u - Flap), Lift[Steps] + Mathf.Sin(TipAngle) * (u - Flap));
                float k = u / Flap * Steps;
                int i = Mathf.Min(Steps - 1, (int)k);
                float t = k - i;
                return new Vector2(Mathf.Lerp(Along[i], Along[i + 1], t), Mathf.Lerp(Lift[i], Lift[i + 1], t));
            }
        }

        /// <param name="cellCenters">The group's cell centres, in mural meters.</param>
        /// <param name="cellMeters">A cell's size (the tips reach half a cell past the outermost centres).</param>
        public Curl(IReadOnlyList<Vector2> cellCenters, float cellMeters)
        {
            if (cellCenters.Count == 0)
                throw new ArgumentException("A curl needs cells.");
            Vector2 sum = Vector2.zero;
            foreach (Vector2 c in cellCenters)
                sum += c;
            _center = sum / cellCenters.Count;
            float sxx = 0f, syy = 0f, sxy = 0f;
            foreach (Vector2 c in cellCenters)
            {
                Vector2 d = c - _center;
                sxx += d.x * d.x;
                syy += d.y * d.y;
                sxy += d.x * d.y;
            }
            float angle = 0.5f * Mathf.Atan2(2f * sxy, sxx - syy); // the covariance's major axis
            _axis = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            _across = new Vector2(-_axis.y, _axis.x);
            float plus = 0f, minus = 0f;
            foreach (Vector2 c in cellCenters)
            {
                float a = Vector2.Dot(c - _center, _axis);
                plus = Mathf.Max(plus, a);
                minus = Mathf.Max(minus, -a);
            }
            _plus = new Side(plus + 0.5f * cellMeters);
            _minus = new Side(minus + 0.5f * cellMeters);
        }

        /// <summary>Where a flat point (mural meters) goes once curled; lift is toward −z, off the wall.</summary>
        public Vector3 Bend(Vector2 p)
        {
            Vector2 d = p - _center;
            float along = Vector2.Dot(d, _axis), across = Vector2.Dot(d, _across);
            Side side = along >= 0f ? _plus : _minus;
            float distance = Mathf.Abs(along);
            if (distance <= side.Front)
                return new Vector3(p.x, p.y, 0f);
            Vector2 bent = side.At(distance - side.Front);
            float sign = along >= 0f ? 1f : -1f;
            Vector2 flat = _center + _axis * (sign * (side.Front + bent.x)) + _across * across;
            return new Vector3(flat.x, flat.y, -bent.y);
        }
    }
}
