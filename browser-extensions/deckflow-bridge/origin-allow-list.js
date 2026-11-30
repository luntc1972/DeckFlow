(function () {
  'use strict';

  const DEFAULT_ALLOWED_ORIGINS = [
    'https://deckflow.gg',
    'https://www.deckflow.gg',
    'http://localhost:*',
    'https://localhost:*',
    'http://127.0.0.1:*',
    'https://127.0.0.1:*'
  ];
  const wildcardPortPattern = /^(https?:\/\/(?:\[[0-9a-f:.]+\]|[^\s:/\\?#@*[\]]+)):\*$/i;

  function normalizeOriginPattern(value) {
    if (typeof value !== 'string') {
      return '';
    }

    const trimmed = value.trim();
    const wildcard = trimmed.match(wildcardPortPattern);
    try {
      if (wildcard) {
        const { protocol, hostname } = new URL(wildcard[1]);
        return hostname.includes('*') ? '' : `${protocol}//${hostname}:*`;
      }

      return new URL(trimmed).origin;
    } catch {
      return '';
    }
  }

  function isOriginAllowed(origin, patterns) {
    if (patterns.includes(origin)) {
      return true;
    }

    try {
      const { protocol, hostname } = new URL(origin);
      return (protocol === 'http:' || protocol === 'https:')
        && patterns.includes(`${protocol}//${hostname}:*`);
    } catch {
      return false;
    }
  }

  const api = { DEFAULT_ALLOWED_ORIGINS, normalizeOriginPattern, isOriginAllowed };
  globalThis.DeckFlowOriginAllowList = api;
  if (typeof module !== 'undefined' && module.exports) {
    module.exports = api;
  }
})();
