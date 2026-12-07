shader_type spatial;
render_mode blend_mix, cull_back;

uniform vec4 rock_dark : source_color = vec4(0.18, 0.19, 0.22, 1.0);
uniform vec4 rock_mid : source_color = vec4(0.36, 0.38, 0.41, 1.0);
uniform vec4 rock_light : source_color = vec4(0.56, 0.57, 0.59, 1.0);
uniform vec4 vein_color : source_color = vec4(0.32, 0.72, 1.0, 1.0);
uniform float vein_emission : hint_range(0.0, 5.0) = 2.4;
uniform float vein_width : hint_range(0.01, 0.18) = 0.055;
uniform float rock_scale : hint_range(1.0, 16.0) = 5.5;
uniform float pulse_speed : hint_range(0.0, 10.0) = 4.2;

float hash3(vec3 p) {
	p = fract(p * 0.3183099 + vec3(0.1, 0.2, 0.3));
	p *= 17.0;
	return fract(p.x * p.y * p.z * (p.x + p.y + p.z));
}

float value_noise(vec3 x) {
	vec3 i = floor(x);
	vec3 f = fract(x);
	f = f * f * (3.0 - 2.0 * f);

	float n000 = hash3(i + vec3(0.0, 0.0, 0.0));
	float n100 = hash3(i + vec3(1.0, 0.0, 0.0));
	float n010 = hash3(i + vec3(0.0, 1.0, 0.0));
	float n110 = hash3(i + vec3(1.0, 1.0, 0.0));
	float n001 = hash3(i + vec3(0.0, 0.0, 1.0));
	float n101 = hash3(i + vec3(1.0, 0.0, 1.0));
	float n011 = hash3(i + vec3(0.0, 1.0, 1.0));
	float n111 = hash3(i + vec3(1.0, 1.0, 1.0));

	float nx00 = mix(n000, n100, f.x);
	float nx10 = mix(n010, n110, f.x);
	float nx01 = mix(n001, n101, f.x);
	float nx11 = mix(n011, n111, f.x);

	float nxy0 = mix(nx00, nx10, f.y);
	float nxy1 = mix(nx01, nx11, f.y);

	return mix(nxy0, nxy1, f.z);
}

float fbm(vec3 p) {
	float v = 0.0;
	float amp = 0.55;
	for (int i = 0; i < 3; i++) {
		v += amp * value_noise(p);
		p = p * 2.12 + vec3(1.9, -2.1, 1.3);
		amp *= 0.5;
	}
	return v;
}

varying vec3 local_pos;
varying vec3 local_normal;

void vertex() {
	local_pos = VERTEX;
	local_normal = NORMAL;
}

void fragment() {
	vec3 p = local_pos * rock_scale;

	// Layered granite mottling and high-frequency mineral grain
	float macro_stone = fbm(p);
	float fine_grain = value_noise(p * 4.4 + vec3(3.1, -1.7, 2.5));
	float crevice = fbm(p * 1.65 + vec3(-4.2, 2.8, 1.1));

	// Mix dark slate, weathered granite, and chipped light stone ridges
	vec3 stone = mix(rock_dark.rgb, rock_mid.rgb, smoothstep(0.24, 0.68, macro_stone));
	stone = mix(stone, rock_light.rgb, smoothstep(0.60, 0.92, macro_stone * 0.7 + fine_grain * 0.45));
	stone *= mix(0.80, 1.14, fine_grain);

	// Crisp facet-edge catchlight so chiseled rock planes read clearly from top-down camera
	vec3 n_view = normalize(NORMAL);
	vec3 v_view = normalize(VIEW);
	float ndotv = clamp(abs(dot(n_view, v_view)), 0.0, 1.0);
	float rim = pow(1.0 - ndotv, 2.4);
	float top_light = clamp(dot(normalize(local_normal), normalize(vec3(0.25, 0.90, 0.35))) * 0.5 + 0.5, 0.0, 1.0);
	stone *= mix(0.76, 1.16, top_light);

	// Narrow glowing arcane-blue fissure veins carved deep inside rock cracks
	float crack_dist = abs(crevice - 0.50);
	float vein_mask = 1.0 - smoothstep(vein_width * 0.25, vein_width, crack_dist);
	// Break veins into natural fractured segments rather than uniform stripes
	float vein_break = smoothstep(0.32, 0.72, value_noise(p * 1.45 + vec3(7.3, 1.2, -3.4)));
	vein_mask *= vein_break;

	// Darken the stone immediately bordering the fissure for chiseled depth
	float crack_lip = (1.0 - smoothstep(vein_width, vein_width * 2.6, crack_dist)) * vein_break;
	stone *= mix(1.0, 0.48, crack_lip * (1.0 - vein_mask));

	float pulse = 0.82 + 0.18 * sin(TIME * pulse_speed + local_pos.x * 7.0 + local_pos.y * 5.0);
	vec3 vein_glow = vein_color.rgb * vein_emission * vein_mask * pulse;

	// Subtle cool stone readability floor so the rock never disappears in dark dungeon halls
	vec3 ambient_floor = stone * 0.24 + vec3(0.10, 0.16, 0.26) * rim * 0.35;

	ALBEDO = mix(stone, vein_color.rgb * 0.85, vein_mask * 0.75);
	ROUGHNESS = mix(0.92, 0.35, vein_mask);
	METALLIC = 0.05;
	EMISSION = ambient_floor + vein_glow;
}
