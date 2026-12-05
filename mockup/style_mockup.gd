extends Node3D

# Arcane Gauntlet — 2.5D Dark-Fantasy Visual Style Mockup (No Gore)
# 3D Low-Poly Dungeon + Stylized 2D Cutout Characters + Procedural Animation + Shaders

const ROOM_HALF_W := 9.0
const ROOM_HALF_D := 6.5
const WALL_H := 3.4

var _char_shader: Shader
var _grokk_tex: Texture2D
var _ghoul_tex: Texture2D
var _floor_tex: Texture2D
var _wall_tex: Texture2D

var _camera: Camera3D
var _cam_shake := 0.0

# Hero (Grokk)
var _hero: Node3D
var _hero_sprite: MeshInstance3D
var _hero_mat: ShaderMaterial
var _hero_facing := 1.0
var _hero_aim_dir := Vector3(1, 0, 0)
var _hero_walk_t := 0.0
var _hero_attack_t := 0.0
var _hero_melee_t := 0.0
var _hero_throw_cd := 0.0
var _hero_melee_cd := 0.0
var _bloodrage_active := false
var _bloodrage_light: OmniLight3D

# Generator (Bone Pile)
var _generator: Node3D
var _gen_tier := 3
var _gen_hp := 3
var _gen_spawn_timer := 1.2
var _gen_light: OmniLight3D
var _gen_rune_mat: StandardMaterial3D
var _gen_flash_t := 0.0
var _gen_meshes: Array[MeshInstance3D] = []

# Dynamic entities
var _enemies: Array[Dictionary] = []
var _projectiles: Array[Dictionary] = []
var _effects: Array[Dictionary] = []
var _torches: Array[Dictionary] = []

# Global demo toggles
var _petrify_timer := 0.0
var _venom_timer := 0.0
var _score := 0
var _status_label: Label

var _rng := RandomNumberGenerator.new()


func _ready() -> void:
	_rng.randomize()
	_char_shader = load("res://mockup/character_25d.gdshader")
	_grokk_tex = load("res://assets/sprites/heroes/grokk.png")
	_ghoul_tex = load("res://assets/sprites/enemies/ghoul.png")
	_floor_tex = load("res://assets/textures/dungeon_floor.png")
	_wall_tex = load("res://assets/textures/dungeon_wall.png")

	_setup_environment_and_camera()
	_build_dungeon_room()
	_build_hero()
	_build_bone_pile_generator(Vector3(4.8, 0.0, -1.6))
	_build_hud()

	# Spawn an initial trio showing Tiers 1, 2, and 3 side-by-side
	_spawn_ghoul(Vector3(2.8, 0.0, -2.5), 1)
	_spawn_ghoul(Vector3(4.0, 0.0, 0.8), 2)
	_spawn_ghoul(Vector3(5.2, 0.0, 2.2), 3)


func _setup_environment_and_camera() -> void:
	var env := Environment.new()
	env.background_mode = Environment.BG_COLOR
	env.background_color = Color(0.03, 0.035, 0.055)
	env.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
	env.ambient_light_color = Color(0.22, 0.25, 0.36)
	env.ambient_light_energy = 0.75
	env.tonemap_mode = Environment.TONE_MAPPER_ACES
	env.glow_enabled = true
	env.glow_intensity = 0.45
	env.glow_bloom = 0.15
	env.fog_enabled = true
	env.fog_light_color = Color(0.06, 0.07, 0.11)
	env.fog_density = 0.014

	var world_env := WorldEnvironment.new()
	world_env.environment = env
	add_child(world_env)

	# Cool moonlight-like top fill for depth and shadows
	var dir_light := DirectionalLight3D.new()
	dir_light.light_color = Color(0.62, 0.70, 0.92)
	dir_light.light_energy = 0.55
	dir_light.shadow_enabled = true
	dir_light.rotation_degrees = Vector3(-55.0, -25.0, 0.0)
	add_child(dir_light)

	_camera = Camera3D.new()
	_camera.fov = 38.0
	_camera.position = Vector3(0.0, 12.5, 10.5)
	_camera.look_at(Vector3(0.0, 0.6, 0.0), Vector3.UP)
	add_child(_camera)


