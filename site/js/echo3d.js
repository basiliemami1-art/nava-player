// Nava's mark ("Echo": a play mark sending out rings of light) as real geometry, drawn with plain WebGL 2.
// No library: rounded-triangle rings of glass, a studio made of a few lights, refraction of what is behind, and bloom.
// render(state) keeps nothing between frames, so the website (scroll, pointer) and the film (frame number) share it.

/* ------------------------------------------------------------------ small matrix kit (column-major) */
export const V = {
  add: (a, b) => [a[0] + b[0], a[1] + b[1], a[2] + b[2]], sub: (a, b) => [a[0] - b[0], a[1] - b[1], a[2] - b[2]],
  mul: (a, s) => [a[0] * s, a[1] * s, a[2] * s], dot: (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2],
  cross: (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]],
  norm: (a) => { const l = Math.hypot(...a) || 1; return [a[0] / l, a[1] / l, a[2] / l]; },
  mix: (a, b, t) => a.map((x, i) => x + (b[i] - x) * t),
};
const mul4 = (a, b) => { const o = new Float32Array(16); for (let c = 0; c < 4; c++) for (let r = 0; r < 4; r++) o[c * 4 + r] = a[r] * b[c * 4] + a[4 + r] * b[c * 4 + 1] + a[8 + r] * b[c * 4 + 2] + a[12 + r] * b[c * 4 + 3]; return o; };
const perspective = (fov, aspect, n, f) => { const t = 1 / Math.tan(fov / 2); return new Float32Array([t / aspect, 0, 0, 0, 0, t, 0, 0, 0, 0, (f + n) / (n - f), -1, 0, 0, 2 * f * n / (n - f), 0]); };
const lookAt = (eye, at, roll = 0) => {
  const z = V.norm(V.sub(eye, at)); let x = V.norm(V.cross([0, 1, 0], z)), y = V.cross(z, x);
  const c = Math.cos(roll), s = Math.sin(roll); [x, y] = [V.add(V.mul(x, c), V.mul(y, s)), V.add(V.mul(y, c), V.mul(x, -s))];
  return new Float32Array([x[0], y[0], z[0], 0, x[1], y[1], z[1], 0, x[2], y[2], z[2], 0, -V.dot(x, eye), -V.dot(y, eye), -V.dot(z, eye), 1]);
};
/** Position, rotation (radians, applied X, Y, Z) and scale as a matrix. */
export const place = ([x, y, z] = [0, 0, 0], [a, b, c] = [0, 0, 0], s = 1) => {
  const [sx, sy, sz] = typeof s === 'number' ? [s, s, s] : s, ca = Math.cos(a), sa = Math.sin(a), cb = Math.cos(b), sb = Math.sin(b), cc = Math.cos(c), sc = Math.sin(c);
  return new Float32Array([
    cc * cb * sx, sc * cb * sx, -sb * sx, 0,
    (cc * sb * sa - sc * ca) * sy, (sc * sb * sa + cc * ca) * sy, cb * sa * sy, 0,
    (cc * sb * ca + sc * sa) * sz, (sc * sb * ca - cc * sa) * sz, cb * ca * sz, 0, x, y, z, 1]);
};
const rgb = (hex) => [1, 3, 5].map((i) => { const v = parseInt(hex.slice(i, i + 2), 16) / 255; return v > 0.04045 ? ((v + 0.055) / 1.055) ** 2.4 : v / 12.92; });

