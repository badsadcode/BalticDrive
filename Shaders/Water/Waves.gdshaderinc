// The waves as the water shader sees them (D140): four cascades computed on the GPU each frame (Game/World/WaveField.cs,
// Fft/*.glsl) for the open sea in the wind now. Smaller waters take from each only what they have room to raise.
uniform sampler2DArray wave_move : repeat_enable, filter_linear_mipmap;                // sideways x, height, sideways z, foam
uniform sampler2DArray wave_slope : repeat_enable, filter_linear_mipmap_anisotropic;   // slope x, z, their square, fold
uniform vec4 wave_tile = vec4(397.0, 83.0, 17.3, 4.1);   // tile sizes (m)
uniform vec4 wave_at[4];                                  // the scene's origin in each tile: plain xy, turned zw
uniform vec3 wave_turn = vec3(0.9, 0.435, 1.618);         // the second sample's cos, sin, scale
uniform float water_wind = 5.0;                           // m/s
uniform vec2 wind_dir = vec2(0.86, 0.51);

// The spectrum's peak wave number for a wind (m/s) and a fetch (m) (JONSWAP, capped at a fully grown sea).
float peak_k(float wind, float fetch) {
	float u = max(wind, 0.6);
	float f = max(3.5 * 9.81 / u * pow(9.81 * max(fetch, 5.0) / (u * u), -0.33), 1.28 / u);
	return min(4.0243 * f * f, 22.0);      // (2 pi f)^2 / g
}
// How much of each cascade this water has (1 on the open sea).
vec4 wave_share(float fetch, float depth) {
	const vec4 k = vec4(0.11, 0.57, 2.9, 12.6);           // a typical wave of each
	float here = peak_k(water_wind, fetch), open = peak_k(water_wind, 1e5);
	vec4 s = min(exp(-0.625 * (here * here - open * open) / (k * k)), vec4(1.0));
	return s * (1.0 - exp(-k * max(depth, 0.02) * 3.0));  // shallows flatten the long ones
}
vec2 wave_uv1(vec2 p, int c) { return p / wave_tile[c] + wave_at[c].xy; }
vec2 wave_uv2(vec2 p, int c) {
	return vec2(wave_turn.x * p.x - wave_turn.y * p.y, wave_turn.y * p.x + wave_turn.x * p.y) / (wave_tile[c] * wave_turn.z) + wave_at[c].zw;
}
vec2 wave_unturn(vec2 v) { return vec2(wave_turn.x * v.x + wave_turn.y * v.y, -wave_turn.y * v.x + wave_turn.x * v.y); }
