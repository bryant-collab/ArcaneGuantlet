"""
Procedural Blender 5.2 builder for Arcane Gauntlet's 4 biome Floor Splotch / Hazard 3D props
(strictly NO GORE; low-profile dark-fantasy silhouettes designed to pair with animated floor shaders).

Exports into assets/models/:
  - hazard_spore_mushroom.glb  (Blighted Cisterns — bioluminescent teal mushroom cluster, radius ~0.62m)
  - hazard_lava_rim.glb        (Obsidian Foundry — jagged basalt crust rim around molten pool, radius ~0.86m)
  - hazard_arcane_rune.glb     (Astral Sanctum — perimeter obsidian rune wedges & violet crystals, radius ~0.72m)
  - hazard_bone_cluster.glb    (Ashen Ossuary — flat scattered bones, ribs & soul-glint skull, radius ~0.68m)
"""

from __future__ import annotations

import math
import os
import random
import sys

import bmesh
import bpy
from mathutils import Euler, Matrix, Vector

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
if SCRIPT_DIR not in sys.path:
    sys.path.insert(0, SCRIPT_DIR)

import common as C


def _make_mushroom(
    prefix: str,
    base_xy: tuple[float, float],
    height: float,
    cap_radius: float,
    lean_angle_deg: float,
    lean_dir_deg: float,
    seed: int,
) -> list[bpy.types.Object]:
    """Build a single stylized curved-stem bioluminescent mushroom with glowing gills and cap spots."""
    parts: list[bpy.types.Object] = []
    rng = random.Random(seed)

    bx, by = base_xy
    dir_rad = math.radians(lean_dir_deg)
    dx = math.cos(dir_rad)
    dy = math.sin(dir_rad)
    lean_rad = math.radians(lean_angle_deg)

    # 3-segment gently curving tapered stem
    stem_r_base = cap_radius * 0.34
    stem_r_mid = cap_radius * 0.25
    stem_r_top = cap_radius * 0.20

    seg_h = height / 3.0
    p0 = Vector((bx, by, 0.0))
    # Slight progressive curve outward
    p1 = p0 + Vector((dx * seg_h * math.sin(lean_rad * 0.45), dy * seg_h * math.sin(lean_rad * 0.45), seg_h * 0.96))
    p2 = p1 + Vector((dx * seg_h * math.sin(lean_rad * 0.85), dy * seg_h * math.sin(lean_rad * 0.85), seg_h * 0.92))
    p3 = p2 + Vector((dx * seg_h * math.sin(lean_rad * 1.15), dy * seg_h * math.sin(lean_rad * 1.15), seg_h * 0.88))

    segments = [
        (p0, p1, stem_r_base, stem_r_mid),
        (p1, p2, stem_r_mid * 1.04, stem_r_top * 1.12),
        (p2, p3, stem_r_top * 1.10, stem_r_top * 0.95),
    ]
    for s_idx, (a, b, r1, r2) in enumerate(segments):
        vec = b - a
        length = vec.length
        mid = (a + b) * 0.5
        quat = vec.normalized().to_track_quat("Z", "Y")
        rot_deg = tuple(math.degrees(v) for v in quat.to_euler("XYZ"))
        parts.append(
            C.make_cylinder(
                f"{prefix}_stem_{s_idx}",
                radius_bottom=r1,
                radius_top=r2,
                height=length * 1.08,
                sides=7,
                loc=(mid.x, mid.y, mid.z),
                rot_deg=rot_deg,
                mat="mushroom_stem",
            )
        )

    # Cap orientation tilted slightly along the lean direction
    cap_vec = (p3 - p2).normalized()
    cap_quat = cap_vec.to_track_quat("Z", "Y")
    cap_rot_mat = cap_quat.to_matrix().to_4x4()
    cap_rot_deg = tuple(math.degrees(v) for v in cap_quat.to_euler("XYZ"))

    # Glowing bioluminescent gill underside disc
    gill_pos = p3 + cap_vec * (cap_radius * 0.04)
    parts.append(
        C.make_cylinder(
            f"{prefix}_gills",
            radius_bottom=cap_radius * 0.96,
            radius_top=cap_radius * 0.78,
            height=cap_radius * 0.24,
            sides=9,
            loc=(gill_pos.x, gill_pos.y, gill_pos.z),
            rot_deg=cap_rot_deg,
            mat="emissive_spore",
        )
    )

    # Sculpted faceted bell/umbrella cap (dark teal dome with organic irregular rim)
    bm = bmesh.new()
    sides = 9
    rings = [
        (cap_radius * 1.04, 0.0),                 # wide overhanging lip
        (cap_radius * 0.92, cap_radius * 0.34),   # mid dome
        (cap_radius * 0.54, cap_radius * 0.62),   # upper shoulder
    ]
    ring_verts = []
    for r_idx, (rad, z_val) in enumerate(rings):
        row = []
        for s in range(sides):
            ang = (2.0 * math.pi * s) / sides
            wobble = 1.0 + rng.uniform(-0.08, 0.08) if r_idx == 0 else 1.0 + rng.uniform(-0.04, 0.04)
            z_wobble = rng.uniform(-0.03, 0.03) * cap_radius if r_idx == 0 else 0.0
            row.append(bm.verts.new((math.cos(ang) * rad * wobble, math.sin(ang) * rad * wobble, z_val + z_wobble)))
        ring_verts.append(row)

    apex = bm.verts.new((0.0, 0.0, cap_radius * 0.78))
    # Connect rings
    for r_idx in range(len(ring_verts) - 1):
        r0 = ring_verts[r_idx]
        r1 = ring_verts[r_idx + 1]
        for s in range(sides):
            sn = (s + 1) % sides
            bm.faces.new((r0[s], r0[sn], r1[sn], r1[s]))
    # Connect top ring to apex
    top_row = ring_verts[-1]
    for s in range(sides):
        sn = (s + 1) % sides
        bm.faces.new((top_row[s], top_row[sn], apex))
    # Close underside so mesh is watertight
    bot_center = bm.verts.new((0.0, 0.0, cap_radius * 0.06))
    bot_row = ring_verts[0]
    for s in range(sides):
        sn = (s + 1) % sides
        bm.faces.new((bot_row[sn], bot_row[s], bot_center))

    cap_origin = p3 + cap_vec * (cap_radius * 0.06)
    xform = Matrix.Translation(cap_origin) @ cap_rot_mat
    bmesh.ops.transform(bm, matrix=xform, verts=bm.verts)
    parts.append(C.create_mesh_object(f"{prefix}_cap", bm, "mushroom_cap_dark", flat_shade=True))

    # Glowing bioluminescent cap spots / warts dotting the top of the dome
    spot_specs = [
        (0.0, 0.0, cap_radius * 0.76, cap_radius * 0.19),
        (cap_radius * 0.44, cap_radius * 0.18, cap_radius * 0.52, cap_radius * 0.16),
        (-cap_radius * 0.36, cap_radius * 0.32, cap_radius * 0.48, cap_radius * 0.15),
        (cap_radius * 0.12, -cap_radius * 0.44, cap_radius * 0.46, cap_radius * 0.14),
        (-cap_radius * 0.40, -cap_radius * 0.24, cap_radius * 0.42, cap_radius * 0.13),
    ]
    for sp_idx, (sx, sy, sz, sr) in enumerate(spot_specs):
        local_pos = Vector((sx, sy, sz))
        world_pos = xform @ local_pos
        parts.append(
            C.make_icosphere(
                f"{prefix}_spot_{sp_idx}",
                radius=sr,
                subdivisions=1,
                scale=(1.1, 1.1, 0.55),
                loc=(world_pos.x, world_pos.y, world_pos.z),
                rot_deg=cap_rot_deg,
                mat="emissive_spore_spot",
            )
        )

    return parts


