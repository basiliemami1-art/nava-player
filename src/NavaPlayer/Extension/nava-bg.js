/**
 * nava-bg.js — بخش پس‌زمینهٔ پل تنظیمات نوا پلیر (داخل سرویس‌ورکر).
 *
 * نوا تنظیمات زیرنویس فارسی (از جمله کلید Gemini) را در فایل nava-settings.json
 * داخل پوشهٔ همین افزونه می‌نویسد. این فایل فقط از داخل افزونه خوانده می‌شود،
 * پس کلید هرگز به اسکریپت‌های صفحهٔ یوتیوب نمی‌رسد. content script با پیام
 * NAVA_SYNC_SETTINGS از این بخش می‌خواهد فایل را دوباره بخواند.
 *
 * فقط موتورهای مجاز در نوا پذیرفته می‌شوند: gemini (مدل 3.8) و google؛
 * «نمایش فوری» همان fastStart است.
 */
(() => {
  'use strict';

  const SECRET_KEYS = ['geminiApiKey', 'customGlossary'];
  const ALLOWED = [
    'enabled', 'engine', 'fastStart', 'geminiApiKey', 'geminiModel', 'geminiThinking',
    'geminiFallback', 'fontSize', 'showBackground', 'subtitleLines', 'bilingual',
    'translationStyle', 'customGlossary', 'subtitleDelay', 'progressiveReveal'
  ];
  let lastSignature = '';

  async function syncSettings() {
    let data;
    try {
      const res = await fetch(chrome.runtime.getURL('nava-settings.json'), { cache: 'no-store' });
      if (!res.ok) return false;
      data = await res.json();
    } catch {
      return false;
    }
    if (!data || typeof data !== 'object') return false;

    const incoming = {};
    for (const key of ALLOWED) if (key in data) incoming[key] = data[key];
    if (incoming.engine !== 'gemini' && incoming.engine !== 'google') incoming.engine = 'gemini';
    incoming.geminiModel = 'gemini-3.8-flash';
    incoming.geminiFallback = false;

    const signature = JSON.stringify(incoming);
    if (signature === lastSignature) return true;
    lastSignature = signature;

    const sync = { geminiModelMigrated38: true };
    const local = { secretsMigratedLocal: true };
    for (const [key, value] of Object.entries(incoming)) {
      if (SECRET_KEYS.includes(key)) local[key] = value;
      else sync[key] = value;
    }
    await chrome.storage.sync.set(sync);
    await chrome.storage.local.set(local);
    return true;
  }

  chrome.runtime.onMessage.addListener((msg, sender, sendResponse) => {
    if (!msg || msg.type !== 'NAVA_SYNC_SETTINGS') return false;
    syncSettings().then((ok) => sendResponse({ ok })).catch(() => sendResponse({ ok: false }));
    return true;
  });

  syncSettings();
})();
