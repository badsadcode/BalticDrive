// Baltic Drive's water (D139), written from scratch: the Baltic, lakes each in its own colour, rivers (still without
// their current). Layers: waves (Waves.gdshaderinc, D140) as geometry near and slopes everywhere; slopes too small for a pixel
// become roughness, so the sun's path spreads and nothing sparkles; the engine's own sky and sun reflected, shores and
// trees by a screen-space march; the body of the water lit by the sun (shadows lie on it), coloured by what it
// absorbs and scatters; refraction of the bed; a thin lap line and whitecaps.
// Vertex data: COLOR.r depth / 20 m, g kind (0 sea, 0.5 river, 1 lake), b tea, a reed; UV.x fetch (m), UV.y alpine 0..1.
shader_type spatial;
render_mode blend_mix, cull_back, depth_draw_never;
#include "res://Shaders/Water/Waves.gdshaderinc"
uniform sampler2D screen_tex : hint_screen_texture, filter_linear_mipmap, repeat_disable;
uniform sampler2D depth_tex : hint_depth_texture, filter_nearest, repeat_disable;
uniform int ssr_steps = 28;
uniform float refraction = 0.04;
uniform float sun_up = 1.0;            // 0 once the sun is down: its light keeps a faint rest all night, and must not glint
uniform vec3 night_sky = vec3(0.0);   // the night sky's glow (linear): the engine's reflection map has no stars or moonlit clouds
// Absorption (per metre) and scattered colour (linear) of each character.
group_uniforms looks;
uniform vec3 sea_absorb = vec3(0.50, 0.17, 0.22);
uniform vec3 sea_scatter = vec3(0.016, 0.044, 0.044);
uniform vec3 clear_absorb = vec3(0.42, 0.11, 0.10);
uniform vec3 clear_scatter = vec3(0.006, 0.036, 0.042);
uniform vec3 tea_absorb = vec3(0.55, 1.25, 2.8);
uniform vec3 tea_scatter = vec3(0.020, 0.0105, 0.003);
uniform vec3 reed_absorb = vec3(0.95, 0.60, 1.35);
uniform vec3 reed_scatter = vec3(0.026, 0.034, 0.011);
uniform vec3 river_absorb = vec3(0.85, 0.65, 1.05);
uniform vec3 river_scatter = vec3(0.026, 0.032, 0.020);
uniform vec3 alpine_absorb = vec3(0.45, 0.07, 0.11);
uniform vec3 alpine_scatter = vec3(0.003, 0.040, 0.036);
group_uniforms;
global uniform vec2 world_offset;
global uniform float caustic_light;

varying vec2 flat_xz;      // the point before the waves moved it (scene metres)
varying vec3 look;         // kind, tea, reed
varying vec2 room;         // fetch, alpine
varying float bed;         // depth at the vertex (m)
varying float lift;        // wave height here (m)
varying vec4 shore;        // Surf.gdshaderinc
varying vec4 flow;         // Current.gdshaderinc
varying float white;       // foam, for light()

float hash(vec2 p) { vec3 q = fract(vec3(p.xyx) * 0.1031); q += dot(q, q.yzx + 33.33); return fract((q.x + q.y) * q.z); }
float noise(vec2 p) {
	vec2 i = floor(p), f = fract(p), u = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash(i), hash(i + vec2(1, 0)), u.x), mix(hash(i + vec2(0, 1)), hash(i + vec2(1, 1)), u.x), u.y);
}
// The same, repeating every `cells` cells: world positions wrap at 4096 m, and nothing may jump there.
float wrapped(vec2 p, float cells) {
	vec2 i = floor(p), f = fract(p), u = f * f * (3.0 - 2.0 * f);
	vec2 a = mod(i, cells), b = mod(i + 1.0, cells);
	return mix(mix(hash(a), hash(vec2(b.x, a.y)), u.x), mix(hash(vec2(a.x, b.y)), hash(b), u.x), u.y);
}
#include "res://Shaders/Water/Surf.gdshaderinc"
#include "res://Shaders/Water/Current.gdshaderinc"
#include "res://Shaders/Water/Stones.gdshaderinc"
// Where the first sample of the wave tiles gives way to the second: patches about 60 m wide, so no tile repeats.
vec2 patches(vec2 world) {
	float m = smoothstep(0.3, 0.7, wrapped(world / 64.0, 64.0) * 0.7 + wrapped(world / 16.0 + 9.0, 256.0) * 0.3) * 1.5708;
	return vec2(cos(m), sin(m));                     // (squares add up to 1: the waves keep their strength)
}
// The wind arrives in patches: ruffled water beside glassy slicks, from half a kilometre down to 30 m (cat's paws).
// Light winds are the patchiest; a gale ruffles everything.
float gusts(vec2 world) {
	vec2 drift = wind_dir * TIME * (0.4 + 0.25 * water_wind);
	vec2 p = world - drift;
	p += (vec2(wrapped(world / 64.0 + 5.0, 64.0), wrapped(world / 64.0 + 21.0, 64.0)) - 0.5) * 50.0;    // ragged, not round
	float g = wrapped(p / 512.0, 8.0) * 0.30 + wrapped(p / 128.0 + 3.0, 32.0) * 0.35
		+ wrapped(p / 32.0 + 7.0, 128.0) * 0.22 + wrapped(p / 8.0 + 13.0, 512.0) * 0.13;
	float low = mix(0.06, 0.6, smoothstep(3.0, 13.0, water_wind));
	return mix(low, 1.35, smoothstep(0.38, 0.60, g));
}

