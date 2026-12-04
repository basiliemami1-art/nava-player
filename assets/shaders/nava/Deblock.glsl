//!HOOK LUMA
//!BIND HOOKED
//!DESC Nava native luma deblocking
// Soften small discontinuities across block boundaries only when both adjacent
// interiors are smooth. Preserve strong edges (text, facial features) and chroma.
float correction(float p, float across, float inside, float farSide) {
    float edge = across - p;
    float size = abs(edge);
    float interior = max(abs(inside - p), abs(farSide - across));
    float weight = smoothstep(0.005, 0.016, size) * (1.0 - smoothstep(0.035, 0.075, size));
    return edge * weight * (1.0 - smoothstep(size * 0.18, size * 0.65 + 0.0001, interior));
}
vec4 hook() {
    vec4 c = HOOKED_tex(HOOKED_pos);
    vec2 phase = mod(floor(HOOKED_pos * HOOKED_size), 8.0);
    vec2 side = step(vec2(7.0), phase) - (1.0 - step(vec2(1.0), phase));
    float d = 0.0;
    if (side.x != 0.0) {
        vec2 v = vec2(side.x, 0.0);
        d += correction(c.r, HOOKED_tex(HOOKED_pos + HOOKED_pt * v).r, HOOKED_tex(HOOKED_pos - HOOKED_pt * v).r, HOOKED_tex(HOOKED_pos + 2.0 * HOOKED_pt * v).r);
    }
    if (side.y != 0.0) {
        vec2 v = vec2(0.0, side.y);
        d += correction(c.r, HOOKED_tex(HOOKED_pos + HOOKED_pt * v).r, HOOKED_tex(HOOKED_pos - HOOKED_pt * v).r, HOOKED_tex(HOOKED_pos + 2.0 * HOOKED_pt * v).r);
    }
    c.r = clamp(c.r + 0.22 * d, 0.0, 1.0);
    return c;
}
