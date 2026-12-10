shader_type spatial;
render_mode blend_mix, unshaded, cull_disabled, depth_draw_never;

uniform vec4 smoke_color : source_color = vec4(0.14, 0.13, 0.14, 0.78);
uniform vec4 ember_color : source_color = vec4(0.45, 0.16, 0.04, 1.0);
uniform float ember_strength : hint_range(0.0, 1.0) = 0.35;
uniform float progress : hint_range(0.0, 1.0) = 0.0;
uniform float seed = 0.0;
uniform float spin = 0.0;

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
	float sx = length(MODEL_MATRIX[0].xyz);
	float sy = length(MODEL_MATRIX[1].xyz);
	float sz = length(MODEL_MATRIX[2].xyz);

	vec3 cam_right = normalize(INV_VIEW_MATRIX[0].xyz);
	vec3 cam_up = normalize(INV_VIEW_MATRIX[1].xyz);
	vec3 cam_fwd = normalize(INV_VIEW_MATRIX[2].xyz);

	if (abs(spin) > 0.0001) {
		float c = cos(spin);
		float s = sin(spin);
		vec3 r = cam_right * c + cam_up * s;
		vec3 u = -cam_right * s + cam_up * c;
		cam_right = r;
		cam_up = u;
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
	vec2 p = UV * 2.0 - 1.0;
	float r = length(p);
	if (r > 1.0) {
		discard;
	}

	vec2 seed_off = vec2(seed * 11.3, seed * 6.7);
	float n1 = _vnoise(UV * 3.4 + seed_off + vec2(0.0, -progress * 0.6));
	float n2 = _vnoise(UV * 7.2 - seed_off * 0.7);
	float n = n1 * 0.64 + n2 * 0.36;

	float radial = smoothstep(1.0, 0.18, r);
	float density = radial * (0.42 + n * 0.82);

	// Soft cloud erosion from outside in as smoke dissipates
	float erode = smoothstep(progress * 0.76, progress * 0.76 + 0.34, density);
	float fade = smoothstep(1.0, 0.15, progress);
	float alpha = clamp(erode * fade * smoke_color.a, 0.0, 1.0);
	if (alpha < 0.01) {
		discard;
	}

	// Subtle top-lit shading + cooling inner ember glow early in lifetime
	float top_shade = mix(0.72, 1.18, clamp(0.5 - p.y * 0.5 + n * 0.2, 0.0, 1.0));
	float heat = pow(1.0 - progress, 2.2) * ember_strength * exp(-r * r * 3.2);
	vec3 col = smoke_color.rgb * top_shade + ember_color.rgb * heat;

	ALBEDO = col;
	ALPHA = alpha;
}
