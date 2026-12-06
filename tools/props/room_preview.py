"""
Room look preview, rendered in Blender (Cycles): the restorer's workroom with the mural band, plaster walls, plank floor,
mouldings, an arched window with sun, drop cloths, props and loose pieces. For judging the look before it's built in
Unity; also saved as art/room-preview/room-preview.blend to open and tweak by hand.

Run: blender -b -P tools/props/room_preview.py -- [--samples 96] [--views a,b] [--res 1280x720]
Needs local/room-preview/ from tools/props/preview_pieces.py. Renders go to local/screenshots/room-v2/preview-<view>.png.
"""
import math
import random
import sys
from pathlib import Path

import bpy
from mathutils import Vector

ROOT = Path(__file__).resolve().parents[2]
PH = ROOT / "art/polyhaven"
PREVIEW = ROOT / "local/room-preview"
OUT = ROOT / "local/screenshots/room-v2"

args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
def arg(name, default):
    return args[args.index(name) + 1] if name in args else default
SAMPLES = int(arg("--samples", "96"))
FILL = float(arg("--fill", "30"))
EXPOSURE = float(arg("--exposure", "0.8"))
VIEWS = arg("--views", "a,b").split(",")
RES = [int(v) for v in arg("--res", "1280x720").split("x")]

# Room (metres): x along the north/south walls, y along east/west, z up. Same layout as the game's room.
W, D, H = 6.2, 4.9, 3.8
T = 0.25  # wall thickness
BAND_LOW, BAND_HIGH = 0.75, 1.95
DOOR_X0, DOOR_X1, DOOR_TOP = 5.28, 6.14, 2.04
WIN_W, WIN_LOW, WIN_SPRING = 1.1, 2.15, 3.0
WIN_GAP = (W - 2 * WIN_W) / 3  # equal wall either side of and between the two windows
WINDOWS_X = (WIN_GAP + WIN_W / 2, W - WIN_GAP - WIN_W / 2)  # on the north wall; arch springs at WIN_SPRING, radius WIN_W/2
random.seed(3)

bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene


# ---------- materials ----------
def node_tree(mat):
    mat.use_nodes = True
    nt = mat.node_tree
    for n in list(nt.nodes):
        nt.nodes.remove(n)
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
    return nt, bsdf


def image(path, color=True):
    img = bpy.data.images.load(str(path), check_existing=True)
    if not color:
        img.colorspace_settings.name = "Non-Color"
    return img


def textured(name, folder, scale, tint=None, rough_mul=1.0):
    """A Poly Haven texture set, box-projected in world space; `scale` = texture repeats per metre."""
    mat = bpy.data.materials.new(name)
    nt, bsdf = node_tree(mat)
    geo = nt.nodes.new("ShaderNodeNewGeometry")
    mapping = nt.nodes.new("ShaderNodeMapping")
    mapping.inputs["Scale"].default_value = (scale, scale, scale)
    nt.links.new(geo.outputs["Position"], mapping.inputs["Vector"])
    stem = PH / folder / folder

    def tex(suffix, color):
        n = nt.nodes.new("ShaderNodeTexImage")
        n.image = image(f"{stem}_{suffix}_1k.jpg", color)
        n.projection = "BOX"
        n.projection_blend = 0.15
        nt.links.new(mapping.outputs["Vector"], n.inputs["Vector"])
        return n

    diff = tex("diff", True)
    color = diff.outputs["Color"]
    if tint:
        mix = nt.nodes.new("ShaderNodeMix")
        mix.data_type = "RGBA"
        mix.blend_type = "MULTIPLY"
        mix.inputs["Factor"].default_value = 1.0
        mix.inputs["B"].default_value = (*tint, 1)
        nt.links.new(color, mix.inputs["A"])
        color = mix.outputs["Result"]
    nt.links.new(color, bsdf.inputs["Base Color"])
    rough = tex("rough", False)
    rm = nt.nodes.new("ShaderNodeMath")
    rm.operation = "MULTIPLY"
    rm.inputs[1].default_value = rough_mul
    nt.links.new(rough.outputs["Color"], rm.inputs[0])
    nt.links.new(rm.outputs["Value"], bsdf.inputs["Roughness"])
    nor = tex("nor_gl", False)
    nm = nt.nodes.new("ShaderNodeNormalMap")
    nm.inputs["Strength"].default_value = 0.6
    nt.links.new(nor.outputs["Color"], nm.inputs["Color"])
    nt.links.new(nm.outputs["Normal"], bsdf.inputs["Normal"])
    return mat


