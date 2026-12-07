shader_type spatial;
render_mode blend_mix, cull_disabled, unshaded;

uniform vec4 core_color : source_color = vec4(1.0, 0.96, 0.72, 1.0);
uniform vec4 mid_color : source_color = vec4(1.0, 0.46, 0.08, 1.0);
uniform vec4 edge_color : source_color = vec4(0.72, 0.08, 0.02, 1.0);
uniform float emission_strength : hint_range(0.5, 6.0) = 2.6;
uniform float scroll_speed : hint_range(0.0, 12.0) = 5.5;
uniform float noise_scale : hint_range(1.0, 14.0) = 4.5;
uniform float displace_amount : hint_range(0.0, 0.25) = 0.055;
uniform float alpha_clip : hint_range(0.0, 0.95) = 0.0;
uniform float base_alpha : hint_range(0.0, 1.0) = 1.0;
uniform float tail_fade : hint_range(0.0, 1.0) = 0.0;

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
		p = p * 2.05 + vec3(1.7, -2.3, 0.9);
		amp *= 0.5;
	}
	return v;
}

varying vec3 local_pos;
varying float vert_noise;

void vertex() {
	local_pos = VERTEX;
	vec3 sample_p = VERTEX * noise_scale + vec3(TIME * scroll_speed, 0.0, TIME * scroll_speed * 0.45);
	float n = fbm(sample_p);
	vert_noise = n;
	VERTEX += NORMAL * ((n - 0.45) * displace_amount);
}

void fragment() {
	vec3 p = local_pos * noise_scale + vec3(TIME * scroll_speed * 1.15, TIME * 1.4, -TIME * scroll_speed * 0.35);
	float n = fbm(p);

	float ndotv = clamp(abs(dot(normalize(NORMAL), normalize(VIEW))), 0.0, 1.0);
	float fresnel = pow(1.0 - ndotv, 1.8);

	// Hot incandescent center, turbulent molten mid, deep crimson edge
	float heat = clamp(n * 0.85 + ndotv * 0.45 - fresnel * 0.25, 0.0, 1.0);
	vec3 col = mix(edge_color.rgb, mid_color.rgb, smoothstep(0.18, 0.58, heat));
	col = mix(col, core_color.rgb, smoothstep(0.55, 0.92, heat));

	float alpha = base_alpha;
	if (tail_fade > 0.001) {
		// Cylinder UV.y runs 0..1 from top (head) to bottom (tip); fade smoothly toward the trailing tip
		float tip_mask = smoothstep(0.0, 0.85, 1.0 - UV.y);
		alpha *= mix(1.0, tip_mask, tail_fade);
	}

	if (alpha_clip > 0.001) {
		float erosion = smoothstep(alpha_clip, alpha_clip + 0.28, n + ndotv * 0.22);
		alpha *= erosion;
		if (alpha < 0.04) {
			discard;
		}
	}

	ALBEDO = col * emission_strength;
	ALPHA = clamp(alpha, 0.0, 1.0);
}
