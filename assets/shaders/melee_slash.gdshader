shader_type spatial;
render_mode blend_add, cull_disabled, unshaded, depth_draw_never;

uniform vec4 edge_color : source_color = vec4(1.0, 0.96, 0.80, 1.0);
uniform vec4 mid_color : source_color = vec4(1.0, 0.42, 0.14, 1.0);
uniform vec4 tail_color : source_color = vec4(0.65, 0.08, 0.04, 0.0);
uniform float swing_progress : hint_range(0.0, 1.0) = 0.35;
uniform float intensity : hint_range(0.5, 5.0) = 2.1;
uniform float streak_freq : hint_range(1.0, 24.0) = 10.0;
uniform float edge_sharpness : hint_range(0.05, 0.6) = 0.22;
uniform float flip_sweep : hint_range(0.0, 1.0) = 0.0;
uniform float thrust_mode : hint_range(0.0, 1.0) = 0.0;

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
	// UV.x = along sweep (0..1), UV.y = inner (0) to outer cutting rim (1)
	float u = mix(UV.x, 1.0 - UV.x, step(0.5, flip_sweep));
	float v = clamp(UV.y, 0.0, 1.0);

	float n1 = noise2(vec2(u * streak_freq - swing_progress * 3.5, v * 5.0));
	float n2 = noise2(vec2(u * streak_freq * 2.1 - swing_progress * 6.0, v * 11.0));
	float streak = n1 * 0.65 + n2 * 0.35;

	float mask = 0.0;
	float hot_tip = 0.0;

	if (thrust_mode < 0.5) {
		// Sweeping arc slash: leading head whips from u=0 to u=1.15 while tail dissolves behind
		float head = clamp(swing_progress * 1.45 + 0.12, 0.0, 1.35);
		float tail_start = max(0.0, swing_progress * 1.15 - 0.55);

		float ahead_cut = 1.0 - smoothstep(head - 0.12, head + 0.04, u);
		float behind_fade = smoothstep(tail_start - 0.12, tail_start + 0.38, u);
		float along_taper = sin(clamp(u, 0.0, 1.0) * 3.14159265);

		// Radial profile: sharp bright outer rim, wispy streaked inner trail
		float outer_rim = smoothstep(1.0 - edge_sharpness, 0.98, v);
		float inner_fade = smoothstep(0.02, 0.55, v);
		float dissolve = smoothstep(swing_progress * 0.65, swing_progress * 0.65 + 0.35, streak + outer_rim * 0.55);

		mask = ahead_cut * behind_fade * along_taper * inner_fade * dissolve;
		hot_tip = outer_rim * smoothstep(head - 0.32, head, u) * ahead_cut;
	} else {
		// Forward lance / staff jab thrust: bright energy spear darts out along UV.x (0=base, 1=tip)
		float tip_pos = clamp(swing_progress * 1.65 + 0.15, 0.0, 1.25);
		float ahead_cut = 1.0 - smoothstep(tip_pos - 0.15, tip_pos + 0.05, u);
		float core_profile = 1.0 - abs(v - 0.5) * 2.0;
		float radial = smoothstep(0.0, 0.55, core_profile);
		float length_fade = smoothstep(0.0, 0.30, u) * (1.0 - smoothstep(0.88, 1.0, u));
		float dissolve = smoothstep(swing_progress * 0.55, swing_progress * 0.55 + 0.35, streak + core_profile * 0.45);

		mask = ahead_cut * radial * length_fade * dissolve;
		hot_tip = smoothstep(0.45, 0.95, core_profile) * smoothstep(tip_pos - 0.35, tip_pos, u) * ahead_cut;
	}

	float global_fade = (1.0 - swing_progress * 0.85) * smoothstep(0.0, 0.08, swing_progress + 0.02);
	float color_mix = clamp(v * 0.85 + streak * 0.25, 0.0, 1.0);
	vec3 col = mix(tail_color.rgb, mid_color.rgb, smoothstep(0.12, 0.62, color_mix));
	col = mix(col, edge_color.rgb, clamp(smoothstep(0.68, 0.96, color_mix) + hot_tip * 0.85, 0.0, 1.0));

	float alpha = clamp(mask * global_fade * (0.78 + 0.45 * streak), 0.0, 1.0);

	ALBEDO = col * intensity;
	ALPHA = alpha;
}
