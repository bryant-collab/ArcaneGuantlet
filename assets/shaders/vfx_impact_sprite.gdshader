shader_type spatial;
render_mode blend_add, unshaded, cull_disabled, depth_draw_never;

// Mode 0: Crisp starburst impact flare (core + soft halo + sharp star spikes)
// Mode 1: Painterly glowing puff / arcane cloud (FBM noise eroding softly)
// Mode 2: Pinpoint glowing ember / spirit wisp (hot center + feathered bloom)
uniform float mode = 0.0;
uniform vec4 tint_color : source_color = vec4(1.0, 0.8, 0.4, 1.0);
uniform vec4 core_color : source_color = vec4(1.0, 0.98, 0.90, 1.0);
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
	// Full camera-facing billboard preserving node scale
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

	float alpha = 0.0;
	float hot = 0.0;

	if (mode < 0.5) {
		// Mode 0: Crisp starburst impact flare
		float core = exp(-r * r * 14.0);
		float halo = exp(-r * r * 4.2) * 0.55;

		// 4 sharp diagonal star rays + 4 subtle secondary rays
		float ang = atan(p.y, p.x) + seed * 1.7;
		float ray4 = pow(abs(cos(ang * 2.0)), 14.0);
		float ray8 = pow(abs(cos(ang * 4.0 + 0.4)), 18.0) * 0.45;
		float rays = (ray4 + ray8) * smoothstep(1.0, 0.08, r) * (1.0 - progress * 0.65);

		float fade = pow(1.0 - progress, 1.5);
		alpha = clamp((core + halo + rays * 0.85) * fade * tint_color.a, 0.0, 1.0);
		hot = clamp(core * 1.1 + rays * 0.55, 0.0, 1.0);
	} else if (mode < 1.5) {
		// Mode 1: Painterly FBM glowing puff / spectral mist
		vec2 seed_off = vec2(seed * 13.7, seed * 8.3);
		float n1 = _vnoise(UV * 3.8 + seed_off + vec2(0.0, -progress * 0.9));
		float n2 = _vnoise(UV * 8.2 - seed_off * 0.6 + vec2(progress * 0.7, 0.0));
		float n = n1 * 0.65 + n2 * 0.35;

		float radial = smoothstep(1.0, 0.15, r);
		float cloud = radial * (0.48 + n * 0.78);
		float erode = smoothstep(progress * 0.78, progress * 0.78 + 0.36, cloud);
		float fade = pow(1.0 - progress, 1.2);
		alpha = clamp(erode * radial * fade * 0.82 * tint_color.a, 0.0, 1.0);
		hot = clamp(exp(-r * r * 5.0) * (1.0 - progress) * 0.65, 0.0, 1.0);
	} else {
		// Mode 2: Pinpoint glowing ember / ethereal wisp
		float core = exp(-r * r * 22.0);
		float bloom = exp(-r * r * 4.8) * 0.62;
		float fade = pow(1.0 - progress, 1.35);
		alpha = clamp((core + bloom) * fade * tint_color.a, 0.0, 1.0);
		hot = clamp(core * 1.25, 0.0, 1.0);
	}

	if (alpha < 0.008) {
		discard;
	}

	vec3 col = mix(tint_color.rgb, core_color.rgb, hot);
	ALBEDO = col * (1.1 + hot * 0.95);
	ALPHA = alpha;
}
