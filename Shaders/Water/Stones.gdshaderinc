// Every boulder of the mountain rivers, worked out from its 4 m square's hash exactly as Game/World/RiverStones.cs does
// (change one, change both), so the water can break round it.
uint stone_mix(uint h) {
	h = h * 747796405u + 2891336453u;
	h = ((h >> ((h >> 28u) + 4u)) ^ h) * 277803737u;
	return (h >> 22u) ^ h;
}

// Foam (share of the surface) from the boulders near a point: a pillow on the upstream side, two ragged lines trailing off
// the shoulders, churned water between them. And how still the water lies in their lee (calm).
// world: metres, wrapped at 4096; dir: downstream; deep: the water here (m); across: how broad it is.
float stones_foam(vec2 world, vec2 dir, float speed, float deep, float stony, float across, out float calm) {
	calm = 0.0;
	float foam = 0.0;
	vec2 base = floor(world / 4.0);
	for (int j = -1; j <= 1; j++)
		for (int i = -1; i <= 1; i++) {
			vec2 c = base + vec2(float(i), float(j));
			uvec2 k = uvec2(ivec2(mod(c, 1024.0)));
			uint h = stone_mix(k.x | (k.y << 10u));
			if ((h & 255u) >= 100u) continue;
			float s = float((h >> 20u) & 255u) / 255.0;
			float r = (0.35 + 1.10 * s * s * s) * (0.45 + 0.55 * stony) * clamp(across / 14.0, 0.35, 1.0);
			float out_of = smoothstep(-0.22, 0.10, r * 0.75 - deep);       // does it come up to the surface?
			if (out_of <= 0.0) continue;
			vec2 at = c * 4.0 + 0.6 + vec2(float((h >> 8u) & 63u), float((h >> 14u) & 63u)) / 63.0 * 2.8;
			vec2 d = world - at;
			float along = dot(d, dir), side = abs(dot(d, vec2(-dir.y, dir.x)));
			float q = length(d) - r * 0.9;
			float reach = min(0.8 + r * 2.6, 3.6);
			float pillow = exp(-pow(max(q, 0.0) / (0.10 + 0.14 * r), 2.0)) * smoothstep(r * 0.7, -r * 0.5, along) * smoothstep(-0.45 * r, 0.0, q);
			float run = clamp(along / reach, 0.0, 1.0), open = step(0.0, along) * (1.0 - run) * (1.0 - run * 0.4);
			float w = r * 0.85 + along * 0.16;
			float lines = exp(-pow((side - w) / (0.09 + 0.10 * r + 0.07 * along), 2.0)) * open;
			float lee = (1.0 - smoothstep(w * 0.5, w, side)) * open;
			foam = max(foam, out_of * max(max(pillow, lines * 0.85), lee * 0.42));
			calm = max(calm, out_of * max(lee, smoothstep(r * 0.8, r * 0.1, q)));      // (nor may a wave wash over its top)
		}
	return foam * smoothstep(0.35, 1.5, speed);
}
