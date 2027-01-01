// Writes every page of the site into its folder:
//   /, /fa/                    the home page (site/index.html, with the Persian text from home-text.mjs)
//   /android/, /fa/android/    Nava for Android (android-page.mjs)
//   /guides/<slug>/, /fa/…     the guides in guides.mjs
//   /privacy/, /fa/privacy/    the privacy policy (privacy.mjs)
//   /sitemap.xml               every page, with its translation
// Search engines list an address, not a language switch, so each language needs a real page.
// Versions, dates, sizes, checksums and links all come from releases.json (see releases.mjs).
// Used by build-site.ps1:  node .github/scripts/build-pages.mjs _site
import { mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { androidPage, ANDROID } from './android-page.mjs';
import { GUIDES, UPDATED } from './guides.mjs';
import { FA, META } from './home-text.mjs';
import { PRIVACY } from './privacy.mjs';
import { facts, read } from './releases.mjs';

const out = resolve(process.argv[2] ?? '_site');
const SITE = 'https://basiliemami1-art.github.io/nava-player/';
const releases = read(join(out, 'releases.json'));
const FACTS = { en: facts(releases, 'en'), fa: facts(releases, 'fa') };

const esc = (s) => String(s).replace(/&(?!\w+;)/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
// The text of a small piece of HTML: whatever stands between "<" and the next ">" goes, and no "<" is left over.
const plain = (html) => html.split('<').map((part, i) => (i ? part.slice(part.indexOf('>') + 1) : part)).join('').replace(/\s+/g, ' ').trim();
// Every AVIF picture has a WebP twin. A browser that can't read AVIF fails on the first one and takes the twins from then on.
const TWINS = `<script>
  addEventListener('error', function (e) {
    var i = e.target; if (i.tagName !== 'IMG' || !/\\.avif$/.test(i.src)) return;
    document.documentElement.classList.add('no-avif'); i.src = i.src.replace(/avif$/, 'webp');
  }, true);
</script>
`;
const save = (path, text) => { mkdirSync(join(out, path), { recursive: true }); writeFileSync(join(out, path, 'index.html'), once(text, '</head>', TWINS + '</head>')); };
/** Replaces exactly one place, so a change in index.html can't silently leave English on the Persian page. */
const once = (text, from, to) => {
  const parts = text.split(from);
  if (parts.length !== 2) throw new Error(`Expected one "${from}" in index.html, found ${parts.length - 1}`);
  return parts.join(to);
};

/* ------------------------------------------------------------------ parts every page shares */
// Without a configured host the site sends no events. Only the local preview replaces the comment.
const endpoint = process.env.NAVA_STATS_URL?.trim() || '';
if (endpoint && !/^https:\/\/[a-z0-9.-]+\/collect$/.test(endpoint)) throw new Error('Expected https://host/collect for NAVA_STATS_URL');
const counter = (root, slug) => endpoint
  ? `<script defer src="${root}counts.js" data-endpoint="${endpoint}" data-page="${slug}"></script>`
  : `<!--counter:${root}:${slug}-->`;
const structured = (obj) => `<script type="application/ld+json">\n${JSON.stringify(obj, null, 2).replace(/</g, '\\u003c')}\n</script>`;

/** Everything search engines and link previews read. `paths` holds the address of the page in both languages. */
function head({ lang, paths, title, description, ogTitle = title, short = description, image, alt, type = 'website', updated }) {
  const root = '../'.repeat(paths[lang].split('/').length - 1), url = SITE + paths[lang], [en, fa] = [SITE + paths.en, SITE + paths.fa], other = lang === 'fa' ? 'en_US' : 'fa_IR';
  return `<title>${esc(title)}</title>
<meta name="description" content="${esc(description)}">
<meta name="robots" content="max-image-preview:large">
<meta name="color-scheme" content="dark light">
<meta name="theme-color" content="#070B16">
<link rel="canonical" href="${url}">
<link rel="alternate" hreflang="en" href="${en}">
<link rel="alternate" hreflang="fa" href="${fa}">
<link rel="alternate" hreflang="x-default" href="${en}">
<link rel="icon" href="${root}favicon.ico" sizes="any">
<link rel="icon" type="image/png" href="${root}img/logo-64.png">
<link rel="apple-touch-icon" href="${root}img/apple-touch-icon.png">
<link rel="manifest" href="${root}site.webmanifest">
<meta property="og:type" content="${type}">
<meta property="og:locale" content="${lang === 'fa' ? 'fa_IR' : 'en_US'}">
<meta property="og:locale:alternate" content="${other}">
<meta property="og:site_name" content="${lang === 'fa' ? 'نوا پلیر' : 'Nava Player'}">
<meta property="og:title" content="${esc(ogTitle)}">
<meta property="og:description" content="${esc(short)}">
<meta property="og:url" content="${url}">
<meta property="og:image" content="${SITE}${image.path}">
<meta property="og:image:width" content="${image.width}">
<meta property="og:image:height" content="${image.height}">
<meta property="og:image:alt" content="${esc(alt)}">${updated ? `\n<meta property="article:modified_time" content="${updated}">` : ''}
<meta name="twitter:card" content="summary_large_image">
<meta name="twitter:title" content="${esc(ogTitle)}">
<meta name="twitter:description" content="${esc(short)}">
<meta name="twitter:image" content="${SITE}${image.path}">
<meta name="twitter:image:alt" content="${esc(alt)}">
<link rel="preload" href="${root}fonts/${lang === 'fa' ? 'vazirmatn-black' : 'vazirmatn-latin-black'}.woff2" as="font" type="font/woff2" crossorigin>`;
}

/** Puts the newest version's facts where the page asks for them (data-rel: a text, data-rel-href: a link). */
function fill(html, lang) {
  const { text, href } = FACTS[lang];
  html = html.replace(/(<(\w+)\b[^>]*\sdata-rel="([\w.]+)"[^>]*>)[^<]*(<\/\2>)/g, (_, open, tag, key, close) => {
    // a count is known only in the browser, from GitHub's answer
    if (text[key] === undefined) throw new Error(`releases.json has no "${key}"`);
    return open + esc(text[key]) + close;
  });
  return html.replace(/<a\b[^>]*\sdata-rel-href="([\w.]+)"[^>]*>/g, (tag, key) => {
    if (!href[key]) throw new Error(`releases.json has no link "${key}"`);
    return tag.replace(/\shref="[^"]*"/, '').replace(/^<a/, `<a href="${href[key]}"`);
  });
}

/** The questions of a page as search engines want them, read from the page itself so the two can't differ. */
const questions = (html, lang) => ({
  '@context': 'https://schema.org', '@type': 'FAQPage', inLanguage: lang,
  mainEntity: [...html.matchAll(/<details name="faq">\s*<summary[^>]*>([\s\S]*?)<\/summary>([\s\S]*?)<\/details>/g)].map(([, q, a]) => ({
    '@type': 'Question', name: plain(q), acceptedAnswer: { '@type': 'Answer', text: plain(a) },
  })),
});
const LICENSE = 'https://www.gnu.org/licenses/gpl-3.0.html';
const PUBLISHER = { '@type': 'Organization', name: 'Nava Player', url: SITE, logo: SITE + 'img/logo-256.png' };
const program = (lang, system, rest) => ({
  '@context': 'https://schema.org', '@type': 'SoftwareApplication', '@id': `${SITE}#${system}`,
  applicationCategory: 'MultimediaApplication', isAccessibleForFree: true, license: LICENSE,
  offers: { '@type': 'Offer', price: '0', priceCurrency: 'USD' }, publisher: PUBLISHER, inLanguage: ['fa', 'en'],
  softwareVersion: releases[system].version, datePublished: releases[system].date,
  sameAs: 'https://github.com/basiliemami1-art/nava-player',
  ...rest,
});
const file = (system, kind) => ({ downloadUrl: FACTS.en.href[`${system}.${kind}`], fileSize: `${Math.round(releases[system].files[kind].size / 1e6)} MB`, releaseNotes: FACTS.en.href[`${system}.notes`] });

/* ------------------------------------------------------------------ the home page, in both languages */
const home = readFileSync(join(out, 'index.html'), 'utf8');
const SOCIAL = { path: 'media/images/social.jpg', width: 1280, height: 640 };
function finishHome(html, lang) {
  const fa = lang === 'fa', meta = META[lang], name = fa ? 'نوا پلیر' : 'Nava Player', url = SITE + (fa ? 'fa/' : '');
  html = fill(html, lang);
  html = once(html, '<!--head-->', head({ lang, paths: { en: '', fa: 'fa/' }, ...meta, image: SOCIAL, alt: meta.imageAlt }));
  const shot = (f) => `${SITE}img/app/${lang}/${f}`;
  const data = [
    { '@context': 'https://schema.org', '@type': 'WebSite', name, alternateName: fa ? ['Nava Player', 'نوا'] : ['Nava', 'Nava Media Player', 'نوا پلیر'], url, inLanguage: lang, publisher: PUBLISHER },
    program(lang, 'windows', { name, alternateName: fa ? ['Nava Player', 'نوا'] : ['Nava', 'Nava Media Player', 'نوا پلیر'], url, description: meta.short, operatingSystem: 'Windows 10, Windows 11', processorRequirements: 'x64',
      image: SITE + SOCIAL.path, screenshot: shot('home-moon.avif'), ...file('windows', 'setup') }),
    program(lang, 'android', { name: fa ? 'نوا برای اندروید' : 'Nava for Android', url: SITE + ANDROID.paths[lang], description: ANDROID[lang].short, operatingSystem: 'Android 8.0 or newer',
      image: SITE + SOCIAL.path, screenshot: shot('phone-player.avif'), ...file('android', 'arm64') }),
    questions(html, lang),
    { '@context': 'https://schema.org', '@type': 'VideoObject', name: fa ? 'معرفی نوا پلیر در ۷۷ ثانیه' : 'Nava Player in 77 seconds', description: meta.short, inLanguage: lang,
      thumbnailUrl: `${SITE}media/video/poster-${lang}.jpg`, contentUrl: `${SITE}media/video/nava-tour-${lang}.mp4`, uploadDate: '2026-12-25T00:00:00Z', duration: 'PT77S' },
  ];
  if (fa) html = html.replace('Watch the film (MP4)', 'تماشای فیلم معرفی (MP4)');
  return once(html, '<!--data-->', data.map(structured).join('\n') + '\n' + counter(fa ? '../' : '', 'home'));
}

const missing = [];
const fa = (key) => FA[key] ?? (missing.push(key), '');
let page = home.replace('<html lang="en" dir="ltr"', '<html lang="fa" dir="rtl"');

// texts
page = page.replace(/(<(\w+)\b[^>]*\sdata-i18n="(\w+)"[^>]*>)([\s\S]*?)(<\/\2>)/g, (_, open, tag, key, old, close) => {
  if (/<\w/.test(old)) throw new Error(`data-i18n="${key}" holds other elements`);
  return open + esc(fa(key)) + close;
});
page = page.replace(/(<(\w+)\b[^>]*\sdata-i18n-html="(\w+)"[^>]*>)([\s\S]*?)(<\/\2>)/g, (_, open, tag, key, old, close) => {
  // the inner <span>s end before the element does: take the whole element, not up to its first child's end
  if (tag === 'span' && /<span/.test(old)) throw new Error(`data-i18n-html="${key}": use another element than <span>, it holds spans`);
  return open + fa(key) + close;
});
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
const unused = Object.keys(FA).filter((k) => !new RegExp(`data-i18n(-html)?="${k}"|data-i18n-attr="[^"]*:${k}[;"]`).test(home));
if (unused.length) throw new Error(`Persian texts no page uses: ${unused.join(', ')}`);

// the app's own screens, the film and its chapters exist in both languages
page = page.replaceAll('img/app/en/', 'img/app/fa/').replaceAll('nava-tour-en.', 'nava-tour-fa.').replace('nava-tour-fa.vtt" srclang="en" label="Description"', 'nava-tour-fa.vtt" srclang="fa" label="توضیح فیلم"').replaceAll('poster-en.jpg', 'poster-fa.jpg');
// files are one folder up; links to other sites, anchors and data stay as they are, and pages exist in the reader's language
page = page.replace(/\s(href|src|srcset|poster|data-poster)="(?!https?:|#|data:|mailto:|\/)([^"]*)"/g, ' $1="../$2"');
page = page.replaceAll('href="../guides/', 'href="guides/').replaceAll('href="../android/', 'href="android/').replaceAll('href="../privacy/', 'href="privacy/');
// the way back to English: the button in the bar and the first language in the footer
page = once(page, '<a class="tool tool--lang" id="langButton" href="../fa/" hreflang="fa" lang="fa" aria-label="فارسی">فا</a>',
  '<a class="tool tool--lang" id="langButton" href="../" hreflang="en" lang="en" aria-label="English">EN</a>');
page = once(page, '<a href="../fa/" lang="fa" dir="rtl" hreflang="fa">فارسی</a>', '<a href="../" lang="en" dir="ltr" hreflang="en">English</a>');
save('fa', finishHome(page, 'fa'));
save('', finishHome(home, 'en'));

/* ------------------------------------------------------------------ Nava for Android */
for (const lang of ['en', 'fa']) {
  const c = ANDROID[lang], url = SITE + ANDROID.paths[lang];
  let html = fill(androidPage(lang), lang);
  html = once(html, '<!--head-->', head({ lang, paths: ANDROID.paths, title: c.title, description: c.description, ogTitle: c.ogTitle, short: c.short, image: ANDROID.image(lang), alt: c.imageAlt }));
  const root = '../'.repeat(ANDROID.paths[lang].split('/').length - 1);
  save(ANDROID.paths[lang], once(html, '<!--data-->', [
    program(lang, 'android', { name: c.name, alternateName: lang === 'fa' ? 'Nava for Android' : 'نوا برای اندروید', url, description: c.short, operatingSystem: 'Android 8.0 or newer', processorRequirements: 'ARM64, ARMv7, x86_64',
      image: SITE + ANDROID.image(lang).path, screenshot: ANDROID.screenshots.map((f) => `${SITE}img/app/${lang}/${f}`), featureList: c.featureList, ...file('android', 'arm64') }),
    questions(html, lang),
    { '@context': 'https://schema.org', '@type': 'BreadcrumbList', itemListElement: [
      { '@type': 'ListItem', position: 1, name: lang === 'fa' ? 'نوا پلیر' : 'Nava Player', item: SITE + (lang === 'fa' ? 'fa/' : '') },
      { '@type': 'ListItem', position: 2, name: c.name, item: url }] },
  ].map(structured).join('\n') + '\n' + counter(root, 'android')));
}

/* ------------------------------------------------------------------ guides */
const T = {
  en: { home: 'Nava Player', get: 'Download', other: 'فارسی', otherShort: 'فا', more: 'More guides', updated: 'Updated', skip: 'Skip to content',
        ctaTitle: 'Get Nava Player', ctaText: 'Free and open source, for Windows 10 and 11. No ads, no account.', cta: 'Download installer', zip: 'Portable ZIP', check: 'Verify files and see installation instructions', trail: 'Breadcrumbs', source: 'Source code on GitHub',
        issue: 'Report a problem', privacy: 'Privacy policy', date: (d) => new Intl.DateTimeFormat('en-GB', { dateStyle: 'long', timeZone: 'UTC' }).format(d) },
  fa: { home: 'نوا پلیر', get: 'دانلود', other: 'English', otherShort: 'EN', more: 'راهنماهای دیگر', updated: 'به‌روزرسانی:', skip: 'رفتن به محتوا',
        ctaTitle: 'دریافت نوا پلیر', ctaText: 'رایگان و متن‌باز، برای ویندوز ۱۰ و ۱۱. بدون تبلیغ و بدون حساب کاربری.', cta: 'دانلود نسخهٔ نصبی', zip: 'نسخهٔ قابل‌حمل (ZIP)', check: 'بررسی اصالت فایل‌ها و راهنمای نصب', trail: 'مسیر صفحه', source: 'کد منبع در گیت‌هاب',
        issue: 'گزارش مشکل', privacy: 'حریم خصوصی', date: (d) => new Intl.DateTimeFormat('fa-IR', { dateStyle: 'long', timeZone: 'UTC' }).format(d) },
};
const path = (lang, slug) => `${lang === 'fa' ? 'fa/' : ''}guides/${slug}/`;
for (const g of GUIDES) {
  for (const lang of ['en', 'fa']) {
    const c = g[lang], t = T[lang], other = lang === 'fa' ? 'en' : 'fa';
    const root = lang === 'fa' ? '../../../' : '../../';      // the folder with style.css
    const homeUrl = '../../';                                  // the home page in this language
    const updated = g.updated || UPDATED;
    const crumbs = {
      '@context': 'https://schema.org', '@type': 'BreadcrumbList',
      itemListElement: [
        { '@type': 'ListItem', position: 1, name: t.home, item: SITE + (lang === 'fa' ? 'fa/' : '') },
        { '@type': 'ListItem', position: 2, name: c.nav, item: SITE + path(lang, g.slug) },
      ],
    };
    const body = c.body.replaceAll('{{home}}', homeUrl).trim();
    const image = `${SITE}media/images/${g.image.file}`;
    const data = {
      '@context': 'https://schema.org', '@type': 'TechArticle', headline: c.title, description: c.description, inLanguage: lang,
      image, dateModified: updated, mainEntityOfPage: SITE + path(lang, g.slug),
      author: PUBLISHER, publisher: PUBLISHER,
      about: { '@type': 'SoftwareApplication', name: 'Nava Player', operatingSystem: 'Windows 10, Windows 11', applicationCategory: 'MultimediaApplication',
        offers: { '@type': 'Offer', price: '0', priceCurrency: 'USD' } },
    };
    save(path(lang, g.slug), `<!doctype html>
<html lang="${lang}" dir="${lang === 'fa' ? 'rtl' : 'ltr'}" data-skin="nava">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1, viewport-fit=cover">
${head({ lang, paths: { en: path('en', g.slug), fa: path('fa', g.slug) }, title: `${c.title} | ${t.home}`, ogTitle: c.title, description: c.description, image: { path: `media/images/${g.image.file}`, ...g.image }, alt: c.alt, type: 'article', updated })}
<link rel="stylesheet" href="${root}style.css">
<script>
  try { var skin = localStorage.getItem('nava.skin'); if (skin) document.documentElement.dataset.skin = skin; } catch (e) { /* private mode */ }
</script>
${structured(data)}
${structured(crumbs)}
${counter(root, g.slug)}
</head>
<body class="guide-page">
<a class="skip" href="#main">${t.skip}</a>
<header class="bar is-solid">
  <a class="brand" href="${homeUrl}"><img src="${root}img/logo-64.png" alt="" width="32" height="32"><span>${t.home}</span></a>
  <div class="bar-tools">
    <a class="tool tool--lang" href="${root}${path(other, g.slug)}" hreflang="${other}" lang="${other}" aria-label="${t.other}">${t.otherShort}</a>
    <a class="tool tool--cta" href="#download">${t.get}</a>
  </div>
</header>
<main id="main" class="guide">
  <nav class="crumbs" aria-label="${t.trail}"><a href="${homeUrl}">${t.home}</a><span aria-hidden="true">/</span><span aria-current="page">${esc(c.nav)}</span></nav>
  <article>
    <h1>${esc(c.title)}</h1>
    <p class="guide-intro">${c.intro}</p>
    <img class="guide-shot" fetchpriority="high" decoding="async" src="${root}media/images/${g.image.file}" width="${g.image.width}" height="${g.image.height}" alt="${esc(c.alt)}">${c.caption ? `\n    <p class="guide-caption">${c.caption.replaceAll('{{home}}', homeUrl)}</p>` : ''}
${body}
    <p class="guide-date">${t.updated} <time datetime="${updated}">${t.date(new Date(updated))}</time></p>
  </article>
  <aside class="guide-get" id="download">
    <h2>${t.ctaTitle}</h2>
    <p>${t.ctaText}</p>
    <div class="guide-actions">
      <a class="btn btn--primary" data-rel-href="windows.setup" href="${FACTS[lang].href['windows.setup']}">${t.cta}</a>
      <a class="btn btn--ghost" data-rel-href="windows.zip" href="${FACTS[lang].href['windows.zip']}">${t.zip}</a>
    </div>
    <a class="guide-check" href="${homeUrl}#download">${t.check}</a>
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
  <a href="https://github.com/basiliemami1-art/nava-player/issues/new/choose">${t.issue}</a>
  <a href="${homeUrl}privacy/">${t.privacy}</a>
</div></footer>
</body>
</html>
`);
  }
}

/* ------------------------------------------------------------------ the privacy policy */
for (const lang of ['en', 'fa']) {
  const c = PRIVACY[lang], t = T[lang], other = lang === 'fa' ? 'en' : 'fa', root = lang === 'fa' ? '../../' : '../', homeUrl = '../', url = SITE + PRIVACY.paths[lang];
  save(PRIVACY.paths[lang], `<!doctype html>
<html lang="${lang}" dir="${lang === 'fa' ? 'rtl' : 'ltr'}" data-skin="nava">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1, viewport-fit=cover">
${head({ lang, paths: PRIVACY.paths, title: c.title, description: c.description, image: PRIVACY.image, alt: c.alt, type: 'article', updated: PRIVACY.updated })}
<link rel="stylesheet" href="${root}style.css">
<script>
  try { var skin = localStorage.getItem('nava.skin'); if (skin) document.documentElement.dataset.skin = skin; } catch (e) { /* private mode */ }
</script>
${structured({ '@context': 'https://schema.org', '@type': 'WebPage', name: c.title, description: c.description, url, inLanguage: lang, dateModified: PRIVACY.updated, publisher: PUBLISHER, about: { '@id': `${SITE}#windows` } })}
${structured({ '@context': 'https://schema.org', '@type': 'BreadcrumbList', itemListElement: [
    { '@type': 'ListItem', position: 1, name: t.home, item: SITE + (lang === 'fa' ? 'fa/' : '') },
    { '@type': 'ListItem', position: 2, name: c.nav, item: url }] })}
${counter(root, 'privacy')}
</head>
<body class="guide-page">
<a class="skip" href="#main">${t.skip}</a>
<header class="bar is-solid">
  <a class="brand" href="${homeUrl}"><img src="${root}img/logo-64.png" alt="" width="32" height="32"><span>${t.home}</span></a>
  <div class="bar-tools">
    <a class="tool tool--lang" href="${root}${PRIVACY.paths[other]}" hreflang="${other}" lang="${other}" aria-label="${t.other}">${t.otherShort}</a>
    <a class="tool tool--cta" href="${homeUrl}#download">${t.get}</a>
  </div>
</header>
<main id="main" class="guide policy">
  <nav class="crumbs" aria-label="${t.trail}"><a href="${homeUrl}">${t.home}</a><span aria-hidden="true">/</span><span aria-current="page">${esc(c.nav)}</span></nav>
  <article>
    <h1>${esc(c.title)}</h1>
    <p class="guide-intro">${c.intro}</p>
${c.body.trim()}
    <p class="guide-date">${t.updated} <time datetime="${PRIVACY.updated}">${t.date(new Date(PRIVACY.updated))}</time></p>
  </article>
</main>
<footer class="foot"><div class="wrap guide-foot">
  <a href="${homeUrl}">${t.home}</a>
  <a href="https://github.com/basiliemami1-art/nava-player">${t.source}</a>
  <a href="https://github.com/basiliemami1-art/nava-player/issues/new/choose">${t.issue}</a>
</div></footer>
</body>
</html>
`);
}

/* ------------------------------------------------------------------ sitemap */
const entries = [['', 'fa/'], [ANDROID.paths.en, ANDROID.paths.fa], ...GUIDES.map((g) => [path('en', g.slug), path('fa', g.slug)]), [PRIVACY.paths.en, PRIVACY.paths.fa]];
const alternates = ([en, faPath]) => [['en', en], ['fa', faPath], ['x-default', en]]
  .map(([lang, p]) => `    <xhtml:link rel="alternate" hreflang="${lang}" href="${SITE}${p}"/>`).join('\n');
writeFileSync(join(out, 'sitemap.xml'), `<?xml version="1.0" encoding="UTF-8"?>
<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9" xmlns:xhtml="http://www.w3.org/1999/xhtml">
${entries.flatMap((pair) => pair.map((p) => `  <url>\n    <loc>${SITE}${p}</loc>\n${alternates(pair)}\n  </url>`)).join('\n')}
</urlset>
`);
console.log(`pages: 2 home, 2 Android, ${GUIDES.length * 2} guides, 2 privacy, sitemap with ${entries.length * 2} addresses`);
