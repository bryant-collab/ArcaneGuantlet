shader_type spatial;
render_mode blend_mix, depth_draw_always, cull_back, diffuse_burley, specular_schlick_ggx;

uniform sampler2D albedo_texture : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D clothing_mask_texture : hint_default_black, filter_linear_mipmap, repeat_enable;
uniform sampler2D metallic_roughness_texture : hint_default_white, filter_linear_mipmap, repeat_enable;
uniform sampler2D normal_texture : hint_normal, filter_linear_mipmap, repeat_enable;

uniform bool has_metallic_roughness_texture = false;
uniform bool has_normal_texture = false;
uniform float metallic_factor : hint_range(0.0, 1.0) = 0.0;
uniform float roughness_factor : hint_range(0.0, 1.0) = 0.65;
uniform float roughness_floor : hint_range(0.0, 1.0) = 0.56;
uniform float normal_scale : hint_range(-4.0, 4.0) = 1.0;

uniform vec4 albedo_tint : source_color = vec4(1.0, 1.0, 1.0, 1.0);
uniform float alpha_mult : hint_range(0.0, 1.0) = 1.0;

uniform vec4 primary_color : source_color = vec4(1.0, 1.0, 1.0, 1.0);
uniform float primary_strength : hint_range(0.0, 1.0) = 0.0;
uniform float primary_base_luma : hint_range(0.05, 1.0) = 0.30;

uniform vec4 secondary_color : source_color = vec4(1.0, 1.0, 1.0, 1.0);
uniform float secondary_strength : hint_range(0.0, 1.0) = 0.0;
uniform float secondary_base_luma : hint_range(0.05, 1.0) = 0.30;

uniform vec4 emission_color : source_color = vec4(0.0, 0.0, 0.0, 1.0);
uniform float emission_energy : hint_range(0.0, 8.0) = 0.0;

vec3 linear_to_srgb_approx(vec3 c) {
	return pow(max(c, vec3(0.0)), vec3(1.0 / 2.2));
}

vec3 srgb_to_linear_approx(vec3 c) {
	return pow(max(c, vec3(0.0)), vec3(2.2));
}

vec3 recolor_cloth_srgb(vec3 base_srgb, vec3 target_srgb, float base_luma) {
	float luma = dot(base_srgb, vec3(0.299, 0.587, 0.114));
	float norm_luma = clamp(luma / max(base_luma, 0.08), 0.12, 1.85);
	float shade = mix(norm_luma, sqrt(norm_luma), 0.30);
	return clamp(target_srgb * shade, vec3(0.0), vec3(1.0));
}

void fragment() {
	vec4 albedo_sample = texture(albedo_texture, UV);
	vec3 col_linear = albedo_sample.rgb;

	if (primary_strength > 0.001 || secondary_strength > 0.001) {
		vec3 mask = texture(clothing_mask_texture, UV).rgb;
		float w_primary = clamp(mask.r * primary_strength, 0.0, 1.0);
		float w_secondary = clamp(mask.g * secondary_strength, 0.0, 1.0);

		if (w_primary > 0.001 || w_secondary > 0.001) {
			vec3 base_srgb = linear_to_srgb_approx(col_linear);
			vec3 out_srgb = base_srgb;

			if (w_primary > 0.001) {
				vec3 target_p = linear_to_srgb_approx(primary_color.rgb);
				vec3 rec_p = recolor_cloth_srgb(base_srgb, target_p, primary_base_luma);
				out_srgb = mix(out_srgb, rec_p, w_primary);
			}

			if (w_secondary > 0.001) {
				vec3 target_s = linear_to_srgb_approx(secondary_color.rgb);
				vec3 rec_s = recolor_cloth_srgb(base_srgb, target_s, secondary_base_luma);
				out_srgb = mix(out_srgb, rec_s, w_secondary);
			}

			col_linear = srgb_to_linear_approx(out_srgb);
		}
	}

	ALBEDO = col_linear * albedo_tint.rgb;
	ALPHA = albedo_sample.a * albedo_tint.a * alpha_mult;

	if (has_metallic_roughness_texture) {
		vec4 orm = texture(metallic_roughness_texture, UV);
		METALLIC = orm.b * metallic_factor;
		ROUGHNESS = max(orm.g * roughness_factor, roughness_floor);
	} else {
		METALLIC = metallic_factor;
		ROUGHNESS = max(roughness_factor, roughness_floor);
	}

	if (has_normal_texture) {
		NORMAL_MAP = texture(normal_texture, UV).rgb;
		NORMAL_MAP_DEPTH = normal_scale;
	}

	EMISSION = emission_color.rgb * emission_energy;
}
