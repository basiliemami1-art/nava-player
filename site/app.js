import { REPO, LANGS, HERO, CUES, DEMO_LENGTH, GLOSS, FILMS, CHAPTERS, SKINS, KEYS, ONLINE, FA, UI } from './data.js';

const $ = (s, el = document) => el.querySelector(s);
const $$ = (s, el = document) => [...el.querySelectorAll(s)];
const root = document.documentElement;
const reduceMotion = matchMedia('(prefers-reduced-motion: reduce)');
const store = { get: (k) => { try { return localStorage.getItem(k); } catch { return null; } }, set: (k, v) => { try { localStorage.setItem(k, v); } catch { /* private mode */ } } };

const lang = root.lang === 'fa' ? 'fa' : 'en';
const ui = () => UI[lang];
const langInfo = (code) => LANGS.find((l) => l.code === code);
const nf = () => new Intl.NumberFormat(lang === 'fa' ? 'fa-IR' : 'en-US');
const digits = (s) => (lang === 'fa' ? String(s).replace(/\d/g, (d) => '۰۱۲۳۴۵۶۷۸۹'[d]) : String(s));
const clock = (sec) => { const s = Math.max(0, Math.floor(sec)); return `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}`; };
/** A file of the site, wherever the page is (the Persian page is one folder down). */
const asset = (path) => new URL(path, import.meta.url).href;

/* ============================================================== before and after */
const wipe = $('[data-wipe]');
const divider = $('[data-compare]');
function compareFrame() {
  wipe.style.setProperty('--split', divider.value + '%');
  divider.setAttribute('aria-valuetext', digits(divider.value) + '%');
}
divider.addEventListener('input', compareFrame);
for (const b of $$('[data-sample]')) b.addEventListener('click', () => {
  $('[data-wipe-before]').src = asset(`img/app/${b.dataset.sample}-before.avif`);
  $('[data-wipe-after]').src = asset(`img/app/${b.dataset.sample}-after.avif`);
  for (const o of $$('[data-sample]')) o.setAttribute('aria-pressed', String(o === b));
});

/* ============================================================== language of the page */
$('[data-copy-download]').addEventListener('click', async (e) => {
  const button = e.currentTarget;
  const url = $('[data-dl-primary]').href;
  try {
    await navigator.clipboard.writeText(url);
    button.textContent = ui().copied;
    setTimeout(() => { button.textContent = lang === 'fa' ? FA.copyWindows : button.dataset.en; }, 1800);
  } catch {
    window.prompt(lang === 'fa' ? FA.copyWindows : button.dataset.en, url);
  }
});

function applyLanguage() {
  compareFrame();
  root.lang = lang;
  root.dir = lang === 'fa' ? 'rtl' : 'ltr';
  for (const el of $$('[data-i18n]')) {
    el.dataset.en ??= el.textContent;
    el.textContent = lang === 'fa' ? FA[el.dataset.i18n] ?? el.dataset.en : el.dataset.en;
  }
  for (const el of $$('[data-i18n-html]')) {
    el.dataset.en ??= el.innerHTML;
    el.innerHTML = lang === 'fa' ? FA[el.dataset.i18nHtml] ?? el.dataset.en : el.dataset.en;
  }
  for (const el of $$('[data-i18n-attr]')) {
    for (const pair of el.dataset.i18nAttr.split(';')) {
      const [attr, key] = pair.split(':');
      const keep = `en${attr.replace(/(^|-)(\w)/g, (_, __, c) => c.toUpperCase())}`;
      el.dataset[keep] ??= el.getAttribute(attr) ?? '';
      el.setAttribute(attr, lang === 'fa' ? FA[key] ?? el.dataset[keep] : el.dataset[keep]);
    }
  }
  syncTour();
  renderRail(); renderTargets(); renderChapters(); renderSkins(); renderKeys(); renderPrivacy(); renderRelease(); renderPlayer(true);
  hero.show(hero.current, false);
}

// Explicit language links preserve the current section and known campaign parameters.
for (const link of $$('a[hreflang="en"], a[hreflang="fa"]')) {
  link.addEventListener('click', () => {
    const url = new URL(link.href);
    const params = new URLSearchParams(location.search);
    for (const key of ['utm_source', 'utm_medium', 'utm_campaign']) {
      if (params.has(key)) url.searchParams.set(key, params.get(key));
    }
    url.hash = $('.bar-nav a[aria-current]')?.hash || location.hash;
    link.href = url.href;
  });
}

