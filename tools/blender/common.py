"""
Shared Blender 5.2 utilities for Arcane Gauntlet low-poly 3D dungeon kit & generators.

Coordinate & scale conventions (matching src/Core/BaseArena.cs):
- Modular tile footprint: 2.0m x 2.0m
- Wall height: 3.4m, wall thickness: 1.0m
- Pillar height: 3.75m, pillar base: 1.15m x 1.15m
- Blender uses Z-up; glTF 2.0 export (export_yup=True) maps:
    Blender +X -> Godot +X
    Blender +Z -> Godot +Y (Up)
    Blender -Y -> Godot +Z (Forward / out from north wall into room)
- Pivot rule: Bottom-center at (0, 0, 0), except wall_torch which pivots at
  its wall-mount backplate (0, 0, 0) and extends toward Blender -Y (Godot +Z).
"""

from __future__ import annotations

import math
import os
import random
from typing import Iterable, Sequence

import bmesh
import bpy
from mathutils import Euler, Matrix, Vector

# Shared metric constants aligned with src/Core/BaseArena.cs
TILE_SIZE = 2.0
WALL_HEIGHT = 3.4
WALL_THICKNESS = 1.0
PILLAR_HEIGHT = 3.75
PILLAR_WIDTH = 1.15

# Palette matched to assets/textures/dungeon_wall.png & dungeon_floor.png
# All RGB values are linear-friendly dark-fantasy tones (strictly no gore).
MATERIAL_SPECS: dict[str, dict] = {
    # Stone tones (cool slate, charcoal, warm ochre-grey accent, mossy crevice, dark basalt)
    "stone_dark": {"color": (0.09, 0.10, 0.13, 1.0), "roughness": 0.90, "metallic": 0.04},
    "stone_mid": {"color": (0.16, 0.18, 0.22, 1.0), "roughness": 0.86, "metallic": 0.05},
    "stone_light": {"color": (0.25, 0.27, 0.31, 1.0), "roughness": 0.84, "metallic": 0.05},
    "stone_warm": {"color": (0.22, 0.17, 0.14, 1.0), "roughness": 0.88, "metallic": 0.03},
    "stone_moss": {"color": (0.10, 0.16, 0.10, 1.0), "roughness": 0.92, "metallic": 0.0},
    "obsidian": {"color": (0.045, 0.045, 0.065, 1.0), "roughness": 0.36, "metallic": 0.25},
    "basalt": {"color": (0.075, 0.070, 0.080, 1.0), "roughness": 0.78, "metallic": 0.10},
    # Metals & Wood & Bone (no gore, weathered dark-fantasy)
    "iron_dark": {"color": (0.10, 0.11, 0.13, 1.0), "roughness": 0.48, "metallic": 0.82},
    "iron_bronze": {"color": (0.34, 0.25, 0.14, 1.0), "roughness": 0.42, "metallic": 0.78},
    "wood_dark": {"color": (0.14, 0.09, 0.06, 1.0), "roughness": 0.85, "metallic": 0.0},
    "wood_plank": {"color": (0.23, 0.15, 0.09, 1.0), "roughness": 0.82, "metallic": 0.0},
    "roof_slate": {"color": (0.11, 0.13, 0.18, 1.0), "roughness": 0.76, "metallic": 0.10},
    "thatch_hide": {"color": (0.24, 0.19, 0.12, 1.0), "roughness": 0.90, "metallic": 0.0},
    "bone_ivory": {"color": (0.68, 0.63, 0.52, 1.0), "roughness": 0.72, "metallic": 0.0},
    "bone_aged": {"color": (0.44, 0.40, 0.33, 1.0), "roughness": 0.80, "metallic": 0.0},
    "void_dark": {"color": (0.015, 0.015, 0.025, 1.0), "roughness": 0.95, "metallic": 0.0},
    # Emissive accents (exported with emissiveFactor + KHR_materials_emissive_strength)
    "emissive_flame": {
        "color": (1.0, 0.62, 0.14, 1.0),
        "roughness": 0.30,
        "metallic": 0.0,
        "emission": (1.0, 0.50, 0.08, 1.0),
        "emission_strength": 3.5,
    },
    "emissive_ember": {
        "color": (0.95, 0.35, 0.08, 1.0),
        "roughness": 0.45,
        "metallic": 0.0,
        "emission": (1.0, 0.32, 0.06, 1.0),
        "emission_strength": 2.4,
    },
    "emissive_lock": {
        "color": (1.0, 0.78, 0.22, 1.0),
        "roughness": 0.30,
        "metallic": 0.20,
        "emission": (1.0, 0.70, 0.15, 1.0),
        "emission_strength": 2.8,
    },
    "emissive_teleporter": {
        "color": (0.18, 0.82, 1.0, 1.0),
        "roughness": 0.20,
        "metallic": 0.0,
        "emission": (0.15, 0.78, 1.0, 1.0),
        "emission_strength": 3.4,
    },
    "emissive_exit": {
        "color": (0.30, 0.95, 0.52, 1.0),
        "roughness": 0.25,
        "metallic": 0.0,
        "emission": (0.28, 0.95, 0.48, 1.0),
        "emission_strength": 3.0,
    },
    "emissive_crack": {
        "color": (0.85, 0.55, 0.18, 1.0),
        "roughness": 0.50,
        "metallic": 0.0,
        "emission": (0.90, 0.48, 0.12, 1.0),
        "emission_strength": 1.6,
    },
    # Generator tier-accent emissives (distinct per enemy archetype)
    "emissive_wraith": {
        "color": (0.32, 0.76, 1.0, 1.0),
        "roughness": 0.22,
        "metallic": 0.0,
        "emission": (0.26, 0.72, 1.0, 1.0),
        "emission_strength": 3.2,
    },
    "emissive_ghoul": {
        "color": (0.35, 0.92, 0.42, 1.0),
        "roughness": 0.28,
        "metallic": 0.0,
        "emission": (0.30, 0.90, 0.36, 1.0),
        "emission_strength": 2.8,
    },
    "emissive_hell": {
        "color": (1.0, 0.34, 0.08, 1.0),
        "roughness": 0.22,
        "metallic": 0.0,
        "emission": (1.0, 0.30, 0.05, 1.0),
        "emission_strength": 3.8,
    },
    "emissive_goblin": {
        "color": (1.0, 0.68, 0.16, 1.0),
        "roughness": 0.25,
        "metallic": 0.0,
        "emission": (1.0, 0.62, 0.10, 1.0),
        "emission_strength": 3.0,
    },
    "emissive_ritual": {
        "color": (0.78, 0.26, 1.0, 1.0),
        "roughness": 0.20,
        "metallic": 0.0,
        "emission": (0.75, 0.22, 1.0, 1.0),
        "emission_strength": 3.4,
    },
    "emissive_obelisk": {
        "color": (0.72, 0.80, 1.0, 1.0),
        "roughness": 0.18,
        "metallic": 0.0,
        "emission": (0.68, 0.76, 1.0, 1.0),
        "emission_strength": 3.8,
    },
    # Biome floor hazard materials
    "mushroom_stem": {"color": (0.58, 0.68, 0.62, 1.0), "roughness": 0.84, "metallic": 0.0},
    "mushroom_cap_dark": {"color": (0.06, 0.24, 0.26, 1.0), "roughness": 0.56, "metallic": 0.04},
    "emissive_spore": {
        "color": (0.20, 0.92, 0.76, 1.0),
        "roughness": 0.35,
        "metallic": 0.0,
        "emission": (0.14, 0.95, 0.76, 1.0),
        "emission_strength": 2.6,
    },
    "emissive_spore_spot": {
        "color": (0.48, 1.0, 0.88, 1.0),
        "roughness": 0.25,
        "metallic": 0.0,
        "emission": (0.32, 1.0, 0.84, 1.0),
        "emission_strength": 3.6,
    },
    "emissive_soul": {
        "color": (0.42, 0.92, 1.0, 1.0),
        "roughness": 0.20,
        "metallic": 0.0,
        "emission": (0.26, 0.84, 1.0, 1.0),
        "emission_strength": 3.2,
    },
}


