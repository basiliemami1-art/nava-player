//!HOOK MAIN
//!BIND HOOKED
//!WHEN OUTPUT.w HOOKED.w 1.05 * > OUTPUT.h HOOKED.h 1.05 * > *
//!WIDTH OUTPUT.w
//!HEIGHT OUTPUT.h
//!DESC Nava rise (edge-aware scaling to the size of the screen)
// After AMD FidelityFX Super Resolution 1.0, EASU (MIT, Copyright (c) 2021 Advanced Micro Devices, Inc.): twelve samples, turned and
// stretched along the edge they lie on. One pass, no intermediate textures and no negative values stored: the same on every graphics chip.
float bright(vec3 c) { return c.g + 0.5 * (c.r + c.b); }
void lean(inout vec2 dir, inout float len, float w, float a, float b, float c, float d, float e) {
    float x = d - b, y = e - a;
    dir += vec2(x, y) * w;
    float lx = clamp(abs(x) / max(max(abs(d - c), abs(c - b)), 1e-5), 0.0, 1.0);
    float ly = clamp(abs(y) / max(max(abs(e - c), abs(c - a)), 1e-5), 0.0, 1.0);
    len += (lx * lx + ly * ly) * w;
}
void tap(inout vec3 sum, inout float all, vec2 off, vec2 dir, vec2 len, float lob, float clp, vec3 c) {
    vec2 v = vec2(dot(off, dir), dot(off, vec2(-dir.y, dir.x))) * len;
    float d = min(dot(v, v), clp);
    float b = 0.4 * d - 1.0, a = lob * d - 1.0;
    float w = (1.5625 * b * b - 0.5625) * (a * a);
    sum += c * w; all += w;
}
#define AT(x, y) HOOKED_tex((base + vec2(x, y)) * HOOKED_pt).rgb
vec4 hook() {
    vec2 at = HOOKED_pos * HOOKED_size - 0.5, base = floor(at), p = at - base;
    base += 0.5;
    vec3 b = AT(0.0, -1.0), c = AT(1.0, -1.0);
    vec3 e = AT(-1.0, 0.0), f = AT(0.0, 0.0), g = AT(1.0, 0.0), h = AT(2.0, 0.0);
    vec3 i = AT(-1.0, 1.0), j = AT(0.0, 1.0), k = AT(1.0, 1.0), l = AT(2.0, 1.0);
    vec3 n = AT(0.0, 2.0), o = AT(1.0, 2.0);
    float bL = bright(b), cL = bright(c), eL = bright(e), fL = bright(f), gL = bright(g), hL = bright(h);
    float iL = bright(i), jL = bright(j), kL = bright(k), lL = bright(l), nL = bright(n), oL = bright(o);
    vec2 dir = vec2(0.0); float len = 0.0;
    lean(dir, len, (1.0 - p.x) * (1.0 - p.y), bL, eL, fL, gL, jL);
    lean(dir, len, p.x * (1.0 - p.y), cL, fL, gL, hL, kL);
    lean(dir, len, (1.0 - p.x) * p.y, fL, iL, jL, kL, nL);
    lean(dir, len, p.x * p.y, gL, jL, kL, lL, oL);
    float r = dot(dir, dir);
    dir = r < 3.0517578e-5 ? vec2(1.0, 0.0) : dir * inversesqrt(r);
    len *= 0.5; len *= len;
    float stretch = 1.0 / max(abs(dir.x), abs(dir.y));
    vec2 len2 = vec2(1.0 + (stretch - 1.0) * len, 1.0 - 0.5 * len);
    float lob = 0.5 - 0.29 * len, clp = 1.0 / lob;
    vec3 sum = vec3(0.0); float all = 0.0;
    tap(sum, all, vec2(0.0, -1.0) - p, dir, len2, lob, clp, b); tap(sum, all, vec2(1.0, -1.0) - p, dir, len2, lob, clp, c);
    tap(sum, all, vec2(-1.0, 1.0) - p, dir, len2, lob, clp, i); tap(sum, all, vec2(0.0, 1.0) - p, dir, len2, lob, clp, j);
    tap(sum, all, vec2(0.0, 0.0) - p, dir, len2, lob, clp, f);  tap(sum, all, vec2(-1.0, 0.0) - p, dir, len2, lob, clp, e);
    tap(sum, all, vec2(1.0, 1.0) - p, dir, len2, lob, clp, k);  tap(sum, all, vec2(2.0, 1.0) - p, dir, len2, lob, clp, l);
    tap(sum, all, vec2(2.0, 0.0) - p, dir, len2, lob, clp, h);  tap(sum, all, vec2(1.0, 0.0) - p, dir, len2, lob, clp, g);
    tap(sum, all, vec2(1.0, 2.0) - p, dir, len2, lob, clp, o);  tap(sum, all, vec2(0.0, 2.0) - p, dir, len2, lob, clp, n);
    // never brighter or darker than the four pixels around: no halos
    return vec4(clamp(sum / all, min(min(f, g), min(j, k)), max(max(f, g), max(j, k))), 1.0);
}
