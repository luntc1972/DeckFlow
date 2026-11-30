import { createRequire } from 'node:module';
import { describe, expect, it } from 'vitest';

const require = createRequire(import.meta.url);
const {
  DEFAULT_ALLOWED_ORIGINS,
  isOriginAllowed,
  normalizeOriginPattern,
  resolveAllowedOrigins
} = require('../../browser-extensions/deckflow-bridge/origin-allow-list.js');

describe('DeckFlow Bridge origin allow list', () => {
  it.each([
    'http://localhost',
    'http://localhost:23091',
    'https://localhost',
    'https://localhost:8443',
    'http://127.0.0.1',
    'http://127.0.0.1:23091',
    'https://127.0.0.1',
    'https://127.0.0.1:8443',
    'https://deckflow.gg',
    'https://www.deckflow.gg'
  ])('allows %s by default', (origin) => {
    expect(isOriginAllowed(origin, DEFAULT_ALLOWED_ORIGINS)).toBe(true);
  });

  it.each([
    'https://evil.com',
    'http://localhost.evil.com',
    'http://evil.com:80',
    'http://deckflow.gg',
    'https://deckflow.gg:8443',
    'https://preview.deckflow.gg',
    'http://192.168.1.5:23091'
  ])('refuses %s by default', (origin) => {
    expect(isOriginAllowed(origin, DEFAULT_ALLOWED_ORIGINS)).toBe(false);
  });

  it('keeps wildcard ports and normalizes exact origins', () => {
    expect(normalizeOriginPattern('  http://LOCALHOST:*  ')).toBe('http://localhost:*');
    expect(normalizeOriginPattern('https://example.com:*')).toBe('https://example.com:*');
    expect(normalizeOriginPattern(' https://EXAMPLE.com:443/decks ')).toBe('https://example.com');
  });

  it.each([
    'ftp://localhost:*',
    'garbage',
    'https://*.example.com:*',
    'https://example.com:*/decks',
    'https://example.com@localhost:*'
  ])('rejects invalid pattern %s', (pattern) => {
    expect(normalizeOriginPattern(pattern)).toBe('');
  });

  it('requires the same scheme and host for custom wildcard ports', () => {
    const patterns = ['https://example.com:*'];
    expect(isOriginAllowed('https://example.com:8443', patterns)).toBe(true);
    expect(isOriginAllowed('http://example.com:8443', patterns)).toBe(false);
    expect(isOriginAllowed('https://sub.example.com:8443', patterns)).toBe(false);
    expect(isOriginAllowed('https://example.com:8443', ['https://*.example.com:*'])).toBe(false);
  });

  it('matches only the configured origins for a custom exact list', () => {
    const patterns = ['http://localhost:5173', 'https://staging.example.com'];
    expect(isOriginAllowed('http://localhost:5173', patterns)).toBe(true);
    expect(isOriginAllowed('http://localhost:23091', patterns)).toBe(false);
    expect(isOriginAllowed('https://localhost:5173', patterns)).toBe(false);
    expect(isOriginAllowed('https://staging.example.com', patterns)).toBe(true);
    expect(isOriginAllowed('https://deckflow.gg', patterns)).toBe(false);
  });

  it('falls back to defaults when the saved list is missing, empty, or all invalid', () => {
    expect(resolveAllowedOrigins(undefined)).toBe(DEFAULT_ALLOWED_ORIGINS);
    expect(resolveAllowedOrigins([])).toBe(DEFAULT_ALLOWED_ORIGINS);
    expect(resolveAllowedOrigins(['not a url', 'ftp://localhost:*'])).toBe(DEFAULT_ALLOWED_ORIGINS);
  });

  it('replaces defaults with a normalized, de-duplicated, sorted saved list', () => {
    expect(resolveAllowedOrigins([' https://b.example/path ', 'http://LOCALHOST:*', 'https://b.example', 'junk']))
      .toEqual(['http://localhost:*', 'https://b.example']);
  });
});