func _build_dungeon_room() -> void:
	var room := Node3D.new()
	room.name = "DungeonRoom"
	add_child(room)

	# Textured stone floor
	var floor_mat := StandardMaterial3D.new()
	floor_mat.albedo_texture = _floor_tex
	floor_mat.uv1_scale = Vector3(6.0, 4.5, 1.0)
	floor_mat.roughness = 0.88
	floor_mat.texture_filter = BaseMaterial3D.TEXTURE_FILTER_LINEAR_WITH_MIPMAPS

	var floor_mesh := PlaneMesh.new()
	floor_mesh.size = Vector2(ROOM_HALF_W * 2.0 + 1.0, ROOM_HALF_D * 2.0 + 1.0)
	var floor_inst := MeshInstance3D.new()
	floor_inst.mesh = floor_mesh
	floor_inst.material_override = floor_mat
	room.add_child(floor_inst)

	# Textured stone walls
	var wall_mat := StandardMaterial3D.new()
	wall_mat.albedo_texture = _wall_tex
	wall_mat.uv1_triplanar = true
	wall_mat.uv1_scale = Vector3(0.32, 0.32, 0.32)
	wall_mat.roughness = 0.92
	wall_mat.texture_filter = BaseMaterial3D.TEXTURE_FILTER_LINEAR_WITH_MIPMAPS

	var wall_defs := [
		# Back wall (North)
		[Vector3(0, WALL_H * 0.5, -ROOM_HALF_D - 0.5), Vector3(ROOM_HALF_W * 2.0 + 2.0, WALL_H, 1.0)],
		# Left wall (West)
		[Vector3(-ROOM_HALF_W - 0.5, WALL_H * 0.5, 0), Vector3(1.0, WALL_H, ROOM_HALF_D * 2.0 + 1.0)],
		# Right wall (East)
		[Vector3(ROOM_HALF_W + 0.5, WALL_H * 0.5, 0), Vector3(1.0, WALL_H, ROOM_HALF_D * 2.0 + 1.0)],
		# Low front border trim (South) so camera isn't blocked
		[Vector3(0, 0.35, ROOM_HALF_D + 0.4), Vector3(ROOM_HALF_W * 2.0 + 2.0, 0.7, 0.8)],
	]
	for wd in wall_defs:
		var m := MeshInstance3D.new()
		var box := BoxMesh.new()
		box.size = wd[1]
		m.mesh = box
		m.material_override = wall_mat
		m.position = wd[0]
		room.add_child(m)

	# Corner & mid stone pillars for 3D depth
	var pillar_positions := [
		Vector3(-ROOM_HALF_W + 0.2, 0, -ROOM_HALF_D + 0.2),
		Vector3(ROOM_HALF_W - 0.2, 0, -ROOM_HALF_D + 0.2),
		Vector3(-3.2, 0, -ROOM_HALF_D + 0.2),
		Vector3(3.2, 0, -ROOM_HALF_D + 0.2),
		Vector3(-ROOM_HALF_W + 0.2, 0, 0.0),
		Vector3(ROOM_HALF_W - 0.2, 0, 0.0),
	]
	for pos in pillar_positions:
		var p := MeshInstance3D.new()
		var pbox := BoxMesh.new()
		pbox.size = Vector3(1.15, WALL_H + 0.35, 1.15)
		p.mesh = pbox
		p.material_override = wall_mat
		p.position = pos + Vector3(0, (WALL_H + 0.35) * 0.5, 0)
		room.add_child(p)

	# Flickering dark-fantasy wall torches
	var torch_positions := [
		Vector3(-5.8, 2.1, -ROOM_HALF_D + 0.15),
		Vector3(0.0, 2.1, -ROOM_HALF_D + 0.15),
		Vector3(5.8, 2.1, -ROOM_HALF_D + 0.15),
		Vector3(-ROOM_HALF_W + 0.15, 2.1, 2.5),
		Vector3(ROOM_HALF_W - 0.15, 2.1, 2.5),
	]
	for tp in torch_positions:
		_add_torch(room, tp)


func _add_torch(parent: Node3D, pos: Vector3) -> void:
	var t := Node3D.new()
	t.position = pos
	parent.add_child(t)

	var iron_mat := StandardMaterial3D.new()
	iron_mat.albedo_color = Color(0.14, 0.14, 0.16)
	iron_mat.metallic = 0.65
	iron_mat.roughness = 0.55

	var sconce := MeshInstance3D.new()
	var cyl := CylinderMesh.new()
	cyl.top_radius = 0.11
	cyl.bottom_radius = 0.05
	cyl.height = 0.55
	sconce.mesh = cyl
	sconce.material_override = iron_mat
	t.add_child(sconce)

	var flame_mat := StandardMaterial3D.new()
	flame_mat.albedo_color = Color(1.0, 0.72, 0.22)
	flame_mat.emission_enabled = true
	flame_mat.emission = Color(1.0, 0.52, 0.12)
	flame_mat.emission_energy_multiplier = 3.2

	var flame := MeshInstance3D.new()
	var fmesh := SphereMesh.new()
	fmesh.radius = 0.16
	fmesh.height = 0.36
	fmesh.radial_segments = 6
	fmesh.rings = 4
	flame.mesh = fmesh
	flame.material_override = flame_mat
	flame.position = Vector3(0, 0.35, 0)
	t.add_child(flame)

	var light := OmniLight3D.new()
	light.light_color = Color(1.0, 0.62, 0.26)
	light.light_energy = 2.6
	light.omni_range = 8.5
	light.omni_attenuation = 1.35
	light.position = Vector3(0, 0.45, 0.35)
	t.add_child(light)

	_torches.append({
		"light": light,
		"flame": flame,
		"phase": _rng.randf_range(0.0, TAU),
		"base_energy": 2.6,
	})


