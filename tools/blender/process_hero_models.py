"""
Blender 5.2 script to:
1. Add dedicated Wing_L / Wing_R bones and looping flight animations (Fly_Idle, Fly_Move, Fly_Attack)
   to Mythic (mythic.glb) and Malachar's Imp (malachar_imp.glb).
2. Decimate the high-poly weapon GLBs (malachar_staff.glb, mythic_wand.glb, nyx_dagger.glb)
   down to game-ready low-poly (~3.5K-4.5K tris) while preserving UVs and PBR textures.

Run headless with:
  blender --background --python tools/blender/process_hero_models.py
"""
import math
import os
import bpy
from mathutils import Vector, Euler

HEROES_DIR = r"d:\git\ArcaneGuantlet\assets\models\heroes"
WEAPONS_DIR = os.path.join(HEROES_DIR, "weapons")


def reset_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def set_bone_rot(arm, bone_name, deg_xyz, frame):
    pb = arm.pose.bones.get(bone_name)
    if pb is None:
        return
    pb.rotation_mode = 'XYZ'
    pb.rotation_euler = Euler(
        (math.radians(deg_xyz[0]), math.radians(deg_xyz[1]), math.radians(deg_xyz[2])),
        'XYZ',
    )
    pb.keyframe_insert(data_path="rotation_euler", frame=frame)


def set_bone_loc(arm, bone_name, loc_xyz, frame):
    pb = arm.pose.bones.get(bone_name)
    if pb is None:
        return
    pb.location = Vector(loc_xyz)
    pb.keyframe_insert(data_path="location", frame=frame)


def clear_pose(arm):
    for pb in arm.pose.bones:
        pb.location = Vector((0.0, 0.0, 0.0))
        pb.rotation_mode = 'XYZ'
        pb.rotation_euler = Euler((0.0, 0.0, 0.0), 'XYZ')
        pb.scale = Vector((1.0, 1.0, 1.0))


def push_action_to_nla(arm, action, track_name):
    if arm.animation_data is None:
        arm.animation_data_create()
    track = arm.animation_data.nla_tracks.new()
    track.name = track_name
    strip = track.strips.new(name=action.name, start=1, action=action)
    strip.name = action.name
    arm.animation_data.action = None


def add_wing_bones_and_weights(arm, mesh, is_imp=False):
    """Add Wing_L and Wing_R bones parented to mixamorig:Spine2 and cleanly reassign wing vertices."""
    bpy.context.view_layer.objects.active = arm
    bpy.ops.object.mode_set(mode='EDIT')

    eb = arm.data.edit_bones
    spine2 = eb.get('mixamorig:Spine2') or eb.get('mixamorig:Spine1') or eb.get('mixamorig:Spine')

    for bname in ('Wing_L', 'Wing_R'):
        if bname in eb:
            eb.remove(eb[bname])

    if not is_imp:
        # Mythic's four gossamer wings attach behind upper back (Z~1.34, Y~+0.03)
        wl = eb.new('Wing_L')
        wl.head = Vector((0.06, 0.035, 1.34))
        wl.tail = Vector((0.76, 0.12, 1.56))
        wl.parent = spine2
        wl.use_connect = False

        wr = eb.new('Wing_R')
        wr.head = Vector((-0.06, 0.035, 1.34))
        wr.tail = Vector((-0.76, 0.12, 1.56))
        wr.parent = spine2
        wr.use_connect = False
    else:
        # Imp's bat wings attach behind upper back (Z~1.05, Y~+0.08)
        wl = eb.new('Wing_L')
        wl.head = Vector((0.08, 0.075, 1.05))
        wl.tail = Vector((0.86, 0.18, 1.38))
        wl.parent = spine2
        wl.use_connect = False

        wr = eb.new('Wing_R')
        wr.head = Vector((-0.08, 0.075, 1.05))
        wr.tail = Vector((-0.86, 0.18, 1.38))
        wr.parent = spine2
        wr.use_connect = False

    bpy.ops.object.mode_set(mode='OBJECT')

    # Create or fetch Wing_L / Wing_R vertex groups
    vg_l = mesh.vertex_groups.get('Wing_L') or mesh.vertex_groups.new(name='Wing_L')
    vg_r = mesh.vertex_groups.get('Wing_R') or mesh.vertex_groups.new(name='Wing_R')

    # Reassign wing vertices cleanly so arms/legs never stretch the wings
    mw = mesh.matrix_world
    reassigned_l = 0
    reassigned_r = 0

    for v in mesh.data.vertices:
        w = mw @ v.co
        if not is_imp:
            # Mythic: arms sit at Y <= 0.025 and |X| <= 0.46; wings extend behind Y > 0.028 or wide |X| > 0.47
            is_wing = (
                (w.y > 0.028 and abs(w.x) > 0.12 and w.z > 0.86)
                or (abs(w.x) > 0.47 and w.z > 0.88 and w.y > -0.02)
            )
        else:
            # Imp: arms sit at Z <= 1.02, Y <= 0.065; bat wings sit behind Y > 0.075 or wide |X| > 0.56 above Z > 0.78
            is_wing = (
                (w.y > 0.075 and abs(w.x) > 0.14 and w.z > 0.72)
                or (abs(w.x) > 0.56 and w.z > 0.78 and w.y > 0.02)
            )

        if not is_wing:
            continue

        # Smooth blend near the spine attachment (|x| from 0.12 to 0.22) so the wing root stays anchored
        root_x = 0.12 if not is_imp else 0.14
        blend_span = 0.10
        wing_weight = min(1.0, max(0.0, (abs(w.x) - root_x) / blend_span))
        spine_weight = 1.0 - wing_weight

        # Remove from all existing groups first
        for vg in mesh.vertex_groups:
            vg.remove([v.index])

        if w.x >= 0.0:
            vg_l.add([v.index], max(0.05, wing_weight), 'REPLACE')
            reassigned_l += 1
        else:
            vg_r.add([v.index], max(0.05, wing_weight), 'REPLACE')
            reassigned_r += 1

        if spine_weight > 0.01:
            sp_vg = mesh.vertex_groups.get('mixamorig:Spine2')
            if sp_vg:
                sp_vg.add([v.index], spine_weight, 'REPLACE')

    print(f"  Assigned wing verts: Wing_L={reassigned_l}, Wing_R={reassigned_r}")


