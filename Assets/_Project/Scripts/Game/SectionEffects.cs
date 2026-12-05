using System;
using System.Collections.Generic;
using System.Linq;
using StickerGame.Core;
using UnityEngine;

namespace StickerGame.Game
{
    /// <summary>
    /// Turns a finished section into one seamless picture. Per wall the section touches, an overlay (the section's art,
    /// cut along its outline, no seams) sits just in front of the pieces; a ragged golden front sweeps it in from the
    /// section's middle while sparkles rise where the front passes. When the sweep is done the pieces underneath are
    /// hidden and the section glows once.
    /// </summary>
    public sealed class SectionReveal : MonoBehaviour
    {
        const float Duration = 2.6f;
        /// <summary>In front of correct pieces (0.8 mm), behind misplaced ones (1.5 mm).</summary>
        const float Lift = 0.0011f;
        /// <summary>How far the shader's noise can push the front back (Sticker.shader, RevealAt), plus a margin.</summary>
        const float NoiseReach = 0.14f;
        const int SparkleCount = 600;

        readonly List<Material> _materials = new List<Material>();
        readonly List<GameObject> _overlays = new List<GameObject>();
        readonly List<(Vector3 Position, Vector3 Out, float At)> _points = new List<(Vector3, Vector3, float)>();
        ParticleSystem _sparkles;
        Action<IReadOnlyList<Material>> _done;
        float _reach, _started;
        int _next;

        /// <param name="done">Called with the overlays' materials once the section is fully shown.</param>
        public static SectionReveal Begin(int section, Session session, MuralArt[] murals, Room room, float cell,
            ParticleSystem sparkles, Action<IReadOnlyList<Material>> done)
        {
            var reveal = new GameObject($"Section {session.Sections[section].Name} reveal").AddComponent<SectionReveal>();
            reveal._sparkles = sparkles;
            reveal._done = done;
            reveal._started = Time.time;
            reveal.Build(section, session, murals, room, cell);
            return reveal;
        }

        void Build(int section, Session session, MuralArt[] murals, Room room, float cell)
        {
            var stripStart = new int[session.Walls.Count];
            for (int w = 1; w < stripStart.Length; w++)
                stripStart[w] = stripStart[w - 1] + session.Walls[w - 1].Width;
            List<Piece> pieces = session.Pieces.Where(p => p.Section == section).ToList();

            // The middle of the section's extent along the strip, in strip cells.
            float minX = pieces.Min(p => stripStart[p.HomeWall] + p.Min.X), maxX = pieces.Max(p => stripStart[p.HomeWall] + p.Max.X + 1);
            float minY = pieces.Min(p => p.Min.Y), maxY = pieces.Max(p => p.Max.Y + 1);
            var centre = new Vector2((minX + maxX) / 2f, (minY + maxY) / 2f);
            float StripMetres(int wall, float x, float y) =>
                Vector2.Distance(new Vector2(stripStart[wall] + x, y), centre) * cell;

            foreach (IGrouping<int, Piece> wallPieces in pieces.GroupBy(p => p.HomeWall))
            {
                int w = wallPieces.Key;
                WallSpec wall = session.Walls[w];
                int x0 = Math.Max(0, wallPieces.Min(p => p.Min.X) - 1), x1 = Math.Min(wall.Width, wallPieces.Max(p => p.Max.X) + 2);
                int y0 = Math.Max(0, wallPieces.Min(p => p.Min.Y) - 1), y1 = Math.Min(wall.Height, wallPieces.Max(p => p.Max.Y) + 2);
                var inSection = new bool[wall.PieceCount];
                foreach (Piece piece in wallPieces)
                    inSection[piece.IndexInWall] = true;

                Texture2D texture = OverlayTexture(murals[w], inSection, x0, y0, x1, y1, session.Sections[section].Name);
                Material material = Materials.Sticker(texture, session.Sections[section].Texture);
                var size = new Vector2(x1 - x0, y1 - y0);
                Vector2 centreUv = (new Vector2(centre.x - stripStart[w], centre.y) - new Vector2(x0, y0)) / size;
                material.SetVector("_RevealCenter", new Vector4(centreUv.x, centreUv.y, size.x * cell, size.y * cell));
                material.SetFloat("_Reveal", 0f);
                _materials.Add(material);

                var overlay = new GameObject($"Section overlay {session.Sections[section].Name} ({wall.Name})");
                _overlays.Add(overlay);
                overlay.transform.SetParent(room.WallFrames[w], false);
                overlay.AddComponent<MeshFilter>().sharedMesh = Quad(new Vector2(x0, y0) * cell, size * cell);
                var renderer = overlay.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

                foreach (Piece piece in wallPieces)
                foreach (Int2 c in piece.Cells)
                    _reach = Mathf.Max(_reach, StripMetres(w, c.X + 0.5f, c.Y + 0.5f));
            }
            _reach += NoiseReach;

            // Sparkles at random spots of the section, in the order the front reaches them.
            Int2[] cells = pieces.SelectMany(p => p.Cells.Select(c => c)).ToArray();
            int[] wallOf = pieces.SelectMany(p => p.Cells.Select(_ => p.HomeWall)).ToArray();
            for (int i = 0; i < SparkleCount; i++)
            {
                int k = UnityEngine.Random.Range(0, cells.Length);
                float x = cells[k].X + UnityEngine.Random.value, y = cells[k].Y + UnityEngine.Random.value;
                Transform frame = room.WallFrames[wallOf[k]];
                _points.Add((frame.TransformPoint(x * cell, y * cell, -0.01f), -frame.forward,
                    StripMetres(wallOf[k], x, y) + UnityEngine.Random.value * NoiseReach * 0.8f));
            }
            _points.Sort((a, b) => a.At.CompareTo(b.At));
        }

