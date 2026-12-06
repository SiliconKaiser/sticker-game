using System;
using System.Collections.Generic;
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

    /// <summary>Marks a collider whose top can hold loose stickers (floor, bed, desk, shelf).</summary>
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
        /// <summary>Which colour map (props with variants: the paint tins), or null for the model's own.</summary>
        public readonly string Variant;
        public readonly Vector3 Base;
        public readonly float Yaw;
        /// <summary>Width (x), height (y) and depth (z) before turning.</summary>
        public readonly Vector3 Size;
        public readonly bool HoldsStickers;

        public PropSpot(string model, string variant, Vector3 at, float yaw, Vector3 size, bool holdsStickers)
        {
            Model = model;
            Variant = variant;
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
    /// to corner (on the south wall from beside the door). The room's size follows from the walls; it is 3.8 m tall, with
    /// two arched windows above the band on the north wall. Each wall gets a frame transform: origin at its cell (0, 0)
    /// corner, x to the right and y up as seen from inside, z into the wall. Misplaced stickers can also go on the free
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
        public const float DoorWidth = 0.86f, DoorTop = 2.04f, DoorToCorner = 0.06f;
        /// <summary>The north windows: width, sill height, where the arch springs (its radius is half the width).</summary>
        public const float WindowWidth = 1.1f, WindowSill = 2.15f, WindowSpring = 3.0f;
        public const float WindowTop = WindowSpring + WindowWidth / 2;
        /// <summary>Mouldings: skirting (height, depth), the dado rail right under the band (height, depth), crown.</summary>
        public const float SkirtingHeight = 0.175f, SkirtingDepth = 0.02f;
        public const float RailHeight = 0.10f, RailDepth = 0.032f;
        public const float CrownHeight = 0.17f, CrownDepth = 0.15f;
        /// <summary>Furniture this close to a wall must stay below the dado rail.</summary>
        const float NearWall = 0.3f;
        /// <summary>Furniture against a wall must stay this far below the mural band.</summary>
        const float BelowBand = MuralBottom - RailHeight - 0.02f;
        /// <summary>Free wall for stickers: from this high (clear of the skirting) up to this high.</summary>
        const float LowestSticker = SkirtingHeight + 0.015f, HighestSticker = 2.4f;
        /// <summary>Anything within this distance in front of a wall (or set into it) keeps stickers off that part.</summary>
        const float ObstacleReach = 0.06f, ObstacleMargin = 0.01f;
        /// <summary>How close to the walls scattered pieces' centres come (most pieces reach less than this from their centre).</summary>
        const float FloorWallGap = 0.16f;
        /// <summary>Drop cloths' collider top: their wrinkles stay below it.</summary>
        public const float ClothTop = 0.01f;

        public readonly float Width;  // x
        public readonly float Depth;  // z
        public readonly Transform Root;
        public readonly Transform[] WallFrames;
        /// <summary>Per wall, where stickers can go: the band plus the free wall above and below it.</summary>
        public WallArea[] Areas { get; private set; }
        public readonly List<ScatterArea> ScatterAreas = new List<ScatterArea>();
        public readonly Vector3 PlayerStart;
        public readonly float PlayerStartYaw = -40f;
        /// <summary>The north windows' middles (x), with equal wall either side of and between them.</summary>
        public readonly float[] WindowCenters;
        public readonly float DoorLeft, DoorRight;
        /// <summary>Where the south mural ends (the south-west corner is x = 0).</summary>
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
            DoorRight = Width - DoorToCorner;
            DoorLeft = DoorRight - DoorWidth;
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
                if (MuralBottom + wall.Height * cellMeters > WindowSill - 0.1f)
                    throw new ArgumentException($"{wall.Name}'s mural reaches the windows.");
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
            if (DoorLeft < SouthMuralEnd + 0.03f)
                throw new InvalidOperationException($"{_walls[0].Name}'s mural leaves no room for the door.");
            WallFrames[0] = Frame("South frame", new Vector3(SouthMuralEnd, MuralBottom, 0f), Vector3.back);
            WallFrames[1] = Frame("West frame", new Vector3(0f, MuralBottom, 0f), Vector3.left);
            WallFrames[2] = Frame("North frame", new Vector3(0f, MuralBottom, Depth), Vector3.forward);
            WallFrames[3] = Frame("East frame", new Vector3(Width, MuralBottom, Depth), Vector3.right);

            const float T = Thickness;
            Box("Floor", new Vector3(Width / 2, -T / 2, Depth / 2), new Vector3(Width + 2 * T, T, Depth + 2 * T))
                .AddComponent<SetDownSurface>();
            Box("Ceiling", new Vector3(Width / 2, Height + T / 2, Depth / 2), new Vector3(Width + 2 * T, T, Depth + 2 * T))
                .AddComponent<PastWallEdge>();
            Box("West wall", new Vector3(-T / 2, Height / 2, Depth / 2), new Vector3(T, Height, Depth))
                .AddComponent<WallSurface>().Wall = 1;
            Box("East wall", new Vector3(Width + T / 2, Height / 2, Depth / 2), new Vector3(T, Height, Depth))
                .AddComponent<WallSurface>().Wall = 3;

            // North wall, around the two windows; a pane-shaped collider fills each opening.
            float z = Depth + T / 2, r = WindowWidth / 2;
            NorthWall("below the windows", -T, Width + T, 0f, WindowSill);
            NorthWall("above the windows", -T, Width + T, WindowTop, Height);
            float from = -T;
            foreach (float c in WindowCenters)
            {
                NorthWall("beside a window", from, c - r, WindowSill, WindowTop);
                from = c + r;
                Box("Window", new Vector3(c, (WindowSill + WindowTop) / 2, Depth + 0.12f), new Vector3(WindowWidth, WindowTop - WindowSill, 0.06f))
                    .AddComponent<PastWallEdge>();
            }
            NorthWall("beside a window", from, Width + T, WindowSill, WindowTop);

            // South wall, around the door.
            Box("South wall", new Vector3((DoorLeft - T) / 2, Height / 2, -T / 2), new Vector3(DoorLeft + T, Height, T))
                .AddComponent<WallSurface>().Wall = 0;
            Box("South wall by the door", new Vector3((DoorRight + Width + T) / 2, Height / 2, -T / 2),
                new Vector3(Width + T - DoorRight, Height, T)).AddComponent<PastWallEdge>();
            Box("South wall above door", new Vector3((DoorLeft + DoorRight) / 2, (DoorTop + Height) / 2, -T / 2),
                new Vector3(DoorRight - DoorLeft, Height - DoorTop, T)).AddComponent<PastWallEdge>();
            Box("Door", new Vector3((DoorLeft + DoorRight) / 2, DoorTop / 2, -0.04f), new Vector3(DoorRight - DoorLeft, DoorTop, 0.04f))
                .AddComponent<PastWallEdge>();

            // Mouldings: skirting and the dado rail (both broken by the door), the crown all round.
            Moulding("Skirting", SkirtingHeight / 2, SkirtingHeight, SkirtingDepth, true);
            Moulding("Dado rail", MuralBottom - RailHeight / 2, RailHeight, RailDepth, true);
            Moulding("Crown moulding", Height - CrownHeight / 2, CrownHeight, CrownDepth, false);
        }

        void NorthWall(string name, float x0, float x1, float y0, float y1)
        {
            if (x1 - x0 < 0.001f || y1 - y0 < 0.001f)
                return;
            Box("North wall " + name, new Vector3((x0 + x1) / 2, (y0 + y1) / 2, Depth + Thickness / 2),
                new Vector3(x1 - x0, y1 - y0, Thickness)).AddComponent<WallSurface>().Wall = 2;
        }

        /// <summary>A moulding's collider along every wall (centre height, height, depth out from the wall).</summary>
        void Moulding(string name, float y, float height, float depth, bool brokenByDoor)
        {
            Box(name + " north", new Vector3(Width / 2, y, Depth - depth / 2), new Vector3(Width, height, depth)).AddComponent<PastWallEdge>();
            Box(name + " west", new Vector3(depth / 2, y, Depth / 2), new Vector3(depth, height, Depth)).AddComponent<PastWallEdge>();
            Box(name + " east", new Vector3(Width - depth / 2, y, Depth / 2), new Vector3(depth, height, Depth)).AddComponent<PastWallEdge>();
            float southEnd = brokenByDoor ? DoorLeft - 0.07f : Width;
            Box(name + " south", new Vector3(southEnd / 2, y, depth / 2), new Vector3(southEnd, height, depth)).AddComponent<PastWallEdge>();
        }

        /// <summary>
        /// Two drop cloths on the floor, the work table, and a few props in the corners by the windows' wall (a crate and
        /// a stool in the north-east, a bucket and paint tins in the north-west). Loose stickers start on the floor (the
        /// cloths and the table catch those that land on them) and on the table.
        /// </summary>
        void BuildFurnishings()
        {
            Cloths.Add(new ClothSpot(new Vector2(1.9f, 3.1f), new Vector2(2.3f, 1.6f), -8f));
            Cloths.Add(new ClothSpot(new Vector2(4.4f, 1.3f), new Vector2(1.9f, 1.4f), 14f));
            foreach (ClothSpot cloth in Cloths)
            {
                var go = Box("Drop cloth", new Vector3(cloth.Center.x, ClothTop / 2, cloth.Center.y), new Vector3(cloth.Size.x, ClothTop, cloth.Size.y));
                go.transform.rotation = Quaternion.Euler(0f, cloth.Yaw, 0f);
                go.AddComponent<SetDownSurface>();
            }

            var table = new PropSpot("table", null, new Vector3(3.6f, 0f, 3.0f), 90f, new Vector3(1.8f, 0.78f, 0.657f), true);
            Props.Add(table);
            Props.Add(new PropSpot("crate", null, new Vector3(5.65f, 0f, 4.55f), 180f, new Vector3(0.825f, 0.35f, 0.409f), true));
            Props.Add(new PropSpot("stool", null, new Vector3(5.75f, 0f, 3.7f), -80f, new Vector3(0.608f, 0.42f, 0.418f), true));
            Props.Add(new PropSpot("bucket", null, new Vector3(0.5f, 0f, 4.45f), 0f, new Vector3(0.615f, 0.35f, 0.616f), false));
            var tin = new Vector3(0.211f, 0.255f, 0.211f);
            Props.Add(new PropSpot("tin", "tin-0", new Vector3(0.95f, 0f, 4.6f), -30f, tin, false));
            Props.Add(new PropSpot("tin", "tin-1", new Vector3(1.2f, 0f, 4.45f), -110f, tin, false));
            Props.Add(new PropSpot("tin", "tin-2", new Vector3(0.55f, 0f, 3.95f), -200f, tin, false));
            foreach (PropSpot prop in Props)
            {
                var go = Box(prop.Model, prop.Base + Vector3.up * (prop.Size.y / 2), prop.Size);
                go.transform.rotation = prop.Rotation;
                Physics.SyncTransforms();
                if (prop.HoldsStickers)
                    go.AddComponent<SetDownSurface>();
                Bounds footprint = go.GetComponent<BoxCollider>().bounds;
                bool byAWall = footprint.min.x < NearWall || footprint.min.z < NearWall ||
                               footprint.max.x > Width - NearWall || footprint.max.z > Depth - NearWall;
                if (byAWall && prop.Size.y > BelowBand)
                    throw new InvalidOperationException($"The {prop.Model} ({prop.Size.y:F2} m) stands by a wall and reaches the dado rail.");
            }

            ScatterAreas.Add(new ScatterArea("Floor", FloorWallGap, FloorWallGap, Width - FloorWallGap, Depth - FloorWallGap));
            // The table turned a quarter: its length runs along z.
            ScatterAreas.Add(new ScatterArea("Table", table.Base.x - table.Size.z / 2 + 0.1f, table.Base.z - table.Size.x / 2 + 0.15f,
                table.Base.x + table.Size.z / 2 - 0.1f, table.Base.z + table.Size.x / 2 - 0.15f));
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
                float bandTop = MuralBottom + _walls[w].Height * _cell;
                int above = Mathf.FloorToInt((HighestSticker - bandTop) / _cell + 1e-3f);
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
                    if (max.z < -ObstacleReach || min.z > Thickness)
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
