// Counts and reports for the project's owner. Run from the repository root with Node 24 or newer:
//   node tools/insights/insights.mjs preview          the site at 127.0.0.1 with a test counter; the report at /report
//   node tools/insights/insights.mjs preview-report   the test counts as a file
//   node tools/insights/insights.mjs snapshot         GitHub's download totals of today, then the report
//   node tools/insights/insights.mjs pull             the website's totals from the Worker, then the report
//   node tools/insights/insights.mjs report           the report from what is already here
//   node tools/insights/insights.mjs collect          a collector on this computer, behind your own HTTPS proxy
// Report and data stay in ~/.nava-insights/player, outside the site and the repository.
import { execFileSync } from 'node:child_process';
import { existsSync, mkdirSync, readFileSync, realpathSync, writeFileSync } from 'node:fs';
import { createServer } from 'node:http';
import { homedir } from 'node:os';
import { extname, join, resolve, sep } from 'node:path';
import { DatabaseSync } from 'node:sqlite';
import { accept, downloads, INCREMENT, ORIGIN, refuse, REPO, TABLE, today } from './core.mjs';
import { report } from './report.mjs';

const mode = process.argv[2];
if (!['preview', 'preview-report', 'collect', 'snapshot', 'pull', 'report'].includes(mode)) {
  throw new Error('Choose preview | preview-report | snapshot | pull | report | collect');
}
const preview = mode === 'preview', local = mode.startsWith('preview');
const dir = local ? resolve('.nava-insights') : join(process.env.NAVA_INSIGHTS_DIR || join(homedir(), '.nava-insights'), 'player');
mkdirSync(dir, { recursive: true });
const db = new DatabaseSync(join(dir, local ? 'test.sqlite' : 'totals.sqlite'));
db.exec(`PRAGMA busy_timeout = 5000; ${TABLE};
CREATE TABLE IF NOT EXISTS downloads (
  day TEXT, system TEXT, version TEXT, file TEXT, n INTEGER NOT NULL, published TEXT,
  PRIMARY KEY(day, system, version, file)
);
CREATE TABLE IF NOT EXISTS traffic (day TEXT PRIMARY KEY, views INTEGER, visitors INTEGER);
CREATE TABLE IF NOT EXISTS referrers (day TEXT, name TEXT, views INTEGER, visitors INTEGER, PRIMARY KEY(day, name));`);
// Snapshots made before Android: one row per Windows version. They stay, and count in the new table too.
if (db.prepare("SELECT 1 FROM sqlite_master WHERE name='releases'").get()) {
  db.exec(`INSERT OR IGNORE INTO downloads SELECT day,'windows',version,'setup',setup,published FROM releases;
           INSERT OR IGNORE INTO downloads SELECT day,'windows',version,'zip',zip,published FROM releases;`);
}
const together = (work) => {
  db.exec('BEGIN IMMEDIATE');
  try { work(); db.exec('COMMIT'); } catch (e) { db.exec('ROLLBACK'); throw e; }
};

/* ------------------------------------------------------------------ GitHub */
async function snapshot() {
  const list = [];
  for (let p = 1; ; p++) {
    const res = await fetch(`https://api.github.com/repos/${REPO}/releases?per_page=100&page=${p}`, {
      headers: { Accept: 'application/vnd.github+json' }, signal: AbortSignal.timeout(15000),
    });
    if (!res.ok) throw new Error(`GitHub answered ${res.status}. The earlier snapshot is unchanged.`);
    const part = await res.json();
    list.push(...part);
    if (part.length < 100) break;
  }
  const rows = downloads(list), day = today();
  if (!rows.length) throw new Error('GitHub returned no releases. The earlier snapshot is unchanged.');
  together(() => {
    db.prepare('DELETE FROM downloads WHERE day=?').run(day);
    const insert = db.prepare('INSERT INTO downloads VALUES(?,?,?,?,?,?)');
    for (const r of rows) insert.run(day, r.system, r.version, r.file, r.n, r.published);
  });
  for (const system of ['windows', 'android']) console.log(day, system, rows.filter((r) => r.system === system).reduce((n, r) => n + r.n, 0), 'downloads in all');
}

/** Visits to the repository page. GitHub shows them to its owner only and forgets them after 14 days; uses the login of the GitHub CLI. */
function traffic() {
  const ask = (path) => JSON.parse(execFileSync('gh', ['api', `repos/${REPO}/traffic/${path}`], { encoding: 'utf8', stdio: ['ignore', 'pipe', 'ignore'], timeout: 15000 }));
  try {
    const views = ask('views').views, names = ask('popular/referrers');
    together(() => {
      for (const v of views) db.prepare('INSERT OR REPLACE INTO traffic VALUES(?,?,?)').run(v.timestamp.slice(0, 10), v.count, v.uniques);
      for (const r of names) db.prepare('INSERT OR REPLACE INTO referrers VALUES(?,?,?,?)').run(today(), r.referrer, r.count, r.uniques);
    });
    console.log('visits to the GitHub page:', views.length, 'days');
  } catch { console.log('Visits to the GitHub page left out: they need the GitHub CLI, signed in as the owner (gh auth login).'); }
}

