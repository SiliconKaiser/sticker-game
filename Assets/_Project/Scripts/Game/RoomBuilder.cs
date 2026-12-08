using System;
using System.Collections.Generic;
using System.Linq;
using StickerGame.Core;
using UnityEngine;

namespace StickerGame.Game
{
    /// <summary>Marks a collider as part of a mural wall (stickers can be aimed at it).</summary>
    public sealed class WallSurface : MonoBehaviour
    {
        public int Wall;
    }

    /// <summary>
    /// Marks a collider at a wall's edge (ceiling, skirting, door, window): aiming at it close to a wall counts as aiming
    /// at that wall, past the edge of where stickers can go, so a held sticker pins to the edge.
    /// </summary>
    public sealed class PastWallEdge : MonoBehaviour
    {
    }

    /// <summary>Marks a collider loose pieces rest on (floor, table): the scatter lays pieces clear of them.</summary>
    public sealed class SetDownSurface : MonoBehaviour
    {
    }

    /// <summary>A rectangle loose stickers are scattered over at the start, at the given height.</summary>
    public readonly struct ScatterArea
    {
        public readonly string Name;
        public readonly Vector2 Min; // x, z
        public readonly Vector2 Max;

        public ScatterArea(string name, float minX, float minZ, float maxX, float maxZ)
        {
            Name = name;
            Min = new Vector2(minX, minZ);
            Max = new Vector2(maxX, maxZ);
        }

        /// <summary>Area in cm², the core's scatter weight.</summary>
        public int WeightCm2 => Mathf.RoundToInt((Max.x - Min.x) * (Max.y - Min.y) * 10000f);
    }

    /// <summary>A prop's spot: the middle of its base, its turn about the vertical (degrees) and its size there.</summary>
    public readonly struct PropSpot
    {
        public readonly string Model;
        public readonly Vector3 Base;
        public readonly float Yaw;
        /// <summary>Width (x), height (y) and depth (z) before turning.</summary>
        public readonly Vector3 Size;
        public readonly bool HoldsStickers;

        public PropSpot(string model, Vector3 at, float yaw, Vector3 size, bool holdsStickers)
        {
            Model = model;
            Base = at;
            Yaw = yaw;
            Size = size;
            HoldsStickers = holdsStickers;
        }

        public Quaternion Rotation => Quaternion.Euler(0f, Yaw, 0f);
    }

    /// <summary>A drop cloth on the floor: its middle (x, z), size and turn (degrees).</summary>
    public readonly struct ClothSpot
    {
        public readonly Vector2 Center;
        public readonly Vector2 Size;
        public readonly float Yaw;

        public ClothSpot(Vector2 center, Vector2 size, float yaw)
        {
            Center = center;
            Size = size;
            Yaw = yaw;
        }
    }

