// site/releases.json holds the newest public version for each system. Every page of the site is written from it.
//   node .github/scripts/releases.mjs live  <file>              ask GitHub (the Website workflow does this before each build);
//                                                              it also writes badges/{windows,android,all}.json, the download badges of the README
//   node .github/scripts/releases.mjs local <file> <system> <version> <folder> [date]   from files on this computer, to prepare a release
//   node .github/scripts/releases.mjs check <file>              does the file hold everything the site needs?
import { createHash } from 'node:crypto';
import { mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { pathToFileURL } from 'node:url';

const site = await import('data:text/javascript;base64,' + readFileSync(new URL('../../site/js/releases.js', import.meta.url)).toString('base64'));
export const { SYSTEMS, REPO, facts, newest, fileUrl } = site;

export function check(releases) {
  for (const [system, { files }] of Object.entries(SYSTEMS)) {
    const r = releases[system];
    if (!r || !/^\d+\.\d+\.\d+$/.test(r.version) || !/^\d{4}-\d\d-\d\d$/.test(r.date)) throw new Error(`releases.json: no valid ${system} version`);
    for (const [kind, name] of Object.entries(files)) {
      const f = r.files?.[kind];
      if (f?.name !== name(r.version) || !(f.size > 1e6) || !/^[0-9a-f]{64}$/.test(f.sha)) throw new Error(`releases.json: ${system} ${kind} is incomplete`);
    }
  }
  return releases;
}
export const read = (file) => check(JSON.parse(readFileSync(file, 'utf8')));
const save = (file, releases) => writeFileSync(file, JSON.stringify(check(releases), null, 2) + '\n');

async function main([mode, file, system, version, folder, date]) {
  if (mode === 'check') return console.log('ok:', Object.entries(read(file)).map(([s, r]) => `${s} ${r.version}`).join(', '));
  const kept = JSON.parse(readFileSync(file, 'utf8'));
  if (mode === 'local') {
    const files = Object.fromEntries(Object.entries(SYSTEMS[system].files).map(([kind, name]) => {
      const bytes = readFileSync(join(folder, name(version))); // size and checksum of the same bytes
      return [kind, { name: name(version), size: bytes.length, sha: createHash('sha256').update(bytes).digest('hex') }];
    }));
    kept[system] = { version, date: date ?? new Date().toISOString().slice(0, 10), files };
    save(file, kept);
  } else if (mode === 'live') {
    const token = process.env.GITHUB_TOKEN;
    const res = await fetch(`https://api.github.com/repos/${REPO}/releases?per_page=100`, {
      headers: { Accept: 'application/vnd.github+json', ...(token && { Authorization: `Bearer ${token}` }) }, signal: AbortSignal.timeout(20000),
    });
    if (!res.ok) throw new Error(`GitHub answered ${res.status}`);
    const found = newest(await res.json());
    // https://shields.io/badges/endpoint-badge: GitHub's own total would also count the checksum files and the film
    const badge = (name, label, downloads) => {
      mkdirSync(join(dirname(file), 'badges'), { recursive: true });
      writeFileSync(join(dirname(file), 'badges', `${name}.json`), JSON.stringify({ schemaVersion: 1, label, message: downloads.toLocaleString('en-US'), color: '12806F', cacheSeconds: 21600 }));
    };
    for (const s of Object.keys(SYSTEMS)) {
      if (!found[s]) { console.warn(`::warning::GitHub lists no complete ${s} release; the built-in ${kept[s].version} stays`); continue; }
      const { downloads, ...r } = found[s];
      kept[s] = r;
      badge(s, `${s === 'windows' ? 'Windows' : 'Android'} downloads`, downloads);
    }
    // the sum of the two above, so the three numbers always fit together
    if (found.windows && found.android) badge('all', 'total downloads', found.windows.downloads + found.android.downloads);
    save(file, kept);
  } else throw new Error('Choose live, local or check');
  console.log(Object.entries(kept).map(([s, r]) => `${s} ${r.version} (${r.date})`).join(', '));
}
if (process.argv[1] && import.meta.url === pathToFileURL(resolve(process.argv[1])).href) await main(process.argv.slice(2));