// Where the waves carry a point of the surface (scene metres), before this water's share: one column per cascade, the
// waves too short for the mesh there left out. Only the point itself decides, never which mesh asks: meshes of
// different detail that share a point must move it alike.
mat3 carried(vec2 p, vec2 eye) {
	vec2 away = abs(p - eye);
	float d = max(away.x, away.y);
	float spacing = max(mix(0.5, 2.0, smoothstep(34.0, 52.0, d)), d / 60.0);
	vec2 mask = patches(mod(p + mod(world_offset, 4096.0), 4096.0));
	mat3 m = mat3(0.0);
	for (int c = 0; c < 3; c++) {
		float lod = log2(max(spacing * 256.0 / wave_tile[c], 1.0));
		float fit = 1.0 - smoothstep(4.5, 6.5, lod);
		if (fit <= 0.0) continue;
		vec3 a = textureLod(wave_move, vec3(wave_uv1(p, c), float(c)), lod).xyz;
		vec3 b = textureLod(wave_move, vec3(wave_uv2(p, c), float(c)), max(lod - 0.7, 0.0)).xyz * wave_turn.z;
		b.xz = wave_unturn(b.xz);
		m[c] = (a * mask.x + b * mask.y) * fit;
	}
	return m;
}

// UV2 (TerrainStreamer): x the mesh's spacing, y how far from the focus it may meet a coarser one. Toward there its
// in-between points settle onto the coarser mesh's straight edges, or light shows through the cracks (D141).
void vertex() {
	vec3 world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	flat_xz = world.xz;
	look = COLOR.gba;
	room = UV;
	bed = COLOR.r * 20.0;
	shore = CUSTOM0;
	flow = CUSTOM1;
	if (shore.w > 0.05) bed = mix(bed, surf_depth(shore.x), smoothstep(0.05, 0.25, shore.w) * step(shore.x, 100.0));
	vec2 wrap = mod(world_offset, 4096.0), unused;
	vec2 away = abs(world.xz - CAMERA_POSITION_WORLD.xz);
	float settle = smoothstep(0.68, 0.86, max(away.x, away.y) / max(UV2.y, 1.0));
	float coarse = UV2.x < 1.0 ? 2.0 : UV2.x * 2.0;
	vec2 f = fract(VERTEX.xz / coarse + 0.0001) - 0.0001;
	f = mix(f, vec2(0.0), lessThan(f, vec2(0.001)));
	mat3 m = carried(world.xz, CAMERA_POSITION_WORLD.xz);
	float roll = surf(mod(world.xz + wrap, 4096.0), shore.x, shore.w, unused);
	if (settle > 0.0 && f.x + f.y > 0.0) {
		vec2 o = world.xz - f * coarse;
		mat3 n = carried(o, CAMERA_POSITION_WORLD.xz) * ((1.0 - f.x) * (1.0 - f.y));
		float r = 0.0;
		if (shore.w > 0.02 && shore.x < 125.0)
			for (int i = 0; i < 4; i++) {
				vec2 k = vec2(float(i & 1), float(i >> 1));
				float part = (k.x > 0.5 ? f.x : 1.0 - f.x) * (k.y > 0.5 ? f.y : 1.0 - f.y);
				if (part <= 0.0) continue;
				vec2 q = o + k * coarse;
				r += part * surf(mod(q + wrap, 4096.0), shore.x + dot(shore.yz, q - world.xz), shore.w, unused);
			}
		roll = mix(roll, r, settle);
		if (f.x > 0.0) n += carried(o + vec2(coarse, 0.0), CAMERA_POSITION_WORLD.xz) * (f.x * (1.0 - f.y));
		if (f.y > 0.0) n += carried(o + vec2(0.0, coarse), CAMERA_POSITION_WORLD.xz) * ((1.0 - f.x) * f.y);
		if (f.x > 0.0 && f.y > 0.0) n += carried(o + vec2(coarse), CAMERA_POSITION_WORLD.xz) * (f.x * f.y);
		m = m * (1.0 - settle) + n * settle;
	}
	vec3 move = m * wave_share(room.x, bed).xyz;
	move.y += roll;
	// a rapid's standing waves, near the camera only (the mesh is too coarse beyond)
	float speed = length(flow.xy), wild = rapid(speed, flow.z) * (1.0 - smoothstep(28.0, 44.0, max(away.x, away.y))) * smoothstep(0.05, 0.4, bed);
	if (wild > 0.0) {
		vec2 at = mod(world.xz + wrap, 4096.0);
		float lie = 0.0;
		stones_foam(at, flow.xy / max(speed, 0.001), speed, bed, smoothstep(0.0014, 0.0045, flow.z), room.x, lie);
		move.y += standing(at, speed, wild).x * (1.0 - lie) * smoothstep(2.0, 22.0, room.x);      // (low in a brook)
	}
	// a deep trough must not uncover the bed (the map's sea is only 3 m deep): troughs level off above it
	float floor_y = -0.7 * bed;
	if (bed > 0.1 && move.y < floor_y * 0.5) move.y = floor_y * (1.0 - 0.5 * exp(1.0 - 2.0 * move.y / floor_y));
	lift = move.y;
	VERTEX += (inverse(MODEL_MATRIX) * vec4(move, 0.0)).xyz;
}

