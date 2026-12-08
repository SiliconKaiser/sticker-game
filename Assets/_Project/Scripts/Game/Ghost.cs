using System;
using System.Collections.Generic;
using System.Linq;
using StickerGame.Core;
using UnityEngine;
using Object = UnityEngine.Object;

namespace StickerGame.Game
{
    /// <summary>
    /// The placement preview on the wall: the held item's slabs, see-through, where they would go. White = sticks here
    /// (not its spot), pulsing green = snaps (its own spot, or onto pieces it belongs with), pulsing amber = snaps and
    /// knocks the misplaced stickers in the way off the wall, red = can't go here. Where
    /// a piece in the way hides it, it shows through faintly (Ghost.shader). A snap, also one that something is in the
    /// way of, makes the outline it would share with the pieces it snaps to glow.
    /// </summary>
    public sealed class Ghost
    {
        /// <summary>Just off the wall, so its back doesn't fight the wall's surface.</summary>
        const float Lift = 0.0005f;
        /// <summary>The border glow sits just in front of the ghost.</summary>
        const float GlowLift = 0.0006f;
        const int MaxCachedGlows = 64;
        static readonly Color Free = new Color(1f, 1f, 1f, 0.5f);
        static readonly Color Snap = new Color(0.35f, 1f, 0.5f, 0.7f);
        static readonly Color Blocked = new Color(1f, 0.2f, 0.15f, 0.55f);
        static readonly Color Clears = new Color(1f, 0.68f, 0.2f, 0.7f);
        static readonly Color GlowColor = new Color(0.55f, 1f, 0.6f);

        readonly MuralArt[] _murals;
        readonly GameObject _root;
        readonly Transform _content;
        readonly List<Material> _materials = new List<Material>();
        readonly List<GameObject> _pieces = new List<GameObject>();
        readonly List<(int PieceId, MeshRenderer Renderer, Material Material)> _glows = new List<(int, MeshRenderer, Material)>();
        /// <summary>Per piece: the pieces (ids) whose outlines touch it.</summary>
        readonly Dictionary<int, int[]> _touching = new Dictionary<int, int[]>();
        /// <summary>Border glow textures by piece and the neighbours it glows toward.</summary>
        readonly Dictionary<string, Texture2D> _glowTextures = new Dictionary<string, Texture2D>();
        readonly HashSet<int> _snapTo = new HashSet<int>();
        int _groupId = -1;
        int _pieceCount;
        PlacementKind _lastKind;
        float _kindSince;

        public Ghost(MuralArt[] murals)
        {
            _murals = murals;
            _root = new GameObject("Ghost");
            _content = new GameObject("Content").transform;
            _content.SetParent(_root.transform, false);
            _root.SetActive(false);
        }

        public void Show(PlacementPreview preview, Session session, StickerViews views, Room room, float cellMeters)
        {
            Group group = session.GetGroup(session.SelectedGroup);
            if (group.Id != _groupId || group.Pieces.Count != _pieceCount)
                Rebuild(group, views);

            _root.SetActive(true);
            _root.transform.SetParent(room.WallFrames[preview.Wall], false);
            _root.transform.localPosition = views.WallLocal(group.Centroid, preview.Rotation, preview.Offset, Lift);
            _root.transform.localRotation = Quaternion.Euler(0f, 0f, 90f * preview.Rotation);
            Int2 c = group.Centroid;
            _content.localPosition = new Vector3(-(c.X + 0.5f) * cellMeters, -(c.Y + 0.5f) * cellMeters, 0f);

            if (preview.Kind != _lastKind)
            {
                _lastKind = preview.Kind;
                _kindSince = Time.time;
            }
            float age = Time.time - _kindSince;
            Color tint;
            float strength;
            float scale = 1f;
            switch (preview.Kind)
            {
                case PlacementKind.Correct:
                case PlacementKind.Join:
                    tint = Snap;
                    tint.a = 0.3f + 0.5f * Blink.Wave;
                    strength = 0.3f;
                    // A little pop when the snap is first found.
                    scale = 1f + 0.06f * Mathf.Exp(-age * 10f) * Mathf.Sin(age * 30f);
                    break;
                case PlacementKind.Blocked when preview.Clearable:
                    tint = Clears;
                    tint.a = 0.3f + 0.5f * Blink.Wave;
                    strength = 0.3f;
                    break;
                case PlacementKind.Misplaced:
                    tint = Free;
                    strength = 0.1f;
                    break;
                default:
                    // Lighter than the others, so a sticker flashing in the way shows through it.
                    tint = Blocked;
                    tint.a = 0.4f;
                    strength = 0.5f;
                    break;
            }
            _root.transform.localScale = new Vector3(scale, scale, 1f);
            foreach (Material material in _materials)
            {
                material.SetColor("_Tint", tint);
                material.SetFloat("_TintStrength", strength);
            }
            ShowBorderGlow(preview, session, age);
        }