/* Subtitle language sampler */
const hero = {
  order: ['en', 'fa', 'es', 'ja', 'fr', 'ar', 'de', 'zh', 'hi', 'ru', 'ko', 'pt', 'tr', 'it', 'uk', 'id', 'vi', 'pl', 'nl', 'ur'],
  current: 'en', timer: 0, paused: false, visible: true, userChose: false,
  show(code, animate = true) {
    this.current = code;
    const main = $('[data-main]'), orig = $('[data-orig]');
    const apply = () => {
      main.textContent = HERO[code];
      main.lang = code;
      main.dir = langInfo(code).rtl ? 'rtl' : 'ltr';
      // like Nava's bilingual mode: the page's own language above, the chosen language below
      const showOrig = code !== lang;
      orig.textContent = showOrig ? HERO[lang] : '';
      orig.lang = lang;
      for (const chip of $$('.chip')) chip.setAttribute('aria-checked', String(chip.dataset.code === code));
    };
    apply();
    if (animate && !reduceMotion.matches) main.animate([{ opacity: 0, translate: '0 .35em' }, { opacity: 1, translate: '0 0' }], { duration: 380, easing: 'cubic-bezier(.2,.7,.2,1)' });
    if (animate) stage?.pulse(0.55); // each new line sends light through the rings
  },
  next() {
    const i = this.order.indexOf(this.current);
    this.show(this.order[(i + 1) % this.order.length]);
    const chip = $(`.chip[data-code="${this.current}"]`);
    if (chip) {
      const rail = chip.parentElement;
      const delta = chip.getBoundingClientRect().left - rail.getBoundingClientRect().left;
      rail.scrollBy({ left: delta + (chip.offsetWidth - rail.clientWidth) / 2, behavior: reduceMotion.matches ? 'auto' : 'smooth' });
    }
  },
  schedule() {
    clearTimeout(this.timer);
    if (this.paused || !this.visible || document.hidden || this.userChose) return;
    this.timer = setTimeout(() => { this.next(); this.schedule(); }, 3400);
  },
  setPaused(p) {
    this.paused = p;
    const b = $('[data-rail-pause]');
    b.setAttribute('aria-pressed', String(p));
    b.setAttribute('aria-label', p ? ui().railPlay : ui().railPause);
    this.schedule();
  },
};

function renderRail() {
  const rail = $('[data-rail]');
  rail.replaceChildren(...LANGS.map((l) => {
    const b = document.createElement('button');
    b.type = 'button'; b.className = 'chip'; b.dataset.code = l.code; b.lang = l.code;
    b.setAttribute('role', 'radio');
    b.setAttribute('aria-checked', String(l.code === hero.current));
    b.setAttribute('aria-label', `${l.name} (${l[lang]})`);
    b.textContent = l.name;
    b.addEventListener('click', () => { hero.userChose = true; hero.setPaused(true); hero.show(l.code); });
    return b;
  }));
}
$('[data-rail]').addEventListener('keydown', (e) => {
  if (!['ArrowLeft', 'ArrowRight'].includes(e.key)) return;
  const chips = $$('.chip'), i = chips.indexOf(document.activeElement);
  if (i < 0) return;
  const forward = (e.key === 'ArrowRight') !== (root.dir === 'rtl');
  const next = chips[(i + (forward ? 1 : -1) + chips.length) % chips.length];
  next.focus(); next.click(); e.preventDefault();
});
$('[data-rail-pause]').addEventListener('click', () => { hero.userChose = false; hero.setPaused(!hero.paused); });
document.addEventListener('visibilitychange', () => hero.schedule());
new IntersectionObserver(([e]) => { hero.visible = e.isIntersecting; hero.schedule(); },
  { threshold: 0.2 }).observe($('.hero-inner'));

