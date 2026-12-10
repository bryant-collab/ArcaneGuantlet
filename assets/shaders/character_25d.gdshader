shader_type spatial;
render_mode blend_mix, depth_prepass_alpha, cull_disabled, diffuse_burley, specular_schlick_ggx;

uniform sampler2D albedo_tex : source_color, filter_linear_mipmap, repeat_disable;
uniform vec4 tint_color : source_color = vec4(1.0, 1.0, 1.0, 1.0);
uniform float flash_amount : hint_range(0.0, 1.0) = 0.0;
uniform float petrify_amount : hint_range(0.0, 1.0) = 0.0;
uniform float venom_amount : hint_range(0.0, 1.0) = 0.0;
uniform float bloodrage_amount : hint_range(0.0, 1.0) = 0.0;
uniform float shadowstep_amount : hint_range(0.0, 1.0) = 0.0;
uniform float invis_shimmer : hint_range(0.0, 1.0) = 0.0;
uniform vec4 tier_rim_color : source_color = vec4(1.0, 1.0, 1.0, 1.0);
uniform float tier_rim_amount : hint_range(0.0, 1.0) = 0.0;
uniform float flip_h = 0.0;
uniform float death_tilt = 0.0;
uniform float dissolve_amount : hint_range(0.0, 1.0) = 0.0;
uniform vec4 dissolve_edge_color : source_color = vec4(1.0, 0.72, 0.32, 1.0);
uniform float dissolve_seed = 0.0;
uniform float dissolve_style = 0.0;

float _hash21(vec2 p) {
	p = fract(p * vec2(123.34, 456.21));
	p += dot(p, p + 45.32);
	return fract(p.x * p.y);
}

float _vnoise(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	float a = _hash21(i);
	float b = _hash21(i + vec2(1.0, 0.0));
	float c = _hash21(i + vec2(0.0, 1.0));
	float d = _hash21(i + vec2(1.0, 1.0));
	return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
}

void vertex() {
	// Y-axis billboard so 2D cutouts face the angled camera without tipping flat
	vec3 cam_right = normalize(vec3(INV_VIEW_MATRIX[0].x, 0.0, INV_VIEW_MATRIX[0].z));
	vec3 cam_up = vec3(0.0, 1.0, 0.0);
	vec3 cam_fwd = cross(cam_right, cam_up);

	// Preserve node local scale (used for squash-and-stretch procedural animation)
	float sx = length(MODEL_MATRIX[0].xyz);
	float sy = length(MODEL_MATRIX[1].xyz);
	float sz = length(MODEL_MATRIX[2].xyz);

	// Optional in-plane billboard tilt around the feet pivot (used for death knockback/collapse)
	if (abs(death_tilt) > 0.0001) {
		float c = cos(death_tilt);
		float s = sin(death_tilt);
		vec3 rot_right = cam_right * c + cam_up * s;
		vec3 rot_up = -cam_right * s + cam_up * c;
		cam_right = rot_right;
		cam_up = rot_up;
	}

	mat4 bb = mat4(
		vec4(cam_right * sx, 0.0),
		vec4(cam_up * sy, 0.0),
		vec4(cam_fwd * sz, 0.0),
		MODEL_MATRIX[3]
	);
	MODELVIEW_MATRIX = VIEW_MATRIX * bb;
}

