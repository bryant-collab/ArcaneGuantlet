"""
Procedural Blender 5.2 builder for Arcane Gauntlet's 7 modular dungeon kit pieces.

Exports into assets/models/:
  - wall_segment.glb    (2.0 x 1.0 x 3.4m, bottom-center pivot)
  - wall_cracked.glb    (2.0 x 1.0 x 3.4m, bottom-center pivot)
  - pillar.glb          (1.15 x 1.15 x 3.75m, bottom-center pivot)
  - locked_door.glb     (2.0 x 1.0 x 3.4m, bottom-center pivot)
  - teleporter_pad.glb  (1.85 x 1.85 x 0.48m, bottom-center pivot)
  - exit_stairs.glb     (1.92 x 1.92 x 0.78m, bottom-center pivot)
  - wall_torch.glb      (mounted at origin 0,0,0; extends toward Godot +Z / Blender -Y)
"""

from __future__ import annotations

import math
import os
import sys

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
if SCRIPT_DIR not in sys.path:
    sys.path.insert(0, SCRIPT_DIR)

import common as C


def build_wall_segment() -> object:
    """Modular 2.0m x 1.0m x 3.4m dark-fantasy ashlar stone wall segment."""
    parts = []
    w = C.TILE_SIZE
    d = C.WALL_THICKNESS
    h = C.WALL_HEIGHT

    # Solid inner backing core (prevents light leaks between tiles)
    parts.append(C.make_box("core", (w - 0.04, d - 0.14, h - 0.08), (0, 0, h * 0.5), mat="stone_dark", bevel=0.02))

    # Heavy base plinth & top coping cornice
    parts.append(C.make_box("plinth", (w, d, 0.44), (0, 0, 0.22), mat="stone_dark", bevel=0.04))
    parts.append(C.make_box("plinth_trim", (w - 0.02, d - 0.04, 0.12), (0, 0, 0.48), mat="stone_mid", bevel=0.02))
    parts.append(C.make_box("cornice_under", (w - 0.02, d - 0.02, 0.14), (0, 0, h - 0.30), mat="stone_mid", bevel=0.02))
    parts.append(C.make_box("cornice_top", (w, d, 0.24), (0, 0, h - 0.12), mat="stone_light", bevel=0.04))

    # 5 staggered courses of chunky stylized stone blocks on both faces (-Y and +Y)
    course_z = [0.78, 1.24, 1.70, 2.16, 2.62]
    course_h = 0.42
    row_layouts = [
        [(-0.62, 0.72, "stone_mid"), (0.04, 0.54, "stone_warm"), (0.66, 0.64, "stone_mid")],
        [(-0.50, 0.94, "stone_light"), (0.48, 0.96, "stone_mid")],
        [(-0.68, 0.58, "stone_warm"), (-0.02, 0.68, "stone_mid"), (0.64, 0.66, "stone_light")],
        [(-0.46, 1.02, "stone_mid"), (0.52, 0.90, "stone_warm")],
        [(-0.60, 0.74, "stone_light"), (0.08, 0.56, "stone_mid"), (0.68, 0.58, "stone_mid")],
    ]

    for row_idx, (cz, layout) in enumerate(zip(course_z, row_layouts)):
        for blk_idx, (bx, bw, bmat) in enumerate(layout):
            # Front (-Y) and Back (+Y) reliefs
            for side in (-1.0, 1.0):
                protrude = 0.035 if (row_idx + blk_idx) % 2 == 0 else 0.055
                parts.append(
                    C.make_box(
                        f"stone_{row_idx}_{blk_idx}_{int(side)}",
                        (bw, 0.14, course_h),
                        (bx, side * (d * 0.5 - 0.07 + protrude * 0.5), cz),
                        mat=bmat,
                        bevel=0.035,
                    )
                )

    # Subtle mossy stone tufts near the base
    parts.append(C.make_box("moss_l", (0.36, 0.10, 0.14), (-0.58, -d * 0.5 + 0.02, 0.46), (4, 0, -6), mat="stone_moss", bevel=0.03))
    parts.append(C.make_box("moss_r", (0.28, 0.10, 0.12), (0.64, d * 0.5 - 0.02, 0.45), (-4, 0, 5), mat="stone_moss", bevel=0.03))

    return C.join_and_finalize(parts, "wall_segment", pivot_mode="bottom_center")


