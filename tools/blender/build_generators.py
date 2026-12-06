"""
Procedural Blender 5.2 builder for Arcane Gauntlet's 6 dark-fantasy 3D Generators
(strictly NO GORE; each designed with bold top-down silhouettes and 3 glowing tier cues).

Exports into assets/models/:
  - gen_haunted_crypt.glb  (Wraiths — spectral blue)
  - gen_bone_pile.glb      (Ghouls — necromantic green)
  - gen_hell_portal.glb    (Hellhounds — magma orange-red)
  - gen_goblin_hut.glb     (Goblin Bombers — fuse/lantern amber)
  - gen_ritual_circle.glb  (Cultist Shades — arcane violet)
  - gen_black_obelisk.glb  (The Reaper — cold spectral silver-violet)
"""

from __future__ import annotations

import math
import os
import sys

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
if SCRIPT_DIR not in sys.path:
    sys.path.insert(0, SCRIPT_DIR)

import common as C


def build_haunted_crypt() -> object:
    """Gothic mini-mausoleum with spectral-blue mist doorway & 3 tier rune lancets."""
    parts = []

    # Stepped foundation plinth
    parts.append(C.make_box("plinth_low", (1.64, 1.56, 0.18), (0, 0, 0.09), mat="stone_dark", bevel=0.03))
    parts.append(C.make_box("plinth_top", (1.44, 1.38, 0.14), (0, 0, 0.25), mat="stone_mid", bevel=0.025))

    # Main crypt stone body
    parts.append(C.make_box("crypt_body", (1.24, 1.18, 1.12), (0, 0.04, 0.88), mat="stone_mid", bevel=0.04))

    # 4 corner gothic buttresses
    for sx in (-0.62, 0.62):
        for sy in (-0.54, 0.62):
            parts.append(C.make_box(f"buttress_{sx:.2f}_{sy:.2f}", (0.24, 0.24, 1.24), (sx, sy, 0.90), mat="stone_dark", bevel=0.03))
            parts.append(C.make_crystal(f"finial_{sx:.2f}_{sy:.2f}", 0.09, 0.28, sides=4, loc=(sx, sy, 1.62), rot_deg=(0, 0, 45), mat="stone_light"))

    # Steep pitched gothic roof (two angled slate slabs + ridge beam + iron spire)
    parts.append(C.make_box("roof_l", (0.86, 1.44, 0.14), (-0.34, 0.04, 1.72), (0, -40, 0), mat="roof_slate", bevel=0.025))
    parts.append(C.make_box("roof_r", (0.86, 1.44, 0.14), (0.34, 0.04, 1.72), (0, 40, 0), mat="roof_slate", bevel=0.025))
    parts.append(C.make_box("gable_fill", (0.86, 1.16, 0.44), (0, 0.04, 1.58), mat="stone_dark", bevel=0.02))
    parts.append(C.make_box("roof_ridge", (0.16, 1.48, 0.16), (0, 0.04, 2.02), mat="stone_light", bevel=0.02))
    parts.append(C.make_cylinder("roof_spire", 0.07, 0.015, 0.42, sides=6, loc=(0, 0.04, 2.26), mat="iron_dark"))

    # Front gothic arched crypt doorway (-Y face)
    parts.append(C.make_box("door_jamb_l", (0.18, 0.16, 0.96), (-0.34, -0.58, 0.80), mat="stone_light", bevel=0.025))
    parts.append(C.make_box("door_jamb_r", (0.18, 0.16, 0.96), (0.34, -0.58, 0.80), mat="stone_light", bevel=0.025))
    parts.append(C.make_box("door_arch_l", (0.34, 0.18, 0.16), (-0.17, -0.58, 1.34), (0, -32, 0), mat="stone_light", bevel=0.02))
    parts.append(C.make_box("door_arch_r", (0.34, 0.18, 0.16), (0.17, -0.58, 1.34), (0, 32, 0), mat="stone_light", bevel=0.02))
    # Dark void + glowing spectral-blue wraith mist core
    parts.append(C.make_box("door_void", (0.52, 0.10, 0.94), (0, -0.53, 0.80), mat="void_dark", bevel=0.01))
    parts.append(C.make_box("door_glow", (0.40, 0.08, 0.82), (0, -0.56, 0.78), mat="emissive_wraith", bevel=0.015))
    # Iron crypt bars across doorway
    for bx in (-0.12, 0.0, 0.12):
        parts.append(C.make_cylinder(f"bar_{bx:.2f}", 0.018, 0.018, 0.90, sides=6, loc=(bx, -0.60, 0.80), mat="iron_dark"))

    # 3 glowing spectral-blue tier rune crystals (left wall, front gable, right wall)
    parts.append(C.make_crystal("tier_rune_1", 0.08, 0.34, sides=4, loc=(-0.65, 0.04, 0.96), rot_deg=(0, 0, 45), mat="emissive_wraith"))
    parts.append(C.make_crystal("tier_rune_2", 0.09, 0.30, sides=4, loc=(0.0, -0.58, 1.66), rot_deg=(0, 0, 45), mat="emissive_wraith"))
    parts.append(C.make_crystal("tier_rune_3", 0.08, 0.34, sides=4, loc=(0.65, 0.04, 0.96), rot_deg=(0, 0, 45), mat="emissive_wraith"))

    # Two crooked mossy tombstones flanking the crypt
    parts.append(C.make_box("tomb_l", (0.28, 0.10, 0.56), (-0.72, -0.52, 0.36), (6, -10, 18), mat="stone_light", bevel=0.025))
    parts.append(C.make_box("tomb_r", (0.26, 0.10, 0.48), (0.74, -0.44, 0.32), (-5, 12, -16), mat="stone_warm", bevel=0.025))
    parts.append(C.make_box("moss_front", (0.42, 0.18, 0.10), (-0.42, -0.72, 0.14), (0, 0, 14), mat="stone_moss", bevel=0.02))

    return C.join_and_finalize(parts, "gen_haunted_crypt", pivot_mode="bottom_center")


