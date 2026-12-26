// Fail the Pages build if the bilingual pages, structured data or local links drift apart.
import assert from 'node:assert/strict';
import { readFileSync, statSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { GUIDES } from './guides.mjs';

const root = resolve(process.argv[2] ?? '_site');
const base = 'https://basiliemami1-art.github.io/nava-player/';
const read = file => readFileSync(join(root, file), 'utf8');
const urls = [...read('sitemap.xml').matchAll(/<loc>([^<]+)<\/loc>/g)].map(m => m[1]);
const expected = ['','fa/'].flatMap(lang => [base + lang, ...GUIDES.map(g => base + lang + 'guides/' + g.slug + '/')]);
assert.deepEqual(urls.sort(), expected.sort());
assert(read('robots.txt').includes('Sitemap: ' + base + 'sitemap.xml'));
const titles = new Set(), descriptions = new Set();
let checked = 0;
for (const url of urls) {
  const path = url.slice(base.length);
  const fa = path.startsWith('fa/');
  const slug = fa ? path.slice(3) : path;
  const html = read(path + 'index.html');
  assert(html.includes(`<html lang="${fa ? 'fa' : 'en'}" dir="${fa ? 'rtl' : 'ltr'}"`), url);
  assert(!/noindex|\{\{|\bundefined\b/i.test(html), url);
  assert.equal(html.match(/<h1\b/g)?.length, 1, url);
  assert.equal(html.match(/rel="canonical"/g)?.length, 1, url);
  assert(html.includes(`rel="canonical" href="${url}"`), url);
  for (const lang of ['fa','en','x-default']) {
    assert(html.includes(`hreflang="${lang}" href="${base}${lang === 'fa' ? 'fa/' : ''}${slug}"`), url);
  }
  const title = html.match(/<title>([^<]+)<\/title>/)?.[1];
  const desc = html.match(/<meta name="description" content="([^"]+)"/)?.[1];
  assert(title && desc && !titles.has(title) && !descriptions.has(desc), url);
  titles.add(title); descriptions.add(desc);
  const schemas = [...html.matchAll(/<script type="application\/ld\+json">([\s\S]*?)<\/script>/g)].map(m => JSON.parse(m[1]));
  const types = schemas.map(s => s['@type']);
  for (const type of slug ? ['TechArticle','BreadcrumbList'] : ['VideoObject','SoftwareApplication','FAQPage']) assert(types.includes(type), type);
  for (const s of schemas) for (const key of ['thumbnailUrl','contentUrl','image','screenshot']) {
    if (s[key]) assert(statSync(join(root, s[key].slice(base.length))).isFile(), s[key]);
  }
  for (const kind of ['setup','zip']) {
    const link = html.match(new RegExp(`data-asset="${kind}" href="([^"]+)"`))?.[1];
    assert(link && read('index.html').includes(`data-asset="${kind}" href="${link}"`), kind + ' ' + url);
  }
  for (const [,raw] of html.matchAll(/\s(?:src|href|poster|data-poster)="([^"]+)"/g)) {
    const link = new URL(raw, url);
    if (link.origin !== new URL(base).origin) continue;
    assert(link.href.startsWith(base), link.href);
    const local = decodeURIComponent(link.pathname.slice(new URL(base).pathname.length));
    const file = local.endsWith('/') || !local ? local + 'index.html' : local;
    assert(statSync(join(root,file)).isFile(), raw);
    if (link.hash && file.endsWith('.html')) assert(read(file).includes(`id="${link.hash.slice(1)}"`), url + ' -> ' + raw);
    checked++;
  }
  assert.equal(html.includes('data-endpoint='), Boolean(process.env.NAVA_STATS_URL?.trim()), url);
}
console.log(`Verified ${urls.length} pages, ${checked} local references, language pairs, metadata, JSON-LD and release links.`);
