// What is counted and what a valid count looks like. Shared by the local collector (insights.mjs),
// the Cloudflare Worker (worker.mjs) and the tests, so all three accept exactly the same things.
import { GUIDES } from '../../.github/scripts/guides.mjs';

export const EVENTS = [
  'view',                                    // a page was seen
  'day', 'week', 'month',                    // the first page this browser saw today, this week, this month
  'download',                                // the first click on any download, once per page view
  'setup', 'zip',                            // Windows: installer, portable
  'apk-arm64', 'apk-armv7', 'apk-x86_64',    // Android, by processor
  'copy', 'github', 'tour', 'picture', 'subtitles',
];
export const WINDOWS = ['setup', 'zip'], ANDROID = ['apk-arm64', 'apk-armv7', 'apk-x86_64'];
export const PAGES = ['home', 'android', ...GUIDES.map((g) => g.slug)];
export const SEARCH = ['google', 'bing', 'duckduckgo', 'yandex', 'yahoo', 'brave', 'ecosia'];
export const SOURCES = ['direct', 'internal', 'github', ...SEARCH, 'aparat', 'virgool', 'youtube', 'telegram', 'alternativeto', 'instagram', 'reddit', 'other'];
export const ORIGIN = 'https://basiliemami1-art.github.io';
export const REPO = 'basiliemami1-art/nava-player';
export const MAX_BODY = 256;

export const TABLE = `CREATE TABLE IF NOT EXISTS counts (
  day TEXT, page TEXT, lang TEXT, source TEXT, event TEXT, n INTEGER NOT NULL,
  PRIMARY KEY(day, page, lang, source, event)
)`;
export const INCREMENT = `INSERT INTO counts VALUES(?,?,?,?,?,1)
  ON CONFLICT(day,page,lang,source,event) DO UPDATE SET n=n+1`;
export const today = () => new Date().toISOString().slice(0, 10);

/** The four words of a count, or null. Anything else in the message makes it invalid, so nothing personal can slip in. */
export function accept(text) {
  let row;
  try { row = JSON.parse(text); } catch { return null; }
  if (!row || typeof row !== 'object' || Object.keys(row).length !== 4) return null;
  const { event, page, lang, source } = row;
  return EVENTS.includes(event) && PAGES.includes(page) && ['fa', 'en'].includes(lang) && SOURCES.includes(source)
    ? { event, page, lang, source } : null;
}

/** Whether a request may count at all: from our site, short, and from a visitor who doesn't ask to be left alone. */
export function refuse({ method, origin, dnt, gpc, length, type }, site = ORIGIN) {
  if (method !== 'POST' || origin !== site || dnt === '1' || gpc === '1') return 403;
  if (!Number.isInteger(length) || length < 1 || length > MAX_BODY || !/^text\/plain(;|$)/i.test(type || '')) return 400;
  return 0;
}

const FILES = {
  windows: { tag: /^v(\d+\.\d+\.\d+)$/, kind: (name, v) => ({ [`NavaPlayer-Setup-${v}.exe`]: 'setup', [`NavaPlayer-Portable-${v}.zip`]: 'zip' })[name] },
  android: { tag: /^android-v(\d+\.\d+\.\d+)$/, kind: (name, v) => ({ [`Nava-Android-${v}-arm64-v8a.apk`]: 'apk-arm64', [`Nava-Android-${v}-armeabi-v7a.apk`]: 'apk-armv7', [`Nava-Android-${v}-x86_64.apk`]: 'apk-x86_64' })[name] },
};
/** GitHub's list of releases as rows: one for each program file, Windows and Android apart. */
export function downloads(list) {
  const rows = [];
  for (const r of list) {
    if (r.draft || r.prerelease) continue;
    for (const [system, { tag, kind }] of Object.entries(FILES)) {
      const version = tag.exec(r.tag_name)?.[1];
      if (!version) continue;
      for (const a of r.assets) {
        const file = kind(a.name, version);
        if (file) rows.push({ system, version, file, n: a.download_count, published: r.published_at });
      }
    }
  }
  return rows;
}

/** 2026-12-28 → 2026-W53: weeks run from Monday to Sunday (ISO 8601). */
export function weekOf(day) {
  const d = new Date(day + 'T00:00:00Z');
  d.setUTCDate(d.getUTCDate() + 4 - (d.getUTCDay() || 7)); // the week belongs to the year of its Thursday
  const first = Date.UTC(d.getUTCFullYear(), 0, 1);
  return `${d.getUTCFullYear()}-W${String(Math.ceil(((d - first) / 864e5 + 1) / 7)).padStart(2, '0')}`;
}
export const monthOf = (day) => day.slice(0, 7);

/**
 * The numbers of one stretch of time.
 * visitors: how many browsers came, from the "first page today / this week / this month" marks. An estimate: another
 * browser, a private window or cleared site data counts again.
 * rate: page views that led to a click on a download.
 */
export function numbers(counts, span) {
  const sum = (events) => counts.reduce((n, r) => n + (events.includes(r.event) ? r.n : 0), 0);
  const views = sum(['view']), clicks = sum(['download']);
  return { views, visitors: sum([span]), windows: sum(WINDOWS), android: sum(ANDROID), clicks, rate: views ? clicks / views : null };
}

/** How far the totals GitHub reports have grown in each week or month. GitHub knows only totals, so this needs snapshots. */
export function growth(history, periodOf) {
  const last = new Map(); // period → system → total at its last snapshot
  for (const { day, system, total } of [...history].sort((a, b) => a.day.localeCompare(b.day))) {
    const p = periodOf(day);
    if (!last.has(p)) last.set(p, {});
    last.get(p)[system] = total;
  }
  const out = new Map();
  let before = null;
  for (const [p, now] of last) {
    out.set(p, { windows: before ? (now.windows ?? 0) - (before.windows ?? 0) : null, android: before ? (now.android ?? 0) - (before.android ?? 0) : null });
    before = { ...before, ...now };
  }
  return out;
}
