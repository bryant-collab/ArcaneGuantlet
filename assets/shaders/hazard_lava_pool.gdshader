shader_type spatial;
render_mode blend_mix, cull_disabled, unshaded, depth_draw_never;

uniform float phase = 0.0;
uniform float heat_boost : hint_range(0.5, 2.0) = 1.0;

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

float fbm(vec2 p) {
	float v = 0.0;
	float a = 0.5;
	for (int i = 0; i < 3; i++) {
		v += a * noise2(p);
		p = p * 2.05 + vec2(11.3, 5.7);
		a *= 0.5;
	}
	return v;
}

void fragment() {
	vec2 p = (UV - vec2(0.5)) * 2.0;
	float r = length(p);
	float angle = atan(p.y, p.x);

	// Multi-lobed organic volcanic shoreline (fits inside hazard_lava_rim.glb)
	float lobe = sin(angle * 3.0 + phase) * 0.07 + cos(angle * 5.0 - phase * 1.4) * 0.04;
	float rim_noise = fbm(p * 3.2 + vec2(phase, -phase)) * 0.20;
	float organic_r = r - lobe - rim_noise * 0.55;

	float outer_mask = 1.0 - smoothstep(0.76, 0.94, organic_r);
	if (outer_mask < 0.01) {
		discard;
	}

	// Domain-warped slow churning magma flow
	float t = TIME * 0.38 + phase;
	vec2 warp = vec2(
		fbm(p * 2.8 + vec2(t * 0.55, -t * 0.32)),
		fbm(p * 2.8 + vec2(-t * 0.42, t * 0.48) + vec2(4.2, 8.1))
	);
	float magma_n = fbm(p * 3.4 + (warp - vec2(0.5)) * 1.85 + vec2(0.0, t * 0.25));

	// Cooling dark basalt rim around the shoreline
	float crust_edge = smoothstep(0.58, 0.82, organic_r);
	// Floating cooling slag islands in the middle of the pool
	float slag = smoothstep(0.54, 0.72, magma_n) * (1.0 - crust_edge * 0.4);

	// Hot incandescent cracks / veins pulsing across the surface
	float ridge = 1.0 - abs(magma_n * 2.0 - 1.0);
	float hot_vein = pow(clamp(ridge, 0.0, 1.0), 3.6);

	// Subtle bubbling hotspots
	float bubble_n = noise2(p * 6.5 + vec2(t * 0.9, -t * 0.7));
	float bubble = smoothstep(0.78, 0.93, bubble_n) * (0.5 + 0.5 * sin(TIME * 4.2 + phase + bubble_n * 12.0));

	float pulse = (0.88 + 0.14 * sin(TIME * 2.6 + phase)) * heat_boost;

	vec3 basalt_dark = vec3(0.06, 0.025, 0.022);
	vec3 lava_deep = vec3(0.78, 0.08, 0.01);
	vec3 lava_mid = vec3(1.48, 0.34, 0.025);
	vec3 lava_hot = vec3(2.05, 0.96, 0.16);

	vec3 molten = mix(lava_deep, lava_mid, smoothstep(0.22, 0.68, magma_n));
	molten = mix(molten, lava_hot, clamp(hot_vein * 0.80 + bubble * 0.65, 0.0, 1.0));
	// Cooling slag islands dim to dark charred volcanic crust
	molten = mix(molten, basalt_dark * 1.25, slag * 0.84);
	// Outer charred basalt shore with glowing edge cracks
	float shore_crack = smoothstep(0.55, 0.82, hot_vein) * (1.0 - smoothstep(0.74, 0.90, organic_r));
	vec3 col = mix(molten * pulse, basalt_dark, crust_edge * 0.88);
	col += lava_mid * shore_crack * 0.60 * pulse;

	ALBEDO = col;
	ALPHA = clamp(outer_mask * 0.96, 0.0, 1.0);
}