def build_spore_mushroom() -> bpy.types.Object:
    """Blighted Cisterns: 5-mushroom bioluminescent fungal cluster with mossy pebbles."""
    parts: list[bpy.types.Object] = []

    # 1 tall hero mushroom + 2 medium angled mushrooms + 2 small sprouting caps
    cluster = [
        ("hero", (-0.04, 0.02), 0.36, 0.26, 8.0, 42.0, 11),
        ("med_a", (0.24, -0.14), 0.27, 0.19, 18.0, -32.0, 23),
        ("med_b", (-0.24, -0.16), 0.24, 0.17, 20.0, -142.0, 37),
        ("small_a", (0.16, 0.22), 0.18, 0.13, 22.0, 58.0, 49),
        ("small_b", (-0.18, 0.20), 0.15, 0.11, 24.0, 134.0, 61),
    ]
    for name, xy, h, cap_r, lean, lean_dir, seed in cluster:
        parts.extend(_make_mushroom(name, xy, h, cap_r, lean, lean_dir, seed))

    # Mossy base pebbles grounding the cluster onto the stone floor
    pebbles = [
        ((0.08, 0.06, 0.03), (0.14, 0.11, 0.05), "stone_moss", 71),
        ((-0.14, 0.06, 0.028), (0.12, 0.09, 0.045), "stone_dark", 73),
        ((0.30, 0.08, 0.025), (0.10, 0.08, 0.04), "stone_moss", 79),
        ((-0.30, 0.04, 0.024), (0.11, 0.08, 0.04), "stone_moss", 83),
    ]
    for idx, (loc, sc, mat, seed) in enumerate(pebbles):
        parts.append(
            C.make_icosphere(
                f"pebble_{idx}",
                radius=1.0,
                subdivisions=1,
                scale=sc,
                loc=loc,
                mat=mat,
                jitter=0.18,
                seed=seed,
            )
        )

    return C.join_and_finalize(parts, "hazard_spore_mushroom", pivot_mode="bottom_center")