/* ------------------------------------------------------------------ geometry: the icon's four rounded triangles */
export const SIZES = [[250, 46], [196, 36], [142, 25], [86, 12]]; // height and corner radius, as in design/icons/make_icons.py
const CORNER = 26, EDGE = 14, P = 3.1;
function outline([h, r]) {
  const w = h * 0.9, x0 = -w * 0.4, pts = [[x0 + w, 0], [x0, h / 2], [x0, -h / 2]], out = [];
  for (let i = 0; i < 3; i++) {
    const a = pts[i], p = pts[(i + 2) % 3], n = pts[(i + 1) % 3];
    const u = (q) => { const d = [q[0] - a[0], q[1] - a[1]], l = Math.hypot(...d); return [d[0] / l, d[1] / l]; };
    const d1 = u(p), d2 = u(n), half = Math.acos(d1[0] * d2[0] + d1[1] * d2[1]) / 2, b = u([a[0] + d1[0] + d2[0], a[1] + d1[1] + d2[1]]);
    const c = [a[0] + b[0] * r / Math.sin(half), a[1] + b[1] * r / Math.sin(half)];
    let n1 = [-d1[1], d1[0]], n2 = [d2[1], -d2[0]]; // the outward normals of the two sides at this corner
    if (n1[0] * b[0] + n1[1] * b[1] > 0) n1 = [-n1[0], -n1[1]]; if (n2[0] * b[0] + n2[1] * b[1] > 0) n2 = [-n2[0], -n2[1]];
    let t1 = Math.atan2(n1[1], n1[0]), dt = Math.atan2(n2[1], n2[0]) - t1; dt = Math.atan2(Math.sin(dt), Math.cos(dt));
    for (let k = 0; k <= CORNER; k++) { const t = t1 + dt * k / CORNER, nn = [Math.cos(t), Math.sin(t)]; out.push([c[0] + nn[0] * r, c[1] + nn[1] * r, nn[0], nn[1]]); }
  }
  const all = []; // straight sides get points as well, so that the light runs smoothly along them
  for (let i = 0; i < 3; i++) {
    const s = i * (CORNER + 1), arc = out.slice(s, s + CORNER + 1), e = arc[CORNER], f = out[((i + 1) % 3) * (CORNER + 1)];
    all.push(...arc); for (let k = 1; k < EDGE; k++) all.push(e.map((v, j) => v + (f[j] - v) * k / EDGE));
  }
  return all;
}
const sp = (x, e) => Math.sign(x) * Math.abs(x) ** e;
function build(outer, inner, depth) { // inner: null for the solid play mark
  const A = outline(outer), B = inner && outline(inner), n = A.length, S = B ? 44 : 30, data = [], index = [], b = depth / 2;
  for (let i = 0; i < n; i++) for (let k = 0; k <= S; k++) {
    const t = B ? k / S * 2 * Math.PI : (k / S - 0.5) * Math.PI, u = sp(Math.cos(t), 2 / P), v = sp(Math.sin(t), 2 / P);
    const q = B ? A[i].map((x, j) => x + (B[i][j] - x) * (1 - u) / 2) : [A[i][0] * u, A[i][1] * u, A[i][2], A[i][3]];
    const a = B ? Math.max(3, Math.hypot(A[i][0] - B[i][0], A[i][1] - B[i][1]) / 2) : Math.hypot(A[i][0], A[i][1]);
    const nu = sp(u, P - 1) / a, nv = sp(v, P - 1) / b; let N = [A[i][2] * nu, A[i][3] * nu, nv]; N = V.norm(Math.hypot(...N) < 1e-9 ? [0, 0, v || 1] : N);
    data.push(q[0] / 100, q[1] / 100, v * b / 100, ...N, u, v);
  }
  for (let i = 0; i < n; i++) for (let k = 0; k < S; k++) { const p = i * (S + 1) + k, q = ((i + 1) % n) * (S + 1) + k; index.push(p, q, q + 1, p, q + 1, p + 1); }
  return { data: new Float32Array(data), index: new Uint32Array(index) };
}

/* ------------------------------------------------------------------ shaders */
const HEAD = `#version 300 es
precision highp float; precision highp int;
uniform vec3 uA, uB; uniform float uTime;
float rect(vec3 d, vec3 dir, vec2 size, float soft, float roll){
  vec3 r = normalize(cross(vec3(0.,1.,.001), dir)), u = cross(dir, r); float k = dot(d, dir); if (k <= .001) return 0.;
  vec2 p = vec2(dot(d, r), dot(d, u)) / k; float c = cos(roll), s = sin(roll); p = mat2(c, -s, s, c) * p; vec2 q = abs(p) - size;
  return 1. - smoothstep(-soft, soft, length(max(q, 0.)) + min(max(q.x, q.y), 0.)); }
vec3 studio(vec3 d, float soft){
  vec3 c = mix(vec3(.004,.007,.022), vec3(.012,.028,.09), smoothstep(-.6, 1., d.y));
  c += vec3(.95,.98,1.) * 5.5 * rect(d, normalize(vec3(-.55,.72,.62)), vec2(.62,.20), .05 + soft, -.35);
  c += vec3(.8,.9,1.) * 2.6 * rect(d, normalize(vec3(.92,.10,.38)), vec2(.07,.95), .05 + soft, .12);
  c += uA * 3.2 * rect(d, normalize(vec3(-.95,-.18,.20)), vec2(.16,.8), .12 + soft, -.2);
  c += uB * 3.4 * rect(d, normalize(vec3(.35,-.88,.30)), vec2(.9,.16), .14 + soft, .1);
  c += uB * 1.2 * rect(d, normalize(vec3(.2,.3,-1.)), vec2(1.1,.7), .4 + soft, 0.);
  return c; }
`;
const VS = `#version 300 es
layout(location=0) in vec3 aP; layout(location=1) in vec3 aN; layout(location=2) in vec2 aU;
uniform mat4 uM, uVP; out vec3 vP, vN, vL; out vec2 vU;
void main(){ vec4 w = uM * vec4(aP, 1.); vP = w.xyz; vN = mat3(uM) * aN; vL = aP; vU = aU; gl_Position = uVP * w; }`;
const GLASS = HEAD + `
in vec3 vP, vN, vL; in vec2 vU; out vec4 o;
uniform vec3 uEye, uC1, uC2, uCoreAt; uniform mat4 uView; uniform sampler2D uBack; uniform vec2 uRes; uniform float uGlow, uClear, uCore, uHeight, uAlpha, uLod, uFlash, uFarWall;
void main(){
  vec3 N = normalize(vN), E = normalize(uEye - vP); if (dot(N, E) < 0.) N = -N; float nv = max(dot(N, E), 0.), f = .045 + .955 * pow(1. - nv, 5.);
  vec2 box = vec2(vL.x / (uHeight * .9) + .4, .5 - vL.y / uHeight); float t = clamp(dot(box, vec2(.6, 1.)) / 1.36, 0., 1.);
  vec3 body = mix(uC1, uC2, t), R = reflect(-E, N), spec = min(studio(R, .02), vec3(5.)); f = min(f, .62);
  vec3 L = normalize(vec3(-.45,.75,.65)); float wrap = max(dot(N, L) * .5 + .5, 0.);
  if (uCore > .5) { // the play mark is the lamp of the scene
    float edge = pow(1. - nv, 2.4); vec3 c = body * (1.02 + .50 * wrap) * uGlow + spec * f * .8 + mix(uA, uB, box.y) * edge * .55 * uGlow; o = vec4(c * uAlpha, uAlpha); return; }
  if (uFarWall > .5) { float pk = max(body.r, max(body.g, body.b)); vec3 c = body * (.10 + .22 * wrap) * (.5 + .5 * uGlow) + spec * (.05 + f * .7) * (body / pk) + (body / pk) * pow(1. - nv, 2.) * .35 * uGlow; float a = uAlpha * .8; o = vec4(c * a, a); return; }
  vec3 nView = mat3(uView) * N; vec2 uv = gl_FragCoord.xy / uRes, off = -nView.xy * vec2(uRes.y / uRes.x, 1.) * .085; float lod = uLod;
  vec3 back = vec3(textureLod(uBack, uv + off * .94, lod).r, textureLod(uBack, uv + off, lod).g, textureLod(uBack, uv + off * 1.06, lod).b);
  float peak = max(body.r, max(body.g, body.b)); vec3 through = back * mix(vec3(1.), body / peak, .72);
  // light from the play mark enters each ring and leaves at its rounded edges, as in edge-lit acrylic
  vec3 dl = uCoreAt - vP; float d2 = dot(dl, dl); float facing = max(dot(normalize(dl), -N) * .5 + .5, 0.), rimLit = pow(1. - nv, 1.6);
  vec3 lit = body * (.10 + .55 * wrap) + body * uGlow * (1.0 * facing + .35) / (.55 + d2 * 1.1);
  vec3 edge = (body / peak) * (rimLit * .62 + pow(abs(vU.x), 14.) * .34) * uGlow * .8;
  vec3 c = mix(lit, through * .96 + lit * .22, uClear) + edge + spec * f * 1.15 + spec * .035 + (body / peak + .25) * uFlash;
  o = vec4(c * uAlpha, uAlpha); }`;
