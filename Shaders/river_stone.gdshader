// Boulders and stones of the mountain rivers (D147): pale Tatra granite and grey sandstone, dark and shiny up to a little above
// the water. INSTANCE_CUSTOM: x the water's height above the stone's middle (m), y tint 0..1, z radius.
shader_type spatial;
render_mode cull_back, diffuse_burley;
#include "res://Shaders/common.gdshaderinc"
global uniform float wetness;
varying vec3 wpos;
varying float above;       // height over the water (m)
varying flat vec2 stone;   // tint, radius

void vertex() {
	vec3 w = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	above = w.y - MODEL_MATRIX[3].y - INSTANCE_CUSTOM.x;
	wpos = w;
	wpos.xz += mod(world_offset, 4096.0);
	stone = INSTANCE_CUSTOM.yz;
}

void fragment() {
	vec3 col = mix(vec3(0.29, 0.285, 0.275), vec3(0.155, 0.158, 0.155), smoothstep(0.35, 0.75, stone.x));      // granite, sandstone
	col = mix(col, vec3(0.21, 0.165, 0.125), smoothstep(0.90, 0.97, stone.x) * 0.7);                             // a few rusty ones
	float grain = cs_noise(wpos.xz * 9.0 + wpos.y * 7.0) * 0.6 + cs_noise(wpos.zx * 31.0 - wpos.y * 23.0) * 0.4;
	col *= 0.78 + 0.44 * mix(0.5, grain, clamp(1.0 - length(VERTEX) / 60.0, 0.0, 1.0));
	// a dark film of algae at the waterline, splashes above it
	float splash = 0.10 + 0.12 * cs_noise(wpos.xz * 3.0) + 0.06 * stone.y;
	float wet = 1.0 - smoothstep(splash, splash + 0.07, above);
	col = mix(col, col * vec3(0.72, 0.80, 0.62), smoothstep(0.12, -0.1, above) * 0.7);
	wet = max(wet, wetness);
	ALBEDO = col * mix(1.0, 0.5, wet) * cloud_shade(wpos.xz, TIME);
	ROUGHNESS = mix(0.92, 0.28, wet);
	SPECULAR = mix(0.25, 0.45, wet);
}