def reset_scene() -> None:
    """Clear all objects, meshes, materials, and orphaned data blocks cleanly."""
    bpy.ops.wm.read_factory_settings(use_empty=True)


def get_material(name: str) -> bpy.types.Material:
    """Fetch or create a dark-fantasy Principled BSDF material by palette name."""
    existing = bpy.data.materials.get(name)
    if existing is not None:
        return existing

    spec = MATERIAL_SPECS[name]
    mat = bpy.data.materials.new(name=name)
    if mat.node_tree is None:
        mat.use_nodes = True

    nt = mat.node_tree
    bsdf = nt.nodes.get("Principled BSDF")
    if bsdf is None:
        nt.nodes.clear()
        bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
        out = nt.nodes.new("ShaderNodeOutputMaterial")
        nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])

    bsdf.inputs["Base Color"].default_value = spec["color"]
    bsdf.inputs["Roughness"].default_value = spec.get("roughness", 0.85)
    bsdf.inputs["Metallic"].default_value = spec.get("metallic", 0.0)

    if "emission" in spec:
        bsdf.inputs["Emission Color"].default_value = spec["emission"]
        bsdf.inputs["Emission Strength"].default_value = spec.get("emission_strength", 2.5)
    else:
        bsdf.inputs["Emission Color"].default_value = (0.0, 0.0, 0.0, 1.0)
        bsdf.inputs["Emission Strength"].default_value = 0.0

    return mat


