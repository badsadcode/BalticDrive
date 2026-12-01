// Bark, branches and trunks of the 3D trees in the rewrite world (round 30): the woodland pack's bark material
// (albedo texture × colour, pixel-sharp) as a shader so it can hand over to the impostors with the leaves
// (TreeFade.gdshaderinc). The valley game keeps the imported material.
shader_type spatial;
render_mode cull_back, diffuse_burley, specular_disabled;
uniform sampler2D albedo_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;   // smooth bark (D136)
uniform vec4 tint : source_color = vec4(1.0);
uniform bool has_texture = true;
uniform float draw_range = 0.0;   // > 0: drawn only this near (shrubs; D136)
global uniform vec4 wind;
#include "res://Shaders/Trees/WindSway.gdshaderinc"
#include "res://Shaders/Trees/TreeFade.gdshaderinc"
#include "res://Shaders/Trees/TreeSway.gdshaderinc"
varying vec3 world_position;
// Rain (D212, Wet look by material): bark soaks dark and stays so a while.
global uniform vec2 rain_wetness;
global uniform vec4 rain_now;
void vertex() {
	// shrubs and ground plants only near the player (D136): past draw_range the whole plant collapses to a point
    if (draw_range > 0.0 && distance(CAMERA_POSITION_WORLD, MODEL_MATRIX[3].xyz) > draw_range) { VERTEX = vec3(0.0); }
	tree_lod_role = INSTANCE_CUSTOM.x; // detailed ↔ lighter model role (TreeFade.gdshaderinc)
	vec3 base = MODEL_MATRIX[3].xyz;
	vec3 wp = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	vec3 offset = tree_sway(base, wp, false);   // branches bend with the crown (D136)
	VERTEX += inverse(mat3(MODEL_MATRIX)) * offset;
	world_position = wp + offset;
}
void fragment() {
	if (tree_fade_out(world_position, FRAGCOORD.xy, tree_ranges.x)) discard;
	if (tree_lod_out(world_position, FRAGCOORD.xy)) discard;
	vec4 c = (has_texture ? texture(albedo_tex, UV) : vec4(1.0)) * tint;
	ALBEDO = c.rgb * (rain_now.y > 0.5 ? 1.0 - 0.35 * smoothstep(0.15, 0.45, rain_wetness.x) : 1.0);
	ROUGHNESS = 0.9;
}