        void Update()
        {
            float t = Mathf.Clamp01((Time.time - _started) / Duration);
            float front = _reach * (1f - (1f - t) * (1f - t));
            foreach (Material material in _materials)
                material.SetFloat("_Reveal", t < 1f ? front : 1000f);

            for (; _next < _points.Count && _points[_next].At <= front; _next++)
            {
                (Vector3 position, Vector3 outward, float _) = _points[_next];
                bool gold = UnityEngine.Random.value < 0.6f;
                _sparkles.Emit(new ParticleSystem.EmitParams
                {
                    position = position,
                    velocity = outward * UnityEngine.Random.Range(0.03f, 0.12f) + UnityEngine.Random.insideUnitSphere * 0.04f,
                    startSize = UnityEngine.Random.Range(0.03f, 0.08f),
                    startLifetime = UnityEngine.Random.Range(0.7f, 1.6f),
                    startColor = gold ? new Color(1f, 0.82f, 0.35f) : new Color(0.85f, 0.95f, 1f),
                    rotation = UnityEngine.Random.Range(0f, 360f),
                    applyShapeToPosition = false
                }, 1);
            }

            if (t >= 1f)
            {
                _done(_materials);
                enabled = false;
            }
        }

        /// <summary>Takes the section's seamless picture off the wall again (resetting the room).</summary>
        public void Remove()
        {
            foreach (GameObject overlay in _overlays)
            {
                overlay.SetActive(false);
                Destroy(overlay.GetComponent<MeshFilter>().sharedMesh);
                Destroy(overlay);
            }
            foreach (Material material in _materials)
            {
                Destroy(material.GetTexture("_BaseMap"));
                Destroy(material);
            }
            Destroy(gameObject);
        }

