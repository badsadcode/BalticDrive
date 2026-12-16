// Running water (D146; the recipe is our River project's, worked out here without textures). flow = the current east and
// south (m/s), the fall (m per m): Game/World/Rivers.cs. Everything the water carries (ripples, foam, flecks) is drawn twice,
// each copy sliding downstream for a while and fading out as the other fades in, so it travels for ever without
// stretching; what stands still over the bed (waves in a rapid) doesn't slide.
const float CARRY = 2.6;            // seconds a copy travels
// Each time a copy starts again (unseen: its weight is 0 then) it looks elsewhere in the pattern, or the same foam would
// come back every CARRY seconds.
vec2 elsewhere(float turn) { return 97.0 * fract(turn * vec2(0.7548777, 0.5698403)); }

// Value noise with its slope: x height 0..1, yz its rise per unit of p. Repeats every `cells`.
vec3 noise_slope(vec2 p, float cells) {
	vec2 i = floor(p), f = fract(p), u = f * f * (3.0 - 2.0 * f), du = 6.0 * f * (1.0 - f);
	vec2 a = mod(i, cells), b = mod(i + 1.0, cells);
	float h00 = hash(a), h10 = hash(vec2(b.x, a.y)), h01 = hash(vec2(a.x, b.y)), h11 = hash(b);
	float k = h00 - h10 - h01 + h11;
	return vec3(h00 + (h10 - h00) * u.x + (h01 - h00) * u.y + k * u.x * u.y, du * vec2(h10 - h00 + k * u.y, h01 - h00 + k * u.x));
}
// The two copies: where each looks (offsets in metres), and the first one's weight.
float carried_by(vec2 run, vec2 world, out vec2 a, out vec2 b) {
	float v = length(run);
	vec2 go = run * min(1.0, 2.2 / max(v, 0.01));       // textures never race: they would smear
	float t = TIME / CARRY + wrapped(world / 32.0 + 5.0, 128.0);       // (not everywhere at the same moment, or the whole river pulses)
	float p = fract(t), q = fract(t + 0.5);
	a = go * (p - 0.5) * CARRY + elsewhere(floor(t)); b = go * (q - 0.5) * CARRY + elsewhere(floor(t + 0.5) + 0.37);
	return 1.0 - abs(2.0 * p - 1.0);
}
// 0 a quiet river .. 1 white water.
float rapid(float v, float fall) { return smoothstep(0.0025, 0.0125, fall) * smoothstep(0.8, 1.9, v); }

// Foam on running water: clots torn into bubbles, dense and white at the heart, thin and see-through at the edge. cover is
// the share of the surface under it; a quiet river has a few small clots in loose rafts.
// world: the rafts keep their places (or they would come and go with each change-over); the clots drift through them.
float river_foam(vec2 p, vec2 world, float cover, float foot) {
	float raft = smoothstep(0.55, 0.85, wrapped(world / 16.0 + 2.0, 256.0)) * 0.13 * (1.0 - smoothstep(0.03, 0.09, foot));
	float c = max(cover, raft);
	if (c < 0.01) return 0.0;
	float fine = 1.0 - smoothstep(0.03, 0.15, foot);                 // (far off, bubbles are only a tone)
	float n = wrapped(p / 1.0 + 1.0, 4096.0) * 0.36 + wrapped(p / 0.5 + 9.0, 8192.0) * 0.24 + wrapped(p / 0.125 + 5.0, 32768.0) * 0.24
		+ mix(0.5, wrapped(p / 0.03125 + 3.0, 131072.0), fine) * 0.16;
	n = smoothstep(0.24, 0.76, n);                                   // spread evenly, so c is really the share
	float body = clamp((n - (1.0 - c)) / 0.34, 0.0, 1.0);
	float holes = mix(0.75, smoothstep(0.25, 0.60, wrapped(p / 0.0625 + 6.0, 65536.0)), fine);      // bubbles
	return mix(body * holes * 0.75, 0.92, smoothstep(0.55, 1.0, body)) * smoothstep(0.0, 0.25, body);
}

// The ripples a current makes by itself, wind or none: finer ones are left out as a pixel grows (foot, metres) and come back
// as roughness (lost).
vec2 current_ripples(vec2 p, float foot, inout float lost) {
	vec2 s = vec2(0.0);
	float size = 2.0, steep = 0.055, cells = 2048.0;
	for (int i = 0; i < 4; i++) {
		float seen = 1.0 - smoothstep(0.12, 0.45, foot / size);
		if (seen > 0.0) s += noise_slope(p / size + float(i) * 13.0, cells).yz * steep * seen;
		lost += steep * steep * 0.5 * (1.0 - seen * seen);
		size *= 0.5; cells *= 2.0; steep *= 1.08;
	}
	return s;
}
// Waves that stand over the stones of a fast stretch: height and slope (m). Their length follows the speed (2 pi v v / g).
vec3 standing(vec2 world, float v, float wild) {
	if (wild <= 0.0) return vec3(0.0);
	float tall = 0.055 * v * v * wild;
	float breathe = 0.12 * sin(TIME * 2.1 + world.x * 0.7) + 0.1 * sin(TIME * 3.3 + world.y * 0.9);
	vec3 big = noise_slope(world / 4.0 + breathe * 0.4, 1024.0), small = noise_slope(world / 2.0 + 7.0 - breathe * 0.5, 2048.0);
	return vec3((big.x - 0.5) * 1.3 + (small.x - 0.5) * 0.7, big.yz * 1.3 / 4.0 + small.yz * 0.7 / 2.0) * tall;
}