/* ============================================================== demo player */
const player = {
  el: $('[data-player]'), t: 0, playing: !reduceMotion.matches && !navigator.connection?.saveData, last: 0, cue: -2, visible: false,
  target: null, mode: 'translated', cc: true, learn: false, voice: false, userPaused: false,
};
function defaultTarget() {
  const nav = (navigator.languages || [navigator.language]).map((l) => l.slice(0, 2));
  const pick = nav.find((c) => c !== 'es' && LANGS.some((l) => l.code === c));
  return lang === 'fa' ? 'fa' : pick || 'en';
}
function renderTargets() {
  const select = $('[data-target]');
  player.target ??= defaultTarget();
  const label = (l) => (l.name === l[lang] ? l.name : l.code === 'es' ? `${l.name} (${l[lang]})` : `${l[lang]} (${l.name})`);
  select.replaceChildren(...LANGS.map((l) => new Option(label(l), l.code, false, l.code === player.target)));
}
$('[data-target]').addEventListener('change', (e) => { player.target = e.target.value; renderPlayer(true); speakCurrent(); });
for (const r of $$('input[name="mode"]')) r.addEventListener('change', () => { player.mode = r.value; renderPlayer(true); });
$('[data-learn]').addEventListener('change', (e) => { player.learn = e.target.checked; renderPlayer(true); });
const speech = window.speechSynthesis;
$('[data-voice]').addEventListener('change', (e) => {
  player.voice = e.target.checked;
  const note = $('[data-voice-note]');
  if (player.voice && (!speech || !window.SpeechSynthesisUtterance)) {
    e.target.checked = player.voice = false;
    note.hidden = false;
    note.textContent = ui().noSpeech;
    return;
  }
  if (!player.voice) speech?.cancel();
  note.hidden = true;
  speakCurrent();
});

function cueAt(t) { return CUES.findIndex((c) => t >= c.from && t < c.to); }

function wordsOf(line) {
  const frag = document.createDocumentFragment();
  for (const part of line.split(/(\s+)/)) {
    const bare = part.toLowerCase().replace(/[.,¿?¡!]/g, '');
    if (!part.trim() || !GLOSS[bare]) { frag.append(part); continue; }
    const w = document.createElement('span');
    w.className = 'word'; w.tabIndex = 0; w.dataset.word = bare;
    w.setAttribute('role', 'button'); w.setAttribute('aria-expanded', 'false');
    w.textContent = part;
    frag.append(w);
  }
  return frag;
}

function renderPlayer(force = false) {
  const i = cueAt(player.t);
  if (!force && i === player.cue) return;
  player.cue = i;
  hideGloss();
  const main = $('[data-psub-main]'), orig = $('[data-psub-orig]');
  main.replaceChildren(); orig.replaceChildren(); main.classList.remove('is-solo');
  if (i < 0) return;
  const cue = CUES[i], target = player.target;
  // C (the CC button) shows the film's own line, as in Nava
  let mode = player.cc ? player.mode : 'original';
  if (target === 'es') mode = 'original';
  if (player.learn && mode === 'translated') mode = 'bilingual';
  const original = () => (player.learn ? wordsOf(cue.es) : cue.es);
  if (mode === 'original') {
    main.lang = 'es'; main.dir = 'ltr';
    main.append(original());
  } else {
    main.lang = target; main.dir = langInfo(target).rtl ? 'rtl' : 'ltr';
    main.textContent = cue.tr[target];
    if (mode === 'bilingual') orig.append(original());
  }
}

function speakCurrent() {
  if (!player.voice || !player.playing || !speech) return;
  speech.cancel();
  const i = cueAt(player.t);
  if (i < 0) return;
  const code = player.cc && player.mode !== 'original' ? player.target : 'es';
  const info = langInfo(code);
  const text = code === 'es' ? CUES[i].es : CUES[i].tr[code];
  const voices = speech.getVoices();
  const voice = voices.find((v) => v.lang.replace('_', '-').toLowerCase() === info.tts.toLowerCase())
    || voices.find((v) => v.lang.toLowerCase().startsWith(code));
  const note = $('[data-voice-note]');
  if (voices.length && !voice) { note.hidden = false; note.textContent = ui().noVoice(info[lang]); return; }
  note.hidden = true;
  const u = new SpeechSynthesisUtterance(text);
  u.lang = info.tts; if (voice) u.voice = voice; u.rate = 0.95;
  speech.speak(u);
}