def plain(name, rgb, rough=0.6):
    mat = bpy.data.materials.new(name)
    nt, bsdf = node_tree(mat)
    bsdf.inputs["Base Color"].default_value = (*rgb, 1)
    bsdf.inputs["Roughness"].default_value = rough
    return mat


def picture(name, path, rough=0.55):
    """An RGBA image on a quad's UVs, cut out by its alpha (mural band, loose pieces)."""
    mat = bpy.data.materials.new(name)
    nt, bsdf = node_tree(mat)
    t = nt.nodes.new("ShaderNodeTexImage")
    t.image = image(path)
    t.interpolation = "Linear"
    nt.links.new(t.outputs["Color"], bsdf.inputs["Base Color"])
    nt.links.new(t.outputs["Alpha"], bsdf.inputs["Alpha"])
    bsdf.inputs["Roughness"].default_value = rough
    return mat


PLASTER = textured("Plaster", "painted_plaster_wall", 0.45, tint=(1.77, 1.8, 1.57))
CEILING = textured("Ceiling plaster", "painted_plaster_wall", 0.3, tint=(1.9, 2.05, 1.95))
FLOOR = textured("Floor", "wood_floor", 0.35, tint=(1.6, 1.6, 1.5), rough_mul=0.9)
CLOTH = textured("Drop cloth", "hessian_380", 1.2, tint=(1.5, 2.0, 2.9))
TRIM_WOOD = plain("Trim wood", (0.30, 0.17, 0.08), 0.45)
TRIM_PAINT = plain("Trim paint", (0.92, 0.89, 0.82), 0.5)
WINDOW_PAINT = plain("Window paint", (0.95, 0.95, 0.93), 0.4)
DOOR_WOOD = plain("Door", (0.36, 0.22, 0.11), 0.5)


# ---------- geometry helpers ----------
def box(name, x0, y0, z0, x1, y1, z1, mat):
    bpy.ops.mesh.primitive_cube_add(location=((x0 + x1) / 2, (y0 + y1) / 2, (z0 + z1) / 2))
    o = bpy.context.object
    o.name = name
    o.scale = ((x1 - x0) / 2, (y1 - y0) / 2, (z1 - z0) / 2)
    bpy.ops.object.transform_apply(scale=True)
    o.data.materials.append(mat)
    return o


def boolean(target, cutter, op="DIFFERENCE"):
    m = target.modifiers.new("cut", "BOOLEAN")
    m.object = cutter
    m.operation = op
    m.solver = "EXACT"
    bpy.context.view_layer.objects.active = target
    bpy.ops.object.modifier_apply(modifier=m.name)
    bpy.data.objects.remove(cutter)


def arch_cutter(name, cx, y0, y1, inset=0.0):
    """A north-wall window opening's shape (rectangle + half disc on top) centred at x = cx, as a solid from y0 to y1."""
    half = WIN_W / 2 - inset
    rect = box(name, cx - half, y0, WIN_LOW + inset, cx + half, y1, WIN_SPRING, PLASTER)
    bpy.ops.mesh.primitive_cylinder_add(vertices=48, radius=half, depth=y1 - y0,
                                        location=(cx, (y0 + y1) / 2, WIN_SPRING), rotation=(math.pi / 2, 0, 0))
    disc = bpy.context.object
    boolean(rect, disc, "UNION")
    return rect


