import { beforeAll, describe, expect, it } from 'vitest';

beforeAll(async () => {
  document.body.innerHTML = `
    <form data-cache-key="bracket-test">
      <select name="TargetCommanderBracket">
        <option value="High-Power">High-Power</option>
        <option value="Clash" selected>Clash</option>
      </select>
      <select name="DeckABracket">
        <option value="Clash" selected>Clash</option>
        <option value="Unlimited">Unlimited</option>
      </select>
      <select name="StaleMultiple" multiple>
        <option value="Clash" selected>Clash</option>
        <option value="Unlimited" selected>Unlimited</option>
      </select>
      <select name="MixedMultiple" multiple>
        <option value="Clash" selected>Clash</option>
        <option value="Unlimited">Unlimited</option>
      </select>
      <input name="DeckUrl" value="https://example.com/default">
      <textarea name="DeckText">Default list</textarea>
      <input type="checkbox" name="IncludePrimer" value="true">
      <input type="checkbox" name="IncludeVersions" value="true" disabled>
      <input type="radio" name="DisabledMode" value="cached" disabled>
      <input type="radio" name="Mode" value="default" checked>
      <input type="radio" name="Mode" value="cached">
    </form>
  `;
  window.sessionStorage.setItem('decksync-form-state-bracket-test', JSON.stringify({
    TargetCommanderBracket: ['Optimized'],
    DeckABracket: ['Unlimited'],
    StaleMultiple: ['Optimized'],
    MixedMultiple: ['Optimized', 'Unlimited'],
    DeckUrl: ['https://example.com/cached'],
    DeckText: ['Cached list'],
    IncludePrimer: ['true'],
    IncludeVersions: ['true'],
    DisabledMode: ['cached'],
    Mode: ['cached'],
  }));

  await import('../wwwroot/ts/deck-sync');
  document.dispatchEvent(new Event('DOMContentLoaded'));
});

const select = (name: string): HTMLSelectElement =>
  document.querySelector<HTMLSelectElement>(`select[name="${name}"]`)!;

describe('deck-sync form-state restoration', () => {
  it('keeps a server-rendered default when the cached value has no matching option', () => {
    expect(select('TargetCommanderBracket').value).toBe('Clash');
  });

  it('restores a cached value when it matches an option', () => {
    expect(select('DeckABracket').value).toBe('Unlimited');
  });

  it('keeps multi-select defaults when every cached value is stale', () => {
    expect(Array.from(select('StaleMultiple').selectedOptions, option => option.value)).toEqual(['Clash', 'Unlimited']);
  });

  it('restores matching multi-select values from a mixed cache', () => {
    expect(Array.from(select('MixedMultiple').selectedOptions, option => option.value)).toEqual(['Unlimited']);
  });

  it('keeps cached disabled checkboxes and radios unchecked when enabled later', () => {
    for (const name of ['IncludeVersions', 'DisabledMode']) {
      const input = document.querySelector<HTMLInputElement>(`input[name="${name}"]`)!;
      expect(input.disabled).toBe(true);
      expect(input.checked).toBe(false);
      input.disabled = false;
      expect(input.checked).toBe(false);
    }
  });

  it('still restores text inputs, textareas, checkboxes, and radios', () => {
    expect(document.querySelector<HTMLInputElement>('input[name="DeckUrl"]')!.value).toBe('https://example.com/cached');
    expect(document.querySelector<HTMLTextAreaElement>('textarea[name="DeckText"]')!.value).toBe('Cached list');
    expect(document.querySelector<HTMLInputElement>('input[name="IncludePrimer"]')!.checked).toBe(true);
    expect(document.querySelector<HTMLInputElement>('input[name="Mode"]:checked')!.value).toBe('cached');
  });
});
