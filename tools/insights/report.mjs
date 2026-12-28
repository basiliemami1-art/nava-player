// The owner's private report, in Persian: one HTML file without network requests.
// Three different things are kept apart: a click on the site, a download GitHub counted, and an installation (which nobody can count).
import { GUIDES } from '../../.github/scripts/guides.mjs';
import { ANDROID, growth, monthOf, numbers, REPO, SEARCH, today, weekOf, WINDOWS } from './core.mjs';

const num = (n) => (n === null || n === undefined ? '—' : Number(n).toLocaleString('fa-IR'));
const percent = (r) => (r === null ? '—' : r.toLocaleString('fa-IR', { style: 'percent', maximumFractionDigits: 1 }));
const esc = (s) => String(s).replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' })[c]);
const ltr = (s) => `<bdi dir="ltr">${esc(s)}</bdi>`;
const date = (d) => new Intl.DateTimeFormat('fa-IR', { dateStyle: 'medium', timeZone: 'UTC' }).format(new Date(d + 'T00:00:00Z'));
const PAGES = { home: 'صفحهٔ اصلی', android: 'نوا برای اندروید', ...Object.fromEntries(GUIDES.map((g) => [g.slug, g.fa.nav])) };
const SOURCES = { direct: 'مستقیم یا نامشخص', internal: 'از صفحه‌های خود سایت', github: 'گیت‌هاب', google: 'گوگل', bing: 'بینگ', duckduckgo: 'DuckDuckGo', yandex: 'یاندکس', yahoo: 'یاهو', brave: 'Brave', ecosia: 'Ecosia',
  aparat: 'آپارات', virgool: 'ویرگول', youtube: 'یوتیوب', telegram: 'تلگرام', instagram: 'اینستاگرام', reddit: 'Reddit', alternativeto: 'AlternativeTo', other: 'سایت‌های دیگر' };
const FILES = { setup: 'ویندوز، نصبی', zip: 'ویندوز، قابل‌حمل', 'apk-arm64': 'اندروید ARM64', 'apk-armv7': 'اندروید ARMv7', 'apk-x86_64': 'اندروید x86_64' };

function table(caption, head, rows, empty = 'هنوز چیزی ثبت نشده است.') {
  if (!rows.length) return `<h3>${caption}</h3><p class="empty">${empty}</p>`;
  return `<div class="scroll"><table><caption>${caption}</caption><thead><tr>${head.map((h) => `<th scope="col">${h}</th>`).join('')}</tr></thead>
<tbody>${rows.map(([first, ...rest]) => `<tr><th scope="row">${first}</th>${rest.map((v) => `<td>${v}</td>`).join('')}</tr>`).join('\n')}</tbody></table></div>`;
}
const bar = (n, most) => `<span class="bar"><i style="inline-size:${most ? Math.round((n / most) * 100) : 0}%"></i></span>${num(n)}`;