/* ------------------------------------------------------------------ the Worker's totals */
async function pull() {
  const file = join(dir, 'worker.json'); // {"url": "https://….workers.dev", "key": "…"}, written by the owner
  if (!existsSync(file)) throw new Error(`First write the Worker's address and key to ${file} (see README.md).`);
  const { url, key } = JSON.parse(readFileSync(file, 'utf8'));
  if (!/^https:\/\/[a-z0-9.-]+$/.test(url)) throw new Error('worker.json: "url" should look like https://nava-insights.example.workers.dev');
  // the key goes to the address the owner wrote beside it, over https, and never follows a redirect
  const res = await fetch(url + '/export', { headers: { Authorization: 'Bearer ' + key }, redirect: 'error', signal: AbortSignal.timeout(20000) });
  if (!res.ok) throw new Error(`The Worker answered ${res.status}. The earlier counts are unchanged.`);
  const rows = await res.json();
  together(() => {
    const put = db.prepare('INSERT OR REPLACE INTO counts VALUES(?,?,?,?,?,?)');
    for (const r of rows) if (accept(JSON.stringify({ event: r.event, page: r.page, lang: r.lang, source: r.source }))) put.run(r.day, r.page, r.lang, r.source, r.event, r.n);
  });
  console.log(rows.length, 'totals from the website');
}

const html = () => report({
  local,
  counts: db.prepare("SELECT * FROM counts WHERE day>=date('now','-400 days')").all(),
  releases: db.prepare('SELECT * FROM downloads WHERE day=(SELECT max(day) FROM downloads) ORDER BY published DESC').all(),
  history: db.prepare('SELECT day,system,sum(n) AS total FROM downloads GROUP BY day,system').all(),
  traffic: db.prepare("SELECT * FROM traffic WHERE day>=date('now','-400 days')").all(),
  referrers: db.prepare('SELECT * FROM referrers WHERE day=(SELECT max(day) FROM referrers) ORDER BY views DESC').all(),
});

/* ------------------------------------------------------------------ preview and collector */
const increment = db.prepare(INCREMENT);
function receive(req, res, origin) {
  const h = req.headers;
  const no = refuse({ method: req.method, origin: h.origin, dnt: h.dnt, gpc: h['sec-gpc'], length: Number(h['content-length']), type: h['content-type'] }, origin);
  if (no) return res.writeHead(no).end();
  let body = '';
  req.on('data', (part) => { body += part; });
  req.on('end', () => {
    const row = accept(body);
    if (!row) return res.writeHead(400).end();
    try {
      increment.run(today(), row.page, row.lang, row.source, row.event);
      res.writeHead(204, { 'Access-Control-Allow-Origin': origin, Vary: 'Origin' }).end();
    } catch { res.writeHead(503).end(); }
  });
}

function serve() {
  const port = Number(process.env.PORT || (preview ? 7482 : 7483));
  const host = '127.0.0.1:' + port;
  const origin = preview ? 'http://' + host : ORIGIN;
  const root = preview && realpathSync(process.env.NAVA_SITE || '_site');
  const types = { '.html': 'text/html; charset=utf-8', '.css': 'text/css', '.js': 'text/javascript', '.json': 'application/json', '.mp4': 'video/mp4', '.svg': 'image/svg+xml', '.avif': 'image/avif',
    '.png': 'image/png', '.jpg': 'image/jpeg', '.woff2': 'font/woff2', '.vtt': 'text/vtt', '.xml': 'application/xml', '.txt': 'text/plain', '.webmanifest': 'application/manifest+json', '.ico': 'image/x-icon' };
  const server = createServer((req, res) => {
    res.setHeader('Cache-Control', 'no-store');
    if (req.url === '/collect') return receive(req, res, origin);
    // the collector has nothing to read: send it only POST /collect
    if (!preview || req.headers.host !== host || !['GET', 'HEAD'].includes(req.method)) return res.writeHead(404).end();
    try {
      const path = decodeURIComponent(new URL(req.url, origin).pathname);
      if (path === '/report') return res.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8' }).end(html());
      if (!path.startsWith('/nava-player/')) return res.writeHead(404).end();
      const file = realpathSync(resolve(root, path.slice('/nava-player/'.length) + (path.endsWith('/') ? 'index.html' : '')));
      if (!file.startsWith(root + sep)) return res.writeHead(404).end();
      let bytes = readFileSync(file); // a folder throws and ends as 404 below
      const ext = extname(file), type = { 'Content-Type': types[ext] || 'application/octet-stream' };
      if (ext === '.html') {
        // a preview never counts as a real visit, even if the site was built with the real address
        bytes = bytes.toString().replace(/<!--counter:([./]*):([a-z0-9-]+)-->/, '<script defer src="$1counts.js" data-endpoint="/collect" data-page="$2"></script>')
          .replace(/data-endpoint="[^"]+"/g, 'data-endpoint="/collect"');
      }
      const range = /^bytes=(\d+)-(\d*)$/.exec(req.headers.range || ''); // Safari and Chrome ask for films in parts
      if (range && Number(range[1]) < bytes.length) {
        const from = Number(range[1]), to = Math.min(range[2] ? Number(range[2]) : Infinity, bytes.length - 1);
        return res.writeHead(206, { ...type, 'Content-Range': `bytes ${from}-${to}/${bytes.length}` }).end(bytes.subarray(from, to + 1));
      }
      res.writeHead(200, { ...type, 'Accept-Ranges': 'bytes' }).end(bytes);
    } catch { res.writeHead(404).end(); }
  });
  server.requestTimeout = 10000;
  server.listen(port, '127.0.0.1', () => console.log(preview ? `${origin}/nava-player/fa/   ${origin}/nava-player/   ${origin}/report` : `Listening on ${host}/collect`));
}

if (mode === 'snapshot') { await snapshot(); traffic(); }
if (mode === 'pull') await pull();
if (preview || mode === 'collect') serve();
else {
  const target = join(dir, local ? 'preview.html' : 'report.html');
  writeFileSync(target, html());
  console.log(target);
  db.close();
}
