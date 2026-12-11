"""
Verify all 13 Arcane Gauntlet .glb files by parsing their glTF 2.0 binary headers
and JSON chunks directly (no external dependencies required).

Checks:
  - Valid glTF 2.0 magic ('glTF'), version == 2, exact file length
  - Non-zero meshes, primitives, vertices, triangles
  - Non-zero materials + reports emissive materials
  - Bounding box min/max/size in Godot Y-up space (checks floor pivot Y ~= 0 for floor-mounted pieces)
"""

from __future__ import annotations

import json
import os
import struct
import sys

EXPECTED_GLBS = [
    # 7 modular dungeon kit pieces
    "wall_segment.glb",
    "wall_cracked.glb",
    "pillar.glb",
    "locked_door.glb",
    "teleporter_pad.glb",
    "exit_stairs.glb",
    "wall_torch.glb",
    # 6 enemy generators
    "gen_haunted_crypt.glb",
    "gen_bone_pile.glb",
    "gen_hell_portal.glb",
    "gen_goblin_hut.glb",
    "gen_ritual_circle.glb",
    "gen_black_obelisk.glb",
    # 4 biome floor hazard props
    "hazard_spore_mushroom.glb",
    "hazard_lava_rim.glb",
    "hazard_arcane_rune.glb",
    "hazard_bone_cluster.glb",
]


def inspect_glb(filepath: str) -> dict:
    with open(filepath, "rb") as f:
        data = f.read()

    if len(data) < 20:
        raise ValueError("File too small to be a valid GLB")

    magic, version, total_len = struct.unpack_from("<4sII", data, 0)
    if magic != b"glTF":
        raise ValueError(f"Invalid magic: {magic!r}")
    if version != 2:
        raise ValueError(f"Unexpected glTF version: {version}")
    if total_len != len(data):
        raise ValueError(f"Header length {total_len} != actual file size {len(data)}")

    chunk_len, chunk_type = struct.unpack_from("<I4s", data, 12)
    if chunk_type != b"JSON":
        raise ValueError(f"First chunk is {chunk_type!r}, expected b'JSON'")

    gltf = json.loads(data[20 : 20 + chunk_len].decode("utf-8"))
    meshes = gltf.get("meshes", [])
    accessors = gltf.get("accessors", [])
    materials = gltf.get("materials", [])

    if not meshes:
        raise ValueError("No meshes in GLB")
    if not materials:
        raise ValueError("No materials in GLB")

    total_prims = 0
    total_verts = 0
    total_tris = 0
    bb_min = [float("inf")] * 3
    bb_max = [float("-inf")] * 3

    for mesh in meshes:
        for prim in mesh.get("primitives", []):
            total_prims += 1
            pos_idx = prim.get("attributes", {}).get("POSITION")
            if pos_idx is not None:
                acc = accessors[pos_idx]
                total_verts += acc["count"]
                amin = acc.get("min")
                amax = acc.get("max")
                if amin and amax:
                    for axis in range(3):
                        bb_min[axis] = min(bb_min[axis], amin[axis])
                        bb_max[axis] = max(bb_max[axis], amax[axis])
            idx_acc_id = prim.get("indices")
            if idx_acc_id is not None:
                total_tris += accessors[idx_acc_id]["count"] // 3
            elif pos_idx is not None:
                total_tris += accessors[pos_idx]["count"] // 3

    if total_prims == 0 or total_verts == 0 or total_tris == 0:
        raise ValueError(f"Empty geometry: prims={total_prims}, verts={total_verts}, tris={total_tris}")

    emissive_mats = []
    for mat in materials:
        ef = mat.get("emissiveFactor", [0, 0, 0])
        if any(v > 0.01 for v in ef):
            emissive_mats.append(mat.get("name", "<unnamed>"))

    size = [bb_max[i] - bb_min[i] for i in range(3)]
    return {
        "file": os.path.basename(filepath),
        "bytes": total_len,
        "meshes": len(meshes),
        "prims": total_prims,
        "verts": total_verts,
        "tris": total_tris,
        "materials": len(materials),
        "emissive_mats": emissive_mats,
        "min": bb_min,
        "max": bb_max,
        "size": size,
    }


def main() -> int:
    script_dir = os.path.dirname(os.path.abspath(__file__))
    repo_root = os.path.abspath(os.path.join(script_dir, "..", ".."))
    models_dir = os.path.join(repo_root, "assets", "models")

    failures = []
    print(f"{'Model':<24} {'KB':>6} {'Tris':>6} {'Verts':>6} {'Mats':>4} {'Emiss':>5} {'Size (X x Y x Z m)':<24} {'MinY':>7}")
    print("-" * 92)

    for fname in EXPECTED_GLBS:
        fpath = os.path.join(models_dir, fname)
        if not os.path.isfile(fpath):
            failures.append(f"MISSING: {fpath}")
            continue
        try:
            info = inspect_glb(fpath)
            sx, sy, sz = info["size"]
            min_y = info["min"][1]
            # Floor-mounted pieces must sit flush at Y ~= 0
            if fname != "wall_torch.glb" and abs(min_y) > 0.015:
                failures.append(f"{fname}: MinY={min_y:.4f} (expected ~0.0 for bottom-center pivot)")
            # All 6 generators + interactive dungeon props should have emissive accents
            if fname.startswith("gen_") and not info["emissive_mats"]:
                failures.append(f"{fname}: missing emissive material for tier accents")
            print(
                f"{fname:<24} {info['bytes']/1024:>6.1f} {info['tris']:>6} {info['verts']:>6} "
                f"{info['materials']:>4} {len(info['emissive_mats']):>5} "
                f"{sx:>5.2f} x {sy:>5.2f} x {sz:>5.2f}      {min_y:>7.3f}"
            )
        except Exception as exc:
            failures.append(f"{fname}: {exc}")

    print("-" * 92)
    if failures:
        print("VALIDATION FAILED:")
        for msg in failures:
            print(f"  - {msg}")
        return 1

    print(f"ALL {len(EXPECTED_GLBS)} GLB FILES PASSED VALIDATION!")
    return 0


if __name__ == "__main__":
    sys.exit(main())
