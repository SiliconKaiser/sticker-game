"""
Converts the room's Poly Haven props (art/polyhaven/<asset>/*.gltf) to Unity-ready FBX files in
Assets/_Project/Art/Room/Props: all of a prop's parts joined into one mesh, its origin at the middle of its base, real
size kept (the room bake scales each into its spot). Copies the colour and normal maps alongside.

Run: blender -b -P tools/props/export_props.py
"""
import shutil
from pathlib import Path

import bpy
from mathutils import Vector

ROOT = Path(__file__).resolve().parents[2]
SRC = ROOT / "art/polyhaven"
OUT = ROOT / "Assets/_Project/Art/Room/Props"
PROPS = {"table": "WoodenTable_01", "crate": "wooden_crate_01", "stool": "wooden_stool_02",
         "bucket": "wooden_bucket_02", "tin": "can_rusted"}
OUT.mkdir(parents=True, exist_ok=True)

for name, asset in PROPS.items():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=str(next((SRC / asset).glob("*.gltf"))))
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    for o in bpy.data.objects:
        o.select_set(o.type == "MESH")
    bpy.context.view_layer.objects.active = meshes[0]
    # bake parents' transforms into the meshes, then join
    for o in meshes:
        mw = o.matrix_world.copy()
        o.parent = None
        o.matrix_world = mw
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    if len(meshes) > 1:
        bpy.ops.object.join()
    mesh = bpy.context.view_layer.objects.active
    mesh.name = name
    lo = Vector([min(v.co[i] for v in mesh.data.vertices) for i in range(3)])
    hi = Vector([max(v.co[i] for v in mesh.data.vertices) for i in range(3)])
    base = Vector(((lo.x + hi.x) / 2, (lo.y + hi.y) / 2, lo.z))
    for v in mesh.data.vertices:
        v.co -= base
    mesh.data.materials.clear()
    for o in list(bpy.data.objects):
        if o != mesh:
            bpy.data.objects.remove(o)
    bpy.ops.export_scene.fbx(filepath=str(OUT / f"{name}.fbx"), use_selection=True, object_types={"MESH"},
                             apply_unit_scale=True, apply_scale_options="FBX_SCALE_ALL", axis_forward="-Z",
                             axis_up="Y", bake_space_transform=True, mesh_smooth_type="FACE", add_leaf_bones=False)
    textures = SRC / asset / "textures"
    shutil.copy(textures / f"{asset}_diff_1k.jpg", OUT / f"{name}-color.jpg")
    shutil.copy(textures / f"{asset}_nor_gl_1k.jpg", OUT / f"{name}-normal.jpg")
    print("PROP", name, [round(hi[i] - lo[i], 3) for i in range(3)])