    /// <summary>
    /// The mural room, a restorer's workroom: its layout, colliders and the rules' data. The strip runs around the room
    /// in reading order, starting beside the door (south, west, north, east), 0.75–1.95 m above the floor, from corner
    /// to corner (on the south wall from the door's frame). The room is 3.8 m tall, with two arched windows above the
    /// band on the north wall.
    /// <para>
    /// The pieces are PieceThickness (4 cm) thick wood and sit against the walls, so their fronts, the picture, lie
    /// PieceThickness in front of the walls: Width and Depth are the picture's box, and the walls stand PieceThickness
    /// outside it on every side. A wooden frame holds the band: the dado rail under it (the bottom row rests on it), the
    /// top rail over it, and in every corner a PieceThickness-square rail from floor to ceiling, so the pictures on two
    /// walls meet at its edge. The door has a frame as deep as a piece; the strip starts at its side and ends at the
    /// south-east corner's rail.
    /// </para>
    /// Each wall gets a frame transform on the picture's plane: origin at its cell (0, 0) corner, x to the right and y up
    /// as seen from inside, z into the wall (which is at z = PieceThickness). Misplaced pieces can also go on the free
    /// wall above and below the band (Areas): from just above the skirting up to HighestSticker, minus whatever stands
    /// against the wall or is cut into it.
    ///
    /// Nothing here is drawn: the room's look (plaster, floorboards, mouldings, windows, props, baked lighting) is built
    /// from this same layout into the scene by Tools → Sticker Game → Build &amp; Bake Room (RoomBake), and is in the
    /// scene as LookName.
    /// </summary>
    public sealed class Room
    {
        public const string LookName = "Room look";
        public const float Height = 3.8f;
        public const float MuralBottom = 0.75f;
        public const float Thickness = 0.25f;
        /// <summary>The wooden pieces' thickness: the walls stand this far behind the picture.</summary>
        public const float PieceThickness = 0.04f;
        public const float DoorTop = 2.04f;
        /// <summary>The door frame's width (its depth is PieceThickness, flush with the picture).</summary>
        public const float DoorCasing = 0.05f;
        const float MinDoorWidth = 0.75f;
        /// <summary>The north windows: width, sill height, where the arch springs (its radius is half the width).</summary>
        public const float WindowWidth = 1.1f, WindowSill = 2.15f, WindowSpring = 3.0f;
        public const float WindowTop = WindowSpring + WindowWidth / 2;
        /// <summary>Mouldings: skirting (height, depth), crown.</summary>
        public const float SkirtingHeight = 0.175f, SkirtingDepth = 0.02f;
        public const float CrownHeight = 0.17f, CrownDepth = 0.15f;
        /// <summary>
        /// The band's frame (FrameArt), carried by the pieces along its edges, reaches at most this far out from the
        /// band, above and below it. Misplaced stickers may still go there (the frame is drawn over them).
        /// </summary>
        public const float FrameWidth = 0.10f;
        /// <summary>Furniture this close to a wall must stay below the dado rail.</summary>
        const float NearWall = 0.3f;
        /// <summary>Furniture against a wall must stay this far below the mural band.</summary>
        const float BelowBand = MuralBottom - FrameWidth - 0.02f;
        /// <summary>Free wall for stickers: from this high (clear of the skirting) up to this high.</summary>
        const float LowestSticker = SkirtingHeight + 0.015f, HighestSticker = 2.4f;
        /// <summary>Anything within this distance in front of a wall (or set into it) keeps stickers off that part.</summary>
        const float ObstacleReach = 0.06f, ObstacleMargin = 0.01f;
        /// <summary>How close to the walls scattered pieces' centres come (most pieces reach less than this from their centre).</summary>
        const float FloorWallGap = 0.16f;
        /// <summary>How high the drop cloths' wrinkles reach. The cloths are only drawn: pieces rest on the floor under them.</summary>
        public const float ClothTop = 0.01f;

        /// <summary>The picture's box (x and z); the walls are PieceThickness outside it.</summary>
        public readonly float Width;  // x
        public readonly float Depth;  // z
        /// <summary>The top of the band (all walls' bands are as tall).</summary>
        public readonly float BandTop;
        public readonly Transform Root;
        public readonly Transform[] WallFrames;
        /// <summary>Per wall, where stickers can go: the band plus the free wall above and below it.</summary>
        public WallArea[] Areas { get; private set; }
        public readonly List<ScatterArea> ScatterAreas = new List<ScatterArea>();
        public readonly Vector3 PlayerStart;
        public readonly float PlayerStartYaw = -40f;
        /// <summary>The north windows' middles (x), with equal wall either side of and between them.</summary>
        public readonly float[] WindowCenters;
        /// <summary>The door's opening (its frame is DoorCasing wide either side).</summary>
        public readonly float DoorLeft, DoorRight;
        /// <summary>Where the south mural ends, at the door frame (the south-west corner's rail is at x = 0).</summary>
        public readonly float SouthMuralEnd;
        public readonly List<PropSpot> Props = new List<PropSpot>();
        public readonly List<ClothSpot> Cloths = new List<ClothSpot>();

