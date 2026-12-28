// node --test tools/insights/insights.test.mjs     (nothing leaves this computer: the Worker runs here, on a small stand-in for D1)
import assert from 'node:assert/strict';
import { DatabaseSync } from 'node:sqlite';
import { test } from 'node:test';
import { readFileSync } from 'node:fs';
import { accept, downloads, EVENTS, growth, numbers, ORIGIN, refuse, SOURCES, weekOf } from './core.mjs';
import { report } from './report.mjs';
import worker from './worker.mjs';

const count = (over = {}) => JSON.stringify({ event: 'view', page: 'android', lang: 'fa', source: 'google', ...over });
function d1() {
  const db = new DatabaseSync(':memory:');
  db.exec(readFileSync(new URL('./schema.sql', import.meta.url), 'utf8'));
  const prepare = (sql, args = []) => ({ bind: (...a) => prepare(sql, a), run: async () => db.prepare(sql).run(...args), all: async () => ({ results: db.prepare(sql).all(...args) }) });
  return { prepare };
}
const send = (env, body, headers = {}) => worker.fetch(new Request('https://x.workers.dev/collect', {
  method: 'POST', body, headers: { origin: ORIGIN, 'content-type': 'text/plain;charset=UTF-8', 'content-length': String(body.length), ...headers },
}), env);

test('only the four known words count', () => {
  assert.deepEqual(accept(count()), { event: 'view', page: 'android', lang: 'fa', source: 'google' });
  for (const bad of ['', 'null', '[]', '{', count({ event: 'x' }), count({ page: '/fa/?q=secret' }), count({ source: 'https://a.b' }), count({ lang: 'de' }), count({ ip: '1.2.3.4' })]) assert.equal(accept(bad), null, bad);
});
test('strangers, large messages and visitors who ask not to be counted are refused', () => {
  const good = { method: 'POST', origin: ORIGIN, length: 60, type: 'text/plain' };
  assert.equal(refuse(good), 0);
  for (const [over, code] of [[{ method: 'GET' }, 403], [{ origin: 'https://evil.example' }, 403], [{ dnt: '1' }, 403], [{ gpc: '1' }, 403], [{ length: 257 }, 400], [{ length: NaN }, 400], [{ type: 'application/json' }, 400]]) assert.equal(refuse({ ...good, ...over }), code);
});
test('the Worker adds up, and shows totals only to the owner', async () => {
  const env = { DB: d1(), EXPORT_KEY: 'test-key' };
  assert.equal((await send(env, count())).status, 204);
  assert.equal((await send(env, count())).status, 204);
  assert.equal((await send(env, count({ event: 'apk-arm64' }))).status, 204);
  assert.equal((await send(env, count({ event: 'nonsense' }))).status, 400);
  assert.equal((await send(env, count(), { origin: 'https://evil.example' })).status, 403);
  assert.equal((await send(env, count(), { dnt: '1' })).status, 403);
  const read = (headers) => worker.fetch(new Request('https://x.workers.dev/export', { headers }), env);
  assert.equal((await read({})).status, 401);
  assert.equal((await read({ authorization: 'Bearer wrong' })).status, 401);
  assert.equal((await worker.fetch(new Request('https://x.workers.dev/export', { headers: { authorization: 'Bearer ' } }), { DB: env.DB })).status, 401, 'no key set: closed');
  const rows = await (await read({ authorization: 'Bearer test-key' })).json();
  assert.deepEqual(rows.map((r) => [r.event, r.n]).sort(), [['apk-arm64', 1], ['view', 2]]);
  assert.deepEqual(Object.keys(rows[0]).sort(), ['day', 'event', 'lang', 'n', 'page', 'source'], 'nothing about the visitor is stored');
  assert.equal((await worker.fetch(new Request('https://x.workers.dev/'), env)).status, 404);
});
test('Windows and Android downloads stay apart, by version and processor', () => {
  const asset = (name, n) => ({ name, download_count: n });
  const rows = downloads([
    { tag_name: 'v2.5.2', assets: [asset('NavaPlayer-Setup-2.5.2.exe', 7), asset('NavaPlayer-Portable-2.5.2.zip', 3), asset('SHA256SUMS.txt', 99)], published_at: 'a' },
    { tag_name: 'android-v1.2.0', assets: [asset('Nava-Android-1.2.0-arm64-v8a.apk', 5), asset('Nava-Android-1.2.0-armeabi-v7a.apk', 2), asset('Nava-Android-1.2.0-x86_64.apk', 1)], published_at: 'b' },
    { tag_name: 'v9.9.9', draft: true, assets: [asset('NavaPlayer-Setup-9.9.9.exe', 1000)] },
  ]);
  assert.deepEqual(rows.map((r) => [r.system, r.version, r.file, r.n]), [['windows', '2.5.2', 'setup', 7], ['windows', '2.5.2', 'zip', 3], ['android', '1.2.0', 'apk-arm64', 5], ['android', '1.2.0', 'apk-armv7', 2], ['android', '1.2.0', 'apk-x86_64', 1]]);
});
test('weeks, visitors, conversion and growth', () => {
  assert.equal(weekOf('2026-12-28'), '2026-W53');
  assert.equal(weekOf('2027-01-03'), '2026-W53');
  assert.equal(weekOf('2027-01-04'), '2027-W01');
  const c = (event, n) => ({ event, n });
  assert.deepEqual(numbers([c('view', 200), c('week', 80), c('day', 120), c('download', 20), c('setup', 12), c('zip', 3), c('apk-arm64', 9)], 'week'), { views: 200, visitors: 80, windows: 15, android: 9, clicks: 20, rate: 0.1 });
  assert.equal(numbers([], 'week').rate, null);
  const h = (day, system, total) => ({ day, system, total });
  const g = growth([h('2026-12-20', 'windows', 100), h('2026-12-27', 'windows', 130), h('2026-12-27', 'android', 4), h('2026-12-29', 'windows', 131), h('2026-12-29', 'android', 10)], weekOf);
  assert.deepEqual(g.get('2026-W51'), { windows: null, android: null });
  assert.deepEqual(g.get('2026-W52'), { windows: 30, android: 4 });
  assert.deepEqual(g.get('2026-W53'), { windows: 1, android: 6 });
});
test('the page sends only what the collector knows', () => {
  const js = readFileSync(new URL('../../site/counts.js', import.meta.url), 'utf8');
  const sent = [...js.matchAll(/send\('([\w-]+)'\)/g)].map((m) => m[1]);
  assert(sent.length > 5);
  for (const e of sent) assert(EVENTS.includes(e), e);
  for (const kind of ['setup', 'zip', 'apk-arm64', 'apk-armv7', 'apk-x86_64']) assert(js.includes(`'${kind}'`), kind);
  for (const s of js.match(/const KNOWN = \[([^\]]+)\]/)[1].match(/'([^']+)'/g)) assert(SOURCES.includes(s.slice(1, -1)), s);
});
test('the report escapes what comes from outside and says when it knows nothing', () => {
  const day = new Date().toISOString().slice(0, 10);
  const html = report({ local: true, counts: [], releases: [], history: [], traffic: [{ day, views: 3, visitors: 1 }], referrers: [{ name: '<img src=x>', views: 1, visitors: 1 }] });
  assert(html.includes('&lt;img src=x&gt;') && !html.includes('<img'));
  assert(html.includes('به معنی صفر بودن بازدید نیست') && !html.includes('undefined') && !html.includes('NaN'));
});