export function report({ counts, releases, history, traffic = [], referrers = [], local }) {
  const now = today(), first = (days) => new Date(Date.parse(now) - (days - 1) * 864e5).toISOString().slice(0, 10);
  const recent = counts.filter((r) => r.day >= first(30));
  const sum = (rows, events) => rows.reduce((n, r) => n + (events.includes(r.event) ? r.n : 0), 0);

  // weeks and months: what the site saw, and how far GitHub's totals grew
  const periods = (of, span, label, keep) => {
    const site = Map.groupBy(counts, (r) => of(r.day)), grown = growth(history, of);
    return [...new Set([...site.keys(), ...grown.keys()])].sort().reverse().slice(0, keep).map((p) => {
      const list = site.get(p), n = list && numbers(list, span), g = grown.get(p) ?? {};
      return [label(p), num(n?.views), num(n?.visitors), num(n?.windows), num(n?.android), percent(n ? n.rate : null), num(g.windows), num(g.android)];
    });
  };
  const head = ['نمایش صفحه', 'بازدیدکننده (تخمینی)', 'کلیک دانلود ویندوز', 'کلیک دانلود اندروید', 'نرخ تبدیل', 'دانلود ویندوز در گیت‌هاب', 'دانلود اندروید در گیت‌هاب'];
  const monday = (week) => {
    const [y, w] = week.split('-W').map(Number), jan4 = new Date(Date.UTC(y, 0, 4));
    return new Date(jan4.getTime() + ((w - 1) * 7 - ((jan4.getUTCDay() || 7) - 1)) * 864e5).toISOString().slice(0, 10);
  };
  const month = (m) => new Intl.DateTimeFormat('fa-IR-u-ca-gregory', { month: 'long', year: 'numeric', timeZone: 'UTC' }).format(new Date(m + '-01T00:00:00Z'));

  const by = (key, names, rows = recent) => {
    const list = [...Map.groupBy(rows, (r) => r[key])].map(([id, l]) => ({ id, views: sum(l, ['view']), clicks: sum(l, ['download']), windows: sum(l, WINDOWS), android: sum(l, ANDROID) }))
      .filter((r) => r.views || r.clicks).sort((a, b) => b.views - a.views);
    const most = Math.max(...list.map((r) => r.views), 1);
    return list.map((r) => [names[r.id] ?? esc(r.id), bar(r.views, most), num(r.windows), num(r.android), percent(r.views ? r.clicks / r.views : null)]);
  };
  const cols = ['نمایش صفحه', 'کلیک ویندوز', 'کلیک اندروید', 'نرخ تبدیل'];
  const search = recent.filter((r) => SEARCH.includes(r.source));

  // GitHub: what was really fetched, Windows and Android apart
  const total = (list) => list.reduce((n, r) => n + r.n, 0);
  const system = (name, title, files) => {
    const list = releases.filter((r) => r.system === name), versions = [...Map.groupBy(list, (r) => r.version)];
    const most = Math.max(...versions.map(([, l]) => total(l)), 1);
    return `<section><h2>${title}</h2><p class="big">${num(total(list))} <small>دانلود کامل در گیت‌هاب، همهٔ نسخه‌ها</small></p>
${table('دانلود هر نسخه', ['نسخه', 'مجموع', ...files.map((f) => FILES[f])], versions.map(([v, l]) => [ltr(v), bar(total(l), most), ...files.map((f) => num(l.find((r) => r.file === f)?.n ?? 0))]), 'هنوز نسخه‌ای ثبت نشده است.')}</section>`;
  };
  const latest = history.length ? [...history].sort((a, b) => b.day.localeCompare(a.day))[0].day : null;
  const visits = traffic.filter((t) => t.day >= first(14));

  return `<!doctype html>
<html lang="fa" dir="rtl"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<meta name="robots" content="noindex,nofollow"><title>گزارش نوا پلیر</title>
<style>
*{box-sizing:border-box}body{background:#0a1120;color:#edf4ff;font:16px/1.85 "Vazirmatn","Segoe UI",Tahoma,sans-serif;margin:0}
main{max-width:1160px;margin:auto;padding:clamp(14px,4vw,48px)}h1,h2,h3,p{margin:0}h1{font-size:1.9rem;line-height:1.5}
h2{font-size:1.35rem;margin-block:44px 6px}h3,caption{font-size:1rem;font-weight:600;color:#c9d9ee;text-align:start;padding-block:14px 8px}
p{max-width:75ch;color:#b5c8e0}small{font-size:.95rem;font-weight:400;color:#b5c8e0}.big{font-size:2rem;font-weight:700;color:#6be6d1}
.test{display:inline-block;background:#4a3512;color:#ffdc9c;padding:2px 14px;border-radius:8px;margin-block-end:10px}
.two{display:grid;grid-template-columns:repeat(auto-fit,minmax(min(100%,460px),1fr));gap:0 36px}
.scroll{overflow-x:auto}table{inline-size:100%;border-collapse:collapse}th,td{padding:9px 9px;text-align:start;border-block-end:1px solid #22304a;white-space:nowrap;font-variant-numeric:tabular-nums}
thead th{color:#b5c8e0;font-weight:500;font-size:.92rem;line-height:1.5;white-space:normal;vertical-align:bottom}tbody th{font-weight:500;white-space:normal;min-width:104px}.scroll+p{margin-block-start:12px}
.bar{display:inline-block;inline-size:64px;block-size:8px;margin-inline-end:10px;border-radius:4px;background:#1b2942;overflow:hidden;vertical-align:middle}.bar i{display:block;block-size:100%;background:#5dc9bd}
.empty{background:#121d32;padding:12px 16px;border-radius:10px}a{color:#87caff;text-underline-offset:4px}footer{margin-top:44px;border-top:1px solid #273249;padding-top:15px}
</style></head><body><main>
<header>${local ? '<span class="test">آزمایشی؛ فقط روی همین دستگاه</span>' : ''}<h1>گزارش نوا پلیر، ${date(now)}</h1>
<p>«کلیک» یعنی کسی در سایت دکمهٔ دانلود را زده است. «دانلود» عددی است که گیت‌هاب برای فایل‌های گرفته‌شده می‌دهد و به‌روزرسانی و دانلود تکراری را هم می‌شمارد. تعداد نصب را هیچ‌کدام نشان نمی‌دهد، چون نوا نصب‌ها را گزارش نمی‌کند.</p></header>

<h2>هفته به هفته</h2>
${table('هفته‌ها از دوشنبه تا یکشنبه، به وقت UTC', ['هفته از', ...head], periods(weekOf, 'week', (w) => date(monday(w)), 12))}
<h2>ماه به ماه</h2>
${table('ماه‌های میلادی', ['ماه', ...head], periods(monthOf, 'month', month, 13))}
<p>خط تیره یعنی داده‌ای نیست، نه صفر. رشد دانلود از مقایسهٔ ثبت‌های روزهای مختلف به دست می‌آید؛ برای عدد دقیق، دست‌کم هفته‌ای یک بار گزارش بگیرید. بازدیدکننده از روی «نخستین بازدید این مرورگر در این هفته یا ماه» تخمین زده می‌شود.</p>

<h2>سایت در ۳۰ روز گذشته</h2>
${counts.length ? `<div class="two"><div>${table('محبوب‌ترین صفحه‌ها', ['صفحه', ...cols], by('page', PAGES))}</div><div>${table('کاربران از کجا آمده‌اند', ['منبع', ...cols], by('source', SOURCES))}</div>
<div>${table('موتورهای جستجو', ['موتور', ...cols], by('source', SOURCES, search), 'هنوز ورودی از موتور جستجو ثبت نشده است.')}</div><div>${table('زبان صفحه', ['زبان', ...cols], by('lang', { fa: 'فارسی', en: 'انگلیسی' }))}</div>
<div>${table('کلیک روی هر فایل', ['فایل', 'کلیک'], Object.entries(FILES).map(([k, v]) => [v, num(sum(recent, [k]))]))}</div>
<div>${table('استفاده از بخش‌های صفحه', ['بخش', 'بار'], [['پخش فیلم معرفی', 'tour'], ['آزمایش زیرنویس', 'subtitles'], ['مقایسهٔ تصویر', 'picture'], ['رفتن به گیت‌هاب', 'github'], ['کپی لینک دانلود', 'copy']].map(([k, e]) => [k, num(sum(recent, [e]))]))}</div></div>`
    : '<p class="empty">هنوز داده‌ای از سایت در این پایگاه نیست. این به معنی صفر بودن بازدید نیست: شمارندهٔ سایت تا وقتی راه‌اندازی نشود چیزی نمی‌فرستد (راهنما: README.md کنار همین ابزار).</p>'}

${releases.length ? `<h2>دانلود از گیت‌هاب تا ${date(latest)}</h2><div class="two">${system('windows', 'ویندوز', WINDOWS)}${system('android', 'اندروید', ANDROID)}</div>` : ''}
${visits.length ? `<h2>صفحهٔ پروژه در گیت‌هاب، ۱۴ روز گذشته</h2><p class="big">${num(visits.reduce((n, t) => n + t.views, 0))} <small>نمایش صفحه</small></p>
${table('ارجاع‌دهنده‌ها به گزارش گیت‌هاب', ['منبع', 'نمایش', 'بازدیدکنندهٔ یکتا'], referrers.map((r) => [ltr(r.name), num(r.views), num(r.visitors)]))}` : ''}
<footer><a href="https://search.google.com/search-console?resource_id=https%3A%2F%2Fbasiliemami1-art.github.io%2Fnava-player%2F">عبارت‌های جستجو در Search Console</a> &nbsp; <a href="https://github.com/${REPO}/graphs/traffic">آمار مخزن در گیت‌هاب</a> &nbsp; <a href="https://github.com/${REPO}/releases">نسخه‌ها</a></footer>
</main></body></html>`;
}