def sweep(name, path, profile, mat):
    """A moulding: a 2D profile [(out from wall, up)] swept along wall segments [(start, end, inward normal)]."""
    verts, faces = [], []
    for a, b, n in path:
        a, b, n = Vector(a), Vector(b), Vector(n)
        base = len(verts)
        for p in (a, b):
            for d, h in profile:
                verts.append(p + n * d + Vector((0, 0, h)))
        k = len(profile)
        for i in range(k - 1):
            faces.append((base + i, base + i + 1, base + k + i + 1, base + k + i))
        faces.append(tuple(base + i for i in range(k))[::-1])
        faces.append(tuple(base + k + i for i in range(k)))
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata([tuple(v) for v in verts], [], faces)
    mesh.update()
    o = bpy.data.objects.new(name, mesh)
    scene.collection.objects.link(o)
    o.data.materials.append(mat)
    for f in o.data.polygons:
        f.use_smooth = True
    return o


def quad(name, corners, mat):
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata([tuple(c) for c in corners], [], [(0, 1, 2, 3)])
    uv = mesh.uv_layers.new()
    for i, l in enumerate(mesh.loops):
        uv.data[i].uv = [(0, 0), (1, 0), (1, 1), (0, 1)][l.vertex_index]
    o = bpy.data.objects.new(name, mesh)
    scene.collection.objects.link(o)
    o.data.materials.append(mat)
    return o


def world_bounds(objs):
    pts = [o.matrix_world @ Vector(c) for o in objs if o.type == "MESH" for c in o.bound_box]
    return Vector([min(p[i] for p in pts) for i in range(3)]), Vector([max(p[i] for p in pts) for i in range(3)])


