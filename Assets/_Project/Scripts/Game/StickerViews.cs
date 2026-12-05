using System;
using System.Collections.Generic;
using StickerGame.Core;
using UnityEngine;

namespace StickerGame.Game
{
    /// <summary>One piece's GameObject. Its mesh is in mural space, so its local transform is always identity.</summary>
    public sealed class PieceView : MonoBehaviour
    {
        public int PieceId;
        public PieceArt Art;
        public MeshFilter Filter;
        public MeshRenderer Renderer;
        public BoxCollider Collider;
        public Material Material;
        /// <summary>A soft shadow on the wall, shown while the piece is misplaced.</summary>
        public GameObject Shadow;
        /// <summary>Its mesh curled with its group while misplaced (rebuilt when the group changes); null otherwise.</summary>
        public Mesh CurledMesh;
        public GroupView Group;
    }

    /// <summary>
    /// A group's GameObjects: Root (posed in the world, on a wall or in the hand) → Content (shifts mural space so the
    /// group's centroid sits at Root) → pieces.
    /// </summary>
    public sealed class GroupView
    {
        public int GroupId;
        public readonly GameObject Root;
        public readonly Transform Content;
        public readonly Rigidbody Body;
        public readonly List<PieceView> Pieces = new List<PieceView>();

        public GroupView(int groupId)
        {
            GroupId = groupId;
            Root = new GameObject($"Group {groupId}");
            Content = new GameObject("Content").transform;
            Content.SetParent(Root.transform, false);
            Body = Root.AddComponent<Rigidbody>();
            Body.isKinematic = true;
            Body.mass = 0.05f;
            Body.linearDamping = 1.2f;
            Body.angularDamping = 1.5f;
            Body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        }

        public Transform Transform => Root.transform;

        /// <summary>
        /// Hands the group to the code that poses it. Interpolation is only for flying after a toss: while it's on,
        /// physics owns the transform and ignores direct moves (a stuck sticker would stay where the hand was).
        /// </summary>
        public void MakeKinematic()
        {
            Body.isKinematic = true;
            Body.interpolation = RigidbodyInterpolation.None;
        }

        public void MakeDynamic(Vector3 velocity, Vector3 angularVelocity)
        {
            Body.isKinematic = false;
            Body.interpolation = RigidbodyInterpolation.Interpolate;
            Body.linearVelocity = velocity;
            Body.angularVelocity = angularVelocity;
        }
    }

    /// <summary>Creates and poses the sticker GameObjects to match the core's groups.</summary>
    public sealed class StickerViews
    {
        /// <summary>How far stickers sit off the wall, so they don't z-fight with it.</summary>
        const float CorrectLift = 0.0008f;
        const float MisplacedLift = 0.0015f;
        /// <summary>
        /// Half a sticker's physical thickness: its collider is 2 mm thick with the sticker in the middle, so a sticker
        /// resting on the floor (or on another) shows 1 mm above it instead of fighting it for the same depth.
        /// </summary>
        public const float HalfThickness = 0.001f;
        /// <summary>A misplaced sticker's shadow, in wall metres: light from above, a little to the left; just above correct pieces.</summary>
        static readonly Vector3 ShadowOffset = new Vector3(0.005f, -0.011f, MisplacedLift - CorrectLift - 0.0001f);

        readonly Session _session;
        readonly Room _room;
        readonly float _cell;
        readonly Dictionary<int, GroupView> _groups = new Dictionary<int, GroupView>();
        readonly PieceView[] _pieces;
        readonly Collider _player;
        readonly Transform _parent;

        public StickerViews(Session session, Room room, PieceArt[] art, float cellMeters, Collider player)
        {
            _session = session;
            _room = room;
            _cell = cellMeters;
            _player = player;
            _parent = new GameObject("Stickers").transform;
            _pieces = new PieceView[session.Pieces.Count];
            foreach (Group group in session.Groups)
            {
                var view = new GroupView(group.Id);
                view.Transform.SetParent(_parent, false);
                _groups[group.Id] = view;
                foreach (int pieceId in group.Pieces)
                    AddPiece(view, CreatePiece(session.Pieces[pieceId], art[pieceId]));
                UpdateContentOffset(view);
            }
        }