def build_wall_cracked() -> object:
    """Modular 2.0m x 1.0m x 3.4m breakable / cracked dungeon wall."""
    parts = []
    w = C.TILE_SIZE
    d = C.WALL_THICKNESS
    h = C.WALL_HEIGHT

    # Slightly recessed fractured core so the fissure reads deeply
    parts.append(C.make_box("core_left", (0.86, d - 0.18, h - 0.10), (-0.54, 0, h * 0.5), mat="stone_dark", bevel=0.02))
    parts.append(C.make_box("core_right", (0.86, d - 0.18, h - 0.10), (0.54, 0, h * 0.5), mat="stone_dark", bevel=0.02))
    parts.append(C.make_box("core_mid_back", (0.48, d - 0.34, h - 0.16), (0.0, 0, h * 0.5), mat="void_dark", bevel=0.01))

    # Damaged base plinth & chipped top cornice
    parts.append(C.make_box("plinth_l", (1.02, d, 0.42), (-0.49, 0, 0.21), mat="stone_dark", bevel=0.04))
    parts.append(C.make_box("plinth_r", (0.90, d, 0.42), (0.55, 0, 0.21), mat="stone_dark", bevel=0.04))
    parts.append(C.make_box("cornice_l", (1.06, d, 0.24), (-0.47, 0, h - 0.12), (0, -2, 0), mat="stone_light", bevel=0.04))
    parts.append(C.make_box("cornice_r", (0.86, d, 0.24), (0.57, 0, h - 0.13), (0, 3, 0), mat="stone_mid", bevel=0.04))

    # Displaced / jagged masonry blocks framing a diagonal zig-zag crack
    blocks = [
        # (x, z, w, h, rot_y, mat)
        (-0.62, 0.78, 0.70, 0.42, -3, "stone_mid"),
        (0.58, 0.78, 0.74, 0.42, 4, "stone_warm"),
        (-0.56, 1.24, 0.78, 0.42, 2, "stone_light"),
        (0.64, 1.26, 0.64, 0.40, -5, "stone_mid"),
        (-0.66, 1.72, 0.62, 0.42, -6, "stone_warm"),
        (0.54, 1.70, 0.80, 0.42, 3, "stone_light"),
        (-0.52, 2.18, 0.84, 0.42, 4, "stone_mid"),
        (0.62, 2.20, 0.68, 0.40, -4, "stone_warm"),
        (-0.60, 2.66, 0.74, 0.42, -2, "stone_light"),
        (0.56, 2.64, 0.78, 0.42, 5, "stone_mid"),
    ]
    for i, (bx, bz, bw, bh, ry, bmat) in enumerate(blocks):
        for side in (-1.0, 1.0):
            jut = 0.05 if i % 2 == 0 else 0.08
            parts.append(
                C.make_box(
                    f"cblk_{i}_{int(side)}",
                    (bw, 0.18, bh),
                    (bx, side * (d * 0.5 - 0.09 + jut * 0.5), bz),
                    (side * (2 if i % 2 == 0 else -3), ry, 0),
                    mat=bmat,
                    bevel=0.035,
                )
            )

    # Diagonal zig-zag glowing fissure veins (reads clearly as breakable in dark dungeons)
    fissure_segs = [
        (-0.18, 0.72, 0.08, 0.58, 22),
        (0.02, 1.22, 0.09, 0.62, -26),
        (-0.10, 1.74, 0.10, 0.62, 20),
        (0.08, 2.24, 0.08, 0.58, -24),
        (-0.04, 2.74, 0.07, 0.56, 16),
    ]
    for i, (fx, fz, fw, fh, ry) in enumerate(fissure_segs):
        for side in (-1.0, 1.0):
            # Dark crack rim
            parts.append(
                C.make_box(
                    f"crack_dark_{i}_{int(side)}",
                    (fw + 0.09, 0.10, fh + 0.04),
                    (fx, side * (d * 0.5 - 0.14), fz),
                    (0, ry, 0),
                    mat="void_dark",
                    bevel=0.01,
                )
            )
            # Subtle warm emissive fissure core
            parts.append(
                C.make_box(
                    f"crack_glow_{i}_{int(side)}",
                    (fw * 0.55, 0.08, fh * 0.90),
                    (fx, side * (d * 0.5 - 0.11), fz),
                    (0, ry, 0),
                    mat="emissive_crack",
                    bevel=0.008,
                )
            )

    # Loose rubble stones at the base (both sides)
    rubble = [
        (-0.22, -d * 0.5 + 0.04, 0.10, 0.16, 11),
        (0.18, -d * 0.5 + 0.02, 0.08, 0.13, 23),
        (0.05, d * 0.5 - 0.03, 0.09, 0.15, 37),
    ]
    for i, (rx, ry, rz, rad, seed) in enumerate(rubble):
        parts.append(
            C.make_icosphere(
                f"rubble_{i}",
                radius=rad,
                subdivisions=1,
                scale=(1.2, 0.9, 0.65),
                loc=(rx, ry, rz),
                mat="stone_mid",
                jitter=0.22,
                seed=seed,
            )
        )

    return C.join_and_finalize(parts, "wall_cracked", pivot_mode="bottom_center")


