//!HOOK MAIN
//!BIND HOOKED
//!SAVE NAVA_CELLS
//!WIDTH 16
//!HEIGHT 9
//!DESC Nava finish (a look at the whole scene)
// 144 cells of 16 samples: how bright each is, how much of it is dark, and the square of its brightness
vec4 hook() {
    float sum = 0.0, dark = 0.0, square = 0.0;
    for (int y = 0; y < 4; y++) for (int x = 0; x < 4; x++) {
        vec2 at = HOOKED_pos + (vec2(float(x), float(y)) - 1.5) / vec2(64.0, 36.0);
        float v = dot(clamp(HOOKED_tex(at).rgb, 0.0, 1.0), vec3(0.2126, 0.7152, 0.0722));
        sum += v; dark += 1.0 - smoothstep(0.10, 0.30, v); square += v * v;
    }
    return vec4(sum / 16.0, dark / 16.0, square / 16.0, 1.0);
}

//!HOOK MAIN
//!BIND HOOKED
//!BIND NAVA_CELLS
//!SAVE NAVA_SCENE
//!WIDTH 1
//!HEIGHT 1
//!DESC Nava finish (the scene in one point)
vec4 hook() {
    vec3 sum = vec3(0.0); float all = 0.0001;
    for (int y = 0; y < 9; y++) for (int x = 0; x < 16; x++) {
        vec3 c = NAVA_CELLS_tex((vec2(float(x), float(y)) + 0.5) / vec2(16.0, 9.0)).rgb;
        // the black bars of a wide film are not part of the scene
        float w = smoothstep(0.004, 0.02, c.r); sum += c * w; all += w;
    }
    return vec4(sum / all, 1.0);
}

//!HOOK SCALED
//!BIND HOOKED
//!BIND NAVA_SCENE
//!DESC Nava finish (sharpness, contrast, shadows and colour)
// The sharpening is after AMD FidelityFX Super Resolution 1.0, RCAS (MIT, Copyright (c) 2021 Advanced Micro Devices, Inc.): as sharp as the
// place allows before a pixel would leave the range of its neighbours, and less where it looks like noise.
#define SHARP 0.8 //@
#define REACH 1.0 //@
#define CONTRAST 0.0 //@
#define SHADOWS 0.0 //@
#define COLOUR 0.0 //@
#define WARMTH 0.0 //@
const vec3 LUMA = vec3(0.2126, 0.7152, 0.0722);
float quick(vec3 c) { return c.g + 0.5 * (c.r + c.b); }
vec4 hook() {
    vec4 whole = HOOKED_texOff(vec2(0.0)); vec3 e = clamp(whole.rgb, 0.0, 1.0), r = e;
    if (SHARP > 0.0) {
        vec3 b = HOOKED_texOff(vec2(0.0, -REACH)).rgb, d = HOOKED_texOff(vec2(-REACH, 0.0)).rgb, f = HOOKED_texOff(vec2(REACH, 0.0)).rgb, h = HOOKED_texOff(vec2(0.0, REACH)).rgb;
        float bL = quick(b), dL = quick(d), fL = quick(f), hL = quick(h), eL = quick(e);
        float top = max(max(bL, dL), max(max(fL, hL), eL)), low = min(min(bL, dL), min(min(fL, hL), eL));
        float noise = clamp(abs(0.25 * (bL + dL + fL + hL) - eL) / max(top - low, 1e-4), 0.0, 1.0);
        vec3 mn = min(min(b, d), min(f, h)), mx = max(max(b, d), max(f, h));
        vec3 down = min(mn, e) / max(4.0 * mx, 1e-4), up = (1.0 - max(mx, e)) / min(4.0 * mn - 4.0, -1e-4);
        vec3 lobes = max(-down, up);
        float lobe = max(-0.1875, min(max(lobes.r, max(lobes.g, lobes.b)), 0.0)) * SHARP * (1.0 - 0.5 * noise) * smoothstep(0.004, 0.03, top - low);
        r = clamp((lobe * (b + d + f + h) + e) / (4.0 * lobe + 1.0), 0.0, 1.0);
    }
    if (CONTRAST + SHADOWS > 0.0) {
        vec3 scene = NAVA_SCENE_tex(vec2(0.5)).rgb;
        float mean = scene.r, spread = sqrt(max(scene.b - mean * mean, 0.0)), y = dot(r, LUMA), v = y;
        // dark places open only as far as the scene is dark; black stays black
        v += SHADOWS * smoothstep(0.15, 0.7, scene.g) * 1.6 * y * pow(1.0 - y, 4.0);
        // a flat scene gets more contrast than one that has it already, around its own middle
        float middle = clamp(mean, 0.25, 0.6);
        v += CONTRAST * mix(1.0, 0.35, smoothstep(0.12, 0.28, spread)) * (v - middle) * 4.0 * v * (1.0 - v);
        r *= clamp(v, 0.0, 1.0) / max(y, 1e-4);
        // what became too bright in one colour gives way to white and does not change its hue
        float over = max(r.r, max(r.g, r.b)); if (over > 1.0) { float g = clamp(v, 0.0, 1.0); r = mix(vec3(g), r, (1.0 - g) / max(over - g, 1e-4)); }
    }
    if (COLOUR > 0.0) {
        float y = dot(r, LUMA), top = max(r.r, max(r.g, r.b)), low = min(r.r, min(r.g, r.b)), full = (top - low) / max(top, 1e-3);
        // the line on which skin of every shade lies: red over green over blue, neither pale nor glaring
        float hue = (r.g - low) / max(top - low, 1e-3);
        float skin = step(r.b, r.g) * step(r.g, r.r) * smoothstep(0.10, 0.22, hue) * (1.0 - smoothstep(0.62, 0.78, hue)) * smoothstep(0.08, 0.18, full) * (1.0 - smoothstep(0.62, 0.8, full));
        r = max(mix(vec3(y), r, 1.0 + COLOUR * (1.0 - full) * (1.0 - 0.85 * skin)), 0.0);
        float over = max(r.r, max(r.g, r.b)); if (over > 1.0) r = mix(vec3(y), r, (1.0 - y) / max(over - y, 1e-4));
    }
    if (WARMTH != 0.0) { float y = dot(r, LUMA); r *= vec3(1.0 + 0.045 * WARMTH, 1.0, 1.0 - 0.055 * WARMTH); r *= y / max(dot(r, LUMA), 1e-4); }
    return vec4(clamp(r, 0.0, 1.0), whole.a);
}
