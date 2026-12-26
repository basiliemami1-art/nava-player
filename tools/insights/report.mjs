import { GUIDES } from '../../.github/scripts/guides.mjs';

const fmt = n => Number(n).toLocaleString('fa-IR');
const titles = new Map([['home','صفحهٔ اصلی'], ...GUIDES.map(g => [g.slug,g.fa.nav])]);
const sources = { direct:'مستقیم یا نامشخص', internal:'داخلی', other:'سایر', github:'گیت‌هاب', google:'گوگل', telegram:'تلگرام', youtube:'یوتیوب' };
const names = { view:'نمایش صفحه',setup:'کلیک نصب',zip:'کلیک ZIP',tour:'پخش معرفی',picture:'مقایسهٔ تصویر',subtitles:'آزمایش زیرنویس',github:'کلیک گیت‌هاب',copy:'کلیک کپی لینک' };
function table(head, rows) {
  const tr = (values, tag) => '<tr>' + values.map(v => `<${tag}>${v}</${tag}>`).join('') + '</tr>';
  return `<div class="scroll"><table><thead>${tr(head,'th')}</thead><tbody>${rows.map(r=>tr(r,'td')).join('')}</tbody></table></div>`;
}
export function report(counts, releases, history, local) {
  const sum = (rows, prop) => rows.reduce((s,r) => s+r[prop], 0);
  const total = (event, rows = counts) => sum(rows.filter(r => r.event === event), 'n');
  const group = (key, labels = {}) => {
    const rows = [...Map.groupBy(counts, r => r[key])];
    if (key !== 'day') rows.sort((a,b) => total('view',b[1])-total('view',a[1]));
    return table([{page:'صفحه',source:'مسیر ورود',day:'روز به وقت UTC',lang:'زبان'}[key], 'نمایش','کلیک نصب','کلیک ZIP'],
      rows.map(([id, list]) => [key === 'page' ? titles.get(id) || id : labels[id] || id, ...['view','setup','zip'].map(k => fmt(total(k,list)))]));
  };
  const card = (name, n) => `<div class="card"><small>${name}</small><strong>${fmt(n)}</strong></div>`;
  const peak = Math.max(...releases.map(r => r.setup + r.zip),1);
  return `<!doctype html>
<html lang="fa" dir="rtl"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<meta name="robots" content="noindex,nofollow"><title>گزارش نوا پلیر</title>
<style>
*{box-sizing:border-box}body{background:#0a1120;color:#edf4ff;font:16px/1.85 "Segoe UI",Tahoma,sans-serif;margin:0}
main{max-width:1060px;margin:auto;padding:clamp(14px,4vw,48px)}header,.row{display:flex;gap:14px;align-items:center;flex-wrap:wrap}
header{justify-content:space-between;border-bottom:1px solid #273249;padding-bottom:15px}h1,h2,p{margin:0}h1{font-size:1.9rem}
h2{font-size:1.17rem;margin-top:26px;margin-bottom:8px}small,p,th{color:#b5c8e0}small{font-size:.93rem}
b,.card strong{color:#6be6d1}header b{font-size:.85rem;background:#143438;padding:4px 14px;border-radius:16px}
.row{margin-block:16px}.card,.scroll{background:#111e32;border-radius:14px;border:1px solid #293852;overflow:auto}
.card{flex:1 0 128px;padding:14px 18px}.card strong{font-size:1.85rem;display:block}table{width:100%;border-collapse:collapse;text-align:right;white-space:nowrap}
th,td{padding:10px 14px;font-weight:400}td{border-top:1px solid #273249}td:first-child{white-space:normal;min-width:100px}
progress{width:clamp(40px,12vw,140px);accent-color:#5dc9bd;height:9px;margin-inline-start:12px}
p{font-size:.93rem;margin-block:10px}.empty{background:#121d32;border-inline-start:3px solid #f9c478;padding:12px 16px}
a{color:#87caff;text-underline-offset:4px}footer{margin-top:28px;border-top:1px solid #273249;padding-top:15px}
</style></head><body><main>
<header><div><small>NAVA PLAYER / ${new Date().toISOString().slice(0,16).replace('T',' ')} UTC</small>
<h1>گزارش نوا پلیر</h1></div><b>${local?'آزمایشی · فقط روی این دستگاه':'گزارش خصوصی'}</b></header>
${releases.length ? `<h2>دریافت فایل‌های برنامه از گیت‌هاب تا <bdi>${history[0].day}</bdi></h2>
<div class="row">${card('همهٔ نسخه‌ها',history[0].total)}${card('فایل نصبی',sum(releases,'setup'))}${card('نسخهٔ قابل‌حمل',sum(releases,'zip'))}${card('آخرین نسخه',releases[0].setup+releases[0].zip)}</div>
${table(['نسخه','نصبی','قابل‌حمل','مجموع'],releases.map(r=>[`<bdi>v${r.version}</bdi>`,fmt(r.setup),fmt(r.zip),`${fmt(r.setup+r.zip)} <progress max="${peak}" value="${r.setup+r.zip}"></progress>`]))}
<p>فقط فایل‌های نصبی و قابل‌حمل نسخه‌های پایدار. دریافت تکراری و به‌روزرسانی هم ممکن است شمرده شود. این اعداد شمار نصب یا کاربران یکتا نیستند.</p>
${history.length>1?table(['تاریخ ثبت','مجموع دریافت‌ها','تغییر از ثبت قبلی'],history.map((r,i)=>[r.day,fmt(r.total),history[i+1]?fmt(r.total-history[i+1].total):'—'])):''}`:''}
<h2>فعالیت سایت در ۳۰ روز اخیر</h2>
${counts.length ? `<div class="row">${Object.entries(names).map(([k,v])=>card(v,total(k))).join('')}</div>
<p>هر نوع رویداد در هر بار بارگذاری صفحه حداکثر یک‌بار شمرده می‌شود. کلیک روی لینک به معنای تکمیل دانلود نیست.</p>
${group('page')}<h2>ورودی‌ها</h2>${group('source',sources)}<h2>زبان صفحه</h2>${group('lang',{fa:'فارسی',en:'انگلیسی'})}<h2>روند روزانه</h2>${group('day')}` : '<p class="empty">هنوز داده‌ای از سایت در این پایگاه ثبت نشده است. این وضعیت به معنی صفر بودن بازدید نیست. داده‌های آزمایشی جدا نگهداری می‌شوند.</p>'}
<footer><a href="https://search.google.com/search-console?resource_id=https%3A%2F%2Fbasiliemami1-art.github.io%2Fnava-player%2F">گزارش جست‌وجوی گوگل</a> · <a href="https://github.com/basiliemami1-art/nava-player/graphs/traffic">بازدید مخزن گیت‌هاب</a> · <a href="https://github.com/basiliemami1-art/nava-player/releases">نسخه‌ها</a></footer>
</main></body></html>`;
}