def _ensure_mat_slot(obj: bpy.types.Object, mat_name: str) -> int:
    mat = get_material(mat_name)
    for idx, slot in enumerate(obj.data.materials):
        if slot == mat:
            return idx
    obj.data.materials.append(mat)
    return len(obj.data.materials) - 1


def create_mesh_object(
    name: str,
    bm: bmesh.types.BMesh,
    mat_name: str,
    flat_shade: bool = True,
) -> bpy.types.Object:
    """Convert a BMesh into a scene object with clean normals, box UVs, and material."""
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    uv_layer = bm.loops.layers.uv.verify()

    # Deterministic triplanar-style box UV projection so textures/shaders work cleanly
    for face in bm.faces:
        n = face.normal
        ax, ay, az = abs(n.x), abs(n.y), abs(n.z)
        for loop in face.loops:
            co = loop.vert.co
            if az >= ax and az >= ay:
                loop[uv_layer].uv = (co.x * 0.5, co.y * 0.5)
            elif ax >= ay and ax >= az:
                loop[uv_layer].uv = (co.y * 0.5, co.z * 0.5)
            else:
                loop[uv_layer].uv = (co.x * 0.5, co.z * 0.5)

    mesh = bpy.data.meshes.new(name)
    bm.to_mesh(mesh)
    bm.free()

    mesh.polygons.foreach_set("use_smooth", [not flat_shade] * len(mesh.polygons))
    mesh.update()

    obj = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    _ensure_mat_slot(obj, mat_name)
    return obj


def _xform_matrix(
    loc: Sequence[float] = (0.0, 0.0, 0.0),
    rot_deg: Sequence[float] = (0.0, 0.0, 0.0),
    scale: Sequence[float] = (1.0, 1.0, 1.0),
) -> Matrix:
    t = Matrix.Translation(Vector(loc))
    r = Euler([math.radians(a) for a in rot_deg], "XYZ").to_matrix().to_4x4()
    s = Matrix.Diagonal((scale[0], scale[1], scale[2], 1.0))
    return t @ r @ s


