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
    /// Builds the children's room from the level's walls: gray walls, colorful furniture placed where the walls'
    /// obstacles are, lights. Each mural wall gets a frame transform: origin at its cell (0, 0) corner, x to the right
    /// and y up as seen from inside, z into the wall.
    /// </summary>
    public sealed class Room
    {
        public const float Width = 4.0f;  // x
        public const float Depth = 3.6f;  // z
        public const float Height = 2.5f;
        public const float MuralBottom = 0.10f;
        public const float MuralInset = 0.05f;
        const float Thickness = 0.1f;

        public readonly Transform Root;
        public readonly Transform[] WallFrames;
        public readonly List<ScatterArea> ScatterAreas = new List<ScatterArea>();
        public readonly Vector3 PlayerStart = new Vector3(3.1f, 0f, 0.75f);
        public readonly float PlayerStartYaw = -35f;

        readonly float _cell;
        readonly WallSpec[] _walls;

        static readonly Color WallGray = new Color(0.62f, 0.63f, 0.65f);

        Room(WallSpec[] walls, float cellMeters)
        {
            _walls = walls;
            _cell = cellMeters;
            Root = new GameObject("Room").transform;
            WallFrames = new Transform[walls.Length];
        }

        public static Room Build(WallSpec[] walls, float cellMeters)
        {
            if (walls.Length != 3)
                throw new ArgumentException("The children's room has exactly three mural walls (north, east, west).");
            var room = new Room(walls, cellMeters);
            room.BuildShell();
            room.BuildFurniture();
            room.BuildLights();
            return room;
        }

        public Vector3 CellToWorld(int wall, Vector2 cell) =>
            WallFrames[wall].TransformPoint(cell.x * _cell, cell.y * _cell, 0f);

        void BuildShell()
        {
            // Frames: north (+z), east (+x), west (−x).
            WallFrames[0] = Frame("North frame", new Vector3(MuralInset, MuralBottom, Depth), Vector3.forward);
            WallFrames[1] = Frame("East frame", new Vector3(Width, MuralBottom, Depth - MuralInset), Vector3.right);
            WallFrames[2] = Frame("West frame", new Vector3(0f, MuralBottom, MuralInset), Vector3.left);
            CheckFits(0, Width);
            CheckFits(1, Depth);
            CheckFits(2, Depth);

            Material wall = Materials.Solid(WallGray, 0.05f);
            Material floor = Materials.Solid(new Color(0.78f, 0.58f, 0.38f), 0.3f);
            Material ceiling = Materials.Solid(new Color(0.96f, 0.95f, 0.92f), 0.05f);

            var floorBox = Box("Floor", new Vector3(Width / 2, -Thickness / 2, Depth / 2),
                new Vector3(Width + 2 * Thickness, Thickness, Depth + 2 * Thickness), floor);
            floorBox.AddComponent<SetDownSurface>();
            Box("Ceiling", new Vector3(Width / 2, Height + Thickness / 2, Depth / 2),
                new Vector3(Width + 2 * Thickness, Thickness, Depth + 2 * Thickness), ceiling);

            // North and west walls are solid.
            Box("North wall", new Vector3(Width / 2, Height / 2, Depth + Thickness / 2),
                new Vector3(Width + 2 * Thickness, Height, Thickness), wall).AddComponent<WallSurface>().Wall = 0;
            Box("West wall", new Vector3(-Thickness / 2, Height / 2, Depth / 2),
                new Vector3(Thickness, Height, Depth), wall).AddComponent<WallSurface>().Wall = 2;

            // East wall, around the window.
            CellRect window = Obstacle(1, ObstacleKind.Window);
            float zHigh = Depth - MuralInset - window.X * _cell;
            float zLow = Depth - MuralInset - (window.X + window.Width) * _cell;
            float yLow = MuralBottom + window.Y * _cell;
            float yHigh = MuralBottom + (window.Y + window.Height) * _cell;
            float x = Width + Thickness / 2;
            EastWall("below window", x, 0f, yLow, 0f, Depth, wall);
            EastWall("above window", x, yHigh, Height, 0f, Depth, wall);
            EastWall("left of window", x, yLow, yHigh, zHigh, Depth, wall);
            EastWall("right of window", x, yLow, yHigh, 0f, zLow, wall);
            BuildWindow(zLow, zHigh, yLow, yHigh);

            // South wall, around the door.
            const float doorLeft = 2.72f, doorRight = 3.58f, doorTop = 2.04f;
            Box("South wall left", new Vector3((doorLeft - Thickness) / 2, Height / 2, -Thickness / 2),
                new Vector3(doorLeft + Thickness, Height, Thickness), wall);
            Box("South wall right", new Vector3((doorRight + Width + Thickness) / 2, Height / 2, -Thickness / 2),
                new Vector3(Width + Thickness - doorRight, Height, Thickness), wall);
            Box("South wall above door", new Vector3((doorLeft + doorRight) / 2, (doorTop + Height) / 2, -Thickness / 2),
                new Vector3(doorRight - doorLeft, Height - doorTop, Thickness), wall);
            Box("Door", new Vector3((doorLeft + doorRight) / 2, doorTop / 2, -0.02f),
                new Vector3(doorRight - doorLeft, doorTop, 0.04f), Materials.Solid(new Color(0.95f, 0.82f, 0.55f), 0.3f));
            Box("Door handle", new Vector3(doorLeft + 0.1f, 1.0f, 0.02f), new Vector3(0.12f, 0.03f, 0.04f),
                Materials.Solid(new Color(0.95f, 0.75f, 0.1f), 0.8f));

            // Skirting boards in a cheerful color.
            Material skirting = Materials.Solid(new Color(0.98f, 0.98f, 0.98f), 0.2f);
            Box("Skirting north", new Vector3(Width / 2, 0.04f, Depth - 0.008f), new Vector3(Width, 0.08f, 0.016f), skirting);
            Box("Skirting west", new Vector3(0.008f, 0.04f, Depth / 2), new Vector3(0.016f, 0.08f, Depth), skirting);
            Box("Skirting east", new Vector3(Width - 0.008f, 0.04f, Depth / 2), new Vector3(0.016f, 0.08f, Depth), skirting);
        }

        void CheckFits(int wall, float wallLength)
        {
            float muralLength = _walls[wall].Width * _cell;
            float muralHeight = _walls[wall].Height * _cell;
            if (muralLength > wallLength - 2 * MuralInset + 0.001f || MuralBottom + muralHeight > Height)
                throw new InvalidOperationException($"{_walls[wall].Name}'s mural doesn't fit its wall.");
        }

        CellRect Obstacle(int wall, ObstacleKind kind)
        {
            foreach (Obstacle obstacle in _walls[wall].Obstacles)
                if (obstacle.Kind == kind)
                    return obstacle.Rect;
            throw new InvalidOperationException($"{_walls[wall].Name} has no {kind}.");
        }

        void EastWall(string name, float x, float yLow, float yHigh, float zLow, float zHigh, Material material)
        {
            if (yHigh - yLow < 0.001f || zHigh - zLow < 0.001f)
                return;
            Box("East wall " + name, new Vector3(x, (yLow + yHigh) / 2, (zLow + zHigh) / 2),
                new Vector3(Thickness, yHigh - yLow, zHigh - zLow), material).AddComponent<WallSurface>().Wall = 1;
        }

        void BuildWindow(float zLow, float zHigh, float yLow, float yHigh)
        {
            Material frame = Materials.Solid(Color.white, 0.4f);
            float zMid = (zLow + zHigh) / 2, yMid = (yLow + yHigh) / 2;
            Box("Window sky", new Vector3(Width + Thickness * 0.8f, yMid, zMid),
                new Vector3(0.01f, yHigh - yLow, zHigh - zLow), Materials.Solid(new Color(0.55f, 0.78f, 1f), 0f, 1.4f));
            Box("Window sill", new Vector3(Width + 0.02f, yLow - 0.01f, zMid), new Vector3(0.2f, 0.03f, zHigh - zLow + 0.1f),
                frame).AddComponent<SetDownSurface>();
            Box("Window bar vertical", new Vector3(Width + Thickness * 0.6f, yMid, zMid),
                new Vector3(0.03f, yHigh - yLow, 0.04f), frame);
            Box("Window bar horizontal", new Vector3(Width + Thickness * 0.6f, yMid, zMid),
                new Vector3(0.03f, 0.04f, zHigh - zLow), frame);
            // Reveal: the hole's inner sides.
            Box("Window reveal top", new Vector3(Width + Thickness / 2, yHigh + 0.005f, zMid),
                new Vector3(Thickness, 0.01f, zHigh - zLow), frame);
            Box("Window reveal left", new Vector3(Width + Thickness / 2, yMid, zHigh + 0.005f),
                new Vector3(Thickness, yHigh - yLow, 0.01f), frame);
            Box("Window reveal right", new Vector3(Width + Thickness / 2, yMid, zLow - 0.005f),
                new Vector3(Thickness, yHigh - yLow, 0.01f), frame);
        }

        void BuildFurniture()
        {
            // Bed along the north wall, below the mural's bed cut-out.
            CellRect bed = Obstacle(0, ObstacleKind.Bed);
            float bedLeft = MuralInset + bed.X * _cell + 0.01f;
            float bedRight = MuralInset + (bed.X + bed.Width) * _cell - 0.01f;
            float bedTopLimit = MuralBottom + bed.Height * _cell;
            float bedFront = Depth - 1.0f;
            float bedMid = (bedLeft + bedRight) / 2;
            Box("Bed frame", new Vector3(bedMid, 0.16f, (bedFront + Depth) / 2),
                new Vector3(bedRight - bedLeft, 0.32f, Depth - bedFront - 0.01f), Materials.Solid(new Color(0.2f, 0.45f, 0.85f), 0.35f));
            var mattress = Box("Mattress", new Vector3(bedMid, 0.41f, (bedFront + Depth) / 2),
                new Vector3(bedRight - bedLeft - 0.04f, 0.18f, Depth - bedFront - 0.05f), Materials.Solid(new Color(0.97f, 0.96f, 0.93f), 0.1f));
            mattress.AddComponent<SetDownSurface>();
            var blanket = Box("Blanket", new Vector3(bedMid + 0.22f, 0.515f, (bedFront + Depth) / 2),
                new Vector3(bedRight - bedLeft - 0.46f, 0.03f, Depth - bedFront - 0.02f), Materials.Solid(new Color(1f, 0.78f, 0.15f), 0.1f));
            blanket.AddComponent<SetDownSurface>();
            Box("Pillow", new Vector3(bedLeft + 0.25f, 0.55f, (bedFront + Depth) / 2 + 0.05f),
                new Vector3(0.36f, 0.1f, 0.6f), Materials.Solid(new Color(1f, 0.65f, 0.75f), 0.1f));
            if (0.6f > bedTopLimit + 0.001f)
                throw new InvalidOperationException("The pillow pokes above the bed's cut-out in the mural.");
            ScatterAreas.Add(new ScatterArea("Bed", bedLeft + 0.5f, bedFront + 0.15f, bedRight - 0.15f, Depth - 0.15f));

            // Desk against the west wall.
            CellRect desk = Obstacle(2, ObstacleKind.Desk);
            float deskNear = MuralInset + desk.X * _cell + 0.01f;
            float deskFar = MuralInset + (desk.X + desk.Width) * _cell - 0.01f;
            float deskHeight = MuralBottom + desk.Height * _cell - 0.05f;
            const float deskDepth = 0.62f;
            Material red = Materials.Solid(new Color(0.9f, 0.25f, 0.2f), 0.4f);
            var top = Box("Desk top", new Vector3(deskDepth / 2, deskHeight - 0.02f, (deskNear + deskFar) / 2),
                new Vector3(deskDepth, 0.04f, deskFar - deskNear), red);
            top.AddComponent<SetDownSurface>();
            foreach (float lx in new[] { 0.04f, deskDepth - 0.04f })
            foreach (float lz in new[] { deskNear + 0.04f, deskFar - 0.04f })
                Box("Desk leg", new Vector3(lx, (deskHeight - 0.04f) / 2, lz), new Vector3(0.04f, deskHeight - 0.04f, 0.04f), red);
            Box("Desk drawers", new Vector3(deskDepth / 2, deskHeight - 0.2f, deskFar - 0.22f),
                new Vector3(deskDepth - 0.06f, 0.32f, 0.36f), Materials.Solid(new Color(1f, 0.55f, 0.15f), 0.3f));
            ScatterAreas.Add(new ScatterArea("Desk", 0.15f, deskNear + 0.2f, deskDepth - 0.12f, deskFar - 0.12f));

            // Lamp on the desk.
            Material lamp = Materials.Solid(new Color(0.3f, 0.8f, 0.55f), 0.6f);
            Box("Lamp base", new Vector3(0.18f, deskHeight + 0.01f, deskNear + 0.1f), new Vector3(0.14f, 0.02f, 0.14f), lamp);
            Box("Lamp stem", new Vector3(0.18f, deskHeight + 0.18f, deskNear + 0.1f), new Vector3(0.02f, 0.34f, 0.02f), lamp);
            Box("Lamp shade", new Vector3(0.22f, deskHeight + 0.35f, deskNear + 0.1f), new Vector3(0.16f, 0.1f, 0.16f), lamp);
            _deskLamp = new Vector3(0.3f, deskHeight + 0.22f, deskNear + 0.1f);

            // Low shelf against the south wall, with a few toys.
            const float shelfLeft = 0.3f, shelfRight = 1.5f, shelfDepth = 0.36f, shelfHeight = 0.9f;
            Material green = Materials.Solid(new Color(0.35f, 0.75f, 0.35f), 0.3f);
            var shelfTop = Box("Shelf top", new Vector3((shelfLeft + shelfRight) / 2, shelfHeight - 0.015f, shelfDepth / 2),
                new Vector3(shelfRight - shelfLeft, 0.03f, shelfDepth), green);
            shelfTop.AddComponent<SetDownSurface>();
            Box("Shelf body", new Vector3((shelfLeft + shelfRight) / 2, (shelfHeight - 0.03f) / 2, shelfDepth / 2 - 0.01f),
                new Vector3(shelfRight - shelfLeft, shelfHeight - 0.03f, shelfDepth - 0.02f), Materials.Solid(new Color(0.55f, 0.85f, 0.5f), 0.3f));
            Box("Shelf board", new Vector3((shelfLeft + shelfRight) / 2, 0.45f, shelfDepth / 2 + 0.005f),
                new Vector3(shelfRight - shelfLeft - 0.02f, 0.03f, shelfDepth - 0.01f), green);
            Box("Toy block red", new Vector3(1.3f, shelfHeight + 0.05f, 0.15f), new Vector3(0.1f, 0.1f, 0.1f), Materials.Solid(new Color(0.95f, 0.2f, 0.25f), 0.5f));
            Box("Toy block blue", new Vector3(1.42f, shelfHeight + 0.04f, 0.2f), new Vector3(0.08f, 0.08f, 0.08f), Materials.Solid(new Color(0.2f, 0.4f, 0.95f), 0.5f));
            Box("Toy block yellow", new Vector3(1.34f, shelfHeight + 0.14f, 0.16f), new Vector3(0.08f, 0.08f, 0.08f), Materials.Solid(new Color(1f, 0.85f, 0.1f), 0.5f));
            ScatterAreas.Add(new ScatterArea("Shelf", shelfLeft + 0.1f, 0.12f, 1.12f, shelfDepth - 0.1f));

            // Rug.
            var rug = Box("Rug", new Vector3(2.25f, 0.005f, 1.55f), new Vector3(1.9f, 0.01f, 1.3f), Materials.Solid(new Color(0.2f, 0.7f, 0.75f), 0.05f));
            rug.AddComponent<SetDownSurface>();
            var rugInner = Box("Rug pattern", new Vector3(2.25f, 0.011f, 1.55f), new Vector3(1.3f, 0.002f, 0.75f), Materials.Solid(new Color(0.95f, 0.45f, 0.6f), 0.05f));
            rugInner.AddComponent<SetDownSurface>();

            // Floor: the open middle and the corner beside the bed.
            ScatterAreas.Insert(0, new ScatterArea("Floor", 0.9f, 0.55f, Width - 0.3f, bedFront - 0.25f));
            ScatterAreas.Insert(1, new ScatterArea("Floor by the bed", bedRight + 0.25f, bedFront, Width - 0.3f, Depth - 0.3f));
        }

        Vector3 _deskLamp;

        void BuildLights()
        {
            var ambient = new UnityEngine.Rendering.SphericalHarmonicsL2();
            ambient.AddAmbientLight(new Color(0.5f, 0.49f, 0.5f));
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.5f, 0.49f, 0.5f);
            RenderSettings.ambientProbe = ambient;
            RenderSettings.skybox = null;

            // The ceiling lamp shines down and out (a wide spot), so the ceiling right above it doesn't blow out.
            Light ceiling = PointLight("Ceiling light", new Vector3(Width / 2, Height - 0.12f, Depth / 2),
                new Color(1f, 0.94f, 0.85f), 4.5f, 9f);
            ceiling.type = LightType.Spot;
            ceiling.spotAngle = 165f;
            ceiling.innerSpotAngle = 90f;
            ceiling.transform.rotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);
            PointLight("Desk lamp", _deskLamp, new Color(1f, 0.85f, 0.6f), 0.35f, 1.8f);
            PointLight("Window light", new Vector3(Width - 0.6f, 1.5f, Depth / 2), new Color(0.75f, 0.85f, 1f), 0.9f, 4f);
            Box("Ceiling lamp", new Vector3(Width / 2, Height - 0.05f, Depth / 2), new Vector3(0.4f, 0.08f, 0.4f),
                Materials.Solid(new Color(1f, 0.97f, 0.9f), 0f, 1.5f));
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