const clip = $('[data-clip]');
function setTime(t, fromClip = false) {
  player.t = ((t % DEMO_LENGTH) + DEMO_LENGTH) % DEMO_LENGTH;
  if (!fromClip && clip.readyState > 0) clip.currentTime = player.t;
  $('[data-time]').textContent = `00:${String(Math.floor(player.t)).padStart(2, '0')}`;
  $('[data-seek-fill]').style.inlineSize = `${(player.t / DEMO_LENGTH) * 100}%`;
  $('[data-seek]').setAttribute('aria-valuenow', String(Math.floor(player.t)));
  const before = player.cue;
  renderPlayer();
  if (player.cue !== before && player.cue >= 0) speakCurrent();
}
// ten times a second is plenty for subtitles; when the clip can't play, a plain clock takes over
function tick() {
  const now = performance.now(), run = player.playing && player.visible && !document.hidden;
  if (run && clip.paused && !player.noClip) clip.play().catch(() => { player.noClip = true; });
  if (!run && !clip.paused) clip.pause();
  if (run) {
    if (!clip.paused && clip.readyState > 1) setTime(clip.currentTime, true);
    else if (player.noClip) setTime(player.t + (player.last ? Math.min(0.5, (now - player.last) / 1000) : 0), true);
  }
  player.last = now;
}
function setPlaying(p) {
  player.playing = p;
  player.el.classList.toggle('is-paused', !p);
  const b = $('[data-play]');
  b.setAttribute('aria-label', p ? ui().pause : ui().play);
  if (!p) speech?.cancel();
}
function jumpCue(step) {
  const i = cueAt(player.t);
  const from = i >= 0 ? i : CUES.findIndex((c) => c.from > player.t) - (step > 0 ? 1 : 0);
  const next = CUES[(from + step + CUES.length) % CUES.length];
  setTime(next.from + 0.01);
}
$('[data-play]').addEventListener('click', () => { player.userPaused = player.playing; setPlaying(!player.playing); });
$('[data-cc]').addEventListener('click', (e) => { player.cc = !player.cc; e.currentTarget.setAttribute('aria-pressed', String(player.cc)); renderPlayer(true); });
const seek = $('[data-seek]');
seek.addEventListener('pointerdown', (e) => {
  const r = seek.getBoundingClientRect();
  setTime(((e.clientX - r.left) / r.width) * DEMO_LENGTH);
});
seek.addEventListener('keydown', (e) => {
  if (e.key === 'ArrowRight' || e.key === 'ArrowLeft') { setTime(player.t + (e.key === 'ArrowRight' ? 1 : -1)); e.preventDefault(); e.stopPropagation(); }
});
player.el.addEventListener('keydown', (e) => {
  if (e.ctrlKey || e.metaKey || e.altKey || e.target.closest('[data-seek]')) return;
  const k = e.key.toLowerCase();
  if (k === ' ' || k === 'k') { if (e.target.classList.contains('word')) return; setPlaying(!player.playing); player.userPaused = !player.playing; }
  else if (k === 'c') $('[data-cc]').click();
  else if (k === 'w') { const box = $('[data-learn]'); box.checked = !box.checked; box.dispatchEvent(new Event('change')); }
  else if (e.key === 'ArrowRight') jumpCue(1);
  else if (e.key === 'ArrowLeft') jumpCue(-1);
  else if (e.key === 'Escape') hideGloss();
  else return;
  e.preventDefault();
});

// learning mode: a word's meaning
function showGloss(w) {
  const g = GLOSS[w.dataset.word], box = $('[data-gloss]');
  setPlaying(false);
  $$('.word[aria-expanded="true"]').forEach((x) => x.setAttribute('aria-expanded', 'false'));
  w.setAttribute('aria-expanded', 'true');
  box.replaceChildren();
  const b = document.createElement('b'); b.lang = 'es'; b.textContent = w.textContent.replace(/[.,¿?¡!]/g, '');
  const meaning = document.createElement('div'); meaning.textContent = g[lang];
  const base = document.createElement('small'); base.textContent = `${ui().glossBase}: `;
  const baseWord = document.createElement('span'); baseWord.lang = 'es'; baseWord.textContent = g.base; base.append(baseWord);
  box.append(b, meaning, base);
  box.hidden = false;
}
function hideGloss() {
  const box = $('[data-gloss]');
  if (box) box.hidden = true;
  $$('.word[aria-expanded="true"]').forEach((x) => x.setAttribute('aria-expanded', 'false'));
}
player.el.addEventListener('click', (e) => {
  const w = e.target.closest('.word');
  if (w) showGloss(w); else if (!e.target.closest('[data-gloss], .player-bar')) hideGloss();
});
player.el.addEventListener('keydown', (e) => {
  const w = e.target.closest?.('.word');
  if (w && (e.key === 'Enter' || e.key === ' ')) { showGloss(w); e.preventDefault(); e.stopImmediatePropagation(); }
}, true);
new IntersectionObserver(([e]) => { player.visible = e.isIntersecting; if (!e.isIntersecting) speech?.cancel(); }, { threshold: 0.4 }).observe(player.el);