        /// <summary>
        /// For a snap, glows along the outline the held pieces would share with the pieces they snap to: correctly
        /// placed ones (its own spot) or the groups it joins. A blocked snap glows too, so the player sees which pieces
        /// it belongs with while clearing the way.
        /// </summary>
        void ShowBorderGlow(PlacementPreview preview, Session session, float age)
        {
            _snapTo.Clear();
            PlacementKind snap = preview.Kind == PlacementKind.Blocked ? preview.BlockedSnap : preview.Kind;
            if (snap == PlacementKind.Correct)
            {
                foreach (Group other in session.Groups)
                    if (other.State == GroupState.Correct)
                        _snapTo.UnionWith(other.Pieces);
            }
            else if (snap == PlacementKind.Join)
                foreach (int id in preview.JoinGroups)
                    _snapTo.UnionWith(session.GetGroup(id).Pieces);

            // Fades in with the snap, then breathes.
            float strength = Mathf.Clamp01(age * 6f) * (0.35f + 0.5f * Blink.Wave);
            foreach ((int pieceId, MeshRenderer renderer, Material material) in _glows)
            {
                Texture2D texture = _snapTo.Count > 0 ? GlowTexture(session, pieceId) : null;
                renderer.enabled = texture != null;
                if (texture == null)
                    continue;
                if (material.GetTexture("_BaseMap") != texture)
                    material.SetTexture("_BaseMap", texture);
                material.SetColor("_Color", new Color(GlowColor.r, GlowColor.g, GlowColor.b, strength));
            }
        }

        /// <summary>The piece's glow toward the snap's pieces it touches; null if it touches none.</summary>
        Texture2D GlowTexture(Session session, int pieceId)
        {
            Piece piece = session.Pieces[pieceId];
            if (!_touching.TryGetValue(pieceId, out int[] touching))
            {
                MuralArt mural = _murals[piece.HomeWall];
                int[] indices = PieceArt.Touching(piece, mural);
                touching = session.Pieces.Where(p => p.HomeWall == piece.HomeWall && Array.IndexOf(indices, p.IndexInWall) >= 0)
                    .Select(p => p.Id).ToArray();
                _touching[pieceId] = touching;
            }
            int[] glowing = touching.Where(_snapTo.Contains).ToArray();
            if (glowing.Length == 0)
                return null;
            string key = pieceId + ":" + string.Join(",", glowing);
            if (_glowTextures.TryGetValue(key, out Texture2D texture))
                return texture;
            if (_glowTextures.Count >= MaxCachedGlows)
                ForgetGlowTextures();
            texture = PieceArt.BorderGlow(piece, _murals[piece.HomeWall],
                new HashSet<int>(glowing.Select(id => session.Pieces[id].IndexInWall)));
            _glowTextures[key] = texture;
            return texture;
        }