def build_lava_rim() -> bpy.types.Object:
    """Obsidian Foundry: low-profile jagged basalt crust rim & glowing ember slag around lava pool."""
    parts: list[bpy.types.Object] = []
    rng = random.Random(204)

    # 11 irregular low-profile volcanic basalt chunks forming a broken organic ring (~0.74m-0.88m radius)
    chunk_count = 11
    for i in range(chunk_count):
        base_ang = (2.0 * math.pi * i) / chunk_count
        ang = base_ang + rng.uniform(-0.14, 0.14)
        dist = 0.76 + rng.uniform(-0.07, 0.08)
        cx = math.cos(ang) * dist
        cy = math.sin(ang) * dist

        sx = rng.uniform(0.18, 0.30)
        sy = rng.uniform(0.12, 0.20)
        sz = rng.uniform(0.055, 0.125)
        yaw_deg = math.degrees(ang) + 90.0 + rng.uniform(-18.0, 18.0)
        tilt_deg = rng.uniform(-12.0, 14.0)
        mat = "obsidian" if i % 3 == 0 else "basalt"

        parts.append(
            C.make_icosphere(
                f"crust_{i}",
                radius=1.0,
                subdivisions=1,
                scale=(sx, sy, sz),
                loc=(cx, cy, sz * 0.48),
                rot_deg=(tilt_deg, 0.0, yaw_deg),
                mat=mat,
                jitter=0.22,
                seed=300 + i * 7,
            )
        )

    # 4 small glowing ember slag rocks wedged along the inner rim
    for j in range(4):
        ang = (2.0 * math.pi * j) / 4.0 + 0.42
        dist = 0.68 + rng.uniform(-0.04, 0.05)
        ex = math.cos(ang) * dist
        ey = math.sin(ang) * dist
        parts.append(
            C.make_icosphere(
                f"ember_slag_{j}",
                radius=0.075,
                subdivisions=1,
                scale=(1.2, 0.85, 0.55),
                loc=(ex, ey, 0.042),
                rot_deg=(0.0, 0.0, math.degrees(ang)),
                mat="emissive_ember",
                jitter=0.16,
                seed=410 + j,
            )
        )

    return C.join_and_finalize(parts, "hazard_lava_rim", pivot_mode="bottom_center")


