import { beforeEach, expect, it, vi } from 'vitest';
import primerView from '../Views/Deck/DeckPrimer.cshtml?raw';

const primerMarkup = new DOMParser().parseFromString(primerView, 'text/html');
const intentInputs = Array.from(primerMarkup.querySelectorAll('form[data-primer-form] input[name="CedhIntent"]'));
const cacheKey = 'decksync-form-state-deck-primer';

beforeEach(() => {
  window.localStorage.clear();
  window.sessionStorage.clear();
});

const loadPrimer = async () => {
  document.body.innerHTML = `
    <form data-cache-key="deck-primer" data-primer-form>
      <select name="TargetCommanderBracket" data-primer-bracket data-cedh-only-ids='["cedh"]'>
        <option value="High-Power" data-tier-number="4" data-preset-ids='[]'>High-Power</option>
        <option value="Unlimited" data-tier-number="5" data-preset-ids='[]' data-cedh-preset-ids='["cedh"]' selected>Unlimited</option>
      </select>
      <input type="radio" name="PrimerStyle" value="MoxfieldRich" checked>
      <label data-primer-cedh-style>
        <input type="radio" name="PrimerStyle" value="FullCedh">
      </label>
      <label data-primer-section-row>
        <input type="checkbox" value="cedh" data-primer-section-checkbox>
      </label>
    </form>
  `;
  const form = document.querySelector<HTMLFormElement>('[data-primer-form]')!;
  form.append(...intentInputs.map(input => input.cloneNode(true)));
  const toggle = form.querySelector<HTMLInputElement>('[data-primer-cedh-intent]')!;
  // Resolve the Razor boolean attributes for an unchecked toggle at tier five.
  toggle.removeAttribute('checked');
  toggle.removeAttribute('disabled');

  // Reload both scripts in view order and let their DOMContentLoaded handlers run once per page.
  vi.resetModules();
  const readyState = vi.spyOn(document, 'readyState', 'get').mockReturnValue('loading');
  const registrations = vi.spyOn(document, 'addEventListener');
  try {
    await import('../wwwroot/ts/deck-sync');
    await import('../wwwroot/ts/primer-selection');
    document.dispatchEvent(new Event('DOMContentLoaded'));
  } finally {
    for (const [type, listener] of registrations.mock.calls) {
      if (type === 'DOMContentLoaded') {
        document.removeEventListener(type, listener);
      }
    }
    registrations.mockRestore();
    readyState.mockRestore();
  }

  return {
    form,
    toggle,
    bracket: form.querySelector<HTMLSelectElement>('[data-primer-bracket]')!,
    cedhSection: form.querySelector<HTMLInputElement>('[data-primer-section-checkbox]')!,
    fullCedhStyle: form.querySelector<HTMLInputElement>('input[value="FullCedh"]')!,
  };
};

it('restores saved cEDH intent at tier five and omits intent after clearing it', async () => {
  const original = await loadPrimer();
  original.toggle.checked = true;
  original.toggle.dispatchEvent(new Event('change', { bubbles: true }));

  const restored = await loadPrimer();
  expect(restored.toggle.checked).toBe(true);
  expect(restored.cedhSection.disabled).toBe(false);
  expect(restored.fullCedhStyle.disabled).toBe(false);
  expect(new FormData(restored.form).getAll('CedhIntent')).toEqual(['true']);

  restored.toggle.checked = false;
  restored.toggle.dispatchEvent(new Event('change', { bubbles: true }));
  expect(new FormData(restored.form).getAll('CedhIntent')).toEqual([]);
  expect(JSON.parse(window.sessionStorage.getItem(cacheKey)!)).not.toHaveProperty('CedhIntent');

  const cleared = await loadPrimer();
  expect(cleared.toggle.checked).toBe(false);
  expect(cleared.cedhSection.disabled).toBe(true);
  expect(cleared.fullCedhStyle.disabled).toBe(true);
  expect(new FormData(cleared.form).getAll('CedhIntent')).toEqual([]);
});

it('keeps cEDH gates closed when a legacy cache restores intent outside tier five', async () => {
  window.sessionStorage.setItem(cacheKey, JSON.stringify({
    TargetCommanderBracket: ['High-Power'],
    CedhIntent: ['true', 'false'],
    PrimerStyle: ['FullCedh'],
  }));

  const { form, toggle, bracket, cedhSection, fullCedhStyle } = await loadPrimer();
  expect(bracket.value).toBe('High-Power');
  expect(toggle.checked).toBe(true);
  expect(toggle.disabled).toBe(true);
  expect(cedhSection.disabled).toBe(true);
  expect(cedhSection.closest<HTMLElement>('[data-primer-section-row]')!.hidden).toBe(true);
  expect(fullCedhStyle.disabled).toBe(true);
  expect(fullCedhStyle.closest<HTMLElement>('[data-primer-cedh-style]')!.hidden).toBe(true);
  expect(new FormData(form).getAll('PrimerStyle')).toEqual(['MoxfieldRich']);
  expect(new FormData(form).getAll('CedhIntent')).toEqual([]);
});
