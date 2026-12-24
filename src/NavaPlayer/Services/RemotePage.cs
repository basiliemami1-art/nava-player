namespace NavaPlayer.Services;

/// <summary>The phone remote's single page (served by <see cref="RemoteService"/>): HTML, CSS and script in one.</summary>
public static class RemotePage
{
    public const string Manifest = """
{"name":"نوا — کنترل از راه دور","short_name":"نوا","start_url":"/","display":"standalone","background_color":"#070b16","theme_color":"#070b16","dir":"rtl","lang":"fa","icons":[{"src":"/icon.svg","sizes":"any","type":"image/svg+xml","purpose":"any"}]}
""";

    public const string Icon = """
<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 256 256"><defs><linearGradient id="t" x1="0" y1="0" x2="0.55" y2="1"><stop offset="0" stop-color="#1B2A6E"/><stop offset="0.6" stop-color="#0D1440"/><stop offset="1" stop-color="#070C22"/></linearGradient><linearGradient id="e" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#fff" stop-opacity="0.75"/><stop offset="0.5" stop-color="#fff" stop-opacity="0.12"/><stop offset="1" stop-color="#fff" stop-opacity="0.06"/></linearGradient><linearGradient id="g0" x1="0" y1="0" x2="0.6" y2="1"><stop offset="0" stop-color="#3148D8"/><stop offset="1" stop-color="#101A5C"/></linearGradient><linearGradient id="g1" x1="0" y1="0" x2="0.6" y2="1"><stop offset="0" stop-color="#2F86F5"/><stop offset="1" stop-color="#2340C8"/></linearGradient><linearGradient id="g2" x1="0" y1="0" x2="0.6" y2="1"><stop offset="0" stop-color="#4FF0DA"/><stop offset="1" stop-color="#27A6EA"/></linearGradient><linearGradient id="g3" x1="0" y1="0" x2="0.6" y2="1"><stop offset="0" stop-color="#FFFFFF"/><stop offset="1" stop-color="#E2FBFF"/></linearGradient></defs><rect width="256" height="256" rx="58" fill="url(#t)"/><g transform="translate(16.84 11.50) scale(0.9101)"><path d="M34.00,81.18A46.00,46.00 0 0 1 102.34,40.97L186.62,87.79A46.00,46.00 0 0 1 186.62,168.21L102.34,215.03A46.00,46.00 0 0 1 34.00,174.82Z" fill="url(#g0)"/><path d="M34.00,81.18A46.00,46.00 0 0 1 102.34,40.97L186.62,87.79A46.00,46.00 0 0 1 186.62,168.21L102.34,215.03A46.00,46.00 0 0 1 34.00,174.82Z" fill="none" stroke="url(#e)" stroke-width="1.8"/><path d="M53.44,91.18A36.00,36.00 0 0 1 106.92,59.71L173.19,96.53A36.00,36.00 0 0 1 173.19,159.47L106.92,196.29A36.00,36.00 0 0 1 53.44,164.82Z" fill="url(#g1)"/><path d="M53.44,91.18A36.00,36.00 0 0 1 106.92,59.71L173.19,96.53A36.00,36.00 0 0 1 173.19,159.47L106.92,196.29A36.00,36.00 0 0 1 53.44,164.82Z" fill="none" stroke="url(#e)" stroke-width="1.8"/><path d="M72.88,99.49A25.00,25.00 0 0 1 110.02,77.63L161.34,106.15A25.00,25.00 0 0 1 161.34,149.85L110.02,178.37A25.00,25.00 0 0 1 72.88,156.51Z" fill="url(#g2)"/><path d="M72.88,99.49A25.00,25.00 0 0 1 110.02,77.63L161.34,106.15A25.00,25.00 0 0 1 161.34,149.85L110.02,178.37A25.00,25.00 0 0 1 72.88,156.51Z" fill="none" stroke="url(#e)" stroke-width="1.8"/><path d="M93.04,105.39A12.00,12.00 0 0 1 110.87,94.90L151.56,117.51A12.00,12.00 0 0 1 151.56,138.49L110.87,161.10A12.00,12.00 0 0 1 93.04,150.61Z" fill="url(#g3)"/></g></svg>
""";

