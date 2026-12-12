shader_type spatial;
render_mode blend_mix, cull_disabled, unshaded, depth_draw_never;

uniform vec3 aura_color : source_color = vec3(0.42, 0.98, 0.94);
uniform float sanctuary_boost : hint_range(0.0, 1.0) = 0.0;

void fragment() {
	vec2 p = (UV - vec2(0.5)) * 2.0;
	float r = length(p);
	if (r > 1.0) {
		discard;
	}

	float ang = atan(p.y, p.x);
	float breathe = 0.86 + 0.14 * sin(TIME * 1.8);

	// Faint moonlight-cyan outer boundary marking the exact Fae Aura radius.
	float outer_ring = (1.0 - smoothstep(0.012, 0.036, abs(r - 0.975))) * step(r, 1.0);
	float rim_shimmer = 0.76 + 0.24 * sin(ang * 8.0 - TIME * 0.65) * cos(ang * 3.0 + TIME * 0.40);

	// Delicate rotating lunar filigree just inside the outer edge.
	float inner_filigree = (1.0 - smoothstep(0.008, 0.022, abs(r - 0.915)))
		* (0.40 + 0.60 * smoothstep(-0.2, 0.65, sin(ang * 12.0 + TIME * 0.45)));

	// Ultra-soft translucent interior mist so floor tiles and hazards remain clearly readable.
	float edge_mist = smoothstep(0.48, 0.975, r) * (1.0 - smoothstep(0.975, 1.0, r)) * 0.085;
	float inner_wash = (1.0 - smoothstep(0.0, 0.975, r)) * 0.024;

	float alpha = (outer_ring * 0.28 * rim_shimmer + inner_filigree * 0.11 + edge_mist + inner_wash) * breathe;
	alpha *= mix(1.0, 1.55, sanctuary_boost);
	if (alpha < 0.005) {
		discard;
	}

	vec3 col = mix(aura_color, vec3(0.80, 1.00, 0.99), clamp(outer_ring * 0.35 + sanctuary_boost * 0.25, 0.0, 1.0));
	ALBEDO = col;
	ALPHA = clamp(alpha, 0.0, 0.55);
}