def build_pillar() -> object:
    """1.15m x 1.15m x 3.75m stone dungeon pillar with iron bands & gothic capital."""
    parts = []
    w = C.PILLAR_WIDTH
    h = C.PILLAR_HEIGHT

    # Stepped base plinth
    parts.append(C.make_box("base_low", (w, w, 0.34), (0, 0, 0.17), mat="stone_dark", bevel=0.04))
    parts.append(C.make_box("base_mid", (w * 0.88, w * 0.88, 0.22), (0, 0, 0.44), mat="stone_mid", bevel=0.035))
    parts.append(C.make_cylinder("base_oct", w * 0.50, w * 0.44, 0.16, sides=8, loc=(0, 0, 0.62), rot_deg=(0, 0, 22.5), mat="stone_light", bevel=0.02))

    # Stacked stone shaft drums (alternating warm/cool slate)
    shaft_drums = [
        (1.00, 0.62, 0.82, "stone_mid"),
        (1.62, 0.62, 0.80, "stone_warm"),
        (2.24, 0.62, 0.80, "stone_mid"),
        (2.86, 0.62, 0.82, "stone_light"),
    ]
    for idx, (dz, dh, dw, dmat) in enumerate(shaft_drums):
        parts.append(C.make_box(f"drum_{idx}", (dw, dw, dh), (0, 0, dz), mat=dmat, bevel=0.045))

    # Vertical corner flutes / chamfer ribs
    for sx in (-1.0, 1.0):
        for sy in (-1.0, 1.0):
            parts.append(
                C.make_box(
                    f"rib_{int(sx)}_{int(sy)}",
                    (0.16, 0.16, 2.48),
                    (sx * 0.38, sy * 0.38, 1.93),
                    (0, 0, 45),
                    mat="stone_dark",
                    bevel=0.02,
                )
            )

    # Wrought-iron reinforcement bands + studs
    for bz in (1.31, 2.55):
        parts.append(C.make_box(f"band_{bz:.2f}", (0.89, 0.89, 0.13), (0, 0, bz), mat="iron_dark", bevel=0.02))
        for side_ang in (0, 90, 180, 270):
            rad = math.radians(side_ang)
            rx = math.cos(rad) * 0.45
            ry = math.sin(rad) * 0.45
            parts.append(C.make_box(f"stud_{bz:.2f}_{side_ang}", (0.07, 0.07, 0.07), (rx, ry, bz), mat="iron_bronze", bevel=0.01))

    # Gothic stepped capital at top (reaches exact 3.75m)
    parts.append(C.make_cylinder("cap_collar", w * 0.44, w * 0.54, 0.22, sides=8, loc=(0, 0, 3.28), rot_deg=(0, 0, 22.5), mat="stone_mid", bevel=0.02))
    parts.append(C.make_box("cap_mid", (w * 0.94, w * 0.94, 0.18), (0, 0, 3.47), mat="stone_light", bevel=0.035))
    parts.append(C.make_box("cap_top", (w, w, 0.20), (0, 0, h - 0.10), mat="stone_dark", bevel=0.04))

    return C.join_and_finalize(parts, "pillar", pivot_mode="bottom_center")


