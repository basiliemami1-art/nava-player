// The light behind the page: one canvas that follows the scroll position and the pointer.
// The page's own layout decides where things stand: the mark sits on .mark-spot, and each app screen on the .view of its section.
import { createEcho, place } from './echo3d.js';

const FOV = 0.62, EYE = 8, TALL = 2 * EYE * Math.tan(FOV / 2); // TALL: how much of the scene fits the window's height at z = 0
const clamp = (x, a = 0, b = 1) => Math.max(a, Math.min(b, x));
const mix = (a, b, t) => a + (b - a) * t;
const ease = (x) => { x = clamp(x); return x * x * (3 - 2 * x); };
const out = (x, p = 3) => 1 - (1 - clamp(x)) ** p;
const tint = (a, b, t) => '#' + [1, 3, 5].map((i) => Math.round(mix(parseInt(a.slice(i, i + 2), 16), parseInt(b.slice(i, i + 2), 16), clamp(t))).toString(16).padStart(2, '0')).join('');

/** The light each film gives to the room. */
export const MOOD = {
  moon: ['#2FB8D8', '#2C62D8'], lanterns: ['#FF8A3C', '#7A48D8'], aurora: ['#2FF0A8', '#4C7DFF'], orbit: ['#E89A62', '#5B6CFF'],
  city: ['#FF5FA8', '#4C7DFF'], desert: ['#FF9A5C', '#8A5CD0'], forest: ['#9FCFB8', '#3E7E8C'],
};

