// Fail the Pages build if a page, its translation, its structured data or a link drifts apart from the rest.
import assert from 'node:assert/strict';
import { existsSync, readFileSync, statSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { ANDROID } from './android-page.mjs';
import { GUIDES } from './guides.mjs';
import { PRIVACY } from './privacy.mjs';
import { facts, fileUrl, read as readReleases, SYSTEMS } from './releases.mjs';

const root = resolve(process.argv[2] ?? '_site');
const base = 'https://basiliemami1-art.github.io/nava-player/';
const read = file => readFileSync(join(root, file), 'utf8');
const releases = readReleases(join(root, 'releases.json'));
const urls = [...read('sitemap.xml').matchAll(/<loc>([^<]+)<\/loc>/g)].map(m => m[1]);
const expected = ['', 'fa/'].flatMap(lang => [lang, lang + ANDROID.paths.en, lang + PRIVACY.paths.en, ...GUIDES.map(g => `${lang}guides/${g.slug}/`)]).map(p => base + p);
assert.deepEqual([...urls].sort(), expected.sort());
assert(read('robots.txt').includes('Sitemap: ' + base + 'sitemap.xml'));
const titles = new Set(), descriptions = new Set();
const meta = (html, name) => html.match(new RegExp(`<meta (?:name|property)="${name}" content="([^"]*)"`))?.[1];
const local = (address) => address.slice(base.length);
let checked = 0;
for (const url of urls) {
  const path = local(url), fa = path.startsWith('fa/'), slug = fa ? path.slice(3) : path;
  const kind = !slug ? 'home' : slug === ANDROID.paths.en ? 'android' : slug === PRIVACY.paths.en ? 'privacy' : 'guide';
  const html = read(path + 'index.html');
  assert(html.includes(`<html lang="${fa ? 'fa' : 'en'}" dir="${fa ? 'rtl' : 'ltr'}"`), url);
  assert(!/noindex|\{\{|\bundefined\b|\bNaN\b|<!--(head|data)-->/i.test(html), url);
  assert.equal(html.match(/<h1\b/g)?.length, 1, url);

  // what search engines and link previews read
  assert.equal(html.match(/rel="canonical"/g)?.length, 1, url);
  assert(html.includes(`rel="canonical" href="${url}"`), url);
  for (const lang of ['fa', 'en', 'x-default']) assert(html.includes(`hreflang="${lang}" href="${base}${lang === 'fa' ? 'fa/' : ''}${slug}"`), url);
  const title = html.match(/<title>([^<]+)<\/title>/)?.[1], desc = meta(html, 'description');
  assert(title && desc && !titles.has(title) && !descriptions.has(desc), url);
  if (kind !== 'guide') {
    assert(title.length <= 65, `${url}: the title has ${title.length} characters`);
    assert(desc.length >= 70 && desc.length <= 175, `${url}: the description has ${desc.length} characters`);
  }
  titles.add(title); descriptions.add(desc);
  for (const name of ['og:title', 'og:description', 'og:image:alt', 'twitter:title', 'twitter:description', 'twitter:image:alt']) assert(meta(html, name), `${url}: no ${name}`);
  assert.equal(meta(html, 'og:url'), url);
  assert.equal(meta(html, 'twitter:card'), 'summary_large_image', url);
  for (const name of ['og:image', 'twitter:image']) assert(statSync(join(root, local(meta(html, name)))).isFile(), url);

  // structured data
  const schemas = [...html.matchAll(/<script type="application\/ld\+json">([\s\S]*?)<\/script>/g)].map(m => JSON.parse(m[1]));
  const types = schemas.map(s => s['@type']).sort();
  assert.deepEqual(types, { home: ['FAQPage', 'SoftwareApplication', 'SoftwareApplication', 'VideoObject', 'WebSite'], android: ['BreadcrumbList', 'FAQPage', 'SoftwareApplication'], guide: ['BreadcrumbList', 'TechArticle'], privacy: ['BreadcrumbList', 'WebPage'] }[kind], url);
  for (const s of schemas) {
    for (const key of ['thumbnailUrl', 'contentUrl', 'image', 'screenshot']) for (const f of [s[key] ?? []].flat()) assert(statSync(join(root, local(f))).isFile(), f);
    if (s['@type'] === 'SoftwareApplication') assert(Object.values(releases).some(r => r.version === s.softwareVersion && s.downloadUrl.includes(r.version)), url);
    if (s['@type'] === 'FAQPage') assert(s.mainEntity.length >= 5 && s.mainEntity.every(q => q.name && q.acceptedAnswer.text), url);
  }

  // every place that asks for a release fact shows it, and every download goes to the version in releases.json
  const { text, href } = facts(releases, fa ? 'fa' : 'en');
  const unescape = (t) => t.replaceAll('&quot;', '"').replaceAll('&amp;', '&') /* & last, or &amp;quot; would lose two layers */;
  for (const [, key, shown] of html.matchAll(/\sdata-rel="([\w.]+)"[^>]*>([^<]*)</g)) assert.equal(unescape(shown), text[key], `${url}: ${key}`);
  for (const [tag, key] of html.matchAll(/<a\b[^>]*\sdata-rel-href="([\w.]+)"[^>]*>/g)) assert(tag.includes(`href="${href[key]}"`), `${url}: ${key}`);
  const wanted = { home: ['windows.setup', 'windows.zip', 'android.arm64', 'android.armv7', 'android.x86_64'], android: ['android.arm64', 'android.armv7', 'android.x86_64'], guide: ['windows.setup', 'windows.zip'], privacy: [] }[kind];
  for (const key of wanted) assert(html.includes(`data-rel-href="${key}"`), `${url}: no link to ${key}`);

  // pictures: described, and with a size so the page doesn't jump while they load
  for (const [img] of html.matchAll(/<img\b[^>]*>/g)) {
    assert(/\salt="/.test(img), `${url}: no alt in ${img}`);
    const avif = /\ssrc="([^"]+)\.avif"/.exec(img)?.[1]; if (avif) assert(existsSync(join(root, local(new URL(avif + '.webp', url).href))), `${url}: ${avif}.avif has no WebP twin (tools: webp.py)`);
    assert(/\swidth="\d+"/.test(img) && /\sheight="\d+"/.test(img), `${url}: no size in ${img}`);
  }
  for (const [, raw] of html.matchAll(/\s(?:src|href|poster|data-poster)="([^"]+)"/g)) {
    const link = new URL(raw, url);
    if (link.origin !== new URL(base).origin) continue;
    assert(link.href.startsWith(base), link.href);
    const place = decodeURIComponent(link.pathname.slice(new URL(base).pathname.length));
    const file = place.endsWith('/') || !place ? place + 'index.html' : place;
    assert(existsSync(join(root, file)) && statSync(join(root, file)).isFile(), `${url} -> ${raw}`);
    if (link.hash && file.endsWith('.html')) assert(read(file).includes(`id="${link.hash.slice(1)}"`), url + ' -> ' + raw);
    checked++;
  }
  // a link to a page in the other language says so; every other link stays in the reader's language
  for (const [tag, raw] of html.matchAll(/<a\b[^>]*\shref="([^"#]+)(?:#[^"]*)?"[^>]*>/g)) {
    const link = new URL(raw, url);
    if (link.href.startsWith(base) && link.pathname.endsWith('/') && local(link.href).startsWith('fa/') !== fa) assert(tag.includes('hreflang='), `${url} -> ${raw}: another language`);
  }
  assert.equal(html.includes('data-endpoint='), Boolean(process.env.NAVA_STATS_URL?.trim()), url);
}
// each system has its own tag, so one never replaces the other
for (const [system, { files }] of Object.entries(SYSTEMS)) for (const name of Object.values(files)) {
  const link = fileUrl(system, releases[system].version, name(releases[system].version));
  assert(link.includes(system === 'android' ? '/android-v' : '/download/v'), link);
}
console.log(`Verified ${urls.length} pages, ${checked} local references, language pairs, metadata, JSON-LD, pictures and release links.`);
