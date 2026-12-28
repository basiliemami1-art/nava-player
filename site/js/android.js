// The page of Nava for Android: the film that lights the page, the before-and-after picture, copy buttons, the newest version.
import { copyButtons, refresh } from './releases.js';

const root = document.documentElement, fa = root.lang === 'fa';
const phone = document.querySelector('[data-phone]');
const films = document.querySelector('[data-films]');
const picture = (film) => phone.src.replace(/phone-home-\w+\./, `phone-home-${film}.`);
films.addEventListener('click', async (e) => {
  const b = e.target.closest('[data-film]');
  if (!b) return;
  for (const o of films.querySelectorAll('[data-film]')) o.setAttribute('aria-pressed', String(o === b));
  const next = new Image();
  next.src = picture(b.dataset.film);
  try { await next.decode(); } catch { return; } // the phone keeps the film it shows
  if (b.getAttribute('aria-pressed') !== 'true') return; // another film was chosen meanwhile
  root.dataset.light = b.dataset.film;
  phone.src = next.src;
});

const wipe = document.querySelector('[data-wipe]'), divider = document.querySelector('[data-compare]');
divider.addEventListener('input', () => {
  wipe.style.setProperty('--split', divider.value + '%');
  divider.setAttribute('aria-valuetext', Number(divider.value).toLocaleString(fa ? 'fa-IR' : 'en-US') + '%');
});

copyButtons(fa ? 'کپی شد' : 'Copied');
if (window.requestIdleCallback) requestIdleCallback(refresh, { timeout: 2000 });
else setTimeout(refresh, 250);
