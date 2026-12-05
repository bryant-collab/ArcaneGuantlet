shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_disabled, diffuse_burley, specular_schlick_ggx;

uniform sampler2D albedo_tex : source_color, filter_linear_mipmap, repeat_disable;
uniform vec4 tint_color : source_color = vec4(1.0, 1.0, 1.0, 1.0);
uniform float flash_amount : hint_range(0.0, 1.0) = 0.0;
uniform float petrify_amount : hint_range(0.0, 1.0) = 0.0;
uniform float venom_amount : hint_range(0.0, 1.0) = 0.0;
uniform float bloodrage_amount : hint_range(0.0, 1.0) = 0.0;
uniform float flip_h = 0.0;

void vertex() {
	// Y-axis billboard so 2D cutouts face the angled camera without tipping flat
	vec3 cam_right = normalize(vec3(INV_VIEW_MATRIX[0].x, 0.0, INV_VIEW_MATRIX[0].z));
	vec3 cam_up = vec3(0.0, 1.0, 0.0);
	vec3 cam_fwd = cross(cam_right, cam_up);

	// Preserve node local scale (used for squash-and-stretch procedural animation)
	float sx = length(MODEL_MATRIX[0].xyz);
	float sy = length(MODEL_MATRIX[1].xyz);
	float sz = length(MODEL_MATRIX[2].xyz);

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

	// Petrify: stone-grey desaturation + slight rocky contrast
	if (petrify_amount > 0.001) {
		float gray = dot(col, vec3(0.299, 0.587, 0.114));
		vec3 stone = vec3(gray * 0.78 + 0.10, gray * 0.80 + 0.11, gray * 0.84 + 0.13);
		col = mix(col, stone, petrify_amount);
	}

	// Venom Blades: eerie sickly green tint
	if (venom_amount > 0.001) {
		vec3 venom_col = mix(col, col * vec3(0.55, 1.35, 0.45) + vec3(0.02, 0.10, 0.02), venom_amount);
		col = venom_col;
	}

	// Bloodrage: fiery crimson aura pulse
	vec3 em = vec3(0.0);
	if (bloodrage_amount > 0.001) {
		float pulse = 0.65 + 0.35 * sin(TIME * 9.0);
		col = mix(col, col * vec3(1.25, 0.72, 0.65), bloodrage_amount * 0.55);
		em += vec3(0.85, 0.12, 0.05) * bloodrage_amount * pulse * 0.55;
	}

	// Hit flash (bright warm white, no gore)
	if (flash_amount > 0.001) {
		col = mix(col, vec3(1.0, 0.96, 0.88), flash_amount);
		em += vec3(0.9, 0.85, 0.75) * flash_amount * 0.7;
	}

	// Slight self-illumination so dark-fantasy sprites stay crisp under moody torchlight
	em += col * 0.22;

	ALBEDO = col;
	EMISSION = em;
	ROUGHNESS = 0.85;
}