        readonly float _cell;
        readonly WallSpec[] _walls;

        Room(WallSpec[] walls, float cellMeters)
        {
            _walls = walls;
            _cell = cellMeters;
            Width = walls[2].Width * cellMeters;
            Depth = walls[1].Width * cellMeters;
            PlayerStart = new Vector3(Width - 0.6f, 0f, 0.7f);
            float gap = (Width - 2 * WindowWidth) / 3;
            WindowCenters = new[] { gap + WindowWidth / 2, Width - gap - WindowWidth / 2 };
            SouthMuralEnd = walls[0].Width * cellMeters;
            BandTop = MuralBottom + walls[0].Height * cellMeters;
            DoorLeft = SouthMuralEnd + DoorCasing;
            DoorRight = Width - DoorCasing;
            Root = new GameObject("Room").transform;
            WallFrames = new Transform[walls.Length];
        }

        public static Room Build(WallSpec[] walls, float cellMeters)
        {
            if (walls.Length != 4)
                throw new ArgumentException("The mural room has exactly four walls (south, west, north, east).");
            if (walls[1].Width != walls[3].Width)
                throw new ArgumentException($"The west and east murals differ: {walls[1].Width} and {walls[3].Width} cells.");
            foreach (WallSpec wall in walls)
            {
                if (wall.Height != walls[0].Height)
                    throw new ArgumentException($"{wall.Name}'s band isn't as tall as {walls[0].Name}'s.");
                if (MuralBottom + wall.Height * cellMeters + FrameWidth > WindowSill - 0.05f)
                    throw new ArgumentException($"{wall.Name}'s mural and its frame reach the windows.");
            }
            var room = new Room(walls, cellMeters);
            room.BuildShell();
            room.BuildFurnishings();
            room.BuildAreas();
            return room;
        }

        public Vector3 CellToWorld(int wall, Vector2 cell) =>
            WallFrames[wall].TransformPoint(cell.x * _cell, cell.y * _cell, 0f);

