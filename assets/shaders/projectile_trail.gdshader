shader_type spatial;
render_mode blend_add, cull_disabled, unshaded, depth_draw_never;

uniform vec4 head_color : source_color = vec4(1.0, 0.88, 0.45, 0.95);
uniform vec4 tail_color : source_color = vec4(1.0, 0.32, 0.06, 0.0);
uniform float intensity : hint_range(0.2, 5.0) = 1.8;
uniform float scroll_speed : hint_range(0.0, 14.0) = 6.0;
uniform float streak_freq : hint_range(1.0, 20.0) = 6.0;

void fragment() {
	// UV.x = 0 at projectile head, 1 at oldest trail tail
	// UV.y = 0..1 across ribbon width
	float along = clamp(UV.x, 0.0, 1.0);
	float across = abs(UV.y - 0.5) * 2.0;

	// Taper ribbon width toward the tail and feather the cross-section softly
	float width_taper = mix(1.0, 0.18, along);
	float edge_mask = 1.0 - smoothstep(width_taper * 0.25, width_taper, across);

	// Smooth lengthwise fade from bright head to invisible tail
	float length_fade = pow(1.0 - along, 1.55);

	// Fast scrolling wispy energy streaks
	float wisp1 = 0.5 + 0.5 * sin(along * streak_freq * 3.14159 - TIME * scroll_speed + across * 4.0);
	float wisp2 = 0.5 + 0.5 * sin(along * streak_freq * 6.28318 - TIME * scroll_speed * 1.45 - across * 5.0);
	float streak = mix(0.68, 1.18, wisp1 * 0.65 + wisp2 * 0.35);

	vec3 col = mix(head_color.rgb, tail_color.rgb, pow(along, 0.72));
	float alpha = edge_mask * length_fade * head_color.a * streak;

	ALBEDO = col * intensity;
	ALPHA = clamp(alpha, 0.0, 1.0);
}
