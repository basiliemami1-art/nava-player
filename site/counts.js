// Totals only, and only where the owner has set up a counter: no cookie, no library, no address, no visitor ID.
(() => {
  const { endpoint, page } = document.currentScript.dataset;
  const { lang, dataset } = document.documentElement;
  if (dataset.redirecting || navigator.doNotTrack === '1' || navigator.globalPrivacyControl) return;
  const fa = lang === 'fa';
  const keep = (area, key, value) => { try { area().setItem(key, value); } catch { /* private window */ } };
  const kept = (area, key) => { try { return area().getItem(key); } catch { return null; } };
  const local = () => localStorage, tab = () => sessionStorage;
  let disabled = kept(local, 'nava.counts.off') === 'yes';

  const note = document.createElement('div');
  note.className = 'wrap site-counts';
  note.textContent = fa
    ? 'این سایت تعداد بازدید، نوع منبع ورود و کلیک‌ها را می‌شمارد. نشانی، شناسه یا نام هیچ بازدیدکننده‌ای ثبت نمی‌شود.'
    : 'This site counts visits, the kind of page they came from, and clicks. It keeps no address, ID or name of any visitor.';
  const toggle = document.createElement('button');
  toggle.type = 'button';
  const label = () => { toggle.textContent = disabled ? (fa ? 'مرا هم بشمار' : 'Count me again') : (fa ? 'مرا نشمار' : 'Don’t count me'); };
  label();
  note.append(toggle);
  document.querySelector('footer').append(note);

  // the kind of place a visitor came from, never the address itself
  const KNOWN = ['github', 'google', 'bing', 'duckduckgo', 'yandex', 'yahoo', 'brave', 'ecosia', 'aparat', 'virgool', 'youtube', 'telegram', 'alternativeto', 'instagram', 'reddit'];
  function referral() {
    const tag = (new URLSearchParams(location.search).get('utm_source') || '').toLowerCase();
    if (tag) return KNOWN.includes(tag) ? tag : 'other';
    if (!document.referrer) return 'direct';
    const { origin, hostname } = new URL(document.referrer);
    if (origin === location.origin) return 'internal';
    if (hostname === 't.me') return 'telegram';
    if (hostname === 'youtu.be') return 'youtube';
    const parts = hostname.split('.');   // google.com, www.google.de, search.brave.com, Android's com.google.android.…
    return KNOWN.find((name) => parts.includes(name)) ?? 'other';
  }
  let source = referral();
  // the source stays with this tab, so home → Android → download still counts for the place the visitor came from
  if (source === 'internal') { const before = kept(tab, 'nava.counts.source'); if (KNOWN.includes(before) || before === 'direct' || before === 'other') source = before; }
  else if (!disabled) keep(tab, 'nava.counts.source', source);

  const seen = new Set();
  function send(event) {
    if (disabled || document.prerendering || seen.has(event)) return;
    seen.add(event);
    fetch(endpoint, {
      method: 'POST', credentials: 'omit', referrerPolicy: 'no-referrer', redirect: 'error', keepalive: true,
      body: JSON.stringify({ event, page, lang, source }),
    }).catch(() => {}); // a lost count never holds anything up
  }

  // Visitors are estimated without an ID: this browser remembers only the date of its last visit,
  // and says "my first page today", "… this week" or "… this month".
  function view() {
    if (disabled || document.prerendering || document.visibilityState !== 'visible' || seen.has('view')) return;
    send('view');
    const now = new Date().toISOString().slice(0, 10), last = kept(local, 'nava.counts.last') || '';
    const monday = (day) => { const d = new Date(day + 'T00:00:00Z'); d.setUTCDate(d.getUTCDate() - (d.getUTCDay() + 6) % 7); return d.getTime(); };
    if (last !== now) send('day');
    if (!last || monday(last) !== monday(now)) send('week');
    if (last.slice(0, 7) !== now.slice(0, 7)) send('month');
    keep(local, 'nava.counts.last', now);
  }
  toggle.addEventListener('click', () => {
    disabled = !disabled;
    keep(local, 'nava.counts.off', disabled ? 'yes' : 'no');
    if (disabled) { try { sessionStorage.removeItem('nava.counts.source'); localStorage.removeItem('nava.counts.last'); } catch { /* private window */ } }
    label();
    view();
  });
  document.addEventListener('visibilitychange', view);
  document.addEventListener('prerenderingchange', view);
  view();

  const FILES = { 'windows.setup': 'setup', 'windows.zip': 'zip', 'android.arm64': 'apk-arm64', 'android.armv7': 'apk-armv7', 'android.x86_64': 'apk-x86_64' };
  function click(e) {
    const a = e.target.closest('a,button');
    if (!a || (e.type === 'auxclick' && e.button !== 1)) return;
    const file = FILES[a.dataset.relHref];
    if (file) { send('download'); send(file); }
    else if (a.matches('[data-copy="getWindows"]')) send('copy');
    else if (a.matches('[data-sample]')) send('picture');
    else if (a.matches('a[href="https://github.com/basiliemami1-art/nava-player"]')) send('github');
  }
  document.addEventListener('click', click, true);
  document.addEventListener('auxclick', click, true);
  document.querySelector('[data-video-el]')?.addEventListener('playing', () => send('tour'));
  document.addEventListener('change', ({ target }) => {
    if (target.matches('[data-target],[name="mode"],[data-learn],[data-voice]')) send('subtitles');
    if (target.matches('[data-compare]')) send('picture');
  });
})();
