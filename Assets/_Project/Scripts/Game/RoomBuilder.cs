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

    /// <summary>
    /// Builds the mural room from its four walls: the strip runs around the room in reading order, starting beside the
    /// door (south, west, north, east), 0.75–1.95 m above the floor (centred on the wall, a little below standing eye height), from corner to corner (on the
    /// south wall from beside the door). The band is painted a lighter shade with a thin trim line along its top and
    /// bottom, so it reads apart from the free wall around it. The room's size follows from the walls. Furniture stays below the band or away from the walls. Each wall gets a frame transform: origin at
    /// its cell (0, 0) corner, x to the right and y up as seen from inside, z into the wall. Misplaced stickers can also
    /// go on the free wall above and below the band (Areas): from just above the skirting to just below the ceiling,
    /// minus whatever stands against the wall or is cut into it.
    /// </summary>
    public sealed class Room
    {
        public const float Height = 2.7f;
        public const float MuralBottom = 0.75f;
        /// <summary>Furniture against a wall must stay this far below the mural band.</summary>
        const float BelowBand = MuralBottom - 0.02f;
        const float Thickness = 0.1f;
        const float DoorWidth = 0.86f, DoorTop = 2.04f, DoorToCorner = 0.06f;
        /// <summary>Free wall for stickers: from this high (clear of the skirting) to this far below the ceiling.</summary>
        const float LowestSticker = 0.11f, CeilingGap = 0.03f;
        /// <summary>Anything within this distance in front of a wall (or set into it) keeps stickers off that part.</summary>
        const float ObstacleReach = 0.06f, ObstacleMargin = 0.01f;
        /// <summary>How close to the walls scattered pieces' centres come (most pieces reach less than this from their centre).</summary>
        const float FloorWallGap = 0.16f;

        public readonly float Width;  // x
        public readonly float Depth;  // z
        public readonly Transform Root;
        public readonly Transform[] WallFrames;
        /// <summary>Per wall, where stickers can go: the band plus the free wall above and below it.</summary>
        public WallArea[] Areas { get; private set; }
        public readonly List<ScatterArea> ScatterAreas = new List<ScatterArea>();
        public readonly Vector3 PlayerStart;
        public readonly float PlayerStartYaw = -40f;

        readonly float _cell;
        readonly WallSpec[] _walls;

        static readonly Color WallGray = new Color(0.62f, 0.63f, 0.65f);
        static readonly Color BandPaint = new Color(0.74f, 0.74f, 0.72f);
        static readonly Color TrimPaint = new Color(0.95f, 0.94f, 0.9f);

        Room(WallSpec[] walls, float cellMeters)
        {
            _walls = walls;
            _cell = cellMeters;
            Width = walls[2].Width * cellMeters;
            Depth = walls[1].Width * cellMeters;
            PlayerStart = new Vector3(Width - 0.6f, 0f, 0.7f);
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
                if (MuralBottom + wall.Height * cellMeters > Height - 0.3f)
                    throw new ArgumentException($"{wall.Name}'s mural is too tall for the room.");
            var room = new Room(walls, cellMeters);
            room.BuildShell();
            room.BuildFurniture();
            room.BuildLights();
            room.BuildAreas();
            return room;
        }

        public Vector3 CellToWorld(int wall, Vector2 cell) =>
            WallFrames[wall].TransformPoint(cell.x * _cell, cell.y * _cell, 0f);

        void BuildShell()
        {
            // The south mural runs from beside the door (its left end, seen from inside) to the south-west corner.
            float southMuralEnd = _walls[0].Width * _cell;
            float doorRight = Width - DoorToCorner, doorLeft = doorRight - DoorWidth;
            if (doorLeft < southMuralEnd + 0.03f)
                throw new InvalidOperationException($"{_walls[0].Name}'s mural leaves no room for the door.");
            WallFrames[0] = Frame("South frame", new Vector3(southMuralEnd, MuralBottom, 0f), Vector3.back);
            WallFrames[1] = Frame("West frame", new Vector3(0f, MuralBottom, 0f), Vector3.left);
            WallFrames[2] = Frame("North frame", new Vector3(0f, MuralBottom, Depth), Vector3.forward);
            WallFrames[3] = Frame("East frame", new Vector3(Width, MuralBottom, Depth), Vector3.right);
            PaintBands();

            Material wall = Materials.Solid(WallGray, 0.05f);
            Material floor = Materials.Solid(new Color(0.78f, 0.58f, 0.38f), 0.3f);
            Material ceiling = Materials.Solid(new Color(0.96f, 0.95f, 0.92f), 0.05f);

            var floorBox = Box("Floor", new Vector3(Width / 2, -Thickness / 2, Depth / 2),
                new Vector3(Width + 2 * Thickness, Thickness, Depth + 2 * Thickness), floor);
            floorBox.AddComponent<SetDownSurface>();
            Box("Ceiling", new Vector3(Width / 2, Height + Thickness / 2, Depth / 2),
                new Vector3(Width + 2 * Thickness, Thickness, Depth + 2 * Thickness), ceiling).AddComponent<PastWallEdge>();

            Box("West wall", new Vector3(-Thickness / 2, Height / 2, Depth / 2),
                new Vector3(Thickness, Height, Depth), wall).AddComponent<WallSurface>().Wall = 1;
            Box("North wall", new Vector3(Width / 2, Height / 2, Depth + Thickness / 2),
                new Vector3(Width + 2 * Thickness, Height, Thickness), wall).AddComponent<WallSurface>().Wall = 2;

            // East wall, around a window above the band.
            float windowLow = MuralBottom + _walls[3].Height * _cell + 0.15f, windowHigh = Height - 0.18f;
            float windowNear = Depth / 2 - 0.7f, windowFar = Depth / 2 + 0.7f;
            float x = Width + Thickness / 2;
            EastWall("below window", x, 0f, windowLow, 0f, Depth, wall);
            EastWall("above window", x, windowHigh, Height, 0f, Depth, wall);
            EastWall("left of window", x, windowLow, windowHigh, windowFar, Depth, wall);
            EastWall("right of window", x, windowLow, windowHigh, 0f, windowNear, wall);
            BuildWindow(windowNear, windowFar, windowLow, windowHigh);

            // South wall, around the door.
            Box("South wall", new Vector3((doorLeft - Thickness) / 2, Height / 2, -Thickness / 2),
                new Vector3(doorLeft + Thickness, Height, Thickness), wall).AddComponent<WallSurface>().Wall = 0;
            Box("South wall by the door", new Vector3((doorRight + Width + Thickness) / 2, Height / 2, -Thickness / 2),
                new Vector3(Width + Thickness - doorRight, Height, Thickness), wall).AddComponent<PastWallEdge>();
            Box("South wall above door", new Vector3((doorLeft + doorRight) / 2, (DoorTop + Height) / 2, -Thickness / 2),
                new Vector3(doorRight - doorLeft, Height - DoorTop, Thickness), wall).AddComponent<PastWallEdge>();
            Box("Door", new Vector3((doorLeft + doorRight) / 2, DoorTop / 2, -0.02f),
                new Vector3(doorRight - doorLeft, DoorTop, 0.04f), Materials.Solid(new Color(0.95f, 0.82f, 0.55f), 0.3f))
                .AddComponent<PastWallEdge>();
            Box("Door handle", new Vector3(doorLeft + 0.1f, 1.0f, 0.02f), new Vector3(0.12f, 0.03f, 0.04f),
                Materials.Solid(new Color(0.95f, 0.75f, 0.1f), 0.8f)).AddComponent<PastWallEdge>();

            Material skirting = Materials.Solid(new Color(0.98f, 0.98f, 0.98f), 0.2f);
            Box("Skirting north", new Vector3(Width / 2, 0.04f, Depth - 0.008f), new Vector3(Width, 0.08f, 0.016f), skirting)
                .AddComponent<PastWallEdge>();
            Box("Skirting west", new Vector3(0.008f, 0.04f, Depth / 2), new Vector3(0.016f, 0.08f, Depth), skirting)
                .AddComponent<PastWallEdge>();
            Box("Skirting east", new Vector3(Width - 0.008f, 0.04f, Depth / 2), new Vector3(0.016f, 0.08f, Depth), skirting)
                .AddComponent<PastWallEdge>();
            Box("Skirting south", new Vector3(doorLeft / 2, 0.04f, 0.008f), new Vector3(doorLeft, 0.08f, 0.016f), skirting)
                .AddComponent<PastWallEdge>();
        }

        /// <summary>The band's paint: a lighter panel behind the mural and a trim line along its top and bottom.</summary>
        void PaintBands()
        {
            const float PaintLift = 0.0003f, TrimLift = 0.0004f, Trim = 0.012f;
            Material band = Materials.Solid(BandPaint, 0.05f);
            Material trim = Materials.Solid(TrimPaint, 0.2f);
            for (int w = 0; w < _walls.Length; w++)
            {
                float width = _walls[w].Width * _cell, height = _walls[w].Height * _cell;
                Paint(w, "Mural band", new Rect(0f, 0f, width, height), PaintLift, band);
                Paint(w, "Mural band trim top", new Rect(0f, height, width, Trim), TrimLift, trim);
                Paint(w, "Mural band trim bottom", new Rect(0f, -Trim, width, Trim), TrimLift, trim);
            }
        }

        /// <summary>A flat quad on a wall (wall-frame metres), facing into the room, with no collider.</summary>
        void Paint(int wall, string name, Rect rect, float lift, Material material)
        {
            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            UnityEngine.Object.DestroyImmediate(quad.GetComponent<Collider>());
            quad.name = $"{name} ({_walls[wall].Name})";
            quad.transform.SetParent(WallFrames[wall], false);
            quad.transform.localPosition = new Vector3(rect.center.x, rect.center.y, -lift);
            quad.transform.localScale = new Vector3(rect.width, rect.height, 1f);
            var renderer = quad.GetComponent<Renderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        void EastWall(string name, float x, float yLow, float yHigh, float zLow, float zHigh, Material material)
        {
            if (yHigh - yLow < 0.001f || zHigh - zLow < 0.001f)
                return;
            Box("East wall " + name, new Vector3(x, (yLow + yHigh) / 2, (zLow + zHigh) / 2),
                new Vector3(Thickness, yHigh - yLow, zHigh - zLow), material).AddComponent<WallSurface>().Wall = 3;
        }

        /// <summary>
        /// The window in the east wall's opening: sky at the back, glazing bars, a sill, and a frame lining the opening.
        /// No two parts share a face plane with each other or with the wall (coplanar faces flicker): the lining sits
        /// inside the opening and stands 2 mm proud of the wall, the bars and lining stop short of the sky.
        /// </summary>
        void BuildWindow(float zLow, float zHigh, float yLow, float yHigh)
        {
            const float Lining = 0.01f, Proud = 0.002f;
            var parts = new List<GameObject>();
            Material frame = Materials.Solid(Color.white, 0.4f);
            float zMid = (zLow + zHigh) / 2, yMid = (yLow + yHigh) / 2;
            float liningDepth = Thickness * 0.8f + Proud, liningX = Width - Proud + liningDepth / 2;
            parts.Add(Box("Window sky", new Vector3(Width + Thickness * 0.9f, yMid, zMid),
                new Vector3(0.01f, yHigh - yLow, zHigh - zLow), Materials.Solid(new Color(0.55f, 0.78f, 1f), 0f, 1.4f)));
            parts.Add(Box("Window sill", new Vector3(Width + 0.02f, yLow - 0.01f, zMid), new Vector3(0.14f, 0.03f, zHigh - zLow + 0.1f),
                frame));
            // The bars cross with their faces 1 mm apart.
            parts.Add(Box("Window bar vertical", new Vector3(Width + Thickness * 0.6f, (yLow + yHigh - Lining) / 2, zMid),
                new Vector3(0.03f, yHigh - yLow - Lining, 0.04f), frame));
            parts.Add(Box("Window bar horizontal", new Vector3(Width + Thickness * 0.6f + 0.001f, yMid, zMid),
                new Vector3(0.028f, 0.04f, zHigh - zLow - 2 * Lining), frame));
            parts.Add(Box("Window lining top", new Vector3(liningX, yHigh - Lining / 2, zMid),
                new Vector3(liningDepth, Lining, zHigh - zLow), frame));
            parts.Add(Box("Window lining left", new Vector3(liningX, (yLow + yHigh - Lining) / 2, zHigh - Lining / 2),
                new Vector3(liningDepth, yHigh - yLow - Lining, Lining), frame));
            parts.Add(Box("Window lining right", new Vector3(liningX, (yLow + yHigh - Lining) / 2, zLow + Lining / 2),
                new Vector3(liningDepth, yHigh - yLow - Lining, Lining), frame));
            foreach (GameObject part in parts)
                part.AddComponent<PastWallEdge>();
        }

        void BuildFurniture()
        {
            // A bed along the north wall, under the band.
            const float bedLeft = 0.25f, bedRight = 2.25f;
            float bedFront = Depth - 1.0f, bedMid = (bedLeft + bedRight) / 2, bedZ = (bedFront + Depth) / 2;
            Box("Bed frame", new Vector3(bedMid, 0.16f, bedZ), new Vector3(bedRight - bedLeft, 0.32f, Depth - bedFront - 0.01f),
                Materials.Solid(new Color(0.2f, 0.45f, 0.85f), 0.35f));
            Box("Mattress", new Vector3(bedMid, 0.41f, bedZ), new Vector3(bedRight - bedLeft - 0.04f, 0.18f, Depth - bedFront - 0.05f),
                Materials.Solid(new Color(0.97f, 0.96f, 0.93f), 0.1f)).AddComponent<SetDownSurface>();
            Box("Blanket", new Vector3(bedMid + 0.22f, 0.515f, bedZ), new Vector3(bedRight - bedLeft - 0.46f, 0.03f, Depth - bedFront - 0.02f),
                Materials.Solid(new Color(1f, 0.78f, 0.15f), 0.1f)).AddComponent<SetDownSurface>();
            var pillow = Box("Pillow", new Vector3(bedLeft + 0.25f, 0.55f, bedZ + 0.05f), new Vector3(0.36f, 0.1f, 0.6f),
                Materials.Solid(new Color(1f, 0.65f, 0.75f), 0.1f));
            CheckBelowBand(pillow);
            ScatterAreas.Add(new ScatterArea("Bed", bedLeft + 0.5f, bedFront + 0.15f, bedRight - 0.15f, Depth - 0.15f));

            // A low toy bench against the west wall, with a few blocks.
            const float benchDepth = 0.34f, benchHeight = 0.34f;
            float benchNear = Depth / 2 - 0.8f, benchFar = Depth / 2 + 0.8f, benchMid = (benchNear + benchFar) / 2;
            Material green = Materials.Solid(new Color(0.35f, 0.75f, 0.35f), 0.3f);
            var benchTop = Box("Bench top", new Vector3(benchDepth / 2, benchHeight - 0.015f, benchMid),
                new Vector3(benchDepth, 0.03f, benchFar - benchNear), green);
            benchTop.AddComponent<SetDownSurface>();
            Box("Bench body", new Vector3(benchDepth / 2 + 0.01f, (benchHeight - 0.03f) / 2, benchMid),
                new Vector3(benchDepth - 0.02f, benchHeight - 0.03f, benchFar - benchNear), Materials.Solid(new Color(0.55f, 0.85f, 0.5f), 0.3f));
            Box("Toy block red", new Vector3(0.15f, benchHeight + 0.04f, benchFar - 0.15f), new Vector3(0.08f, 0.08f, 0.08f), Materials.Solid(new Color(0.95f, 0.2f, 0.25f), 0.5f));
            Box("Toy block blue", new Vector3(0.2f, benchHeight + 0.03f, benchFar - 0.27f), new Vector3(0.06f, 0.06f, 0.06f), Materials.Solid(new Color(0.2f, 0.4f, 0.95f), 0.5f));
            CheckBelowBand(benchTop);
            ScatterAreas.Add(new ScatterArea("Bench", 0.08f, benchNear + 0.1f, benchDepth - 0.08f, benchFar - 0.4f));

            // A play table with two stools, in the middle of the room (on the rug's east end), well clear of the walls.
            const float tableHeight = 0.52f;
            var table = new Rect(Width / 2 + 0.2f, Depth / 2 - 0.15f, 1.0f, 0.7f);
            Material red = Materials.Solid(new Color(0.9f, 0.25f, 0.2f), 0.4f);
            Box("Table top", new Vector3(table.center.x, tableHeight - 0.02f, table.center.y),
                new Vector3(table.width, 0.04f, table.height), red).AddComponent<SetDownSurface>();
            foreach (float lx in new[] { table.xMin + 0.04f, table.xMax - 0.04f })
            foreach (float lz in new[] { table.yMin + 0.04f, table.yMax - 0.04f })
                Box("Table leg", new Vector3(lx, (tableHeight - 0.04f) / 2, lz), new Vector3(0.04f, tableHeight - 0.04f, 0.04f), red);
            Material orange = Materials.Solid(new Color(1f, 0.55f, 0.15f), 0.3f);
            Box("Stool", new Vector3(table.center.x - 0.25f, 0.15f, table.yMin - 0.25f), new Vector3(0.3f, 0.3f, 0.3f), orange);
            Box("Stool", new Vector3(table.center.x + 0.25f, 0.15f, table.yMax + 0.25f), new Vector3(0.3f, 0.3f, 0.3f), orange);
            ScatterAreas.Add(new ScatterArea("Table", table.xMin + 0.1f, table.yMin + 0.1f, table.xMax - 0.1f, table.yMax - 0.1f));

            // Rug.
            var rug = Box("Rug", new Vector3(Width / 2 - 0.4f, 0.005f, Depth / 2 - 0.2f), new Vector3(2.4f, 0.01f, 1.7f), Materials.Solid(new Color(0.2f, 0.7f, 0.75f), 0.05f));
            rug.AddComponent<SetDownSurface>();
            var rugInner = Box("Rug pattern", new Vector3(Width / 2 - 0.4f, 0.011f, Depth / 2 - 0.2f), new Vector3(1.7f, 0.002f, 1.0f), Materials.Solid(new Color(0.95f, 0.45f, 0.6f), 0.05f));
            rugInner.AddComponent<SetDownSurface>();

            // Floor: all of it up to FloorWallGap from the walls (pieces that land on the table or bench end up on them),
            // and beside the bed.
            ScatterAreas.Insert(0, new ScatterArea("Floor", FloorWallGap, FloorWallGap, Width - FloorWallGap, bedFront - 0.12f));
            ScatterAreas.Insert(1, new ScatterArea("Floor by the bed", bedRight + 0.12f, bedFront, Width - FloorWallGap, Depth - FloorWallGap));
        }

        /// <summary>
        /// Free wall rows below and above each band, minus every solid box (not a wall) that stands within ObstacleReach
        /// in front of the wall or is set into it: furniture, skirting, the window and its sill. (The band's paint has no
        /// collider.)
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
                int above = Mathf.FloorToInt((Height - CeilingGap - bandTop) / _cell + 1e-3f);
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

        static void CheckBelowBand(GameObject furniture)
        {
            float top = furniture.GetComponent<Renderer>().bounds.max.y;
            if (top > BelowBand)
                throw new InvalidOperationException($"{furniture.name} ({top:F2} m) reaches into the mural band.");
        }

        void BuildLights()
        {
            var ambient = new UnityEngine.Rendering.SphericalHarmonicsL2();
            ambient.AddAmbientLight(new Color(0.5f, 0.49f, 0.5f));
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.5f, 0.49f, 0.5f);
            RenderSettings.ambientProbe = ambient;
            RenderSettings.skybox = null;

            // Two ceiling lamps shine down and out (wide spots), so the ceiling right above them doesn't blow out.
            foreach (float lampX in new[] { Width * 0.3f, Width * 0.7f })
            {
                Light ceiling = PointLight("Ceiling light", new Vector3(lampX, Height - 0.12f, Depth / 2),
                    new Color(1f, 0.94f, 0.85f), 3.6f, 9f);
                ceiling.type = LightType.Spot;
                ceiling.spotAngle = 165f;
                ceiling.innerSpotAngle = 90f;
                ceiling.transform.rotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);
                Box("Ceiling lamp", new Vector3(lampX, Height - 0.05f, Depth / 2), new Vector3(0.4f, 0.08f, 0.4f),
                    Materials.Solid(new Color(1f, 0.97f, 0.9f), 0f, 1.5f));
            }
            PointLight("Window light", new Vector3(Width - 0.6f, 2.0f, Depth / 2), new Color(0.75f, 0.85f, 1f), 0.9f, 4f);
        }

        Light PointLight(string name, Vector3 position, Color color, float intensity, float range)
        {
            var light = new GameObject(name).AddComponent<Light>();
            light.transform.SetParent(Root, false);
            light.transform.position = position;
            light.type = LightType.Point;
            light.color = color;
            light.intensity = intensity;
            light.range = range;
            light.shadows = LightShadows.None;
            return light;
        }

        Transform Frame(string name, Vector3 origin, Vector3 intoWall)
        {
            var frame = new GameObject(name).transform;
            frame.SetParent(Root, false);
            frame.position = origin;
            frame.rotation = Quaternion.LookRotation(intoWall, Vector3.up);
            return frame;
        }

        GameObject Box(string name, Vector3 center, Vector3 size, Material material)
        {
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = name;
            box.transform.SetParent(Root, false);
            box.transform.position = center;
            box.transform.localScale = size;
            box.GetComponent<Renderer>().sharedMaterial = material;
            return box;
        }
    }
}