        /// <summary>
        /// Removes every sticker GameObject (resetting the room). They leave the physics scene at once, so new ones can
        /// be laid where they were in the same frame.
        /// </summary>
        public void Destroy()
        {
            foreach (PieceView piece in _pieces)
            {
                if (piece.CurledMesh != null)
                    UnityEngine.Object.Destroy(piece.CurledMesh);
                UnityEngine.Object.Destroy(piece.Material);
                UnityEngine.Object.Destroy(piece.Shadow.GetComponent<MeshRenderer>().sharedMaterial);
            }
            foreach (GroupView view in _groups.Values)
            {
                view.Root.SetActive(false);
                UnityEngine.Object.Destroy(view.Root);
            }
            _groups.Clear();
            UnityEngine.Object.Destroy(_parent.gameObject);
        }

        public GroupView Get(int groupId) =>
            _groups.TryGetValue(groupId, out GroupView view) ? view : throw new InvalidOperationException($"No view for group {groupId}.");

        public PieceView Piece(int pieceId) => _pieces[pieceId];

        PieceView CreatePiece(Piece piece, PieceArt art)
        {
            var go = new GameObject($"Piece {piece.Id}");
            var view = go.AddComponent<PieceView>();
            view.PieceId = piece.Id;
            view.Art = art;
            view.Filter = go.AddComponent<MeshFilter>();
            view.Filter.sharedMesh = art.Flat;
            view.Renderer = go.AddComponent<MeshRenderer>();
            view.Material = Materials.Sticker(art.Texture, _session.Sections[piece.Section].Texture);
            view.Renderer.sharedMaterial = view.Material;
            view.Renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            view.Collider = go.AddComponent<BoxCollider>();
            Vector2 center = (art.BoundsMin + art.BoundsMax) / 2f, size = art.BoundsMax - art.BoundsMin;
            view.Collider.center = new Vector3(center.x, center.y, 0f);
            view.Collider.size = new Vector3(size.x, size.y, 2f * HalfThickness);
            view.Shadow = new GameObject("Shadow");
            view.Shadow.transform.SetParent(go.transform, false);
            view.Shadow.AddComponent<MeshFilter>().sharedMesh = art.Flat;
            var shadow = view.Shadow.AddComponent<MeshRenderer>();
            shadow.sharedMaterial = Materials.Shadow(art.Texture);
            shadow.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            view.Shadow.SetActive(false);
            Physics.IgnoreCollision(view.Collider, _player);
            _pieces[piece.Id] = view;
            return view;
        }

        static void AddPiece(GroupView group, PieceView piece)
        {
            piece.transform.SetParent(group.Content, false);
            piece.transform.localPosition = Vector3.zero;
            piece.transform.localRotation = Quaternion.identity;
            piece.Group = group;
            group.Pieces.Add(piece);
        }

        void UpdateContentOffset(GroupView view)
        {
            Int2 c = _session.GetGroup(view.GroupId).Centroid;
            view.Content.localPosition = new Vector3(-(c.X + 0.5f) * _cell, -(c.Y + 0.5f) * _cell, 0f);
        }

        /// <summary>Poses a group that is on a wall (misplaced or correct) as the core says.</summary>
        public void PoseOnWall(int groupId)
        {
            Group group = _session.GetGroup(groupId);
            if (!group.IsOnWall)
                throw new InvalidOperationException($"Group {groupId} is {group.State}, not on a wall.");
            GroupView view = Get(groupId);
            bool correct = group.State == GroupState.Correct;
            Curl curl = correct ? null : new Curl(CellCenters(group), _cell);
            view.MakeKinematic();
            view.Root.SetActive(true);
            view.Transform.SetParent(_room.WallFrames[group.Wall], false);
            view.Transform.localPosition = WallLocal(group.Centroid, group.Rotation, group.Offset,
                correct ? CorrectLift : MisplacedLift);
            view.Transform.localRotation = Quaternion.Euler(0f, 0f, 90f * group.Rotation);
            view.Transform.localScale = Vector3.one; // the hand shrinks big items
            SetHeld(view, false);
            // The shadow's offset is in wall space; undo the group's turn.
            Vector3 shadowOffset = Quaternion.Euler(0f, 0f, -90f * group.Rotation) * ShadowOffset;
            foreach (PieceView piece in view.Pieces)
            {
                SetCurled(piece, curl);
                piece.Material.SetColor(HighlightId, Color.clear); // e.g. the hand's amber flash
                piece.Collider.enabled = true;
                piece.Collider.isTrigger = true;
                piece.Shadow.SetActive(!correct);
                piece.Shadow.transform.localPosition = shadowOffset;
            }
        }