def build_mythic_flight_animations(arm):
    bpy.context.view_layer.objects.active = arm
    bpy.ops.object.mode_set(mode='POSE')

    # Keep existing actions on NLA if any, or clear and replace with clean flight set
    if arm.animation_data is None:
        arm.animation_data_create()
    for t in list(arm.animation_data.nla_tracks):
        arm.animation_data.nla_tracks.remove(t)
    for a in list(bpy.data.actions):
        bpy.data.actions.remove(a)

    # --- 1. Fly_Idle (36 frames @ 30fps = 1.20s, 3 lively wing flaps) ---
    act_idle = bpy.data.actions.new(name="Fly_Idle")
    arm.animation_data.action = act_idle
    clear_pose(arm)

    total_frames = 36
    for f in range(1, total_frames + 1):
        t = (f - 1) / total_frames  # [0, 1)
        bob = math.sin(t * math.tau)
        flap = math.sin(t * math.tau * 3.0)  # 3 flaps per cycle

        # Subtle floating body motion
        set_bone_loc(arm, 'mixamorig:Hips', (0.0, 0.0, 0.06 * bob), f)
        set_bone_rot(arm, 'mixamorig:Hips', (4.0 + 2.0 * bob, 0.0, 0.0), f)
        set_bone_rot(arm, 'mixamorig:Spine', (-3.0, 0.0, 0.0), f)
        set_bone_rot(arm, 'mixamorig:Spine2', (-2.0 + 1.5 * bob, 0.0, 0.0), f)

        # Graceful hovering legs (slightly bent, asymmetric fairy hover)
        set_bone_rot(arm, 'mixamorig:LeftUpLeg', (-12.0 + 4.0 * bob, 0.0, 4.0), f)
        set_bone_rot(arm, 'mixamorig:LeftLeg', (28.0 - 5.0 * bob, 0.0, 0.0), f)
        set_bone_rot(arm, 'mixamorig:LeftFoot', (22.0, 0.0, 0.0), f)

        set_bone_rot(arm, 'mixamorig:RightUpLeg', (-22.0 - 4.0 * bob, 0.0, -4.0), f)
        set_bone_rot(arm, 'mixamorig:RightLeg', (42.0 + 5.0 * bob, 0.0, 0.0), f)
        set_bone_rot(arm, 'mixamorig:RightFoot', (26.0, 0.0, 0.0), f)

        # Relaxed poised arms (right hand ready for wand, left hand slightly lifted)
        set_bone_rot(arm, 'mixamorig:RightArm', (12.0, 0.0, -14.0 + 3.0 * bob), f)
        set_bone_rot(arm, 'mixamorig:RightForeArm', (-24.0, 0.0, 0.0), f)
        set_bone_rot(arm, 'mixamorig:LeftArm', (8.0, 0.0, 16.0 - 3.0 * bob), f)
        set_bone_rot(arm, 'mixamorig:LeftForeArm', (-20.0, 0.0, 0.0), f)

        # Continuous wing flap (sweep forward/back around Z and slight pitch)
        wing_yaw = 28.0 * flap
        wing_pitch = 6.0 * flap
        set_bone_rot(arm, 'Wing_L', (wing_pitch, 0.0, -wing_yaw), f)
        set_bone_rot(arm, 'Wing_R', (wing_pitch, 0.0, wing_yaw), f)

    push_action_to_nla(arm, act_idle, "Fly_Idle")

    # --- 2. Fly_Move (24 frames @ 30fps = 0.80s, fast forward glide + rapid flaps) ---
    act_move = bpy.data.actions.new(name="Fly_Move")
    arm.animation_data.action = act_move
    clear_pose(arm)

    total_frames = 24
    for f in range(1, total_frames + 1):
        t = (f - 1) / total_frames
        bob = math.sin(t * math.tau)
        flap = math.sin(t * math.tau * 3.0)

        set_bone_loc(arm, 'mixamorig:Hips', (0.0, 0.0, 0.05 * bob), f)
        set_bone_rot(arm, 'mixamorig:Hips', (18.0 + 2.5 * bob, 0.0, 0.0), f)
        set_bone_rot(arm, 'mixamorig:Spine', (-5.0, 0.0, 0.0), f)
        set_bone_rot(arm, 'mixamorig:Spine2', (-8.0, 0.0, 0.0), f)
        set_bone_rot(arm, 'mixamorig:Head', (-10.0, 0.0, 0.0), f)

        # Trailing aerial legs
        set_bone_rot(arm, 'mixamorig:LeftUpLeg', (10.0 + 4.0 * bob, 0.0, 3.0), f)
        set_bone_rot(arm, 'mixamorig:LeftLeg', (24.0, 0.0, 0.0), f)
        set_bone_rot(arm, 'mixamorig:LeftFoot', (32.0, 0.0, 0.0), f)

        set_bone_rot(arm, 'mixamorig:RightUpLeg', (-4.0 - 4.0 * bob, 0.0, -3.0), f)
        set_bone_rot(arm, 'mixamorig:RightLeg', (38.0, 0.0, 0.0), f)
        set_bone_rot(arm, 'mixamorig:RightFoot', (34.0, 0.0, 0.0), f)

        # Swept-back agile flight arms
        set_bone_rot(arm, 'mixamorig:RightArm', (22.0, 0.0, -18.0), f)
        set_bone_rot(arm, 'mixamorig:RightForeArm', (-28.0, 0.0, 0.0), f)
        set_bone_rot(arm, 'mixamorig:LeftArm', (26.0, 0.0, 22.0), f)
        set_bone_rot(arm, 'mixamorig:LeftForeArm', (-18.0, 0.0, 0.0), f)

        wing_yaw = 36.0 * flap
        set_bone_rot(arm, 'Wing_L', (8.0 * flap, 0.0, -wing_yaw), f)
        set_bone_rot(arm, 'Wing_R', (8.0 * flap, 0.0, wing_yaw), f)

    push_action_to_nla(arm, act_move, "Fly_Move")

    # --- 3. Fly_Attack (18 frames @ 30fps = 0.60s, wand cast + Wing Gust sweep) ---
    act_atk = bpy.data.actions.new(name="Fly_Attack")
    arm.animation_data.action = act_atk
    clear_pose(arm)

    total_frames = 18
    for f in range(1, total_frames + 1):
        t = (f - 1) / (total_frames - 1)
        # Sharp thrust peaking at t=0.35
        pulse = math.sin(min(1.0, t * 1.4) * math.pi) if t < 0.72 else 0.0

        set_bone_loc(arm, 'mixamorig:Hips', (0.0, -0.05 * pulse, 0.04 * pulse), f)
        set_bone_rot(arm, 'mixamorig:Hips', (6.0 + 10.0 * pulse, 0.0, 0.0), f)
        set_bone_rot(arm, 'mixamorig:Spine2', (-4.0 + 12.0 * pulse, -14.0 * pulse, 0.0), f)

        set_bone_rot(arm, 'mixamorig:LeftUpLeg', (-14.0, 0.0, 4.0), f)
        set_bone_rot(arm, 'mixamorig:LeftLeg', (30.0, 0.0, 0.0), f)
        set_bone_rot(arm, 'mixamorig:RightUpLeg', (-22.0, 0.0, -4.0), f)
        set_bone_rot(arm, 'mixamorig:RightLeg', (40.0, 0.0, 0.0), f)

        # Right arm thrusts wand forward
        set_bone_rot(arm, 'mixamorig:RightArm', (-55.0 * pulse, 0.0, -10.0), f)
        set_bone_rot(arm, 'mixamorig:RightForeArm', (-15.0, 0.0, 0.0), f)
        set_bone_rot(arm, 'mixamorig:LeftArm', (12.0 + 18.0 * pulse, 0.0, 20.0), f)

        # Dramatic wing gust sweep forward
        wing_yaw = -25.0 + 75.0 * pulse
        set_bone_rot(arm, 'Wing_L', (12.0 * pulse, 0.0, -wing_yaw), f)
        set_bone_rot(arm, 'Wing_R', (12.0 * pulse, 0.0, wing_yaw), f)

    push_action_to_nla(arm, act_atk, "Fly_Attack")

    clear_pose(arm)
    bpy.ops.object.mode_set(mode='OBJECT')