void fragment() {
	vec2 uv = UV;
	if (flip_h > 0.5) {
		uv.x = 1.0 - uv.x;
	}
	vec4 tex = texture(albedo_tex, uv);
	if (tex.a < 0.35) {
		discard;
	}

	vec3 col = tex.rgb * tint_color.rgb;
	vec3 em = vec3(0.0);
	float out_alpha = tint_color.a;

	// Petrify: stone-grey desaturation + slight rocky contrast
	if (petrify_amount > 0.001) {
		float gray = dot(col, vec3(0.299, 0.587, 0.114));
		vec3 stone = vec3(gray * 0.78 + 0.10, gray * 0.80 + 0.11, gray * 0.84 + 0.13);
		col = mix(col, stone, petrify_amount);
	}

	// Venom Blades: eerie sickly green tint
	if (venom_amount > 0.001) {
		col = mix(col, col * vec3(0.55, 1.35, 0.45) + vec3(0.02, 0.10, 0.02), venom_amount);
	}

	// Bloodrage: fiery crimson aura pulse (no gore)
	if (bloodrage_amount > 0.001) {
		float pulse = 0.65 + 0.35 * sin(TIME * 9.0);
		col = mix(col, col * vec3(1.25, 0.72, 0.65), bloodrage_amount * 0.55);
		em += vec3(0.85, 0.12, 0.05) * bloodrage_amount * pulse * 0.55;
	}

	// Tiered enemy rim accent: detects cutout silhouette edge and adds subtle emissive glow
	if (tier_rim_amount > 0.001) {
		float step_uv = 0.016;
		vec2 uv_l = uv + vec2(-step_uv, 0.0);
		vec2 uv_r = uv + vec2(step_uv, 0.0);
		vec2 uv_u = uv + vec2(0.0, -step_uv);
		vec2 uv_d = uv + vec2(0.0, step_uv);
		float a_l = (uv_l.x < 0.0 || uv_l.x > 1.0 || uv_l.y < 0.0 || uv_l.y > 1.0) ? 0.0 : texture(albedo_tex, uv_l).a;
		float a_r = (uv_r.x < 0.0 || uv_r.x > 1.0 || uv_r.y < 0.0 || uv_r.y > 1.0) ? 0.0 : texture(albedo_tex, uv_r).a;
		float a_u = (uv_u.x < 0.0 || uv_u.x > 1.0 || uv_u.y < 0.0 || uv_u.y > 1.0) ? 0.0 : texture(albedo_tex, uv_u).a;
		float a_d = (uv_d.x < 0.0 || uv_d.x > 1.0 || uv_d.y < 0.0 || uv_d.y > 1.0) ? 0.0 : texture(albedo_tex, uv_d).a;
		float min_neighbor = min(min(a_l, a_r), min(a_u, a_d));
		float edge = 1.0 - smoothstep(0.15, 0.65, min_neighbor);
		em += tier_rim_color.rgb * tier_rim_amount * (edge * 0.75 + 0.12);
	}

	// Shadowstep / Shadow Cloak: semi-transparent dark silhouette fade
	if (shadowstep_amount > 0.001) {
		vec3 shadow_col = vec3(0.07, 0.06, 0.13);
		col = mix(col, shadow_col, shadowstep_amount * 0.82);
		out_alpha *= mix(1.0, 0.34, shadowstep_amount);
	}

	// Cultist Shade invisibility: flickering translucent ghostly shimmer
	if (invis_shimmer > 0.001) {
		float wave = 0.5 + 0.5 * sin(TIME * 14.0 + uv.y * 22.0);
		float flicker = 0.5 + 0.5 * sin(TIME * 27.0 + uv.x * 11.0);
		vec3 ghost_col = vec3(0.55, 0.74, 0.98);
		col = mix(col, mix(col, ghost_col, 0.55), invis_shimmer);
		em += ghost_col * invis_shimmer * (0.22 + 0.25 * wave);
		out_alpha *= mix(1.0, 0.14 + 0.18 * (wave * 0.6 + flicker * 0.4), invis_shimmer);
	}

	// Hit flash (bright warm white, no gore)
	if (flash_amount > 0.001) {
		col = mix(col, vec3(1.0, 0.96, 0.88), flash_amount);
		em += vec3(0.9, 0.85, 0.75) * flash_amount * 0.7;
	}

	// Procedural dark-fantasy death dissolve (0 = ash/ember, 1 = spectral vaporize, 2 = arcane core fracture)
	if (dissolve_amount > 0.001) {
		vec2 seed_off = vec2(dissolve_seed * 17.3, dissolve_seed * 9.7);
		float pattern;
		float edge_width;
		if (dissolve_style < 0.5) {
			// Style 0: Burning ash/ember erosion rising slightly from feet upward
			float n1 = _vnoise(uv * 7.5 + seed_off);
			float n2 = _vnoise(uv * 17.0 - seed_off * 0.6);
			float n = n1 * 0.68 + n2 * 0.32;
			pattern = n * 0.72 + (1.0 - uv.y) * 0.28;
			edge_width = 0.14;
		} else if (dissolve_style < 1.5) {
			// Style 1: Spectral upward wisp dissipation (vertical streaks rising away)
			vec2 wisp_uv = vec2(uv.x * 11.5, uv.y * 4.2 + dissolve_amount * 2.2) + seed_off;
			float n1 = _vnoise(wisp_uv);
			float n2 = _vnoise(uv * 15.0 + seed_off * 1.4);
			float n = n1 * 0.70 + n2 * 0.30;
			pattern = n * 0.58 + (1.0 - uv.y) * 0.42;
			edge_width = 0.18;
		} else {
			// Style 2: Arcane/Boss energy fracture bursting outward from core
			float n1 = _vnoise(uv * 9.5 + seed_off);
			float n2 = _vnoise(uv * 22.0 - seed_off);
			float n = n1 * 0.60 + n2 * 0.40;
			float radial = clamp(length(uv - vec2(0.5, 0.52)) * 1.35, 0.0, 1.0);
			pattern = n * 0.64 + radial * 0.36;
			edge_width = 0.19;
		}

		float thresh = dissolve_amount * 1.18 - 0.08;
		if (pattern < thresh) {
			discard;
		}

		float dist_to_edge = pattern - thresh;
		float edge_glow = 1.0 - smoothstep(0.0, edge_width, dist_to_edge);
		float hot_core = 1.0 - smoothstep(0.0, edge_width * 0.35, dist_to_edge);

		if (dissolve_style < 0.5) {
			// Char interior slightly as it turns to ash
			col = mix(col, col * vec3(0.45, 0.42, 0.46), dissolve_amount * 0.65);
		} else {
			// Spectral/arcane brightening as spirit unravels
			out_alpha *= mix(1.0, 0.55, dissolve_amount * dissolve_amount);
		}

		col = mix(col, dissolve_edge_color.rgb, edge_glow * 0.78);
		em += dissolve_edge_color.rgb * (edge_glow * 2.1 + hot_core * 1.4);
	}

	// Slight self-illumination so dark-fantasy sprites stay crisp under moody torchlight
	float self_illum = mix(0.22, 0.06, shadowstep_amount);
	em += col * self_illum;

	ALBEDO = col;
	EMISSION = em;
	ALPHA = clamp(out_alpha, 0.0, 1.0);
	ROUGHNESS = 0.85;
}
