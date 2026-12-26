// Run from the repository root with Node 24+. The report and SQLite data stay outside _site.
import { homedir } from 'node:os';
import { DatabaseSync } from 'node:sqlite';
import { createServer } from 'node:http';
import { mkdirSync, readFileSync, writeFileSync, realpathSync, statSync } from 'node:fs';
import { resolve, join, sep, extname } from 'node:path';
import { GUIDES } from '../../.github/scripts/guides.mjs';
import { report } from './report.mjs';

const mode = process.argv[2];
const preview = mode === 'preview';
if (!['preview', 'collect', 'snapshot', 'report', 'preview-report'].includes(mode)) {
  throw new Error('Choose preview | preview-report | collect | snapshot | report');
}
const local = mode.startsWith('preview');
// Public exports may replace the whole checkout. Keep real report history outside it.
const dir = local ? resolve('.nava-insights') : join(homedir(), '.nava-insights', 'player');
mkdirSync(dir, { recursive: true });
const db = new DatabaseSync(join(dir, local ? 'test.sqlite' : 'totals.sqlite'));
db.exec(`PRAGMA busy_timeout = 5000;
CREATE TABLE IF NOT EXISTS counts (
  day TEXT, page TEXT, lang TEXT, source TEXT, event TEXT, n INTEGER NOT NULL,
  PRIMARY KEY(day, page, lang, source, event)
);
CREATE TABLE IF NOT EXISTS releases (
  day TEXT, version TEXT, setup INTEGER, zip INTEGER, published TEXT,
  PRIMARY KEY(day, version)
);`);
const day = () => new Date().toISOString().slice(0, 10);
const events = new Set(['view','setup','zip','tour','picture','subtitles','github','copy']);
const pages = new Set(['home', ...GUIDES.map(g => g.slug)]);
const sources = new Set(['direct','internal','github','google','bing','aparat','virgool','youtube','telegram','alternativeto','instagram','reddit','other']);
const increment = db.prepare(`INSERT INTO counts VALUES(?,?,?,?,?,1)
  ON CONFLICT(day,page,lang,source,event) DO UPDATE SET n=n+1`);

async function snapshot() {
  const rows = [];
  const repo = 'basiliemami1-art/nava-player';
  for (let p = 1; ; p++) {
    const res = await fetch(`https://api.github.com/repos/${repo}/releases?per_page=100&page=${p}`, {
      headers: { Accept: 'application/vnd.github+json' }, signal: AbortSignal.timeout(15000),
    });
    if (!res.ok) throw new Error('GitHub returned ' + res.status + '. Previous snapshot retained.');
    const list = await res.json();
    for (const r of list) {
      if (r.draft || r.prerelease || !/^v\d+\.\d+\.\d+$/.test(r.tag_name)) continue;
      const version = r.tag_name.slice(1);
      const count = (kind, ext) => r.assets.find(a => a.name === `NavaPlayer-${kind}-${version}.${ext}`)?.download_count ?? 0;
      rows.push([version, count('Setup','exe'), count('Portable','zip'), r.published_at]);
    }
    if (list.length < 100) break;
  }
  if (!rows.length) throw new Error('No public stable releases returned');
  const today = day();
  db.exec('BEGIN IMMEDIATE');
  db.prepare('DELETE FROM releases WHERE day=?').run(today);
  const insert = db.prepare('INSERT INTO releases VALUES(?,?,?,?,?)');
  for (const row of rows) insert.run(today, ...row);
  db.exec('COMMIT');
  console.log(today, rows.length, 'stable versions, setup + portable:', rows.reduce((n,r) => n+r[1]+r[2],0));
}

function html() {
  const counts = db.prepare("SELECT * FROM counts WHERE day>=date('now','-29 days') ORDER BY day DESC").all();
  const releases = db.prepare('SELECT * FROM releases WHERE day=(SELECT max(day) FROM releases) ORDER BY published DESC').all();
  const history = db.prepare('SELECT day,sum(setup+zip) AS total FROM releases GROUP BY day ORDER BY day DESC LIMIT 30').all();
  return report(counts, releases, history, local);
}