        /// <summary>A group's cell centres, in mural meters.</summary>
        List<Vector2> CellCenters(Group group)
        {
            var centers = new List<Vector2>();
            foreach (int pieceId in group.Pieces)
            foreach (Int2 c in _session.Pieces[pieceId].Cells)
                centers.Add(new Vector2(c.X + 0.5f, c.Y + 0.5f) * _cell);
            return centers;
        }

        /// <summary>Shows a piece curled (with its group's curl) or, with no curl, flat.</summary>
        static void SetCurled(PieceView piece, Curl curl)
        {
            if (piece.CurledMesh != null)
            {
                UnityEngine.Object.Destroy(piece.CurledMesh);
                piece.CurledMesh = null;
            }
            if (curl != null)
                piece.CurledMesh = piece.Art.Curled(piece.PieceId, curl);
            piece.Filter.sharedMesh = curl != null ? piece.CurledMesh : piece.Art.Flat;
        }

        /// <summary>
        /// The highest top of other stickers' colliders under any of a group's (within 5 cm of where it is now), or
        /// <paramref name="surface"/> when nothing is: laying it at that height plus HalfThickness rests it on them.
        /// </summary>
        public float TopOfStickersUnder(int groupId, float surface)
        {
            Physics.SyncTransforms();
            GroupView view = Get(groupId);
            float top = surface;
            foreach (PieceView piece in view.Pieces)
            {
                Transform t = piece.transform;
                Vector3 half = Vector3.Scale(piece.Collider.size, t.lossyScale) / 2f;
                half.z = 0.05f; // flat, so local z is vertical
                foreach (Collider other in Physics.OverlapBox(t.TransformPoint(piece.Collider.center), half, t.rotation, ~0,
                             QueryTriggerInteraction.Ignore))
                    if (other.TryGetComponent(out PieceView below) && below.Group != view)
                        top = Mathf.Max(top, other.bounds.max.y);
            }
            return top;
        }

        /// <summary>Tints groups' stickers (a colour; alpha is the strength), e.g. red for what blocks a spot.</summary>
        public void Highlight(int groupId, Color color)
        {
            foreach (PieceView piece in Get(groupId).Pieces)
                piece.Material.SetColor(HighlightId, color);
        }

        static readonly int HighlightId = Shader.PropertyToID("_Highlight");

        /// <summary>Where a group's centroid cell centre sits in its wall frame for a pose (offset in wall mm).</summary>
        public Vector3 WallLocal(Int2 centroid, int rotation, Int2 offset, float lift)
        {
            Int2 at = _session.PosedCenter(centroid, rotation, offset);
            return new Vector3(at.X / 1000f, at.Y / 1000f, -lift);
        }

        public void Hold(int groupId, Transform hand)
        {
            GroupView view = Get(groupId);
            view.MakeKinematic();
            view.Transform.SetParent(hand, true);
            SetHeld(view, true);
            foreach (PieceView piece in view.Pieces)
            {
                SetCurled(piece, null);
                piece.Collider.enabled = false;
                piece.Shadow.SetActive(false);
            }
        }

        /// <summary>Lays a loose group flat, face up, at a point (the middle of its 2 mm thickness).</summary>
        public void LayFlat(int groupId, Vector3 position, float yaw)
        {
            GroupView view = Get(groupId);
            view.Root.SetActive(true);
            view.MakeKinematic();
            view.Transform.SetParent(_parent, true);
            view.Transform.SetPositionAndRotation(position, FlatRotation(yaw, _session.GetGroup(groupId).Rotation));
            view.Transform.localScale = Vector3.one;
            SetHeld(view, false);
            SetLoosePhysics(view);
        }