// (the sky has depth 0: infinitely far, which would turn pixels into NaN and bloom into white blobs)
vec3 view_at(vec2 uv, float raw, mat4 inv_proj) { vec4 v = inv_proj * vec4(uv * 2.0 - 1.0, max(raw, 0.000002), 1.0); return v.xyz / v.w; }

void fragment() {
	float dist = length(VERTEX);
	vec3 to_eye_w = normalize((INV_VIEW_MATRIX * vec4(-VERTEX, 0.0)).xyz);
	float cos_eye = max(to_eye_w.y, 0.001);
	vec2 world = mod(flat_xz + mod(world_offset, 4096.0), 4096.0);
	float wind = water_wind * gusts(world);

	// ---- slopes: what a pixel can still resolve bends the surface, the rest makes it rough
	vec4 share = wave_share(room.x, bed);
	vec2 mask = patches(world);
	float gust = gusts(world);
	vec2 slope = vec2(0.0);
	float hidden = 0.0004 + 0.0007 * wind * min(share.w * 2.0, 1.0);   // ripples shorter than the shortest wave
	float folds = 0.0;                                 // foam born where the surface folds, lingering
	// running water: everything small on it travels with the current
	float speed = length(flow.xy), wild = rapid(speed, flow.z), running = smoothstep(0.03, 0.12, speed);
	float foot = dist * 2.0 / abs(PROJECTION_MATRIX[1][1]) / VIEWPORT_SIZE.y / max(cos_eye, 0.05);    // a pixel on the water (m)
	vec2 slide_a = vec2(0.0), slide_b = vec2(0.0);
	// the boulders near by (D147): white water round them, still water behind
	float stony = smoothstep(0.0014, 0.0045, flow.z) * running, calm = 0.0, broken = 0.0;
	if (stony > 0.1 && dist < 260.0) broken = stones_foam(world, flow.xy / max(speed, 0.001), speed, bed, stony, room.x, calm) * (1.0 - smoothstep(160.0, 260.0, dist));
	float first = 1.0;
	if (running > 0.0) {
		first = carried_by(flow.xy, world, slide_a, slide_b);
		// boils: smooth domes welling up among the rippled water, drifting with it
		float boil = wrapped((world - slide_a) / 8.0, 512.0) * first + wrapped((world - slide_b) / 8.0, 512.0) * (1.0 - first);
		float stir = running * mix(0.25, 1.35, smoothstep(0.30, 0.62, boil)) * (0.35 + 0.65 * smoothstep(0.15, 1.4, speed)) * (1.0 + 1.1 * wild) * (1.0 - 0.6 * calm);
		float lost = 0.0;
		vec2 r = current_ripples(world - slide_a, foot, lost) * first;
		float other = 0.0;
		r += current_ripples(world - slide_b, foot, other) * (1.0 - first);
		slope += r * stir * 1.35;                        // (two half-faded copies are flatter than one whole one)
		hidden += lost * stir * stir;
		if (wild > 0.0) slope += standing(world, speed, wild).yz * (1.0 - calm) * smoothstep(-6.0, 22.0, room.x);
	}
	for (int c = 0; c < 4; c++) {
		// (the textures' own mipmaps and anisotropy average what is too small for a pixel; the averaged squares tell how
		// much slope went missing, and that becomes roughness)
		vec4 a = texture(wave_slope, vec3(wave_uv1(flat_xz, c), float(c)));
		vec4 b = texture(wave_slope, vec3(wave_uv2(flat_xz, c), float(c)));
		if (running > 0.0 && c >= 2) {                   // the wind's small waves are carried too
			vec2 dx = dFdx(flat_xz), dy = dFdy(flat_xz);
			vec2 pa = flat_xz - slide_a, pb = flat_xz - slide_b;
			float g = 1.0 / wave_tile[c];
			a = textureGrad(wave_slope, vec3(wave_uv1(pa, c), float(c)), dx * g, dy * g);
			b = textureGrad(wave_slope, vec3(wave_uv1(pb, c), float(c)), dx * g, dy * g);
		}
		float w = share[c] * (c < 2 ? 1.0 : (c == 2 ? mix(1.0, gust, 0.75) : gust));
		vec2 s = running > 0.0 && c >= 2 ? (a.xy * first + b.xy * (1.0 - first)) * 1.25 * w : (a.xy * mask.x + wave_unturn(b.xy) * mask.y) * w;
		slope += s;
		hidden += 0.5 * max(0.0, (a.z - dot(a.xy, a.xy)) * mask.x * mask.x + (b.z - dot(b.xy, b.xy)) * mask.y * mask.y) * w * w;
		if (c < 3) folds = max(folds, (texture(wave_move, vec3(wave_uv1(flat_xz, c), float(c))).a * mask.x
			+ texture(wave_move, vec3(wave_uv2(flat_xz, c), float(c))).a * mask.y) * share[c] * share[c]);
	}
	// surf: its faces tilt the light, its white water goes to the foam below
	vec2 breakers = vec2(0.0);
	if (shore.w > 0.02 && shore.x < 118.0) {
		vec2 unused;
		float e = clamp(foot * 0.7, 0.3, 6.0);
		float rise = (surf(world, shore.x + e, shore.w, unused) - surf(world, shore.x - e, shore.w, unused)) / (2.0 * e);
		slope += shore.yz * clamp(rise, -1.2, 1.2);
		surf(world, shore.x, shore.w, breakers);
	}
	// toward the horizon we see the sides of the waves that face us, not the average flat sea: without this, far water
	// mirrors the palest sky above the horizon and goes white
	vec2 eye_flat = normalize(to_eye_w.xz + 1e-5);
	float lean = 0.25 * hidden / (cos_eye + 0.6 * sqrt(hidden) + 0.02);
	vec3 n_world = normalize(vec3(-slope.x + eye_flat.x * lean, 1.0, -slope.y + eye_flat.y * lean));
	if (dot(n_world, to_eye_w) < 0.03) n_world = normalize(n_world + to_eye_w * (0.03 - dot(n_world, to_eye_w)));
	vec3 n = normalize((VIEW_MATRIX * vec4(n_world, 0.0)).xyz);
	NORMAL = n;
	float facing = clamp(dot(n, normalize(-VERTEX)), 0.0, 1.0);
	float rough = sqrt(sqrt(hidden));
	float fresnel = 0.02 + 0.98 * pow(1.0 - facing, 5.0) / (1.0 + 10.0 * hidden);

	// ---- what's behind the surface
	vec3 behind = view_at(SCREEN_UV, texture(depth_tex, SCREEN_UV).r, INV_PROJECTION_MATRIX);
	float straight = max(0.0, length(behind) - dist);
	float edge_depth = straight * cos_eye;
	vec2 bend = (VIEW_MATRIX * vec4(n_world.x, 0.0, n_world.z, 0.0)).xy * refraction * clamp(edge_depth * 2.0, 0.0, 1.0) / (1.0 + dist * 0.02);
	vec2 ruv = clamp(SCREEN_UV + vec2(bend.x, -bend.y), vec2(0.001), vec2(0.999));
	vec3 rb = view_at(ruv, texture(depth_tex, ruv).r, INV_PROJECTION_MATRIX);
	if (rb.z > VERTEX.z) { ruv = SCREEN_UV; rb = behind; }
	float path = max(0.0, length(rb) - dist);
	float deep = path * cos_eye;
	path = min(path * (1.0 + 0.9 * deep * deep), 300.0);                  // the map's beds stop at 3 m; real ones don't

	// ---- the water's character
	// clamped: at the edges of far triangles the interpolation overshoots, and a negative absorption over a long path
	// is an infinite light
	vec3 l = clamp(look, 0.0, 1.0);
	float alpine = clamp(room.y, 0.0, 1.0);
	float sea = 1.0 - smoothstep(0.1, 0.4, l.x), lake = smoothstep(0.6, 0.9, l.x), river = 1.0 - sea - lake;
	vec3 absorb = sea_absorb * sea + clear_absorb * lake + river_absorb * river;
	vec3 scatter = sea_scatter * sea + clear_scatter * lake + river_scatter * river;
	// where a river falls steeply it comes off the mountains: clear and cold, not the lowlands' silt
	float brisk = river * smoothstep(0.002, 0.008, flow.z);
	absorb = mix(absorb, vec3(0.50, 0.17, 0.21), brisk); scatter = mix(scatter, vec3(0.010, 0.029, 0.026), brisk);
	absorb = mix(absorb, reed_absorb, l.z * lake); scatter = mix(scatter, reed_scatter, l.z * lake);
	absorb = mix(absorb, tea_absorb, l.y * lake); scatter = mix(scatter, tea_scatter, l.y * lake);
	absorb = mix(absorb, alpine_absorb, alpine * lake); scatter = mix(scatter, alpine_scatter, alpine * lake);
	// the surf stirs up sand: the shallows of an open beach are murky grey-green, clearer on a calm day
	float stirred = shore.w > 0.05 ? smoothstep(0.05, 0.3, shore.w) * (1.0 - smoothstep(25.0, 110.0, shore.x)) * (0.3 + 0.7 * smoothstep(0.15, 0.8, surf_size(shore.w))) : 0.0;
	absorb = mix(absorb, vec3(1.05, 0.72, 0.95), stirred);
	scatter = mix(scatter, vec3(0.060, 0.074, 0.058), stirred);
	vec3 through = exp(-absorb * path);
	vec3 bottom = textureLod(screen_tex, ruv, clamp(path * 0.35, 0.0, 3.0)).rgb;
	// light through thin crests
	float thin = smoothstep(0.05, 0.9, lift) * (sea + lake * 0.5);

	// ---- reflections: shores and trees on screen; where nothing is hit, the engine's sky
	vec3 ray_w = (INV_VIEW_MATRIX * vec4(reflect(normalize(VERTEX), n), 0.0)).xyz;
	ray_w.y = max(ray_w.y, 0.015);                    // a ray off a steep wave would dive and "reflect" the bed
	vec3 ray = normalize((VIEW_MATRIX * vec4(ray_w, 0.0)).xyz);
	float surface_y = (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).y;
	vec4 far = PROJECTION_MATRIX * vec4(ray, 0.0);
	vec2 sky_uv = far.xy / max(far.w, 1e-4) * 0.5 + 0.5;
	// each ripple mirrors a whole sweep of sky within a few pixels: blur by how fast it sweeps, or every cloud edge
	// becomes a thin ring (taken here, outside the branch: derivatives need all four pixels)
	float sweep = log2(max(length(fwidth(sky_uv) * VIEWPORT_SIZE), 1.0));
	vec4 hit = vec4(0.0);
	float stride = 0.4 + dist * 0.02;
	vec3 at = VERTEX + ray * stride * (0.75 + 0.25 * hash(FRAGCOORD.xy));
	for (int i = 0; i < ssr_steps; i++) {
		at += ray * stride;
		stride *= 1.22;
		vec4 c = PROJECTION_MATRIX * vec4(at, 1.0);
		if (c.w <= 0.0) break;
		vec2 uv = c.xy / c.w * 0.5 + 0.5;
		if (any(lessThan(uv, vec2(0.0))) || any(greaterThan(uv, vec2(1.0)))) break;
		float raw = texture(depth_tex, uv).r;
		if (raw <= 0.000001) continue;                // sky
		vec3 there = view_at(uv, raw, INV_PROJECTION_MATRIX);
		if ((INV_VIEW_MATRIX * vec4(there, 1.0)).y < surface_y + 0.05 + 0.003 * length(there)) continue;   // the bed seen through the water; far depths are coarse
		float gap = there.z - at.z;
		if (gap > 0.0 && gap < stride * 2.0 + 0.5) {
			// home in on where the ray goes behind it, or neighbouring pixels stop at different guesses: grain
			vec3 back = at - ray * stride / 1.22;
			for (int j = 0; j < 5; j++) {
				vec3 mid = (back + at) * 0.5;
				vec4 cm = PROJECTION_MATRIX * vec4(mid, 1.0);
				vec2 um = cm.xy / cm.w * 0.5 + 0.5;
				float rm = texture(depth_tex, um).r;
				if (rm > 0.000001 && view_at(um, rm, INV_PROJECTION_MATRIX).z > mid.z) { at = mid; uv = um; } else back = mid;
			}
			vec2 e = vec2(1.0, smoothstep(0.0, 0.08, uv.y) * smoothstep(0.0, 0.05, 1.0 - uv.y));      // (the sides fold over, below)
			hit = vec4(textureLod(screen_tex, uv, clamp(max((rough - 0.2) * 6.0, sweep - 1.0), 0.0, 4.0)).rgb, e.x * e.y);
			break;
		}
	}

	// the sky itself, as drawn on screen (real clouds, stars); rougher water blurs past what the screen's mips can do
	if (hit.a <= 0.0) {
		vec2 uv = sky_uv;
		uv.x = 1.0 - abs(1.0 - mod(uv.x, 2.0));       // past the sides: folded back; clouds are forgiving, a fade is not
		if (far.w > 0.0 && uv.y > 0.0 && uv.y < 1.0 && texture(depth_tex, uv).r <= 0.000001) {
			float e = smoothstep(0.0, 0.3, uv.y);              // (0 is the top of the screen)
			vec3 s = textureLod(screen_tex, uv, clamp(max(rough * 8.0, sweep + 0.5), 0.0, 6.0)).rgb;
			hit = vec4(min(s, vec3(1.5)), e * (1.0 - smoothstep(0.30, 0.50, rough)));   // the sun's own glitter comes from light()
		} else if (far.w > 0.0 && uv.y > 0.0 && uv.y < 1.0 && (sky_uv.x < 0.0 || sky_uv.x > 1.0)) {
			// out at the side, and folded back there is a bank: take it for the bank that stands out of the picture. The bright
			// sky instead drew pale strips down both edges of every wooded river.
			hit = vec4(min(textureLod(screen_tex, uv, 2.5).rgb, vec3(1.0)), 0.9);
		}
	}

	// ---- foam: a thin lap line at the shore, whitecaps where a windy sea folds
	vec2 fw = world + (vec2(noise(world * 0.9 + TIME * 0.1), noise(world * 0.9 + 17.0 - TIME * 0.1)) - 0.5) * 0.7;
	mat2 turn = mat2(vec2(0.8, 0.6), vec2(-0.6, 0.8));
	float lace = noise(turn * fw * 1.7) * 0.4 + noise(turn * turn * fw * 4.3 - TIME * 0.2) * 0.3 + noise(fw * 11.0) * 0.18 + noise(turn * fw * 27.0) * 0.12;
	float lap = (1.0 - smoothstep(0.0, 0.10 + 0.25 * sea * smoothstep(2.0, 12.0, water_wind), edge_depth + (lace - 0.5) * 0.12)) * mix(0.35, 0.8, sea) * (1.0 - 0.75 * river);      // (a river's edge drew a chalk line)
	float cap = smoothstep(0.0, 0.35, folds - (1.0 - lace) * 0.75 + 0.2) * smoothstep(0.02, 0.2, folds);   // solid when young, lace as it dies
	cap = max(cap, smoothstep(0.0, 0.35, breakers.x - (1.0 - lace) * 0.75 + 0.1));
	cap = max(cap, 0.7 * smoothstep(0.0, 0.4, breakers.y - (1.0 - lace) * 1.05 + 0.22) * smoothstep(0.03, 0.2, breakers.y));
	if (running > 0.0) {
		// white water over the steep stretches, and a few small clots on any river: the eye follows them downstream
		vec2 pa = world - slide_a, pb = world - slide_b;
		float crest = standing(world, speed, wild).x / max(0.055 * speed * speed, 0.01);      // about -0.5 .. 0.5
		// how much of the surface is white here: the waves' tops and some stretches, never the whole river
		float cover = wild * clamp(0.16 + 0.8 * crest + 0.9 * (wrapped(world / 8.0 + 3.0, 512.0) - 0.45), 0.0, 0.66);
		cover = max(cover * (1.0 - 0.5 * calm), broken * 0.95);
		// (each copy's foam by itself, then the mix: mixing the patterns first thinned the foam at every change-over)
		cap = max(cap, river_foam(pa, world, cover, foot) * first + river_foam(pb, world, cover, foot) * (1.0 - first));
	}
	float foam = clamp(max(lap * smoothstep(0.35, 0.6, lace), cap), 0.0, 1.0) * 0.9;
	// far off the caps are smaller than a pixel: only their share of white is left (Monahan)
	foam = max(foam, clamp(3.8e-6 * pow(wind, 3.4) * 2.0, 0.0, 0.10) * smoothstep(100.0, 500.0, dist) * smoothstep(60.0, 900.0, room.x));

	ALBEDO = mix(scatter * (1.0 - through) * (1.0 - fresnel), vec3(0.60, 0.63, 0.63) * (0.72 + 0.5 * lace), foam);
	BACKLIGHT = vec3(0.004, 0.075, 0.060) * thin * thin * (1.0 - foam);
	EMISSION = (bottom * through * (1.0 - fresnel) + mix(night_sky, hit.rgb, hit.a) * fresnel) * (1.0 - foam);
	white = foam;
	SPECULAR = 0.354 * sqrt(1.0 - hit.a) * (1.0 - foam);   // F0 0.02; Godot derives the grazing reflection from it too
	ROUGHNESS = mix(clamp(rough, 0.04, 0.6), 0.9, foam);
	METALLIC = 0.0;
	ALPHA = smoothstep(0.0, 0.05, edge_depth);
}

