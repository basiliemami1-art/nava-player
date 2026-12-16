// Only the trusted extension context can read the session key. Never send it to a web page.
chrome.runtime.onMessage.addListener((msg, sender, reply) => {
  if (msg?.type !== 'NAVA_SYNC_SETTINGS' || sender.id !== chrome.runtime.id ||
      sender.origin !== 'https://www.youtube.com') return false;
  chrome.storage.session.get('nava').then(({ nava }) => {
    if (!nava) { reply({ enabled: false }); return; }
    const { geminiApiKey, ...settings } = nava;
    reply({ ...settings, geminiApiKey: geminiApiKey ? 'session' : '' });
  }).catch(() => reply({ enabled: false }));
  return true;
});