func _create_cutout_mesh(tex: Texture2D, height_units: float) -> Array:
	var aspect := float(tex.get_width()) / maxf(1.0, float(tex.get_height()))
	var quad := QuadMesh.new()
	quad.size = Vector2(height_units * aspect, height_units)
	quad.center_offset = Vector3(0.0, height_units * 0.5, 0.0)

	var mat := ShaderMaterial.new()
	mat.shader = _char_shader
	mat.set_shader_parameter("albedo_tex", tex)
	mat.set_shader_parameter("tint_color", Color.WHITE)

	var mi := MeshInstance3D.new()
	mi.mesh = quad
	mi.material_override = mat
	mi.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	return [mi, mat]


func _create_ground_ring(radius: float, color: Color, ring_only := false) -> MeshInstance3D:
	var mi := MeshInstance3D.new()
	var mat := StandardMaterial3D.new()
	mat.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	mat.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	mat.albedo_color = color
	if ring_only:
		var torus := TorusMesh.new()
		torus.inner_radius = radius * 0.82
		torus.outer_radius = radius
		torus.rings = 16
		torus.ring_segments = 6
		mi.mesh = torus
		mi.scale = Vector3(1.0, 0.12, 1.0)
	else:
		var disc := CylinderMesh.new()
		disc.top_radius = radius
		disc.bottom_radius = radius
		disc.height = 0.02
		disc.radial_segments = 16
		mi.mesh = disc
	mi.material_override = mat
	mi.position = Vector3(0.0, 0.025, 0.0)
	return mi


func _build_hero() -> void:
	_hero = Node3D.new()
	_hero.name = "Grokk"
	_hero.position = Vector3(-4.2, 0.0, 0.8)
	add_child(_hero)

	# Grounded shadow + P1 Red indicator ring
	_hero.add_child(_create_ground_ring(0.75, Color(0.0, 0.0, 0.0, 0.52), false))
	_hero.add_child(_create_ground_ring(0.86, Color(0.92, 0.18, 0.16, 0.72), true))

	var cutout := _create_cutout_mesh(_grokk_tex, 2.25)
	_hero_sprite = cutout[0]
	_hero_mat = cutout[1]
	_hero.add_child(_hero_sprite)

	_bloodrage_light = OmniLight3D.new()
	_bloodrage_light.light_color = Color(1.0, 0.18, 0.08)
	_bloodrage_light.light_energy = 0.0
	_bloodrage_light.omni_range = 4.5
	_bloodrage_light.position = Vector3(0, 1.2, 0)
	_hero.add_child(_bloodrage_light)


func _build_bone_pile_generator(pos: Vector3) -> void:
	if is_instance_valid(_generator):
		_generator.queue_free()
	_gen_meshes.clear()

	_generator = Node3D.new()
	_generator.name = "BonePileGenerator"
	_generator.position = pos
	add_child(_generator)

	_gen_tier = 3
	_gen_hp = 3
	_gen_spawn_timer = 1.5

	# Glowing necrotic rune ring on the floor
	_gen_rune_mat = StandardMaterial3D.new()
	_gen_rune_mat.albedo_color = Color(0.55, 0.95, 0.35, 0.85)
	_gen_rune_mat.emission_enabled = true
	_gen_rune_mat.emission = Color(0.45, 0.95, 0.25)
	_gen_rune_mat.emission_energy_multiplier = 2.2
	_gen_rune_mat.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA

	var rune := MeshInstance3D.new()
	var torus := TorusMesh.new()
	torus.inner_radius = 1.05
	torus.outer_radius = 1.22
	torus.rings = 20
	torus.ring_segments = 6
	rune.mesh = torus
	rune.scale = Vector3(1.0, 0.15, 1.0)
	rune.position = Vector3(0, 0.04, 0)
	rune.material_override = _gen_rune_mat
	_generator.add_child(rune)

	# Low-poly stone mound + bone/skull cluster
	var bone_mat := StandardMaterial3D.new()
	bone_mat.albedo_color = Color(0.76, 0.72, 0.62)
	bone_mat.roughness = 0.82

	var mound_mat := StandardMaterial3D.new()
	mound_mat.albedo_color = Color(0.24, 0.23, 0.26)
	mound_mat.roughness = 0.95

	var mound := MeshInstance3D.new()
	var cone := CylinderMesh.new()
	cone.top_radius = 0.45
	cone.bottom_radius = 1.02
	cone.height = 0.72
	cone.radial_segments = 7
	mound.mesh = cone
	mound.position = Vector3(0, 0.36, 0)
	mound.material_override = mound_mat
	_generator.add_child(mound)
	_gen_meshes.append(mound)

	# Clustered low-poly skulls & crossed bone ribs
	var skull_offsets := [
		Vector3(0.0, 0.88, 0.0),
		Vector3(-0.38, 0.52, 0.32),
		Vector3(0.36, 0.56, 0.26),
		Vector3(0.12, 0.58, -0.38),
		Vector3(-0.32, 0.42, -0.25),
	]
	for so in skull_offsets:
		var sk := MeshInstance3D.new()
		var sph := SphereMesh.new()
		sph.radius = 0.22
		sph.height = 0.42
		sph.radial_segments = 6
		sph.rings = 4
		sk.mesh = sph
		sk.position = so
		sk.material_override = bone_mat
		_generator.add_child(sk)
		_gen_meshes.append(sk)

	for i in range(5):
		var bone := MeshInstance3D.new()
		var cyl := CylinderMesh.new()
		cyl.top_radius = 0.06
		cyl.bottom_radius = 0.06
		cyl.height = 0.78
		cyl.radial_segments = 5
		bone.mesh = cyl
		var ang := i * (TAU / 5.0) + 0.3
		bone.position = Vector3(cos(ang) * 0.45, 0.52, sin(ang) * 0.45)
		bone.rotation = Vector3(0.65, ang, 0.35)
		bone.material_override = bone_mat
		_generator.add_child(bone)
		_gen_meshes.append(bone)

	_gen_light = OmniLight3D.new()
	_gen_light.light_color = Color(0.55, 1.0, 0.35)
	_gen_light.light_energy = 2.0
	_gen_light.omni_range = 5.5
	_gen_light.position = Vector3(0, 1.1, 0)
	_generator.add_child(_gen_light)

	_update_generator_visuals()


