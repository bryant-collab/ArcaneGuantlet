shader_type spatial;
render_mode blend_mix, cull_disabled, unshaded, depth_draw_never;

uniform float phase = 0.0;
uniform float armed : hint_range(0.0, 1.0) = 0.0;

mat2 rot2d(float a) {
	float c = cos(a);
	float s = sin(a);
	return mat2(vec2(c, -s), vec2(s, c));
}

// Equilateral triangle signed distance field (centered at origin, circumradius r)
float sd_equilateral_triangle(vec2 p, float r) {
	const float k = 1.7320508; // sqrt(3)
	p.x = abs(p.x) - r;
	p.y = p.y + r / k;
	if (p.x + k * p.y > 0.0) {
		p = vec2(p.x - k * p.y, -k * p.x - p.y) * 0.5;
	}
	p.x -= clamp(p.x, -2.0 * r, 0.0);
	return -length(p) * sign(p.y);
}

void fragment() {
	vec2 p = (UV - vec2(0.5)) * 2.0;
	float r = length(p);
	if (r > 1.0) {
		discard;
	}

	float spin_mult = mix(1.0, 4.8, armed);
	float t = TIME * spin_mult;

	// Soft dark arcane scorch aura backing so the bright sigil pops on any stone tile
	float base_aura = (1.0 - smoothstep(0.40, 0.98, r)) * 0.72;

	// Outer double magic circle ring
	float outer_ring = 1.0 - smoothstep(0.018, 0.048, abs(r - 0.80));
	float inner_ring = 1.0 - smoothstep(0.014, 0.036, abs(r - 0.62));

	// Rotating segmented arcane rune ticks between outer and inner rings
	vec2 p_outer = rot2d(t * 0.38 + phase) * p;
	float ang_outer = atan(p_outer.y, p_outer.x);
	float tick_band = smoothstep(0.64, 0.67, r) * (1.0 - smoothstep(0.75, 0.78, r));
	float ticks = step(0.18, sin(ang_outer * 12.0)) * step(-0.35, cos(ang_outer * 4.0 + 0.5)) * tick_band;

	// Counter-rotating inscribed hexagram (two overlapping equilateral triangles)
	vec2 p_star = rot2d(-t * 0.55 + phase) * p;
	float d_tri1 = abs(sd_equilateral_triangle(p_star, 0.52));
	float d_tri2 = abs(sd_equilateral_triangle(vec2(p_star.x, -p_star.y), 0.52));
	float hexagram = (1.0 - smoothstep(0.014, 0.040, min(d_tri1, d_tri2))) * step(r, 0.62);

	// Central pulsing arcane core diamond
	vec2 p_core = rot2d(t * 0.90) * p;
	float diamond = abs(p_core.x) + abs(p_core.y);
	float core_sigil = (1.0 - smoothstep(0.016, 0.044, abs(diamond - 0.22))) + (1.0 - smoothstep(0.0, 0.14, r)) * 0.85;

	// Expanding armed warning pulse wave
	float wave_r = fract(TIME * 3.4 + phase * 0.2);
	float armed_wave = armed * (1.0 - smoothstep(0.0, 0.08, abs(r - wave_r * 0.96))) * (1.0 - wave_r);

	float rune_mask = clamp(outer_ring + inner_ring * 0.85 + ticks * 0.90 + hexagram * 0.95 + core_sigil + armed_wave * 1.4, 0.0, 1.6);

	float idle_pulse = 0.84 + 0.18 * sin(TIME * 2.8 + phase);
	float armed_strobe = 0.5 + 0.5 * sin(TIME * 34.0);
	float energy = mix(idle_pulse * 1.55, 2.35 + armed_strobe * 1.65, armed);

	vec3 aura_col = mix(vec3(0.06, 0.03, 0.14), vec3(0.24, 0.06, 0.36), armed * armed_strobe);
	vec3 violet_glow = vec3(0.86, 0.28, 1.35);
	vec3 white_hot = vec3(2.10, 1.65, 2.40);
	vec3 rune_col = mix(violet_glow, white_hot, armed * (0.45 + 0.55 * armed_strobe)) * energy;

	vec3 col = mix(aura_col, rune_col, clamp(rune_mask, 0.0, 1.0));
	float alpha = clamp(max(base_aura, rune_mask * 0.95), 0.0, 1.0);
	if (alpha < 0.01) {
		discard;
	}

	ALBEDO = col;
	ALPHA = alpha;
}
