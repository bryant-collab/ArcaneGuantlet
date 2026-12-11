shader_type spatial;
render_mode blend_mix, cull_disabled, unshaded, depth_draw_never;

uniform float phase = 0.0;

float hash2(vec2 p) {
	return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453123);
}

float noise2(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	float a = hash2(i);
	float b = hash2(i + vec2(1.0, 0.0));
	float c = hash2(i + vec2(0.0, 1.0));
	float d = hash2(i + vec2(1.0, 1.0));
	return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
}

float fbm(vec2 p) {
	float v = 0.0;
	float a = 0.5;
	for (int i = 0; i < 3; i++) {
		v += a * noise2(p);
		p = p * 2.04 + vec2(9.1, 14.3);
		a *= 0.5;
	}
	return v;
}

void fragment() {
	vec2 p = (UV - vec2(0.5)) * 2.0;
	float r = length(p);
	float angle = atan(p.y, p.x);

	// Irregular scattered funeral-ash bed silhouette
	float edge_n = fbm(vec2(angle * 2.2 + phase, r * 2.4)) * 0.30 + noise2(p * 4.2 + phase) * 0.14;
	float organic_r = r - edge_n * 0.40;

	float ash_mask = 1.0 - smoothstep(0.42, 0.90, organic_r);
	if (ash_mask < 0.01) {
		discard;
	}

	// Mottled pale ash & charred bone-dust ground bed
	float ash_tex = fbm(p * 5.2 + vec2(phase, -phase));
	vec3 ash_dark = vec3(0.08, 0.10, 0.13);
	vec3 ash_pale = vec3(0.24, 0.26, 0.30);
	vec3 col = mix(ash_dark, ash_pale, ash_tex);

	// Slow swirling ghostly cyan soul-mist seeping out from beneath the bones
	float t = TIME * 0.45 + phase;
	float swirl_ang = angle + r * 2.4 - t * 0.65;
	vec2 mist_uv = vec2(cos(swirl_ang), sin(swirl_ang)) * r * 2.5 + vec2(t * 0.25, -t * 0.18);
	float mist_n = fbm(mist_uv);
	float mist_mask = smoothstep(0.42, 0.76, mist_n) * (1.0 - smoothstep(0.10, 0.86, organic_r));
	float core_wisp = (1.0 - smoothstep(0.0, 0.56, r)) * 0.62;

	float eerie_pulse = 0.76 + 0.24 * sin(TIME * 2.1 + phase);
	vec3 soul_cyan = vec3(0.22, 1.05, 1.42) * eerie_pulse;

	col = mix(col, soul_cyan, clamp(mist_mask * 0.74 + core_wisp * 0.45, 0.0, 0.85));

	ALBEDO = col;
	ALPHA = clamp(ash_mask * 0.86, 0.0, 1.0);
}