func _update_generator_visuals() -> void:
	if not is_instance_valid(_generator):
		return
	var tier_colors := {
		1: Color(0.45, 0.82, 0.62),
		2: Color(0.65, 0.42, 0.98),
		3: Color(0.98, 0.48, 0.18),
	}
	var c: Color = tier_colors.get(_gen_tier, Color.WHITE)
	_gen_rune_mat.albedo_color = Color(c.r, c.g, c.b, 0.85)
	_gen_rune_mat.emission = c
	_gen_light.light_color = c
	var s := 0.72 + _gen_tier * 0.12
	_generator.scale = Vector3(s, s, s)


func _spawn_ghoul(pos: Vector3, tier: int) -> void:
	var g := Node3D.new()
	g.position = pos
	add_child(g)

	g.add_child(_create_ground_ring(0.58, Color(0.0, 0.0, 0.0, 0.48), false))

	var tier_scale := 1.65 + (tier - 1) * 0.16
	var cutout := _create_cutout_mesh(_ghoul_tex, tier_scale)
	var sprite: MeshInstance3D = cutout[0]
	var mat: ShaderMaterial = cutout[1]

	# Tier visual differentiation via shader tint
	var tier_tints := {
		1: Color(0.95, 0.98, 0.96),
		2: Color(0.76, 0.68, 1.05),
		3: Color(1.12, 0.68, 0.56),
	}
	mat.set_shader_parameter("tint_color", tier_tints.get(tier, Color.WHITE))
	g.add_child(sprite)

	_enemies.append({
		"node": g,
		"sprite": sprite,
		"mat": mat,
		"tier": tier,
		"hp": tier * 2,
		"speed": 2.3 + tier * 0.25,
		"walk_t": _rng.randf_range(0.0, TAU),
		"flash_t": 0.0,
		"knockback": Vector3.ZERO,
	})


func _build_hud() -> void:
	var canvas := CanvasLayer.new()
	add_child(canvas)

	var panel := PanelContainer.new()
	panel.position = Vector2(16, 14)
	var sb := StyleBoxFlat.new()
	sb.bg_color = Color(0.05, 0.06, 0.09, 0.78)
	sb.border_color = Color(0.42, 0.35, 0.25, 0.85)
	sb.set_border_width_all(2)
	sb.set_corner_radius_all(6)
	sb.content_margin_left = 14
	sb.content_margin_right = 14
	sb.content_margin_top = 8
	sb.content_margin_bottom = 8
	panel.add_theme_stylebox_override("panel", sb)
	canvas.add_child(panel)

	var vbox := VBoxContainer.new()
	panel.add_child(vbox)

	var title := Label.new()
	title.text = "ARCANE GAUNTLET — 2.5D Dark-Fantasy Style Mockup (No Gore)"
	title.add_theme_color_override("font_color", Color(0.95, 0.84, 0.55))
	title.add_theme_font_size_override("font_size", 16)
	vbox.add_child(title)

	var controls := Label.new()
	controls.text = "WASD: Move   |   Space / LMB: Throw Tusk-Spear   |   E / RMB: Club Smash   |   Q: Bloodrage   |   P: Petrify   |   V: Venom   |   R: Reset Wave"
	controls.add_theme_color_override("font_color", Color(0.84, 0.86, 0.90))
	controls.add_theme_font_size_override("font_size", 13)
	vbox.add_child(controls)

	_status_label = Label.new()
	_status_label.add_theme_color_override("font_color", Color(0.68, 0.88, 0.72))
	_status_label.add_theme_font_size_override("font_size", 13)
	vbox.add_child(_status_label)