/* ============================================================== the film and its chapters */
const video = $('[data-video-el]');
let chapter = -1;
function renderChapters() {
  $('[data-chapters]').replaceChildren(...CHAPTERS.map((c) => {
    const li = document.createElement('li'), b = document.createElement('button');
    b.type = 'button'; b.className = 'chapter'; b.dataset.openTour = String(c.t);
    const still = new Image(480, 270); still.loading = 'lazy'; still.alt = ''; still.src = asset(`img/chapters/${lang}-${c.id}.avif`);
    const name = document.createElement('span'); name.textContent = c[lang][0];
    const time = document.createElement('time'); time.dateTime = `PT${Math.floor(c.t)}S`; time.textContent = digits(clock(c.t));
    b.append(still, name, time); li.append(b);
    return li;
  }));
  showChapter(0);
}
function showChapter(i) {
  if (i === chapter) return;
  chapter = i;
  $$('.chapter').forEach((b, j) => (j === i ? b.setAttribute('aria-current', 'true') : b.removeAttribute('aria-current')));
  const [, text, more] = CHAPTERS[i][lang];
  $('[data-chapter-now]').textContent = `${text} ${more}`;
}
video.addEventListener('timeupdate', () => showChapter(Math.max(0, CHAPTERS.findLastIndex((c) => video.currentTime >= c.t - 0.05))));
function syncTour() {
  const src = asset(`media/video/nava-tour-${lang}.mp4`);
  if (video.src !== src) { video.pause(); video.src = src; }
}
video.addEventListener('play', () => { setPlaying(false); hero.setPaused(true); });
// the poster loads only when the film comes near, not with the page
new IntersectionObserver(([e], o) => {
  if (!e.isIntersecting) return;
  o.disconnect();
  video.poster = asset(`media/video/poster-${lang}.jpg`);
}, { rootMargin: '600px 0px' }).observe(video);
document.addEventListener('click', (e) => {
  const b = e.target.closest('[data-open-tour]');
  if (!b) return;
  video.currentTime = Number(b.dataset.openTour) || 0;
  video.focus({ preventScroll: true });
  video.scrollIntoView({ block: 'center', behavior: 'instant' });
  video.play().catch(() => { /* the browser's own controls remain */ });
});

/* ============================================================== skins */
function renderSkins() {
  const current = root.dataset.skin || 'nava';
  for (const holder of $$('[data-skins]')) {
    holder.setAttribute('role', 'radiogroup');
    holder.replaceChildren(...SKINS.map((s) => {
      const b = document.createElement('button');
      b.type = 'button'; b.className = 'skin'; b.dataset.skin = s.id;
      b.setAttribute('role', 'radio'); b.setAttribute('aria-checked', String(s.id === current));
      b.style.setProperty('--s-bg', s.bg); b.style.setProperty('--s-text', s.text); b.style.setProperty('--s-a', s.a); b.style.setProperty('--s-b', s.b);
      const chip = document.createElement('span'); chip.className = 'skin-chip'; chip.setAttribute('aria-hidden', 'true'); chip.append(document.createElement('i'));
      const name = document.createElement('span'); name.textContent = s[lang];
      b.append(chip, name);
      b.addEventListener('click', () => setSkin(s.id));
      return b;
    }));
  }
}
const skinLight = (id) => { const s = SKINS.find((x) => x.id === id) ?? SKINS[0]; return id === 'nava' ? ['#35D6C5', '#4C7DFF'] : [s.a, s.b]; };
const skinShot = $('[data-skin-shot]');
function showSkin(id) { skinShot.src = asset(`img/app/${lang}/${id === 'nava' ? 'home-moon' : 'skin-' + id}.avif`); }
function setSkin(id) {
  root.dataset.skin = id;
  $$('.skin').forEach((b) => b.setAttribute('aria-checked', String(b.dataset.skin === id)));
  showSkin(id);
  stage?.setAccents(skinLight(id));
  store.set('nava.skin', id);
  $('meta[name="theme-color"]').content = SKINS.find((s) => s.id === id).meta;
}

