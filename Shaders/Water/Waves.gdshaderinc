// The waves (D139): a wind-sea spectrum as a sum of WAVES sine waves, from 70 m swell to 15 cm ripples, each moving at
// its own deep-water speed. The same maths on the CPU: Game/World/Waters.cs (which also sends the phases, worked out in
// doubles for the moving origin). How big each wave is follows the wind and the room it has had to grow (the fetch:
// the Baltic, a lake, a pond). Slopes rather than heights carry the look: in a wind sea every octave of waves is about
// equally steep (Cox & Munk: total slope variance 0.003 + 0.00512 U), up to the peak, above which there's nothing.
const int WAVES = 28;
uniform vec4 wave[WAVES];       // direction x, z; wave number k (rad/m); phase at the scene's origin now
uniform float water_wind = 5.0; // m/s

// The spectrum's peak wave number for a wind (m/s) and a fetch (m) (JONSWAP, capped at a fully grown sea).
float peak_k(float wind, float fetch) {
	float u = max(wind, 0.6);
	float f = max(3.5 * 9.81 / u * pow(9.81 * max(fetch, 5.0) / (u * u), -0.33), 1.28 / u) ;
	return 4.0243 * f * f;      // (2 pi f)^2 / g
}
// Slope amplitude of one wave. Neighbours in the sum are a step of ln k = 0.22 apart.
float wave_steep(float k, float kp, float wind) {
	float variance = (0.003 + 0.00512 * wind) * 0.22 / 9.0;
	float grown = exp(-1.25 * (kp * kp) / (k * k));                 // nothing much longer than the peak
	grown *= 1.0 + 2.2 * exp(-pow(log(k / kp) / 0.35, 2.0));            // a young sea piles up at its peak (JONSWAP)
	float ripple = smoothstep(0.4, 3.0, wind + 1.5 / (1.0 + k));      // a light air leaves the small ones asleep
	return sqrt(2.0 * variance * grown) * mix(0.25, 1.0, ripple);
}