def build_bone_pile() -> object:
    """Stylized dark-fantasy bone cairn & skulls over necromantic green glow (NO GORE)."""
    parts = []

    # Mossy circular dark-stone foundation slab
    parts.append(C.make_cylinder("slab", 0.86, 0.82, 0.14, sides=10, loc=(0, 0, 0.07), mat="stone_dark", bevel=0.02))
    parts.append(C.make_cylinder("moss_ring", 0.78, 0.72, 0.08, sides=10, loc=(0, 0, 0.15), mat="stone_moss", bevel=0.015))

    # Central dark earthen/stone cairn mound
    parts.append(C.make_icosphere("mound_base", 0.64, subdivisions=1, scale=(1.12, 1.08, 0.72), loc=(0, 0, 0.44), mat="stone_dark", jitter=0.12, seed=4))
    parts.append(C.make_icosphere("mound_top", 0.44, subdivisions=1, scale=(1.05, 1.0, 0.85), loc=(0, 0.02, 0.76), mat="stone_warm", jitter=0.14, seed=9))

    # Glowing necromantic green core crystals peeking out of the pile
    parts.append(C.make_crystal("necro_core", 0.24, 0.62, sides=6, loc=(0, 0, 0.78), mat="emissive_ghoul"))
    for ang_deg in (30, 150, 270):
        rad = math.radians(ang_deg)
        # 3 glowing tier rune stones around the base
        rx, ry = math.cos(rad) * 0.72, math.sin(rad) * 0.72
        parts.append(C.make_box(f"rune_stone_{ang_deg}", (0.20, 0.14, 0.34), (rx, ry, 0.24), (8, 0, ang_deg + 90), mat="stone_mid", bevel=0.025))
        parts.append(C.make_crystal(f"tier_crystal_{ang_deg}", 0.075, 0.22, sides=5, loc=(rx * 0.92, ry * 0.92, 0.46), mat="emissive_ghoul"))
        # Inner green glow shards
        parts.append(C.make_crystal(f"glow_shard_{ang_deg}", 0.09, 0.34, sides=5, loc=(math.cos(rad) * 0.34, math.sin(rad) * 0.34, 0.68), rot_deg=(24, 0, ang_deg), mat="emissive_ghoul"))

    # Criss-crossed stylized cartoon ivory bones stacked across the mound
    bone_specs = [
        ((0.0, -0.42, 0.34), (62, 12, 20), 0.72, "bone_ivory"),
        ((-0.38, -0.22, 0.48), (48, -28, -55), 0.68, "bone_aged"),
        ((0.40, -0.18, 0.50), (52, 26, 48), 0.68, "bone_ivory"),
        ((-0.26, 0.34, 0.52), (-54, -18, 32), 0.70, "bone_ivory"),
        ((0.30, 0.32, 0.46), (-50, 22, -40), 0.66, "bone_aged"),
        ((0.0, -0.32, 0.74), (36, 65, 10), 0.64, "bone_ivory"),
        ((-0.24, 0.08, 0.86), (22, -48, 70), 0.58, "bone_aged"),
        ((0.26, 0.04, 0.88), (28, 44, -64), 0.58, "bone_ivory"),
        # Rib-like bone arches curving up the sides
        ((-0.44, 0.0, 0.62), (12, -32, 0), 0.62, "bone_ivory"),
        ((0.44, 0.0, 0.62), (12, 32, 0), 0.62, "bone_ivory"),
    ]
    for idx, (loc, rot, length, bmat) in enumerate(bone_specs):
        parts.extend(C.make_bone(f"bone_{idx}", length=length, radius=0.052, loc=loc, rot_deg=rot, mat=bmat))

    # 4 iconic dark-fantasy skulls (hero skull on top + 3 around the base)
    parts.extend(C.make_stylized_skull("skull_crown", scale=0.25, loc=(0.0, -0.06, 1.24), rot_deg=(-8, 6, 8), mat_bone="bone_ivory"))
    parts.extend(C.make_stylized_skull("skull_fl", scale=0.19, loc=(-0.44, -0.44, 0.30), rot_deg=(-12, 14, 34), mat_bone="bone_aged"))
    parts.extend(C.make_stylized_skull("skull_fr", scale=0.19, loc=(0.46, -0.38, 0.32), rot_deg=(-10, -16, -30), mat_bone="bone_ivory"))
    parts.extend(C.make_stylized_skull("skull_bk", scale=0.18, loc=(0.08, 0.48, 0.36), rot_deg=(-14, 8, 170), mat_bone="bone_aged"))

    return C.join_and_finalize(parts, "gen_bone_pile", pivot_mode="bottom_center")