def build_arcane_rune() -> bpy.types.Object:
    """Astral Sanctum: 4 low-profile obsidian rune wedges with tilted violet arcane focus crystals."""
    parts: list[bpy.types.Object] = []

    pylon_radius = 0.66
    for i in range(4):
        ang_deg = i * 90.0 + 45.0
        ang = math.radians(ang_deg)
        px = math.cos(ang) * pylon_radius
        py = math.sin(ang) * pylon_radius

        # Low carved obsidian pedestal wedge
        parts.append(
            C.make_box(
                f"wedge_{i}",
                size=(0.18, 0.14, 0.08),
                loc=(px, py, 0.04),
                rot_deg=(0.0, 0.0, ang_deg + 90.0),
                mat="obsidian",
                bevel=0.02,
            )
        )

        # Tilted faceted arcane violet crystal shard pointing slightly inward
        in_x = px - math.cos(ang) * 0.04
        in_y = py - math.sin(ang) * 0.04
        parts.append(
            C.make_crystal(
                f"crystal_{i}",
                radius=0.055,
                height=0.22,
                sides=5,
                loc=(in_x, in_y, 0.15),
                rot_deg=(20.0, 0.0, ang_deg + 90.0),
                mat="emissive_ritual",
            )
        )

        # Tiny secondary crystal chip beside it
        side_ang = ang + 0.16
        sx = math.cos(side_ang) * (pylon_radius + 0.02)
        sy = math.sin(side_ang) * (pylon_radius + 0.02)
        parts.append(
            C.make_crystal(
                f"chip_{i}",
                radius=0.032,
                height=0.12,
                sides=4,
                loc=(sx, sy, 0.08),
                rot_deg=(-14.0, 0.0, ang_deg + 100.0),
                mat="emissive_ritual",
            )
        )

    return C.join_and_finalize(parts, "hazard_arcane_rune", pivot_mode="bottom_center")


def build_bone_cluster() -> bpy.types.Object:
    """Ashen Ossuary: low-profile flat scatter of stylized bones, ribs & half-buried skull (NO GORE)."""
    parts: list[bpy.types.Object] = []

    # 6 flat-resting stylized bones with knuckle ends (clearly low-profile, max height ~0.24m)
    bone_specs = [
        ((-0.20, 0.14, 0.048), (88, 4, 28), 0.58, 0.042, "bone_ivory"),
        ((0.20, -0.10, 0.056), (86, -6, -48), 0.56, 0.040, "bone_aged"),
        ((0.02, 0.24, 0.046), (90, 2, 76), 0.48, 0.038, "bone_ivory"),
        ((-0.26, -0.18, 0.046), (88, -3, -18), 0.50, 0.038, "bone_aged"),
        ((0.28, 0.18, 0.050), (84, 8, 112), 0.44, 0.035, "bone_ivory"),
        ((-0.04, -0.26, 0.052), (87, -5, 14), 0.46, 0.036, "bone_aged"),
    ]
    for idx, (loc, rot, length, radius, mat) in enumerate(bone_specs):
        parts.extend(C.make_bone(f"flat_bone_{idx}", length=length, radius=radius, loc=loc, rot_deg=rot, mat=mat))

    # 3 curved rib-like bone fragments peeking out of the ash
    rib_specs = [
        ((-0.34, 0.02, 0.075), (38, 18, 22), 0.34, "bone_aged"),
        ((0.34, -0.02, 0.070), (36, -20, -148), 0.32, "bone_ivory"),
        ((-0.08, 0.34, 0.068), (42, 12, 95), 0.30, "bone_aged"),
    ]
    for idx, (loc, rot, length, mat) in enumerate(rib_specs):
        parts.append(
            C.make_box(
                f"rib_{idx}",
                size=(0.045, 0.032, length),
                loc=loc,
                rot_deg=rot,
                mat=mat,
                bevel=0.012,
            )
        )

    # Half-buried tilted stylized dark-fantasy skull (NO GORE)
    skull_loc = (0.08, -0.02, 0.115)
    skull_rot = (18.0, -14.0, -24.0)
    skull_scale = 0.175
    parts.extend(
        C.make_stylized_skull(
            "scatter_skull",
            scale=skull_scale,
            loc=skull_loc,
            rot_deg=skull_rot,
            mat_bone="bone_ivory",
            mat_socket="void_dark",
        )
    )

    # Subtle ghostly cyan soulfire glints recessed inside the skull's eye sockets
    skull_xform = C._xform_matrix(skull_loc, skull_rot, (skull_scale, skull_scale, skull_scale))
    for s_idx, sx in enumerate((-0.32, 0.32)):
        glint_pos = skull_xform @ Vector((sx, -0.84, 0.14))
        parts.append(
            C.make_icosphere(
                f"soul_eye_{s_idx}",
                radius=0.022,
                subdivisions=1,
                loc=(glint_pos.x, glint_pos.y, glint_pos.z),
                mat="emissive_soul",
            )
        )

    # 3 tiny charred stone pebbles around the ash bed
    pebbles = [
        ((-0.38, -0.14, 0.022), (0.09, 0.07, 0.035), 501),
        ((0.36, 0.22, 0.020), (0.08, 0.06, 0.032), 507),
        ((0.12, -0.34, 0.022), (0.10, 0.07, 0.035), 513),
    ]
    for idx, (loc, sc, seed) in enumerate(pebbles):
        parts.append(
            C.make_icosphere(
                f"ash_pebble_{idx}",
                radius=1.0,
                subdivisions=1,
                scale=sc,
                loc=loc,
                mat="stone_dark",
                jitter=0.20,
                seed=seed,
            )
        )

    return C.join_and_finalize(parts, "hazard_bone_cluster", pivot_mode="bottom_center")


