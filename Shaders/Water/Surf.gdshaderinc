// Surf on the open sea's beaches (D142). Each wave slows down as the water gets shallower (c = sqrt(g h)), so waves close
// up and swing round to face the beach; it grows, and where it is too tall for its depth it breaks: a steep white front
// with a foamy trail, shrinking shoreward. What is left runs up the sand and slides back.
// shore = (metres out to sea, the way out x, z, how open the coast is), from Game/World/Shores.cs.
uniform float surf_time = 0.0;          // seconds, looping at 600 (a whole number of waves)
const float SURF_T = 6.0;               // seconds between waves

float surf_depth(float off) { return min(0.12 * pow(max(off, 0.0), 0.6667), 3.0); }      // (Shores.Depth)
float surf_size(float open) { return (0.08 + 0.07 * water_wind) * open; }               // height far out (m)

// Phase in waves at a point: grows with time, and by the time a wave needs from there to the shore.
float surf_phase(vec2 world, float off) {
	float wobble = (wrapped(world / 64.0 + 2.0, 64.0) - 0.5) * 1.1 + (wrapped(world / 256.0 + 1.0, 16.0) - 0.5) * 1.6 + (wrapped(world / 16.0 + 11.0, 256.0) - 0.5) * 0.22;
	return surf_time / SURF_T + 1.38 * pow(max(off, 0.0), 0.6667) / SURF_T + wobble;
}
// Wave number n's height here before the bottom limits it: every wave differs, and along its crest too.
float surf_height(vec2 world, float off, float open, float n) {
	float k = mod(n, 100.0);
	float g = mix(0.4, 1.1, hash(vec2(k, 3.0))) * (0.3 + 1.3 * wrapped(world / 32.0 + floor(vec2(hash(vec2(k, 5.0)), hash(vec2(k, 8.0))) * 128.0), 128.0));
	return surf_size(open) * g * (1.0 - smoothstep(60.0, 115.0, off)) * (1.0 + 0.4 * smoothstep(55.0, 25.0, off));
}
// Surface height from the surf. foam: x fresh white water, y what it leaves behind (lace).
float surf(vec2 world, float off, float open, out vec2 foam) {
	foam = vec2(0.0);
	if (open < 0.02 || off > 118.0) return 0.0;
	float ph = surf_phase(world, off), n = floor(ph), p = ph - n;        // p: 0 on the crest, growing behind it
	float limit = 0.75 * surf_depth(off);
	float here = surf_height(world, off, open, n), next = surf_height(world, off, open, n + 1.0);
	float steep = smoothstep(60.0, 12.0, off);
	float back = pow(max(0.0, 1.0 - p / 0.85), mix(1.3, 2.0, steep));
	float front = smoothstep(mix(0.45, 0.86, steep), 1.0, p);            // the face of the one coming next
	float h1 = min(here, limit), h2 = min(next, limit);
	float y = h1 * back + h2 * front - 0.22 * mix(h1, h2, p);
	float broke1 = smoothstep(0.75, 1.15, here / max(limit, 0.02)), broke2 = smoothstep(0.75, 1.15, next / max(limit, 0.02));
	// a crest doesn't break all along at once: it spills here and there, in a gale nearly everywhere
	float all = 0.75 * smoothstep(0.35, 1.1, surf_size(open));
	broke1 *= smoothstep(0.42, 0.62, wrapped(world / 16.0 + floor(hash(vec2(mod(n, 100.0), 13.0)) * 256.0), 256.0) + all);
	broke2 *= smoothstep(0.42, 0.62, wrapped(world / 16.0 + floor(hash(vec2(mod(n + 1.0, 100.0), 13.0)) * 256.0), 256.0) + all);
	foam.x = max(broke1 * (1.0 - smoothstep(0.0, 0.07, p)), broke2 * smoothstep(0.93, 0.985, p)) * smoothstep(0.1, 0.35, surf_size(open));
	foam.y = broke1 * exp(-p * 3.2) * smoothstep(0.08, 0.3, surf_size(open));
	// the run-up, in step with the wave reaching the shore: quick up, slow back
	if (off < 40.0) {
		float s = surf_phase(world, 0.0), m = floor(s), q = s - m;
		float run = q < 0.3 ? sin(q / 0.3 * 1.5708) : 0.5 + 0.5 * cos((q - 0.3) / 0.7 * 3.14159);
		y += 0.36 * surf_height(world, 0.0, open, m) * run * exp(-max(off, 0.0) / 9.0);
		foam.y = max(foam.y, (1.0 - smoothstep(2.0, 12.0, off)) * exp(-q * 2.6) * 0.65 * smoothstep(0.05, 0.25, surf_size(open)));
	}
	return y;
}