const SCREEN_VS = `#version 300 es
layout(location=0) in vec2 aP; uniform mat4 uM, uVP; uniform vec2 uSize; uniform float uBend, uGrow; out vec2 vT; out vec3 vP, vN;
void main(){ vec2 p = aP * uSize * .5 * uGrow; float a = p.x * uBend; vec3 q = abs(uBend) < 1e-4 ? vec3(p, 0.) : vec3(sin(a) / uBend, p.y, (1. - cos(a)) / uBend);
  vT = aP * uGrow * .5 + .5; vec4 w = uM * vec4(q, 1.); vP = w.xyz; vN = mat3(uM) * vec3(-sin(a), 0., cos(a)); gl_Position = uVP * w; }`;
const SCREEN = HEAD + `
in vec2 vT; in vec3 vP, vN; out vec4 o; uniform sampler2D uTex, uTex2; uniform vec2 uSize; uniform float uRound, uAlpha, uHalo, uLight, uSplit; uniform vec3 uEye;
void main(){
  vec2 p = (vT - .5) * uSize, b = uSize * .5;
  if (uHalo > .5) { vec2 q = max(abs(p) - b, 0.); float d = length(q); vec3 c = textureLod(uTex, clamp(vec2(vT.x, 1. - vT.y), .08, .92), 7.).rgb; c = pow(c, vec3(2.2)); float a = exp(-d * d * 1.5) * .62; o = vec4(c * a * uAlpha * uLight, 0.); return; }
  vec2 q = abs(p) - b + uRound; float sd = length(max(q, 0.)) + min(max(q.x, q.y), 0.) - uRound, aa = fwidth(sd), k = 1. - smoothstep(-aa, aa, sd); if (k <= .002) discard;
  vec2 t = vec2(vT.x, 1. - vT.y); vec3 c = uSplit > 0. && vT.x > uSplit ? texture(uTex2, t).rgb : texture(uTex, t).rgb; c = pow(c, vec3(2.2)) * uLight;
  if (uSplit > 0. && uSplit < 1.) c += vec3(.8,.95,1.) * (1. - smoothstep(0., .008, abs(vT.x - uSplit)));
  vec3 N = normalize(vN), E = normalize(uEye - vP); float nv = abs(dot(N, E)); vec3 s = studio(reflect(-E, N * sign(dot(N, E))), .06);
  c += s * (.018 + .5 * pow(1. - nv, 5.)); c += mix(uA, uB, vT.y) * .55 * smoothstep(-.016, -.002, sd); o = vec4(c, 1.) * k * uAlpha; }`;
