shader_type canvas_item;

uniform float fill_ratio : hint_range(0.0, 1.0) = 1.0;
uniform vec4 liquid_color : source_color = vec4(0.84, 0.14, 0.18, 1.0);
uniform vec4 liquid_deep_color : source_color = vec4(0.28, 0.03, 0.06, 1.0);
uniform vec4 liquid_highlight_color : source_color = vec4(1.0, 0.54, 0.48, 1.0);
uniform vec4 bezel_color : source_color = vec4(0.70, 0.54, 0.25, 1.0);
uniform vec4 warning_color : source_color = vec4(1.0, 0.26, 0.16, 1.0);
uniform float warning_pulse : hint_range(0.0, 1.0) = 0.0;
uniform float time_offset = 0.0;
uniform float is_inactive : hint_range(0.0, 1.0) = 0.0;

void fragment() {
	vec2 p = (UV - vec2(0.5)) * 2.0;
	float r = length(p);

	if (r > 1.0) {
		discard;
	}

	float t = TIME + time_offset;

	// Outer anti-aliased edge
	float outer_alpha = 1.0 - smoothstep(0.965, 1.0, r);

	// Metallic antique-gold bezel ring (0.865 .. 0.975)
	float inner_radius = 0.865;
	float bezel_mask = smoothstep(inner_radius - 0.015, inner_radius + 0.01, r);

	// Bevel lighting across the bezel (top-left lit, bottom-right shaded)
	float bezel_angle_light = clamp(dot(normalize(p + vec2(0.0001)), normalize(vec2(-0.65, -0.75))) * 0.5 + 0.5, 0.0, 1.0);
	float bezel_ridge = 1.0 - abs((r - 0.92) / 0.055);
	bezel_ridge = clamp(bezel_ridge, 0.0, 1.0);

	vec3 bezel_base = mix(bezel_color.rgb * 0.42, bezel_color.rgb * 1.25, bezel_angle_light);
	bezel_base += bezel_ridge * 0.22 * vec3(1.0, 0.92, 0.72);
	// Dark recessed groove right where glass meets metal
	float groove = 1.0 - smoothstep(inner_radius - 0.01, inner_radius + 0.028, r);
	bezel_base *= mix(1.0, 0.45, groove * bezel_mask);

	// Warning glow on bezel when low HP
	bezel_base = mix(bezel_base, warning_color.rgb * 1.25, warning_pulse * 0.65);

	// Normalized sphere coordinates inside the glass
	vec2 np = p / inner_radius;
	float nr_sq = dot(np, np);
	float z = sqrt(max(0.0, 1.0 - nr_sq));

	// Dark smoked-glass interior for the empty portion of the orb
	vec3 empty_glass = mix(vec3(0.04, 0.035, 0.055), vec3(0.11, 0.095, 0.14), z * 0.85);
	empty_glass += vec3(0.04, 0.035, 0.05) * pow(1.0 - z, 2.2);

	// Height from bottom of sphere: 0.0 at bottom (np.y = +1), 1.0 at top (np.y = -1)
	float height_from_bottom = clamp(0.5 - np.y * 0.5, 0.0, 1.0);

	// Animated liquid surface meniscus wave
	float wave_amp = smoothstep(0.0, 0.07, fill_ratio) * smoothstep(1.0, 0.93, fill_ratio);
	float wave = (sin(np.x * 4.8 + t * 2.5) * 0.022
		+ sin(np.x * 9.2 - t * 3.4) * 0.010
		+ cos(np.x * 3.1 + t * 1.4) * 0.008) * wave_amp;
	float surface_h = clamp(fill_ratio + wave, 0.0, 1.02);

	float liquid_mask = 1.0 - smoothstep(surface_h - 0.022, surface_h + 0.014, height_from_bottom);
	liquid_mask *= step(0.001, fill_ratio);

	// Internal swirling caustic / energy currents inside the crystal orb
	float swirl1 = sin(np.x * 4.2 + np.y * 3.1 - t * 1.6) * 0.5 + 0.5;
	float swirl2 = sin(np.x * 7.0 - np.y * 5.2 + t * 2.1) * 0.5 + 0.5;
	float swirl = swirl1 * 0.6 + swirl2 * 0.4;

	// Subtle rising energy motes
	float bubble_x = sin(np.x * 16.0 + t * 0.7) * 0.5 + 0.5;
	float bubble_y = sin(np.y * 14.0 + t * 2.8) * 0.5 + 0.5;
	float bubbles = pow(bubble_x * bubble_y, 7.0) * 0.45;

	// Core liquid gradient (deeper near bottom & rim, brighter near center & surface)
	float depth_grad = clamp(height_from_bottom * 0.65 + z * 0.55, 0.0, 1.0);
	vec3 liq = mix(liquid_deep_color.rgb, liquid_color.rgb, depth_grad);
	liq = mix(liq, liquid_highlight_color.rgb, swirl * 0.24 * z + bubbles);

	// Bright glowing liquid meniscus crest at the top of the fill
	float meniscus_dist = abs(height_from_bottom - surface_h);
	float meniscus = (1.0 - smoothstep(0.0, 0.055, meniscus_dist)) * wave_amp;
	liq = mix(liq, liquid_highlight_color.rgb * 1.25, meniscus * 0.75);

	// Spherical volumetric shading on liquid
	float sphere_diffuse = clamp(dot(normalize(vec3(np.x, np.y, z + 0.001)), normalize(vec3(-0.35, -0.45, 0.82))), 0.0, 1.0);
	liq *= (0.58 + 0.48 * z + 0.22 * sphere_diffuse);

	// Urgent pulse inside liquid when low health
	liq = mix(liq, warning_color.rgb * 1.35, warning_pulse * 0.45);

	vec3 interior = mix(empty_glass, liq, liquid_mask);

	// Subtle Fresnel rim glow inside the glass
	float fresnel = pow(1.0 - z, 2.8);
	vec3 rim_tint = mix(liquid_highlight_color.rgb, warning_color.rgb, warning_pulse);
	interior += rim_tint * fresnel * (0.20 + 0.26 * liquid_mask + 0.35 * warning_pulse);

	// Crisp curved specular crystal highlight (top-left)
	vec2 spec_uv = np - vec2(-0.34, -0.38);
	float spec_main = exp(-dot(spec_uv * vec2(1.45, 2.2), spec_uv * vec2(1.45, 2.2)) * 5.2);
	vec2 spec_dot_uv = np - vec2(-0.10, -0.58);
	float spec_dot = exp(-dot(spec_dot_uv, spec_dot_uv) * 28.0);
	// Secondary soft caustic reflection (bottom-right)
	vec2 spec_bot_uv = np - vec2(0.32, 0.38);
	float spec_bot = exp(-dot(spec_bot_uv, spec_bot_uv) * 7.5) * 0.22;

	interior += vec3(1.0, 0.98, 0.96) * (spec_main * 0.52 + spec_dot * 0.42);
	interior += mix(vec3(0.85, 0.90, 1.0), liquid_highlight_color.rgb, liquid_mask) * spec_bot;

	// Desaturate when hero is fallen/inactive
	if (is_inactive > 0.001) {
		float gray = dot(interior, vec3(0.299, 0.587, 0.114));
		interior = mix(interior, vec3(gray) * 0.55, is_inactive);
	}

	vec3 final_rgb = mix(interior, bezel_base, bezel_mask);

	// Soft drop shadow along very outer pixel edge
	float edge_shadow = smoothstep(0.955, 0.995, r);
	final_rgb *= mix(1.0, 0.25, edge_shadow);

	COLOR = vec4(final_rgb, outer_alpha);
}