def build_locked_door() -> object:
    """Modular 2.0m x 1.0m x 3.4m heavy iron-banded locked dungeon door."""
    parts = []
    w = C.TILE_SIZE
    d = C.WALL_THICKNESS
    h = C.WALL_HEIGHT

    # Stone archway jambs (left & right) + heavy lintel + keystone
    parts.append(C.make_box("jamb_l", (0.36, d, h), (-0.82, 0, h * 0.5), mat="stone_dark", bevel=0.04))
    parts.append(C.make_box("jamb_r", (0.36, d, h), (0.82, 0, h * 0.5), mat="stone_dark", bevel=0.04))
    parts.append(C.make_box("lintel", (w, d, 0.72), (0, 0, h - 0.36), mat="stone_mid", bevel=0.04))
    parts.append(C.make_box("cornice", (w, d, 0.22), (0, 0, h - 0.11), mat="stone_light", bevel=0.035))
    parts.append(C.make_box("keystone", (0.38, d + 0.04, 0.48), (0, 0, h - 0.54), mat="stone_light", bevel=0.04))

    # Threshold sill
    parts.append(C.make_box("sill", (1.32, d * 0.92, 0.14), (0, 0, 0.07), mat="stone_dark", bevel=0.02))

    # Recessed heavy double oak door leaves
    door_h = h - 0.80
    door_cz = 0.14 + door_h * 0.5
    parts.append(C.make_box("door_core", (1.28, 0.34, door_h), (0, 0, door_cz), mat="wood_dark", bevel=0.02))

    # Vertical wooden planks on both faces
    plank_xs = [-0.48, -0.24, 0.24, 0.48]
    for i, px in enumerate(plank_xs):
        for side in (-1.0, 1.0):
            parts.append(
                C.make_box(
                    f"plank_{i}_{int(side)}",
                    (0.20, 0.08, door_h - 0.08),
                    (px, side * 0.18, door_cz),
                    mat="wood_plank" if i % 2 == 0 else "wood_dark",
                    bevel=0.015,
                )
            )
    # Center seam trim
    parts.append(C.make_box("center_seam", (0.08, 0.44, door_h), (0, 0, door_cz), mat="iron_dark", bevel=0.015))

    # Horizontal wrought-iron reinforcing straps + rivets
    for sz in (0.65, 1.48, 2.30):
        parts.append(C.make_box(f"strap_{sz:.2f}", (1.30, 0.46, 0.15), (0, 0, sz), mat="iron_dark", bevel=0.02))
        for rx in (-0.52, -0.26, 0.26, 0.52):
            for side in (-1.0, 1.0):
                parts.append(C.make_box(f"rivet_{sz:.2f}_{rx:.2f}_{int(side)}", (0.06, 0.05, 0.06), (rx, side * 0.24, sz), mat="iron_bronze", bevel=0.01))

    # Glowing golden lockplate + keyhole rune on BOTH faces (readable from any angle)
    for side in (-1.0, 1.0):
        y_plate = side * 0.25
        parts.append(C.make_box(f"lock_plate_{int(side)}", (0.34, 0.08, 0.44), (0, y_plate, 1.48), mat="iron_bronze", bevel=0.025))
        # Glowing keyhole top circle + lower trapezoid slot
        parts.append(C.make_cylinder(f"key_top_{int(side)}", 0.075, 0.075, 0.06, sides=8, loc=(0, side * 0.29, 1.56), rot_deg=(90, 0, 0), mat="emissive_lock"))
        parts.append(C.make_box(f"key_slot_{int(side)}", (0.075, 0.06, 0.16), (0, side * 0.29, 1.41), mat="emissive_lock", bevel=0.01))

    return C.join_and_finalize(parts, "locked_door", pivot_mode="bottom_center")


