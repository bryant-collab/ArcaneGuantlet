"""
Single runner for Arcane Gauntlet's Blender 5.2 low-poly 3D dungeon kit & 6 generators.

Usage:
  blender --background --python tools/blender/build_all.py
  blender --background --python tools/blender/build_all.py -- --preview <path/to/preview.png>
"""

from __future__ import annotations

import math
import os
import sys

import bpy
from mathutils import Vector

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
if SCRIPT_DIR not in sys.path:
    sys.path.insert(0, SCRIPT_DIR)

import common as C
import build_dungeon_kit as kit
import build_generators as gens
import build_hazards as hazards


def render_preview_sheet(preview_path: str) -> None:
    """
    Assemble all 13 generated models on a clean dark-fantasy stone showcase floor
    (Row 1: 7 modular dungeon kit pieces; Row 2: 6 enemy generators), light them
    with moody moonlight + warm torch rim light, and render an orthographic/angled
    preview sheet via Blender 5.2 Eevee.
    """
    C.reset_scene()
    scene = bpy.context.scene

    # Dark moody world background matching BaseArena.cs
    world = bpy.data.worlds.new("PreviewWorld")
    scene.world = world
    if world.node_tree is None:
        world.use_nodes = True
    bg = world.node_tree.nodes.get("Background")
    if bg:
        bg.inputs["Color"].default_value = (0.04, 0.045, 0.07, 1.0)
        bg.inputs["Strength"].default_value = 0.65

    # Showcase floor slab
    floor = C.make_box("showcase_floor", (28.0, 12.0, 0.10), (0.0, 0.0, -0.05), mat="stone_dark", bevel=0.0)
    floor.location = (0.0, 0.0, 0.0)

    # Row 1 (back, Y = +2.4): 7 modular dungeon kit pieces
    row1_spacing = 3.2
    row1_start_x = -0.5 * (len(kit.DUNGEON_BUILDERS) - 1) * row1_spacing
    for i, (name, fn) in enumerate(kit.DUNGEON_BUILDERS):
        obj = fn()
        x = row1_start_x + i * row1_spacing
        y = 2.4
        z = 1.6 if name == "wall_torch" else 0.0
        obj.location = (x, y, z)
        # Slight 18-deg angle on architectural blocks so depth & bevels read clearly
        if name in ("wall_segment", "wall_cracked", "locked_door", "exit_stairs"):
            obj.rotation_euler = (0.0, 0.0, math.radians(-16.0))
        elif name == "wall_torch":
            # Add a subtle mounting block behind wall_torch so its mount point reads
            mount = C.make_box(f"{name}_mount", (0.8, 0.25, 1.8), (x, y + 0.14, 1.4), mat="stone_mid", bevel=0.03)
            mount.rotation_euler = (0.0, 0.0, 0.0)

    # Row 2 (front, Y = -2.2): 6 enemy generators
    row2_spacing = 3.2
    row2_start_x = -0.5 * (len(gens.GENERATOR_BUILDERS) - 1) * row2_spacing
    for i, (name, fn) in enumerate(gens.GENERATOR_BUILDERS):
        obj = fn()
        x = row2_start_x + i * row2_spacing
        y = -2.2
        obj.location = (x, y, 0.0)
        obj.rotation_euler = (0.0, 0.0, math.radians(-18.0))

    # Lighting: cool moonlight key + warm torch fill + soft rim light
    def add_light(name: str, ltype: str, loc, rot_deg, energy: float, color):
        ldata = bpy.data.lights.new(name=name, type=ltype)
        ldata.energy = energy
        ldata.color = color
        lobj = bpy.data.objects.new(name=name, object_data=ldata)
        scene.collection.objects.link(lobj)
        lobj.location = loc
        lobj.rotation_euler = tuple(math.radians(a) for a in rot_deg)
        return lobj

    add_light("MoonKey", "SUN", (6.0, -10.0, 14.0), (48, 12, 22), 2.4, (0.72, 0.80, 1.0))
    add_light("WarmFill", "SUN", (-8.0, -8.0, 8.0), (62, -18, -32), 1.4, (1.0, 0.78, 0.55))
    add_light("RimBack", "SUN", (0.0, 12.0, 10.0), (50, 0, 180), 1.2, (0.55, 0.70, 1.0))

    # Orthographic angled camera (matches top-down 2.5D Gauntlet camera perspective!)
    cam_data = bpy.data.cameras.new("PreviewCamera")
    cam_data.type = "ORTHO"
    cam_data.ortho_scale = 23.5
    cam_obj = bpy.data.objects.new("PreviewCamera", cam_data)
    scene.collection.objects.link(cam_obj)
    scene.camera = cam_obj

    cam_pos = Vector((0.0, -16.0, 12.5))
    target = Vector((0.0, 0.2, 1.0))
    direction = target - cam_pos
    cam_obj.location = cam_pos
    cam_obj.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()

    # Render settings (Eevee in Blender 5.2, fast & crisp 1920x1080)
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = 1920
    scene.render.resolution_y = 1080
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.view_settings.view_transform = "AgX"

    os.makedirs(os.path.dirname(preview_path), exist_ok=True)
    scene.render.filepath = preview_path
    bpy.ops.render.render(write_still=True)
    print(f"[preview] Rendered {preview_path}")


def main() -> None:
    repo_root = os.path.abspath(os.path.join(SCRIPT_DIR, "..", ".."))
    models_dir = os.path.join(repo_root, "assets", "models")

    preview_path = None
    if "--" in sys.argv:
        extra = sys.argv[sys.argv.index("--") + 1 :]
        if "--preview" in extra:
            idx = extra.index("--preview")
            if idx + 1 < len(extra):
                preview_path = extra[idx + 1]

    print(f"[build_all] Exporting 17 GLB assets into {models_dir}")
    kit_files = kit.export_all_dungeon_kit(models_dir)
    gen_files = gens.export_all_generators(models_dir)
    haz_files = hazards.export_all_hazards(models_dir)
    print(f"[build_all] Exported {len(kit_files)} dungeon pieces + {len(gen_files)} generators + {len(haz_files)} hazards = {len(kit_files) + len(gen_files) + len(haz_files)} GLBs.")

    if preview_path:
        render_preview_sheet(preview_path)


if __name__ == "__main__":
    main()