    public const string Html = """
<!doctype html>
<html lang="fa" dir="rtl">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1,viewport-fit=cover">
<meta name="theme-color" content="#07080d">
<link rel="manifest" href="/manifest.webmanifest">
<link rel="icon" href="/icon.svg">
<title>نوا · کنترل از راه دور</title>
<style>
@font-face{font-family:Vazirmatn;src:url(/font.ttf);font-weight:400}
@font-face{font-family:Vazirmatn;src:url(/font-bold.ttf);font-weight:700}
:root{--bg:#070b16;--ink:#070b16;--card:rgba(255,255,255,.055);--stroke:rgba(255,255,255,.09);--text:#f4f5fb;--dim:rgba(244,245,251,.6);--a1:#35d6c5;--a2:#5b8cff;--grad:linear-gradient(135deg,#35d6c5,#5b8cff);--danger:#fb7185}
*{box-sizing:border-box;-webkit-tap-highlight-color:transparent}
html,body{margin:0;background:var(--bg);color:var(--text);font-family:Vazirmatn,Tahoma,sans-serif;font-size:15px}
body{min-height:100vh;overflow-x:hidden}
#bg{position:fixed;inset:-40px;background:radial-gradient(60% 45% at 80% 0%,rgba(53,214,197,.28),transparent 70%),radial-gradient(50% 40% at 10% 20%,rgba(91,140,255,.18),transparent 70%);background-size:cover;background-position:center;filter:blur(0);z-index:-2;transition:opacity .6s}
#bg.art{filter:blur(38px) saturate(1.3);opacity:.45}
#bg::after{content:"";position:fixed;inset:0;background:linear-gradient(180deg,rgba(7,8,13,.3),var(--bg) 70%);z-index:-1}
main{max-width:520px;margin:0 auto;padding:max(14px,env(safe-area-inset-top)) 16px calc(28px + env(safe-area-inset-bottom))}
header{display:flex;align-items:center;gap:10px;margin:4px 2px 14px}
header .logo{width:32px;height:32px;display:block}
header b{font-size:17px}
#conn{margin-right:auto;font-size:12px;color:var(--dim);display:flex;align-items:center;gap:6px}
#conn i{width:8px;height:8px;border-radius:50%;background:#64748b;display:inline-block}
#conn.on i{background:#34d399;box-shadow:0 0 10px #34d399}
#conn.off i{background:var(--danger)}
.card{background:var(--card);border:1px solid var(--stroke);border-radius:22px;padding:16px;margin-bottom:12px;backdrop-filter:blur(18px);-webkit-backdrop-filter:blur(18px)}
h3{margin:0 0 12px;font-size:14px;color:var(--dim);font-weight:700;display:flex;align-items:center;gap:8px}
h3 span{margin-right:auto;color:var(--a2);font-weight:700}
#now{padding:0;overflow:hidden}
.art{height:190px;background:linear-gradient(135deg,rgba(53,214,197,.35),rgba(91,140,255,.25));background-size:cover;background-position:center;position:relative}
.art::after{content:"";position:absolute;inset:0;background:linear-gradient(180deg,transparent 35%,rgba(10,11,18,.92))}
.art .ph{position:absolute;inset:0;display:grid;place-items:center;opacity:.55}
.art .ph svg{width:54px;height:54px;fill:#fff}
.art.has .ph{display:none}
.meta{padding:0 18px;margin-top:-58px;position:relative;z-index:1}
#title{font-size:19px;font-weight:700;line-height:1.5;display:-webkit-box;-webkit-line-clamp:2;-webkit-box-orient:vertical;overflow:hidden;unicode-bidi:plaintext;text-align:right}
#sub{font-size:13px;color:var(--dim);margin-top:2px;min-height:18px;unicode-bidi:plaintext;text-align:right}
#err{color:var(--danger);font-size:13px;margin-top:6px;display:none}
#busy{display:none;align-items:center;gap:8px;font-size:13px;color:var(--a2);margin-top:6px}
#busy.show{display:flex}
.spin{width:14px;height:14px;border-radius:50%;border:2px solid rgba(91,140,255,.25);border-top-color:var(--a2);animation:r 1s linear infinite}
@keyframes r{to{transform:rotate(360deg)}}
.body{padding:14px 18px 18px}
.seek{display:flex;align-items:center;gap:10px;direction:ltr;font-size:12px;color:var(--dim);font-variant-numeric:tabular-nums}
.seek span{min-width:44px;text-align:center}
input[type=range]{-webkit-appearance:none;appearance:none;flex:1;height:30px;background:transparent;margin:0}
input[type=range]::-webkit-slider-runnable-track{height:5px;border-radius:5px;background:linear-gradient(90deg,var(--a1),var(--a2)) 0/var(--p,0%) 100% no-repeat,rgba(255,255,255,.14)}
input[type=range]::-moz-range-track{height:5px;border-radius:5px;background:rgba(255,255,255,.14)}
input[type=range]::-moz-range-progress{height:5px;border-radius:5px;background:linear-gradient(90deg,var(--a1),var(--a2))}
input[type=range]::-webkit-slider-thumb{-webkit-appearance:none;width:18px;height:18px;border-radius:50%;background:#fff;margin-top:-6.5px;box-shadow:0 2px 10px rgba(0,0,0,.5)}
input[type=range]::-moz-range-thumb{width:18px;height:18px;border:0;border-radius:50%;background:#fff}
input[type=range]:disabled{opacity:.4}
.transport{display:flex;align-items:center;justify-content:space-between;direction:ltr;margin:14px 0 6px}
button{font-family:inherit;color:var(--text);background:none;border:0;cursor:pointer;touch-action:manipulation}
.ib{width:52px;height:52px;border-radius:50%;display:grid;place-items:center;position:relative;transition:background .15s,transform .1s}
.ib:active{background:rgba(255,255,255,.1);transform:scale(.94)}
.ib svg{width:26px;height:26px;fill:currentColor}
.ib em{position:absolute;font-style:normal;font-size:9px;font-weight:700;top:52%;left:50%;transform:translate(-50%,-50%)}
#play{width:74px;height:74px;background:var(--grad);color:var(--ink);box-shadow:0 10px 28px rgba(53,214,197,.45)}
#play svg{width:32px;height:32px}
.vol{display:flex;align-items:center;gap:8px;direction:ltr;margin-top:6px}
.vol span{font-size:12px;color:var(--dim);min-width:40px;text-align:center;font-variant-numeric:tabular-nums}
.vol .ib{width:44px;height:44px}
.vol .ib svg{width:22px;height:22px}
.row{display:flex;flex-wrap:wrap;gap:8px}
.chip{display:inline-flex;align-items:center;gap:7px;padding:10px 14px;border-radius:14px;background:rgba(255,255,255,.07);border:1px solid var(--stroke);font-size:13.5px}
.chip svg{width:17px;height:17px;fill:currentColor}
.chip.on{background:var(--grad);color:var(--ink);border-color:transparent;box-shadow:0 6px 18px rgba(53,214,197,.35)}
.chip b{font-weight:700}
.sel{display:flex;flex-direction:column;gap:5px;flex:1 1 140px}
.sel label{font-size:12px;color:var(--dim)}
select{font-family:inherit;font-size:14px;color:var(--text);background:rgba(255,255,255,.07);border:1px solid var(--stroke);border-radius:12px;padding:10px 12px;width:100%;-webkit-appearance:none;appearance:none}
select option{background:#111320;color:#fff}
.pill{padding:9px 13px;border-radius:999px;background:rgba(255,255,255,.07);border:1px solid var(--stroke);font-size:13px}
.pill.on{background:var(--grad);color:var(--ink);border-color:transparent}
.pills.small .pill{font-size:12px;padding:7px 11px}
.pills + .pills{margin-top:10px}
#upnext{display:none;background:linear-gradient(135deg,rgba(53,214,197,.22),rgba(91,140,255,.14));border-color:rgba(53,214,197,.4)}
#upnext.show{display:block}
#upnext .t{font-size:16px;font-weight:700;margin:4px 0 12px;unicode-bidi:plaintext;text-align:right}
.btn{padding:10px 16px;border-radius:13px;font-size:14px;font-weight:700}
.btn.primary{background:var(--grad);color:var(--ink)}
.btn.ghost{background:rgba(255,255,255,.08)}
.hist{display:flex;flex-direction:column;gap:8px}
.hi{display:flex;align-items:center;gap:12px;padding:8px;border-radius:16px;background:rgba(255,255,255,.04);text-align:right;width:100%}
.hi:active{background:rgba(255,255,255,.09)}
.hi .th{width:82px;height:48px;border-radius:10px;flex:none;background:linear-gradient(135deg,rgba(53,214,197,.3),rgba(91,140,255,.2));background-size:cover;background-position:center;position:relative;overflow:hidden}
.hi .th i{position:absolute;left:0;bottom:0;height:3px;background:var(--grad)}
.hi .tx{min-width:0;flex:1}
.hi .n{font-size:14px;font-weight:700;white-space:nowrap;overflow:hidden;text-overflow:ellipsis;unicode-bidi:plaintext}
.hi .s{font-size:12px;color:var(--dim);white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
#pair{display:none;text-align:center;padding:28px 18px}
#pair.show{display:block}
#pair svg{width:46px;height:46px;fill:var(--a2);margin-bottom:10px}
.dim{color:var(--dim);font-size:13px;line-height:1.9}
footer{text-align:center;color:rgba(244,245,251,.35);font-size:11.5px;margin-top:18px}
.hidden{display:none!important}
.yt-form{display:flex;gap:8px}
.yt-form input{flex:1;min-width:0;font-family:inherit;font-size:15px;color:var(--text);background:rgba(255,255,255,.07);border:1px solid var(--stroke);border-radius:13px;padding:11px 13px;outline:none;unicode-bidi:plaintext;-webkit-appearance:none;appearance:none}
.yt-form input:focus{border-color:rgba(53,214,197,.75);box-shadow:0 0 0 3px rgba(53,214,197,.18)}
.yt-form input::placeholder{color:rgba(244,245,251,.42)}
#ytLinkRow{display:none;margin-top:10px}
#ytLinkRow.show{display:flex}
#ytHint{display:none;align-items:center;gap:8px;margin-top:10px}
#ytResults{margin-top:10px}
.yr{display:flex;align-items:center;gap:10px;padding:6px;border-radius:15px;background:rgba(255,255,255,.04);cursor:pointer;text-align:right}
.yr:active{background:rgba(255,255,255,.09)}
.yr .th{width:124px;height:70px;border-radius:10px;flex:none;background:#111320 center/cover no-repeat;position:relative;overflow:hidden}
.yr .th b{position:absolute;left:5px;bottom:5px;background:rgba(0,0,0,.8);font-size:11px;font-weight:700;padding:1px 6px 2px;border-radius:6px;direction:ltr}
.yr .th b.live{background:#e11d48}
.yr .tx{flex:1;min-width:0}
.yr .n{font-size:13.5px;font-weight:700;line-height:1.6;display:-webkit-box;-webkit-line-clamp:2;-webkit-box-orient:vertical;overflow:hidden;unicode-bidi:plaintext;text-align:right}
.yr .s{font-size:11.5px;color:var(--dim);margin-top:2px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.yr .add{width:40px;height:40px;border-radius:50%;flex:none;display:grid;place-items:center;background:rgba(255,255,255,.08)}
.yr .add:active{background:rgba(53,214,197,.45)}
.yr .add svg{width:18px;height:18px;fill:currentColor}
.toast{position:fixed;left:50%;bottom:calc(22px + env(safe-area-inset-bottom));transform:translate(-50%,16px);background:rgba(20,22,34,.97);border:1px solid var(--stroke);padding:11px 18px;border-radius:15px;font-size:13.5px;opacity:0;transition:opacity .22s,transform .22s;pointer-events:none;z-index:9;max-width:88%;box-shadow:0 10px 30px rgba(0,0,0,.45)}
.toast.show{opacity:1;transform:translate(-50%,0)}
</style>
</head>
<body>
<div id="bg"></div>
<main>
<header>
  <img class="logo" src="/icon.svg" alt="">
  <b>نوا</b><span class="dim">کنترل از راه دور</span>
  <div id="conn"><i></i><span>در حال اتصال…</span></div>
</header>

<section id="pair" class="card">
  <svg viewBox="0 0 24 24"><path d="M3 3h8v8H3zm2 2v4h4V5zm8-2h8v8h-8zm2 2v4h4V5zM3 13h8v8H3zm2 2v4h4v-4zm11-2h2v3h3v2h-3v3h-2v-3h-3v-2h3z"/></svg>
  <div style="font-weight:700;font-size:16px;margin-bottom:6px">اتصال به نوا</div>
  <div class="dim">در نوا روی دکمهٔ «کنترل با گوشی» بزنید و کد QR را با دوربین گوشی اسکن کنید.<br>گوشی و کامپیوتر باید به یک مودم وصل باشند.</div>
</section>

<div id="ui">
<section id="now" class="card">
  <div class="art" id="art"><div class="ph"><svg viewBox="0 0 24 24"><path d="M7 4v16l13-8z"/></svg></div></div>
  <div class="meta">
    <div id="title">چیزی در حال پخش نیست</div>
    <div id="sub"></div>
    <div id="busy"><div class="spin"></div><span></span></div>
    <div id="err"></div>
  </div>
  <div class="body">
    <div class="seek"><span id="pos">۰:۰۰</span><input id="seek" type="range" min="0" max="1000" value="0" step="1"><span id="dur">۰:۰۰</span></div>
    <div class="transport">
      <button class="ib" id="prev" aria-label="قبلی"><svg viewBox="0 0 24 24"><path d="M6 6h2v12H6zm3.5 6 8.5 6V6z"/></svg></button>
      <button class="ib" id="back" aria-label="۱۰ ثانیه عقب"><svg viewBox="0 0 24 24"><path d="M12 5V1.5L7 6l5 4.5V7a5 5 0 1 1-5 5H5a7 7 0 1 0 7-7z"/></svg><em>۱۰</em></button>
      <button class="ib" id="play" aria-label="پخش / مکث"><svg viewBox="0 0 24 24" id="playIco"><path d="M8 5v14l11-7z"/></svg></button>
      <button class="ib" id="fwd" aria-label="۱۰ ثانیه جلو"><svg viewBox="0 0 24 24"><path d="M12 5V1.5L17 6l-5 4.5V7a5 5 0 1 0 5 5h2a7 7 0 1 1-7-7z"/></svg><em>۱۰</em></button>
      <button class="ib" id="next" aria-label="بعدی"><svg viewBox="0 0 24 24"><path d="M16 6h2v12h-2zM6 18l8.5-6L6 6z"/></svg></button>
    </div>
    <div class="vol">
      <button class="ib" id="mute" aria-label="بی‌صدا"><svg viewBox="0 0 24 24" id="volIco"></svg></button>
      <input id="vol" type="range" min="0" max="150" value="100" step="1">
      <span id="volv">۱۰۰٪</span>
    </div>
  </div>
</section>

<section id="upnext" class="card">
  <h3>قسمت بعد <span id="unCount"></span></h3>
  <div class="t" id="unTitle"></div>
  <div class="row"><button class="btn primary" id="unPlay">پخش همین حالا</button><button class="btn ghost" id="unCancel">لغو</button></div>
</section>

<section class="card" id="ytCard">
  <h3><svg viewBox="0 0 24 24" width="18" height="18"><path fill="#ff3d57" d="M21.6 7.2a2.8 2.8 0 0 0-2-2C17.9 4.8 12 4.8 12 4.8s-5.9 0-7.6.4a2.8 2.8 0 0 0-2 2A29 29 0 0 0 2 12a29 29 0 0 0 .4 4.8 2.8 2.8 0 0 0 2 2c1.7.4 7.6.4 7.6.4s5.9 0 7.6-.4a2.8 2.8 0 0 0 2-2A29 29 0 0 0 22 12a29 29 0 0 0-.4-4.8z"/><path fill="#fff" d="m10 15 5.2-3L10 9z"/></svg>یوتیوب و لینک‌ها</h3>
  <form class="yt-form" id="ytForm" autocomplete="off">
    <input id="ytInput" type="search" enterkeyhint="search" dir="auto" placeholder="جستجو در یوتیوب، یا لینک ویدیو را بچسبانید">
    <button class="btn primary" id="ytGo" type="submit">جستجو</button>
  </form>
  <div class="row" id="ytLinkRow"><button class="btn primary" id="ytPlay" type="button">پخش روی تلویزیون</button><button class="btn ghost" id="ytQueue" type="button">افزودن به فهرست پخش</button></div>
  <div id="ytHint" class="dim"></div>
  <div class="hist" id="ytResults"></div>
</section>

<section class="card">
  <div class="row" style="margin-bottom:12px">
    <button class="chip" id="fa"><b>فا</b>زیرنویس فارسی</button>
    <button class="chip" id="stop"><svg viewBox="0 0 24 24"><path d="M7 7h10v10H7z"/></svg>توقف</button>
    <button class="chip" id="full"><svg viewBox="0 0 24 24"><path d="M4 4h6v2H6v4H4zm10 0h6v6h-2V6h-4zM4 14h2v4h4v2H4zm14 0h2v6h-6v-2h4z"/></svg>تمام‌صفحه</button>
    <button class="chip" id="nextEp" style="display:none"><svg viewBox="0 0 24 24"><path d="M16 6h2v12h-2zM6 18l8.5-6L6 6z"/></svg><span></span></button>
  </div>
  <div class="row">
    <div class="sel" id="subBox"><label>زیرنویس</label><select id="subSel"></select></div>
    <div class="sel" id="audBox"><label>صدا</label><select id="audSel"></select></div>
    <div class="sel"><label>سرعت</label><select id="spdSel"></select></div>
    <div class="sel" id="qBox" style="display:none"><label>کیفیت تصویر</label><select id="qSel"></select></div>
    <div class="sel" id="alBox" style="display:none"><label>زبان صدا</label><select id="alSel"></select></div>
  </div>
</section>

<section class="card">
  <h3><svg viewBox="0 0 24 24" width="16" height="16" fill="currentColor"><path d="M14.5 3a8.5 8.5 0 1 0 6.3 14.2A7 7 0 0 1 14.5 3z"/></svg>تایمر خواب <span id="sleepText"></span></h3>
  <div class="row pills" id="sleepPills"></div>
  <div class="row pills small" id="sleepAct"></div>
</section>

<section class="card" id="histCard">
  <h3>ادامهٔ تماشا</h3>
  <div class="hist" id="hist"></div>
</section>
</div>
<footer>Nava Player · روی همین شبکه</footer>
<div class="toast" id="toast" role="status" aria-live="polite"></div>
</main>

<script>
(function () {
  var key = new URLSearchParams(location.hash.slice(1)).get('k');
  try { localStorage.removeItem('navaKey'); } catch {}
  history.replaceState(null, '', '/');
  var $ = function (id) { return document.getElementById(id); };
  var st = null, seeking = false, volDrag = false, fails = 0, timer = 0, artKey = '', listsKey = '';
  var FA = '۰۱۲۳۴۵۶۷۸۹';
  function fa(s) { return String(s).replace(/[0-9]/g, function (d) { return FA[d]; }); }
  function tm(s) {
    s = Math.max(0, Math.floor(s || 0));
    var h = Math.floor(s / 3600), m = Math.floor(s % 3600 / 60), x = s % 60;
    function p(v) { return (v < 10 ? '0' : '') + v; }
    return fa(h ? h + ':' + p(m) + ':' + p(x) : m + ':' + p(x));
  }
  function api(path, opts = {}) {
    opts.headers = Object.assign({}, opts.headers, { 'X-Nava-Key': key });
    opts.cache = 'no-store';
    opts.redirect = 'error';
    return fetch(path, opts);
  }
  function picture(el, path) {
    el.dataset.picture = path;
    el.style.backgroundImage = '';
    api(path).then(r => { if (!r.ok) throw 0; return r.blob(); }).then(blob => {
      if (el.dataset.picture !== path || !el.isConnected) return;
      const reader = new FileReader();
      reader.onload = () => { if (el.dataset.picture === path) el.style.backgroundImage = 'url("' + reader.result + '")'; };
      reader.readAsDataURL(blob);
    }).catch(() => {});
  }
  function setConn(state, text) { var c = $('conn'); c.className = state; c.lastElementChild.textContent = text; }

  if (!key) { $('pair').classList.add('show'); $('ui').classList.add('hidden'); setConn('off', 'متصل نیست'); return; }

  function cmd(a, v, s) {
    if (navigator.vibrate) try { navigator.vibrate(8); } catch (e) {}
    api('/api/cmd', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ a: a, v: v, s: s }), cache: 'no-store' })
      .then(function () { setTimeout(poll, 120); }).catch(function () {});
  }

  function poll() {
    clearTimeout(timer);
    api('/api/state', { cache: 'no-store' }).then(function (r) {
      if (r.status === 403) { setConn('off', 'کلید نامعتبر'); $('pair').classList.add('show'); $('ui').classList.add('hidden'); throw 0; }
      if (!r.ok) throw 0;
      return r.json();
    }).then(function (s) {
      fails = 0; st = s; setConn('on', 'متصل'); render(s);
      timer = setTimeout(poll, document.hidden ? 4000 : 1000);
    }).catch(function () {
      fails++; setConn('off', 'اتصال برقرار نیست');
      timer = setTimeout(poll, Math.min(5000, 800 * fails));
    });
  }
  document.addEventListener('visibilitychange', function () { if (!document.hidden) poll(); });

  var ICON_PLAY = '<path d="M8 5v14l11-7z"/>', ICON_PAUSE = '<path d="M6 5h4v14H6zm8 0h4v14h-4z"/>';
  var ICON_VOL = '<path d="M4 9v6h4l5 4V5L8 9zm11.5 3a4.5 4.5 0 0 0-2.5-4v8a4.5 4.5 0 0 0 2.5-4zM13 3.2v2.1a7 7 0 0 1 0 13.4v2.1a9 9 0 0 0 0-17.6z"/>';
  var ICON_MUTE = '<path d="M4 9v6h4l5 4V5L8 9zm12.6 3 2.7-2.7-1.4-1.4-2.7 2.7-2.7-2.7-1.4 1.4 2.7 2.7-2.7 2.7 1.4 1.4 2.7-2.7 2.7 2.7 1.4-1.4z"/>';

  function fill(el) { var p = (el.value - el.min) / (el.max - el.min) * 100; el.style.setProperty('--p', p + '%'); }

  function options(sel, list, noneLabel) {
    sel.replaceChildren();
    if (noneLabel) sel.add(new Option(noneLabel, '-1'));
    let any = false;
    list.forEach(t => { sel.add(new Option(t.name, t.id, false, t.on)); any ||= t.on; });
    if (!any && noneLabel) sel.value = '-1';
  }

  function render(s) {
    var media = s.media;
    $('title').textContent = s.title || (media ? '' : 'چیزی در حال پخش نیست');
    $('sub').textContent = s.sub || '';
    var busy = $('busy'); busy.classList.toggle('show', !!s.busy && !!s.busyText); busy.lastElementChild.textContent = s.busyText || '';
    var err = $('err'); err.style.display = s.error ? 'block' : 'none'; err.textContent = s.error || '';

    var ak = s.art ? String(s.artV) : '';
    if (ak !== artKey) {
      artKey = ak;
      var art = $('art'), bg = $('bg');
      if (s.art) { const path = '/api/art?v=' + s.artV; picture(art,path); picture(bg,path); art.classList.add('has'); bg.classList.add('art'); }
      else { art.dataset.picture = bg.dataset.picture = ''; art.style.backgroundImage = ''; art.classList.remove('has'); bg.style.backgroundImage = ''; bg.classList.remove('art'); }
    }

    var seek = $('seek');
    seek.disabled = !media || s.live || !(s.dur > 0);
    if (!seeking) { seek.value = s.dur > 0 ? Math.round(s.pos / s.dur * 1000) : 0; $('pos').textContent = tm(s.pos); }
    fill(seek);
    $('dur').textContent = s.live ? 'زنده' : tm(s.dur);
    $('playIco').innerHTML = s.paused || !media ? ICON_PLAY : ICON_PAUSE;
    $('volIco').innerHTML = s.muted || s.vol <= 0 ? ICON_MUTE : ICON_VOL;
    var vol = $('vol');
    if (!volDrag) { vol.value = s.vol; $('volv').textContent = fa(s.vol) + '٪'; }
    fill(vol);

    $('upnext').classList.toggle('show', !!s.upNext);
    $('unTitle').textContent = s.next || '';
    $('unCount').textContent = s.upNextText || '';
    var ne = $('nextEp'); ne.style.display = s.hasNext && !s.upNext ? '' : 'none'; ne.lastElementChild.textContent = 'بعدی: ' + (s.next || '');

    $('fa').classList.toggle('on', !!s.fa);
    $('full').classList.toggle('on', !!s.full);

    var qs2 = s.qualities || [], als = s.alangs || [];
    var lk = JSON.stringify([s.subs, s.audio, qs2, als]);
    if (lk !== listsKey) {
      listsKey = lk;
      options($('subSel'), s.subs, 'بدون زیرنویس');
      $('subBox').style.display = s.subs.length ? '' : 'none';
      options($('audSel'), s.audio, null);
      $('audBox').style.display = s.audio.length > 1 ? '' : 'none';
      options($('qSel'), qs2.map(function (q) { return { id: q.id, name: q.name + (q.detail ? '  ·  ' + q.detail : ''), on: q.on }; }), null);
      $('qBox').style.display = qs2.length ? '' : 'none';
      options($('alSel'), als, null);
      $('alBox').style.display = als.length ? '' : 'none';
    }
    var spd = $('spdSel');
    if (!spd.options.length) {
      [0.5, 0.75, 1, 1.25, 1.5, 1.75, 2].forEach(function (v) { var o = document.createElement('option'); o.value = v; o.textContent = v === 1 ? 'عادی' : fa(v) + '×'; spd.appendChild(o); });
    }
    spd.value = String(s.speed);

    $('sleepText').textContent = s.sleepText || '';
    renderPills($('sleepPills'), [[0, 'خاموش'], [-1, 'پایان این قسمت'], [15, '۱۵ دقیقه'], [30, '۳۰ دقیقه'], [45, '۴۵ دقیقه'], [60, '۱ ساعت'], [90, '۹۰ دقیقه']], s.sleep, function (v) { cmd('sleep', v); });
    renderPills($('sleepAct'), [['pause', 'فقط توقف'], ['display', 'خاموشی صفحه'], ['sleep', 'خواب کامپیوتر']], s.sleepAction, function (v) { cmd('sleepAction', 0, v); });

    renderHistory(s.history || []);
  }

  function renderPills(host, items, current, onPick) {
    if (!host.children.length) {
      items.forEach(function (it) {
        var b = document.createElement('button'); b.className = 'pill'; b.textContent = it[1]; b.dataset.v = it[0];
        b.onclick = function () { onPick(it[0]); }; host.appendChild(b);
      });
    }
    Array.prototype.forEach.call(host.children, function (b) { b.classList.toggle('on', String(b.dataset.v) === String(current)); });
  }

  var histKey = '';
  function renderHistory(list) {
    var k = JSON.stringify(list.map(function (h) { return [h.title, h.sub, h.progress, h.v]; }));
    if (k === histKey) return;
    histKey = k;
    var host = $('hist'); host.innerHTML = '';
    $('histCard').style.display = list.length ? '' : 'none';
    list.forEach(function (h) {
      var b = document.createElement('button'); b.className = 'hi';
      var th = document.createElement('div'); th.className = 'th';
      if (h.art) picture(th, '/api/art?h=' + h.i + '&v=' + h.v);
      var bar = document.createElement('i'); bar.style.width = Math.round(h.progress * 100) + '%'; th.appendChild(bar);
      var tx = document.createElement('div'); tx.className = 'tx';
      var n = document.createElement('div'); n.className = 'n'; n.textContent = h.title;
      var sb = document.createElement('div'); sb.className = 's'; sb.textContent = h.sub;
      tx.appendChild(n); tx.appendChild(sb); b.appendChild(th); b.appendChild(tx);
      b.onclick = function () { cmd('history', h.i); window.scrollTo({ top: 0, behavior: 'smooth' }); };
      host.appendChild(b);
    });
  }

  $('play').onclick = function () { cmd('toggle'); };
  $('back').onclick = function () { cmd('seekrel', -10); };
  $('fwd').onclick = function () { cmd('seekrel', 10); };
  $('prev').onclick = function () { cmd('prev'); };
  $('next').onclick = function () { cmd('next'); };
  $('nextEp').onclick = function () { cmd('next'); };
  $('mute').onclick = function () { cmd('mute'); };
  $('fa').onclick = function () { cmd('fa'); };
  $('full').onclick = function () { cmd('full'); };
  $('stop').onclick = function () { cmd('stop'); };
  $('unPlay').onclick = function () { cmd('upNext'); };
  $('unCancel').onclick = function () { cmd('upNextCancel'); };
  $('subSel').onchange = function () { cmd('sub', Number(this.value)); };
  $('audSel').onchange = function () { cmd('audio', Number(this.value)); };
  $('spdSel').onchange = function () { cmd('speed', Number(this.value)); };
  $('qSel').onchange = function () { cmd('quality', 0, this.value); };
  $('alSel').onchange = function () { cmd('alang', 0, this.value); };

  // ---- YouTube and links: search on the PC, play on the TV
  var LINK = /(https?:\/\/\S+|(?:www\.|m\.)?(?:youtube\.com|youtu\.be)\/\S+)/i;
  function toast(msg) {
    var t = $('toast'); t.textContent = msg; t.classList.add('show');
    clearTimeout(toast.h); toast.h = setTimeout(function () { t.classList.remove('show'); }, 2400);
  }
  function views(n) {
    var t = n >= 1e9 ? (n / 1e9).toFixed(1).replace(/\.0$/, '') + ' میلیارد'
      : n >= 1e6 ? (n / 1e6).toFixed(1).replace(/\.0$/, '') + ' میلیون'
      : n >= 1e3 ? Math.round(n / 1e3) + ' هزار' : String(n);
    return fa(t).replace('.', '٫') + ' بازدید';
  }
  function sendLink(text, title, queue) {
    if (navigator.vibrate) try { navigator.vibrate(10); } catch (e) {}
    api('/api/cmd', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ a: queue ? 'queue' : 'open', s: text, t: title || '' }), cache: 'no-store' })
      .then(function (r) { return r.json(); })
      .then(function (j) {
        if (!j.ok) { toast('این لینک قابل پخش نیست'); return; }
        toast(queue ? 'به فهرست پخش اضافه شد' : 'روی تلویزیون پخش می‌شود…');
        if (!queue) window.scrollTo({ top: 0, behavior: 'smooth' });
        setTimeout(poll, 400);
      })
      .catch(function () { toast('ارسال نشد؛ اتصال را بررسی کنید'); });
  }
  function ytMode() {
    var link = LINK.test($('ytInput').value);
    $('ytGo').style.display = link ? 'none' : '';
    $('ytLinkRow').classList.toggle('show', link);
  }
  function search(q) {
    var hint = $('ytHint'), host = $('ytResults');
    hint.style.display = 'flex'; hint.innerHTML = '<div class="spin"></div><span>در حال جستجو…</span>';
    api('/api/yt/search?q=' + encodeURIComponent(q), { cache: 'no-store' })
      .then(function (r) { return r.json(); })
      .then(function (j) {
        host.innerHTML = '';
        if (j.error) { hint.style.display = 'block'; hint.textContent = j.error; return; }
        if (!j.results.length) { hint.style.display = 'block'; hint.textContent = 'نتیجه‌ای پیدا نشد.'; return; }
        hint.style.display = 'none';
        j.results.forEach(function (x) {
          var row = document.createElement('div'); row.className = 'yr'; row.setAttribute('role', 'button');
          var th = document.createElement('div'); th.className = 'th';
          picture(th, '/api/yt/thumb?id=' + encodeURIComponent(x.id));
          var badge = document.createElement('b');
          if (x.live) { badge.className = 'live'; badge.textContent = 'زنده'; } else if (x.dur > 0) badge.textContent = tm(x.dur);
          if (badge.textContent) th.appendChild(badge);
          var tx = document.createElement('div'); tx.className = 'tx';
          var n = document.createElement('div'); n.className = 'n'; n.textContent = x.title;
          var sm = document.createElement('div'); sm.className = 's'; sm.textContent = [x.channel, x.views ? views(x.views) : ''].filter(Boolean).join(' · ');
          tx.appendChild(n); tx.appendChild(sm);
          var add = document.createElement('button'); add.className = 'add'; add.type = 'button'; add.setAttribute('aria-label', 'افزودن به فهرست پخش');
          add.innerHTML = '<svg viewBox="0 0 24 24"><path d="M11 5h2v6h6v2h-6v6h-2v-6H5v-2h6z"/></svg>';
          add.onclick = function (e) { e.stopPropagation(); sendLink(x.url, x.title, true); };
          row.onclick = function () { sendLink(x.url, x.title, false); };
          row.appendChild(th); row.appendChild(tx); row.appendChild(add);
          host.appendChild(row);
        });
      })
      .catch(function () { hint.style.display = 'block'; hint.textContent = 'جستجو ممکن نشد؛ اتصال را بررسی کنید.'; });
  }
  $('ytInput').addEventListener('input', ytMode);
  $('ytForm').addEventListener('submit', function (e) {
    e.preventDefault();
    var t = $('ytInput').value.trim();
    if (!t) return;
    if (LINK.test(t)) { sendLink(t, '', false); $('ytInput').value = ''; ytMode(); return; }
    $('ytInput').blur();
    search(t);
  });
  $('ytPlay').onclick = function () { var t = $('ytInput').value.trim(); if (t) { sendLink(t, '', false); $('ytInput').value = ''; ytMode(); } };
  $('ytQueue').onclick = function () { var t = $('ytInput').value.trim(); if (t) { sendLink(t, '', true); $('ytInput').value = ''; ytMode(); } };

  var seek = $('seek');
  seek.addEventListener('input', function () { seeking = true; fill(seek); if (st && st.dur > 0) $('pos').textContent = tm(seek.value / 1000 * st.dur); });
  seek.addEventListener('change', function () { if (st && st.dur > 0) cmd('seek', seek.value / 1000 * st.dur); setTimeout(function () { seeking = false; }, 700); });

  var vol = $('vol'), volTimer = 0;
  vol.addEventListener('input', function () {
    volDrag = true; fill(vol); $('volv').textContent = fa(vol.value) + '٪';
    clearTimeout(volTimer); volTimer = setTimeout(function () { cmd('vol', Number(vol.value)); }, 120);
  });
  vol.addEventListener('change', function () { cmd('vol', Number(vol.value)); setTimeout(function () { volDrag = false; }, 700); });

  poll();
})();
</script>
</body>
</html>
""";