def build_imp_flight_animations(arm):
    bpy.context.view_layer.objects.active = arm
    bpy.ops.object.mode_set(mode='POSE')

    if arm.animation_data is None:
        arm.animation_data_create()
    for t in list(arm.animation_data.nla_tracks):
        arm.animation_data.nla_tracks.remove(t)
    for a in list(bpy.data.actions):
        bpy.data.actions.remove(a)

    # --- 1. Fly_Idle (24 frames @ 30fps = 0.80s, rapid mischievous bat-wing flaps) ---
    act_idle = bpy.data.actions.new(name="Fly_Idle")
    arm.animation_data.action = act_idle
    clear_pose(arm)

    total_frames = 24
    for f in range(1, total_frames + 1):
        t = (f - 1) / total_frames
        bob = math.sin(t * math.tau)
        flap = math.sin(t * math.tau * 3.0)

        set_bone_loc(arm, 'mixamorig:Hips', (0.0, 0.0, 0.08 * bob), f)
        set_bone_rot(arm, 'mixamorig:Hips', (10.0 + 4.0 * bob, 0.0, 0.0), f)
        set_bone_rot(arm, 'mixamorig:Spine2', (-6.0, 0.0, 0.0), f)

        # Tucked imp legs
        set_bone_rot(arm, 'mixamorig:LeftUpLeg', (-28.0 + 6.0 * bob, 0.0, 8.0), f)
        set_bone_rot(arm, 'mixamorig:LeftLeg', (48.0 - 6.0 * bob, 0.0, 0.0), f)
        set_bone_rot(arm, 'mixamorig:RightUpLeg', (-34.0 - 6.0 * bob, 0.0, -8.0), f)
        set_bone_rot(arm, 'mixamorig:RightLeg', (52.0 + 6.0 * bob, 0.0, 0.0), f)

        # Mischievous curled clawed hands
        set_bone_rot(arm, 'mixamorig:RightArm', (-18.0 + 5.0 * bob, 0.0, -18.0), f)
        set_bone_rot(arm, 'mixamorig:RightForeArm', (-38.0, 0.0, 0.0), f)
        set_bone_rot(arm, 'mixamorig:LeftArm', (-18.0 - 5.0 * bob, 0.0, 18.0), f)
        set_bone_rot(arm, 'mixamorig:LeftForeArm', (-38.0, 0.0, 0.0), f)

        # Energetic bat-wing flap
        wing_yaw = 38.0 * flap
        set_bone_rot(arm, 'Wing_L', (10.0 * flap, 0.0, -wing_yaw), f)
        set_bone_rot(arm, 'Wing_R', (10.0 * flap, 0.0, wing_yaw), f)

    push_action_to_nla(arm, act_idle, "Fly_Idle")

    # --- 2. Fly_Attack (18 frames @ 30fps = 0.60s) ---
    act_atk = bpy.data.actions.new(name="Fly_Attack")
    arm.animation_data.action = act_atk
    clear_pose(arm)

    total_frames = 18
    for f in range(1, total_frames + 1):
        t = (f - 1) / (total_frames - 1)
        pulse = math.sin(min(1.0, t * 1.4) * math.pi) if t < 0.72 else 0.0
        flap = math.sin(t * math.tau * 2.0)

        set_bone_loc(arm, 'mixamorig:Hips', (0.0, -0.08 * pulse, 0.05 * pulse), f)
        set_bone_rot(arm, 'mixamorig:Hips', (18.0 + 12.0 * pulse, 0.0, 0.0), f)
        set_bone_rot(arm, 'mixamorig:RightArm', (-60.0 * pulse, 0.0, -10.0), f)
        set_bone_rot(arm, 'mixamorig:LeftArm', (-55.0 * pulse, 0.0, 10.0), f)
        set_bone_rot(arm, 'mixamorig:LeftUpLeg', (-22.0, 0.0, 6.0), f)
        set_bone_rot(arm, 'mixamorig:LeftLeg', (45.0, 0.0, 0.0), f)
        set_bone_rot(arm, 'mixamorig:RightUpLeg', (-26.0, 0.0, -6.0), f)
        set_bone_rot(arm, 'mixamorig:RightLeg', (48.0, 0.0, 0.0), f)

        wing_yaw = 45.0 * flap
        set_bone_rot(arm, 'Wing_L', (12.0 * flap, 0.0, -wing_yaw), f)
        set_bone_rot(arm, 'Wing_R', (12.0 * flap, 0.0, wing_yaw), f)

    push_action_to_nla(arm, act_atk, "Fly_Attack")

    clear_pose(arm)
    bpy.ops.object.mode_set(mode='OBJECT')


