// First-person arms (D137): the player's own body and clothes, but only where they hang on the forearms and hands
// (the bones in keep_binds, the mesh's skin bind indices). The brick body's shoulders and hood rose in front of the
// eye when aiming; this keeps the sleeves' ends, the gloves and the hands.
shader_type spatial;
render_mode cull_back;
uniform vec4 albedo : source_color = vec4(1.0);
uniform sampler2D albedo_tex : source_color, filter_linear_mipmap, repeat_enable;
uniform bool has_texture = false;
uniform ivec4 keep_binds = ivec4(-1);
varying float keep;

void vertex() {
	float w = 0.0;
	for (int i = 0; i < 4; i++) {
		int b = int(BONE_INDICES[i]);
		if (b == keep_binds.x || b == keep_binds.y || b == keep_binds.z || b == keep_binds.w) w += BONE_WEIGHTS[i];
	}
	keep = w;
}

void fragment() {
	if (keep < 0.5) discard;
	vec4 c = has_texture ? texture(albedo_tex, UV) : vec4(1.0);
	ALBEDO = c.rgb * albedo.rgb;
	ROUGHNESS = 0.9;
}