def build_hell_portal() -> object:
    """Jagged horned obsidian archway framing a glowing magma vortex & 3 ember braziers."""
    parts = []

    # Cracked volcanic basalt base plinth
    parts.append(C.make_cylinder("base_hex", 0.92, 0.86, 0.18, sides=6, loc=(0, 0, 0.09), mat="basalt", bevel=0.025))
    parts.append(C.make_box("base_step", (1.46, 0.96, 0.12), (0, 0, 0.22), mat="obsidian", bevel=0.025))
    # Lava cracks across the plinth
    parts.append(C.make_box("lava_vein_1", (1.28, 0.09, 0.04), (0, -0.18, 0.28), (0, 0, 8), mat="emissive_hell", bevel=0.008))
    parts.append(C.make_box("lava_vein_2", (0.96, 0.08, 0.04), (0, 0.14, 0.28), (0, 0, -14), mat="emissive_ember", bevel=0.008))

    # Left & Right jagged obsidian arch columns curving upward into dramatic horns
    for sx in (-1.0, 1.0):
        # Lower pillar
        parts.append(C.make_box(f"col_low_{int(sx)}", (0.36, 0.46, 0.92), (sx * 0.66, 0, 0.72), (0, sx * -8, 0), mat="obsidian", bevel=0.035))
        # Mid angled pillar
        parts.append(C.make_box(f"col_mid_{int(sx)}", (0.32, 0.42, 0.86), (sx * 0.56, 0, 1.48), (0, sx * 16, 0), mat="basalt", bevel=0.03))
        # Upper arch curve
        parts.append(C.make_box(f"col_top_{int(sx)}", (0.28, 0.38, 0.66), (sx * 0.26, 0, 2.02), (0, sx * 48, 0), mat="obsidian", bevel=0.025))
        # Sweeping demon-horn spire jutting outward/upward
        parts.append(C.make_cylinder(f"horn_a_{int(sx)}", 0.14, 0.08, 0.54, sides=5, loc=(sx * 0.74, 0, 1.98), rot_deg=(0, sx * -26, 0), mat="obsidian"))
        parts.append(C.make_cylinder(f"horn_b_{int(sx)}", 0.08, 0.015, 0.48, sides=5, loc=(sx * 0.86, 0, 2.38), rot_deg=(0, sx * -10, 0), mat="stone_dark"))
        # Side magma-crystal tier braziers (tiers 1 & 2)
        parts.append(C.make_cylinder(f"brazier_{int(sx)}", 0.16, 0.20, 0.22, sides=6, loc=(sx * 0.76, -0.34, 0.36), mat="iron_dark"))
        parts.append(C.make_crystal(f"tier_flame_{int(sx)}", 0.12, 0.34, sides=5, loc=(sx * 0.76, -0.34, 0.60), mat="emissive_hell"))

    # Apex jagged keystone + 3rd tier crystal
    parts.append(C.make_crystal("apex_spike", 0.18, 0.54, sides=4, loc=(0, 0, 2.30), rot_deg=(0, 0, 45), mat="obsidian"))
    parts.append(C.make_crystal("tier_flame_apex", 0.11, 0.30, sides=5, loc=(0, -0.18, 2.18), mat="emissive_hell"))

    # Faceted glowing magma portal vortex filling the archway
    parts.append(C.make_cylinder("portal_rim", 0.56, 0.56, 0.10, sides=10, loc=(0, 0, 1.16), rot_deg=(90, 0, 0), mat="emissive_ember"))
    parts.append(C.make_cylinder("portal_core", 0.44, 0.44, 0.14, sides=8, loc=(0, 0, 1.16), rot_deg=(90, 0, 22.5), mat="emissive_hell"))
    parts.append(C.make_crystal("portal_vortex", 0.24, 0.52, sides=6, loc=(0, 0, 1.16), rot_deg=(0, 0, 30), mat="emissive_flame"))

    return C.join_and_finalize(parts, "gen_hell_portal", pivot_mode="bottom_center")


