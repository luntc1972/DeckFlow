import { beforeAll, beforeEach, describe, expect, it } from 'vitest';

beforeAll(async () => {
  await import('../wwwroot/ts/primer-selection');
});

beforeEach(() => {
  window.localStorage.clear();
  document.body.innerHTML = `
    <form data-primer-form>
      <select data-primer-bracket data-casual-only-ids='["casual"]' data-cedh-only-ids='["cedh"]'>
        <option value="High-Power" data-tier-number="4" data-preset-ids='["casual"]'>High-Power</option>
        <option value="Unlimited" data-tier-number="5" data-preset-ids='["casual"]' data-cedh-preset-ids='["cedh"]'>Unlimited</option>
        <option value="Unknown" data-preset-ids='["casual"]'>Unknown</option>
        <option value="Renamed" data-tier-number="5" data-preset-ids='["casual"]' data-cedh-preset-ids='["cedh"]'>Renamed</option>
      </select>
      <input type="checkbox" name="CedhIntent" value="true" data-primer-cedh-intent>
      <input type="hidden" name="CedhIntent" value="false">
      <input type="radio" name="PrimerStyle" value="MoxfieldRich" checked>
      <label data-primer-cedh-style>
        <input type="radio" name="PrimerStyle" value="FullCedh">
      </label>
      <input type="checkbox" value="casual" data-primer-section-checkbox>
      <label data-primer-section-row>
        <input type="checkbox" value="cedh" data-primer-section-checkbox>
      </label>
    </form>
  `;
});

const initPrimer = (bracket: string): HTMLSelectElement => {
  const select = document.querySelector<HTMLSelectElement>('[data-primer-bracket]')!;
  select.value = bracket;
  document.dispatchEvent(new Event('DOMContentLoaded'));
  return select;
};

const storagePrefix = 'deckflow.primer.sections.';
const intentToggle = () => document.querySelector<HTMLInputElement>('[data-primer-cedh-intent]')!;
const fullCedhStyle = () => document.querySelector<HTMLInputElement>('input[value="FullCedh"]')!;
const cedhSection = () => document.querySelector<HTMLInputElement>('input[value="cedh"]')!;

describe('Primer cEDH intent', () => {
  it.each([
    { bracket: 'Unlimited', checked: false, enabled: true, isCedh: false },
    { bracket: 'Unlimited', checked: true, enabled: true, isCedh: true },
    { bracket: 'High-Power', checked: true, enabled: false, isCedh: false },
    { bracket: 'Unknown', checked: true, enabled: false, isCedh: false },
    { bracket: 'Renamed', checked: true, enabled: true, isCedh: true },
  ])('initPrimerSelection_InitialState_SetsGates for $bracket with checked=$checked', ({ bracket, checked, enabled, isCedh }) => {
    intentToggle().checked = checked;
    initPrimer(bracket);

    expect(intentToggle().disabled).toBe(!enabled);
    expect(fullCedhStyle().disabled).toBe(!isCedh);
    expect(cedhSection().disabled).toBe(!isCedh);
    expect(cedhSection().checked).toBe(isCedh);
    expect(cedhSection().closest<HTMLElement>('[data-primer-section-row]')!.hidden).toBe(!isCedh);
    expect(fullCedhStyle().closest<HTMLElement>('[data-primer-cedh-style]')!.hidden).toBe(!isCedh);
  });

  it('initPrimerSelection_ToggleChangesAtTierFive_UpdatesSectionsAndStyle', () => {
    initPrimer('Unlimited');
    const toggle = intentToggle();
    toggle.checked = true;
    toggle.dispatchEvent(new Event('change'));
    expect(cedhSection().checked).toBe(true);
    expect(cedhSection().closest<HTMLElement>('[data-primer-section-row]')!.hidden).toBe(false);
    expect(fullCedhStyle().closest<HTMLElement>('[data-primer-cedh-style]')!.hidden).toBe(false);
    fullCedhStyle().checked = true;

    toggle.checked = false;
    toggle.dispatchEvent(new Event('change'));
    expect(cedhSection().checked).toBe(false);
    expect(cedhSection().closest<HTMLElement>('[data-primer-section-row]')!.hidden).toBe(true);
    expect(fullCedhStyle().checked).toBe(false);
    expect(fullCedhStyle().closest<HTMLElement>('[data-primer-cedh-style]')!.hidden).toBe(true);
    expect(document.querySelector<HTMLInputElement>('input[value="MoxfieldRich"]')!.checked).toBe(true);
  });

  it('initPrimerSelection_TierFourWithCheckedToggle_PostsFalseAndKeepsGatesClosed', () => {
    const select = initPrimer('Unlimited');
    intentToggle().checked = true;
    intentToggle().dispatchEvent(new Event('change'));
    select.value = 'High-Power';
    select.dispatchEvent(new Event('change'));

    expect(intentToggle().disabled).toBe(true);
    expect(fullCedhStyle().disabled).toBe(true);
    expect(cedhSection().disabled).toBe(true);
    expect(new FormData(select.form!).getAll('CedhIntent')).toEqual(['false']);
  });

  it('initPrimerSelection_BracketChange_PersistsOutgoingSelectionsUnderTheirTier', () => {
    const select = initPrimer('High-Power');
    intentToggle().checked = true;
    window.localStorage.removeItem(`${storagePrefix}4`);
    select.value = 'Unlimited';
    select.dispatchEvent(new Event('change'));

    expect(window.localStorage.getItem(`${storagePrefix}4`)).toBe('["casual"]');
    expect(window.localStorage.getItem(`${storagePrefix}5.cedh`)).toBe('["cedh"]');
  });

  it('initPrimerSelection_LegacyTierNamePreference_MigratesOnceToNumberKey', () => {
    window.localStorage.setItem(`${storagePrefix}High-Power`, '[]');
    const select = initPrimer('High-Power');
    expect(window.localStorage.getItem(`${storagePrefix}4`)).toBe('[]');

    window.localStorage.setItem(`${storagePrefix}High-Power`, '["casual"]');
    select.value = 'Unlimited';
    select.dispatchEvent(new Event('change'));
    select.value = 'High-Power';
    select.dispatchEvent(new Event('change'));
    expect(document.querySelector<HTMLInputElement>('input[value="casual"]')!.checked).toBe(false);
  });

  it('initPrimerSelection_LegacyCedhPreference_MigratesOnlyToIntentOnKey', () => {
    window.localStorage.setItem(`${storagePrefix}cEDH`, '[]');
    initPrimer('Unlimited');
    expect(window.localStorage.getItem(`${storagePrefix}5`)).toBe('["casual"]');
    expect(window.localStorage.getItem(`${storagePrefix}5.cedh`)).toBeNull();

    intentToggle().checked = true;
    intentToggle().dispatchEvent(new Event('change'));
    expect(window.localStorage.getItem(`${storagePrefix}5.cedh`)).toBe('[]');
    expect(cedhSection().checked).toBe(false);

    intentToggle().checked = false;
    intentToggle().dispatchEvent(new Event('change'));
    expect(document.querySelector<HTMLInputElement>('input[value="casual"]')!.checked).toBe(true);
    expect(window.localStorage.getItem(`${storagePrefix}5`)).toBe('["casual"]');
  });
});
