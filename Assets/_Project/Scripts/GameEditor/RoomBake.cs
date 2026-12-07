using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using StickerGame.Core;
using StickerGame.Game;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace StickerGame.GameEditor
{
    /// <summary>
    /// Builds the room's look into Assets/Scenes/Room.unity (as Room.LookName) from the game's own room layout (Room), and
    /// bakes its lighting: plaster walls with the door and two arched windows, plank floor, mouldings, window frames,
    /// the door, drop cloths, props (Assets/_Project/Art/Room/Props, from Poly Haven via tools/props), a low sun through
    /// the windows, a soft fill from the ceiling (daylight bouncing round a bright room), light probes for the stickers,
    /// and the colour grade (a global volume). The game builds only the room's colliders at runtime.
    ///
    /// Tools → Sticker Game → Build &amp; Bake Room, or in batch mode:
    /// scripts/editor.sh batch -executeMethod StickerGame.GameEditor.RoomBake.BuildAndBake -quit -logFile local/logs/bake.log
    /// Generated meshes and materials go to Assets/_Project/Art/Room/Generated; lightmaps next to the scene.
    /// </summary>
    public static class RoomBake
    {
        const string ScenePath = "Assets/Scenes/Room.unity";
        const string Art = "Assets/_Project/Art/Room";
        const string Generated = Art + "/Generated";

        // Light, matched to the Blender preview (tools/props/room_preview.py).
        const float SunIntensity = 2.2f;
        static readonly Vector3 SunDirection = new Vector3(0.3f, -0.6f, -1f);
        static readonly Color SunColor = new Color(1f, 0.9f, 0.78f);
        const float FillIntensity = 1.0f, BounceIntensity = 0.35f;
        static readonly Color FillColor = new Color(1f, 0.93f, 0.85f);
        /// <summary>The sky seen through the windows (linear colour × strength); lights the room through them.</summary>
        static readonly Color SkyColor = new Color(0.8f, 0.88f, 1f);
        const float SkyStrength = 6f;
        // Colour grade.
        const float Exposure = 1.0f, Saturation = 25f, BloomThreshold = 1.1f, BloomIntensity = 0.3f;
        const float TexelsPerMetre = 40f;

        // Texture tiles (metres per repeat) and materials.
        const float PlasterTile = 2.2f, CeilingTile = 3.3f, FloorTile = 2.86f, ClothTile = 0.83f, WoodTile = 1.83f;
        /// <summary>
        /// The trim and the door are oak (Poly Haven's veneer, its mean colour the door's); the trim is stained a little
        /// darker. Linear colours multiplying the texture.
        /// </summary>
        static readonly Color TrimStain = new Color(0.83f, 0.8f, 0.81f), DoorStain = Color.white;
        /// <summary>
        /// The work table is painted (its wood's grain still shows in the normal map): a cool slate green-blue, so it stands
        /// out from the warm floorboards and plaster. sRGB.
        /// </summary>
        static readonly Color TablePaint = new Color(0.27f, 0.42f, 0.43f);
        /// <summary>
        /// The mural band is freshly painted: lighter and smoother than the plaster around it (its texture only faintly
        /// in the normal map), so the band's top edge shows where no sticker is yet. sRGB.
        /// </summary>
        static readonly Color BandPaint = new Color(0.95f, 0.93f, 0.88f);
        const float BandTexture = 0.15f;

        [MenuItem("Tools/Sticker Game/Build & Bake Room")]
        public static void BuildAndBake()
        {
            Build();
            Bake();
        }

        static void Build()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            foreach (GameObject old in scene.GetRootGameObjects().Where(g => g.name == Room.LookName).ToList())
                UnityEngine.Object.DestroyImmediate(old);

            var config = new GameConfig();
            Level level = Levels.MuralRoom(art =>
            {
                var cells = Resources.Load<TextAsset>(art + "-cells");
                if (cells == null)
                    throw new InvalidOperationException($"Missing Resources/{art}-cells.bytes.");
                return cells.bytes;
            });
            Room room = Room.Build(level.Walls, config.CellMm / 1000f);
            UnityEngine.Object.DestroyImmediate(room.Root.gameObject); // only its layout is needed here

            Directory.CreateDirectory(Generated);
            foreach (string file in Directory.GetFiles(Generated).Where(f => !f.EndsWith(".meta")))
                AssetDatabase.DeleteAsset(file.Replace('\\', '/'));
            PrepareTextures();

            var root = new GameObject(Room.LookName);
            var look = new Look(root.transform);
            BuildSurfaces(look, room, level.Walls, config.CellMm / 1000f);
            BuildMouldings(look, room);
            BuildWindows(look, room);
            BuildDoor(look, room);
            BuildCloths(look, room);
            BuildProps(look, room);
            BuildLighting(root.transform, room);
            BuildGrade(root.transform);
            foreach (Transform t in root.GetComponentsInChildren<Transform>())
                if (t.name != "Sky")
                    GameObjectUtility.SetStaticEditorFlags(t.gameObject,
                        StaticEditorFlags.ContributeGI | StaticEditorFlags.BatchingStatic | StaticEditorFlags.ReflectionProbeStatic);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
        }

        static void Bake()
        {
            float started = Time.realtimeSinceStartup;
            if (!Lightmapping.Bake() || LightmapSettings.lightmaps.Length == 0)
                throw new InvalidOperationException("The lightmap bake failed (see the log; \"Light baking failed\").");
            EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene());
            AssetDatabase.SaveAssets();
            Debug.Log($"Baked the room: {LightmapSettings.lightmaps.Length} lightmap(s) in {Time.realtimeSinceStartup - started:F0} s.");
        }

        // ---------- surfaces ----------

        /// <summary>
        /// The walls (Room.PieceThickness outside the picture's box): plaster, but for the mural band, which is painted
        /// (BandPaint) along each whole wall. The band's own strip of wall is left out of the plaster, so the two never
        /// overlap.
        /// </summary>
        static void BuildSurfaces(Look look, Room room, WallSpec[] walls, float cell)
        {
            float W = room.Width, D = room.Depth, H = Room.Height, B = Room.MuralBottom, bandTop = room.BandTop;
            const float P = Room.PieceThickness;
            float xw = -P, xe = W + P, zs = -P, zn = D + P;
            float south = walls[0].Width * cell;

            var plaster = new MeshBuilder(PlasterTile);
            var band = new MeshBuilder(PlasterTile);
            // West and east: plaster below and above the band.
            foreach ((float y0, float y1) in new[] { (0f, B), (bandTop, H) })
            {
                plaster.Quad(new Vector3(xw, y0, zs), new Vector3(xw, y0, zn), new Vector3(xw, y1, zn), new Vector3(xw, y1, zs), Vector3.right);
                plaster.Quad(new Vector3(xe, y0, zs), new Vector3(xe, y0, zn), new Vector3(xe, y1, zn), new Vector3(xe, y1, zs), Vector3.left);
            }
            band.Quad(new Vector3(xw, B, zs), new Vector3(xw, B, zn), new Vector3(xw, bandTop, zn), new Vector3(xw, bandTop, zs), Vector3.right);
            band.Quad(new Vector3(xe, B, zs), new Vector3(xe, B, zn), new Vector3(xe, bandTop, zn), new Vector3(xe, bandTop, zs), Vector3.left);
            // South, around the door; its band runs from the west corner to the door frame.
            plaster.Rect(xw, room.DoorLeft, 0f, B, zs, Vector3.forward);
            plaster.Rect(xw, room.DoorLeft, bandTop, H, zs, Vector3.forward);
            plaster.Rect(south, room.DoorLeft, B, bandTop, zs, Vector3.forward);
            band.Rect(xw, south, B, bandTop, zs, Vector3.forward);
            plaster.Rect(room.DoorRight, xe, 0f, H, zs, Vector3.forward);
            plaster.Rect(room.DoorLeft, room.DoorRight, Room.DoorTop, H, zs, Vector3.forward);
            // North, around the two arched windows (above the band); their openings' sides, sills and arches.
            float r = Room.WindowWidth / 2;
            plaster.Rect(xw, xe, 0f, B, zn, Vector3.back);
            plaster.Rect(xw, xe, bandTop, Room.WindowSill, zn, Vector3.back);
            band.Rect(xw, xe, B, bandTop, zn, Vector3.back);
            plaster.Rect(xw, xe, Room.WindowTop, H, zn, Vector3.back);
            float from = xw;
            foreach (float c in room.WindowCenters)
            {
                plaster.Rect(from, c - r, Room.WindowSill, Room.WindowTop, zn, Vector3.back);
                from = c + r;
                Arch arch = new Arch(c, r);
                // Above the arc, up to the opening's top: thin vertical strips.
                for (int i = 0; i < Arch.Steps; i++)
                {
                    Vector3 a = arch.Point(i, zn), b = arch.Point(i + 1, zn);
                    plaster.Quad(a, b, new Vector3(b.x, Room.WindowTop, zn), new Vector3(a.x, Room.WindowTop, zn), Vector3.back);
                }
                float back = zn + Room.Thickness;
                plaster.Quad(new Vector3(c - r, Room.WindowSill, zn), new Vector3(c + r, Room.WindowSill, zn),
                    new Vector3(c + r, Room.WindowSill, back), new Vector3(c - r, Room.WindowSill, back), Vector3.up);
                plaster.Quad(new Vector3(c - r, Room.WindowSill, zn), new Vector3(c - r, Room.WindowSpring, zn),
                    new Vector3(c - r, Room.WindowSpring, back), new Vector3(c - r, Room.WindowSill, back), Vector3.right);
                plaster.Quad(new Vector3(c + r, Room.WindowSill, zn), new Vector3(c + r, Room.WindowSpring, zn),
                    new Vector3(c + r, Room.WindowSpring, back), new Vector3(c + r, Room.WindowSill, back), Vector3.left);
                for (int i = 0; i < Arch.Steps; i++)
                    plaster.SmoothQuad(arch.Point(i, zn), arch.Point(i + 1, zn), arch.Point(i + 1, back), arch.Point(i, back),
                        arch.Inward(i), arch.Inward(i + 1), arch.Inward(i + 1), arch.Inward(i));
            }
            plaster.Rect(from, xe, Room.WindowSill, Room.WindowTop, zn, Vector3.back);
            look.Add("Walls", plaster, look.Textured("Plaster", "plaster", 0.05f));
            look.Add("Mural band", band, look.PaintedSurface("Band paint", BandPaint.linear, "plaster", BandTexture));

            var floor = new MeshBuilder(FloorTile);
            floor.Quad(new Vector3(xw, 0, zs), new Vector3(xe, 0, zs), new Vector3(xe, 0, zn), new Vector3(xw, 0, zn), Vector3.up);
            // On under the door to its back, so the gap in front of the door has a floor.
            floor.Quad(new Vector3(room.DoorLeft, 0, zs - DoorRecess), new Vector3(room.DoorRight, 0, zs - DoorRecess),
                new Vector3(room.DoorRight, 0, zs), new Vector3(room.DoorLeft, 0, zs), Vector3.up);
            look.Add("Floor", floor, look.Textured("Floor", "floor", 0.35f));
            var ceiling = new MeshBuilder(CeilingTile);
            ceiling.Quad(new Vector3(xw, H, zs), new Vector3(xe, H, zs), new Vector3(xe, H, zn), new Vector3(xw, H, zn), Vector3.down);
            look.Add("Ceiling", ceiling, look.Textured("Ceiling", "ceiling", 0.05f));
            BuildShell(look, room);
        }

        /// <summary>How far the door's back is behind the wall's face.</summary>
        const float DoorRecess = 0.06f;

        /// <summary>
        /// The room's outside: faces Room.Thickness behind the walls, floor and ceiling, facing out, with the windows'
        /// openings left open (their reveals line the holes). Never seen, and not lightmapped itself, but it makes the
        /// walls, floor and ceiling solid for the lightmapper. Without it the room was a shell of single faces in an
        /// open, sunlit world: lightmap texels on thin trim and along every seam reach a little past the face they
        /// belong to, and the part outside the room saw the open sky, so corners, rails and door jambs came out too bright
        /// (light leaking). Now such a sample lands inside a wall, sees only back faces, and is replaced by its
        /// neighbours'.
        /// </summary>
        static void BuildShell(Look look, Room room)
        {
            const float P = Room.PieceThickness, T = Room.Thickness;
            float x0 = -P - T, x1 = room.Width + P + T, z0 = -P - T, z1 = room.Depth + P + T, y0 = -T, y1 = Room.Height + T;
            var shell = new MeshBuilder(PlasterTile);
            shell.Quad(new Vector3(x0, y0, z0), new Vector3(x0, y0, z1), new Vector3(x0, y1, z1), new Vector3(x0, y1, z0), Vector3.left);
            shell.Quad(new Vector3(x1, y0, z0), new Vector3(x1, y0, z1), new Vector3(x1, y1, z1), new Vector3(x1, y1, z0), Vector3.right);
            shell.Rect(x0, x1, y0, y1, z0, Vector3.back);
            shell.Quad(new Vector3(x0, y0, z0), new Vector3(x1, y0, z0), new Vector3(x1, y0, z1), new Vector3(x0, y0, z1), Vector3.down);
            shell.Quad(new Vector3(x0, y1, z0), new Vector3(x1, y1, z0), new Vector3(x1, y1, z1), new Vector3(x0, y1, z1), Vector3.up);
            // North, outside the windows' reveals (which end at the wall's back, Room.Thickness behind its face).
            float r = Room.WindowWidth / 2;
            shell.Rect(x0, x1, y0, Room.WindowSill, z1, Vector3.forward);
            shell.Rect(x0, x1, Room.WindowTop, y1, z1, Vector3.forward);
            float from = x0;
            foreach (float c in room.WindowCenters)
            {
                shell.Rect(from, c - r, Room.WindowSill, Room.WindowTop, z1, Vector3.forward);
                from = c + r;
                var arch = new Arch(c, r);
                for (int i = 0; i < Arch.Steps; i++)
                {
                    Vector3 a = arch.Point(i, z1), b = arch.Point(i + 1, z1);
                    shell.Quad(a, b, new Vector3(b.x, Room.WindowTop, z1), new Vector3(a.x, Room.WindowTop, z1), Vector3.forward);
                }
            }
            shell.Rect(from, x1, Room.WindowSill, Room.WindowTop, z1, Vector3.forward);
            look.Add("Shell", shell, look.Material("Plaster")).scaleInLightmap = 0f; // still blocks light; gets none
        }

        /// <summary>
        /// The skirting, the crown, and the band's wooden frame (all one trim wood, like the door frame): the dado rail
        /// under the band, its flat top the ledge the bottom row of pieces rests on; the top rail over it, the same
        /// profile upside down; and a rail filling every corner from floor to ceiling, Room.PieceThickness square, where
        /// the pictures on two walls meet. The wood's grain runs along each board.
        /// </summary>
        static void BuildMouldings(Look look, Room room)
        {
            float W = room.Width, D = room.Depth, H = Room.Height, B = Room.MuralBottom, T = room.BandTop;
            const float P = Room.PieceThickness;
            float xw = -P, xe = W + P, zs = -P, zn = D + P;
            // Wall runs (start, end on the floor plane, normal into the room); the door frame breaks the lower ones.
            var south = (new Vector3(room.SouthMuralEnd, 0, zs), new Vector3(xw, 0, zs), Vector3.forward);
            var west = (new Vector3(xw, 0, zs), new Vector3(xw, 0, zn), Vector3.right);
            var north = (new Vector3(xw, 0, zn), new Vector3(xe, 0, zn), Vector3.back);
            var east = (new Vector3(xe, 0, zn), new Vector3(xe, 0, zs), Vector3.left);
            var southFull = (new Vector3(xe, 0, zs), new Vector3(xw, 0, zs), Vector3.forward);
            var broken = new[] { south, west, north, east };
            var closed = new[] { west, north, east, southFull };

            var wood = new MeshBuilder(WoodTile, woodGrain: true);
            wood.Sweep(broken, new[] { (0f, 0f), (0.02f, 0f), (0.02f, 0.15f), (0.012f, 0.165f), (0.01f, Room.SkirtingHeight), (0f, Room.SkirtingHeight) });
            // The rails are plain boards, like a skirting board turned toward the band: from their outer edge (h = 0)
            // a thin lip, a straight taper out to the front, a short flat front, and a square edge along the band
            // (h = RailHeight) exactly as deep as a piece, flush with the picture.
            const float lip = 0.012f, front = 0.025f;
            var rail = new[]
            {
                (0f, 0f), (lip, 0f), (Room.RailDepth, Room.RailHeight - front), (Room.RailDepth, Room.RailHeight), (0f, Room.RailHeight)
            };
            float rb = B - Room.RailHeight;
            wood.Sweep(broken, rail.Select(p => (p.Item1, rb + p.Item2)).ToArray());
            wood.Sweep(broken, rail.Select(p => (p.Item1, T + Room.RailHeight - p.Item2)).Reverse().ToArray());
            foreach ((float x, float z) in new[] { (xw, zs), (xw, D), (W, D), (W, zs) })
                wood.Box(new Vector3(x, 0f, z), new Vector3(x + P, H, z + P));
            look.Add("Skirting and rails", wood, look.Textured("Trim wood", "wood", 0.45f, TrimStain));

            var crown = new MeshBuilder(1f);
            crown.Sweep(closed, new[] { (0f, H - 0.17f), (0.02f, H - 0.16f), (0.03f, H - 0.13f), (0.06f, H - 0.09f), (0.1f, H - 0.05f), (0.13f, H - 0.03f), (0.15f, H - 0.02f), (0.15f, H) }); // no top face: it would lie in the ceiling
            look.Add("Crown moulding", crown, look.Plain("Trim paint", new Color(0.92f, 0.89f, 0.82f), 0.3f));
        }

        static void BuildWindows(Look look, Room room)
        {
            float D = room.Depth + Room.PieceThickness, r = Room.WindowWidth / 2, sill = Room.WindowSill, spring = Room.WindowSpring;
            float f0 = D + 0.09f, f1 = D + 0.15f; // the frame sits in the middle of the wall's thickness
            const float bar = 0.05f;
            var paint = new MeshBuilder(1f);
            var sky = new MeshBuilder(1f);
            foreach (float c in room.WindowCenters)
            {
                paint.Box(new Vector3(c - r, sill, f0), new Vector3(c - r + bar, spring, f1));
                paint.Box(new Vector3(c + r - bar, sill, f0), new Vector3(c + r, spring, f1));
                paint.Box(new Vector3(c - r, sill, f0), new Vector3(c + r, sill + bar, f1));
                paint.Box(new Vector3(c - 0.025f, sill, f0), new Vector3(c + 0.025f, spring, f1));
                paint.Box(new Vector3(c - r, spring - 0.03f, f0), new Vector3(c + r, spring + 0.03f, f1));
                // The arched frame: a ring from r - bar to r, its face and inner edge.
                var outer = new Arch(c, r);
                var inner = new Arch(c, r - bar);
                for (int i = 0; i < Arch.Steps; i++)
                {
                    paint.Quad(outer.Point(i, f0), outer.Point(i + 1, f0), inner.Point(i + 1, f0), inner.Point(i, f0), Vector3.back);
                    paint.SmoothQuad(inner.Point(i, f0), inner.Point(i + 1, f0), inner.Point(i + 1, f1), inner.Point(i, f1),
                        inner.Inward(i), inner.Inward(i + 1), inner.Inward(i + 1), inner.Inward(i));
                }
                paint.Box(new Vector3(c - r - 0.08f, sill - 0.035f, D - 0.06f), new Vector3(c + r + 0.08f, sill, D + 0.12f));
                float back = D + Room.Thickness - 0.01f;
                sky.Quad(new Vector3(c - r, sill, back), new Vector3(c + r, sill, back), new Vector3(c + r, Room.WindowTop, back),
                    new Vector3(c - r, Room.WindowTop, back), Vector3.back);
            }
            look.Add("Window frames", paint, look.Plain("Window paint", new Color(0.95f, 0.95f, 0.93f), 0.4f));
            look.Add("Sky", sky, look.Unlit("Sky", SkyColor * 1.4f), lightmapped: false);
        }

        /// <summary>
        /// The door, set into the south wall, and its frame: Room.DoorCasing wide and Room.PieceThickness deep, flush with
        /// the picture; the south mural starts at its side.
        /// </summary>
        static void BuildDoor(Look look, Room room)
        {
            float l = room.DoorLeft, r = room.DoorRight, top = Room.DoorTop, c = Room.DoorCasing;
            float z = -Room.PieceThickness; // the wall
            var door = new MeshBuilder(WoodTile, woodGrain: true);
            door.Box(new Vector3(l, 0, z - DoorRecess), new Vector3(r, top, z - 0.02f));
            look.Add("Door", door, look.Textured("Door wood", "wood", 0.5f, DoorStain));
            var trim = new MeshBuilder(WoodTile, woodGrain: true);
            trim.Box(new Vector3(l - c, 0, z), new Vector3(l, top + c, 0f));
            trim.Box(new Vector3(r, 0, z), new Vector3(r + c, top + c, 0f));
            trim.Box(new Vector3(l, top, z), new Vector3(r, top + c, 0f));
            trim.Box(new Vector3(l, 0, z - DoorRecess), new Vector3(l + 0.005f, top, z)); // jambs
            trim.Box(new Vector3(r - 0.005f, 0, z - DoorRecess), new Vector3(r, top, z));
            trim.Box(new Vector3(l, top - 0.005f, z - DoorRecess), new Vector3(r, top, z));
            foreach ((float y0, float y1) in new[] { (0.25f, 0.95f), (1.15f, 1.85f) })
                trim.Box(new Vector3(l + 0.12f, y0, z - 0.025f), new Vector3(r - 0.12f, y1, z - 0.015f));
            look.Add("Door frame", trim, look.Material("Trim wood"));
            var handle = new MeshBuilder(1f);
            handle.Box(new Vector3(l + 0.06f, 0.98f, z - 0.02f), new Vector3(l + 0.17f, 1.01f, z + 0.03f));
            look.Add("Door handle", handle, look.Plain("Brass", new Color(0.75f, 0.55f, 0.2f), 0.7f, metallic: 0.9f));
        }

        static void BuildCloths(Look look, Room room)
        {
            var random = new System.Random(3);
            int k = 0;
            foreach (ClothSpot spot in room.Cloths)
            {
                const int N = 60;
                var rotation = Quaternion.Euler(0f, spot.Yaw, 0f);
                var vertices = new List<Vector3>();
                for (int j = 0; j <= N; j++)
                for (int i = 0; i <= N; i++)
                {
                    float x = (i / (float)N - 0.5f) * spot.Size.x, z = (j / (float)N - 0.5f) * spot.Size.y;
                    float y = 0.004f + 0.0025f * (0.5f * Mathf.Sin(x * 9 + z * 4) + 0.3f * Mathf.Sin(z * 13 - x * 3) + 0.2f * (float)random.NextDouble());
                    float edge = j / (float)N;
                    if (edge < 0.05f)
                        y += 0.004f * Mathf.Pow(1 - edge / 0.05f, 2);
                    y = Mathf.Min(y, Room.ClothTop - 0.001f);
                    vertices.Add(new Vector3(spot.Center.x, 0f, spot.Center.y) + rotation * new Vector3(x, y, z));
                }
                var cloth = new MeshBuilder(ClothTile);
                cloth.Grid(vertices, N + 1, Vector3.up);
                look.Add($"Drop cloth {++k}", cloth, look.Textured("Drop cloth", "cloth", 0.05f), smoothNormals: true);
            }
        }

        static void BuildProps(Look look, Room room)
        {
            int k = 0;
            foreach (PropSpot spot in room.Props)
            {
                string path = $"{Art}/Props/{spot.Model}.fbx";
                var importer = (ModelImporter)AssetImporter.GetAtPath(path)
                               ?? throw new InvalidOperationException($"Missing {path} (tools/props/export_props.py).");
                if (importer.materialImportMode != ModelImporterMaterialImportMode.None || !importer.generateSecondaryUV)
                {
                    importer.materialImportMode = ModelImporterMaterialImportMode.None;
                    importer.generateSecondaryUV = true;
                    importer.SaveAndReimport();
                }
                var model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                var pivot = new GameObject($"{spot.Model} {++k}").transform;
                pivot.SetParent(look.Root, false);
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(model);
                instance.transform.SetParent(pivot, false);
                // Fit it into its spot: base centred on the pivot, scaled per axis to the spot's size; then turn.
                Bounds b = Bounds(instance);
                Vector3 s = instance.transform.localScale;
                instance.transform.localScale = new Vector3(s.x * spot.Size.x / b.size.x, s.y * spot.Size.y / b.size.y, s.z * spot.Size.z / b.size.z);
                b = Bounds(instance);
                instance.transform.localPosition -= new Vector3(b.center.x, b.min.y, b.center.z);
                pivot.SetPositionAndRotation(spot.Base, spot.Rotation);
                string normalMap = $"{Art}/Props/{spot.Model}-normal.jpg";
                Material material = spot.Model == "table"
                    ? look.PaintedProp(spot.Model, TablePaint.linear, normalMap)
                    : look.Prop(spot.Model, $"{Art}/Props/{spot.Model}-color.jpg", normalMap);
                foreach (Renderer renderer in instance.GetComponentsInChildren<Renderer>())
                    renderer.sharedMaterials = Enumerable.Repeat(material, renderer.sharedMaterials.Length).ToArray();
            }
        }

        static Bounds Bounds(GameObject go)
        {
            Renderer[] renderers = go.GetComponentsInChildren<Renderer>();
            Bounds b = renderers[0].bounds;
            foreach (Renderer renderer in renderers)
                b.Encapsulate(renderer.bounds);
            return b;
        }

        // ---------- light and grade ----------

        static void BuildLighting(Transform root, Room room)
        {
            var sun = new GameObject("Sun").AddComponent<Light>();
            sun.transform.SetParent(root, false);
            sun.transform.rotation = Quaternion.LookRotation(SunDirection);
            sun.type = LightType.Directional;
            sun.lightmapBakeType = LightmapBakeType.Baked;
            sun.color = SunColor;
            sun.intensity = SunIntensity;
            sun.shadows = LightShadows.Soft;
            sun.shadowAngle = 1.5f;

            var fill = new GameObject("Ceiling fill").AddComponent<Light>();
            fill.transform.SetParent(root, false);
            fill.transform.SetPositionAndRotation(new Vector3(room.Width / 2, Room.Height - 0.05f, room.Depth / 2),
                Quaternion.LookRotation(Vector3.down, Vector3.forward));
            fill.type = LightType.Rectangle;
            fill.lightmapBakeType = LightmapBakeType.Baked;
            fill.areaSize = new Vector2(room.Width - 0.6f, room.Depth - 0.6f);
            fill.color = FillColor;
            fill.intensity = FillIntensity;

            // Light bounced up off the sunlit floor and the drop cloths: keeps the ceiling as bright as the walls.
            var up = new GameObject("Ceiling bounce").AddComponent<Light>();
            up.transform.SetParent(root, false);
            up.transform.SetPositionAndRotation(new Vector3(room.Width / 2, Room.Height - 0.6f, room.Depth / 2),
                Quaternion.LookRotation(Vector3.up, Vector3.forward));
            up.type = LightType.Rectangle;
            up.lightmapBakeType = LightmapBakeType.Baked;
            up.areaSize = new Vector2(room.Width - 0.6f, room.Depth - 0.6f);
            up.color = FillColor;
            up.intensity = BounceIntensity;

            var probes = new GameObject("Light probes").AddComponent<LightProbeGroup>();
            probes.transform.SetParent(root, false);
            var positions = new List<Vector3>();
            for (float x = 0.3f; x < room.Width; x += 0.8f)
            for (float z = 0.3f; z < room.Depth; z += 0.8f)
            foreach (float y in new[] { 0.1f, 0.8f, 1.6f, 2.6f, 3.5f })
                positions.Add(new Vector3(x, y, z));
            probes.probePositions = positions.ToArray();

            RenderSettings.skybox = null;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = Gamma(SkyColor * SkyStrength);
            var settings = new LightingSettings
            {
                name = "Room lighting",
                bakedGI = true,
                realtimeGI = false,
                lightmapper = LightingSettings.Lightmapper.ProgressiveCPU,
                lightmapResolution = TexelsPerMetre,
                lightmapPadding = 4,
                lightmapMaxSize = 2048,
                directSampleCount = 32,
                indirectSampleCount = 256,
                environmentSampleCount = 256,
                maxBounces = 4,
                indirectScale = 1.4f,
                ao = true,
                aoMaxDistance = 0.3f,
                aoExponentIndirect = 0.3f,
                aoExponentDirect = 0f,
                directionalityMode = LightmapsMode.NonDirectional,
                lightmapCompression = LightmapCompression.NormalQuality,
                filteringMode = LightingSettings.FilterMode.Auto,
            };
            string settingsPath = $"{Generated}/Room lighting.lighting";
            AssetDatabase.CreateAsset(settings, settingsPath);
            Lightmapping.lightingSettings = settings;
        }

        static void BuildGrade(Transform root)
        {
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, $"{Generated}/Colour grade.asset");
            var tone = profile.Add<Tonemapping>();
            tone.mode.Override(TonemappingMode.Neutral);
            var adjust = profile.Add<ColorAdjustments>();
            adjust.postExposure.Override(Exposure);
            adjust.saturation.Override(Saturation);
            var bloom = profile.Add<Bloom>();
            bloom.threshold.Override(BloomThreshold);
            bloom.intensity.Override(BloomIntensity);
            foreach (VolumeComponent component in profile.components)
                AssetDatabase.AddObjectToAsset(component, profile);
            var volume = new GameObject("Colour grade").AddComponent<Volume>();
            volume.transform.SetParent(root, false);
            volume.isGlobal = true;
            volume.sharedProfile = profile;
        }

        static Color Gamma(Color linear) => new Color(Mathf.LinearToGammaSpace(linear.r), Mathf.LinearToGammaSpace(linear.g),
            Mathf.LinearToGammaSpace(linear.b), 1f);

        static void PrepareTextures()
        {
            foreach (string path in Directory.GetFiles(Art, "*.jpg", SearchOption.AllDirectories).Select(p => p.Replace('\\', '/')))
            {
                var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                bool normal = path.EndsWith("-normal.jpg");
                TextureImporterType type = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
                if (importer.textureType != type || importer.maxTextureSize != 1024)
                {
                    importer.textureType = type;
                    importer.maxTextureSize = 1024;
                    importer.SaveAndReimport();
                }
            }
        }

        // ---------- helpers ----------

        /// <summary>The look's root, its materials (saved as assets) and meshes (saved as assets, lightmap UVs added).</summary>
        sealed class Look
        {
            public readonly Transform Root;
            readonly Dictionary<string, Material> _materials = new Dictionary<string, Material>();

            public Look(Transform root) => Root = root;

            public Material Material(string name) => _materials[name];

            /// <summary>A material from a room texture (Art/Room/Textures), its colour multiplied by a linear tint.</summary>
            public Material Textured(string name, string texture, float smoothness, Color? tint = null)
            {
                if (_materials.TryGetValue(name, out Material existing))
                    return existing;
                Material m = Lit(name, smoothness);
                m.SetTexture("_BaseMap", Load($"{Art}/Textures/{texture}-color.jpg"));
                m.SetColor("_BaseColor", (tint ?? Color.white).gamma);
                Normal(m, $"{Art}/Textures/{texture}-normal.jpg", 0.6f);
                return Save(name, m);
            }

            public Material Prop(string name, string colorMap, string normalMap)
            {
                if (_materials.TryGetValue(name, out Material existing))
                    return existing;
                Material m = Lit(name, 0.25f);
                m.SetTexture("_BaseMap", Load(colorMap));
                Normal(m, normalMap, 1f);
                return Save(name, m);
            }

            /// <summary>A surface painted one colour, its texture only in the normal map (at this strength).</summary>
            public Material PaintedSurface(string name, Color linear, string texture, float normalStrength)
            {
                Material m = Lit(name, 0.12f);
                m.SetColor("_BaseColor", linear.gamma);
                Normal(m, $"{Art}/Textures/{texture}-normal.jpg", normalStrength);
                return Save(name, m);
            }

            /// <summary>A prop painted one colour over its own normal map.</summary>
            public Material PaintedProp(string name, Color linear, string normalMap)
            {
                if (_materials.TryGetValue(name, out Material existing))
                    return existing;
                Material m = Lit(name, 0.3f);
                m.SetColor("_BaseColor", linear.gamma);
                Normal(m, normalMap, 1f);
                return Save(name, m);
            }

            public Material Plain(string name, Color linear, float smoothness, float metallic = 0f)
            {
                Material m = Lit(name, smoothness);
                m.SetColor("_BaseColor", linear.gamma);
                m.SetFloat("_Metallic", metallic);
                return Save(name, m);
            }

            public Material Unlit(string name, Color linear)
            {
                var m = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { name = name };
                m.SetColor("_BaseColor", Gamma(linear));
                return Save(name, m);
            }

            static Material Lit(string name, float smoothness)
            {
                var m = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name };
                m.SetFloat("_Smoothness", smoothness);
                return m;
            }

            static void Normal(Material m, string path, float strength)
            {
                m.SetTexture("_BumpMap", Load(path));
                m.SetFloat("_BumpScale", strength);
                m.EnableKeyword("_NORMALMAP");
            }

            static Texture2D Load(string path) => AssetDatabase.LoadAssetAtPath<Texture2D>(path)
                                                  ?? throw new InvalidOperationException($"Missing {path} (tools/props/prepare_room_textures.py).");

            Material Save(string name, Material m)
            {
                AssetDatabase.CreateAsset(m, $"{Generated}/{name}.mat");
                _materials[name] = m;
                return m;
            }

            public MeshRenderer Add(string name, MeshBuilder builder, Material material, bool lightmapped = true, bool smoothNormals = false)
            {
                Mesh mesh = builder.ToMesh(name, smoothNormals);
                if (lightmapped)
                {
                    UnwrapParam.SetDefaults(out UnwrapParam unwrap);
                    Unwrapping.GenerateSecondaryUVSet(mesh, unwrap);
                }
                AssetDatabase.CreateAsset(mesh, $"{Generated}/{name}.asset");
                var go = new GameObject(name);
                go.transform.SetParent(Root, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                if (!lightmapped)
                {
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                    renderer.receiveGI = ReceiveGI.LightProbes;
                }
                return renderer;
            }
        }

        /// <summary>A window's semicircular arch: points from the right end (angle 0) over the top to the left end.</summary>
        readonly struct Arch
        {
            public const int Steps = 32;
            readonly float _c, _r;

            public Arch(float centerX, float radius)
            {
                _c = centerX;
                _r = radius;
            }

            float Angle(int i) => Mathf.PI * i / Steps;
            public Vector3 Point(int i, float z) => new Vector3(_c + _r * Mathf.Cos(Angle(i)), Room.WindowSpring + _r * Mathf.Sin(Angle(i)), z);
            public Vector3 Inward(int i) => new Vector3(-Mathf.Cos(Angle(i)), -Mathf.Sin(Angle(i)), 0f);
        }

        /// <summary>
        /// Collects world-space geometry; UVs are a world box projection (tile metres per repeat), by each face's main
        /// axis. Faces are wound to face their given direction. For wood, each board (a box, or a profile swept along a
        /// wall) has its grain, the texture's v, along its length.
        /// </summary>
        sealed class MeshBuilder
        {
            readonly float _tile;
            readonly bool _woodGrain;
            /// <summary>While building a wooden board: its length's direction (zero otherwise).</summary>
            Vector3 _grain;
            readonly List<Vector3> _vertices = new List<Vector3>();
            readonly List<Vector3> _normals = new List<Vector3>();
            readonly List<Vector2> _uvs = new List<Vector2>();
            readonly List<int> _triangles = new List<int>();

            public MeshBuilder(float tile, bool woodGrain = false)
            {
                _tile = tile;
                _woodGrain = woodGrain;
            }

            static int MainAxis(Vector3 v)
            {
                Vector3 a = new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));
                return a.y >= a.x && a.y >= a.z ? 1 : a.x >= a.z ? 0 : 2;
            }

            Vector2 Uv(Vector3 p, Vector3 facing)
            {
                int face = MainAxis(facing);
                if (_grain != Vector3.zero)
                {
                    // Along the board: the grain is v. (Its ends, across the board, take the plain projection.)
                    int grain = MainAxis(_grain);
                    if (grain != face)
                        return new Vector2(p[3 - face - grain], p[grain]) / _tile;
                }
                Vector2 uv = face == 1 ? new Vector2(p.x, p.z) : face == 0 ? new Vector2(p.z, p.y) : new Vector2(p.x, p.y);
                return uv / _tile;
            }

            int Vertex(Vector3 p, Vector3 normal, Vector3 uvAxis)
            {
                _vertices.Add(p);
                _normals.Add(normal);
                _uvs.Add(Uv(p, uvAxis));
                return _vertices.Count - 1;
            }

            /// <summary>A flat quad (corners in order round it) facing `facing`.</summary>
            public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 facing) =>
                SmoothQuad(a, b, c, d, facing, facing, facing, facing);

            public void SmoothQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 na, Vector3 nb, Vector3 nc, Vector3 nd)
            {
                Vector3 facing = (na + nb + nc + nd).normalized;
                if (Vector3.Dot(Vector3.Cross(b - a, c - a), facing) < 0f)
                {
                    (b, d) = (d, b);
                    (nb, nd) = (nd, nb);
                }
                int i0 = Vertex(a, na, facing), i1 = Vertex(b, nb, facing), i2 = Vertex(c, nc, facing), i3 = Vertex(d, nd, facing);
                _triangles.AddRange(new[] { i0, i1, i2, i0, i2, i3 });
            }

            /// <summary>A rectangle in a wall's plane z = z (x0..x1, y0..y1).</summary>
            public void Rect(float x0, float x1, float y0, float y1, float z, Vector3 facing)
            {
                if (x1 - x0 < 0.001f || y1 - y0 < 0.001f)
                    return;
                Quad(new Vector3(x0, y0, z), new Vector3(x1, y0, z), new Vector3(x1, y1, z), new Vector3(x0, y1, z), facing);
            }

            /// <summary>An axis-aligned box's six faces.</summary>
            public void Box(Vector3 min, Vector3 max)
            {
                Vector3 size = max - min;
                if (_woodGrain)
                    _grain = size.y >= size.x && size.y >= size.z ? Vector3.up : size.x >= size.z ? Vector3.right : Vector3.forward;
                Vector3 c(int i) => new Vector3((i & 1) == 0 ? min.x : max.x, (i & 2) == 0 ? min.y : max.y, (i & 4) == 0 ? min.z : max.z);
                Quad(c(0), c(1), c(3), c(2), Vector3.back);
                Quad(c(4), c(5), c(7), c(6), Vector3.forward);
                Quad(c(0), c(2), c(6), c(4), Vector3.left);
                Quad(c(1), c(3), c(7), c(5), Vector3.right);
                Quad(c(0), c(1), c(5), c(4), Vector3.down);
                Quad(c(2), c(3), c(7), c(6), Vector3.up);
                _grain = Vector3.zero;
            }

            /// <summary>
            /// A profile [(out from the wall, height)] swept along wall runs [(start, end, normal into the room)]. The
            /// profile runs from the wall at the bottom, out and up, back to the wall at the top, so each facet faces
            /// to the right of its direction; facets are flat.
            /// </summary>
            public void Sweep((Vector3 start, Vector3 end, Vector3 inward)[] runs, (float d, float h)[] profile)
            {
                foreach ((Vector3 start, Vector3 end, Vector3 inward) in runs)
                {
                    if (_woodGrain)
                        _grain = end - start;
                    Vector3 P(Vector3 at, int k) => at + inward * profile[k].d + Vector3.up * profile[k].h;
                    for (int i = 0; i + 1 < profile.Length; i++)
                    {
                        float dd = profile[i + 1].d - profile[i].d, dh = profile[i + 1].h - profile[i].h;
                        Vector3 n = (inward * dh - Vector3.up * dd).normalized;
                        Quad(P(start, i), P(end, i), P(end, i + 1), P(start, i + 1), n);
                    }
                    foreach (Vector3 at in new[] { start, end })
                    {
                        Vector3 along = (end - start).normalized * (at == start ? -1f : 1f);
                        for (int k = 1; k + 1 < profile.Length; k++)
                            Triangle(P(at, 0), P(at, k), P(at, k + 1), along);
                    }
                }
                _grain = Vector3.zero;
            }

            void Triangle(Vector3 a, Vector3 b, Vector3 c, Vector3 facing)
            {
                if (Vector3.Cross(b - a, c - a).sqrMagnitude < 1e-12f)
                    return;
                if (Vector3.Dot(Vector3.Cross(b - a, c - a), facing) < 0f)
                    (b, c) = (c, b);
                _triangles.AddRange(new[] { Vertex(a, facing, facing), Vertex(b, facing, facing), Vertex(c, facing, facing) });
            }

            /// <summary>A grid of vertices (rows of `columns`), facing roughly `facing`; normals are recomputed.</summary>
            public void Grid(List<Vector3> points, int columns, Vector3 facing)
            {
                int start = _vertices.Count;
                foreach (Vector3 p in points)
                    Vertex(p, facing, facing);
                int rows = points.Count / columns;
                for (int j = 0; j + 1 < rows; j++)
                for (int i = 0; i + 1 < columns; i++)
                {
                    int a = start + j * columns + i, b = a + 1, c = a + columns + 1, d = a + columns;
                    if (Vector3.Dot(Vector3.Cross(_vertices[b] - _vertices[a], _vertices[c] - _vertices[a]), facing) < 0f)
                        (b, d) = (d, b);
                    _triangles.AddRange(new[] { a, b, c, a, c, d });
                }
            }

            public Mesh ToMesh(string name, bool recomputeNormals)
            {
                var mesh = new Mesh { name = name, indexFormat = _vertices.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                mesh.SetVertices(_vertices);
                mesh.SetNormals(_normals);
                mesh.SetUVs(0, _uvs);
                mesh.SetTriangles(_triangles, 0);
                if (recomputeNormals)
                    mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                mesh.RecalculateTangents();
                return mesh;
            }
        }
    }
}