def build_teleporter_pad() -> object:
    """1.85m octagonal arcane teleporter dais with 4 rune pylons & cyan portal swirl."""
    parts = []

    # Stepped octagonal stone dais
    parts.append(C.make_cylinder("dais_base", 0.94, 0.88, 0.14, sides=8, loc=(0, 0, 0.07), rot_deg=(0, 0, 22.5), mat="stone_dark", bevel=0.02))
    parts.append(C.make_cylinder("dais_rim", 0.82, 0.78, 0.10, sides=8, loc=(0, 0, 0.18), rot_deg=(0, 0, 22.5), mat="stone_mid", bevel=0.02))

    # Recessed dark portal floor disc
    parts.append(C.make_cylinder("portal_void", 0.66, 0.66, 0.04, sides=12, loc=(0, 0, 0.22), mat="void_dark"))

    # Glowing cyan concentric rune rings & inner arcane star
    parts.append(C.make_ring("rune_outer", 0.64, 0.54, 0.04, sides=12, loc=(0, 0, 0.25), mat="emissive_teleporter"))
    parts.append(C.make_ring("rune_inner", 0.36, 0.28, 0.04, sides=8, loc=(0, 0, 0.26), mat="emissive_teleporter"))
    parts.append(C.make_box("rune_cross_a", (0.58, 0.07, 0.035), (0, 0, 0.26), (0, 0, 45), mat="emissive_teleporter", bevel=0.008))
    parts.append(C.make_box("rune_cross_b", (0.58, 0.07, 0.035), (0, 0, 0.26), (0, 0, -45), mat="emissive_teleporter", bevel=0.008))
    parts.append(C.make_crystal("center_gem", 0.12, 0.14, sides=6, loc=(0, 0, 0.28), mat="emissive_teleporter"))

    # 4 corner rune-pylons angled slightly inward
    for ang_deg in (45, 135, 225, 315):
        rad = math.radians(ang_deg)
        px = math.cos(rad) * 0.74
        py = math.sin(rad) * 0.74
        parts.append(C.make_box(f"pylon_{ang_deg}", (0.20, 0.20, 0.34), (px, py, 0.26), (0, 0, ang_deg), mat="stone_light", bevel=0.025))
        parts.append(C.make_crystal(f"pylon_gem_{ang_deg}", 0.075, 0.18, sides=5, loc=(px, py, 0.46), rot_deg=(0, 0, ang_deg), mat="emissive_teleporter"))

    return C.join_and_finalize(parts, "teleporter_pad", pivot_mode="bottom_center")


def build_exit_stairs() -> object:
    """1.92m stone stairwell plinth with descending steps & glowing emerald exit beacon."""
    parts = []

    # Base foundation slab (sits completely flush at Y=0 — no floor hole needed)
    parts.append(C.make_box("base_slab", (1.92, 1.92, 0.10), (0, 0, 0.05), mat="stone_dark", bevel=0.02))

    # U-shaped low stone parapet walls (Back = +Y, Left = -X, Right = +X; open front = -Y)
    parts.append(C.make_box("parapet_back", (1.92, 0.26, 0.62), (0, 0.83, 0.36), mat="stone_mid", bevel=0.035))
    parts.append(C.make_box("parapet_back_cap", (1.96, 0.30, 0.10), (0, 0.83, 0.70), mat="stone_light", bevel=0.02))
    parts.append(C.make_box("parapet_left", (0.26, 1.66, 0.52), (-0.83, -0.02, 0.31), mat="stone_mid", bevel=0.035))
    parts.append(C.make_box("parapet_right", (0.26, 1.66, 0.52), (0.83, -0.02, 0.31), mat="stone_mid", bevel=0.035))

    # Front entrance bollards topped with emerald-green exit beacons
    for sx in (-0.83, 0.83):
        parts.append(C.make_box(f"bollard_{int(sx)}", (0.34, 0.34, 0.68), (sx, -0.78, 0.34), mat="stone_dark", bevel=0.035))
        parts.append(C.make_box(f"bollard_cap_{int(sx)}", (0.38, 0.38, 0.10), (sx, -0.78, 0.70), mat="stone_light", bevel=0.02))
        parts.append(C.make_crystal(f"exit_beacon_{int(sx)}", 0.10, 0.22, sides=6, loc=(sx, -0.78, 0.86), mat="emissive_exit"))

    # Descending stone steps inside the stairwell (high at front -Y, descending toward +Y)
    step_count = 5
    for i in range(step_count):
        t = i / (step_count - 1)
        sy = -0.64 + t * 0.92
        sh = 0.44 - t * 0.32
        parts.append(
            C.make_box(
                f"step_{i}",
                (1.36, 0.24, sh),
                (0, sy, 0.08 + sh * 0.5),
                mat="stone_light" if i % 2 == 0 else "stone_warm",
                bevel=0.02,
            )
        )

    # Deep dark stairwell pit + glowing emerald-gold exit light strip at the bottom
    parts.append(C.make_box("well_void", (1.36, 0.50, 0.12), (0, 0.46, 0.12), mat="void_dark", bevel=0.01))
    parts.append(C.make_box("exit_glow_floor", (1.24, 0.34, 0.06), (0, 0.48, 0.19), mat="emissive_exit", bevel=0.01))
    parts.append(C.make_box("exit_glow_arch", (1.28, 0.08, 0.24), (0, 0.68, 0.34), mat="emissive_exit", bevel=0.015))

    return C.join_and_finalize(parts, "exit_stairs", pivot_mode="bottom_center")


