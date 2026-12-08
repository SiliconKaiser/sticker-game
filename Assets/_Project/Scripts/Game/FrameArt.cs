using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace StickerGame.Game
{
    /// <summary>
    /// The band's gilt frame, carried by the pieces along the band's top and bottom edges: each such piece holds the run
    /// of frame along its own stretch of the edge, so the frame is whole once they're all in place. A straight run of
    /// Poly Haven's Ornate Mirror 01 (CC0), made into a moulding that repeats seamlessly by tools/frame/strip.py
    /// (Resources/Frame): its profile, and strip textures (colour, tangent-space normal, occlusion/roughness/metallic)
    /// that repeat every TileLength along it. A run's texture is placed by its position along the whole strip, so
    /// neighbouring runs continue each other's rope; where the strip turns a corner, runs end in a 45° mitre.
    /// </summary>
    public sealed class FrameArt
    {
        /// <summary>The mesh's second UV, x: what a vertex is (see Piece.shader).</summary>
        public const float FrameSurface = 2f;

        /// <summary>Along the strip, the textures repeat this often (m).</summary>
        public readonly float TileLength;
        /// <summary>How far the frame reaches out from the band's edge, and out from the wall (m).</summary>
        public readonly float Width, Depth;

        readonly Segment[] _segments;
        readonly Vector2[] _cap;
        readonly float[] _capU;
        readonly int[] _capTriangles;

        /// <summary>One straight piece of the profile: c out from the band's edge, h out from the wall (m).</summary>
        readonly struct Segment
        {
            public readonly Vector2 A, B, NormalA, NormalB;
            public readonly float UA, UB;

            public Segment(Vector2 a, Vector2 b, Vector2 na, Vector2 nb, float ua, float ub)
            {
                A = a;
                B = b;
                NormalA = na.normalized;
                NormalB = nb.normalized;
                UA = ua;
                UB = ub;
            }
        }

        FrameArt(float tileLength, Segment[] segments, Vector2[] cap, int[] capTriangles)
        {
            TileLength = tileLength;
            _segments = segments;
            _cap = cap;
            _capTriangles = capTriangles;
            foreach (Vector2 p in cap)
            {
                Width = Mathf.Max(Width, p.x);
                Depth = Mathf.Max(Depth, p.y);
            }
            // The cap's points take the texture of the profile point they sit on.
            _capU = new float[cap.Length];
            for (int i = 0; i < cap.Length; i++)
            {
                float best = float.MaxValue;
                foreach (Segment s in segments)
                foreach ((Vector2 p, float u) in new[] { (s.A, s.UA), (s.B, s.UB) })
                {
                    float d = (p - cap[i]).sqrMagnitude;
                    if (d < best)
                    {
                        best = d;
                        _capU[i] = u;
                    }
                }
            }
        }

        /// <summary>Loads the profile and sets the textures for Piece.shader (global: every piece uses them).</summary>
        public static FrameArt Load()
        {
            var asset = Resources.Load<TextAsset>("Frame/frame-profile");
            if (asset == null)
                throw new InvalidOperationException("Missing Resources/Frame/frame-profile.bytes (tools/frame/strip.py).");
            using var reader = new BinaryReader(new MemoryStream(asset.bytes));
            if (new string(reader.ReadChars(4)) != "STKF")
                throw new InvalidOperationException("Resources/Frame/frame-profile.bytes isn't a frame profile.");
            float tile = reader.ReadSingle();
            reader.ReadSingle(); // the model's scale (for reference)
            Vector2 Read() => new Vector2(reader.ReadSingle(), reader.ReadSingle());
            var segments = new Segment[reader.ReadInt32()];
            for (int i = 0; i < segments.Length; i++)
            {
                Vector2 a = Read(), b = Read(), na = Read(), nb = Read();
                segments[i] = new Segment(a, b, na, nb, reader.ReadSingle(), reader.ReadSingle());
            }
            var cap = new Vector2[reader.ReadInt32()];
            for (int i = 0; i < cap.Length; i++)
                cap[i] = Read();
            var triangles = new int[3 * reader.ReadInt32()];
            for (int i = 0; i < triangles.Length; i++)
                triangles[i] = reader.ReadUInt16();
            Resources.UnloadAsset(asset);

            Shader.SetGlobalTexture("_FrameColor", LoadTexture("frame-color", false));
            Shader.SetGlobalTexture("_FrameNormal", LoadTexture("frame-normal", true));
            Shader.SetGlobalTexture("_FrameArm", LoadTexture("frame-arm", true));
            var frame = new FrameArt(tile, segments, cap, triangles);
            if (frame.Width > Room.FrameWidth)
                throw new InvalidOperationException($"The frame is {frame.Width:F3} m wide; the room keeps {Room.FrameWidth} m free for it.");
            return frame;
        }

        static Texture2D LoadTexture(string name, bool linear)
        {
            var bytes = Resources.Load<TextAsset>("Frame/" + name);
            if (bytes == null)
                throw new InvalidOperationException($"Missing Resources/Frame/{name}.bytes (tools/frame/strip.py).");
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear) { name = "Frame " + name };
            if (!texture.LoadImage(bytes.bytes))
                throw new InvalidOperationException($"Resources/Frame/{name}.bytes is not a PNG.");
            Resources.UnloadAsset(bytes);
            texture.wrapModeU = TextureWrapMode.Clamp;
            texture.wrapModeV = TextureWrapMode.Repeat;
            texture.filterMode = FilterMode.Trilinear;
            texture.anisoLevel = 8;
            texture.Apply(true, true);
            return texture;
        }

        /// <summary>A stretch of a band edge a piece's outline runs along, in mural metres.</summary>
        public readonly struct Run
        {
            public readonly float X0, X1;
            public readonly bool Top;
            /// <summary>Whether the run ends in a mitre at that end (the strip turns a corner there).</summary>
            public readonly bool MitreStart, MitreEnd;

            public Run(float x0, float x1, bool top, bool mitreStart, bool mitreEnd)
            {
                X0 = x0;
                X1 = x1;
                Top = top;
                MitreStart = mitreStart;
                MitreEnd = mitreEnd;
            }
        }

        /// <summary>
        /// The runs of band edge along a piece's outline (in cells, as MuralArt gives it): the outline's edges lying on
        /// the band's bottom (y = 0) or top (y = wall height), joined where they meet. Neighbours' outlines share their
        /// points exactly, so their runs meet exactly too.
        /// </summary>
        public static List<Run> Runs(Vector2[] outline, int wallWidth, int wallHeight, float cellMeters, bool mitreStart, bool mitreEnd)
        {
            const float eps = 1e-4f;
            var spans = new List<(float x0, float x1, bool top)>();
            for (int i = 0; i < outline.Length; i++)
            {
                Vector2 a = outline[i], b = outline[(i + 1) % outline.Length];
                foreach (bool top in new[] { false, true })
                {
                    float y = top ? wallHeight : 0f;
                    if (Mathf.Abs(a.y - y) < eps && Mathf.Abs(b.y - y) < eps && Mathf.Abs(a.x - b.x) > eps)
                        spans.Add((Mathf.Min(a.x, b.x), Mathf.Max(a.x, b.x), top));
                }
            }
            spans.Sort((p, q) => p.top != q.top ? p.top.CompareTo(q.top) : p.x0.CompareTo(q.x0));
            var runs = new List<Run>();
            for (int i = 0; i < spans.Count; i++)
            {
                (float x0, float x1, bool top) = spans[i];
                while (i + 1 < spans.Count && spans[i + 1].top == top && spans[i + 1].x0 <= x1 + eps)
                    x1 = Mathf.Max(x1, spans[++i].x1);
                runs.Add(new Run(x0 * cellMeters, x1 * cellMeters, top,
                    mitreStart && x0 < eps, mitreEnd && x1 > wallWidth - eps));
            }
            return runs;
        }

        /// <summary>
        /// Adds a run of frame to a piece's mesh lists (mural space: the band's edge at y = edge, the wall at
        /// z = PieceArt.Thickness, the room toward −z), as triangles into <paramref name="indices"/>. The texture runs
        /// on from <paramref name="stripOffset"/> (the wall's start along the strip, m).
        /// </summary>
        public void AddRun(Run run, float edge, float stripOffset, List<Vector3> vertices, List<Vector3> normals,
            List<Vector4> tangents, List<Vector2> uvs, List<Vector2> surface, List<int> indices)
        {
            const float wall = PieceArt.Thickness, corner = Room.PieceThickness;
            bool top = run.Top;
            // At a corner the next wall's surface is the corner rail's width past the picture's end: the mitre bisects
            // the two walls from there.
            float Start(float h) => run.MitreStart ? run.X0 + h - corner : run.X0;
            float End(float h) => run.MitreEnd ? run.X1 + corner - h : run.X1;
            Vector3 Position(float x, Vector2 p) => new Vector3(x, top ? edge + p.x : edge - p.x, wall - p.y);
            Vector3 Direction(Vector2 d) => new Vector3(0f, top ? d.x : -d.x, -d.y);
            float V(float x) => (stripOffset + x) / TileLength;

            void Add(Vector3 position, Vector3 normal, Vector4 tangent, Vector2 uv, bool flat)
            {
                vertices.Add(position);
                normals.Add(normal);
                tangents.Add(tangent);
                uvs.Add(uv);
                surface.Add(new Vector2(FrameSurface, flat ? 1f : 0f));
            }
            Vector4 Tangent(Vector3 normal, Vector3 along)
            {
                // The normal map's x runs along the profile, its y along the strip (+x).
                float w = Vector3.Dot(Vector3.Cross(normal, along), Vector3.right) >= 0f ? 1f : -1f;
                return new Vector4(along.x, along.y, along.z, w);
            }
            void Quad(int k, Vector3 facing)
            {
                Vector3 a = vertices[k], b = vertices[k + 1], c = vertices[k + 2];
                if (Vector3.Dot(Vector3.Cross(b - a, c - a), facing) >= 0f)
                    indices.AddRange(new[] { k, k + 1, k + 2, k, k + 2, k + 3 });
                else
                    indices.AddRange(new[] { k, k + 2, k + 1, k, k + 3, k + 2 });
            }

            // The profile, swept along the run.
            foreach (Segment s in _segments)
            {
                if ((s.B - s.A).sqrMagnitude < 1e-12f)
                    continue;
                Vector3 along = Direction(s.B - s.A).normalized;
                Vector3 na = Direction(s.NormalA).normalized, nb = Direction(s.NormalB).normalized;
                int k = vertices.Count;
                float xa0 = Start(s.A.y), xa1 = End(s.A.y), xb0 = Start(s.B.y), xb1 = End(s.B.y);
                Add(Position(xa0, s.A), na, Tangent(na, along), new Vector2(s.UA, V(xa0)), false);
                Add(Position(xa1, s.A), na, Tangent(na, along), new Vector2(s.UA, V(xa1)), false);
                Add(Position(xb1, s.B), nb, Tangent(nb, along), new Vector2(s.UB, V(xb1)), false);
                Add(Position(xb0, s.B), nb, Tangent(nb, along), new Vector2(s.UB, V(xb0)), false);
                Quad(k, na + nb);
            }

            // Its back, against the wall: from the last profile point (the inner edge) to the first (the outer edge).
            {
                Vector2 inner = _segments[_segments.Length - 1].B, outer = _segments[0].A;
                var back = new Vector3(0f, 0f, 1f);
                Vector4 t = Tangent(back, Direction(outer - inner).normalized);
                int k = vertices.Count;
                float u = _segments[0].UA;
                Add(Position(Start(inner.y), inner), back, t, new Vector2(u, V(run.X0)), true);
                Add(Position(End(inner.y), inner), back, t, new Vector2(u, V(run.X1)), true);
                Add(Position(End(outer.y), outer), back, t, new Vector2(u, V(run.X1)), true);
                Add(Position(Start(outer.y), outer), back, t, new Vector2(u, V(run.X0)), true);
                Quad(k, back);
            }

            // The ends: the profile's outline, flat (or mitred).
            foreach (bool start in new[] { true, false })
            {
                var points = new Vector3[_cap.Length];
                for (int i = 0; i < _cap.Length; i++)
                    points[i] = Position(start ? Start(_cap[i].y) : End(_cap[i].y), _cap[i]);
                Vector3 normal = Vector3.zero;
                for (int t = 0; t < _capTriangles.Length; t += 3)
                    normal += Vector3.Cross(points[_capTriangles[t + 1]] - points[_capTriangles[t]], points[_capTriangles[t + 2]] - points[_capTriangles[t]]);
                normal = normal.normalized;
                if ((normal.x < 0f) != start)
                    normal = -normal;
                Vector4 tangent = Tangent(normal, Vector3.Cross(normal, Vector3.right).normalized);
                int k = vertices.Count;
                for (int i = 0; i < _cap.Length; i++)
                    Add(points[i], normal, tangent, new Vector2(_capU[i], V(points[i].x)), true);
                for (int t = 0; t < _capTriangles.Length; t += 3)
                {
                    int a = k + _capTriangles[t], b = k + _capTriangles[t + 1], c = k + _capTriangles[t + 2];
                    if (Vector3.Dot(Vector3.Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]), normal) >= 0f)
                        indices.AddRange(new[] { a, b, c });
                    else
                        indices.AddRange(new[] { a, c, b });
                }
            }
        }

        /// <summary>A box round a run (mural metres): its collider.</summary>
        public Bounds Box(Run run, float edge)
        {
            const float wall = PieceArt.Thickness;
            float y0 = run.Top ? edge : edge - Width, y1 = run.Top ? edge + Width : edge;
            var min = new Vector3(run.X0, y0, wall - Depth);
            var max = new Vector3(run.X1, y1, wall);
            var bounds = new Bounds();
            bounds.SetMinMax(min, max);
            return bounds;
        }
    }
}