/* ============================================================== keyboard */
let keysInView = false;
function renderKeys() {
  const board = $('[data-keyboard]');
  board.replaceChildren(...KEYS.map((g) => {
    const group = document.createElement('div'); group.className = 'key-group';
    const h = document.createElement('h3'); h.textContent = g[lang];
    const list = document.createElement('ul'); list.className = 'key-list';
    for (const k of g.items) {
      const li = document.createElement('li'); li.className = 'key';
      if (k.keys) li.dataset.keys = k.keys.join('\u0001');
      const caps = document.createElement('span'); caps.className = 'key-caps';
      for (const c of k.shown) { const kbd = document.createElement('kbd'); kbd.className = 'cap'; kbd.textContent = c; caps.append(kbd); }
      const what = document.createElement('span'); what.textContent = k[lang];
      li.append(caps, what);
      list.append(li);
    }
    group.append(h, list);
    return group;
  }));
  const note = document.createElement('p'); note.className = 'note'; note.style.gridColumn = '1 / -1'; note.textContent = ui().ctrlNote;
  board.append(note);
}
let osdTimer = 0;
document.addEventListener('keydown', (e) => {
  if (!keysInView || e.ctrlKey || e.metaKey || e.altKey || e.target === video) return;
  if (e.target.closest('input, select, textarea, [data-player], [contenteditable]')) return;
  const key = e.key.length === 1 ? e.key.toLowerCase() : e.key;
  const li = $$('.key[data-keys]').find((x) => x.dataset.keys.split('\u0001').includes(key));
  if (!li) return;
  if ([' ', 'ArrowUp', 'ArrowDown', 'ArrowLeft', 'ArrowRight'].includes(key)) e.preventDefault();
  if (key === ' ' && e.target.closest('button, a, summary')) return;
  hitKey(li);
});
$('[data-keyboard]').addEventListener('click', (e) => { const li = e.target.closest('.key'); if (li) hitKey(li); });
function hitKey(li) {
  $$('.key.is-hit').forEach((x) => x.classList.remove('is-hit'));
  void li.offsetWidth;
  li.classList.add('is-hit');
  const osd = $('[data-osd]');
  osd.textContent = `${$$('.cap', li).map((c) => c.textContent).join(' ')}   ${li.lastChild.textContent}`;
  osd.classList.add('is-on');
  clearTimeout(osdTimer);
  osdTimer = setTimeout(() => { osd.classList.remove('is-on'); li.classList.remove('is-hit'); }, 1600);
}
new IntersectionObserver(([e]) => { keysInView = e.isIntersecting; }, { threshold: 0.3 }).observe($('#keys'));

/* ============================================================== privacy */
const online = new Set();
function renderPrivacy() {
  const list = $('[data-privacy]');
  list.replaceChildren(...ONLINE.map((f) => {
    const label = document.createElement('label'); label.className = 'switch';
    const input = document.createElement('input'); input.type = 'checkbox'; input.checked = online.has(f.id);
    input.addEventListener('change', () => { input.checked ? online.add(f.id) : online.delete(f.id); renderLeaves(); });
    const track = document.createElement('span'); track.className = 'switch-track'; track.setAttribute('aria-hidden', 'true');
    const text = document.createElement('span');
    const strong = document.createElement('strong'); strong.textContent = f[lang][0];
    text.append(strong);
    label.append(input, track, text);
    return label;
  }));
  renderLeaves();
}
function renderLeaves() {
  const box = $('[data-leaves]');
  const on = ONLINE.filter((f) => online.has(f.id));
  if (!on.length) {
    const p = document.createElement('p'); p.className = 'leave-none';
    const s = document.createElement('strong'); s.textContent = ui().nothingTitle;
    p.append(s, ui().nothingText);
    box.replaceChildren(p);
    return;
  }
  box.replaceChildren(...on.map((f) => {
    const d = document.createElement('div'); d.className = 'leave';
    const b = document.createElement('b'); b.textContent = f[lang][0];
    const s = document.createElement('span'); s.textContent = f[lang][1];
    d.append(b, s);
    return d;
  }));
}

