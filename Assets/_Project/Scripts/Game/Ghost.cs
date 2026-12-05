using System.Collections.Generic;
using StickerGame.Core;
using UnityEngine;

namespace StickerGame.Game
{
    /// <summary>
    /// The placement preview on the wall: the held item's shape where it would go. White = sticks here (not its spot),
    /// pulsing green = snaps (its own spot, or onto pieces it belongs with), red = can't go here.
    /// </summary>
    public sealed class Ghost
    {
        const float Lift = 0.004f;
        static readonly Color Free = new Color(1f, 1f, 1f, 0.5f);
        static readonly Color Snap = new Color(0.35f, 1f, 0.5f, 0.7f);
        static readonly Color Blocked = new Color(1f, 0.2f, 0.15f, 0.55f);

        readonly GameObject _root;
        readonly Transform _content;
        readonly List<Material> _materials = new List<Material>();
        readonly List<GameObject> _pieces = new List<GameObject>();
        int _groupId = -1;
        int _pieceCount;
        PlacementKind _lastKind;
        float _kindSince;

        public Ghost()
        {
            _root = new GameObject("Ghost");
            _content = new GameObject("Content").transform;
            _content.SetParent(_root.transform, false);
            _root.SetActive(false);
        }

        public void Show(PlacementPreview preview, Group group, StickerViews views, Room room, float cellMeters)
        {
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
                    tint.a = 0.55f + 0.25f * Mathf.Sin(Time.time * 7f);
                    strength = 0.3f;
                    // A little pop when the snap is first found.
                    scale = 1f + 0.06f * Mathf.Exp(-age * 10f) * Mathf.Sin(age * 30f);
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
        }

        public void Hide()
        {
            if (_root.activeSelf)
                _root.SetActive(false);
            _lastKind = PlacementKind.None;
        }

        void Rebuild(Group group, StickerViews views)
        {
            foreach (GameObject piece in _pieces)
                Object.Destroy(piece);
            foreach (Material material in _materials)
                Object.Destroy(material);
            _pieces.Clear();
            _materials.Clear();
            foreach (int pieceId in group.Pieces)
            {
                PieceArt art = views.Piece(pieceId).Art;
                var go = new GameObject($"Ghost piece {pieceId}");
                go.transform.SetParent(_content, false);
                go.AddComponent<MeshFilter>().sharedMesh = art.Flat;
                var material = Materials.Ghost(art.Texture);
                var renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _pieces.Add(go);
                _materials.Add(material);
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