func _unhandled_input(event: InputEvent) -> void:
	if event is InputEventKey and event.pressed and not event.echo:
		match event.keycode:
			KEY_Q:
				_bloodrage_active = not _bloodrage_active
			KEY_P:
				_petrify_timer = 3.0
				_spawn_ring_burst(_hero.position, Color(0.75, 0.80, 0.88), 7.0)
			KEY_V:
				_venom_timer = 3.5
			KEY_SPACE:
				_try_throw_spear()
			KEY_E:
				_try_melee_smash()
			KEY_R:
				_reset_wave()
	elif event is InputEventMouseButton and event.pressed:
		if event.button_index == MOUSE_BUTTON_LEFT:
			_try_throw_spear()
		elif event.button_index == MOUSE_BUTTON_RIGHT:
			_try_melee_smash()


func _reset_wave() -> void:
	for e in _enemies:
		if is_instance_valid(e["node"]):
			e["node"].queue_free()
	_enemies.clear()
	_build_bone_pile_generator(Vector3(4.8, 0.0, -1.6))
	_spawn_ghoul(Vector3(2.8, 0.0, -2.5), 1)
	_spawn_ghoul(Vector3(4.0, 0.0, 0.8), 2)
	_spawn_ghoul(Vector3(5.2, 0.0, 2.2), 3)


func _get_aim_direction() -> Vector3:
	var mouse_pos := get_viewport().get_mouse_position()
	var ray_orig := _camera.project_ray_origin(mouse_pos)
	var ray_dir := _camera.project_ray_normal(mouse_pos)
	if absf(ray_dir.y) > 0.001:
		var t := (0.8 - ray_orig.y) / ray_dir.y
		if t > 0.0:
			var hit := ray_orig + ray_dir * t
			var d := Vector3(hit.x - _hero.position.x, 0.0, hit.z - _hero.position.z)
			if d.length() > 0.1:
				return d.normalized()
	return _hero_aim_dir


func _try_throw_spear() -> void:
	if _hero_throw_cd > 0.0:
		return
	_hero_throw_cd = 0.28
	_hero_attack_t = 0.18

	var dir := _get_aim_direction()
	_hero_aim_dir = dir
	if absf(dir.x) > 0.08:
		_hero_facing = 1.0 if dir.x >= 0.0 else -1.0

	var proj := Node3D.new()
	proj.position = _hero.position + Vector3(0.0, 1.05, 0.0) + dir * 0.7
	add_child(proj)

	# Low-poly tusk-spear projectile
	var shaft := MeshInstance3D.new()
	var cyl := CylinderMesh.new()
	cyl.top_radius = 0.06
	cyl.bottom_radius = 0.06
	cyl.height = 1.1
	cyl.radial_segments = 6
	shaft.mesh = cyl
	var wood_mat := StandardMaterial3D.new()
	wood_mat.albedo_color = Color(0.45, 0.28, 0.14)
	shaft.material_override = wood_mat
	shaft.rotation_degrees = Vector3(90, 0, 0)
	proj.add_child(shaft)

	var tip := MeshInstance3D.new()
	var cone := CylinderMesh.new()
	cone.top_radius = 0.0
	cone.bottom_radius = 0.12
	cone.height = 0.36
	cone.radial_segments = 5
	tip.mesh = cone
	var bone_mat := StandardMaterial3D.new()
	bone_mat.albedo_color = Color(0.95, 0.90, 0.78)
	if _bloodrage_active:
		bone_mat.emission_enabled = true
		bone_mat.emission = Color(1.0, 0.25, 0.1)
		bone_mat.emission_energy_multiplier = 2.5
	tip.material_override = bone_mat
	tip.rotation_degrees = Vector3(90, 0, 0)
	tip.position = Vector3(0, 0, -0.68)
	proj.add_child(tip)

	proj.look_at(proj.position + dir, Vector3.UP)

	_projectiles.append({
		"node": proj,
		"dir": dir,
		"speed": 14.5,
		"life": 1.35,
		"damage": 2 if _bloodrage_active else 1,
	})