def build_goblin_hut() -> object:
    """Crooked timber & slate-patch goblin shack with chimney, lantern & 3 cartoon bombs."""
    parts = []

    # Irregular timber-and-stone foundation
    parts.append(C.make_box("hut_base", (1.62, 1.50, 0.16), (0, 0, 0.08), (0, 0, 3), mat="stone_dark", bevel=0.03))

    # Crooked shack walls (tilted slightly for classic goblin ramshackle charm)
    parts.append(C.make_box("hut_body", (1.26, 1.16, 1.04), (0, 0.04, 0.66), (2, -3, 2), mat="wood_dark", bevel=0.03))
    # Exterior vertical wooden planks & iron straps
    for px in (-0.48, -0.18, 0.18, 0.48):
        parts.append(C.make_box(f"plank_f_{px:.2f}", (0.20, 0.08, 0.98), (px, -0.56, 0.65), (2, -3, 2), mat="wood_plank", bevel=0.015))
    parts.append(C.make_box("iron_strap_low", (1.32, 1.22, 0.10), (0, 0.04, 0.42), (2, -3, 2), mat="iron_dark", bevel=0.015))
    parts.append(C.make_box("iron_strap_hi", (1.32, 1.22, 0.10), (0, 0.04, 0.94), (2, -3, 2), mat="iron_dark", bevel=0.015))

    # Crooked patched roof (asymmetric slopes + patchwork slate shingles)
    parts.append(C.make_box("roof_l", (0.98, 1.48, 0.14), (-0.36, 0.04, 1.44), (3, -34, 4), mat="thatch_hide", bevel=0.03))
    parts.append(C.make_box("roof_r", (1.02, 1.48, 0.14), (0.38, 0.04, 1.40), (-2, 38, 2), mat="roof_slate", bevel=0.03))
    parts.append(C.make_box("roof_patch", (0.48, 0.56, 0.10), (-0.34, -0.26, 1.50), (3, -34, 12), mat="wood_plank", bevel=0.015))
    parts.append(C.make_box("roof_ridge", (0.18, 1.54, 0.18), (0.02, 0.04, 1.72), (0, -2, 3), mat="wood_dark", bevel=0.02))

    # Crooked iron stovepipe chimney puffing glowing embers
    parts.append(C.make_cylinder("chimney_low", 0.12, 0.14, 0.62, sides=6, loc=(0.44, 0.24, 1.66), rot_deg=(-8, 12, 0), mat="iron_dark"))
    parts.append(C.make_cylinder("chimney_cap", 0.19, 0.12, 0.14, sides=6, loc=(0.50, 0.28, 1.98), rot_deg=(-8, 12, 0), mat="iron_bronze"))
    parts.append(C.make_icosphere("chimney_spark", 0.09, subdivisions=1, loc=(0.52, 0.28, 2.12), mat="emissive_ember"))

    # Dark crooked doorway + warm glowing goblin lantern
    parts.append(C.make_box("door_frame", (0.58, 0.14, 0.80), (-0.06, -0.58, 0.54), (2, -3, 2), mat="wood_plank", bevel=0.02))
    parts.append(C.make_box("door_void", (0.44, 0.10, 0.70), (-0.06, -0.60, 0.51), (2, -3, 2), mat="void_dark", bevel=0.01))
    parts.append(C.make_box("lantern_hook", (0.05, 0.20, 0.05), (0.44, -0.66, 0.96), mat="iron_dark", bevel=0.008))
    parts.append(C.make_crystal("lantern_glow", 0.10, 0.22, sides=5, loc=(0.44, -0.74, 0.84), mat="emissive_goblin"))

    # 3 cartoon black iron bombs stacked out front with glowing orange fizzing fuses (tier cues!)
    bomb_locs = [(-0.56, -0.68, 0.28), (-0.30, -0.74, 0.26), (-0.44, -0.68, 0.52)]
    for i, (bx, by, bz) in enumerate(bomb_locs):
        parts.append(C.make_icosphere(f"bomb_{i}", 0.16, subdivisions=1, loc=(bx, by, bz), mat="iron_dark"))
        parts.append(C.make_cylinder(f"bomb_cap_{i}", 0.05, 0.045, 0.07, sides=6, loc=(bx, by, bz + 0.16), mat="iron_bronze"))
        parts.append(C.make_crystal(f"bomb_spark_{i}", 0.065, 0.14, sides=4, loc=(bx, by, bz + 0.26), rot_deg=(12 * (i - 1), 15, 0), mat="emissive_goblin"))

    return C.join_and_finalize(parts, "gen_goblin_hut", pivot_mode="bottom_center")