    /// <summary>The page in the interface language (the Persian page is the source; English is derived from it).</summary>
    public static string Page => L.En ? _en.Value : Html;

    /// <summary>The web-app manifest in the interface language.</summary>
    public static string ManifestText => !L.En ? Manifest : Manifest
        .Replace("\"name\":\"نوا — کنترل از راه دور\"", "\"name\":\"Nava — remote control\"")
        .Replace("\"short_name\":\"نوا\"", "\"short_name\":\"Nava\"")
        .Replace("\"dir\":\"rtl\",\"lang\":\"fa\"", "\"dir\":\"ltr\",\"lang\":\"en\"");

    private static readonly Lazy<string> _en = new(() =>
    {
        var page = Html.Replace("\r\n", "\n");
        foreach (var (fa, en) in English!)
        {
            if (!page.Contains(fa, StringComparison.Ordinal)) Log.Warn("remote page: text to translate not found: " + fa);
            page = page.Replace(fa, en, StringComparison.Ordinal);
        }
        return page;
    });

    // Applied in order to the Persian page.
    private static readonly (string Fa, string En)[] English =
    {
        ("<html lang=\"fa\" dir=\"rtl\">", "<html lang=\"en\" dir=\"ltr\">"),
        ("text-align:right", "text-align:left"), // titles of either direction stay on the page's own start edge
        ("#conn{margin-right:auto", "#conn{margin-left:auto"),
        ("h3 span{margin-right:auto", "h3 span{margin-left:auto"),
        ("var FA = '۰۱۲۳۴۵۶۷۸۹';", "var FA = '0123456789';"),
        ("fa(t).replace('.', '٫') + ' بازدید'", "t + ' views'"),
        ("' میلیارد'", "'B'"),
        ("' میلیون'", "'M'"),
        ("' هزار'", "'K'"),
        ("fa(s.vol) + '٪'", "s.vol + '%'"),
        ("fa(vol.value) + '٪'", "vol.value + '%'"),
        ("<span id=\"volv\">۱۰۰٪</span>", "<span id=\"volv\">100%</span>"),
        ("<span id=\"pos\">۰:۰۰</span>", "<span id=\"pos\">0:00</span>"),
        ("<span id=\"dur\">۰:۰۰</span>", "<span id=\"dur\">0:00</span>"),
        ("<em>۱۰</em>", "<em>10</em>"),
        ("<title>نوا · کنترل از راه دور</title>", "<title>Nava · remote control</title>"),
        ("<b>نوا</b><span class=\"dim\">کنترل از راه دور</span>", "<b>Nava</b><span class=\"dim\">remote control</span>"),
        ("در نوا روی دکمهٔ «کنترل با گوشی» بزنید و کد QR را با دوربین گوشی اسکن کنید.", "In Nava, press the “Phone remote” button and scan the QR code with your phone’s camera."),
        ("گوشی و کامپیوتر باید به یک مودم وصل باشند.", "The phone and the computer must be on the same network."),
        ("اتصال به نوا", "Connect to Nava"),
        ("چیزی در حال پخش نیست", "Nothing is playing"),
        ("aria-label=\"۱۰ ثانیه عقب\"", "aria-label=\"Back 10 seconds\""),
        ("aria-label=\"۱۰ ثانیه جلو\"", "aria-label=\"Forward 10 seconds\""),
        ("aria-label=\"پخش / مکث\"", "aria-label=\"Play / pause\""),
        ("aria-label=\"قبلی\"", "aria-label=\"Previous\""),
        ("aria-label=\"بعدی\"", "aria-label=\"Next\""),
        ("aria-label=\"بی‌صدا\"", "aria-label=\"Mute\""),
        ("'افزودن به فهرست پخش'", "'Add to the play queue'"),
        (">افزودن به فهرست پخش<", ">Add to the queue<"),
        ("پخش همین حالا", "Play now"),
        ("قسمت بعد <span", "Next episode <span"),
        ("placeholder=\"جستجو در یوتیوب، یا لینک ویدیو را بچسبانید\"", "placeholder=\"Search YouTube, or paste a video link\""),
        ("یوتیوب و لینک‌ها", "YouTube and links"),
        ("پخش روی تلویزیون", "Play on the TV"),
        ("<b>فا</b>زیرنویس فارسی", "<b>CC</b>Smart subtitles"),
        ("تمام‌صفحه", "Full screen"),
        ("<label>کیفیت تصویر</label>", "<label>Picture quality</label>"),
        ("<label>زبان صدا</label>", "<label>Audio language</label>"),
        ("<label>زیرنویس</label>", "<label>Subtitles</label>"),
        ("<label>صدا</label>", "<label>Audio</label>"),
        ("<label>سرعت</label>", "<label>Speed</label>"),
        ("تایمر خواب <span", "Sleep timer <span"),
        ("<h3>ادامهٔ تماشا</h3>", "<h3>Continue watching</h3>"),
        ("Nava Player · روی همین شبکه", "Nava Player · on this network"),
        ("'اتصال برقرار نیست'", "'Not connected'"),
        ("'متصل نیست'", "'Not connected'"),
        ("'کلید نامعتبر'", "'Invalid key'"),
        ("'متصل'", "'Connected'"),
        ("<span>در حال اتصال…</span>", "<span>Connecting…</span>"),
        ("'بعدی: '", "'Next: '"),
        ("'بدون زیرنویس'", "'No subtitles'"),
        ("'عادی' : fa(v) + '×'", "'Normal' : v + '×'"),
        ("[-1, 'پایان این قسمت']", "[-1, 'End of episode']"),
        ("[15, '۱۵ دقیقه'], [30, '۳۰ دقیقه'], [45, '۴۵ دقیقه'], [60, '۱ ساعت'], [90, '۹۰ دقیقه']", "[15, '15 min'], [30, '30 min'], [45, '45 min'], [60, '1 hour'], [90, '90 min']"),
        ("[0, 'خاموش']", "[0, 'Off']"),
        ("['pause', 'فقط توقف'], ['display', 'خاموشی صفحه'], ['sleep', 'خواب کامپیوتر']", "['pause', 'Just stop'], ['display', 'Display off'], ['sleep', 'Sleep the PC']"),
        ("'این لینک قابل پخش نیست'", "'This link can’t be played'"),
        ("'به فهرست پخش اضافه شد'", "'Added to the play queue'"),
        ("'روی تلویزیون پخش می‌شود…'", "'Playing on the TV…'"),
        ("'ارسال نشد؛ اتصال را بررسی کنید'", "'Not sent; check the connection'"),
        ("<span>در حال جستجو…</span>", "<span>Searching…</span>"),
        ("'نتیجه‌ای پیدا نشد.'", "'No results found.'"),
        ("'جستجو ممکن نشد؛ اتصال را بررسی کنید.'", "'The search failed; check the connection.'"),
        ("badge.textContent = 'زنده'", "badge.textContent = 'LIVE'"),
        ("s.live ? 'زنده'", "s.live ? 'LIVE'"),
        (">جستجو</button>", ">Search</button>"),
        (">لغو</button>", ">Cancel</button>"),
        ("</svg>توقف</button>", "</svg>Stop</button>")
    };
}
