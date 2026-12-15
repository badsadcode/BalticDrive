// Impostor baking (round 30, docs/PERFORMANCE_TREES.md): draws a tree part unlit into an impostor view — its colour
// (mode 0) or its view-space normal (mode 1). The viewport output is converted from linear to sRGB, so the normal is
// written through the inverse conversion and arrives as the plain encoded value n * 0.5 + 0.5.
shader_type spatial;
render_mode unshaded, cull_disabled, shadows_disabled, fog_disabled;

uniform sampler2D albedo_tex : source_color, filter_linear_mipmap, repeat_enable;   // D136
uniform vec4 tint : source_color = vec4(1.0);
uniform bool has_texture = true;
uniform int mode = 0;
// Leaves (Canopy.gdshader): their inner shade lives in the vertex colours and the crown's depth. Left out here, every far
// tree came out half again as bright as its near self (D144, Tom: "why does the rest look so pale?").
uniform bool leaves = false;
uniform vec3 crown_centre = vec3(0.0);
uniform float crown_radius = 0.0;
varying float crown_depth;

void vertex() {
	crown_depth = 1.0;
	if (leaves && crown_radius > 0.0) {
		vec3 out_dir = VERTEX - crown_centre;
		float r = length(out_dir);
		NORMAL = normalize(mix(NORMAL, out_dir / max(r, 0.001), 0.55));
		crown_depth = smoothstep(0.15, 0.95, r / crown_radius);
	}
}

void fragment() {
	vec4 c = (has_texture ? texture(albedo_tex, UV) : vec4(1.0)) * tint;
	ALPHA = c.a;
	ALPHA_SCISSOR_THRESHOLD = 0.5;
	if (leaves) c.rgb *= COLOR.rgb * COLOR.rgb * mix(0.8, 1.0, crown_depth) * mix(0.82, 1.0, crown_depth);   // (the last: the crown's own AO)
	if (mode == 0) {
		ALBEDO = c.rgb;
	} else {
		vec3 n = normalize(FRONT_FACING || crown_radius > 0.0 ? NORMAL : -NORMAL);
		vec3 e = clamp(n * 0.5 + 0.5, 0.0, 1.0);
		ALBEDO = mix(e / 12.92, pow((e + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), e));
	}
}