/* ============================================================== release, live from GitHub */
let release = {
  version: '2.5.1', date: '2026-12-25T13:37:26Z', downloads: null,
  setup: { name: 'NavaPlayer-Setup-2.5.1.exe', size: 111085937, sha: 'd1e6cd7fb670f23ee85464305f7886b003431724c586143afd6b97d1632c723e', url: `https://github.com/${REPO}/releases/download/v2.5.1/NavaPlayer-Setup-2.5.1.exe` },
  zip: { name: 'NavaPlayer-Portable-2.5.1.zip', size: 150275719, sha: 'b1efc3199cb997de7eda77f6ca359c0340cd976c06908a6206c121fa44a2d65b', url: `https://github.com/${REPO}/releases/download/v2.5.1/NavaPlayer-Portable-2.5.1.zip` },
};
async function loadRelease() {
  const KEY = 'nava.release.v2';
  try {
    const cached = JSON.parse(sessionStorage.getItem(KEY) || 'null');
    if (cached && Date.now() - cached.at < 10 * 60 * 1000) { release = cached.release; renderRelease(); return; }
  } catch { /* ignore */ }
  try {
    const res = await fetch(`https://api.github.com/repos/${REPO}/releases?per_page=50`, { headers: { Accept: 'application/vnd.github+json' } });
    if (!res.ok) return;
    // Nava for Android is released here too, under tags of its own (android-v…): this page is about the Windows app
    const list = (await res.json()).filter((r) => !r.draft && !r.prerelease && /^v[0-9]/.test(r.tag_name));
    if (!list.length) return;
    const latest = list[0];
    if (!/^v[0-9]+[.][0-9]+[.][0-9]+$/.test(latest.tag_name)) return;
    const version = latest.tag_name.slice(1);
    const asset = (name) => {
      const url = `https://github.com/${REPO}/releases/download/${latest.tag_name}/${name}`;
      const a = latest.assets.find((x) => x.name === name && x.browser_download_url === url && x.size > 0);
      return a && { name: a.name, size: a.size, url: a.browser_download_url, sha: /^sha256:([0-9a-f]{64})$/.exec(a.digest || '')?.[1] ?? null };
    };
    const programs = (r) => r.assets.filter((a) => /\.(exe|zip)$/i.test(a.name)).reduce((n, a) => n + a.download_count, 0);
    const setup = asset(`NavaPlayer-Setup-${version}.exe`);
    const zip = asset(`NavaPlayer-Portable-${version}.zip`);
    // Keep the complete built-in pair if either file or checksum is unavailable.
    if (!setup?.sha || !zip?.sha) return;
    release = {
      version, date: latest.published_at, setup, zip,
      downloads: list.reduce((n, r) => n + programs(r), 0),
    };
    try { sessionStorage.setItem(KEY, JSON.stringify({ at: Date.now(), release })); } catch { /* ignore */ }
    renderRelease();
  } catch { /* offline or rate-limited: the built-in values stay */ }
}
function megabytes(bytes) {
  return nf().format(Math.round(bytes / 1000000)) + (lang === 'fa' ? ' مگابایت' : ' MB');
}
function renderRelease() {
  const r = release, u = ui();
  const date = new Intl.DateTimeFormat(lang === 'fa' ? 'fa-IR' : 'en-GB', { dateStyle: 'long' }).format(new Date(r.date));
  const v = digits(r.version).replace(/\./g, lang === 'fa' ? '٫' : '.');
  $('[data-release-line]').textContent = u.release(v, date);
  for (const kind of ['setup', 'zip']) {
    const a = r[kind];
    $(`[data-asset="${kind}"]`).href = a.url;
    $(`[data-size="${kind}"]`).textContent = megabytes(a.size);
    const hash = $(`[data-hash="${kind}"]`);
    hash.hidden = !a.sha;
    if (a.sha) { $('code', hash).textContent = a.sha; $('code', hash).title = a.sha; }
  }
  for (const link of $$('[data-setup-link]')) link.href = r.setup.url;
  $('[data-version]').textContent = u.heroSize(v, megabytes(r.setup.size)) + '.';
  $('[data-verify-cmd]').textContent = `(Get-FileHash .\\${r.setup.name} -Algorithm SHA256).Hash`;
  $('[data-downloads]').textContent = r.downloads ? u.downloads(nf().format(r.downloads)) : '';
}
async function copy(text, button) {
  try { await navigator.clipboard.writeText(text); } catch { return; }
  const before = button.textContent;
  button.textContent = ui().copied; button.classList.add('is-done');
  setTimeout(() => { button.textContent = before; button.classList.remove('is-done'); }, 1500);
}
for (const b of $$('.hash .copy')) b.addEventListener('click', () => copy($('code', b.parentElement).textContent, b));
$('[data-copy-cmd]').addEventListener('click', (e) => copy($('[data-verify-cmd]').textContent, e.currentTarget));

