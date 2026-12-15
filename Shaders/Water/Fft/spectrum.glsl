#[compute]
#version 450
// The waves, step 1 (Game/World/WaveField.cs; adapted from Thornwake's FFT ocean): the wind sea's spectrum now, for each
// of four cascades (layer = tile size). Every texel is one wave: its random amplitude (noise) times how much of it this
// wind raises. Worked out afresh each frame, so the wind can change smoothly. Out, two complex fields per texel, in
// layers c and c + 4 (each pair is one inverse FFT of two real fields at once):
//   A = (Dx + i Dz, h + i dh/dx)   B = (dh/dz + i dDx/dx, dDz/dz + i dDx/dz),  D = +i k/|k| h (crests pinch)
layout(local_size_x = 16, local_size_y = 16, local_size_z = 1) in;
layout(set = 0, binding = 0, rgba32f) uniform readonly image2DArray noise_img;   // two Gaussians in xy
layout(set = 0, binding = 1, rgba32f) uniform writeonly image2DArray spec_img;
layout(push_constant, std430) uniform Params {
	vec4 sizes;    // tile size per cascade (m)
	vec4 shortest; // the shortest wave of each cascade (m); the longest is the one before's shortest
	vec4 now;      // time (s), N, loop period (s), wind (m/s)
	vec4 wind;     // direction x, z; fetch (m)
} pc;
const float TAU = 6.28318530718;
vec2 cmul(vec2 a, vec2 b) { return vec2(a.x * b.x - a.y * b.y, a.x * b.y + a.y * b.x); }
vec2 mul_i(vec2 a) { return vec2(-a.y, a.x); }

// Energy per d2k. In a wind sea every octave of waves is about equally steep up to the peak (Cox & Munk: total slope
// variance 0.003 + 0.00512 U, over about 9 units of ln k); around the peak it piles up (JONSWAP), beyond it nothing.
float energy(vec2 k, float kp) {
	float kl = length(k), u = pc.now.w;
	float v = (0.003 + 0.00512 * u) / 9.0 * exp(-1.25 * kp * kp / (kl * kl));
	float r = log(kl / kp) / 0.35;
	v *= 1.0 + 2.2 * exp(-r * r);
	v *= mix(0.06, 1.0, smoothstep(0.4, 3.0, u + 1.5 / (1.0 + kl)));   // a light air leaves the small ones asleep
	// the big ones run with the wind, the small ones nearly every way
	float s = 0.6 + 9.0 * pow(min(1.0, kp / kl), 0.75);
	float c = dot(k / kl, pc.wind.xy);
	float d = pow(max(0.5 + 0.5 * c, 1e-5), s) * sqrt(s + 0.25) / 3.5449;
	return v * d / (kl * kl * kl * kl);
}

void main() {
	ivec3 id = ivec3(gl_GlobalInvocationID);
	int n = int(pc.now.y), c = id.z;
	float size = pc.sizes[c], dk = TAU / size;
	vec2 k = dk * vec2(id.xy - n / 2);
	float kl = length(k);
	vec2 h = vec2(0.0);
	float k_min = c == 0 ? 0.0 : TAU / pc.shortest[c - 1], k_max = TAU / pc.shortest[c];
	if (kl > 1e-6 && kl > k_min && kl <= k_max && id.x > 0 && id.y > 0) {
		float u = max(pc.now.w, 0.6);
		float fp = max(3.5 * 9.81 / u * pow(9.81 * pc.wind.z / (u * u), -0.33), 1.28 / u);
		float kp = 4.0243 * fp * fp;
		vec2 a = imageLoad(noise_img, id).xy * sqrt(energy(k, kp) * dk * dk * 0.25);
		vec2 b = imageLoad(noise_img, ivec3(n - id.x, n - id.y, c)).xy * sqrt(energy(-k, kp) * dk * dk * 0.25);
		// Frequencies rounded to whole multiples of 2pi / period: the sea loops exactly, so the time can wrap.
		float base = TAU / pc.now.z;
		float omega = floor(sqrt(9.81 * kl + 7.4e-5 * kl * kl * kl) / base) * base;
		float phase = omega * pc.now.x;
		vec2 e = vec2(cos(phase), sin(phase));
		h = cmul(a, vec2(e.x, -e.y)) + cmul(vec2(b.x, -b.y), e);      // each wave runs along its k
	}
	vec2 kn = kl > 1e-6 ? k / kl : vec2(0.0);
	vec2 ih = mul_i(h);
	imageStore(spec_img, id, vec4(ih * kn.x + mul_i(ih * kn.y), h + mul_i(ih * k.x)));
	imageStore(spec_img, ivec3(id.xy, c + 4), vec4(ih * k.y + mul_i(-h * k.x * kn.x), -h * k.y * kn.y + mul_i(-h * k.x * kn.y)));
}