def build_ritual_circle() -> object:
    """Octagonal arcane altar dais, 3 rune standing stones, magic circle & hovering crystal."""
    parts = []

    # Stepped octagonal dark-stone altar dais
    parts.append(C.make_cylinder("dais_low", 0.94, 0.88, 0.14, sides=8, loc=(0, 0, 0.07), rot_deg=(0, 0, 22.5), mat="stone_dark", bevel=0.02))
    parts.append(C.make_cylinder("dais_hi", 0.82, 0.78, 0.10, sides=8, loc=(0, 0, 0.18), rot_deg=(0, 0, 22.5), mat="basalt", bevel=0.02))
    parts.append(C.make_cylinder("altar_void", 0.68, 0.68, 0.04, sides=12, loc=(0, 0, 0.22), mat="void_dark"))

    # Glowing violet inlaid arcane magic circle (concentric rings + hexagram star)
    parts.append(C.make_ring("circle_outer", 0.66, 0.58, 0.04, sides=16, loc=(0, 0, 0.25), mat="emissive_ritual"))
    parts.append(C.make_ring("circle_inner", 0.36, 0.30, 0.04, sides=12, loc=(0, 0, 0.26), mat="emissive_ritual"))
    for ang_deg in (0, 60, 120):
        parts.append(C.make_box(f"star_bar_{ang_deg}", (1.14, 0.055, 0.035), (0, 0, 0.255), (0, 0, ang_deg), mat="emissive_ritual", bevel=0.008))

    # 3 tall rune-carved standing monoliths around the perimeter (120° apart — tier cues!)
    for idx, ang_deg in enumerate((90, 210, 330)):
        rad = math.radians(ang_deg)
        sx, sy = math.cos(rad) * 0.76, math.sin(rad) * 0.76
        # Standing stone tilted slightly outward
        parts.append(C.make_box(f"menhir_{idx}", (0.28, 0.18, 1.12), (sx, sy, 0.66), (-8, 0, ang_deg - 90), mat="stone_mid", bevel=0.035))
        parts.append(C.make_crystal(f"menhir_cap_{idx}", 0.12, 0.26, sides=4, loc=(sx * 1.04, sy * 1.04, 1.28), rot_deg=(0, 0, ang_deg), mat="stone_dark"))
        # Glowing violet rune inlay facing center
        ix, iy = math.cos(rad) * 0.66, math.sin(rad) * 0.66
        parts.append(C.make_box(f"menhir_rune_{idx}", (0.09, 0.06, 0.54), (ix, iy, 0.72), (-8, 0, ang_deg - 90), mat="emissive_ritual", bevel=0.01))
        # Ritual wax candle & flame perched beside each standing stone
        cx, cy = math.cos(rad + 0.36) * 0.76, math.sin(rad + 0.36) * 0.76
        parts.append(C.make_cylinder(f"candle_{idx}", 0.045, 0.04, 0.24, sides=6, loc=(cx, cy, 0.34), mat="bone_ivory"))
        parts.append(C.make_crystal(f"candle_flame_{idx}", 0.035, 0.10, sides=4, loc=(cx, cy, 0.50), mat="emissive_flame"))

    # Center levitating arcane crystal + tilted orbiting halo rings
    parts.append(C.make_crystal("center_crystal", 0.22, 0.68, sides=6, loc=(0, 0, 1.18), mat="emissive_ritual"))
    parts.append(C.make_ring("orbit_ring_1", 0.42, 0.36, 0.04, sides=12, loc=(0, 0, 1.18), rot_deg=(28, 18, 0), mat="iron_bronze"))
    parts.append(C.make_ring("orbit_ring_2", 0.32, 0.27, 0.035, sides=10, loc=(0, 0, 1.18), rot_deg=(-32, 24, 45), mat="emissive_ritual"))

    return C.join_and_finalize(parts, "gen_ritual_circle", pivot_mode="bottom_center")