        public static Quaternion FlatRotation(float yaw, int rotation) =>
            Quaternion.Euler(0f, yaw, 0f) * Quaternion.Euler(90f, 0f, 0f) * Quaternion.Euler(0f, 0f, 90f * rotation);

        /// <summary>Throws a group from a pose in the room with a velocity.</summary>
        public void Toss(int groupId, Vector3 position, Quaternion rotation, Vector3 velocity)
        {
            GroupView view = Get(groupId);
            view.Root.SetActive(true);
            view.Transform.SetParent(_parent, true);
            view.Transform.SetPositionAndRotation(position, rotation);
            // The body too: physics would otherwise start the throw from where it was in the hand.
            view.Body.position = position;
            view.Body.rotation = rotation;
            view.Transform.localScale = Vector3.one;
            SetHeld(view, false);
            SetLoosePhysics(view);
            view.MakeDynamic(velocity, new Vector3(UnityEngine.Random.Range(-3f, 3f), UnityEngine.Random.Range(-1f, 1f),
                UnityEngine.Random.Range(-3f, 3f)));
            if (!view.Root.TryGetComponent(out SettleWatcher _))
                view.Root.AddComponent<SettleWatcher>();
            view.Root.GetComponent<SettleWatcher>().Restart();
        }

        static readonly int HeldId = Shader.PropertyToID("_Held");

        /// <summary>
        /// Held items go on the held layer (drawn over everything, so they never sink into a wall) and are lit by their
        /// own fixed light (so walking round the room doesn't change them).
        /// </summary>
        static void SetHeld(GroupView view, bool held)
        {
            foreach (Transform t in view.Root.GetComponentsInChildren<Transform>(true))
                t.gameObject.layer = held ? PlayerRig.HeldLayer : 0;
            foreach (PieceView piece in view.Pieces)
                piece.Material.SetFloat(HeldId, held ? 1f : 0f);
        }

        static void SetLoosePhysics(GroupView view)
        {
            foreach (PieceView piece in view.Pieces)
            {
                SetCurled(piece, null);
                piece.Material.SetColor(HighlightId, Color.clear);
                piece.Collider.enabled = true;
                piece.Collider.isTrigger = false;
                piece.Shadow.SetActive(false);
            }
        }

        /// <summary>Moves the merged groups' pieces into the survivor and poses it.</summary>
        public void Merge(int survivorId, int[] mergedIds)
        {
            GroupView survivor = Get(survivorId);
            foreach (int id in mergedIds)
            {
                GroupView merged = Get(id);
                foreach (PieceView piece in merged.Pieces)
                    AddPiece(survivor, piece);
                merged.Pieces.Clear();
                UnityEngine.Object.Destroy(merged.Root);
                _groups.Remove(id);
            }
            UpdateContentOffset(survivor);
            PoseOnWall(survivorId);
        }
    }

    /// <summary>Makes a tossed group kinematic again once it has come to rest; reports its first landing.</summary>
    public sealed class SettleWatcher : MonoBehaviour
    {
        /// <summary>A tossed sticker first hit something: where, and how fast (m/s).</summary>
        public static event Action<Vector3, float> Landed;

        float _started;
        Rigidbody _body;
        bool _landed;

        public void Restart()
        {
            _started = Time.time;
            _body = GetComponent<Rigidbody>();
            _landed = false;
            enabled = true;
        }

        void OnCollisionEnter(Collision collision)
        {
            if (_landed || _body.isKinematic)
                return;
            _landed = true;
            Landed?.Invoke(collision.GetContact(0).point, collision.relativeVelocity.magnitude);
        }

        void FixedUpdate()
        {
            if (_body.isKinematic)
            {
                enabled = false;
                return;
            }
            if ((Time.time - _started > 0.5f && _body.IsSleeping()) || Time.time - _started > 6f ||
                (Time.time - _started > 1f && _body.linearVelocity.sqrMagnitude < 0.0004f))
            {
                _body.isKinematic = true;
                _body.interpolation = RigidbodyInterpolation.None;
                enabled = false;
            }
        }
    }
}
