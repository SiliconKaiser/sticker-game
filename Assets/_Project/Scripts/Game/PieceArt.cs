using System;
using System.Collections.Generic;
using System.Linq;
using StickerGame.Core;
using UnityEngine;

namespace StickerGame.Game
{
    /// <summary>
    /// A wall's art, readable: its image and its label map (which piece every pixel belongs to), both a whole number of
    /// pixels per cell, row 0 at the bottom like the cell grid; and every piece's outline (tools/cutter/outlines.py): a
    /// polygon in cells, counter-clockwise seen from the room, and triangles covering it. Neighbours' outlines share
    /// their border's points exactly.
    /// </summary>
    public sealed class MuralArt
    {
        public readonly int PixelsPerCell;
        readonly Color32[] _pixels;
        readonly int[] _labels;
        readonly int _width, _height;
        readonly Vector2[][] _outlines;
        readonly int[][] _triangles;

        public MuralArt(WallSpec wall)
        {
            (_outlines, _triangles) = LoadOutlines(wall);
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

        /// <summary>Every piece's outline and its triangles (tools/cutter/outlines.py).</summary>
        public static (Vector2[][] Outlines, int[][] Triangles) LoadOutlines(WallSpec wall)
        {
            string resource = wall.Art + "-outlines";
            var asset = Resources.Load<TextAsset>(resource);
            if (asset == null)
                throw new InvalidOperationException($"Missing Resources/{resource}.bytes (tools/cutter/outlines.py).");
            using var reader = new System.IO.BinaryReader(new System.IO.MemoryStream(asset.bytes));
            if (new string(reader.ReadChars(4)) != "STKO")
                throw new InvalidOperationException($"Resources/{resource}.bytes isn't an outline file.");
            int count = reader.ReadInt32();
            if (count != wall.PieceCount)
                throw new InvalidOperationException($"{wall.Name}: {count} outlines for {wall.PieceCount} pieces.");
            var outlines = new Vector2[count][];
            var triangles = new int[count][];
            for (int p = 0; p < count; p++)
            {
                int n = reader.ReadInt32();
                outlines[p] = new Vector2[n];
                for (int i = 0; i < n; i++)
                    outlines[p][i] = new Vector2(reader.ReadSingle(), reader.ReadSingle());
                int t = reader.ReadInt32();
                triangles[p] = new int[3 * t];
                for (int i = 0; i < 3 * t; i++)
                    triangles[p][i] = reader.ReadUInt16();
            }
            Resources.UnloadAsset(asset);
            return (outlines, triangles);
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

        public int Width => _width;
        public int Height => _height;
        public bool InBounds(int px, int py) => px >= 0 && py >= 0 && px < _width && py < _height;
        public Color32 Pixel(int px, int py) => _pixels[py * _width + px];
        /// <summary>The piece (index within the wall) a pixel belongs to; −1 off the mural.</summary>
        public int Label(int px, int py) => InBounds(px, py) ? _labels[py * _width + px] : -1;
        /// <summary>A piece's outline (index within the wall), in cells.</summary>
        public Vector2[] Outline(int piece) => _outlines[piece];
        /// <summary>Triangles (outline point indices, counter-clockwise seen from the room) covering a piece's outline.</summary>
        public int[] OutlineTriangles(int piece) => _triangles[piece];
    }

    /// <summary>
    /// A piece's texture and meshes, in mural space (meters, wall cell (0, 0) at the origin, its front, the picture, at
    /// z = 0 facing −z, its back at z = Thickness), so placing a piece is just positioning its group. The piece is a
    /// slab of wood cut along its outline: the mural on the front, wood on the sides and back. Its sides tell the
    /// slab's wood from its front by the mesh's second UV (x = 1 on wood), and Piece.shader draws the wood's grain from
    /// the positions, so the grain runs up the mural. A piece along the band's top or bottom edge also carries its run
    /// of the band's frame (FrameArt): part of the same object everywhere (one mesh, Piece.shader telling the gilt apart
    /// by the second UV; its solid boxes; Covers), so whatever handles the piece handles its frame.
    /// </summary>
    public sealed class PieceArt
    {
        public const float Thickness = Room.PieceThickness;
        /// <summary>Where the side's facets turn less than this (degrees), the side is shaded smooth.</summary>
        const float SmoothSideDegrees = 40f;
        /// <summary>A snap's shared-border glow: a Gaussian falloff (in label-map pixels, 2 mm each) to either side.</summary>
        const float GlowSigmaPixels = 1.9f;
        const int GlowReachPixels = 6;
        /// <summary>
        /// The texture's alpha is the distance to the piece's outline, up to this far (m): Piece.shader draws the seam
        /// between pieces from it (a finished section's seamless picture covers them).
        /// </summary>
        public const float SeamReach = 0.003f;

        /// <summary>The mural around the piece, a cell's margin all round; its outline cuts it.</summary>
        public readonly Texture2D Texture;
        /// <summary>The slab: front, sides and back, and its runs of frame, if any.</summary>
        public readonly Mesh Solid;
        /// <summary>A quad over the texture, on the front (the snap's border glow).</summary>
        public readonly Mesh Flat;
        /// <summary>The texture quad's lower-left corner and size, in mural meters.</summary>
        public readonly Vector2 QuadMin;
        public readonly Vector2 QuadSize;
        /// <summary>
        /// The solid it is, as boxes in mural meters (its colliders): its cells exactly, PieceArt.Thickness deep, then
        /// its runs of frame.
        /// </summary>
        public readonly Bounds[] Boxes;
        readonly int _frameBoxes;
        /// <summary>The last of the Boxes: its runs of frame.</summary>
        public IEnumerable<Bounds> FrameBoxes => Boxes.Skip(Boxes.Length - _frameBoxes);
        readonly bool[] _own;
        readonly int _pixelWidth, _pixelHeight;

        PieceArt(Texture2D texture, bool[] own, Vector2 quadMin, Vector2 quadSize, Bounds[] boxes, int frameBoxes, Mesh solid, Mesh flat)
        {
            _frameBoxes = frameBoxes;
            Texture = texture;
            _own = own;
            _pixelWidth = texture.width;
            _pixelHeight = texture.height;
            QuadMin = quadMin;
            QuadSize = quadSize;
            Boxes = boxes;
            Solid = solid;
            Flat = flat;
        }

        /// <summary>
        /// Whether a point in mural meters (on or a hair outside its surface, e.g. a ray's hit) is on the piece: over its
        /// own label-map pixels (its cell boxes are a little coarser than its outline), or on its frame.
        /// </summary>
        public bool Covers(Vector3 muralMeters)
        {
            foreach (Bounds box in FrameBoxes)
            {
                Bounds near = box;
                near.Expand(0.002f);
                if (near.Contains(muralMeters))
                    return true;
            }
            int px = Mathf.FloorToInt((muralMeters.x - QuadMin.x) / QuadSize.x * _pixelWidth);
            int py = Mathf.FloorToInt((muralMeters.y - QuadMin.y) / QuadSize.y * _pixelHeight);
            return px >= 0 && py >= 0 && px < _pixelWidth && py < _pixelHeight && _own[py * _pixelWidth + px];
        }

        /// <summary>
        /// <paramref name="stripOffset"/>: where the piece's wall starts along the strip (m); <paramref name="mitreStart"/>
        /// and <paramref name="mitreEnd"/>: whether the strip turns a corner at the wall's start and end (FrameArt).
        /// </summary>
        public static PieceArt Build(Piece piece, MuralArt mural, float cellMeters, FrameArt frame, float stripOffset,
            bool mitreStart, bool mitreEnd)
        {
            int ppc = mural.PixelsPerCell;
            int minX = piece.Min.X - 1, minY = piece.Min.Y - 1;
            int cellsWide = piece.Max.X - piece.Min.X + 3, cellsHigh = piece.Max.Y - piece.Min.Y + 3;
            int width = cellsWide * ppc, height = cellsHigh * ppc;
            int originX = minX * ppc, originY = minY * ppc;
            var pixels = new Color32[width * height];
            var own = new bool[width * height];
            for (int py = 0; py < height; py++)
            for (int px = 0; px < width; px++)
            {
                // The margin past the mural's edge repeats its edge pixels, so the front's edge never samples black.
                int mx = Mathf.Clamp(originX + px, 0, mural.Width - 1), my = Mathf.Clamp(originY + py, 0, mural.Height - 1);
                int i = py * width + px;
                pixels[i] = mural.Pixel(mx, my);
                own[i] = mural.Label(originX + px, originY + py) == piece.IndexInWall;
            }
            var quadMin = new Vector2(minX, minY) * cellMeters;
            var quadSize = new Vector2(cellsWide, cellsHigh) * cellMeters;
            Vector2[] outline = mural.Outline(piece.IndexInWall);
            var points = new Vector2[outline.Length];
            for (int i = 0; i < points.Length; i++)
                points[i] = outline[i] * cellMeters;
            WriteSeamDistance(pixels, width, height, quadMin, quadSize, points);
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, true)
            {
                name = $"Piece {piece.Id}",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 4
            };
            texture.SetPixels32(pixels);
            texture.Apply(true, true);

            int wallWidth = mural.Width / ppc, wallHeight = mural.Height / ppc;
            List<FrameArt.Run> runs = FrameArt.Runs(outline, wallWidth, wallHeight, cellMeters, mitreStart, mitreEnd);
            float Edge(FrameArt.Run run) => run.Top ? wallHeight * cellMeters : 0f;
            Mesh solid = Slab(piece.Id, points, mural.OutlineTriangles(piece.IndexInWall), quadMin, quadSize,
                (vertices, normals, tangents, uvs, surface, indices) =>
                {
                    foreach (FrameArt.Run run in runs)
                        frame.AddRun(run, Edge(run), stripOffset, vertices, normals, tangents, uvs, surface, indices);
                });
            var boxes = new List<Bounds>();
            foreach (Rect box in CellBoxes(piece, cellMeters))
                boxes.Add(new Bounds(new Vector3(box.center.x, box.center.y, Thickness / 2f), new Vector3(box.width, box.height, Thickness)));
            foreach (FrameArt.Run run in runs)
                boxes.Add(frame.Box(run, Edge(run)));
            return new PieceArt(texture, own, quadMin, quadSize, boxes.ToArray(), runs.Count, solid,
                Quad($"Piece {piece.Id} front quad", quadMin, quadSize));
        }

        /// <summary>
        /// The slab: the outline's triangles as the front (z = 0, facing −z) and the back (z = Thickness), and its sides
        /// between them, smooth where the outline bends gently; and whatever <paramref name="addFrame"/> adds (its runs of
        /// frame).
        /// </summary>
        static Mesh Slab(int id, Vector2[] points, int[] triangles, Vector2 quadMin, Vector2 quadSize, FrameAdder addFrame)
        {
            int n = points.Length;
            var vertices = new List<Vector3>(6 * n);
            var normals = new List<Vector3>(6 * n);
            var uvs = new List<Vector2>(6 * n);
            var surface = new List<Vector2>(6 * n); // x: 0 front, 1 wood
            var indices = new List<int>(3 * triangles.Length + 6 * n);
            Vector2 Uv(Vector2 p) => new Vector2((p.x - quadMin.x) / quadSize.x, (p.y - quadMin.y) / quadSize.y);
            void Add(Vector2 p, float z, Vector3 normal, float wood)
            {
                vertices.Add(new Vector3(p.x, p.y, z));
                normals.Add(normal);
                uvs.Add(Uv(p));
                surface.Add(new Vector2(wood, 0f));
            }

            // Unity's front faces wind clockwise as seen; the outline's triangles are counter-clockwise seen from −z.
            foreach (Vector2 p in points)
                Add(p, 0f, Vector3.back, 0f);
            for (int t = 0; t < triangles.Length; t += 3)
                indices.AddRange(new[] { triangles[t], triangles[t + 2], triangles[t + 1] });
            foreach (Vector2 p in points)
                Add(p, Thickness, Vector3.forward, 1f);
            for (int t = 0; t < triangles.Length; t += 3)
                indices.AddRange(new[] { n + triangles[t], n + triangles[t + 1], n + triangles[t + 2] });

            // The sides: the outline runs counter-clockwise, so each edge's outward normal is to its right.
            var edgeNormals = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                Vector2 d = points[(i + 1) % n] - points[i];
                edgeNormals[i] = new Vector3(d.y, -d.x, 0f).normalized;
            }
            float smooth = Mathf.Cos(SmoothSideDegrees * Mathf.Deg2Rad);
            Vector3 Corner(int edge, int other) => Vector3.Dot(edgeNormals[edge], edgeNormals[other]) >= smooth
                ? (edgeNormals[edge] + edgeNormals[other]).normalized
                : edgeNormals[edge];
            for (int i = 0; i < n; i++)
            {
                Vector2 a = points[i], b = points[(i + 1) % n];
                Vector3 na = Corner(i, (i + n - 1) % n), nb = Corner(i, (i + 1) % n);
                int k = vertices.Count;
                Add(a, 0f, na, 1f);
                Add(b, 0f, nb, 1f);
                Add(b, Thickness, nb, 1f);
                Add(a, Thickness, na, 1f);
                indices.AddRange(new[] { k, k + 1, k + 2, k, k + 2, k + 3 });
            }

            var tangents = new List<Vector4>(vertices.Count);
            for (int i = 0; i < vertices.Count; i++)
                tangents.Add(new Vector4(1f, 0f, 0f, 1f));
            addFrame(vertices, normals, tangents, uvs, surface, indices);

            var mesh = new Mesh { name = $"Piece {id} slab" };
            if (vertices.Count > 65535)
                mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetTangents(tangents);
            mesh.SetUVs(0, uvs);
            mesh.SetUVs(1, surface);
            mesh.SetTriangles(indices, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// Sets each pixel's alpha to its centre's distance to the outline, SeamReach as 255: per edge, only the pixels
        /// within reach of it are visited.
        /// </summary>
        static void WriteSeamDistance(Color32[] pixels, int width, int height, Vector2 quadMin, Vector2 quadSize, Vector2[] points)
        {
            var nearest = new float[pixels.Length];
            for (int i = 0; i < nearest.Length; i++)
                nearest[i] = SeamReach;
            Vector2 pixel = new Vector2(quadSize.x / width, quadSize.y / height);
            for (int e = 0; e < points.Length; e++)
            {
                Vector2 a = points[e], b = points[(e + 1) % points.Length];
                int x0 = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(a.x, b.x) - SeamReach - quadMin.x) / pixel.x));
                int x1 = Mathf.Min(width - 1, Mathf.CeilToInt((Mathf.Max(a.x, b.x) + SeamReach - quadMin.x) / pixel.x));
                int y0 = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(a.y, b.y) - SeamReach - quadMin.y) / pixel.y));
                int y1 = Mathf.Min(height - 1, Mathf.CeilToInt((Mathf.Max(a.y, b.y) + SeamReach - quadMin.y) / pixel.y));
                Vector2 ab = b - a;
                float length2 = Mathf.Max(ab.sqrMagnitude, 1e-12f);
                for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    var p = new Vector2(quadMin.x + (x + 0.5f) * pixel.x, quadMin.y + (y + 0.5f) * pixel.y);
                    float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / length2);
                    float d = (p - (a + t * ab)).magnitude;
                    int i = y * width + x;
                    if (d < nearest[i])
                        nearest[i] = d;
                }
            }
            for (int i = 0; i < pixels.Length; i++)
                pixels[i].a = (byte)Mathf.RoundToInt(nearest[i] / SeamReach * 255f);
        }

        delegate void FrameAdder(List<Vector3> vertices, List<Vector3> normals, List<Vector4> tangents, List<Vector2> uvs,
            List<Vector2> surface, List<int> indices);

        /// <summary>The piece's cells as few rectangles: runs along each row, merged with the same runs above.</summary>
        static Rect[] CellBoxes(Piece piece, float cellMeters)
        {
            var cells = new HashSet<(int, int)>();
            foreach (Int2 c in piece.Cells)
                cells.Add((c.X, c.Y));
            var open = new Dictionary<(int x0, int x1), (int y0, int y1)>();
            var boxes = new List<Rect>();
            void Close((int x0, int x1) run, (int y0, int y1) rows) =>
                boxes.Add(Rect.MinMaxRect(run.x0 * cellMeters, rows.y0 * cellMeters, run.x1 * cellMeters, rows.y1 * cellMeters));
            for (int y = piece.Min.Y; y <= piece.Max.Y + 1; y++)
            {
                var runs = new List<(int, int)>();
                for (int x = piece.Min.X; x <= piece.Max.X; x++)
                {
                    if (!cells.Contains((x, y)))
                        continue;
                    int x0 = x;
                    while (cells.Contains((x + 1, y)))
                        x++;
                    runs.Add((x0, x + 1));
                }
                foreach (var run in new List<(int, int)>(open.Keys))
                    if (!runs.Contains(run))
                    {
                        Close(run, open[run]);
                        open.Remove(run);
                    }
                foreach (var run in runs)
                    open[run] = open.TryGetValue(run, out var rows) ? (rows.y0, y + 1) : (y, y + 1);
            }
            if (open.Count > 0)
                throw new InvalidOperationException($"Piece {piece.Id}'s boxes didn't close.");
            return boxes.ToArray();
        }

        /// <summary>A quad over the texture, on the front (z = 0, facing −z).</summary>
        static Mesh Quad(string name, Vector2 min, Vector2 size)
        {
            var mesh = new Mesh { name = name };
            mesh.vertices = new[]
            {
                new Vector3(min.x, min.y, 0f), new Vector3(min.x + size.x, min.y, 0f),
                new Vector3(min.x, min.y + size.y, 0f), new Vector3(min.x + size.x, min.y + size.y, 0f)
            };
            mesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.up, Vector2.one };
            mesh.triangles = new[] { 0, 2, 3, 0, 3, 1 };
            mesh.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
            mesh.RecalculateBounds();
            return mesh;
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
    }
}
