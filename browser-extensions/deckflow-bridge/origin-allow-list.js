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

  // Why: one key format shared by the pattern writer and the matcher so they cannot drift.
  function wildcardPortPatternFor(protocol, hostname) {
    return `${protocol}//${hostname}:*`;
  }

  function normalizeOriginPattern(value) {
    if (typeof value !== 'string') {
      return '';
    }

    const trimmed = value.trim();
    const wildcard = trimmed.match(wildcardPortPattern);
    try {
      if (wildcard) {
        const { protocol, hostname } = new URL(wildcard[1]);
        return hostname.includes('*') ? '' : wildcardPortPatternFor(protocol, hostname);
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
        && patterns.includes(wildcardPortPatternFor(protocol, hostname));
    } catch {
      return false;
    }
  }

  // Why: a saved list replaces the defaults; an empty or fully invalid one falls back to them.
  function resolveAllowedOrigins(configured) {
    const normalized = (Array.isArray(configured) ? configured : [])
      .map(normalizeOriginPattern)
      .filter(Boolean);

    return normalized.length > 0 ? Array.from(new Set(normalized)).sort() : DEFAULT_ALLOWED_ORIGINS;
  }

  const api = { DEFAULT_ALLOWED_ORIGINS, normalizeOriginPattern, isOriginAllowed, resolveAllowedOrigins };
  globalThis.DeckFlowOriginAllowList = api;
  if (typeof module !== 'undefined' && module.exports) {
    module.exports = api;
  }
})();
