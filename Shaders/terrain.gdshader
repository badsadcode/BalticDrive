shader_type spatial;
render_mode cull_back, diffuse_burley;

// Ground surface. Vertex colour carries the land-cover masks from the map (World/TerrainBuilder.cs):
//   R = forest floor, G = cultivated field, B = bare earth / gravel (tracks, yards, road verge), A = water
// Everything else (grass variation, crop rows, rock on slopes, lake shore, rain wetness) is procedural
// in world space, so chunks tile seamlessly at every level of detail.

#include "res://Shaders/common.gdshaderinc"

global uniform float wetness;
uniform sampler2D riverbed_albedo : source_color, filter_linear_mipmap_anisotropic, repeat_enable;      // alpha: height (D147)
uniform sampler2D riverbed_normal : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
global uniform float surf_reach;   // how high the surf wets the beach (m), D142

varying vec3 wpos;
varying vec3 wnrm;
varying float paved_m;   // UV2.x: paved ground (car parks, yards), D57
varying float sea_y;     // UV.x: the sea's surface at a beach (m), D142
varying float sand_m;    // UV2.y: sand (D142)
varying float stone_m;   // UV.y: a mountain river's stones (D147); UV.x is the river's surface there
varying vec2 stone_p;    // world x/z, exact enough for pebbles (wraps at 4096 m)

float hash(vec2 p) {
	vec3 p3 = fract(vec3(p.xyx) * 0.1031);
	p3 += dot(p3, p3.yzx + 33.33);
	return fract((p3.x + p3.y) * p3.z);
}

float vnoise(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash(i), hash(i + vec2(1.0, 0.0)), f.x),
			   mix(hash(i + vec2(0.0, 1.0)), hash(i + vec2(1.0, 1.0)), f.x), f.y);
}

float fbm(vec2 p) {
	return vnoise(p) * 0.55 + vnoise(p * 2.13 + 7.1) * 0.3 + vnoise(p * 4.37 - 3.3) * 0.15;
}