// The sun (and moon, lamps): as the engine's, but the glitter does not depend on SPECULAR, which here only fades the
// reflection map where the screen gave a better reflection.
void light() {
	float nl = clamp(dot(NORMAL, LIGHT), 0.0, 1.0), nv = max(dot(NORMAL, VIEW), 0.001);
	vec3 h = normalize(LIGHT + VIEW);
	float nh = clamp(dot(NORMAL, h), 0.0, 1.0), lh = clamp(dot(LIGHT, h), 0.0, 1.0);
	DIFFUSE_LIGHT += LIGHT_COLOR * ATTENUATION * (nl + BACKLIGHT * (1.0 - nl)) / PI;
	float a = ROUGHNESS * ROUGHNESS, d = nh * nh * (a * a - 1.0) + 1.0;
	float spread = a * a / (PI * d * d);
	float shade = 0.5 / max(mix(2.0 * nl * nv, nl + nv, a), 0.001);
	float there = LIGHT_IS_DIRECTIONAL && LIGHT_COLOR.r > LIGHT_COLOR.b * 1.02 ? sun_up : 1.0;      // (the moon is blue)
	SPECULAR_LIGHT += there * LIGHT_COLOR * ATTENUATION * nl * spread * shade * (0.02 + 0.98 * pow(1.0 - lh, 5.0)) * (1.0 - white) * SPECULAR_AMOUNT;
}