export function createStage({ canvas, scenes, picture, rtl, still }) {
  const echo = createEcho(canvas, { samples: matchMedia('(pointer: coarse)').matches ? 2 : 4 });
  if (!echo) return null;
  const side = rtl ? -1 : 1, pointer = { x: 0, y: 0, sx: 0, sy: 0 }, spin = { yaw: 0, pitch: 0, vy: 0, vp: 0, held: false };
  let accents = ['#35D6C5', '#4C7DFF'], light = [...accents], quality = 1, slow = 0, last = 0, at = scrollY, frame = 0, marks = [], film = { now: 'moon', before: null, since: -9 }, chosen = false, beat = -9, power = 0, crawl = 0, over = true, lit = false;
  const clock = () => performance.now() / 1000; let born = clock();

  /* ---------------------------------------------------------------- pictures: loaded when their section comes near */
  const textures = new Map();
  function want(name) {
    let t = textures.get(name);
    if (!t || (t.failed && clock() - t.failed > 5)) {
      t = { ready: false }; textures.set(name, t);
      const img = new Image(); img.decoding = 'async'; img.src = picture(name);
      img.decode().then(() => { t.t = echo.texture(img); t.ratio = img.naturalHeight / img.naturalWidth; t.ready = true; t.at = clock(); }, () => { t.failed = clock(); });
    }
    return t.ready ? t : null;
  }

  /* ---------------------------------------------------------------- where the page puts things */
  let sections = [];
  function measure() {
    const w = innerWidth, h = innerHeight, y = scrollY;
    const spot = (el, base) => { const r = el.getBoundingClientRect(), b = base.getBoundingClientRect(); return { x: ((r.left + r.width / 2) / w - 0.5) * TALL * w / h, y: (0.5 - (r.top - b.top + r.height / 2) / h) * TALL, w: r.width / h * TALL, h: r.height / h * TALL }; };
    sections = scenes.map(({ el, name }) => { const r = el.getBoundingClientRect(), panel = el.querySelector('.panel') ?? el, view = el.querySelector('.view, .mark-spot'); return { name, top: r.top + y, height: r.height, view: view && spot(view, panel) }; });
    const px = Math.min(devicePixelRatio || 1, 1.5) * quality, k = Math.min(1, Math.sqrt(2.6e6 / (w * h * px * px))); echo.resize(w * px * k, h * px * k);
  }

  /* ---------------------------------------------------------------- the mark */
  function mark(o, r, size, spread, time, grow = [1, 1, 1, 1]) {
    const age = time - beat;
    return [0, 1, 2, 3].map((k) => {
      const d = Math.max(0, age - (3 - k) * 0.07), hit = power * Math.exp(-d * 4.5) * (age >= 0 ? 1 : 0), s = size * Math.max(grow[k], 1e-3) * (1 + 0.10 * hit * Math.sin(d * 13 + 0.6));
      const m = place(o, r, s), z = (k * spread + (k === 3 ? 0.03 : 0)) * size; for (let i = 0; i < 3; i++) m[12 + i] += m[8 + i] / s * z;
      return { k, m, glow: 1 + 0.7 * hit, flash: 0.45 * hit * (k === 3 ? 0.3 : 1), alpha: grow[k] < 0.02 ? 0 : 1 };
    });
  }
  /** A ring on its way over the lens, between two sections. */
  const passing = (k, dist, roll) => ({ k, m: place([0, 0, EYE - dist], [0, 0, roll], 1.5), glow: 1.5 });

  function hero(S, q, view, time) {
    const tall = innerHeight > innerWidth, gone = tall && at > innerHeight * 0.62, fly = ease(tall ? (q - 0.58) / 0.40 : (q - 0.34) / 0.62), born_ = clock() - born, open = [0, 1, 2, 3].map((k) => { const t = born_ - 0.15 - (3 - k) * 0.16; return still ? 1 : t <= 0 ? 0 : 1 - Math.exp(-5 * t) * Math.cos(7 * t); });
    const size = view.w / 2.35, yaw = (-0.40 * side + pointer.sx * 0.45) * (1 - fly) + spin.yaw, pitch = (0.13 - pointer.sy * 0.30) * (1 - fly) + spin.pitch;
    const near = tall ? out((q - 0.48) / 0.30) : 1, o = gone ? [0, 0, mix(-26, 0, near)] : tall ? [view.x, view.y + at / innerHeight * TALL, 0] : [mix(view.x, 0, ease((q - 0.2) / 0.45)), mix(view.y + q * 1.1, 0, ease((q - 0.2) / 0.45)), 0];
    S.rings = mark(o, [pitch, yaw + Math.sin(time * 0.5) * 0.05 * (1 - fly), 0], mix(size, 1.25, fly), 0.17 + 0.05 * Math.sin(time * 0.7), time, open);
    if (gone) for (const r of S.rings) { r.alpha *= near; r.glow *= near; }
    if (fly > 0) for (const r of S.rings) r.m[14] = mix(r.m[14], [2.6, 0.2, -2.2, -4.8][r.k], ease(fly * 2.2));
    S.eye = [0, 0, mix(EYE, -4.4, fly ** 2.1)]; S.at = [0, 0, -40]; S.core = [o[0], o[1], fly > 0 ? mix(0.3, -4.7, ease(fly * 2.2)) : 0.3]; S.waves = 0.85 * (1 - fly); S.fade = 0; S.zoom = 0.07 * fly ** 6; S.exposure = 1 + 1.2 * fly ** 9;
    S.waveZ = -1.6; light = light.map((c, i) => tint(c, accents[i], 0.08));
  }

  function screen(S, name, p, r, w, extra = {}) {
    const t = want(name); if (!t) return; const seen = still ? 1 : ease((clock() - t.at) / 0.45);
    S.screens.push({ m: place(p, r), tex: t.t, size: [w, w * t.ratio], round: 0.016 * w, halo: 0.85, ...extra, alpha: (extra.alpha ?? 1) * seen });
  }
  function stop(S, name, u, view, time, first) {
    const tall = innerHeight > innerWidth, e = out((u - 0.02) / 0.30), away = ease((u - 0.80) / 0.18), last = name === 'phone', go = last ? 0 : away, w = view.w, sway = Math.sin(time * 0.5) * 0.02, tilt = pointer.sx * 0.10;
    const p = [view.x + (1 - e) * 1.2 * side, view.y + 0.9 * go, mix(-7, 0, e) + 2.2 * go], r = [0.02 - pointer.sy * 0.06 + (1 - e) * 0.15, (mix(-0.75, -0.20, e)) * side + sway + tilt, 0], a = { alpha: 1 - go };
    let mood = accents;
    if (name === 'room') {
      const list = ['moon', 'lanterns', 'aurora', 'orbit']; if (!chosen) pick(list[Math.round(clamp((u - 0.32) / 0.40) * 3)], false);
      const m = ease((time - film.since) / 0.5); if (film.before && m < 1) screen(S, 'home-' + film.before, p, r, w, a);
      screen(S, 'home-' + film.now, [p[0], p[1], p[2] + 0.004], r, w, { alpha: a.alpha * (film.before ? m : 1), halo: 0.7 + 0.5 * m }); mood = MOOD[film.now];
      if (u > 0.05) list.forEach((n) => want('home-' + n));
    } else if (name === 'both') {
      // the PC behind, the phone in front of it: the same film on both
      const h = Math.min(view.h * 1.06, w * 0.62), f = out((u - 0.10) / 0.30); screen(S, 'home-moon', [p[0] - 0.12 * w * side, p[1], p[2] - 0.7], r, w * 0.92, { alpha: a.alpha });
      screen(S, 'phone-player', [p[0] + 0.27 * w * side + (1 - f) * 3 * side, p[1] - 0.06 * h, p[2] + 0.9], [r[0], mix(-1.3, -0.24, f) * side + sway * 2 + tilt, 0.015], h * 0.45, { round: 0.028 * h, halo: 0.5, alpha: a.alpha * f }); mood = MOOD.moon;
    } else if (name === 'subtitles') {
      const m = ease((u - 0.50) / 0.03); screen(S, 'subtitles-1', p, r, w, a); if (m > 0) screen(S, 'subtitles-2', [p[0], p[1], p[2] + 0.004], r, w, { alpha: a.alpha * m, halo: 0 }); else want('subtitles-2'); mood = MOOD.moon;
    } else if (name === 'tv') {
      const m = ease((u - 0.44) / 0.12); screen(S, 'tv', [p[0] + 0.25 * m * side, p[1] + 0.55 * m, p[2] - 1.5 * m], r, w, { alpha: a.alpha, light: mix(1, 0.5, m) });
      if (m > 0) screen(S, 'guide', tall ? [p[0] + 3.2 * (1 - m) * side, p[1], p[2] + 0.5] : [p[0] - 0.3 * side, p[1] - 2.4 * (1 - m), p[2] + 0.5], tall ? [r[0], r[1] - 0.5 * (1 - m) * side, 0] : [r[0] - 0.4 * (1 - m), r[1], 0], w, { alpha: a.alpha * m, halo: 0.6 }); else want('guide'); mood = m > 0.5 ? MOOD.aurora : MOOD.lanterns;
    } else {
      const h = Math.min(view.h, w * 1.05), f = out((u - 0.10) / 0.30); screen(S, 'subtitles-1', [p[0] - 0.13 * w * side, p[1], p[2] - 0.8], r, w * 0.90, { light: 0.72, halo: 0.7 });
      screen(S, 'remote', [p[0] + 0.27 * w * side + (1 - f) * 3 * side, p[1] - 0.05, 0.9], [r[0], mix(-1.3, -0.30, f) * side + sway * 2 + tilt, 0.02], h * 0.42, { round: 0.05 * h, halo: 0.5, alpha: f }); mood = MOOD.moon;
    }
    light = light.map((c, i) => tint(c, mood[i], still ? 1 : 0.06)); S.eye = [pointer.sx * 0.35, -pointer.sy * 0.2, EYE]; S.at = [0, 0, -4]; S.waves = 0.35; S.core = [view.x, view.y, -2]; S.waveZ = -3;
    if (!first && u < 0.16) { const g = Math.exp(-u * 30); S.zoom = 0.10 * g; S.exposure = 1 + 0.5 * g; }
    if (first && u < 0.10) S.exposure = 1 + 1.0 * Math.exp(-u * 40);
    if (!last && u > 0.72) { const g = (u - 0.72) / 0.28; S.rings.push(passing(['both', 'room', 'subtitles', 'tv'].indexOf(name), mix(13, 0.7, g ** 0.8), g * 0.8 * side)); S.zoom = 0.09 * g ** 5; }
  }
  function ending(S, u, view, time) {
    S.rings = mark([view.x, view.y, 0], [0.12 - pointer.sy * 0.25 + spin.pitch, pointer.sx * 0.45 - 0.25 * side + spin.yaw + Math.sin(time * 0.5) * 0.06, 0], view.w / 2.35, 0.14, time);
    S.core = [view.x, view.y, 0.3]; S.waves = 0.8; S.waveZ = -1.6; light = light.map((c, i) => tint(c, accents[i], 0.08));
  }

  /* ---------------------------------------------------------------- one frame */
  function draw(now) {
    const time = still ? 4 : now / 1000, h = innerHeight, S = { time, eye: [0, 0, EYE], at: [0, 0, 0], fov: FOV, rings: [], screens: [], waves: 0.5, dust: 1, bloom: 0.30, core: [0, 0, 0], pulse: [0, 0], accents: light };
    const middle = at + h / 2; let i = sections.findIndex((s) => middle < s.top + s.height); if (i < 0) i = sections.length - 1; let s = sections[i];
    if (s.name === 'end' && at + h < s.top + 1 && i) s = sections[--i]; else if (s.name !== 'end' && at > s.top + s.height && sections[i + 1]) s = sections[++i];
    const u = (middle - s.top) / s.height, age = time - beat;
    if (s.name === 'hero') { const q = clamp(at / (s.height - h / 2)); hero(S, q, s.view, time); }
    else if (s.name === 'end') { const shift = (s.top - at) / h * TALL; ending(S, u, { ...s.view, y: s.view.y - shift }, time); }
    else stop(S, s.name, clamp(u, 0, s.name === 'phone' ? 0.8 : 1), s.view, time, i === 1);
    if (age >= 0 && age < 2.6) S.pulse = [age * 4.2, 1.1 * power * Math.exp(-age * 1.2)];
    S.accents = light; echo.render(S);
    if (!lit) { lit = true; document.documentElement.classList.add('stage-lit'); } // the first frame takes over from the picture of the mark
  }
  const visible = () => { const y = scrollY, h = innerHeight; return sections.some((s) => y < s.top + s.height && y + h > s.top); };
  function loop(now) {
    frame = 0; if (document.hidden || !visible()) { last = 0; return; } const dt = last ? (now - last) / 1000 : 0.016; last = now;
    // a card that takes a tenth of a second again and again can't carry the scene at all: the page goes on without it
    crawl = dt > 0.1 ? crawl + 1 : 0; if (crawl > 7) return give();
    // a slower graphics card gets a smaller picture, step by step, and keeps it
    if (dt < 0.12 && clock() - born > 2.5) { slow = slow * 0.96 + dt * 0.04; if (slow > 0.024 && quality > 0.45) { quality *= 0.8; slow = 0.016; measure(); } } else slow = 0.016;
    const k = 1 - Math.exp(-dt * 11), y = scrollY; at = Math.abs(y - at) > innerHeight * 1.6 ? y : at + (y - at) * k; if (Math.abs(y - at) < 0.3) at = y;
    pointer.sx += (pointer.x - pointer.sx) * (1 - Math.exp(-dt * 5)); pointer.sy += (pointer.y - pointer.sy) * (1 - Math.exp(-dt * 5));
    if (!spin.held) { const f = Math.exp(-dt * 2.2); spin.yaw += spin.vy * dt; spin.pitch += spin.vp * dt; spin.vy = spin.vy * f - spin.yaw * dt * 3.2; spin.vp = spin.vp * f - spin.pitch * dt * 3.2; }
    draw(now); wake();
  }
  function give() { over = true; document.documentElement.classList.remove('has-stage', 'stage-lit'); }
  function wake() { if (!frame && !still && !over) frame = requestAnimationFrame(loop); }
  function refresh() { if (over) return; measure(); if (still) { at = scrollY; draw(0); } else wake(); }

  /* ---------------------------------------------------------------- what the visitor does */
  function pulse(strength = 1) { beat = clock(); power = strength; wake(); }
  function pick(name, byHand = true) { if (byHand) chosen = true; if (film.now === name) return; film = { now: name, before: film.now, since: clock() }; for (const f of marks) f(name); wake(); }
  if (!still) {
    addEventListener('scroll', wake, { passive: true });
    addEventListener('pointermove', (e) => { if (e.pointerType === 'mouse') { pointer.x = e.clientX / innerWidth * 2 - 1; pointer.y = e.clientY / innerHeight * 2 - 1; } }, { passive: true });
    document.addEventListener('visibilitychange', wake);
  }
  canvas.addEventListener('webglcontextlost', give);
  new ResizeObserver(refresh).observe(document.documentElement);
  echo.ready().then(() => { if (echo.gl.isContextLost()) return give(); over = false; born = clock(); refresh(); }, (e) => { console.warn('3D scenes are off:', e); give(); });
  return {
    pulse, pick, refresh, onFilm: (f) => marks.push(f), setAccents(a) { accents = a; if (still) { light = [...a]; draw(0); } else wake(); },
    /** Dragging turns the mark; let go and it swings back. A press without a drag calls onPress. */
    grab(button, onPress) {
      let from = null, moved = 0;
      button.addEventListener('pointerdown', (e) => { from = [e.clientX, e.clientY, performance.now()]; moved = 0; spin.held = true; button.setPointerCapture(e.pointerId); });
      button.addEventListener('pointermove', (e) => { if (!from) return; const dx = e.clientX - from[0], dy = e.clientY - from[1], dt = Math.max(8, performance.now() - from[2]) / 1000; from = [e.clientX, e.clientY, performance.now()]; moved += Math.abs(dx) + Math.abs(dy); spin.yaw += dx * 0.008; spin.pitch += dy * 0.006; spin.vy = clamp(dx * 0.008 / dt, -9, 9); spin.vp = clamp(dy * 0.006 / dt, -6, 6); });
      const drop = () => { from = null; spin.held = false; }; button.addEventListener('pointerup', drop); button.addEventListener('pointercancel', drop);
      button.addEventListener('click', (e) => { if (moved > 8) { moved = 0; e.preventDefault(); return; } pulse(1); onPress?.(); });
    },
  };
}

