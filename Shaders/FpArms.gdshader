// First-person arms (D137): the player's own body and clothes, but only where they hang on the forearms and hands
// (the bones in keep_binds, a bit for each of the mesh's skin binds). The brick body's shoulders and hood rose in front of the
// eye when aiming; this keeps the sleeves' ends, the gloves and the hands.
shader_type spatial;
render_mode cull_back;
uniform vec4 albedo : source_color = vec4(1.0);
uniform sampler2D albedo_tex : source_color, filter_linear_mipmap, repeat_enable;
uniform bool has_texture = false;
uniform ivec4 keep_binds = ivec4(0);
// AvatarLab's sleeves (D160): squeezed towards the line from elbow to wrist, so that the hand keeps its size. Left and right arm.
uniform ivec4 fore_left = ivec4(0);
uniform ivec4 fore_right = ivec4(0);
uniform vec3 elbow_left;
uniform vec3 wrist_left;
uniform vec3 elbow_right;
uniform vec3 wrist_right;
uniform float fore_thickness = 1.0;
uniform vec2 stretch = vec2(1.0);	// how much the arms (left, right) are stretched to reach the gun: longer, not fatter
uniform float hand_scale = 1.0;	// the cuff is as much smaller as the hand
varying float keep;

vec3 slim(vec3 p, float w, vec3 elbow, vec3 wrist, float longer) {
	vec3 a = normalize(wrist - elbow + vec3(0.0, 0.0, 1e-5));
	vec3 on = elbow + a * dot(p - elbow, a);
	float t = mix(hand_scale, fore_thickness, smoothstep(0.03, 0.14, dot(wrist - p, a))) / longer;	// (the hand's size at the cuff, or the glove under it shows through)
	return mix(p, on + (p - on) * t, w);
}

void vertex() {
	float w = 0.0, l = 0.0, r = 0.0;
	for (int i = 0; i < 4; i++) {
		int b = int(BONE_INDICES[i]);
		if (b < 128 && ((keep_binds[b / 32] >> (b % 32)) & 1) == 1) w += BONE_WEIGHTS[i];
		if (b < 128 && ((fore_left[b / 32] >> (b % 32)) & 1) == 1) l += BONE_WEIGHTS[i];
		if (b < 128 && ((fore_right[b / 32] >> (b % 32)) & 1) == 1) r += BONE_WEIGHTS[i];
	}
	keep = w;
	if (fore_thickness < 1.0) {
		VERTEX = slim(VERTEX, l, elbow_left, wrist_left, stretch.x);
		VERTEX = slim(VERTEX, r, elbow_right, wrist_right, stretch.y);
	}
}

void fragment() {
	if (keep < 0.5) discard;
	vec4 c = has_texture ? texture(albedo_tex, UV) : vec4(1.0);
	ALBEDO = c.rgb * albedo.rgb;
	ROUGHNESS = 0.9;
}
