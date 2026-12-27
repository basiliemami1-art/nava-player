//!HOOK MAIN
//!BIND HOOKED
//!DESC Nava film restore
// Nava Player: edge-limited sharpening, mid-detail and light denoise for old, soft sources.
#define STEP 1.0
#define SHARP 0.75
#define CLARITY 0.2
#define DENOISE 0.55

const vec3 LW = vec3(0.2126, 0.7152, 0.0722);

vec4 hook() {
    vec4 src = HOOKED_texOff(vec2(0.0));
    vec3 c = src.rgb;
    float s = STEP;
    vec3 n[8];
    n[0] = HOOKED_texOff(vec2(-s, 0.0)).rgb; n[1] = HOOKED_texOff(vec2(s, 0.0)).rgb;
    n[2] = HOOKED_texOff(vec2(0.0, -s)).rgb; n[3] = HOOKED_texOff(vec2(0.0, s)).rgb;
    n[4] = HOOKED_texOff(vec2(-s, -s)).rgb;  n[5] = HOOKED_texOff(vec2(s, -s)).rgb;
    n[6] = HOOKED_texOff(vec2(-s, s)).rgb;   n[7] = HOOKED_texOff(vec2(s, s)).rgb;
    float w2 = 2.5 * s;
    vec3 f = HOOKED_texOff(vec2(-w2, 0.0)).rgb + HOOKED_texOff(vec2(w2, 0.0)).rgb
           + HOOKED_texOff(vec2(0.0, -w2)).rgb + HOOKED_texOff(vec2(0.0, w2)).rgb
           + HOOKED_texOff(vec2(-0.7 * w2, -0.7 * w2)).rgb + HOOKED_texOff(vec2(0.7 * w2, -0.7 * w2)).rgb
           + HOOKED_texOff(vec2(-0.7 * w2, 0.7 * w2)).rgb + HOOKED_texOff(vec2(0.7 * w2, 0.7 * w2)).rgb;

    vec3 mn = c, mx = c, near = vec3(0.0);
    vec3 acc = c; float ws = 1.0;
    for (int i = 0; i < 8; i++) {
        mn = min(mn, n[i]); mx = max(mx, n[i]);
        near += n[i] * (i < 4 ? 2.0 : 1.0);
        vec3 d = n[i] - c;
        float w = exp(-dot(d, d) * 400.0); // like neighbours count, edges do not
        acc += n[i] * w; ws += w;
    }
    vec3 base = mix(c, acc / ws, DENOISE);
    vec3 blur = (c * 4.0 + near) / 16.0;
    vec3 wide = blur * 0.4 + (f / 8.0) * 0.6;

    // fine detail on brightness only (old colour is blocky), held inside the local range: no halos
    float l = dot(base, LW);
    float fine = l - dot(blur, LW);
    float mid = dot(blur, LW) - dot(wide, LW);
    float lo = dot(mn, LW) - 0.012, hi = dot(mx, LW) + 0.012;
    float ls = clamp(l + SHARP * fine, lo, hi) + CLARITY * mid;
    vec3 r = base + (ls - l);
    // contrast and colour are not changed here: the film tone pass does that, only as far as the film
    // turns out to be faded, measured over the whole film (Nava 1.9.6)
    return vec4(clamp(r, 0.0, 1.0), src.a);
}

//!HOOK SCALED
//!BIND HOOKED
//!DESC Nava film restore (crispness at screen size)
// AMD FidelityFX CAS (MIT): sharpens less where the neighbourhood already has contrast
#define CAS 0.0
vec4 hook() {
    vec4 c = HOOKED_texOff(vec2(0.0));
    vec3 a = HOOKED_texOff(vec2(-1.0, 0.0)).rgb, b = HOOKED_texOff(vec2(1.0, 0.0)).rgb;
    vec3 d = HOOKED_texOff(vec2(0.0, -1.0)).rgb, e = HOOKED_texOff(vec2(0.0, 1.0)).rgb;
    vec3 mn = min(c.rgb, min(min(a, b), min(d, e))), mx = max(c.rgb, max(max(a, b), max(d, e)));
    vec3 amp = sqrt(clamp(min(mn, 1.0 - mx) / max(mx, 1e-4), 0.0, 1.0));
    vec3 w = -amp * mix(0.125, 0.2, CAS);
    vec3 r = (c.rgb + (a + b + d + e) * w) / (1.0 + 4.0 * w);
    return vec4(clamp(r, 0.0, 1.0), c.a);
}
