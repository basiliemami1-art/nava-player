// Writes the pages that are made from other files of the site:
//   /fa/                       the home page in Persian, as its own page with its own address (text from data.js)
//   /guides/<slug>/, /fa/…     the guides in guides.mjs
//   /sitemap.xml               every page, with its translation
// Search engines list an address, not a language switch, so each language needs a real page.
// Used by build-site.ps1:  node .github/scripts/build-pages.mjs _site
import { mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { GUIDES, UPDATED } from './guides.mjs';

const out = resolve(process.argv[2] ?? '_site');
const SITE = 'https://basiliemami1-art.github.io/nava-player/';
// data.js is a module for the browser; read it as one here too, whatever package.json says
const { FA, META } = await import('data:text/javascript;base64,' + readFileSync(join(out, 'data.js')).toString('base64'));
const home = readFileSync(join(out, 'index.html'), 'utf8');

const esc = (s) => s.replace(/&(?!\w+;)/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
// The text of a small piece of HTML: whatever stands between "<" and the next ">" goes, and no "<" is left over.
const plain = (html) => html.split('<').map((part, i) => (i ? part.slice(part.indexOf('>') + 1) : part)).join('');
const save = (path, text) => { mkdirSync(join(out, path), { recursive: true }); writeFileSync(join(out, path, 'index.html'), text); };
/** Replaces exactly one place, so a change in index.html can't silently leave English on the Persian page. */
const once = (text, from, to) => {
  const parts = text.split(from);
  if (parts.length !== 2) throw new Error(`Expected one "${from}" in index.html, found ${parts.length - 1}`);
  return parts.join(to);
};

/* ------------------------------------------------------------------ checks */
const app = readFileSync(join(out, 'app.js'), 'utf8');
for (const kind of ['setup', 'zip']) {
  const hash = home.match(new RegExp(`data-hash="${kind}"[\\s\\S]*?<code dir="ltr">([0-9a-f]{64})<`))?.[1];
  if (!hash || !app.includes(hash)) throw new Error(`The ${kind} SHA-256 in index.html isn't the one in app.js`);
}
const versions = new Set([...home.matchAll(/releases\/download\/v([\d.]+)\//g)].map((m) => m[1]));
if (versions.size !== 1) throw new Error(`index.html links to several versions: ${[...versions]}`);

/* ------------------------------------------------------------------ the home page in Persian */
const missing = [];
const fa = (key) => FA[key] ?? (missing.push(key), '');
let page = home.replace('<html lang="en" dir="ltr"', '<html lang="fa" dir="rtl"');

// texts
page = page.replace(/(<(\w+)\b[^>]*\sdata-i18n="(\w+)"[^>]*>)([\s\S]*?)(<\/\2>)/g, (_, open, tag, key, old, close) => {
  if (/<\w/.test(old)) throw new Error(`data-i18n="${key}" holds other elements`);
  return open + esc(fa(key)) + close;
});
page = page.replace(/(<(\w+)\b[^>]*\sdata-i18n-html="(\w+)"[^>]*>)([\s\S]*?)(<\/\2>)/g, (_, open, tag, key, old, close) => open + fa(key) + close);
page = page.replace(/<[^>]*\sdata-i18n-attr="([^"]+)"[^>]*>/g, (tag, pairs) => {
  for (const pair of pairs.split(';')) {
    const [attr, key] = pair.split(':');
    const text = `${attr}="${esc(fa(key))}"`;
    const at = new RegExp(`\\s${attr}="[^"]*"`);
    tag = at.test(tag) ? tag.replace(at, () => ' ' + text) : tag.replace(/\s*\/?>$/, (end) => ` ${text}${end}`);
  }
  return tag;
});
if (missing.length) throw new Error(`No Persian text for: ${missing.join(', ')}`);

// the app's own screens, the film and its chapters exist in both languages
page = page.replaceAll('img/app/en/', 'img/app/fa/').replaceAll('nava-tour-en.', 'nava-tour-fa.').replace('nava-tour-fa.vtt" srclang="en" label="Description"', 'nava-tour-fa.vtt" srclang="fa" label="توضیح فیلم"').replaceAll('poster-en.jpg', 'poster-fa.jpg');

// files are one folder up; links to other sites, anchors and data stay as they are
page = page.replace(/\s(href|src|srcset|poster|data-poster)="(?!https?:|#|data:|mailto:|\/)([^"]*)"/g, ' $1="../$2"');

// head
page = page.replaceAll(esc(META.en.title), esc(META.fa.title));
page = page.replaceAll(META.en.description, META.fa.description);
page = once(page, META.en.imageAlt, META.fa.imageAlt);
page = page.replaceAll(META.en.ogTitle, META.fa.ogTitle).replaceAll(META.en.short, META.fa.short);
page = once(page, `<link rel="canonical" href="${SITE}">`, `<link rel="canonical" href="${SITE}fa/">`);
page = once(page, `<meta property="og:url" content="${SITE}">`, `<meta property="og:url" content="${SITE}fa/">`);
page = once(page, '<meta property="og:locale" content="en_US">', '<meta property="og:locale" content="fa_IR">');
page = once(page, '<meta property="og:locale:alternate" content="fa_IR">', '<meta property="og:locale:alternate" content="en_US">');
page = once(page, `"url": "${SITE}"`, `"url": "${SITE}fa/"`);
page = once(page, '"name": "Nava Player",', '"name": "نوا پلیر",');
page = once(page, '"alternateName": "نوا پلیر",', '"alternateName": "Nava Player",');
const questions = Object.keys(FA).filter((k) => /^q\d+$/.test(k)).map((k) => ({
  '@type': 'Question', name: FA[k], acceptedAnswer: { '@type': 'Answer', text: plain(FA[k.replace('q', 'a')]) },
}));
let faq = 0;
page = page.replace(/(<script type="application\/ld\+json">\s*)(\{[\s\S]*?\})(\s*<\/script>)/g, (all, open, json, close) => {
  const data = JSON.parse(json);
  if (data['@type'] !== 'FAQPage') return all;
  faq++;
  return open + JSON.stringify({ ...data, inLanguage: 'fa', mainEntity: questions }, null, 2) + close;
});
if (faq !== 1) throw new Error('index.html has no FAQPage data');

// the way back to English: the button in the bar and the first language in the footer
page = once(page, '<a class="tool tool--lang" id="langButton" href="../fa/" hreflang="fa" lang="fa" aria-label="فارسی">فا</a>',
  '<a class="tool tool--lang" id="langButton" href="../" hreflang="en" lang="en" aria-label="English">EN</a>');
page = once(page, '<a href="../fa/" lang="fa" dir="rtl" hreflang="fa">فارسی</a>', '<a href="../" lang="en" dir="ltr" hreflang="en">English</a>');
// guides in the reader's language
page = page.replaceAll('href="../guides/', 'href="guides/');
save('fa', page);

/* ------------------------------------------------------------------ guides */
const T = {
  en: { home: 'Nava Player', get: 'Download', other: 'فارسی', otherShort: 'فا', more: 'More guides', updated: 'Updated', skip: 'Skip to content',
        ctaTitle: 'Get Nava Player', ctaText: 'Free and open source, for Windows 10 and 11. No ads, no account.', cta: 'Download for Windows', source: 'Source code on GitHub',
        issue: 'Report a problem', date: (d) => new Intl.DateTimeFormat('en-GB', { dateStyle: 'long', timeZone: 'UTC' }).format(d) },
  fa: { home: 'نوا پلیر', get: 'دانلود', other: 'English', otherShort: 'EN', more: 'راهنماهای دیگر', updated: 'به‌روزرسانی:', skip: 'رفتن به محتوا',
        ctaTitle: 'دریافت نوا پلیر', ctaText: 'رایگان و متن‌باز، برای ویندوز ۱۰ و ۱۱. بدون تبلیغ و بدون حساب کاربری.', cta: 'دانلود برای ویندوز', source: 'کد منبع در گیت‌هاب',
        issue: 'گزارش مشکل', date: (d) => new Intl.DateTimeFormat('fa-IR', { dateStyle: 'long', timeZone: 'UTC' }).format(d) },
};
const path = (lang, slug) => `${lang === 'fa' ? 'fa/' : ''}guides/${slug}/`;
for (const g of GUIDES) {
  for (const lang of ['en', 'fa']) {
    const c = g[lang], t = T[lang], other = lang === 'fa' ? 'en' : 'fa';
    const root = lang === 'fa' ? '../../../' : '../../';      // the folder with style.css
    const homeUrl = '../../';                                  // the home page in this language
    const body = c.body.replaceAll('{{home}}', homeUrl).trim();
    const image = `${SITE}media/images/${g.image.file}`;
    const data = {
      '@context': 'https://schema.org', '@type': 'TechArticle', headline: c.title, description: c.description, inLanguage: lang,
      image, dateModified: UPDATED, mainEntityOfPage: SITE + path(lang, g.slug),
      author: { '@type': 'Organization', name: 'Nava Player', url: SITE },
      about: { '@type': 'SoftwareApplication', name: 'Nava Player', operatingSystem: 'Windows 10, Windows 11', applicationCategory: 'MultimediaApplication',
        offers: { '@type': 'Offer', price: '0', priceCurrency: 'USD' } },
    };
    save(path(lang, g.slug), `<!doctype html>
<html lang="${lang}" dir="${lang === 'fa' ? 'rtl' : 'ltr'}" data-skin="nava">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1, viewport-fit=cover">
<title>${esc(c.title)}</title>
<meta name="description" content="${esc(c.description)}">
<meta name="color-scheme" content="dark light">
<meta name="theme-color" content="#070B16">
<link rel="canonical" href="${SITE}${path(lang, g.slug)}">
<link rel="alternate" hreflang="en" href="${SITE}${path('en', g.slug)}">
<link rel="alternate" hreflang="fa" href="${SITE}${path('fa', g.slug)}">
<link rel="alternate" hreflang="x-default" href="${SITE}${path('en', g.slug)}">
<link rel="icon" href="${root}favicon.ico" sizes="any">
<link rel="icon" type="image/png" href="${root}img/logo-64.png">
<link rel="apple-touch-icon" href="${root}img/apple-touch-icon.png">
<meta property="og:type" content="article">
<meta property="og:site_name" content="Nava Player">
<meta property="og:title" content="${esc(c.title)}">
<meta property="og:description" content="${esc(c.description)}">
<meta property="og:url" content="${SITE}${path(lang, g.slug)}">
<meta property="og:image" content="${image}">
<meta property="og:image:width" content="${g.image.width}">
<meta property="og:image:height" content="${g.image.height}">
<meta name="twitter:card" content="summary_large_image">
<link rel="stylesheet" href="${root}style.css">
<script>
  try { var skin = localStorage.getItem('nava.skin'); if (skin) document.documentElement.dataset.skin = skin; } catch (e) { /* private mode */ }
  // choosing the other language here also chooses it for the home page
  addEventListener('click', function (e) {
    var a = e.target.closest && e.target.closest('a[hreflang]');
    if (a) try { localStorage.setItem('nava.lang', a.hreflang); } catch (x) { /* private mode */ }
  });
</script>
<script type="application/ld+json">
${JSON.stringify(data, null, 2).replace(/</g, '\\u003c')}
</script>
</head>
<body class="guide-page">
<a class="skip" href="#main">${t.skip}</a>
<header class="bar is-solid">
  <a class="brand" href="${homeUrl}"><img src="${root}img/logo-64.png" alt="" width="32" height="32"><span>${t.home}</span></a>
  <div class="bar-tools">
    <a class="tool tool--lang" href="${root}${path(other, g.slug)}" hreflang="${other}" lang="${other}" aria-label="${t.other}">${t.otherShort}</a>
    <a class="tool tool--cta" href="${homeUrl}#download">${t.get}</a>
  </div>
</header>
<main id="main" class="guide">
  <article>
    <h1>${esc(c.title)}</h1>
    <p class="guide-intro">${c.intro}</p>
    <img class="guide-shot" src="${root}media/images/${g.image.file}" width="${g.image.width}" height="${g.image.height}" alt="${esc(c.alt)}">${c.caption ? `\n    <p class="guide-caption">${esc(c.caption)}</p>` : ''}
${body}
    <p class="guide-date">${t.updated} <time datetime="${UPDATED}">${t.date(new Date(UPDATED))}</time></p>
  </article>
  <aside class="guide-get">
    <h2>${t.ctaTitle}</h2>
    <p>${t.ctaText}</p>
    <a class="btn btn--primary" href="${homeUrl}#download">${t.cta}</a>
  </aside>
  <nav class="guide-more" aria-labelledby="more">
    <h2 id="more">${t.more}</h2>
    <ul>
${GUIDES.filter((o) => o !== g).map((o) => `      <li><a href="../${o.slug}/">${esc(o[lang].nav)}</a></li>`).join('\n')}
    </ul>
  </nav>
</main>
<footer class="foot"><div class="wrap guide-foot">
  <a href="${homeUrl}">${t.home}</a>
  <a href="https://github.com/basiliemami1-art/nava-player">${t.source}</a>
  <a href="https://github.com/basiliemami1-art/nava-player/issues/new">${t.issue}</a>
</div></footer>
</body>
</html>
`);
  }
}

/* ------------------------------------------------------------------ sitemap */
const entries = [['', 'fa/'], ...GUIDES.map((g) => [path('en', g.slug), path('fa', g.slug)])];
const alternates = ([en, faPath]) => [['en', en], ['fa', faPath], ['x-default', en]]
  .map(([lang, p]) => `    <xhtml:link rel="alternate" hreflang="${lang}" href="${SITE}${p}"/>`).join('\n');
writeFileSync(join(out, 'sitemap.xml'), `<?xml version="1.0" encoding="UTF-8"?>
<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9" xmlns:xhtml="http://www.w3.org/1999/xhtml">
${entries.flatMap((pair) => pair.map((p) => `  <url>\n    <loc>${SITE}${p}</loc>\n${alternates(pair)}\n  </url>`)).join('\n')}
</urlset>
`);
console.log(`pages: fa/, ${GUIDES.length * 2} guides, sitemap with ${entries.length * 2} addresses`);