/* ============================================================== nav: the section in view */
const links = new Map($$('.bar-nav a').map((a) => [a.getAttribute('href').slice(1), a]));
for (const section of $$('section[id]')) {
  new IntersectionObserver(([e]) => {
    if (!e.isIntersecting) return;
    links.forEach((a, key) => (key === section.id ? a.setAttribute('aria-current', 'true') : a.removeAttribute('aria-current')));
  }, { rootMargin: '-45% 0px -50% 0px' }).observe(section);
}
$('#skinMenu').addEventListener('click', (e) => { if (e.target.closest('.skin')) e.currentTarget.hidePopover?.(); });

/* ============================================================== the stage: 3D scenes behind the page */
let stage = null;
function showFilm(id) {
  for (const b of $$('[data-film]')) b.setAttribute('aria-pressed', String(b.dataset.film === id));
  $('[data-film-name]').textContent = FILMS[id][lang];
}
async function startStage() {
  const flat = () => root.classList.remove('has-stage');
  if (!root.classList.contains('has-stage')) return;
  try {
    const { createStage, pluck } = await import('./js/stage.js');
    stage = createStage({
      canvas: $('#stage'), rtl: lang === 'fa', still: false,
      scenes: $$('[data-scene]').map((el) => ({ el, name: el.dataset.scene })),
      picture: (name) => asset(`img/app/${lang}/${name}.avif`),
    });
    if (!stage) return flat();
    stage.setAccents(skinLight(root.dataset.skin || 'nava'));
    stage.grab($('[data-mark]'), pluck);
    stage.onFilm(showFilm); showFilm('moon');
    document.fonts.ready.then(() => stage.refresh());
  } catch (e) { console.warn('3D scenes are off:', e); flat(); }
}
for (const b of $$('[data-film]')) b.addEventListener('click', () => {
  if (stage) return stage.pick(b.dataset.film);
  $('#room .view img').src = asset(`img/app/${lang}/home-${b.dataset.film}.avif`); // the plain page swaps the picture itself
  showFilm(b.dataset.film);
});

/* the bar gets its own ground once the page has moved */
const bar = $('.bar');
const solid = () => bar.classList.toggle('is-solid', scrollY > 24);
addEventListener('scroll', solid, { passive: true }); solid();

/* the skin picture leans toward the pointer */
if (!reduceMotion.matches && matchMedia('(pointer: fine)').matches) {
  const tilt = $('[data-tilt]'), lean = lang === 'fa' ? 1 : -1;
  tilt.addEventListener('pointermove', (e) => {
    const r = tilt.getBoundingClientRect();
    tilt.style.setProperty('--ry', `${lean * 9 + ((e.clientX - r.left) / r.width - 0.5) * 16}deg`);
    tilt.style.setProperty('--rx', `${(0.5 - (e.clientY - r.top) / r.height) * 12}deg`);
  });
  tilt.addEventListener('pointerleave', () => { tilt.style.removeProperty('--ry'); tilt.style.removeProperty('--rx'); });
}

/* ============================================================== start */
hero.current = lang;
renderTargets();
applyLanguage();
showSkin(root.dataset.skin || 'nava');
setPlaying(player.playing);
if (reduceMotion.matches) hero.setPaused(true); else hero.schedule();
setInterval(tick, 100);
// Keep the built-in download available immediately. Let the main content paint first.
if (window.requestIdleCallback) requestIdleCallback(loadRelease, { timeout: 2000 });
else setTimeout(loadRelease, 250);
if (!navigator.connection?.saveData) startStage();
else root.classList.remove('has-stage');