func _try_melee_smash() -> void:
	if _hero_melee_cd > 0.0:
		return
	_hero_melee_cd = 0.38
	_hero_melee_t = 0.22
	_cam_shake = 0.18

	var dir := _get_aim_direction()
	if absf(dir.x) > 0.08:
		_hero_facing = 1.0 if dir.x >= 0.0 else -1.0

	var smash_pos := _hero.position + dir * 1.15
	var burst_col := Color(1.0, 0.32, 0.18) if _bloodrage_active else Color(0.95, 0.82, 0.45)
	_spawn_ring_burst(smash_pos, burst_col, 2.35)

	var dmg := 3 if _bloodrage_active else 2
	for e in _enemies:
		var en: Node3D = e["node"]
		if en.position.distance_to(smash_pos) <= 2.45:
			_damage_enemy(e, dmg, (en.position - _hero.position).normalized() * 6.5)

	if is_instance_valid(_generator) and _gen_hp > 0:
		if _generator.position.distance_to(smash_pos) <= 2.6:
			_damage_generator(1)


func _damage_enemy(e: Dictionary, dmg: int, knock: Vector3) -> void:
	e["hp"] -= dmg
	e["flash_t"] = 0.14
	e["knockback"] = knock
	_spawn_sparks(e["node"].position + Vector3(0, 0.9, 0), Color(0.85, 0.92, 0.78), 6)


func _damage_generator(dmg: int) -> void:
	_gen_hp -= dmg
	_gen_flash_t = 0.15
	_cam_shake = 0.22
	_spawn_sparks(_generator.position + Vector3(0, 0.8, 0), Color(0.82, 0.95, 0.65), 10)
	if _gen_hp > 0:
		_gen_tier = _gen_hp
		_update_generator_visuals()
	else:
		_score += 250
		_spawn_ring_burst(_generator.position, Color(0.65, 0.95, 0.45), 3.4)
		_spawn_sparks(_generator.position + Vector3(0, 0.7, 0), Color(0.9, 0.85, 0.7), 16)
		_generator.queue_free()


func _spawn_ring_burst(pos: Vector3, col: Color, max_radius: float) -> void:
	var ring := MeshInstance3D.new()
	var torus := TorusMesh.new()
	torus.inner_radius = 0.78
	torus.outer_radius = 1.0
	torus.rings = 20
	torus.ring_segments = 6
	ring.mesh = torus

	var mat := StandardMaterial3D.new()
	mat.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	mat.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	mat.albedo_color = col
	ring.material_override = mat
	ring.position = Vector3(pos.x, 0.12, pos.z)
	ring.scale = Vector3(0.2, 0.12, 0.2)
	add_child(ring)

	_effects.append({
		"type": "ring",
		"node": ring,
		"mat": mat,
		"t": 0.0,
		"dur": 0.28,
		"max_r": max_radius,
		"col": col,
	})


func _spawn_sparks(pos: Vector3, col: Color, count: int) -> void:
	for i in range(count):
		var p := MeshInstance3D.new()
		var box := BoxMesh.new()
		box.size = Vector3(0.14, 0.14, 0.14)
		p.mesh = box
		var mat := StandardMaterial3D.new()
		mat.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
		mat.albedo_color = col
		mat.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
		p.material_override = mat
		p.position = pos
		add_child(p)

		var vel := Vector3(
			_rng.randf_range(-3.8, 3.8),
			_rng.randf_range(2.2, 5.2),
			_rng.randf_range(-3.8, 3.8)
		)
		_effects.append({
			"type": "spark",
			"node": p,
			"mat": mat,
			"vel": vel,
			"t": 0.0,
			"dur": _rng.randf_range(0.28, 0.52),
			"col": col,
		})


func _process(delta: float) -> void:
	_update_torches(delta)
	_update_hero(delta)
	_update_generator(delta)
	_update_enemies(delta)
	_update_projectiles(delta)
	_update_effects(delta)
	_update_camera(delta)
	_update_hud()


func _update_torches(delta: float) -> void:
	var t := Time.get_ticks_msec() * 0.001
	for tr in _torches:
		var ph: float = tr["phase"]
		var flicker := sin(t * 11.0 + ph) * 0.18 + sin(t * 23.0 + ph * 1.7) * 0.10
		tr["light"].light_energy = tr["base_energy"] + flicker
		var fs := 1.0 + flicker * 0.35
		tr["flame"].scale = Vector3(fs, fs * 1.15, fs)