void vertex() {
	wpos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	wpos.xz += world_offset; // patterns stay fixed to the ground when the origin moves
	vec3 wn = (MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz;
	wnrm = dot(wn, wn) > 1e-12 ? normalize(wn) : vec3(0.0, 1.0, 0.0);
	paved_m = UV2.x;
	sand_m = UV2.y;
	sea_y = UV.x;
	stone_m = UV.y;
	stone_p = wpos.xz - world_offset + mod(world_offset, 4096.0);
}

void fragment() {
	vec2 p = wpos.xz;
	float dist = length(VERTEX);
	float detail_fade = clamp(1.0 - dist / 90.0, 0.0, 1.0);

	float n_big = fbm(p * 0.012);
	float n_mid = fbm(p * 0.09);
	// three differently rotated layers so the value-noise grid never lines up into visible tiles
	vec2 pr = vec2(p.x * 0.8 - p.y * 0.6, p.x * 0.6 + p.y * 0.8);
	vec2 pq = vec2(p.x * 0.28 + p.y * 0.96, -p.x * 0.96 + p.y * 0.28);
	float n_fine = mix(0.5, (vnoise(pr * 1.7) + vnoise(pq * 2.9 + 3.0) + vnoise(p * 5.3 - 7.0)) / 3.0, detail_fade);
	float n_grain = mix(0.5, (vnoise(pr * 11.0) + vnoise(pq * 17.0)) * 0.5, detail_fade * detail_fade);

	// meadow grass
	vec3 grass = mix(vec3(0.030, 0.080, 0.020), vec3(0.060, 0.115, 0.030), n_mid);
	grass = mix(grass, vec3(0.095, 0.115, 0.040), smoothstep(0.5, 0.85, n_big) * 0.5);
	grass *= 0.8 + 0.4 * n_fine;

	// forest floor: needles, moss, shade
	vec3 floor_col = mix(vec3(0.060, 0.047, 0.028), vec3(0.045, 0.070, 0.028), n_mid);
	floor_col *= 0.75 + 0.5 * n_fine;

	// field: stubble rows following a slowly varying direction
	float ang = floor(n_big * 4.0) * 0.8;
	float rows = sin(dot(p, vec2(cos(ang), sin(ang))) * 3.2);
	vec3 crop = mix(vec3(0.085, 0.105, 0.038), vec3(0.150, 0.140, 0.055), n_mid);
	crop *= 0.82 + 0.18 * mix(0.0, rows, detail_fade) + 0.12 * n_fine;

	// bare earth / gravel
	vec3 dirt = mix(vec3(0.095, 0.075, 0.055), vec3(0.150, 0.125, 0.095), n_mid);
	dirt *= 0.7 + 0.35 * n_fine + 0.25 * n_grain;

	// colour variety (D60): the same patches as the grass blades
	vec3 hue = ground_hue(p);
	grass *= hue;
	floor_col *= mix(vec3(1.0), hue, 0.6);
	crop *= mix(vec3(1.0), hue, 0.7);
	vec3 col = mix(grass, floor_col, COLOR.r);
	col = mix(col, crop, COLOR.g);
	float dirt_m = clamp(COLOR.b + (n_fine - 0.5) * 0.5 * step(0.02, COLOR.b), 0.0, 1.0);
	col = mix(col, dirt, smoothstep(0.25, 0.75, dirt_m));

	// paved ground (D57): old, patched asphalt a shade lighter and greyer than the roads, so car parks and yards read
	// as one surface with their aisles instead of brown earth with asphalt islands in it
	vec3 paving = mix(vec3(0.040, 0.041, 0.043), vec3(0.075, 0.073, 0.070), n_mid);
	paving *= 0.82 + 0.22 * n_fine + 0.12 * (n_grain - 0.5);
	paving = mix(paving, paving * 1.25, smoothstep(0.62, 0.8, n_big) * 0.6);   // big repaired patches
	float pave_m = smoothstep(0.3, 0.7, paved_m + (n_fine - 0.5) * 0.15);
	col = mix(col, paving, pave_m);

	// sand (D142): pale Baltic quartz, wind ripples, darker damp hollows
	float sand = smoothstep(0.3, 0.7, sand_m + (n_fine - 0.5) * 0.35);
	vec3 beach = mix(vec3(0.300, 0.265, 0.200), vec3(0.380, 0.340, 0.262), n_mid) * (0.86 + 0.16 * n_fine + 0.14 * (n_grain - 0.5));
	col = mix(col, beach, sand);

	// steep ground turns to earth and rock
	float slope = 1.0 - wnrm.y;
	vec3 rock = mix(vec3(0.10, 0.095, 0.085), vec3(0.17, 0.16, 0.145), n_mid) * (0.75 + 0.5 * n_fine);
	col = mix(col, rock, smoothstep(0.16, 0.34, slope + (n_fine - 0.5) * 0.08));

	// shore and bed: mud wherever the land cover says water (the carved bed and a little of the bank)
	float shore = smoothstep(0.05, 0.6, COLOR.a + (n_fine - 0.5) * 0.3);
	vec3 mud = vec3(0.085, 0.075, 0.055) * (0.8 + 0.4 * n_fine);
	// under a brook's or a river's water the silt is dark; pale mud made a brook look like a path from above (D148)
	mud = mix(mud, vec3(0.020, 0.022, 0.013) * (0.7 + 0.6 * n_fine), smoothstep(0.02, 0.16, sea_y - wpos.y) * step(3.0, sea_y));
	col = mix(col, mud, shore);

	// a mountain river's bed: cobbles with gravel between them, pale when dry, dark under water and just above it (D147)
	float stones = smoothstep(0.25, 0.6, stone_m + (n_fine - 0.5) * 0.3) * (1.0 - pave_m);
	float river_wet = 0.0;
	if (stones > 0.0) {
		// the texture (4 m) twice, the second turned and a little larger, whichever stones lie higher: no pattern to be seen.
		// (turned by 3:4:5 and 5.12 m wide, so that it too fits the 4096 m the coordinates wrap at)
		vec2 ua = stone_p / 4.0, ub = vec2(stone_p.x * 0.8 + stone_p.y * 0.6, -stone_p.x * 0.6 + stone_p.y * 0.8) / 5.12 + 0.37;
		vec4 a = texture(riverbed_albedo, ua), b = texture(riverbed_albedo, ub);
		float m = clamp((b.a - a.a) * 3.0 + (vnoise(stone_p * 0.45) - 0.5) * 5.0 + 0.5, 0.0, 1.0);
		vec3 bed = mix(a.rgb, b.rgb, m) * (0.82 + 0.36 * n_mid);
		vec2 ta = texture(riverbed_normal, ua).xy * 2.0 - 1.0, tb = texture(riverbed_normal, ub).xy * 2.0 - 1.0;      // x right, y up the picture
		ta.y = -ta.y; tb.y = -tb.y;
		vec2 tilt = mix(ta, vec2(tb.x * 0.8 - tb.y * 0.6, tb.x * 0.6 + tb.y * 0.8), m) * stones;
		NORMAL = normalize(NORMAL + (VIEW_MATRIX * vec4(tilt.x, 0.0, tilt.y, 0.0)).xyz * 1.2);
		col = mix(col, bed, stones);
		river_wet = stones * (1.0 - smoothstep(0.03, 0.12, wpos.y - sea_y + (n_fine - 0.5) * 0.08));
		shore *= 1.0 - stones;
	}

	float wet = max(wetness, shore * 0.8);
	wet = max(wet, river_wet * 0.75);
	// the sea keeps the foot of the beach wet, with a ragged edge where the last big wave gave up
	float soaked = sand * (1.0 - smoothstep(0.55, 1.1, (wpos.y - sea_y) / max(surf_reach, 0.04) + (n_mid - 0.5) * 0.5 + (n_fine - 0.5) * 0.15)) * step(wpos.y, 1.6);
	// (clamped: on distant tiles a few pixels came out invalid — NaN or out of range — and the tone mapper and colour
	// grade turned them into magenta, green and blue specks on the horizon, D24)
	ALBEDO = clamp(col * mix(1.0, 0.62, wet) * mix(1.0, 0.52, soaked) * cloud_shade(wpos.xz, TIME), vec3(0.0), vec3(1.0));
	ROUGHNESS = mix(mix(0.96, 0.88, pave_m), 0.4, wet * (0.4 + 0.6 * max(dirt_m, pave_m)));
	ROUGHNESS = mix(ROUGHNESS, 0.30, soaked);      // a film of water: the sky lies on it
	SPECULAR = mix(0.25, 0.3, soaked);
}
