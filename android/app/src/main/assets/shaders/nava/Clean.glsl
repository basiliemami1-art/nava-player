//!HOOK MAIN
//!BIND HOOKED
//!DESC Nava clean (blocks and noise away, detail back, at the size of the film)
// Works on finished colours, so the frames can stay on the graphics chip. Stores nothing below zero: the same on every chip.
#define BLOCKS 0.6 //@
#define NOISE 0.5 //@
#define ALIKE 700.0 //@
#define DETAIL 0.6 //@
#define DEPTH 0.15 //@
float bright(vec3 c) { return dot(c, vec3(0.2126, 0.7152, 0.0722)); }
// the step between two blocks is smoothed only where both sides are calm: an edge of the picture is not a step
vec3 seam(vec3 c, vec2 dir, float near) {
    vec3 across = HOOKED_texOff(dir * near).rgb, beyond = HOOKED_texOff(dir * (near + 1.0)).rgb, inside = HOOKED_texOff(-dir).rgb;
    vec3 edge = near > 1.5 ? HOOKED_texOff(dir).rgb : c;
    float jump = bright(across) - bright(edge), size = abs(jump);
    float calm = max(abs(bright(beyond) - bright(across)), abs(bright(inside) - bright(c)));
    float w = smoothstep(0.004, 0.012, size) * (1.0 - smoothstep(0.05, 0.10, size)) * (1.0 - smoothstep(size * 0.25, size * 0.8 + 0.0001, calm));
    return (across - edge) * w * (near > 1.5 ? 0.18 : 0.40);
}
vec4 hook() {
    vec4 whole = HOOKED_texOff(vec2(0.0)); vec3 c = whole.rgb, sum = c, near = c * 4.0, far = vec3(0.0); float all = 1.0, own = bright(c), low = own, high = own;
    vec2 at[12];
    at[0] = vec2(-1.0, 0.0); at[1] = vec2(1.0, 0.0); at[2] = vec2(0.0, -1.0); at[3] = vec2(0.0, 1.0);
    at[4] = vec2(-1.0, -1.0); at[5] = vec2(1.0, -1.0); at[6] = vec2(-1.0, 1.0); at[7] = vec2(1.0, 1.0);
    at[8] = vec2(-2.0, 0.0); at[9] = vec2(2.0, 0.0); at[10] = vec2(0.0, -2.0); at[11] = vec2(0.0, 2.0);
    for (int i = 0; i < 12; i++) {
        vec3 n = HOOKED_texOff(at[i]).rgb, d = n - c; float y = bright(d);
        // brightness decides; colour may differ a little more, its noise is coarser
        float w = exp(-(y * y * 3.0 + dot(d, d) * 0.35) * ALIKE) * (i < 4 ? 1.0 : i < 8 ? 0.7 : 0.45);
        sum += n * w; all += w;
        if (i < 8) { near += n * (i < 4 ? 2.0 : 1.0); low = min(low, own + y); high = max(high, own + y); } else far += n;
    }
    vec3 r = mix(c, sum / all, NOISE);
    vec2 phase = mod(floor(HOOKED_pos * HOOKED_size), 8.0);
    if (phase.x < 0.5) r += seam(c, vec2(-1.0, 0.0), 1.0) * BLOCKS; else if (phase.x > 6.5) r += seam(c, vec2(1.0, 0.0), 1.0) * BLOCKS;
    else if (phase.x < 1.5) r += seam(c, vec2(-1.0, 0.0), 2.0) * BLOCKS; else if (phase.x > 5.5) r += seam(c, vec2(1.0, 0.0), 2.0) * BLOCKS;
    if (phase.y < 0.5) r += seam(c, vec2(0.0, -1.0), 1.0) * BLOCKS; else if (phase.y > 6.5) r += seam(c, vec2(0.0, 1.0), 1.0) * BLOCKS;
    else if (phase.y < 1.5) r += seam(c, vec2(0.0, -1.0), 2.0) * BLOCKS; else if (phase.y > 5.5) r += seam(c, vec2(0.0, 1.0), 2.0) * BLOCKS;
    // detail is given back before the picture grows, on brightness alone and within what stands around it: no halos, no coloured edges
    near /= 16.0; float l = bright(r), blur = bright(near), wide = blur * 0.55 + bright(far) * 0.1125;
    float sharp = clamp(l + DETAIL * smoothstep(0.008, 0.05, high - low) * (l - blur), low - 0.012, high + 0.012);
    r += sharp - l + DEPTH * (blur - wide);
    return vec4(clamp(r, 0.0, 1.0), whole.a);
}