def build_wall_torch() -> object:
    """
    Wrought-iron wall torch sconce with stylized glowing faceted flame.
    Pivoted at wall mount point (0, 0, 0), extending toward Blender -Y (= Godot +Z).
    """
    parts = []

    # Riveted shield backplate flush against Y = 0
    parts.append(C.make_box("backplate", (0.20, 0.05, 0.36), (0, -0.025, 0.0), mat="iron_dark", bevel=0.018))
    parts.append(C.make_box("backplate_boss", (0.12, 0.04, 0.14), (0, -0.055, 0.0), mat="iron_bronze", bevel=0.012))

    # Angled iron bracket arm extending outward toward -Y
    parts.append(C.make_box("arm_horiz", (0.06, 0.24, 0.06), (0, -0.15, -0.02), mat="iron_dark", bevel=0.012))
    parts.append(C.make_box("arm_brace", (0.05, 0.22, 0.05), (0, -0.13, -0.10), (-32, 0, 0), mat="iron_dark", bevel=0.01))

    # Torch handle & ringed iron sconce cup tilted slightly outward
    parts.append(C.make_cylinder("shaft", 0.032, 0.055, 0.48, sides=6, loc=(0, -0.25, 0.04), rot_deg=(-14, 0, 0), mat="wood_dark"))
    parts.append(C.make_cylinder("cup_base", 0.065, 0.115, 0.16, sides=8, loc=(0, -0.29, 0.22), rot_deg=(-14, 0, 0), mat="iron_dark", bevel=0.012))
    parts.append(C.make_ring("cup_ring", 0.125, 0.095, 0.04, sides=8, loc=(0, -0.31, 0.28), rot_deg=(-14, 0, 0), mat="iron_bronze"))

    # Stylized faceted flame core + outer flame tongues + rising embers
    parts.append(C.make_crystal("flame_core", 0.11, 0.34, sides=5, loc=(0, -0.32, 0.44), rot_deg=(-6, 0, 12), mat="emissive_flame"))
    parts.append(C.make_crystal("flame_tongue_l", 0.065, 0.24, sides=4, loc=(-0.055, -0.30, 0.42), rot_deg=(0, 14, 25), mat="emissive_ember"))
    parts.append(C.make_crystal("flame_tongue_r", 0.060, 0.22, sides=4, loc=(0.055, -0.33, 0.40), rot_deg=(0, -16, -20), mat="emissive_ember"))
    parts.append(C.make_icosphere("ember_1", 0.028, subdivisions=1, loc=(-0.03, -0.34, 0.65), mat="emissive_flame"))
    parts.append(C.make_icosphere("ember_2", 0.022, subdivisions=1, loc=(0.04, -0.31, 0.72), mat="emissive_ember"))

    return C.join_and_finalize(parts, "wall_torch", pivot_mode="keep")


DUNGEON_BUILDERS = [
    ("wall_segment", build_wall_segment),
    ("wall_cracked", build_wall_cracked),
    ("pillar", build_pillar),
    ("locked_door", build_locked_door),
    ("teleporter_pad", build_teleporter_pad),
    ("exit_stairs", build_exit_stairs),
    ("wall_torch", build_wall_torch),
]


def export_all_dungeon_kit(out_dir: str) -> list[str]:
    exported = []
    for name, fn in DUNGEON_BUILDERS:
        C.reset_scene()
        obj = fn()
        out_path = os.path.join(out_dir, f"{name}.glb")
        C.export_glb(obj, out_path)
        exported.append(out_path)
    return exported


if __name__ == "__main__":
    repo_root = os.path.abspath(os.path.join(SCRIPT_DIR, "..", ".."))
    models_dir = os.path.join(repo_root, "assets", "models")
    export_all_dungeon_kit(models_dir)
