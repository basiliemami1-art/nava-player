// The host sends the settings to the extension's private session before opening YouTube.
window.postMessage({ __nava: 'bridge-ready' }, location.origin);
