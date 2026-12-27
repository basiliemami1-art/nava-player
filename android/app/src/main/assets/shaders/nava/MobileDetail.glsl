//!HOOK LUMA
//!BIND HOOKED
//!WHEN OUTPUT.w LUMA.w / 1.300 > OUTPUT.h LUMA.h / 1.300 > *
//!WIDTH LUMA.w 2 *
//!HEIGHT LUMA.h 2 *
//!DESC Nava mobile detail - bounded bicubic luma
// Compute all four phases directly. No signed intermediate textures on mobile.
vec4 navaWeights(float t) {
    float t2 = t*t;
    float t3 = t2*t;
    return vec4(-0.5*t + t2 - 0.5*t3, 1.0 - 2.5*t2 + 1.5*t3,
                0.5*t + 2.0*t2 - 1.5*t3, -0.5*t2 + 0.5*t3);
}
vec4 navaRow(vec2 base, float y) {
    return vec4(HOOKED_tex(base + vec2(-1.0, y)*HOOKED_pt).r,
                HOOKED_tex(base + vec2( 0.0, y)*HOOKED_pt).r,
                HOOKED_tex(base + vec2( 1.0, y)*HOOKED_pt).r,
                HOOKED_tex(base + vec2( 2.0, y)*HOOKED_pt).r);
}
vec4 hook() {
    vec2 f = fract(HOOKED_pos * HOOKED_size - 0.5);
    vec2 base = HOOKED_pos - f * HOOKED_pt;
    vec4 wx = navaWeights(f.x);
    vec4 b = navaRow(base, 0.0);
    vec4 c = navaRow(base, 1.0);
    vec4 rows = vec4(dot(navaRow(base,-1.0),wx),dot(b,wx),dot(c,wx),dot(navaRow(base,2.0),wx));
    float cubic = dot(rows,navaWeights(f.y));
    vec2 lo = min(b.yz,c.yz), hi = max(b.yz,c.yz);
    float low = min(lo.x,lo.y), high = max(hi.x,hi.y);
    float linearY = mix(mix(b.y,b.z,f.x),mix(c.y,c.z,f.x),f.y);
    float strength = smoothstep(0.01,0.09,high-low);
    return vec4(clamp(mix(linearY,cubic,1.0+0.25*strength),low,high),0.0,0.0,1.0);
}