const FULL = `#version 300 es
void main(){ vec2 p = vec2((gl_VertexID << 1) & 2, gl_VertexID & 2); gl_Position = vec4(p * 2. - 1., 0., 1.); }`;
const BACK = HEAD + `
out vec4 o; uniform vec2 uRes; uniform mat4 uInv; uniform vec3 uEye, uCoreAt, uBase; uniform float uWaves, uDust, uWaveZ; uniform vec4 uPulse;
float tri(vec2 p){ // distance to the play mark's own outline, so that the waves keep its shape
  const vec2 a = vec2(1.12, 0.), b = vec2(-.62, .90), c = vec2(-.62, -.90); vec2 e0 = b - a, e1 = c - b, e2 = a - c, v0 = p - a, v1 = p - b, v2 = p - c;
  vec2 q0 = v0 - e0 * clamp(dot(v0, e0) / dot(e0, e0), 0., 1.), q1 = v1 - e1 * clamp(dot(v1, e1) / dot(e1, e1), 0., 1.), q2 = v2 - e2 * clamp(dot(v2, e2) / dot(e2, e2), 0., 1.); float s = sign(e0.x * e2.y - e0.y * e2.x);
  vec2 d = min(min(vec2(dot(q0, q0), s * (v0.x * e0.y - v0.y * e0.x)), vec2(dot(q1, q1), s * (v1.x * e1.y - v1.y * e1.x))), vec2(dot(q2, q2), s * (v2.x * e2.y - v2.y * e2.x))); return -sqrt(d.x) * sign(d.y); }
float hash(vec2 p){ p = fract(p * vec2(123.34, 456.21)); p += dot(p, p + 45.32); return fract(p.x * p.y); }
void main(){
  vec2 uv = gl_FragCoord.xy / uRes, s = uv * 2. - 1.; vec4 f = uInv * vec4(s, 1., 1.); vec3 d = normalize(f.xyz / f.w - uEye);
  vec3 c = uBase * (.75 + .55 * smoothstep(-.8, .9, d.y)) ; 
  vec3 core = uCoreAt - uEye; float along = max(dot(core, d), 0.), away = length(core - d * along); c += (uA * .022 + uB * .038) * exp(-away * away * .16) + uB * .022 * exp(-away * .5);
  if (uWaves > 0. && d.z < -.02) { vec3 p = uEye + d * ((uWaveZ - uEye.z) / d.z); float r = tri(p.xy - uCoreAt.xy), w = 0.;
    float ph = r * .92 - uTime * .30, line = abs(fract(ph) - .5) * 2.; float px = fwidth(r) * 1.05; w = (1. - smoothstep(0., .035 + px * 2.5, line)) + .25 * pow(1. - line, 9.); w *= smoothstep(.45, 1.5, r) * exp(-r * .30) * uWaves;
    float pr = r - uPulse.x; w += uPulse.y * (exp(-pr * pr * 26.) * 1.6 + .5 * exp(-max(-pr, 0.) * 2.2) * step(pr, 0.)) * exp(-max(r, 0.) * .2);
    c += mix(uA, uB, clamp(.5 + r * .16, 0., 1.)) * w * .34; }
  if (uDust > 0.) for (int i = 0; i < 3; i++) { float k = float(i), sc = 15. + k * 13.; vec2 g = d.xy / max(-d.z, .25) * sc + vec2(uTime * .05 * (k + 1.), uTime * .03), id = floor(g), q = fract(g) - .5; float h = hash(id + k * 17.);
      if (h > .82) { vec2 at = (vec2(hash(id + 3.1), hash(id + 7.7)) - .5) * .7; float r = length(q - at), tw = .55 + .45 * sin(uTime * (.6 + h) + h * 40.); c += mix(vec3(.7,.9,1.), uA * 2., hash(id + 9.)) * uDust * tw * (h - .82) * 5. * exp(-r * r * (900. - k * 180.)); } }
  o = vec4(c, 1.); }`;
const DOWN = `#version 300 es
precision highp float; uniform sampler2D uTex; uniform vec2 uPx; uniform float uFirst; out vec4 o; in vec2 vT;
vec3 s(vec2 d){ return texture(uTex, vT + d * uPx).rgb; }
void main(){ vec3 c = s(vec2(0.)) * .25 + (s(vec2(1.,1.)) + s(vec2(-1.,1.)) + s(vec2(1.,-1.)) + s(vec2(-1.,-1.))) * .125 + (s(vec2(2.,0.)) + s(vec2(-2.,0.)) + s(vec2(0.,2.)) + s(vec2(0.,-2.))) * .0625;
  if (uFirst > .5) { c = min(c, vec3(24.)); float l = max(c.r, max(c.g, c.b)); c *= smoothstep(.55, 1.6, l); } o = vec4(c, 1.); }`;