def place_model(asset, at, yaw_deg, height=None, tint=None, stretch_to=None):
    """Imports a Poly Haven glTF, optionally scales it to a height, sets it on the floor (or at at.z) at at, turned."""
    before = set(bpy.data.objects)
    bpy.ops.import_scene.gltf(filepath=str(next((PH / asset).glob("*.gltf"))))
    objs = [o for o in bpy.data.objects if o not in before]
    root = bpy.data.objects.new(f"{asset} root", None)
    scene.collection.objects.link(root)
    for o in objs:
        if o.parent is None:
            o.parent = root
    bpy.context.view_layer.update()
    lo, hi = world_bounds(objs)
    s = height / (hi.z - lo.z) if height else 1.0
    root.scale = (s, s, s * (stretch_to / (hi.z - lo.z) if stretch_to else 1.0))
    bpy.context.view_layer.update()
    lo, hi = world_bounds(objs)
    centre = (lo + hi) / 2
    root.location = Vector((at[0] - centre.x, at[1] - centre.y, (at[2] if len(at) > 2 else 0) - lo.z))
    bpy.context.view_layer.update()
    # turn about its own centre
    pivot = bpy.data.objects.new(f"{asset}", None)
    scene.collection.objects.link(pivot)
    pivot.location = (at[0], at[1], 0)
    root.parent = pivot
    root.location -= pivot.location
    pivot.rotation_euler.z = math.radians(yaw_deg)
    bpy.context.view_layer.update()
    if tint:
        for o in objs:
            for slot in getattr(o, "material_slots", []):
                m = slot.material.copy()
                slot.material = m
                bsdf = next(n for n in m.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
                link = bsdf.inputs["Base Color"].links[0] if bsdf.inputs["Base Color"].links else None
                hue = m.node_tree.nodes.new("ShaderNodeHueSaturation")
                hue.inputs["Hue"].default_value = tint[0]
                hue.inputs["Saturation"].default_value = tint[1]
                if link:
                    m.node_tree.links.new(link.from_socket, hue.inputs["Color"])
                    m.node_tree.links.new(hue.outputs["Color"], bsdf.inputs["Base Color"])
    return objs


# ---------- the room ----------
floor = box("Floor", -T, -T, -0.1, W + T, D + T, 0, FLOOR)
box("Ceiling", -T, -T, H, W + T, D + T, H + 0.1, CEILING)
box("Wall west", -T, -T, 0, 0, D + T, H, PLASTER)
north = box("Wall north", -T, D, 0, W + T, D + T, H, PLASTER)
south = box("Wall south", -T, -T, 0, W + T, 0, H, PLASTER)
boolean(south, box("door cut", DOOR_X0, -T - 0.1, 0, DOOR_X1, 0.1, DOOR_TOP, PLASTER))
box("Wall east", W, -T, 0, W + T, D + T, H, PLASTER)

# Windows on the north wall: a painted frame set halfway into the wall, two lower panes and an arched fanlight; a sill.
for cx in WINDOWS_X:
    boolean(north, arch_cutter("window cut", cx, D - 0.1, D + T + 0.1))
    frame = arch_cutter("Window frame", cx, D + 0.09, D + 0.15)
    frame.data.materials.clear()
    frame.data.materials.append(WINDOW_PAINT)
    for x0, x1 in ((cx - WIN_W / 2 + 0.05, cx - 0.025), (cx + 0.025, cx + WIN_W / 2 - 0.05)):
        boolean(frame, box("pane", x0, D, WIN_LOW + 0.05, x1, D + 0.3, WIN_SPRING - 0.03, PLASTER))
    fan = arch_cutter("fan", cx, D, D + 0.3, inset=0.05)
    boolean(fan, box("fan base", cx - 1, D - 0.1, 0, cx + 1, D + 0.4, WIN_SPRING + 0.03, PLASTER))
    boolean(frame, fan)
    box("Window sill", cx - WIN_W / 2 - 0.08, D - 0.06, WIN_LOW - 0.035, cx + WIN_W / 2 + 0.08, D + 0.12, WIN_LOW, WINDOW_PAINT)

# Door: a panelled slab with a frame.
box("Door", DOOR_X0, -0.06, 0, DOOR_X1, -0.02, DOOR_TOP, DOOR_WOOD)
for x0, x1, z0, z1 in ((DOOR_X0 - 0.07, DOOR_X0, 0, DOOR_TOP + 0.07), (DOOR_X1, DOOR_X1 + 0.06, 0, DOOR_TOP + 0.07),
                       (DOOR_X0 - 0.07, DOOR_X1 + 0.06, DOOR_TOP, DOOR_TOP + 0.07)):
    box("Door frame", x0, -0.01, z0, x1, 0.025, z1, TRIM_WOOD)
for z0, z1 in ((0.25, 0.95), (1.15, 1.85)):
    box("Door panel", DOOR_X0 + 0.12, -0.025, z0, DOOR_X1 - 0.12, -0.015, z1, TRIM_WOOD)

# Mouldings around the walls (the door breaks the rail and skirting).
inward = {"south": (0, 1, 0), "west": (1, 0, 0), "north": (0, -1, 0), "east": (-1, 0, 0)}
around = [((DOOR_X0 - 0.07, 0, 0), (0, 0, 0), inward["south"]), ((0, 0, 0), (0, D, 0), inward["west"]),
          ((0, D, 0), (W, D, 0), inward["north"]), ((W, D, 0), (W, 0, 0), inward["east"])]
closed = around[1:] + [((W, 0, 0), (0, 0, 0), inward["south"])]
skirting = [(0, 0), (0.02, 0), (0.02, 0.15), (0.012, 0.165), (0.01, 0.175), (0, 0.175)]
sweep("Skirting", around[:1] + around[1:], skirting, TRIM_WOOD)
rail = [(0, BAND_LOW - 0.10), (0.018, BAND_LOW - 0.095), (0.03, BAND_LOW - 0.075), (0.032, BAND_LOW - 0.03),
        (0.026, BAND_LOW - 0.008), (0.012, BAND_LOW + 0.002), (0, BAND_LOW + 0.002)]
sweep("Dado rail", around, rail, TRIM_WOOD)
crown = [(0, H - 0.17), (0.02, H - 0.16), (0.03, H - 0.13), (0.06, H - 0.09), (0.1, H - 0.05), (0.13, H - 0.03),
         (0.15, H - 0.02), (0.15, H), (0, H)]
sweep("Crown moulding", closed, crown, TRIM_PAINT)

# The mural band: each wall's slice of the strip, pieces missing where they lie around the room.
bands = {"south": [(5.24, 0), (0, 0)], "west": [(0, 0), (0, D)], "north": [(0, D), (W, D)], "east": [(W, D), (W, 0)]}
for name, (a, b) in bands.items():
    n = Vector(inward[name]) * 0.002
    a, b = Vector((*a, 0)) + n, Vector((*b, 0)) + n
    quad(f"Band {name}", [a + Vector((0, 0, BAND_LOW)), b + Vector((0, 0, BAND_LOW)),
                          b + Vector((0, 0, BAND_HIGH)), a + Vector((0, 0, BAND_HIGH))],
         picture(f"Band {name}", PREVIEW / f"band-{name}.png"))


# ---------- drop cloths ----------
def cloth(name, cx, cy, sx, sy, yaw):
    bpy.ops.mesh.primitive_grid_add(x_subdivisions=60, y_subdivisions=60, size=1, location=(cx, cy, 0.004))
    o = bpy.context.object
    o.name = name
    o.scale = (sx, sy, 1)
    o.rotation_euler.z = math.radians(yaw)
    bpy.ops.object.transform_apply(scale=True, rotation=True)
    for v in o.data.vertices:  # gentle wrinkles, a lifted fold along one edge
        x, y = v.co.x, v.co.y
        v.co.z += 0.006 * (math.sin(x * 9 + y * 4) * 0.5 + math.sin(y * 13 - x * 3) * 0.3 + random.random() * 0.2)
        edge = (y + sy / 2) / sy
        if edge < 0.06:
            v.co.z += 0.03 * (1 - edge / 0.06) ** 2
    o.data.materials.append(CLOTH)
    for f in o.data.polygons:
        f.use_smooth = True
    return o


cloth("Drop cloth 1", 1.9, 3.1, 2.3, 1.6, 8)
cloth("Drop cloth 2", 4.4, 1.3, 1.9, 1.4, -14)


# ---------- props ----------
place_model("wooden_stool_02", (5.75, 3.7), 80, height=0.42)
place_model("wooden_crate_01", (5.65, 4.55), 180)
place_model("wooden_bucket_02", (0.5, 4.45), 0)
place_model("can_rusted", (0.95, 4.6), 30, tint=(0.0, 1.0), height=0.255)
place_model("can_rusted", (1.2, 4.45), 110, tint=(0.33, 0.7), height=0.255)
place_model("can_rusted", (0.55, 3.95), 200, tint=(0.6, 0.6), height=0.255)
table = place_model("WoodenTable_01", (3.6, 3.0), 75, stretch_to=0.78)
table_top = world_bounds(table)[1].z

# ---------- loose pieces ----------
pieces = [l.split() for l in (PREVIEW / "pieces.txt").read_text().split("\n")]
random.shuffle(pieces)
spots = ([(1.9, 3.1, 2.0, 1.3, 0.012)] * 26 + [(4.4, 1.3, 1.6, 1.1, 0.012)] * 20 + [(3.6, 3.0, 0.9, 0.35, table_top + 0.002)] * 9
         + [(3.0, 2.0, 5.0, 3.4, 0.002)] * 22)
for (pid, w, h), (cx, cy, sx, sy, z) in zip(pieces, spots):
    w, h = int(w) * 0.002, int(h) * 0.002
    x, y = cx + (random.random() - 0.5) * sx, cy + (random.random() - 0.5) * sy
    a = random.random() * math.tau
    c, s = math.cos(a), math.sin(a)
    corners = [Vector((x + c * px - s * py, y + s * px + c * py, z + random.random() * 0.004))
               for px, py in ((-w / 2, -h / 2), (w / 2, -h / 2), (w / 2, h / 2), (-w / 2, h / 2))]
    quad(f"Piece {pid}", corners, picture(f"Piece {pid}", PREVIEW / "pieces" / f"{pid}.png", rough=0.6))


# ---------- light ----------
world = bpy.data.worlds.new("Sky")
scene.world = world
world.use_nodes = True
bg = world.node_tree.nodes["Background"]
bg.inputs["Color"].default_value = (0.55, 0.72, 1.0, 1)
bg.inputs["Strength"].default_value = 6.0

sun_data = bpy.data.lights.new("Sun", "SUN")
sun_data.energy = 7.0
sun_data.angle = math.radians(1.5)
sun_data.color = (1.0, 0.9, 0.78)
sun = bpy.data.objects.new("Sun", sun_data)
scene.collection.objects.link(sun)
# light travels west (-x), down, and a little north: patch on the floor towards the room's middle
# light travels south (-y), down, a little east: patches on the floor towards the room's middle
direction = Vector((0.3, -1.0, -0.6)).normalized()
sun.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()

for k, cx in enumerate(WINDOWS_X):
    portal_data = bpy.data.lights.new(f"Window portal {k}", "AREA")
    portal_data.shape = "RECTANGLE"
    portal_data.size, portal_data.size_y = WIN_W, 1.45
    if hasattr(portal_data.cycles, "is_portal"):
        portal_data.cycles.is_portal = True
    portal = bpy.data.objects.new(f"Window portal {k}", portal_data)
    scene.collection.objects.link(portal)
    portal.location = (cx, D + 0.2, (WIN_LOW + WIN_SPRING + WIN_W / 2) / 2)
    portal.rotation_euler = Vector((0, -1, 0)).to_track_quat("-Z", "Y").to_euler()

# Soft fill from the ceiling: stands in for daylight bouncing round a bright room (baked the same way in Unity).
fill_data = bpy.data.lights.new("Ceiling fill", "AREA")
fill_data.shape = "RECTANGLE"
fill_data.size, fill_data.size_y = W - 0.6, D - 0.6
fill_data.energy = FILL
fill_data.color = (1.0, 0.93, 0.85)
fill = bpy.data.objects.new("Ceiling fill", fill_data)
scene.collection.objects.link(fill)
fill.location = (W / 2, D / 2, H - 0.05)


# ---------- cameras, render ----------
def camera(name, at, look, lens=17):
    cd = bpy.data.cameras.new(name)
    cd.lens = lens
    o = bpy.data.objects.new(name, cd)
    scene.collection.objects.link(o)
    o.location = at
    o.rotation_euler = (Vector(look) - Vector(at)).to_track_quat("-Z", "Y").to_euler()
    return o


cams = {"a": camera("Camera A (south-west corner)", (0.45, 0.45, 1.6), (4.2, 4.9, 1.6)),
        "b": camera("Camera B (north-west corner)", (0.5, 4.4, 1.6), (5.4, 0.8, 1.1))}

scene.render.engine = "CYCLES"
scene.cycles.device = "CPU"
scene.cycles.samples = SAMPLES
scene.cycles.use_denoising = True
scene.cycles.max_bounces = 6
scene.cycles.diffuse_bounces = 8
scene.render.resolution_x, scene.render.resolution_y = RES
scene.render.image_settings.file_format = "PNG"
scene.view_settings.view_transform = "AgX"
try:
    scene.view_settings.look = "AgX - Base Contrast"
except TypeError:
    pass
scene.view_settings.exposure = EXPOSURE

blend = ROOT / "art/room-preview/room-preview.blend"
blend.parent.mkdir(parents=True, exist_ok=True)
scene.camera = cams["a"]
bpy.ops.wm.save_as_mainfile(filepath=str(blend))
bpy.ops.file.make_paths_relative()
bpy.ops.wm.save_mainfile()

for v in VIEWS:
    scene.camera = cams[v]
    scene.render.filepath = str(OUT / f"preview-{v}.png")
    bpy.ops.render.render(write_still=True)
    print("rendered", scene.render.filepath)