/* ------------------------------------------------------------------ the sound of the mark: one plucked string in the Persian mode Nava */
const SCALE = [0, 200, 300, 500, 700, 850, 1000, 1200], TUNE = [0, 3, 4, 2, 3, 1, 0, 4, 5, 4, 7, 4, 3, 2, 1, 0]; let audio, step = 0;
export function pluck() {
  audio ??= new (window.AudioContext || window.webkitAudioContext)(); audio.resume(); const t = audio.currentTime + 0.01, f = 293.66 * 2 ** (SCALE[TUNE[step++ % TUNE.length]] / 1200), bus = audio.createGain(), echo = audio.createDelay(1), back = audio.createGain();
  bus.gain.value = 0.16; echo.delayTime.value = 0.23; back.gain.value = 0.32; bus.connect(audio.destination); bus.connect(echo); echo.connect(back); back.connect(echo); back.connect(audio.destination);
  for (const [n, g, d] of [[1, 1, 2.4], [2, 0.55, 1.6], [3, 0.38, 1.1], [4, 0.2, 0.7], [5.02, 0.13, 0.45], [7.05, 0.08, 0.25]]) for (const cents of [-3, 3]) {
    const o = audio.createOscillator(), a = audio.createGain(); o.frequency.value = f * n; o.detune.value = cents; a.gain.setValueAtTime(0, t); a.gain.linearRampToValueAtTime(g / 2, t + 0.004); a.gain.exponentialRampToValueAtTime(1e-4, t + d); o.connect(a).connect(bus); o.start(t); o.stop(t + d + 0.05);
  }
  setTimeout(() => { bus.disconnect(); back.disconnect(); }, 5000);
}
