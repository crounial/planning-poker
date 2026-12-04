// Runs before Angular starts so the first paint already uses the right theme (no flash).
// It is a same-origin file, not an inline script, so the Content-Security-Policy can stay `script-src 'self'`.
// Only the theme preference is stored: 'light' or 'dark'. Anything else, or nothing, means "follow the system".
(function () {
  try {
    var preference = window.localStorage.getItem('pp-theme');
    if (preference !== 'light' && preference !== 'dark') {
      preference = 'system';
    }
    var dark =
      preference === 'dark' ||
      (preference === 'system' && window.matchMedia('(prefers-color-scheme: dark)').matches);
    var root = document.documentElement;
    root.setAttribute('data-theme', dark ? 'dark' : 'light');
    root.setAttribute('data-theme-preference', preference);
  } catch (error) {
    // Storage or matchMedia is unavailable: the stylesheet falls back to the system preference.
  }
})();