def make_box(
    name: str,
    size: Sequence[float],
    loc: Sequence[float] = (0.0, 0.0, 0.0),
    rot_deg: Sequence[float] = (0.0, 0.0, 0.0),
    mat: str = "stone_mid",
    bevel: float = 0.03,
    segments: int = 1,
) -> bpy.types.Object:
    """Create a stylized beveled box centered at loc with dimensions (sx, sy, sz)."""
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0)
    bmesh.ops.scale(bm, vec=Vector(size), verts=bm.verts)
    if bevel > 0.0:
        max_b = min(size[0], size[1], size[2]) * 0.42
        b = min(bevel, max_b)
        bmesh.ops.bevel(
            bm,
            geom=list(bm.edges),
            offset=b,
            segments=segments,
            affect="EDGES",
            clamp_overlap=True,
        )
    bmesh.ops.transform(bm, matrix=_xform_matrix(loc, rot_deg), verts=bm.verts)
    return create_mesh_object(name, bm, mat, flat_shade=True)


def make_cylinder(
    name: str,
    radius_bottom: float,
    radius_top: float,
    height: float,
    sides: int = 8,
    loc: Sequence[float] = (0.0, 0.0, 0.0),
    rot_deg: Sequence[float] = (0.0, 0.0, 0.0),
    mat: str = "stone_mid",
    bevel: float = 0.0,
) -> bpy.types.Object:
    """Create a low-poly cone/cylinder centered at loc along Z."""
    bm = bmesh.new()
    bmesh.ops.create_cone(
        bm,
        cap_ends=True,
        cap_tris=False,
        segments=sides,
        radius1=radius_bottom,
        radius2=radius_top,
        depth=height,
    )
    if bevel > 0.0 and radius_bottom > 0.01 and radius_top > 0.01:
        cap_edges = [e for e in bm.edges if abs(e.verts[0].co.z - e.verts[1].co.z) < 1e-4]
        if cap_edges:
            bmesh.ops.bevel(
                bm,
                geom=cap_edges,
                offset=min(bevel, height * 0.25),
                segments=1,
                affect="EDGES",
                clamp_overlap=True,
            )
    bmesh.ops.transform(bm, matrix=_xform_matrix(loc, rot_deg), verts=bm.verts)
    return create_mesh_object(name, bm, mat, flat_shade=True)


def make_icosphere(
    name: str,
    radius: float,
    subdivisions: int = 1,
    scale: Sequence[float] = (1.0, 1.0, 1.0),
    loc: Sequence[float] = (0.0, 0.0, 0.0),
    rot_deg: Sequence[float] = (0.0, 0.0, 0.0),
    mat: str = "stone_mid",
    jitter: float = 0.0,
    seed: int = 0,
) -> bpy.types.Object:
    """Create a stylized faceted rock/flame/skull/bomb orb."""
    bm = bmesh.new()
    bmesh.ops.create_icosphere(bm, subdivisions=subdivisions, radius=radius)
    if jitter > 0.0:
        rng = random.Random(seed)
        for v in bm.verts:
            f = 1.0 + rng.uniform(-jitter, jitter)
            v.co *= f
    bmesh.ops.transform(bm, matrix=_xform_matrix(loc, rot_deg, scale), verts=bm.verts)
    return create_mesh_object(name, bm, mat, flat_shade=True)


def make_ring(
    name: str,
    outer_r: float,
    inner_r: float,
    height: float,
    sides: int = 12,
    loc: Sequence[float] = (0.0, 0.0, 0.0),
    rot_deg: Sequence[float] = (0.0, 0.0, 0.0),
    mat: str = "emissive_teleporter",
) -> bpy.types.Object:
    """Create a flat faceted annular ring centered at loc."""
    bm = bmesh.new()
    hz = height * 0.5
    top_out, top_in, bot_out, bot_in = [], [], [], []
    for i in range(sides):
        ang = (2.0 * math.pi * i) / sides
        ca, sa = math.cos(ang), math.sin(ang)
        top_out.append(bm.verts.new((ca * outer_r, sa * outer_r, hz)))
        top_in.append(bm.verts.new((ca * inner_r, sa * inner_r, hz)))
        bot_out.append(bm.verts.new((ca * outer_r, sa * outer_r, -hz)))
        bot_in.append(bm.verts.new((ca * inner_r, sa * inner_r, -hz)))

    for i in range(sides):
        j = (i + 1) % sides
        bm.faces.new((top_out[i], top_out[j], top_in[j], top_in[i]))
        bm.faces.new((bot_in[i], bot_in[j], bot_out[j], bot_out[i]))
        bm.faces.new((bot_out[i], bot_out[j], top_out[j], top_out[i]))
        bm.faces.new((top_in[i], top_in[j], bot_in[j], bot_in[i]))

    bmesh.ops.transform(bm, matrix=_xform_matrix(loc, rot_deg), verts=bm.verts)
    return create_mesh_object(name, bm, mat, flat_shade=True)


