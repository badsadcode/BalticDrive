// What makes a crown read as a living tree instead of flat green cards (D136, Tom: "the foliage looks very uniform").
// Shared by the 3D crowns (Canopy) and the impostors, so a tree keeps its colour when it turns into a picture.

// Each tree a little different: brightness ±9 %, a shift between yellow-green and blue-green, from where it stands.
vec3 tree_variation(vec3 base) {
	vec2 p = floor(base.xz * 2.0);
	float a = fract(sin(dot(p, vec2(12.9898, 78.233))) * 43758.5453);
	float b = fract(sin(dot(p, vec2(39.3468, 11.135))) * 24634.6345);
	float bright = 0.91 + 0.18 * a;
	vec3 hue = mix(vec3(1.06, 1.02, 0.84), vec3(0.92, 1.0, 1.08), b);   // warmer ↔ cooler green
	return bright * hue;
}
