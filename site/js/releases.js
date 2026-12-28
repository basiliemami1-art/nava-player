// The newest public version of Nava for each system. build-pages.mjs writes these facts into every page;
// in the browser the same code asks GitHub once and corrects the page if a newer version is out.
export const REPO = 'basiliemami1-art/nava-player';

/** Windows and Android are released separately, under tags of their own. */
export const SYSTEMS = {
  windows: {
    tag: (v) => `v${v}`, of: /^v(\d+\.\d+\.\d+)$/,
    files: { setup: (v) => `NavaPlayer-Setup-${v}.exe`, zip: (v) => `NavaPlayer-Portable-${v}.zip` },
  },
  android: {
    tag: (v) => `android-v${v}`, of: /^android-v(\d+\.\d+\.\d+)$/,
    files: { arm64: (v) => `Nava-Android-${v}-arm64-v8a.apk`, armv7: (v) => `Nava-Android-${v}-armeabi-v7a.apk`, x86_64: (v) => `Nava-Android-${v}-x86_64.apk` },
  },
};
export const fileUrl = (system, version, name) => `https://github.com/${REPO}/releases/download/${SYSTEMS[system].tag(version)}/${name}`;
const newer = (a, b) => { const x = a.split('.').map(Number), y = b.split('.').map(Number); return x[0] - y[0] || x[1] - y[1] || x[2] - y[2]; };

/** From GitHub's list of releases: the newest complete one per system (every file there, with its SHA-256). */
export function newest(list) {
  const found = {};
  for (const [system, { of, files }] of Object.entries(SYSTEMS)) {
    let downloads = 0;
    for (const r of list) {
      const version = !r.draft && !r.prerelease && of.exec(r.tag_name)?.[1];
      if (!version) continue;
      const mine = {};
      for (const [kind, name] of Object.entries(files)) {
        const a = r.assets.find((x) => x.name === name(version) && x.browser_download_url === fileUrl(system, version, x.name) && x.size > 0);
        downloads += a?.download_count ?? 0;
        const sha = /^sha256:([0-9a-f]{64})$/.exec(a?.digest || '')?.[1];
        if (sha) mine[kind] = { name: a.name, size: a.size, sha };
      }
      if (Object.keys(mine).length !== Object.keys(files).length) continue;
      if (!found[system] || newer(version, found[system].version) > 0) found[system] = { version, date: r.published_at.slice(0, 10), files: mine };
    }
    if (found[system]) found[system].downloads = downloads;
  }
  return found;
}

/** Every text and link a page can show, by the name its data-rel or data-rel-href asks for ("windows.setup.size"). */
export function facts(releases, lang) {
  const fa = lang === 'fa', text = {}, href = {};
  const numbers = new Intl.NumberFormat(fa ? 'fa-IR' : 'en-US');
  const day = new Intl.DateTimeFormat(fa ? 'fa-IR' : 'en-GB', { dateStyle: 'long', timeZone: 'UTC' });
  for (const [system, r] of Object.entries(releases)) {
    text[`${system}.version`] = fa ? r.version.replace(/\d/g, (d) => '۰۱۲۳۴۵۶۷۸۹'[d]).replace(/\./g, '٫') : r.version;
    text[`${system}.date`] = day.format(new Date(r.date + 'T00:00:00Z'));
    text[`${system}.count`] = r.downloads ? (fa ? `${numbers.format(r.downloads)} بار دانلود شده` : `Downloaded ${numbers.format(r.downloads)} times`) : '';
    href[`${system}.notes`] = `https://github.com/${REPO}/releases/tag/${SYSTEMS[system].tag(r.version)}`;
    href[`${system}.sums`] = fileUrl(system, r.version, 'SHA256SUMS.txt');
    for (const [kind, f] of Object.entries(r.files)) {
      text[`${system}.${kind}.size`] = numbers.format(Math.round(f.size / 1e6)) + (fa ? ' مگابایت' : ' MB');
      text[`${system}.${kind}.sha`] = f.sha;
      text[`${system}.${kind}.name`] = f.name;
      text[`${system}.${kind}.check`] = `(Get-FileHash .\\${f.name} -Algorithm SHA256).Hash`;
      href[`${system}.${kind}`] = fileUrl(system, r.version, f.name);
    }
  }
  return { text, href };
}

/* ------------------------------------------------------------------ in the browser */
function show(releases) {
  const { text, href } = facts(releases, document.documentElement.lang);
  for (const el of document.querySelectorAll('[data-rel]')) {
    const value = text[el.dataset.rel];
    if (value !== undefined && el.textContent !== value) el.textContent = value;
  }
  for (const el of document.querySelectorAll('[data-rel-href]')) {
    const value = href[el.dataset.relHref];
    if (value) el.href = value;
  }
}
/** The page already carries the versions of its build; offline or over GitHub's limit it simply keeps them. */
export async function refresh() {
  if (/^(localhost|127\.0\.0\.1)$/.test(location.hostname) && !/[?&]live\b/.test(location.search)) return; // a preview shows the versions it was built with
  const KEY = 'nava.releases', TEN_MINUTES = 6e5;
  try {
    const kept = JSON.parse(sessionStorage.getItem(KEY) || 'null');
    if (kept && Date.now() - kept.at < TEN_MINUTES) return show(kept.found);
  } catch { /* storage is off */ }
  try {
    const res = await fetch(`https://api.github.com/repos/${REPO}/releases?per_page=30`, { headers: { Accept: 'application/vnd.github+json' } });
    if (!res.ok) return;
    const found = newest(await res.json());
    show(found);
    try { sessionStorage.setItem(KEY, JSON.stringify({ at: Date.now(), found })); } catch { /* storage is off */ }
  } catch { /* offline */ }
}

/** Copy buttons: data-copy names the element whose text (or link) goes to the clipboard. */
export function copyButtons(done) {
  for (const b of document.querySelectorAll('[data-copy]')) b.addEventListener('click', async () => {
    const from = document.getElementById(b.dataset.copy), what = from.href || from.textContent.trim();
    try { await navigator.clipboard.writeText(what); } catch { window.prompt(b.textContent, what); return; }
    const before = b.textContent;
    b.textContent = done; b.classList.add('is-done');
    setTimeout(() => { b.textContent = before; b.classList.remove('is-done'); }, 1600);
  });
}