HAZARD_BUILDERS = [
    ("hazard_spore_mushroom", build_spore_mushroom),
    ("hazard_lava_rim", build_lava_rim),
    ("hazard_arcane_rune", build_arcane_rune),
    ("hazard_bone_cluster", build_bone_cluster),
]


def export_all_hazards(models_dir: str) -> list[str]:
    written: list[str] = []
    for name, fn in HAZARD_BUILDERS:
        C.reset_scene()
        obj = fn()
        out_path = os.path.join(models_dir, f"{name}.glb")
        C.export_glb(obj, out_path)
        written.append(out_path)
    return written


def render_hazards_preview(preview_path: str) -> None:
    """Render a close-up 4-up preview sheet of all biome floor hazards from the 2.5D camera angle."""
    C.reset_scene()
    scene = bpy.context.scene

    world = bpy.data.worlds.new("HazardPreviewWorld")
    scene.world = world
    if world.node_tree is None:
        world.use_nodes = True
    bg = world.node_tree.nodes.get("Background")
    if bg:
        bg.inputs["Color"].default_value = (0.04, 0.045, 0.065, 1.0)
        bg.inputs["Strength"].default_value = 0.70

    floor = C.make_box("floor", (14.0, 6.0, 0.10), (0.0, 0.0, -0.05), mat="stone_dark", bevel=0.0)
    floor.location = (0.0, 0.0, 0.0)

    spacing = 2.6
    start_x = -0.5 * (len(HAZARD_BUILDERS) - 1) * spacing
    for i, (name, fn) in enumerate(HAZARD_BUILDERS):
        obj = fn()
        obj.location = (start_x + i * spacing, 0.0, 0.0)

    def add_light(name: str, ltype: str, loc, rot_deg, energy: float, color):
        ldata = bpy.data.lights.new(name=name, type=ltype)
        ldata.energy = energy
        ldata.color = color
        lobj = bpy.data.objects.new(name=name, object_data=ldata)
        scene.collection.objects.link(lobj)
        lobj.location = loc
        lobj.rotation_euler = tuple(math.radians(a) for a in rot_deg)
        return lobj

    add_light("MoonKey", "SUN", (4.0, -8.0, 10.0), (48, 12, 20), 2.2, (0.76, 0.84, 1.0))
    add_light("WarmFill", "SUN", (-6.0, -6.0, 6.0), (58, -18, -30), 1.3, (1.0, 0.80, 0.58))

    cam_data = bpy.data.cameras.new("PreviewCamera")
    cam_data.type = "ORTHO"
    cam_data.ortho_scale = 11.0
    cam_obj = bpy.data.objects.new("PreviewCamera", cam_data)
    scene.collection.objects.link(cam_obj)
    scene.camera = cam_obj

    cam_pos = Vector((0.0, -8.0, 7.2))
    target = Vector((0.0, 0.0, 0.15))
    cam_obj.location = cam_pos
    cam_obj.rotation_euler = (target - cam_pos).to_track_quat("-Z", "Y").to_euler()

    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = 1600
    scene.render.resolution_y = 640
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.view_settings.view_transform = "AgX"

    os.makedirs(os.path.dirname(preview_path), exist_ok=True)
    scene.render.filepath = preview_path
    bpy.ops.render.render(write_still=True)
    print(f"[preview] Rendered {preview_path}")


if __name__ == "__main__":
    repo_root = os.path.abspath(os.path.join(SCRIPT_DIR, "..", ".."))
    models_dir = os.path.join(repo_root, "assets", "models")
    export_all_hazards(models_dir)

    if "--" in sys.argv:
        extra = sys.argv[sys.argv.index("--") + 1 :]
        if "--preview" in extra:
            idx = extra.index("--preview")
            if idx + 1 < len(extra):
                render_hazards_preview(extra[idx + 1])
