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
        <option value="Unlimited" data-tier-number="5" data-preset-ids='["cedh"]'>Unlimited</option>
        <option value="Unknown" data-preset-ids='["casual"]'>Unknown</option>
        <option value="Renamed" data-tier-number="5" data-preset-ids='["cedh"]'>Renamed</option>
      </select>
      <div data-primer-cedh-style></div>
      <input type="checkbox" value="casual" data-primer-section-checkbox>
      <input type="checkbox" value="cedh" data-primer-section-checkbox>
    </form>
  `;
});

const initPrimer = (bracket: string): HTMLSelectElement => {
  const select = document.querySelector<HTMLSelectElement>('[data-primer-bracket]')!;
  select.value = bracket;
  document.dispatchEvent(new Event('DOMContentLoaded'));
  return select;
};

describe('Primer bracket tier identity', () => {
  it.each([
    { bracket: 'Unlimited', isCedh: true },
    { bracket: 'High-Power', isCedh: false },
    { bracket: 'Unknown', isCedh: false },
    { bracket: 'Renamed', isCedh: true },
  ])('sets cEDH visibility for $bracket to $isCedh', ({ bracket, isCedh }) => {
    initPrimer(bracket);

    expect(document.querySelector<HTMLElement>('[data-primer-cedh-style]')!.hidden).toBe(!isCedh);
    expect(document.querySelector<HTMLInputElement>('input[value="cedh"]')!.disabled).toBe(!isCedh);
  });

  it.each(['High-Power', 'Unknown'])('saves outgoing %s selections while Unlimited is selected', bracket => {
    const select = initPrimer(bracket);
    if (bracket === 'Unknown') {
      select.selectedOptions[0].remove();
    }

    select.value = 'Unlimited';
    window.localStorage.removeItem(`deckflow.primer.sections.${bracket}`);
    select.dispatchEvent(new Event('change'));

    expect(window.localStorage.getItem(`deckflow.primer.sections.${bracket}`)).toBe('["casual"]');
    expect(document.querySelector<HTMLInputElement>('input[value="cedh"]')!.checked).toBe(true);
  });
});