        void BuildShell()
        {
            if (DoorRight - DoorLeft < MinDoorWidth)
                throw new InvalidOperationException($"{_walls[0].Name}'s mural leaves only {DoorRight - DoorLeft:F2} m for the door.");
            WallFrames[0] = Frame("South frame", new Vector3(SouthMuralEnd, MuralBottom, 0f), Vector3.back);
            WallFrames[1] = Frame("West frame", new Vector3(0f, MuralBottom, 0f), Vector3.left);
            WallFrames[2] = Frame("North frame", new Vector3(0f, MuralBottom, Depth), Vector3.forward);
            WallFrames[3] = Frame("East frame", new Vector3(Width, MuralBottom, Depth), Vector3.right);

            // The walls' room-side faces: P outside the picture's box.
            const float T = Thickness, P = PieceThickness;
            float xw = -P, xe = Width + P, zs = -P, zn = Depth + P;
            float outerW = Width + 2 * (P + T), outerD = Depth + 2 * (P + T);
            Box("Floor", new Vector3(Width / 2, -T / 2, Depth / 2), new Vector3(outerW, T, outerD))
                .AddComponent<SetDownSurface>();
            Box("Ceiling", new Vector3(Width / 2, Height + T / 2, Depth / 2), new Vector3(outerW, T, outerD))
                .AddComponent<PastWallEdge>();
            Box("West wall", new Vector3(xw - T / 2, Height / 2, Depth / 2), new Vector3(T, Height, zn - zs))
                .AddComponent<WallSurface>().Wall = 1;
            Box("East wall", new Vector3(xe + T / 2, Height / 2, Depth / 2), new Vector3(T, Height, zn - zs))
                .AddComponent<WallSurface>().Wall = 3;

            // North wall, around the two windows; a pane-shaped collider fills each opening.
            float r = WindowWidth / 2;
            NorthWall("below the windows", xw - T, xe + T, 0f, WindowSill);
            NorthWall("above the windows", xw - T, xe + T, WindowTop, Height);
            float from = xw - T;
            foreach (float c in WindowCenters)
            {
                NorthWall("beside a window", from, c - r, WindowSill, WindowTop);
                from = c + r;
                Box("Window", new Vector3(c, (WindowSill + WindowTop) / 2, zn + 0.12f), new Vector3(WindowWidth, WindowTop - WindowSill, 0.06f))
                    .AddComponent<PastWallEdge>();
            }
            NorthWall("beside a window", from, xe + T, WindowSill, WindowTop);

            // South wall, around the door, and the door's frame (as deep as a piece, flush with the picture).
            Box("South wall", new Vector3((DoorLeft + xw - T) / 2, Height / 2, zs - T / 2), new Vector3(DoorLeft - xw + T, Height, T))
                .AddComponent<WallSurface>().Wall = 0;
            Box("South wall by the door", new Vector3((DoorRight + xe + T) / 2, Height / 2, zs - T / 2),
                new Vector3(xe + T - DoorRight, Height, T)).AddComponent<PastWallEdge>();
            Box("South wall above door", new Vector3((DoorLeft + DoorRight) / 2, (DoorTop + Height) / 2, zs - T / 2),
                new Vector3(DoorRight - DoorLeft, Height - DoorTop, T)).AddComponent<PastWallEdge>();
            Box("Door", new Vector3((DoorLeft + DoorRight) / 2, DoorTop / 2, zs - 0.04f), new Vector3(DoorRight - DoorLeft, DoorTop, 0.04f))
                .AddComponent<PastWallEdge>();
            float casingTop = DoorTop + DoorCasing;
            Box("Door frame left", new Vector3(SouthMuralEnd + DoorCasing / 2, casingTop / 2, -P / 2), new Vector3(DoorCasing, casingTop, P))
                .AddComponent<PastWallEdge>();
            Box("Door frame right", new Vector3(Width - DoorCasing / 2, casingTop / 2, -P / 2), new Vector3(DoorCasing, casingTop, P))
                .AddComponent<PastWallEdge>();
            Box("Door frame top", new Vector3((SouthMuralEnd + Width) / 2, DoorTop + DoorCasing / 2, -P / 2),
                new Vector3(Width - SouthMuralEnd, DoorCasing, P)).AddComponent<PastWallEdge>();

            // Mouldings: skirting (it stops at the door frame), the crown all round; a rail in every corner, floor to
            // ceiling.
            Moulding("Skirting", SkirtingHeight / 2, SkirtingHeight, SkirtingDepth, true);
            Moulding("Crown moulding", Height - CrownHeight / 2, CrownHeight, CrownDepth, false);
            foreach ((float x, float z) in new[] { (xw, zs), (xw, Depth), (Width, Depth), (Width, zs) })
                Box("Corner rail", new Vector3(x + P / 2, Height / 2, z + P / 2), new Vector3(P, Height, P))
                    .AddComponent<PastWallEdge>();
        }

        void NorthWall(string name, float x0, float x1, float y0, float y1)
        {
            if (x1 - x0 < 0.001f || y1 - y0 < 0.001f)
                return;
            Box("North wall " + name, new Vector3((x0 + x1) / 2, (y0 + y1) / 2, Depth + PieceThickness + Thickness / 2),
                new Vector3(x1 - x0, y1 - y0, Thickness)).AddComponent<WallSurface>().Wall = 2;
        }