const UP = `#version 300 es
precision highp float; uniform sampler2D uTex; uniform vec2 uPx; out vec4 o; in vec2 vT;
void main(){ vec3 c = vec3(0.); for (int y = -1; y <= 1; y++) for (int x = -1; x <= 1; x++) c += texture(uTex, vT + vec2(x, y) * uPx).rgb * (x == 0 ? 2. : 1.) * (y == 0 ? 2. : 1.); o = vec4(c / 16., 1.); }`;
const FULL_UV = `#version 300 es
out vec2 vT; void main(){ vec2 p = vec2((gl_VertexID << 1) & 2, gl_VertexID & 2); vT = p; gl_Position = vec4(p * 2. - 1., 0., 1.); }`;
const FINAL = `#version 300 es
precision highp float; uniform sampler2D uTex, uBloom; uniform vec2 uRes; uniform float uBloomK, uTime, uExposure, uFade, uGrain, uZoom; uniform vec3 uFadeTo; in vec2 vT; out vec4 o;
void main(){ vec2 q = vT - .5; float ab = dot(q, q) * .0035; vec3 c = vec3(texture(uTex, vT + q * ab).r, texture(uTex, vT).g, texture(uTex, vT - q * ab).b);
  if (uZoom > .001) { float j = fract(sin(dot(gl_FragCoord.xy, vec2(12.9898, 78.233))) * 43758.5453); vec3 s = vec3(0.); for (int i = 0; i < 20; i++) s += texture(uTex, .5 + q * (1. - uZoom * (float(i) + j) / 20.)).rgb; c = mix(c, s / 20., smoothstep(0., .04, uZoom)); } c = (c + texture(uBloom, vT).rgb * uBloomK) * uExposure;
  c *= 1. - .34 * smoothstep(.35, .95, length(q * vec2(1.12, 1.))); 
  float l = max(c.r, max(c.g, c.b)), m = l > .7 ? .7 + .3 * (1. - exp(-(l - .7) / .3)) : l; c *= m / max(l, 1e-4); c = mix(c, vec3(m), clamp((l - 1.1) * .22, 0., .85)); // keep the hue, let only the brightest parts go white
  c = pow(max(c, 0.), vec3(1. / 2.2)); float n = fract(sin(dot(gl_FragCoord.xy + fract(uTime) * 61., vec2(12.9898, 78.233))) * 43758.5453) - .5; c += n * uGrain; o = vec4(mix(c, uFadeTo, uFade), 1.); }`;

/* ------------------------------------------------------------------ renderer */
export const RINGS = [
  { c: ['#3A55EE', '#1A2590'], glow: 0.55, clear: 0.74 }, { c: ['#3C93FF', '#2A4FE0'], glow: 0.62, clear: 0.72 },
  { c: ['#55F5E0', '#22A2EC'], glow: 0.75, clear: 0.62 }, { c: ['#FFFFFF', '#E6FBFF'], glow: 1.0, clear: 0 }];