        static Texture2D OverlayTexture(MuralArt mural, bool[] inSection, int x0, int y0, int x1, int y1, string name)
        {
            int ppc = mural.PixelsPerCell;
            int width = (x1 - x0) * ppc, height = (y1 - y0) * ppc;
            var pixels = new Color32[width * height];
            for (int py = 0; py < height; py++)
            for (int px = 0; px < width; px++)
            {
                int mx = x0 * ppc + px, my = y0 * ppc + py;
                Color32 color = mural.Pixel(mx, my);
                int label = mural.Label(mx, my);
                color.a = (byte)(label >= 0 && inSection[label] ? 255 : 0);
                pixels[py * width + px] = color;
            }
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, true)
            {
                name = $"Section {name}",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 4
            };
            texture.SetPixels32(pixels);
            texture.Apply(true, true);
            return texture;
        }

        /// <summary>A flat quad in wall-frame space, facing into the room (−z), Lift in front of the wall.</summary>
        static Mesh Quad(Vector2 min, Vector2 size)
        {
            var mesh = new Mesh { name = "Section overlay" };
            mesh.vertices = new[]
            {
                new Vector3(min.x, min.y, -Lift), new Vector3(min.x + size.x, min.y, -Lift),
                new Vector3(min.x, min.y + size.y, -Lift), new Vector3(min.x + size.x, min.y + size.y, -Lift)
            };
            mesh.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) };
            // Clockwise as seen from −z, like the pieces.
            mesh.triangles = new[] { 0, 2, 3, 0, 3, 1 };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }

    /// <summary>One particle system for every section's sparkles: star-shaped glints that rise, twinkle and fade.</summary>
    public static class Sparkles
    {
        public static ParticleSystem Create()
        {
            var go = new GameObject("Sparkles");
            var system = go.AddComponent<ParticleSystem>();
            system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            ParticleSystem.MainModule main = system.main;
            main.loop = true;
            main.playOnAwake = false;
            main.maxParticles = 4000;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.gravityModifier = -0.015f;
            ParticleSystem.EmissionModule emission = system.emission;
            emission.enabled = false;
            ParticleSystem.ShapeModule shape = system.shape;
            shape.enabled = false;

            ParticleSystem.SizeOverLifetimeModule size = system.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f,
                new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(0.15f, 1f), new Keyframe(0.45f, 0.55f),
                    new Keyframe(0.7f, 0.9f), new Keyframe(1f, 0f)));
            ParticleSystem.ColorOverLifetimeModule color = system.colorOverLifetime;
            color.enabled = true;
            var fade = new Gradient();
            fade.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.6f), new GradientAlphaKey(0f, 1f) });
            color.color = fade;
            ParticleSystem.RotationOverLifetimeModule spin = system.rotationOverLifetime;
            spin.enabled = true;
            spin.z = new ParticleSystem.MinMaxCurve(-1.5f, 1.5f);

            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.material = Materials.Sparkle(StarTexture());
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            system.Play();
            return system;
        }

        /// <summary>A four-pointed star with a soft glow, white on transparent.</summary>
        static Texture2D StarTexture()
        {
            const int n = 64;
            var pixels = new Color32[n * n];
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float u = (x + 0.5f) / n * 2f - 1f, v = (y + 0.5f) / n * 2f - 1f;
                float r = Mathf.Sqrt(u * u + v * v);
                float glow = Mathf.Exp(-r * r * 14f);
                float rays = Mathf.Exp(-Mathf.Abs(u) * 28f) * Mathf.Max(0f, 1f - Mathf.Abs(v)) +
                             Mathf.Exp(-Mathf.Abs(v) * 28f) * Mathf.Max(0f, 1f - Mathf.Abs(u));
                byte b = (byte)Mathf.RoundToInt(Mathf.Clamp01(glow * 0.8f + rays) * 255f);
                pixels[y * n + x] = new Color32(b, b, b, b);
            }
            var texture = new Texture2D(n, n, TextureFormat.RGBA32, true) { name = "Sparkle", wrapMode = TextureWrapMode.Clamp };
            texture.SetPixels32(pixels);
            texture.Apply(true, true);
            return texture;
        }
    }
}