def build_black_obelisk() -> object:
    """Imposing 3-tier segmented obsidian monolith with spectral silver-violet energy seams."""
    parts = []

    # Stepped hexagonal obsidian pedestal + iron corner claws
    parts.append(C.make_cylinder("ped_low", 0.74, 0.68, 0.18, sides=6, loc=(0, 0, 0.09), mat="stone_dark", bevel=0.02))
    parts.append(C.make_cylinder("ped_hi", 0.58, 0.52, 0.18, sides=6, loc=(0, 0, 0.26), mat="obsidian", bevel=0.02))
    for ang_deg in (0, 90, 180, 270):
        rad = math.radians(ang_deg + 45)
        parts.append(C.make_box(f"claw_{ang_deg}", (0.14, 0.24, 0.36), (math.cos(rad) * 0.50, math.sin(rad) * 0.50, 0.32), (22, 0, ang_deg + 135), mat="iron_dark", bevel=0.02))

    # 3 stacked levitating obsidian segments (visually echoing 3 generator tiers!)
    # Segment 1 (bottom)
    parts.append(C.make_cylinder("seg_1", 0.42, 0.36, 0.72, sides=4, loc=(0, 0, 0.72), rot_deg=(0, 0, 45), mat="obsidian", bevel=0.02))
    # Glowing energy seam 1->2
    parts.append(C.make_cylinder("seam_1", 0.34, 0.34, 0.12, sides=4, loc=(0, 0, 1.13), rot_deg=(0, 0, 45), mat="emissive_obelisk"))

    # Segment 2 (middle)
    parts.append(C.make_cylinder("seg_2", 0.35, 0.29, 0.66, sides=4, loc=(0, 0, 1.52), rot_deg=(0, 0, 45), mat="obsidian", bevel=0.02))
    # Glowing energy seam 2->3
    parts.append(C.make_cylinder("seam_2", 0.27, 0.27, 0.12, sides=4, loc=(0, 0, 1.90), rot_deg=(0, 0, 45), mat="emissive_obelisk"))

    # Segment 3 (top + sharp pyramidion apex)
    parts.append(C.make_cylinder("seg_3", 0.28, 0.22, 0.48, sides=4, loc=(0, 0, 2.19), rot_deg=(0, 0, 45), mat="obsidian", bevel=0.02))
    parts.append(C.make_cylinder("apex", 0.22, 0.01, 0.36, sides=4, loc=(0, 0, 2.60), rot_deg=(0, 0, 45), mat="obsidian"))

    # Vertical glowing rune inlays on all 4 faces
    for ang_deg in (0, 90, 180, 270):
        rad = math.radians(ang_deg)
        for seg_z, seg_h, off in ((0.72, 0.46, 0.28), (1.52, 0.42, 0.23), (2.18, 0.28, 0.18)):
            rx, ry = math.cos(rad) * off, math.sin(rad) * off
            parts.append(C.make_box(f"rune_{ang_deg}_{seg_z:.2f}", (0.05, 0.08, seg_h), (rx, ry, seg_z), (0, 0, ang_deg), mat="emissive_obelisk", bevel=0.008))

    # 3 orbiting floating obsidian shards with glowing inner cores
    for idx, ang_deg in enumerate((30, 150, 270)):
        rad = math.radians(ang_deg)
        sx, sy = math.cos(rad) * 0.58, math.sin(rad) * 0.58
        sz = 1.25 + idx * 0.28
        parts.append(C.make_crystal(f"shard_{idx}", 0.09, 0.42, sides=4, loc=(sx, sy, sz), rot_deg=(10, -8, ang_deg), mat="obsidian"))
        parts.append(C.make_crystal(f"shard_glow_{idx}", 0.055, 0.18, sides=4, loc=(sx * 0.88, sy * 0.88, sz), mat="emissive_obelisk"))

    return C.join_and_finalize(parts, "gen_black_obelisk", pivot_mode="bottom_center")


GENERATOR_BUILDERS = [
    ("gen_haunted_crypt", build_haunted_crypt),
    ("gen_bone_pile", build_bone_pile),
    ("gen_hell_portal", build_hell_portal),
    ("gen_goblin_hut", build_goblin_hut),
    ("gen_ritual_circle", build_ritual_circle),
    ("gen_black_obelisk", build_black_obelisk),
]


def export_all_generators(out_dir: str) -> list[str]:
    exported = []
    for name, fn in GENERATOR_BUILDERS:
        C.reset_scene()
        obj = fn()
        out_path = os.path.join(out_dir, f"{name}.glb")
        C.export_glb(obj, out_path)
        exported.append(out_path)
    return exported


if __name__ == "__main__":
    repo_root = os.path.abspath(os.path.join(SCRIPT_DIR, "..", ".."))
    models_dir = os.path.join(repo_root, "assets", "models")
    export_all_generators(models_dir)
