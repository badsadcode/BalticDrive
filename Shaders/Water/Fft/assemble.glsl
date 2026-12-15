#[compute]
#version 450
// The waves, step 3 (Game/World/WaveField.cs; adapted from Thornwake): what the water shader samples, per cascade:
//   move  = (Dx, height, Dz, foam)    slope = (dh/dx, dh/dz on the pinched surface, their square, fold)
// The square is kept so that its average in the smaller mipmaps tells how rough the averaged-away waves leave the water.
// Foam is born where the surface folds and lingers, drifting with the wind (its own pair of textures, last and next).
layout(local_size_x = 16, local_size_y = 16, local_size_z = 1) in;
layout(set = 0, binding = 0, rgba32f) uniform readonly image2DArray spec_img;
layout(set = 0, binding = 1, rgba16f) uniform writeonly image2DArray move_img;
layout(set = 0, binding = 2, rgba16f) uniform writeonly image2DArray slope_img;
layout(set = 0, binding = 3, r16f) uniform readonly image2DArray foam_prev;
layout(set = 0, binding = 4, r16f) uniform writeonly image2DArray foam_next;
layout(push_constant, std430) uniform Params {
	vec4 sizes;  // tile size per cascade (m)
	vec4 drift;  // foam drift this frame (m) x, z; choppiness; N
	vec4 foam;   // the fold it is born at; gain; share kept this frame
} pc;

float foam_at(ivec2 p, int c, int n) { return imageLoad(foam_prev, ivec3(((p % n) + n) % n, c)).r; }

void main() {
	ivec3 id = ivec3(gl_GlobalInvocationID);
	int n = int(pc.drift.w);
	float sgn = ((id.x + id.y) & 1) == 0 ? 1.0 : -1.0;             // the centred spectrum
	vec4 a = imageLoad(spec_img, id) * sgn, b = imageLoad(spec_img, ivec3(id.xy, id.z + 4)) * sgn;
	float chop = pc.drift.z, dxx = chop * b.y, dzz = chop * b.z, dxz = chop * b.w;
	float fold = (1.0 + dxx) * (1.0 + dzz) - dxz * dxz;
	vec2 src = vec2(id.xy) - pc.drift.xy * float(n) / pc.sizes[id.z];
	ivec2 s0 = ivec2(floor(src));
	vec2 f = src - vec2(s0);
	float prev = mix(mix(foam_at(s0, id.z, n), foam_at(s0 + ivec2(1, 0), id.z, n), f.x),
		mix(foam_at(s0 + ivec2(0, 1), id.z, n), foam_at(s0 + ivec2(1, 1), id.z, n), f.x), f.y);
	float foam = max(prev * pc.foam.z, clamp((pc.foam.x - fold) * pc.foam.y, 0.0, 1.0));
	vec2 slope = clamp(vec2(a.w, b.x) / max(vec2(1.0 + dxx, 1.0 + dzz), 0.35), -2.0, 2.0);
	imageStore(foam_next, id, vec4(foam));
	imageStore(move_img, id, vec4(chop * a.x, a.z, chop * a.y, foam));
	imageStore(slope_img, id, vec4(slope, dot(slope, slope), fold));
}
