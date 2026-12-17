import { afterAll, beforeAll, describe, expect, it, vi } from 'vitest';

const versionTiers = [2, 3, 4, 5];

beforeAll(async () => {
  vi.stubGlobal('matchMedia', () => ({ matches: false }));
  document.body.innerHTML = `
    <form data-prompt-packets-form>
      <select name="TargetCommanderBracket">
        <option value="Exhibition" data-tier-number="1">Exhibition</option>
        <option value="Battlecruiser" data-tier-number="2">Battlecruiser</option>
        <option value="Clash" data-tier-number="3">Clash</option>
        <option value="High-Power" data-tier-number="4">High-Power</option>
        <option value="Unlimited" data-tier-number="5">Unlimited</option>
        <option value="Optimized">Optimized</option>
      </select>
      ${versionTiers.map(tier => `
        <label>
          <input type="checkbox" name="SelectedAnalysisQuestions" value="bracket-${tier}-version">
        </label>
      `).join('')}
    </form>
  `;

  await import('../wwwroot/ts/deck-sync');
  document.dispatchEvent(new Event('DOMContentLoaded'));
});

afterAll(() => vi.unstubAllGlobals());

describe('deck-sync bracket-version questions', () => {
  it.each([
    ['Battlecruiser', 'bracket-2-version'],
    ['Clash', 'bracket-3-version'],
    ['High-Power', 'bracket-4-version'],
    ['Unlimited', 'bracket-5-version'],
    ['Exhibition', null],
    ['Optimized', null],
  ])('syncs questions when selecting %s', (bracket, disabledQuestionId) => {
    const select = document.querySelector<HTMLSelectElement>('select[name="TargetCommanderBracket"]')!;
    const checkboxes = document.querySelectorAll<HTMLInputElement>('input[name="SelectedAnalysisQuestions"]');
    checkboxes.forEach(checkbox => { checkbox.checked = true; });

    select.value = 'High-Power';
    select.dispatchEvent(new Event('change', { bubbles: true }));
    select.value = bracket;
    select.dispatchEvent(new Event('change', { bubbles: true }));

    expect(checkboxes).toHaveLength(versionTiers.length);
    checkboxes.forEach(checkbox => {
      const shouldDisable = checkbox.value === disabledQuestionId;
      expect(checkbox.disabled).toBe(shouldDisable);
      expect(checkbox.checked).toBe(checkbox.value !== 'bracket-4-version' && !shouldDisable);
      expect(checkbox.closest('label')?.classList.contains('prompt-question-option--disabled')).toBe(shouldDisable);
    });
  });
});