        /// <summary>
        /// A moulding's collider along every wall (centre height, height, depth out from the wall); broken by the door,
        /// it stops at the door frame.
        /// </summary>
        Collider[] Moulding(string name, float y, float height, float depth, bool brokenByDoor)
        {
            const float P = PieceThickness;
            float xw = -P, xe = Width + P, zs = -P, zn = Depth + P;
            float southEnd = brokenByDoor ? SouthMuralEnd : xe;
            GameObject[] boxes =
            {
                Box(name + " north", new Vector3(Width / 2, y, zn - depth / 2), new Vector3(xe - xw, height, depth)),
                Box(name + " west", new Vector3(xw + depth / 2, y, Depth / 2), new Vector3(depth, height, zn - zs)),
                Box(name + " east", new Vector3(xe - depth / 2, y, Depth / 2), new Vector3(depth, height, zn - zs)),
                Box(name + " south", new Vector3((xw + southEnd) / 2, y, zs + depth / 2), new Vector3(southEnd - xw, height, depth))
            };
            var colliders = new Collider[boxes.Length];
            for (int i = 0; i < boxes.Length; i++)
            {
                boxes[i].AddComponent<PastWallEdge>();
                colliders[i] = boxes[i].GetComponent<Collider>();
            }
            return colliders;
        }

        /// <summary>
        /// The work table in the middle of the room, its length along the room's (x), and two drop cloths on the floor
        /// clear of it; the corners stay clear, so nothing stands between the player and the walls. Loose pieces start
        /// on the floor and on the table. The cloths are only drawn (RoomBake): pieces rest on the floor through them.
        /// The props are only spots here: RoomBake puts their models in the scene with mesh colliders (the table's
        /// legs and stretchers, so a piece can slide under it and lean on them).
        /// </summary>
        void BuildFurnishings()
        {
            var table = new PropSpot("table", new Vector3(Width / 2, 0f, Depth / 2), 0f, new Vector3(1.8f, 0.78f, 0.657f), true);
            Props.Add(table);
            Cloths.Add(new ClothSpot(new Vector2(1.9f, 3.8f), new Vector2(2.3f, 1.3f), -8f));
            Cloths.Add(new ClothSpot(new Vector2(4.3f, 1.15f), new Vector2(1.8f, 1.1f), 12f));
            foreach (PropSpot prop in Props)
            {
                Vector2[] footprint = Corners(new Vector2(prop.Base.x, prop.Base.z), new Vector2(prop.Size.x, prop.Size.z), prop.Yaw);
                bool byAWall = footprint.Any(c => c.x < NearWall || c.y < NearWall || c.x > Width - NearWall || c.y > Depth - NearWall);
                if (byAWall && prop.Size.y > BelowBand)
                    throw new InvalidOperationException($"The {prop.Model} ({prop.Size.y:F2} m) stands by a wall and reaches the band's frame.");
                foreach (ClothSpot cloth in Cloths)
                    if (Overlap(footprint, Corners(cloth.Center, cloth.Size + Vector2.one * 2f * ClothClearance, cloth.Yaw)))
                        throw new InvalidOperationException($"A drop cloth at {cloth.Center} reaches under the {prop.Model}.");
            }

            ScatterAreas.Add(new ScatterArea("Floor", FloorWallGap, FloorWallGap, Width - FloorWallGap, Depth - FloorWallGap));
            if (table.Yaw != 0f)
                throw new InvalidOperationException("The table's scatter area assumes it isn't turned.");
            ScatterAreas.Add(new ScatterArea("Table", table.Base.x - table.Size.x / 2 + 0.15f, table.Base.z - table.Size.z / 2 + 0.1f,
                table.Base.x + table.Size.x / 2 - 0.15f, table.Base.z + table.Size.z / 2 - 0.1f));
        }

        /// <summary>How far drop cloths stay from furniture.</summary>
        const float ClothClearance = 0.1f;

