// Do the two apps, their notes and the public pages agree about versions? Windows and Android are released separately, so nothing here
// may mix them up. Run it before a tag and on every change:
//   node .github/scripts/check-release.mjs             what the source and the documents say
//   node .github/scripts/check-release.mjs --live      also against GitHub: newer than the published ones, and "latest" is a Windows release
import assert from 'node:assert/strict';
import { existsSync, readFileSync } from 'node:fs';
import { newest, REPO, SYSTEMS } from './releases.mjs';

const read = (path) => readFileSync(new URL('../../' + path, import.meta.url), 'utf8').replace(/\r\n/g, '\n');
const one = (path, pattern) => { const m = pattern.exec(read(path)); assert(m, `${path}: ${pattern} not found`); return m[1]; };
const number = (v) => v.split('.').reduce((n, x) => n * 1000 + Number(x), 0);

const windows = one('src/NavaPlayer/NavaPlayer.csproj', /<Version>(\d+\.\d+\.\d+)<\/Version>/);
const gradle = 'android/app/build.gradle.kts';
const android = one(gradle, /versionName = "(\d+\.\d+\.\d+)"/), code = Number(one(gradle, /versionCode = (\d+)/));
console.log(`Windows ${windows}, Android ${android} (${code})`);

assert.equal(one('installer/NavaPlayer.iss', /AppVersion\s*(?:"|=)?\s*"?(\d+\.\d+\.\d+)/), windows, 'installer/NavaPlayer.iss has another version');
const changes = read('CHANGELOG.md');
assert(changes.includes(`\n## ${windows}\n`), `CHANGELOG.md has nothing about ${windows}`);
assert(changes.includes(`\n## Android ${android}\n`), `CHANGELOG.md has nothing about Android ${android}`);
for (const f of [`docs/release-notes/${windows}.md`, `docs/release-notes/android-${android}.md`]) assert(existsSync(new URL('../../' + f, import.meta.url)), `${f} is missing`);

// an installed app accepts an update only under the same name and the same certificate
const id = one(gradle, /applicationId = "([^"]+)"/);
assert.equal(id, 'io.github.basiliemami1_art.nava', 'another applicationId would be another app on every phone');
const print = /(?:[0-9A-F]{2}:){15}[0-9A-F]{2}\s+(?:[0-9A-F]{2}:){15}[0-9A-F]{2}/;
const known = 'AF:F6:DB:5D:DB:31:BF:02:E4:92:6A:48:FC:02:30:66 D3:6D:F8:67:51:2F:D0:74:D2:64:BE:FF:19:67:4C:08';
for (const f of ['docs/ANDROID.md', 'docs/ANDROID.fa.md', `docs/release-notes/android-${android}.md`, '.github/scripts/android-page.mjs']) assert.equal(print.exec(read(f))?.[0].replace(/\s+/, ' '), known, `${f}: another certificate`);

// each system reads only its own tags: the updater in the Windows app must never be offered an Android release, and the other way round
assert(SYSTEMS.windows.of.test('v' + windows) && !SYSTEMS.windows.of.test('android-v' + android));
assert(SYSTEMS.android.of.test('android-v' + android) && !SYSTEMS.android.of.test('v' + windows));

if (process.argv.includes('--live')) {
  const ask = async (path) => {
    const token = process.env.GITHUB_TOKEN;
    const res = await fetch(`https://api.github.com/repos/${REPO}/${path}`, { headers: { Accept: 'application/vnd.github+json', ...(token && { Authorization: `Bearer ${token}` }) }, signal: AbortSignal.timeout(20000) });
    assert(res.ok, `GitHub answered ${res.status}`);
    return res.json();
  };
  const out = newest(await ask('releases?per_page=100')), latest = (await ask('releases/latest')).tag_name;
  assert(SYSTEMS.windows.of.test(latest), `GitHub's latest release is ${latest}: older Windows apps look there for their update`);
  console.log(`published: Windows ${out.windows?.version}, Android ${out.android?.version}, latest ${latest}`);
  assert(number(windows) >= number(out.windows?.version ?? '0.0.0'), 'the Windows version in the source is older than the published one');
  assert(number(android) >= number(out.android?.version ?? '0.0.0'), 'the Android version in the source is older than the published one');
  if (out.android && android !== out.android.version) {
    const before = Number(/versionCode = (\d+)/.exec(await (await fetch(`https://raw.githubusercontent.com/${REPO}/android-v${out.android.version}/${gradle}`)).text())?.[1]);
    assert(before && code > before, `versionCode ${code} must be higher than ${before} of ${out.android.version}, or phones refuse the update`);
    console.log(`versionCode ${before} -> ${code}`);
  }
}
console.log('versions agree');