func _update_hero(delta: float) -> void:
	_hero_throw_cd = maxf(0.0, _hero_throw_cd - delta)
	_hero_melee_cd = maxf(0.0, _hero_melee_cd - delta)
	_hero_attack_t = maxf(0.0, _hero_attack_t - delta)
	_hero_melee_t = maxf(0.0, _hero_melee_t - delta)

	var inp := Vector3.ZERO
	if Input.is_key_pressed(KEY_W) or Input.is_key_pressed(KEY_UP):
		inp.z -= 1.0
	if Input.is_key_pressed(KEY_S) or Input.is_key_pressed(KEY_DOWN):
		inp.z += 1.0
	if Input.is_key_pressed(KEY_A) or Input.is_key_pressed(KEY_LEFT):
		inp.x -= 1.0
	if Input.is_key_pressed(KEY_D) or Input.is_key_pressed(KEY_RIGHT):
		inp.x += 1.0

	var speed := 5.6
	if inp.length() > 0.01:
		inp = inp.normalized()
		_hero.position += inp * speed * delta
		_hero.position.x = clampf(_hero.position.x, -ROOM_HALF_W + 1.0, ROOM_HALF_W - 1.0)
		_hero.position.z = clampf(_hero.position.z, -ROOM_HALF_D + 1.0, ROOM_HALF_D - 1.0)
		_hero_aim_dir = inp
		if absf(inp.x) > 0.05:
			_hero_facing = 1.0 if inp.x >= 0.0 else -1.0
		_hero_walk_t += delta * 12.0
		var hop := absf(sin(_hero_walk_t))
		var stretch := 1.0 + hop * 0.10
		var squash := 1.0 - hop * 0.06
		_hero_sprite.position.y = hop * 0.22
		_hero_sprite.scale = Vector3(squash, stretch, 1.0)
	else:
		_hero_walk_t += delta * 3.0
		var breath := sin(_hero_walk_t) * 0.025
		_hero_sprite.position.y = 0.0
		_hero_sprite.scale = Vector3(1.0 - breath, 1.0 + breath, 1.0)

	# Attack lunge punch on scale
	if _hero_attack_t > 0.0 or _hero_melee_t > 0.0:
		_hero_sprite.scale *= Vector3(1.14, 0.90, 1.0)

	_hero_mat.set_shader_parameter("flip_h", 1.0 if _hero_facing < 0.0 else 0.0)
	_hero_mat.set_shader_parameter("bloodrage_amount", 1.0 if _bloodrage_active else 0.0)
	_bloodrage_light.light_energy = 2.2 if _bloodrage_active else 0.0


func _update_generator(delta: float) -> void:
	if not is_instance_valid(_generator) or _gen_hp <= 0:
		return
	if _gen_flash_t > 0.0:
		_gen_flash_t = maxf(0.0, _gen_flash_t - delta)
		var j := sin(_gen_flash_t * 60.0) * 0.08
		_generator.position.x = 4.8 + j
	else:
		_generator.position.x = 4.8

	_gen_spawn_timer -= delta
	if _gen_spawn_timer <= 0.0 and _enemies.size() < 9:
		_gen_spawn_timer = 3.2
		var ang := _rng.randf_range(0.0, TAU)
		var sp := _generator.position + Vector3(cos(ang) * 1.6, 0.0, sin(ang) * 1.6)
		sp.x = clampf(sp.x, -ROOM_HALF_W + 1.0, ROOM_HALF_W - 1.0)
		sp.z = clampf(sp.z, -ROOM_HALF_D + 1.0, ROOM_HALF_D - 1.0)
		_spawn_ghoul(sp, _gen_tier)
		_spawn_ring_burst(sp, Color(0.55, 0.95, 0.45), 1.3)


func _update_enemies(delta: float) -> void:
	_petrify_timer = maxf(0.0, _petrify_timer - delta)
	_venom_timer = maxf(0.0, _venom_timer - delta)

	var alive: Array[Dictionary] = []
	for e in _enemies:
		var node: Node3D = e["node"]
		var sprite: MeshInstance3D = e["sprite"]
		var mat: ShaderMaterial = e["mat"]

		if e["hp"] <= 0:
			_score += e["tier"] * 50
			_spawn_sparks(node.position + Vector3(0, 0.85, 0), Color(0.75, 0.86, 0.78), 10)
			node.queue_free()
			continue

		e["flash_t"] = maxf(0.0, e["flash_t"] - delta)
		mat.set_shader_parameter("flash_amount", 1.0 if e["flash_t"] > 0.0 else 0.0)
		mat.set_shader_parameter("petrify_amount", 1.0 if _petrify_timer > 0.0 else 0.0)
		mat.set_shader_parameter("venom_amount", 0.85 if _venom_timer > 0.0 else 0.0)

		# Knockback decay
		if e["knockback"].length() > 0.05:
			node.position += e["knockback"] * delta
			e["knockback"] = e["knockback"].lerp(Vector3.ZERO, minf(1.0, delta * 9.0))
		elif _petrify_timer <= 0.0:
			var to_hero := _hero.position - node.position
			to_hero.y = 0.0
			var dist := to_hero.length()
			if dist > 1.25:
				var dir := to_hero / dist
				node.position += dir * e["speed"] * delta
				if absf(dir.x) > 0.05:
					mat.set_shader_parameter("flip_h", 1.0 if dir.x < 0.0 else 0.0)
				e["walk_t"] += delta * 10.5
				var hop := absf(sin(e["walk_t"]))
				sprite.position.y = hop * 0.18
				sprite.scale = Vector3(1.0 - hop * 0.06, 1.0 + hop * 0.09, 1.0)
			else:
				sprite.position.y = 0.0
				sprite.scale = Vector3.ONE

		# Keep enemies inside room & gently separated
		node.position.x = clampf(node.position.x, -ROOM_HALF_W + 0.9, ROOM_HALF_W - 0.9)
		node.position.z = clampf(node.position.z, -ROOM_HALF_D + 0.9, ROOM_HALF_D - 0.9)
		alive.append(e)

	# Simple separation so ghouls fan out nicely
	for i in range(alive.size()):
		for j in range(i + 1, alive.size()):
			var a: Node3D = alive[i]["node"]
			var b: Node3D = alive[j]["node"]
			var diff := a.position - b.position
			diff.y = 0.0
			var d := diff.length()
			if d > 0.001 and d < 1.15:
				var push := (diff / d) * (1.15 - d) * delta * 3.5
				a.position += push
				b.position -= push

	_enemies = alive