export function createEcho(canvas, { alpha = false, samples = 4, preserve = false } = {}) {
  // without a graphics card the browser would draw every frame on the processor and hold up the page: such computers get the still page
  const gl = canvas.getContext('webgl2', { failIfMajorPerformanceCaveat: true, alpha, antialias: false, depth: false, powerPreference: 'high-performance', preserveDrawingBuffer: preserve });
  const card = gl?.getExtension('WEBGL_debug_renderer_info');
  if (!gl || (card && /swiftshader|llvmpipe|softpipe|basic render/i.test(gl.getParameter(card.UNMASKED_RENDERER_WEBGL)))) return null;
  const hdr = !!gl.getExtension('EXT_color_buffer_float') || !!gl.getExtension('EXT_color_buffer_half_float'); gl.getExtension('OES_texture_float_linear');
  const aniso = gl.getExtension('EXT_texture_filter_anisotropic'), fmt = hdr ? gl.RGBA16F : gl.RGBA8, type = hdr ? gl.HALF_FLOAT : gl.UNSIGNED_BYTE; samples = Math.min(samples, gl.getParameter(gl.MAX_SAMPLES));
  // The browser compiles and links on its own threads. Nothing asks for the result until a program is needed (see ready).
  const program = (vs, fs) => {
    const p = gl.createProgram(), parts = [[gl.VERTEX_SHADER, vs], [gl.FRAGMENT_SHADER, fs]].map(([kind, src]) => { const s = gl.createShader(kind); gl.shaderSource(s, src); gl.compileShader(s); gl.attachShader(p, s); return s; });
    gl.linkProgram(p); let u = null;
    function check() {
      if (u) return; u = {}; if (!gl.getProgramParameter(p, gl.LINK_STATUS) && !gl.isContextLost()) throw new Error([gl.getProgramInfoLog(p), ...parts.map((s) => gl.getShaderInfoLog(s))].filter(Boolean).join('\n'));
      for (let i = 0, n = gl.getProgramParameter(p, gl.ACTIVE_UNIFORMS); i < n; i++) { const a = gl.getActiveUniform(p, i); u[a.name] = [gl.getUniformLocation(p, a.name), a.type]; }
    }
    return { p, check, set(values) { check(); for (const k in values) { const e = u[k]; if (!e) continue; const v = values[k], [l, ty] = e;
      if (ty === gl.FLOAT_MAT4) gl.uniformMatrix4fv(l, false, v); else if (ty === gl.FLOAT_VEC4) gl.uniform4fv(l, v); else if (ty === gl.FLOAT_VEC3) gl.uniform3fv(l, v); else if (ty === gl.FLOAT_VEC2) gl.uniform2fv(l, v); else if (ty === gl.SAMPLER_2D) gl.uniform1i(l, v); else gl.uniform1f(l, v); } } };
  };
  const pg = { glass: program(VS, GLASS), screen: program(SCREEN_VS, SCREEN), back: program(FULL, BACK), down: program(FULL_UV, DOWN), up: program(FULL_UV, UP), final: program(FULL_UV, FINAL) };
  const vao = (data, index, layout, stride) => { const a = gl.createVertexArray(); gl.bindVertexArray(a); gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer()); gl.bufferData(gl.ARRAY_BUFFER, data, gl.STATIC_DRAW);
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, gl.createBuffer()); gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, index, gl.STATIC_DRAW); layout.forEach(([n, at], i) => { gl.enableVertexAttribArray(i); gl.vertexAttribPointer(i, n, gl.FLOAT, false, stride, at); }); return { a, n: index.length }; };
  const FORMS = [[SIZES[0], [186, 33], 34], [SIZES[1], [132, 23], 34], [SIZES[2], [74, 8], 34], [SIZES[3], null, 40]], G = [];
  const form = (i) => G[i] ??= ((m) => vao(m.data, m.index, [[3, 0], [3, 12], [2, 24]], 32))(build(...FORMS[i]));
  /** Everything the first frame needs, in small pieces with pauses between them, so that the page keeps answering. render() works without it too. */
  async function ready() {
    const pause = (ms = 0) => new Promise((r) => setTimeout(r, ms)), later = gl.getExtension('KHR_parallel_shader_compile');
    for (const q of Object.values(pg)) { for (let n = 0; later && n < 200 && !gl.isContextLost() && !gl.getProgramParameter(q.p, later.COMPLETION_STATUS_KHR); n++) await pause(16); q.check(); await pause(); }
    for (let i = 0; i < FORMS.length; i++) { form(i); await pause(); }
  }
  const quad = (() => { const n = 32, d = [], x = []; for (let i = 0; i <= n; i++) d.push(i / n * 2 - 1, -1, i / n * 2 - 1, 1); for (let i = 0; i < n; i++) x.push(2 * i, 2 * i + 2, 2 * i + 3, 2 * i, 2 * i + 3, 2 * i + 1); return vao(new Float32Array(d), new Uint32Array(x), [[2, 0]], 8); })();
  const empty = gl.createVertexArray();

  let W = 0, H = 0, ms, resolve, chain = [];
  const target = (w, h, mips) => { const t = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D, t); gl.texStorage2D(gl.TEXTURE_2D, mips ? Math.floor(Math.log2(Math.max(w, h))) + 1 : 1, fmt, w, h);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, mips ? gl.LINEAR_MIPMAP_LINEAR : gl.LINEAR); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
    const f = gl.createFramebuffer(); gl.bindFramebuffer(gl.FRAMEBUFFER, f); gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, t, 0); return { t, f, w, h }; };
  const free = () => { for (const x of [resolve, ...chain]) if (x) { gl.deleteTexture(x.t); gl.deleteFramebuffer(x.f); } if (ms) { gl.deleteFramebuffer(ms.f); ms.r.forEach((r) => gl.deleteRenderbuffer(r)); } };
  function resize(w, h) {
    w = Math.max(2, Math.round(w)); h = Math.max(2, Math.round(h)); if (w === W && h === H) return; free(); W = canvas.width = w; H = canvas.height = h;
    const f = gl.createFramebuffer(), color = gl.createRenderbuffer(), depth = gl.createRenderbuffer(); gl.bindFramebuffer(gl.FRAMEBUFFER, f);
    gl.bindRenderbuffer(gl.RENDERBUFFER, color); gl.renderbufferStorageMultisample(gl.RENDERBUFFER, samples, fmt, w, h); gl.framebufferRenderbuffer(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.RENDERBUFFER, color);
    gl.bindRenderbuffer(gl.RENDERBUFFER, depth); gl.renderbufferStorageMultisample(gl.RENDERBUFFER, samples, gl.DEPTH_COMPONENT24, w, h); gl.framebufferRenderbuffer(gl.FRAMEBUFFER, gl.DEPTH_ATTACHMENT, gl.RENDERBUFFER, depth);
    ms = { f, r: [color, depth] }; resolve = target(w, h, true); chain = []; for (let i = 1; i <= 6; i++) chain.push(target(Math.max(2, w >> i), Math.max(2, h >> i)));
  }
  const settle = (mips) => { gl.bindFramebuffer(gl.READ_FRAMEBUFFER, ms.f); gl.bindFramebuffer(gl.DRAW_FRAMEBUFFER, resolve.f); gl.blitFramebuffer(0, 0, W, H, 0, 0, W, H, gl.COLOR_BUFFER_BIT, gl.NEAREST); if (mips) { gl.activeTexture(gl.TEXTURE0); gl.bindTexture(gl.TEXTURE_2D, resolve.t); gl.generateMipmap(gl.TEXTURE_2D); } gl.bindFramebuffer(gl.FRAMEBUFFER, ms.f); };
  const bind = (unit, t) => { gl.activeTexture(gl.TEXTURE0 + unit); gl.bindTexture(gl.TEXTURE_2D, t); };

  /** An image, video or canvas as a texture. Call it again with the same texture to refresh it. */
  function texture(source, t = null) {
    const fresh = !t; t ??= gl.createTexture(); gl.activeTexture(gl.TEXTURE0); gl.bindTexture(gl.TEXTURE_2D, t); gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA8, gl.RGBA, gl.UNSIGNED_BYTE, source); gl.generateMipmap(gl.TEXTURE_2D);
    if (fresh) { gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE); if (aniso) gl.texParameterf(gl.TEXTURE_2D, aniso.TEXTURE_MAX_ANISOTROPY_EXT, 8); }
    return t;
  }

  /**
   * state: { time, eye, at, fov, roll, accents: [hexA, hexB], base, core, rings: [{ k, m, glow, clear, alpha, flash }] (k: 0 outer ring .. 3 the play mark; by default its place in the list),
   *          screens: [{ m, tex, tex2, split, size: [w, h], round, bend, alpha, light, halo }], waves, waveZ, dust, pulse: [radius, strength], bloom, exposure, grain, zoom, fade, fadeTo }
   */
  function render(s) {
    if (gl.isContextLost()) return; const time = s.time ?? 0, view = lookAt(s.eye, s.at, s.roll ?? 0), vp = mul4(perspective(s.fov ?? 0.6, W / H, 0.05, 200), view);
    const A = rgb(s.accents?.[0] ?? '#35D6C5'), B = rgb(s.accents?.[1] ?? '#4C7DFF'), core = s.core ?? [0, 0, 0], common = { uTime: time, uA: A, uB: B, uEye: s.eye, uVP: vp, uView: view, uRes: [W, H], uCoreAt: core };
    const use = (p, values) => { gl.useProgram(p.p); p.set(common); if (values) p.set(values); return p; };
    gl.bindFramebuffer(gl.FRAMEBUFFER, ms.f); gl.viewport(0, 0, W, H); gl.disable(gl.CULL_FACE); gl.disable(gl.BLEND); gl.enable(gl.DEPTH_TEST); gl.depthMask(true); gl.clear(gl.DEPTH_BUFFER_BIT);
    // background: a full-screen ray per pixel
    const inv = invert(vp); gl.disable(gl.DEPTH_TEST); gl.bindVertexArray(empty); use(pg.back, { uInv: inv, uBase: rgb(s.base ?? '#070B16'), uWaves: s.waves ?? 0, uWaveZ: s.waveZ ?? -1.2, uDust: s.dust ?? 0, uPulse: [s.pulse?.[0] ?? 0, s.pulse?.[1] ?? 0, 0, 0] }); gl.drawArrays(gl.TRIANGLES, 0, 3);
    gl.enable(gl.BLEND); gl.blendFunc(gl.ONE, gl.ONE_MINUS_SRC_ALPHA);
    const far = (m) => -(view[2] * m[12] + view[6] * m[13] + view[10] * m[14] + view[14]);
    const things = [...(s.rings ?? []).map((r, i) => ({ r, i: r.k ?? i, d: far(r.m) })).filter((x) => (x.r.alpha ?? 1) > 0.003), ...(s.screens ?? []).filter((q) => (q.alpha ?? 1) > 0.003).map((q) => ({ q, d: far(q.m) + (q.push ?? 0) }))].sort((a, b) => b.d - a.d);
    for (const { r, i, q } of things) {
      if (q) {
        gl.bindVertexArray(quad.a); bind(1, q.tex); bind(2, q.tex2 ?? q.tex); const v = { uM: q.m, uTex: 1, uTex2: 2, uSize: q.size, uRound: q.round ?? 0.05, uBend: q.bend ?? 0, uAlpha: q.alpha ?? 1, uLight: q.light ?? 1, uSplit: q.split ?? 0 };
        if ((q.halo ?? 1) > 0) { gl.disable(gl.DEPTH_TEST); use(pg.screen, { ...v, uHalo: 1, uGrow: 2.1, uLight: q.halo ?? 1 }); gl.drawElements(gl.TRIANGLES, quad.n, gl.UNSIGNED_INT, 0); }
        gl.enable(gl.DEPTH_TEST); gl.depthMask((q.alpha ?? 1) > 0.97); use(pg.screen, { ...v, uHalo: 0, uGrow: 1 }); gl.drawElements(gl.TRIANGLES, quad.n, gl.UNSIGNED_INT, 0); gl.depthMask(true); continue;
      }
      const k = RINGS[i], isCore = i === 3, set = { uM: r.m, uBack: 0, uC1: rgb(k.c[0]), uC2: rgb(k.c[1]), uGlow: (r.glow ?? 1) * k.glow, uClear: r.clear ?? k.clear, uCore: isCore ? 1 : 0, uHeight: SIZES[i][0] / 100, uAlpha: r.alpha ?? 1, uLod: 1.6, uFlash: r.flash ?? 0, uFarWall: 0 };
      const draw = () => { const g = form(i); gl.bindVertexArray(g.a); gl.drawElements(gl.TRIANGLES, g.n, gl.UNSIGNED_INT, 0); }; gl.enable(gl.DEPTH_TEST); gl.enable(gl.CULL_FACE);
      if (!isCore) { gl.cullFace(gl.FRONT); gl.depthMask(false); use(pg.glass, { ...set, uFarWall: 1 }); draw(); gl.depthMask(true); settle(true); bind(0, resolve.t); }
      gl.cullFace(gl.BACK); use(pg.glass, set); draw(); gl.disable(gl.CULL_FACE);
    }
    settle(false); gl.disable(gl.DEPTH_TEST); gl.disable(gl.BLEND); gl.bindVertexArray(empty);
    const pass = (p, src, dst, values) => { gl.bindFramebuffer(gl.FRAMEBUFFER, dst?.f ?? null); gl.viewport(0, 0, dst?.w ?? W, dst?.h ?? H); use(p, { uTex: 0, ...values }); bind(0, src.t); gl.drawArrays(gl.TRIANGLES, 0, 3); };
    gl.bindTexture(gl.TEXTURE_2D, resolve.t); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR); let src = resolve;
    chain.forEach((d, i) => { pass(pg.down, src, d, { uPx: [1 / src.w, 1 / src.h], uFirst: i ? 0 : 1 }); src = d; });
    gl.enable(gl.BLEND); gl.blendFunc(gl.ONE, gl.ONE); for (let i = chain.length - 1; i > 0; i--) pass(pg.up, chain[i], chain[i - 1], { uPx: [1 / chain[i].w, 1 / chain[i].h] }); gl.disable(gl.BLEND);
    bind(1, chain[0].t); pass(pg.final, resolve, null, { uBloom: 1, uBloomK: (s.bloom ?? 0.3), uExposure: s.exposure ?? 1, uGrain: s.grain ?? 0.022, uZoom: s.zoom ?? 0, uFade: s.fade ?? 0, uFadeTo: s.fadeTo ?? [0.0275, 0.043, 0.086] });
    bind(0, resolve.t); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR);
  }
  return { gl, ready, resize, render, texture, get size() { return [W, H]; }, dispose() { free(); gl.getExtension('WEBGL_lose_context')?.loseContext(); } };
}
function invert(m) {
  const b = new Float32Array(16), a = m, s = [], c = [];
  s[0] = a[0] * a[5] - a[4] * a[1]; s[1] = a[0] * a[6] - a[4] * a[2]; s[2] = a[0] * a[7] - a[4] * a[3]; s[3] = a[1] * a[6] - a[5] * a[2]; s[4] = a[1] * a[7] - a[5] * a[3]; s[5] = a[2] * a[7] - a[6] * a[3];
  c[5] = a[10] * a[15] - a[14] * a[11]; c[4] = a[9] * a[15] - a[13] * a[11]; c[3] = a[9] * a[14] - a[13] * a[10]; c[2] = a[8] * a[15] - a[12] * a[11]; c[1] = a[8] * a[14] - a[12] * a[10]; c[0] = a[8] * a[13] - a[12] * a[9];
  const i = 1 / (s[0] * c[5] - s[1] * c[4] + s[2] * c[3] + s[3] * c[2] - s[4] * c[1] + s[5] * c[0]);
  b[0] = (a[5] * c[5] - a[6] * c[4] + a[7] * c[3]) * i; b[1] = (-a[1] * c[5] + a[2] * c[4] - a[3] * c[3]) * i; b[2] = (a[13] * s[5] - a[14] * s[4] + a[15] * s[3]) * i; b[3] = (-a[9] * s[5] + a[10] * s[4] - a[11] * s[3]) * i;
  b[4] = (-a[4] * c[5] + a[6] * c[2] - a[7] * c[1]) * i; b[5] = (a[0] * c[5] - a[2] * c[2] + a[3] * c[1]) * i; b[6] = (-a[12] * s[5] + a[14] * s[2] - a[15] * s[1]) * i; b[7] = (a[8] * s[5] - a[10] * s[2] + a[11] * s[1]) * i;
  b[8] = (a[4] * c[4] - a[5] * c[2] + a[7] * c[0]) * i; b[9] = (-a[0] * c[4] + a[1] * c[2] - a[3] * c[0]) * i; b[10] = (a[12] * s[4] - a[13] * s[2] + a[15] * s[0]) * i; b[11] = (-a[8] * s[4] + a[9] * s[2] - a[11] * s[0]) * i;
  b[12] = (-a[4] * c[3] + a[5] * c[1] - a[6] * c[0]) * i; b[13] = (a[0] * c[3] - a[1] * c[1] + a[2] * c[0]) * i; b[14] = (-a[12] * s[3] + a[13] * s[1] - a[14] * s[0]) * i; b[15] = (a[8] * s[3] - a[9] * s[1] + a[10] * s[0]) * i; return b;
}
