shader_type spatial;
render_mode blend_add, unshaded, cull_disabled, depth_draw_never;

uniform vec4 ring_color : source_color = vec4(1.0, 0.65, 0.22, 1.0);
uniform vec4 core_color : source_color = vec4(1.0, 0.97, 0.86, 1.0);
uniform float progress : hint_range(0.0, 1.0) = 0.0;
uniform float ring_thickness : hint_range(0.02, 0.45) = 0.14;
uniform float noise_strength : hint_range(0.0, 1.0) = 0.45;
uniform float seed = 0.0;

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

void fragment() {
	vec2 p = UV * 2.0 - 1.0;
	float r = length(p);
	if (r > 1.0) {
		discard;
	}

	// Polar angle mapped smoothly without a seam using unit circle coords
	vec2 dir = r > 0.0001 ? p / r : vec2(1.0, 0.0);
	float n1 = _vnoise(dir * 4.5 + vec2(seed * 7.3, progress * 3.0));
	float n2 = _vnoise(dir * 10.5 - vec2(progress * 4.5, seed * 5.1));
	float angular_noise = n1 * 0.65 + n2 * 0.35;

	// Subtle organic ripple on the expanding wave radius
	float radius_offset = (angular_noise - 0.5) * 0.09 * noise_strength;
	float r_eff = r + radius_offset;

	// Outer crest sits near r = 0.90; ring thins gracefully as it expands
	float outer_edge = 0.92;
	float thickness = ring_thickness * mix(1.15, 0.38, progress);

	// Crisp outer leading edge, soft feathered inner trailing tail
	float outer_mask = 1.0 - smoothstep(outer_edge - 0.035, outer_edge + 0.025, r_eff);
	float inner_mask = smoothstep(outer_edge - thickness * 1.9, outer_edge - thickness * 0.25, r_eff);
	float ring_band = outer_mask * inner_mask;

	// Bright razor-thin leading crest
	float crest = exp(-pow((r_eff - (outer_edge - 0.025)) / max(0.018, thickness * 0.28), 2.0)) * outer_mask;

	// Break apart organically into wispy arcs near the end of lifetime
	float breakup = smoothstep(progress * 0.85 - 0.12, progress * 0.85 + 0.32, angular_noise * 0.85 + 0.22);
	float fade = pow(1.0 - progress, 1.35) * mix(1.0, breakup, noise_strength * 0.85);

	float alpha = clamp((ring_band * 0.72 + crest * 0.95) * fade * ring_color.a, 0.0, 1.0);
	if (alpha < 0.008) {
		discard;
	}

	vec3 col = mix(ring_color.rgb, core_color.rgb, clamp(crest * 0.85 * (1.0 - progress * 0.5), 0.0, 1.0));
	ALBEDO = col * (1.15 + crest * 0.9);
	ALPHA = alpha;
}