def make_crystal(
    name: str,
    radius: float,
    height: float,
    sides: int = 5,
    loc: Sequence[float] = (0.0, 0.0, 0.0),
    rot_deg: Sequence[float] = (0.0, 0.0, 0.0),
    mat: str = "emissive_ritual",
) -> bpy.types.Object:
    """Create a double-pointed faceted crystal centered at loc."""
    bm = bmesh.new()
    top = bm.verts.new((0.0, 0.0, height * 0.5))
    bot = bm.verts.new((0.0, 0.0, -height * 0.5))
    mid_top = []
    mid_bot = []
    for i in range(sides):
        ang = (2.0 * math.pi * i) / sides
        ca, sa = math.cos(ang), math.sin(ang)
        mid_top.append(bm.verts.new((ca * radius * 0.92, sa * radius * 0.92, height * 0.16)))
        mid_bot.append(bm.verts.new((ca * radius, sa * radius, -height * 0.16)))

    for i in range(sides):
        j = (i + 1) % sides
        bm.faces.new((mid_top[i], mid_top[j], top))
        bm.faces.new((mid_bot[i], mid_bot[j], mid_top[j], mid_top[i]))
        bm.faces.new((mid_bot[j], mid_bot[i], bot))

    bmesh.ops.transform(bm, matrix=_xform_matrix(loc, rot_deg), verts=bm.verts)
    return create_mesh_object(name, bm, mat, flat_shade=True)


def make_bone(
    name: str,
    length: float = 0.65,
    radius: float = 0.055,
    loc: Sequence[float] = (0.0, 0.0, 0.0),
    rot_deg: Sequence[float] = (0.0, 0.0, 0.0),
    mat: str = "bone_ivory",
) -> list[bpy.types.Object]:
    """Create a stylized dark-fantasy cartoon bone (shaft + twin knuckle ends)."""
    parts: list[bpy.types.Object] = []
    # Build in local space, then parent/join into one mesh for clean transforms
    bm = bmesh.new()
    bmesh.ops.create_cone(
        bm,
        cap_ends=True,
        segments=6,
        radius1=radius * 0.85,
        radius2=radius * 0.85,
        depth=length,
    )
    hl = length * 0.48
    for sz in (-1.0, 1.0):
        for sx in (-1.0, 1.0):
            res = bmesh.ops.create_icosphere(bm, subdivisions=1, radius=radius * 1.35)
            bmesh.ops.translate(
                bm,
                vec=Vector((sx * radius * 0.72, 0.0, sz * hl)),
                verts=res["verts"],
            )
    bmesh.ops.transform(bm, matrix=_xform_matrix(loc, rot_deg), verts=bm.verts)
    parts.append(create_mesh_object(name, bm, mat, flat_shade=True))
    return parts