func _update_projectiles(delta: float) -> void:
	var kept: Array[Dictionary] = []
	for p in _projectiles:
		var node: Node3D = p["node"]
		p["life"] -= delta
		node.position += p["dir"] * p["speed"] * delta

		var hit := false
		# Wall hit
		if absf(node.position.x) > ROOM_HALF_W - 0.3 or absf(node.position.z) > ROOM_HALF_D - 0.3:
			_spawn_sparks(node.position, Color(0.9, 0.85, 0.7), 5)
			hit = true

		# Enemy hit
		if not hit:
			for e in _enemies:
				var ep: Vector3 = e["node"].position
				var d := Vector2(node.position.x - ep.x, node.position.z - ep.z).length()
				if d < 0.85:
					_damage_enemy(e, p["damage"], p["dir"] * 4.5)
					hit = true
					break

		# Generator hit
		if not hit and is_instance_valid(_generator) and _gen_hp > 0:
			var gd := Vector2(node.position.x - _generator.position.x, node.position.z - _generator.position.z).length()
			if gd < 1.25:
				_damage_generator(1)
				hit = true

		if hit or p["life"] <= 0.0:
			node.queue_free()
		else:
			kept.append(p)
	_projectiles = kept


func _update_effects(delta: float) -> void:
	var kept: Array[Dictionary] = []
	for fx in _effects:
		fx["t"] += delta
		var ratio := clampf(fx["t"] / fx["dur"], 0.0, 1.0)
		var node: Node3D = fx["node"]
		var mat: StandardMaterial3D = fx["mat"]
		var col: Color = fx["col"]

		if fx["type"] == "ring":
			var r := lerpf(0.25, fx["max_r"], ratio)
			node.scale = Vector3(r, 0.12, r)
			mat.albedo_color = Color(col.r, col.g, col.b, (1.0 - ratio) * 0.85)
		else:
			fx["vel"].y -= 12.0 * delta
			node.position += fx["vel"] * delta
			node.rotation += Vector3(6.0, 8.0, 5.0) * delta
			mat.albedo_color = Color(col.r, col.g, col.b, 1.0 - ratio)

		if ratio >= 1.0:
			node.queue_free()
		else:
			kept.append(fx)
	_effects = kept


func _update_camera(delta: float) -> void:
	_cam_shake = maxf(0.0, _cam_shake - delta * 1.4)
	var target_x := clampf(_hero.position.x * 0.35, -3.2, 3.2)
	var target_z := clampf(_hero.position.z * 0.35, -2.0, 2.0)
	var desired := Vector3(target_x, 12.2, target_z + 10.6)
	if _cam_shake > 0.0:
		desired.x += _rng.randf_range(-_cam_shake, _cam_shake)
		desired.z += _rng.randf_range(-_cam_shake, _cam_shake)
	_camera.position = _camera.position.lerp(desired, minf(1.0, delta * 6.0))
	_camera.look_at(Vector3(target_x, 0.5, target_z), Vector3.UP)


func _update_hud() -> void:
	var gen_txt := "Bone Pile: Tier %d" % _gen_tier if (is_instance_valid(_generator) and _gen_hp > 0) else "Bone Pile: Destroyed (Press R to reset)"
	var fx_parts: Array[String] = []
	if _bloodrage_active:
		fx_parts.append("BLOODRAGE")
	if _petrify_timer > 0.0:
		fx_parts.append("PETRIFY %.1fs" % _petrify_timer)
	if _venom_timer > 0.0:
		fx_parts.append("VENOM %.1fs" % _venom_timer)
	var fx_str := " | ".join(fx_parts) if fx_parts.size() > 0 else "None"
	_status_label.text = "Score: %d   |   Ghouls: %d   |   %s   |   Active Shaders: %s" % [_score, _enemies.size(), gen_txt, fx_str]
