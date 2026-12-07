shader_type spatial;
render_mode blend_mix, cull_disabled, unshaded, depth_draw_never;

uniform float ember_heat : hint_range(0.0, 1.0) = 1.0;
uniform float fade_alpha : hint_range(0.0, 1.0) = 1.0;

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

void fragment() {
	vec2 centered = (UV - vec2(0.5)) * 2.0;
	float r = length(centered);
	float angle = atan(centered.y, centered.x);

	// Ragged radial blast rays + soot noise
	float ray_noise = noise2(vec2(angle * 4.5, r * 3.0)) * 0.28 + noise2(centered * 5.0) * 0.16;
	float blast_radius = r - ray_noise * 0.35;

	float soot_mask = (1.0 - smoothstep(0.32, 0.96, blast_radius)) * 0.84;
	float cracks = smoothstep(0.52, 0.85, noise2(centered * 7.5)) * (1.0 - smoothstep(0.08, 0.68, r));

	vec3 soot_col = vec3(0.05, 0.04, 0.04);
	vec3 ember_col = vec3(1.45, 0.48, 0.08);
	vec3 col = mix(soot_col, ember_col, clamp(cracks * ember_heat * 1.4, 0.0, 1.0));

	float alpha = soot_mask * fade_alpha;
	if (alpha < 0.01) {
		discard;
	}

	ALBEDO = col;
	ALPHA = clamp(alpha, 0.0, 1.0);
}