def make_stylized_skull(
    name: str,
    scale: float = 0.24,
    loc: Sequence[float] = (0.0, 0.0, 0.0),
    rot_deg: Sequence[float] = (0.0, 0.0, 0.0),
    mat_bone: str = "bone_ivory",
    mat_socket: str = "void_dark",
) -> list[bpy.types.Object]:
    """Create a clean, low-poly dark-fantasy skull (zero gore, iconic silhouette)."""
    objs: list[bpy.types.Object] = []
    # Cranium + jaw in one mesh
    bm = bmesh.new()
    cran = bmesh.ops.create_icosphere(bm, subdivisions=1, radius=1.0)
    bmesh.ops.scale(bm, vec=Vector((0.88, 0.98, 0.92)), verts=cran["verts"])
    bmesh.ops.translate(bm, vec=Vector((0.0, 0.0, 0.25)), verts=cran["verts"])

    jaw = bmesh.ops.create_cube(bm, size=1.0)
    bmesh.ops.scale(bm, vec=Vector((0.95, 0.85, 0.62)), verts=jaw["verts"])
    bmesh.ops.translate(bm, vec=Vector((0.0, -0.30, -0.42)), verts=jaw["verts"])

    bmesh.ops.transform(bm, matrix=_xform_matrix(loc, rot_deg, (scale, scale, scale)), verts=bm.verts)
    objs.append(create_mesh_object(f"{name}_cran", bm, mat_bone, flat_shade=True))

    # Dark eye sockets facing -Y (Godot +Z)
    bm_e = bmesh.new()
    for sx in (-0.32, 0.32):
        eye = bmesh.ops.create_icosphere(bm_e, subdivisions=1, radius=0.22)
        bmesh.ops.scale(bm_e, vec=Vector((1.0, 0.6, 0.9)), verts=eye["verts"])
        bmesh.ops.translate(bm_e, vec=Vector((sx, -0.82, 0.14)), verts=eye["verts"])
    nose = bmesh.ops.create_cone(bm_e, cap_ends=True, segments=3, radius1=0.14, radius2=0.04, depth=0.22)
    bmesh.ops.translate(bm_e, vec=Vector((0.0, -0.84, -0.14)), verts=nose["verts"])
    bmesh.ops.transform(bm_e, matrix=_xform_matrix(loc, rot_deg, (scale, scale, scale)), verts=bm_e.verts)
    objs.append(create_mesh_object(f"{name}_eyes", bm_e, mat_socket, flat_shade=True))
    return objs


def join_and_finalize(
    objects: Iterable[bpy.types.Object],
    name: str,
    pivot_mode: str = "bottom_center",
) -> bpy.types.Object:
    """
    Join objects into a single clean mesh object, apply rotation/scale,
    and normalize pivot.

    pivot_mode:
      - "bottom_center": shifts mesh so bounding-box center XY = (0, 0) and min Z = 0.
      - "keep": preserves current origin (e.g. wall_torch mount point at (0, 0, 0)).
    """
    obj_list = [o for o in objects if o is not None and o.type == "MESH"]
    if not obj_list:
        raise ValueError(f"join_and_finalize({name}): no mesh objects provided")

    bpy.ops.object.select_all(action="DESELECT")
    for o in obj_list:
        o.select_set(True)
    bpy.context.view_layer.objects.active = obj_list[0]

    if len(obj_list) > 1:
        bpy.ops.object.join()

    merged = bpy.context.view_layer.objects.active
    merged.name = name
    merged.data.name = f"{name}_mesh"

    # Apply rotation & scale transforms cleanly
    bpy.ops.object.select_all(action="DESELECT")
    merged.select_set(True)
    bpy.context.view_layer.objects.active = merged
    bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)

    if pivot_mode == "bottom_center":
        verts = merged.data.vertices
        xs = [v.co.x for v in verts]
        ys = [v.co.y for v in verts]
        zs = [v.co.z for v in verts]
        cx = 0.5 * (min(xs) + max(xs))
        cy = 0.5 * (min(ys) + max(ys))
        min_z = min(zs)
        shift = Vector((-cx, -cy, -min_z))
        for v in verts:
            v.co += shift
        merged.location = (0.0, 0.0, 0.0)
        merged.data.update()
    elif pivot_mode == "keep":
        bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

    return merged


def export_glb(obj: bpy.types.Object, filepath: str) -> None:
    """Export a single finalized mesh object as glTF 2.0 binary (.glb) with Y-up."""
    os.makedirs(os.path.dirname(filepath), exist_ok=True)
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj

    bpy.ops.export_scene.gltf(
        filepath=filepath,
        export_format="GLB",
        use_selection=True,
        export_yup=True,
        export_apply=True,
        export_materials="EXPORT",
    )
    print(f"[export_glb] Wrote {filepath}")