def process_flying_character(filename, is_imp=False):
    path = os.path.join(HEROES_DIR, filename)
    print(f"\n=== Processing flying character: {filename} ===")
    reset_scene()
    bpy.ops.import_scene.gltf(filepath=path)

    # Remove stray Icosphere helper mesh that Meshy sometimes leaves behind if empty/tiny
    arm = None
    mesh = None
    for obj in list(bpy.data.objects):
        if obj.type == 'ARMATURE':
            arm = obj
        elif obj.type == 'MESH':
            if obj.name.lower().startswith('icosphere') and len(obj.data.vertices) < 100:
                bpy.data.objects.remove(obj, do_unlink=True)
            else:
                mesh = obj

    if arm is None or mesh is None:
        print(f"  ERROR: Missing armature or mesh in {filename}")
        return

    add_wing_bones_and_weights(arm, mesh, is_imp=is_imp)
    if is_imp:
        build_imp_flight_animations(arm)
    else:
        build_mythic_flight_animations(arm)

    bpy.ops.export_scene.gltf(
        filepath=path,
        export_format='GLB',
        export_animations=True,
        export_animation_mode='NLA_TRACKS',
        export_skins=True,
        export_yup=True,
        export_apply=False,
    )
    print(f"  Exported updated {filename} ({os.path.getsize(path) / 1024 / 1024:.2f} MB)")