        void ForgetGlowTextures()
        {
            foreach ((int _, MeshRenderer _, Material material) in _glows)
                material.SetTexture("_BaseMap", null);
            foreach (Texture2D texture in _glowTextures.Values)
                Object.Destroy(texture);
            _glowTextures.Clear();
        }

        public void Hide()
        {
            if (_root.activeSelf)
                _root.SetActive(false);
            _lastKind = PlacementKind.None;
        }

        /// <summary>Forgets the held group it was built for (the room was reset, so group ids start over).</summary>
        public void Forget() => _groupId = -1;

        void Rebuild(Group group, StickerViews views)
        {
            foreach (GameObject piece in _pieces)
                Object.Destroy(piece);
            foreach (Material material in _materials)
                Object.Destroy(material);
            foreach ((int _, MeshRenderer _, Material material) in _glows)
                Object.Destroy(material);
            _pieces.Clear();
            _materials.Clear();
            _glows.Clear();
            foreach (int pieceId in group.Pieces)
            {
                PieceArt art = views.Piece(pieceId).Art;
                var go = new GameObject($"Ghost piece {pieceId}");
                go.transform.SetParent(_content, false);
                go.AddComponent<MeshFilter>().sharedMesh = art.GhostShape;
                var renderer = go.AddComponent<MeshRenderer>();
                // One submesh drawn once per material, in their render queues' order: depth, colour, x-ray.
                Material[] steps =
                {
                    Materials.Ghost(art.Texture, Materials.GhostStep.Depth), Materials.Ghost(art.Texture, Materials.GhostStep.Colour),
                    Materials.Ghost(art.Texture, Materials.GhostStep.XRay)
                };
                renderer.sharedMaterials = steps;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _pieces.Add(go);
                _materials.AddRange(steps);

                var glow = new GameObject("Border glow");
                glow.transform.SetParent(go.transform, false);
                glow.transform.localPosition = new Vector3(0f, 0f, -GlowLift);
                glow.AddComponent<MeshFilter>().sharedMesh = art.Flat;
                var glowRenderer = glow.AddComponent<MeshRenderer>();
                Material glowMaterial = Materials.BorderGlow();
                glowRenderer.sharedMaterial = glowMaterial;
                glowRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                glowRenderer.enabled = false;
                _glows.Add((pieceId, glowRenderer, glowMaterial));
            }
            _groupId = group.Id;
            _pieceCount = group.Pieces.Count;
        }
    }

    /// <summary>Short glows on sticker materials: a placed piece lights up, a finished section ripples.</summary>
    public sealed class GlowEffects : MonoBehaviour
    {
        struct Pulse
        {
            public Material Material;
            public float Start;
            public float Duration;
            public float Peak;
        }

        readonly List<Pulse> _pulses = new List<Pulse>();
        readonly Dictionary<Material, float> _values = new Dictionary<Material, float>();

        /// <summary>Drops every pulse (their materials are going away).</summary>
        public void Clear()
        {
            _pulses.Clear();
            _values.Clear();
        }

        public void Add(Material material, float delay, float duration, float peak) =>
            _pulses.Add(new Pulse { Material = material, Start = Time.time + delay, Duration = duration, Peak = peak });

        void Update()
        {
            _values.Clear();
            for (int i = _pulses.Count - 1; i >= 0; i--)
            {
                Pulse pulse = _pulses[i];
                float t = (Time.time - pulse.Start) / pulse.Duration;
                float value = t <= 0f || t >= 1f ? 0f : Mathf.Sin(t * Mathf.PI) * pulse.Peak;
                _values[pulse.Material] = Mathf.Max(_values.TryGetValue(pulse.Material, out float v) ? v : 0f, value);
                if (t >= 1f)
                    _pulses.RemoveAt(i);
            }
            foreach (KeyValuePair<Material, float> entry in _values)
                entry.Key.SetFloat("_Glow", entry.Value);
        }
    }
}
