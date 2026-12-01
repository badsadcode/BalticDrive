// The whole tree bends in the wind (D136): Lumen's trees have their branches in the wood surface and their leaves
// in the foliage surface, so both must move together or the crown slides off its branches. Bend grows with the
// square of the height (the trunk stays rooted); the leaves get a faint rustle on top (leaves = true).
// Needs WindSway.gdshaderinc.
vec3 tree_sway(vec3 base, vec3 wp, bool leaves) {
    if (wind.y <= 0.0) return vec3(0.0);
    float h = clamp((wp.y - base.y) / 14.0, 0.0, 1.0);
    float phase = base.x * 0.13 + base.z * 0.17;
    vec3 offset;
    if (wind_sim()) {
        // Round 27: the crown leans with the shared gusts (WindSway) and swings slowly as a whole (~0.25 Hz)
        vec3 b = wind_bend(base.xz, phase, 1.0, 0.2 + 0.08 * fract(phase));
        offset = vec3(b.x, 0.0, b.z) * h * h * 3.4;
        if (leaves) offset += vec3(sin(TIME * 4.3 + phase + wp.y * 0.7), 0.0, cos(TIME * 3.7 + phase + wp.x * 0.5)) * 0.035 * h * wind_field.y;
    } else {
        float sway = h * h * (0.12 + 0.3 * wind.y) * (0.7 + 0.3 * wind.w);
        offset = vec3(wind.x, 0.0, wind.z) * sway * (0.65 + 0.35 * sin(TIME * (0.9 + 0.3 * wind.y) + phase));
        if (leaves) offset += vec3(sin(TIME * 2.1 + phase + wp.y), 0.0, cos(TIME * 1.7 + phase)) * 0.035 * h * (0.3 + wind.y);
    }
    return offset;
}