def decimate_weapon(filename, target_tris):
    path = os.path.join(WEAPONS_DIR, filename)
    if not os.path.exists(path):
        print(f"  Missing weapon: {path}")
        return

    print(f"\n=== Optimizing weapon: {filename} (target={target_tris} tris) ===")
    reset_scene()
    bpy.ops.import_scene.gltf(filepath=path)

    for obj in bpy.data.objects:
        if obj.type != 'MESH':
            continue
        # Calculate current triangle count
        mesh = obj.data
        mesh.calc_loop_triangles()
        cur_tris = len(mesh.loop_triangles)
        print(f"  Mesh '{obj.name}': current tris = {cur_tris}")
        if cur_tris > target_tris * 1.3:
            ratio = max(0.005, min(1.0, target_tris / float(cur_tris)))
            mod = obj.modifiers.new(name="Decimate", type='DECIMATE')
            mod.decimate_type = 'COLLAPSE'
            mod.ratio = ratio
            bpy.context.view_layer.objects.active = obj
            bpy.ops.object.modifier_apply(modifier=mod.name)
            obj.data.calc_loop_triangles()
            print(f"  Decimated to {len(obj.data.loop_triangles)} tris (ratio={ratio:.4f})")

    bpy.ops.export_scene.gltf(
        filepath=path,
        export_format='GLB',
        export_yup=True,
        export_apply=True,
    )
    print(f"  Exported optimized {filename} ({os.path.getsize(path) / 1024 / 1024:.2f} MB)")


if __name__ == "__main__":
    process_flying_character("mythic.glb", is_imp=False)
    process_flying_character("malachar_imp.glb", is_imp=True)
    decimate_weapon("malachar_staff.glb", target_tris=4500)
    decimate_weapon("mythic_wand.glb", target_tris=3500)
    decimate_weapon("nyx_dagger.glb", target_tris=3000)
    print("\nALL HERO MODEL PROCESSING COMPLETE!")
