/**
 * nava-bridge.js — پل تنظیمات بین نوا پلیر و افزونه (دنیای ایزوله).
 *
 * افزونه داخل WebView2 پاپ‌آپ ندارد؛ تنظیمات را نوا پلیر در فایل خصوصی
 * nava-settings.json داخل پوشهٔ افزونه می‌نویسد و فقط یک «اعلان تغییر» بدون
 * هیچ دادهٔ حساسی روی صفحه می‌فرستد. این اسکریپت با آن اعلان از سرویس‌ورکر
 * می‌خواهد فایل را دوباره بخواند؛ content.js با storage.onChanged به‌روز می‌شود.
 */
(() => {
  'use strict';

  function requestSync() {
    try {
      chrome.runtime.sendMessage({ type: 'NAVA_SYNC_SETTINGS' }, () => void chrome.runtime.lastError);
    } catch { /* سرویس‌ورکر در دسترس نیست */ }
  }

  window.addEventListener('message', (event) => {
    if (event.source !== window) return;
    if (event.data && event.data.__nava === 'settings-changed') requestSync();
  });

  requestSync();
  // اعلام آمادگی تا نوا در صورت نیاز دوباره اعلان بفرستد
  window.postMessage({ __nava: 'bridge-ready' }, '*');
})();
