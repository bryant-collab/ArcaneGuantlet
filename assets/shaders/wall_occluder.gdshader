shader_type spatial;
render_mode cull_back, diffuse_burley, specular_schlick_ggx;

uniform vec4 albedo_color : source_color = vec4(0.18, 0.20, 0.24, 1.0);
uniform sampler2D albedo_tex : source_color, filter_linear_mipmap, repeat_enable;
uniform float use_albedo_tex = 0.0;
uniform float roughness_val : hint_range(0.0, 1.0) = 0.86;
uniform float metallic_val : hint_range(0.0, 1.0) = 0.05;
uniform vec4 emission_color : source_color = vec4(0.0, 0.0, 0.0, 1.0);
uniform float emission_energy : hint_range(0.0, 16.0) = 0.0;

instance uniform float wall_fade : hint_range(0.0, 1.0) = 0.0;
instance uniform float fade_min_y = 0.0;

varying float v_world_y;

void vertex() {
	v_world_y = (MODEL_MATRIX * vec4(VERTEX, 1.0)).y;
}

float bayer4x4(vec2 frag_xy) {
	int x = int(floor(mod(frag_xy.x, 4.0)));
	int y = int(floor(mod(frag_xy.y, 4.0)));
	mat4 bayer = mat4(
		vec4( 0.5 / 16.0, 12.5 / 16.0,  3.5 / 16.0, 15.5 / 16.0),
		vec4( 8.5 / 16.0,  4.5 / 16.0, 11.5 / 16.0,  7.5 / 16.0),
		vec4( 2.5 / 16.0, 14.5 / 16.0,  1.5 / 16.0, 13.5 / 16.0),
		vec4(10.5 / 16.0,  6.5 / 16.0,  9.5 / 16.0,  5.5 / 16.0)
	);
	return bayer[x][y];
}

void fragment() {
	if (wall_fade > 0.001) {
		float effective_fade = wall_fade;
		if (fade_min_y > 0.001) {
			effective_fade *= smoothstep(fade_min_y, fade_min_y + 0.30, v_world_y);
		}
		if (effective_fade > 0.001) {
			float threshold = bayer4x4(FRAGCOORD.xy);
			if (effective_fade > threshold) {
				discard;
			}
		}
	}

	vec3 col = albedo_color.rgb;
	if (use_albedo_tex > 0.5) {
		col *= texture(albedo_tex, UV).rgb;
	}

	ALBEDO = col;
	ROUGHNESS = roughness_val;
	METALLIC = metallic_val;
	if (emission_energy > 0.001) {
		EMISSION = emission_color.rgb * emission_energy;
	}
}
