using System;
using System.Collections.Generic;
using System.Linq;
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
        /// <summary>Boxes covering its cells, PieceArt.Thickness deep, and its runs of frame.</summary>
        public BoxCollider[] Colliders;
        public Material Material;
        public GroupView Group;

        public void SetColliders(bool enabled, bool trigger)
        {
            foreach (BoxCollider collider in Colliders)
            {
                collider.enabled = enabled;
                collider.isTrigger = trigger;
            }
        }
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
            Body.mass = 0.8f;
            Body.linearDamping = 1.2f;
            Body.angularDamping = 2.5f;
            // Piles of flat slabs need a few more solver iterations to come to rest instead of jittering.
            Body.solverIterations = 12;
            Body.solverVelocityIterations = 4;
            Body.sleepThreshold = 0.02f;
            // Pieces that end up overlapping a little are pushed apart gently, not shot away.
            Body.maxDepenetrationVelocity = 0.5f;
            Body.collisionDetectionMode = CollisionDetectionMode.Discrete;
        }

        public Transform Transform => Root.transform;

        /// <summary>
        /// A loose group that came to rest, frozen in place (kinematic) until something under it goes (see
        /// StickerViews.FreezeResting).
        /// </summary>
        public bool Resting { get; private set; }

        /// <summary>
        /// Hands the group to the code that poses it. Interpolation is only for flying after a toss: while it's on,
        /// physics owns the transform and ignores direct moves (a stuck sticker would stay where the hand was).
        /// </summary>
        public void MakeKinematic()
        {
            Body.isKinematic = true;
            Body.interpolation = RigidbodyInterpolation.None;
            Resting = false;
        }

        public void Freeze()
        {
            MakeKinematic();
            Resting = true;
        }

        public void MakeDynamic(Vector3 velocity, Vector3 angularVelocity)
        {
            Resting = false;
            Body.isKinematic = false;
            Body.interpolation = RigidbodyInterpolation.Interpolate;
            Body.linearVelocity = velocity;
            Body.angularVelocity = angularVelocity;
        }
    }

    /// <summary>
    /// Creates and poses the pieces' GameObjects to match the core's groups. On a wall every piece's back rests on the
    /// wall, so its front is on the wall frame's plane; a correctly placed one's edges turn white.
    /// </summary>
    public sealed class StickerViews
    {
        readonly Session _session;
        readonly Level _level;
        readonly Room _room;
        readonly float _cell;
        readonly Dictionary<int, GroupView> _groups = new Dictionary<int, GroupView>();
        readonly PieceView[] _pieces;
        readonly Collider _player;
        readonly Transform _parent;

        public StickerViews(Session session, Level level, Room room, PieceArt[] art, float cellMeters, Collider player)
        {
            _session = session;
            _level = level;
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
                UnityEngine.Object.Destroy(piece.Material);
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
            view.Filter.sharedMesh = art.Solid;
            view.Renderer = go.AddComponent<MeshRenderer>();
            // The grain runs on along the strip, as if the whole mural were cut from one panel.
            view.Material = Materials.Piece(art.Texture, _level.StripStart(piece.HomeWall) * _cell);
            // The frame (a second submesh, if any) is drawn by the same material (Piece.shader tells it apart).
            view.Renderer.sharedMaterials = art.Solid.subMeshCount == 2 ? new[] { view.Material, view.Material } : new[] { view.Material };
            view.Renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var boxes = new List<Bounds>();
            foreach (Rect box in art.Boxes)
                boxes.Add(new Bounds(new Vector3(box.center.x, box.center.y, PieceArt.Thickness / 2f),
                    new Vector3(box.width, box.height, PieceArt.Thickness)));
            boxes.AddRange(art.FrameBoxes);
            view.Colliders = new BoxCollider[boxes.Count];
            for (int i = 0; i < boxes.Count; i++)
            {
                var collider = view.Colliders[i] = go.AddComponent<BoxCollider>();
                collider.center = boxes[i].center;
                collider.size = boxes[i].size;
                collider.contactOffset = 0.003f;
                Physics.IgnoreCollision(collider, _player);
            }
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
            view.MakeKinematic();
            view.Root.SetActive(true);
            view.Transform.SetParent(_room.WallFrames[group.Wall], false);
            view.Transform.localPosition = WallLocal(group.Centroid, group.Rotation, group.Offset, 0f);
            view.Transform.localRotation = Quaternion.Euler(0f, 0f, 90f * group.Rotation);
            view.Transform.localScale = Vector3.one; // the hand shrinks big items
            SetHeld(view, false);
            float placed = group.State == GroupState.Correct ? 1f : 0f;
            foreach (PieceView piece in view.Pieces)
            {
                piece.Material.SetColor(HighlightId, Color.clear); // e.g. the hand's amber flash
                piece.Material.SetFloat(PlacedId, placed);
                piece.SetColliders(true, true);
            }
        }

        static readonly int PlacedId = Shader.PropertyToID("_Placed");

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
            ThawResting(view);
            view.MakeKinematic();
            view.Transform.SetParent(hand, true);
            SetHeld(view, true);
            foreach (PieceView piece in view.Pieces)
                piece.SetColliders(false, false);
        }

        /// <summary>
        /// Loose groups that have come to rest (physics put them to sleep) are frozen: made kinematic, so they stay
        /// exactly where they lie. Asleep they would still be one physics island with every piece they touch, and taking
        /// any piece of a pile woke the whole pile, which settled again by a millimetre here and a degree there: nearby
        /// pieces twitched. A frozen piece is thawed only when something it rests on leaves (ThawResting). Call once a
        /// frame.
        /// </summary>
        public void FreezeResting()
        {
            foreach (GroupView view in LooseViews())
                if (!view.Body.isKinematic && view.Body.IsSleeping())
                    view.Freeze();
        }

        /// <summary>
        /// Thaws the frozen pieces resting on a group that is about to leave (picked up), and those resting on them, and
        /// so on, so they fall when it's gone instead of hanging in the air. Pieces beside or below stay frozen.
        /// </summary>
        void ThawResting(GroupView leaving)
        {
            Physics.SyncTransforms();
            var queue = new Queue<GroupView>();
            queue.Enqueue(leaving);
            while (queue.Count > 0)
            {
                GroupView view = queue.Dequeue();
                float below = view.Body.worldCenterOfMass.y;
                foreach (PieceView piece in view.Pieces)
                {
                    Transform t = piece.transform;
                    foreach (BoxCollider box in piece.Colliders)
                    {
                        if (!box.enabled || box.isTrigger)
                            continue;
                        Vector3 half = Vector3.Scale(box.size, t.lossyScale) / 2f + Vector3.one * 0.01f;
                        foreach (Collider other in Physics.OverlapBox(t.TransformPoint(box.center), half, t.rotation, ~0,
                                     QueryTriggerInteraction.Ignore))
                        {
                            if (!other.TryGetComponent(out PieceView touching))
                                continue;
                            GroupView above = touching.Group;
                            if (above == view || !above.Resting || above.Body.worldCenterOfMass.y <= below + 0.002f)
                                continue;
                            above.MakeDynamic(Vector3.zero, Vector3.zero);
                            above.Body.WakeUp();
                            queue.Enqueue(above);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Lays a loose group flat, face up, on a surface (its back at height <paramref name="surface"/>), as physics
        /// takes it from there: if it would cut into something there (another piece, the table), it starts high
        /// enough above to be clear, and falls.
        /// </summary>
        public void LayLoose(int groupId, float x, float z, float surface, float yaw)
        {
            GroupView view = Get(groupId);
            view.Root.SetActive(true);
            view.MakeKinematic();
            view.Transform.SetParent(_parent, true);
            view.Transform.localScale = Vector3.one;
            Quaternion rotation = FlatRotation(yaw, _session.GetGroup(groupId).Rotation);
            const float gap = 0.0005f;
            float y = surface + PieceArt.Thickness + gap;
            for (int tries = 0; ; tries++)
            {
                view.Transform.SetPositionAndRotation(new Vector3(x, y, z), rotation);
                if (!CutsIntoSomething(view))
                    break;
                if (tries == 100)
                    throw new InvalidOperationException($"No room above ({x:F2}, {z:F2}) for group {groupId}.");
                y += PieceArt.Thickness / 2f;
            }
            view.Body.position = view.Transform.position;
            view.Body.rotation = rotation;
            SetHeld(view, false);
            SetLoosePhysics(view);
            view.MakeDynamic(Vector3.zero, Vector3.zero);
            if (y == surface + PieceArt.Thickness + gap)
                _restingAtStart.Add(view);
        }

        /// <summary>Loose groups laid flat right on a surface: already at rest, they sleep until something lands on them.</summary>
        readonly List<GroupView> _restingAtStart = new List<GroupView>();

        /// <summary>
        /// Whether a group's colliders (shrunk a little) overlap another piece or furniture pieces rest on (the table). Walls don't count: a piece reaching into one is pushed out by physics.
        /// </summary>
        bool CutsIntoSomething(GroupView view)
        {
            Physics.SyncTransforms();
            foreach (PieceView piece in view.Pieces)
            {
                Transform t = piece.transform;
                foreach (BoxCollider box in piece.Colliders)
                {
                    Vector3 half = Vector3.Scale(box.size, t.lossyScale) / 2f - Vector3.one * 0.0002f;
                    foreach (Collider other in Physics.OverlapBox(t.TransformPoint(box.center), half, t.rotation, ~0,
                                 QueryTriggerInteraction.Ignore))
                        if (other.attachedRigidbody != view.Body &&
                            (other.TryGetComponent(out PieceView _) || other.TryGetComponent(out SetDownSurface _)))
                            return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Runs physics on its own (before play starts) until every loose piece has come to rest, turning over any
        /// that lies face down (the scatter is laid face up; only settling can flip one), so the scatter starts settled
        /// instead of moving under the intro. Pieces the player drops are left as they land.
        /// </summary>
        public void Settle(float maxSeconds)
        {
            const int StillSteps = 10;
            SimulationMode mode = Physics.simulationMode;
            Physics.simulationMode = SimulationMode.Script;
            try
            {
                Physics.SyncTransforms();
                foreach (GroupView view in _restingAtStart)
                    view.Body.Sleep();
                _restingAtStart.Clear();
                Run(maxSeconds);
                bool turned = false;
                foreach (GroupView view in LooseViews())
                    if (IsFaceDown(view.Transform))
                    {
                        TurnOver(view.Body);
                        turned = true;
                    }
                if (turned)
                    Run(maxSeconds / 2f);
            }
            finally
            {
                Physics.simulationMode = mode;
            }

            // Until everything sleeps, or whatever is still awake has barely moved for a while (a piece rocking on a
            // pile would otherwise keep it going to the end).
            void Run(float seconds)
            {
                int still = 0;
                for (float t = 0f; t < seconds && still < StillSteps; t += Time.fixedDeltaTime)
                {
                    Physics.Simulate(Time.fixedDeltaTime);
                    bool moving = false;
                    foreach (GroupView view in LooseViews())
                        if (!view.Body.IsSleeping() && (view.Body.linearVelocity.sqrMagnitude > 0.0004f ||
                                                        view.Body.angularVelocity.sqrMagnitude > 0.01f))
                        {
                            moving = true;
                            break;
                        }
                    still = moving ? 0 : still + 1;
                }
            }
        }

        IEnumerable<GroupView> LooseViews()
        {
            foreach (Group group in _session.Groups)
                if (group.State == GroupState.Loose)
                    yield return Get(group.Id);
        }

        /// <summary>
        /// Brings back any loose piece that has left the room (slipped through the floor or a wall): it drops again from
        /// a little above the floor, at the nearest point inside. Returns how many came back.
        /// </summary>
        public int Rescue(float margin)
        {
            int rescued = 0;
            foreach (GroupView view in LooseViews())
            {
                Vector3 p = view.Body.position;
                bool outside = p.y < -margin || p.y > Room.Height + margin || p.x < -margin || p.z < -margin ||
                               p.x > _room.Width + margin || p.z > _room.Depth + margin;
                if (!outside)
                    continue;
                var back = new Vector3(Mathf.Clamp(p.x, 0.3f, _room.Width - 0.3f), 0.5f, Mathf.Clamp(p.z, 0.3f, _room.Depth - 0.3f));
                Quaternion rotation = FlatRotation(0f, _session.GetGroup(view.GroupId).Rotation);
                view.Transform.SetPositionAndRotation(back, rotation);
                view.Body.position = back;
                view.Body.rotation = rotation;
                view.MakeDynamic(Vector3.zero, Vector3.zero);
                ListenForLanding(view.Root);
                rescued++;
            }
            return rescued;
        }

        /// <summary>Reports a falling group's first landing (its sound).</summary>
        static void ListenForLanding(GameObject root)
        {
            if (!root.TryGetComponent(out LandingWatcher watcher))
                watcher = root.AddComponent<LandingWatcher>();
            watcher.Listening = true;
        }

        /// <summary>The front faces local −z, so a piece lies face down when its local z points up.</summary>
        static bool IsFaceDown(Transform group) => group.forward.y > 0.3f;

        /// <summary>Turns a group over where it lies (a half turn about its own x axis), lifted clear by its thickness.</summary>
        static void TurnOver(Rigidbody body)
        {
            Transform t = body.transform;
            t.rotation = Quaternion.AngleAxis(180f, t.right) * t.rotation;
            t.position += Vector3.up * PieceArt.Thickness;
            body.position = t.position;
            body.rotation = t.rotation;
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.WakeUp();
        }

        public static Quaternion FlatRotation(float yaw, int rotation) =>
            Quaternion.Euler(0f, yaw, 0f) * Quaternion.Euler(90f, 0f, 0f) * Quaternion.Euler(0f, 0f, 90f * rotation);

        /// <summary>Throws a group from a pose in the room with a velocity (no spin: it lands however the throw takes it).</summary>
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
            view.MakeDynamic(velocity, Vector3.zero);
            ListenForLanding(view.Root);
        }

        /// <summary>
        /// A sticker knocked off its wall: it comes away from the wall (<paramref name="outward"/>, into the room) with a
        /// little tumble and falls where physics takes it.
        /// </summary>
        public void KnockOff(int groupId, Vector3 outward)
        {
            GroupView view = Get(groupId);
            view.Transform.SetParent(_parent, true);
            view.Body.position = view.Transform.position;
            view.Body.rotation = view.Transform.rotation;
            SetLoosePhysics(view);
            (Vector3 velocity, Vector3 spin) = KnockOffLaunch(outward);
            view.MakeDynamic(velocity, spin);
            ListenForLanding(view.Root);
        }

        /// <summary>
        /// How a knocked-off sticker leaves its wall: its velocity and spin (world space). It pitches a little bottom
        /// first (its top tips back toward the wall, its front turns up), so it tends to land face up; left alone, its
        /// top tipping away from the wall turned most face down. A little random roll about the outward axis keeps the
        /// falls varied.
        /// </summary>
        /// <summary>The face-up pitch a knocked-off sticker leaves its wall with (rad/s, ±30%).</summary>
        const float KnockOffPitch = 1.5f;

        public static (Vector3 Velocity, Vector3 Spin) KnockOffLaunch(Vector3 outward)
        {
            Vector3 faceUp = Vector3.Cross(outward, Vector3.up).normalized;
            Vector3 spin = faceUp * UnityEngine.Random.Range(KnockOffPitch * 0.7f, KnockOffPitch * 1.3f) +
                           outward * UnityEngine.Random.Range(-1.5f, 1.5f);
            return (outward * 0.6f + Vector3.up * 0.3f, spin);
        }

        /// <summary>Held items go on the held layer (drawn over everything, so they never sink into a wall).</summary>
        static void SetHeld(GroupView view, bool held)
        {
            foreach (Transform t in view.Root.GetComponentsInChildren<Transform>(true))
                t.gameObject.layer = held ? PlayerRig.HeldLayer : 0;
        }

        /// <summary>
        /// The box around a group's outline in its root's plane once turned <paramref name="rotation"/> quarter turns
        /// (as it's shown: the root's own turn included), in metres from its centroid.
        /// </summary>
        public Rect TurnedFace(int groupId, int rotation)
        {
            GroupView view = Get(groupId);
            Vector3 shift = view.Content.localPosition;
            Quaternion turn = Quaternion.Euler(0f, 0f, 90f * rotation);
            float xMin = float.MaxValue, yMin = float.MaxValue, xMax = float.MinValue, yMax = float.MinValue;
            foreach (PieceView piece in view.Pieces)
            {
                Bounds b = piece.Filter.sharedMesh.bounds;
                foreach (Vector3 corner in new[] { b.min, new Vector3(b.min.x, b.max.y, 0f), new Vector3(b.max.x, b.min.y, 0f), b.max })
                {
                    Vector3 p = turn * (new Vector3(corner.x, corner.y, 0f) + shift);
                    xMin = Mathf.Min(xMin, p.x);
                    xMax = Mathf.Max(xMax, p.x);
                    yMin = Mathf.Min(yMin, p.y);
                    yMax = Mathf.Max(yMax, p.y);
                }
            }
            return Rect.MinMaxRect(xMin, yMin, xMax, yMax);
        }

        static void SetLoosePhysics(GroupView view)
        {
            foreach (PieceView piece in view.Pieces)
            {
                piece.Material.SetColor(HighlightId, Color.clear);
                piece.Material.SetFloat(PlacedId, 0f);
                piece.SetColliders(true, false);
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

    /// <summary>
    /// Listens for a falling loose group's first landing (tossed, or brought back into the room), for its sound. Loose
    /// groups stay physical (dynamic) at rest too; physics puts them to sleep.
    /// </summary>
    public sealed class LandingWatcher : MonoBehaviour
    {
        /// <summary>A falling piece first hit something: where, and how fast (m/s).</summary>
        public static event Action<Vector3, float> Landed;

        /// <summary>Whether it's falling, not yet landed (collision messages reach disabled components too).</summary>
        public bool Listening;

        void OnCollisionEnter(Collision collision)
        {
            if (!Listening || GetComponent<Rigidbody>().isKinematic)
                return;
            Listening = false;
            Landed?.Invoke(collision.GetContact(0).point, collision.relativeVelocity.magnitude);
        }
    }
}