        /// <summary>A rectangle's corners on the floor (x, z), turned yaw degrees about the vertical (as Quaternion.Euler).</summary>
        static Vector2[] Corners(Vector2 center, Vector2 size, float yaw)
        {
            Quaternion turn = Quaternion.Euler(0f, yaw, 0f);
            return new[] { new Vector2(-1, -1), new Vector2(1, -1), new Vector2(1, 1), new Vector2(-1, 1) }.Select(s =>
            {
                Vector3 p = turn * new Vector3(s.x * size.x / 2, 0f, s.y * size.y / 2);
                return center + new Vector2(p.x, p.z);
            }).ToArray();
        }

        /// <summary>Whether two convex quads overlap (separating axes: their edges' normals).</summary>
        static bool Overlap(Vector2[] a, Vector2[] b)
        {
            foreach (Vector2[] quad in new[] { a, b })
                for (int i = 0; i < quad.Length; i++)
                {
                    Vector2 edge = quad[(i + 1) % quad.Length] - quad[i];
                    var axis = new Vector2(-edge.y, edge.x);
                    float aMin = a.Min(p => Vector2.Dot(p, axis)), aMax = a.Max(p => Vector2.Dot(p, axis));
                    float bMin = b.Min(p => Vector2.Dot(p, axis)), bMax = b.Max(p => Vector2.Dot(p, axis));
                    if (aMax <= bMin || bMax <= aMin)
                        return false;
                }
            return true;
        }

        /// <summary>
        /// Free wall rows below and above each band, minus every solid box (not a wall) that stands within ObstacleReach
        /// in front of the wall or is set into it: the mouldings, the windows.
        /// </summary>
        void BuildAreas()
        {
            Physics.SyncTransforms(); // the boxes' collider bounds
            int below = Mathf.FloorToInt((MuralBottom - LowestSticker) / _cell + 1e-3f);
            Areas = new WallArea[_walls.Length];
            for (int w = 0; w < _walls.Length; w++)
            {
                Transform frame = WallFrames[w];
                int above = Mathf.FloorToInt((HighestSticker - BandTop) / _cell + 1e-3f);
                var obstacles = new List<Rect>();
                foreach (Collider collider in Root.GetComponentsInChildren<Collider>())
                {
                    if (collider.TryGetComponent(out WallSurface _))
                        continue;
                    Bounds b = collider.bounds;
                    Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
                    for (int corner = 0; corner < 8; corner++)
                    {
                        Vector3 p = frame.InverseTransformPoint(new Vector3(
                            (corner & 1) == 0 ? b.min.x : b.max.x,
                            (corner & 2) == 0 ? b.min.y : b.max.y,
                            (corner & 4) == 0 ? b.min.z : b.max.z));
                        min = Vector3.Min(min, p);
                        max = Vector3.Max(max, p);
                    }
                    if (max.z < -ObstacleReach || min.z > PieceThickness + Thickness)
                        continue;
                    obstacles.Add(Rect.MinMaxRect(min.x - ObstacleMargin, min.y - ObstacleMargin,
                        max.x + ObstacleMargin, max.y + ObstacleMargin));
                }
                float cell = _cell;
                Areas[w] = new WallArea(_walls[w], below, above, (x, y) =>
                {
                    var square = new Rect(x * cell, y * cell, cell, cell);
                    foreach (Rect obstacle in obstacles)
                        if (obstacle.Overlaps(square))
                            return false;
                    return true;
                });
            }
        }

        Transform Frame(string name, Vector3 origin, Vector3 intoWall)
        {
            var frame = new GameObject(name).transform;
            frame.SetParent(Root, false);
            frame.position = origin;
            frame.rotation = Quaternion.LookRotation(intoWall, Vector3.up);
            return frame;
        }

        /// <summary>An invisible box collider (the room's look is baked into the scene; see the class summary).</summary>
        GameObject Box(string name, Vector3 center, Vector3 size)
        {
            var box = new GameObject(name);
            box.transform.SetParent(Root, false);
            box.transform.position = center;
            box.AddComponent<BoxCollider>().size = size;
            return box;
        }
    }
}