function receive(req, res, origin) {
  // Only accept small, simple text/plain requests from our site. Never log request contents or headers.
  const size = Number(req.headers['content-length']);
  if (req.method !== 'POST' || req.headers.origin !== origin || req.headers.dnt === '1' || req.headers['sec-gpc'] === '1') {
    res.writeHead(403).end(); return;
  }
  if (!Number.isInteger(size) || size < 1 || size > 256 || !/^text\/plain(;|$)/i.test(req.headers['content-type'] || '')) {
    res.writeHead(400).end(); return;
  }
  let body = '';
  req.on('data', part => { body += part; });
  req.on('end', () => {
    let row;
    try { row = JSON.parse(body); } catch { /* rejected below */ }
    if (!row || Object.keys(row).length !== 4 || !events.has(row.event) || !pages.has(row.page)
        || !['fa','en'].includes(row.lang) || !sources.has(row.source)) {
      res.writeHead(400).end(); return;
    }
    try {
      increment.run(day(), row.page, row.lang, row.source, row.event);
      res.writeHead(204, { 'Access-Control-Allow-Origin': origin, 'Vary': 'Origin' }).end();
    } catch { res.writeHead(503).end(); }
  });
}

function serve() {
  const port = Number(process.env.PORT || (preview ? 7482 : 7483));
  const host = '127.0.0.1:' + port;
  const origin = preview ? 'http://' + host : 'https://basiliemami1-art.github.io';
  const root = preview && realpathSync('_site');
  const types = {'.html':'text/html; charset=utf-8','.css':'text/css','.js':'text/javascript','.mp4':'video/mp4',
    '.svg':'image/svg+xml','.avif':'image/avif','.png':'image/png','.jpg':'image/jpeg','.woff':'font/woff',
    '.vtt':'text/vtt','.xml':'application/xml','.webmanifest':'application/manifest+json','.ico':'image/x-icon'};
  const server = createServer((req, res) => {
    res.setHeader('Cache-Control', 'no-store');
    if (req.url === '/collect') return receive(req, res, origin);
    // In collector mode there are no public read routes. Proxy only POST /collect.
    if (!preview || req.headers.host !== host || req.method !== 'GET') return res.writeHead(404).end();
    try {
      const path = decodeURIComponent(new URL(req.url, origin).pathname);
      if (path === '/report') return res.writeHead(200, {'Content-Type':'text/html; charset=utf-8'}).end(html());
      if (!path.startsWith('/nava-player/')) return res.writeHead(404).end();
      const file = realpathSync(resolve(root, path.slice('/nava-player/'.length) + (path.endsWith('/') ? 'index.html' : '')));
      if (!file.startsWith(root + sep) || !statSync(file).isFile()) return res.writeHead(404).end();
      const ext = extname(file);
      let bytes = readFileSync(file);
      if (ext === '.html') {
        // A preview never writes to production, even if _site was built with a production variable.
        bytes = bytes.toString().replace(/<!--counter:([./]*):([a-z0-9-]+)-->/,
          '<script defer src="$1counts.js" data-endpoint="/collect" data-page="$2"></script>')
          .replace(/data-endpoint="[^"]+"/g, 'data-endpoint="/collect"');
      }
      res.writeHead(200, { 'Content-Type': types[ext] || 'application/octet-stream' }).end(bytes);
    } catch { res.writeHead(404).end(); }
  });
  server.requestTimeout = 10000;
  server.listen(port, '127.0.0.1', () => console.log(preview ? origin + '/nava-player/fa/   ' + origin + '/report' : 'Listening on ' + host + '/collect'));
}

if (mode === 'snapshot') await snapshot();
if (preview || mode === 'collect') serve();
else {
  const target = join(dir, local ? 'preview.html' : 'report.html');
  writeFileSync(target, html());
  console.log(target);
  db.close();
}
