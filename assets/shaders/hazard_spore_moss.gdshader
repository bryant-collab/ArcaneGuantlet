shader_type spatial;
render_mode blend_mix, cull_disabled, unshaded, depth_draw_never;

uniform float phase = 0.0;
uniform float pulse_intensity : hint_range(0.0, 2.0) = 1.0;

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
		p = p * 2.08 + vec2(13.7, 7.3);
		a *= 0.5;
	}
	return v;
}

void fragment() {
	vec2 p = (UV - vec2(0.5)) * 2.0;
	float r = length(p);
	float angle = atan(p.y, p.x);

	// Organic irregular mossy splotch silhouette
	float edge_noise = fbm(vec2(angle * 2.4 + phase, r * 2.5)) * 0.34 + noise2(p * 3.8 + phase) * 0.14;
	float organic_r = r - edge_noise * 0.42;

	float moss_mask = 1.0 - smoothstep(0.44, 0.90, organic_r);
	if (moss_mask < 0.01) {
		discard;
	}

	// Damp mottled moss base colors
	float mottle = fbm(p * 4.5 + vec2(phase * 1.7, -phase * 0.9));
	vec3 moss_dark = vec3(0.04, 0.11, 0.09);
	vec3 moss_mid = vec3(0.08, 0.22, 0.18);
	vec3 col = mix(moss_dark, moss_mid, mottle);

	// Glowing bioluminescent mycelial veins radiating from the mushroom cluster
	float vein_warp = fbm(p * 4.2 + vec2(TIME * 0.12, -TIME * 0.08)) * 0.65;
	float spoke = abs(sin((angle + vein_warp) * 4.0 + phase));
	float veins = smoothstep(0.90, 0.99, spoke) * (1.0 - smoothstep(0.10, 0.80, organic_r));

	// Tiny bioluminescent spore speckles across the damp moss
	float speckles = smoothstep(0.76, 0.90, noise2(p * 11.0 + vec2(phase, -phase))) * (1.0 - smoothstep(0.15, 0.78, organic_r));

	float breath = 0.72 + 0.28 * sin(TIME * 2.4 + phase + r * 3.5);
	vec3 glow_teal = vec3(0.18, 1.35, 1.05) * breath * pulse_intensity;
	vec3 inner_halo = vec3(0.08, 0.55, 0.45) * (1.0 - smoothstep(0.0, 0.58, r)) * breath;

	col += inner_halo * 0.55;
	col = mix(col, glow_teal, clamp(veins * 0.85 + speckles * 0.70, 0.0, 1.0));

	ALBEDO = col;
	ALPHA = clamp(moss_mask * 0.90, 0.0, 1.0);
}
