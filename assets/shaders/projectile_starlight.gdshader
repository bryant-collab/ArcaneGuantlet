shader_type spatial;
render_mode blend_mix, cull_disabled, unshaded;

uniform vec4 core_color : source_color = vec4(0.95, 1.0, 1.0, 1.0);
uniform vec4 mid_color : source_color = vec4(0.32, 0.96, 0.94, 1.0);
uniform vec4 edge_color : source_color = vec4(0.10, 0.48, 0.78, 1.0);
uniform float emission_strength : hint_range(0.5, 6.0) = 2.4;
uniform float scroll_speed : hint_range(0.0, 14.0) = 7.5;
uniform float shimmer_freq : hint_range(1.0, 18.0) = 9.0;
uniform float base_alpha : hint_range(0.0, 1.0) = 1.0;
uniform float tail_fade : hint_range(0.0, 1.0) = 0.0;
uniform float fresnel_power : hint_range(0.5, 4.0) = 1.8;
uniform float additive_rim : hint_range(0.0, 2.0) = 0.65;

varying vec3 local_pos;

void vertex() {
	local_pos = VERTEX;
}

void fragment() {
	float ndotv = clamp(abs(dot(normalize(NORMAL), normalize(VIEW))), 0.0, 1.0);
	float fresnel = pow(1.0 - ndotv, fresnel_power);

	// Dual counter-scrolling celestial starlight shimmer bands along flight axis (+X)
	float wave1 = 0.5 + 0.5 * sin(local_pos.x * shimmer_freq - TIME * scroll_speed + local_pos.y * 5.0);
	float wave2 = 0.5 + 0.5 * sin(local_pos.x * shimmer_freq * 1.85 - TIME * scroll_speed * 1.45 - local_pos.z * 6.5);
	float sparkle = pow(wave1 * 0.55 + wave2 * 0.45, 1.6);

	// White-hot crystalline lunar core -> moonlight cyan mid -> deep twilight-teal rim
	float core_weight = clamp(ndotv * 0.75 + sparkle * 0.35 - fresnel * 0.25, 0.0, 1.0);
	vec3 col = mix(edge_color.rgb, mid_color.rgb, smoothstep(0.12, 0.55, core_weight));
	col = mix(col, core_color.rgb, smoothstep(0.52, 0.90, core_weight));
	col += core_color.rgb * (sparkle * 0.32 + fresnel * additive_rim * 0.35);

	float alpha = base_alpha;
	if (tail_fade > 0.001) {
		// Cylinder UV.y runs 0..1 from head (top) to trailing tip (bottom)
		float tip_mask = smoothstep(0.0, 0.88, 1.0 - UV.y);
		float wispy = mix(0.55, 1.15, sparkle);
		alpha *= mix(1.0, tip_mask * wispy, tail_fade);
		if (alpha < 0.03) {
			discard;
		}
	}

	ALBEDO = col * emission_strength;
	ALPHA = clamp(alpha, 0.0, 1.0);
}
