// Optional aggregate counters. No SDK, cookie, URL, free text or visitor identifier.
(() => {
  const { endpoint, page } = document.currentScript.dataset;
  const { lang, dataset } = document.documentElement;
  if (dataset.redirecting || navigator.doNotTrack === '1' || navigator.globalPrivacyControl) return;
  const fa = lang === 'fa';
  const pref = 'nava.counts.off';
  let disabled = false;
  try { disabled = localStorage.getItem(pref) === 'yes'; } catch { /* private mode */ }
  const footer = document.querySelector('footer');
  const note = document.createElement('div');
  note.className = 'wrap site-counts';
  note.textContent = fa
    ? 'آمار سایت شامل شمار بازدید، منبع کلی ورود و کلیک‌هاست. شناسهٔ بازدیدکننده یا نشانی کامل صفحه ثبت نمی‌شود.'
    : 'Site statistics count views, referral categories and clicks. No visitor ID or full page address is recorded.';
  const toggle = document.createElement('button');
  toggle.type = 'button';
  function label() {
    toggle.textContent = disabled
      ? (fa ? 'فعال کردن آمارگیری' : 'Enable counts')
      : (fa ? 'خاموش کردن آمارگیری' : 'Disable counts');
  }
  label();
  note.append(toggle);
  footer.append(note);

  const allowed = ['github', 'google', 'youtube', 'telegram', 'aparat', 'virgool', 'reddit', 'alternativeto', 'instagram', 'bing'];
  function referral() {
    const tag = (new URLSearchParams(location.search).get('utm_source') || '').toLowerCase();
    if (allowed.includes(tag)) return tag;
    if (tag) return 'other';
    if (!document.referrer) return 'direct';
    const url = new URL(document.referrer);
    if (url.origin === location.origin) return 'internal';
    for (const domain of ['github.com', 'google.com', 'youtube.com', 'telegram.me', 'aparat.com', 'virgool.io', 'reddit.com', 'alternativeto.net', 'instagram.com', 'bing.com']) {
      if (url.hostname === domain || url.hostname.endsWith('.' + domain)) return domain.split('.')[0];
    }
    return url.hostname === 't.me' ? 'telegram' : 'other';
  }
  let source = referral();
  // Remember just the category in this tab so a guide -> home -> download keeps its source.
  const category = 'nava.counts.source';
  function remember() {
    try {
      if (disabled) sessionStorage.removeItem(category);
      else if (source === 'internal') {
        const previous = sessionStorage.getItem(category);
        if (allowed.includes(previous) || previous === 'direct' || previous === 'other') source = previous;
      } else sessionStorage.setItem(category, source);
    } catch { /* restricted storage */ }
  }
  remember();
  const seen = new Set();
  function send(event) {
    if (disabled || document.prerendering || seen.has(event)) return;
    seen.add(event);
    fetch(endpoint, {
      method: 'POST', credentials: 'omit', referrerPolicy: 'no-referrer', redirect: 'error', keepalive: true,
      body: JSON.stringify({ event, page, lang, source }),
    }).catch(() => {}); // Counts never block navigation or retry.
  }
  toggle.addEventListener('click', () => {
    disabled = !disabled;
    try { localStorage.setItem(pref, disabled ? 'yes' : 'no'); } catch { /* this page only */ }
    remember();
    label();
    if (!disabled) send('view');
  });
  function view() { if (document.visibilityState === 'visible') send('view'); }
  document.addEventListener('visibilitychange', view);
  document.addEventListener('prerenderingchange', view);
  view();
  function click(e) {
    const a = e.target.closest('a,button');
    if (!a || (e.type === 'auxclick' && e.button !== 1)) return;
    if (a.matches('[data-setup-link],[data-asset="setup"]')) send('setup');
    else if (a.matches('[data-asset="zip"]')) send('zip');
    else if (a.matches('[data-copy-download]')) send('copy');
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
