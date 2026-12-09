import { afterEach, beforeAll, describe, expect, it, vi } from 'vitest';

import '../wwwroot/ts/cut-lab';

let fetchMock: any;

beforeAll(() => {
  fetchMock = vi.fn();
  vi.stubGlobal('fetch', fetchMock);
});

afterEach(() => {
  document.body.innerHTML = '';
  fetchMock.mockReset();
});

const stateJson = JSON.stringify({ intent: { planProfile: { genericStrategies: [], commanderThemes: [] } } });
const patch = {
  cutLabStateJson: stateJson,
  currentCount: 100,
  cardsRemaining: 0,
  canBuildExport: true,
  nextProposal: null,
  cutsMade: [],
  structuralFindings: [],
  whatifCardOutOptions: [],
  whatifCardInOptions: [],
  quantityTuners: [],
  addableBasics: [],
};

const response = (strategies: string[], themes: string[]) => ({
  ok: true,
  json: async () => ({ patch, appliedStrategies: strategies, appliedThemes: themes }),
});

const flush = async (): Promise<void> => {
  await Promise.resolve();
  await Promise.resolve();
  await new Promise(resolve => window.setTimeout(resolve, 0));
};

const buildFixture = (): HTMLInputElement => {
  document.body.innerHTML = `
    <form data-cache-key="cut-lab"><input name="CutLabStateJson" value='${stateJson}' /><input name="__RequestVerificationToken" value="token" /><button data-cut-lab-plan-apply-submit>Apply plan</button></form>
    <div data-cut-lab-plan-panel>
      <label><input type="checkbox" name="PlanStrategies" value="kept" />Kept</label>
      <label><input type="checkbox" name="PlanStrategies" value="dropped" checked />Dropped</label>
      <label><input type="checkbox" name="PlanThemes" value="theme-a" />Theme A</label>
      <label><input type="checkbox" name="PlanThemes" value="theme-b" checked />Theme B</label>
      <label><input type="radio" name="PlanArchetype" value="stax" data-cut-lab-plan-archetype />Stax</label>
      <p class="cut-lab-plan-panel__themes-thin" data-cut-lab-thin-theme-note hidden></p>
      <p data-cut-lab-plan-zero-notice>With nothing checked</p>
    </div>
    <div class="cutlab-proposal"></div>
    <table><tbody><tr data-cut-lab-floor-row="ramp" data-cut-lab-floor-count="2" data-cut-lab-floor-default="1" data-cut-lab-floor-user-set="false"><td data-label="In pool"><span data-cut-lab-floor-count-label>2 in pool</span></td><td data-label="Floor"><input data-cut-lab-floor="ramp" value="1" /></td><td data-label="Source"><button data-cut-lab-floor-reset></button></td></tr></tbody></table>`;
  document.dispatchEvent(new Event('DOMContentLoaded'));
  return document.querySelector<HTMLInputElement>('input[value="dropped"]')!;
};

describe('cut-lab plan panel', () => {
  it.each(['success', 'error', 'replacement', 'moved focus'] as const)(
    'restores focus after a collapsed extra theme is unchecked (%s)', async outcome => {
      buildFixture();
      const root = document.querySelector<HTMLElement>('[data-cut-lab-plan-panel]')!;
      root.innerHTML = `<fieldset data-cut-lab-theme-fold>
        <div id="theme-rows"><label data-cut-lab-theme-extra="true"><input type="checkbox" name="PlanThemes" value="t14" checked />Theme 14</label></div>
        <button hidden type="button" data-cut-lab-theme-toggle aria-controls="theme-rows" aria-expanded="true">Show fewer themes</button>
      </fieldset>`;
      document.dispatchEvent(new Event('DOMContentLoaded'));
      const selector = 'input[name="PlanThemes"][value="t14"]';
      const checkbox = root.querySelector<HTMLInputElement>(selector)!;
      const toggle = root.querySelector<HTMLButtonElement>('[data-cut-lab-theme-toggle]')!;
      let settle!: (value: unknown) => void;
      fetchMock.mockReturnValueOnce(new Promise(resolve => { settle = resolve; }));

      expect(toggle.getAttribute('aria-expanded')).toBe('false');
      checkbox.focus();
      checkbox.click();
      expect(checkbox.checked).toBe(false);
      expect(checkbox.disabled).toBe(true);
      expect(fetchMock).toHaveBeenCalledTimes(1);
      expect(fetchMock.mock.calls[0][0]).toContain('/api/cut-lab/plan-apply');
      // jsdom does not automatically blur disabled controls as Chromium does.
      toggle.focus();
      toggle.blur();
      expect(document.activeElement).toBe(document.body);
      if (outcome === 'replacement') {
        const replacement = checkbox.cloneNode(true) as HTMLInputElement;
        replacement.disabled = false;
        checkbox.replaceWith(replacement);
      }
      if (outcome === 'moved focus') toggle.focus();
      const focusSpy = vi.spyOn(root.querySelector<HTMLInputElement>(selector)!, 'focus');
      settle(outcome === 'error' ? { ok: false } : response([], []));
      await flush();

      const restored = root.querySelector<HTMLInputElement>(selector)!;
      expect(restored.disabled).toBe(false);
      expect(restored.closest<HTMLElement>('label')!.hidden).toBe(false);
      expect(document.activeElement).toBe(outcome === 'moved focus' ? toggle : restored);
      if (outcome === 'moved focus') {
        expect(focusSpy).not.toHaveBeenCalled();
      } else {
        expect(focusSpy).toHaveBeenCalledWith({ preventScroll: true });
      }
      focusSpy.mockRestore();
    });

  it('folds lower-ranked themes but keeps checked themes visible when collapsed', () => {
    document.body.innerHTML = `<fieldset data-cut-lab-theme-fold>
      <div id="theme-rows">${Array.from({ length: 15 }, (_, i) => `<label ${i >= 12 ? 'data-cut-lab-theme-extra="true"' : ''}><input type="checkbox" ${i === 14 ? 'checked' : ''} />Theme ${i}</label>`).join('')}</div>
      <button hidden type="button" data-cut-lab-theme-toggle aria-controls="theme-rows" aria-expanded="true">Show fewer themes</button>
    </fieldset>`;
    document.dispatchEvent(new Event('DOMContentLoaded'));
    const button = document.querySelector<HTMLButtonElement>('[data-cut-lab-theme-toggle]')!;
    const extras = [...document.querySelectorAll<HTMLElement>('[data-cut-lab-theme-extra]')];
    expect(button.hidden).toBe(false);
    expect(button.textContent).toBe('Show all 15 themes');
    expect(button.getAttribute('aria-expanded')).toBe('false');
    expect(extras.map(row => row.hidden)).toEqual([true, true, false]);
    const checkedExtra = extras[2].querySelector<HTMLInputElement>('input')!;
    checkedExtra.focus();
    checkedExtra.click();
    expect(checkedExtra.checked).toBe(false);
    expect(extras[2].hidden).toBe(false);
    expect(document.activeElement).toBe(checkedExtra);
    button.click();
    expect(button.textContent).toBe('Show fewer themes');
    expect(extras.every(row => !row.hidden)).toBe(true);
    extras[0].querySelector('input')!.click();
    button.click();
    expect(extras.map(row => row.hidden)).toEqual([false, true, true]);
  });

  it('hides the zero-selection notice after an archetype-only apply', async () => {
    buildFixture();
    const radio = document.querySelector<HTMLInputElement>('input[name="PlanArchetype"]')!;
    document.querySelectorAll<HTMLInputElement>('input[type="checkbox"]').forEach(input => { input.checked = false; });
    fetchMock.mockResolvedValueOnce({ ok: true, json: async () => ({ patch, appliedStrategies: [], appliedThemes: [], appliedArchetype: 'stax' }) });
    radio.checked = true; radio.dispatchEvent(new Event('change', { bubbles: true })); await flush();
    expect(document.querySelector('[data-cut-lab-plan-zero-notice]')!.classList.contains('hidden')).toBe(true);
  });

  it('applies a queued strategy toggle after the first request fails', async () => {
    const checkbox = buildFixture();
    fetchMock.mockResolvedValueOnce({ ok: false, text: async () => 'failed' }).mockResolvedValueOnce(response(['kept'], []));
    checkbox.checked = false; checkbox.dispatchEvent(new Event('change', { bubbles: true }));
    document.querySelector<HTMLInputElement>('input[value="kept"]')!.checked = true;
    document.querySelector<HTMLInputElement>('input[value="kept"]')!.dispatchEvent(new Event('change', { bubbles: true }));
    await flush(); await flush();
    expect(fetchMock).toHaveBeenCalledTimes(2);
    expect(document.querySelector<HTMLInputElement>('input[value="kept"]')!.checked).toBe(true);
  });

  it('plan apply with thinThemeDataNote shows the note text', async () => {
    const checkbox = buildFixture();
    const note = document.querySelector<HTMLElement>('[data-cut-lab-thin-theme-note]')!;
    fetchMock.mockResolvedValueOnce({ ok: true, json: async () => ({ patch, thinThemeDataNote: 'Thin theme data' }) });
    checkbox.click(); await flush();
    expect(note.hidden).toBe(false);
    expect(note.textContent).toBe('Thin theme data');
  });

  it('plan apply with null thinThemeDataNote hides and clears the note', async () => {
    const checkbox = buildFixture();
    const note = document.querySelector<HTMLElement>('[data-cut-lab-thin-theme-note]')!;
    note.hidden = false;
    note.textContent = 'Prior note';
    fetchMock.mockResolvedValueOnce({ ok: true, json: async () => ({ patch, thinThemeDataNote: null }) });
    checkbox.click(); await flush();
    expect(note.hidden).toBe(true);
    expect(note.textContent).toBe('');
  });

  it('failed plan apply keeps the prior note', async () => {
    const checkbox = buildFixture();
    const note = document.querySelector<HTMLElement>('[data-cut-lab-thin-theme-note]')!;
    note.hidden = false;
    note.textContent = 'Prior note';
    fetchMock.mockResolvedValueOnce({ ok: false, text: async () => 'failed' });
    checkbox.click(); await flush();
    expect(note.hidden).toBe(false);
    expect(note.textContent).toBe('Prior note');
  });

  it('queued apply: first succeeds with a note, queued second fails, note shows the first response', async () => {
    const checkbox = buildFixture();
    const note = document.querySelector<HTMLElement>('[data-cut-lab-thin-theme-note]')!;
    fetchMock.mockResolvedValueOnce({ ok: true, json: async () => ({ patch, thinThemeDataNote: 'First response' }) })
      .mockResolvedValueOnce({ ok: false, text: async () => 'failed' });
    checkbox.checked = false; checkbox.dispatchEvent(new Event('change', { bubbles: true }));
    document.querySelector<HTMLInputElement>('input[value="kept"]')!.checked = true;
    document.querySelector<HTMLInputElement>('input[value="kept"]')!.dispatchEvent(new Event('change', { bubbles: true }));
    await flush(); await flush();
    expect(fetchMock).toHaveBeenCalledTimes(2);
    expect(note.textContent).toBe('First response');
    expect(note.hidden).toBe(false);
  });

  it('hides the zero-selection notice when checked and restores it when the last checkbox is unchecked', async () => {
    const checkbox = buildFixture();
    const notice = document.querySelector<HTMLElement>('[data-cut-lab-plan-zero-notice]')!;
    expect(notice.classList.contains('hidden')).toBe(false);
    fetchMock.mockResolvedValueOnce(response(['kept'], [])).mockResolvedValueOnce(response([], []));

    checkbox.checked = false;
    checkbox.checked = true;
    checkbox.dispatchEvent(new Event('change', { bubbles: true }));
    await flush();
    expect(notice.classList.contains('hidden')).toBe(true);

    checkbox.checked = false;
    document.querySelectorAll<HTMLInputElement>('input[name="PlanStrategies"], input[name="PlanThemes"]')
      .forEach(input => { input.checked = false; });
    checkbox.dispatchEvent(new Event('change', { bubbles: true }));
    await flush();
    expect(notice.classList.contains('hidden')).toBe(false);
  });
  it('reverts optimistic checkbox changes when apply responds not ok', async () => {
    buildFixture();
    fetchMock.mockResolvedValueOnce({ ok: false, text: async () => 'Profile failed' });

    document.querySelector<HTMLInputElement>('input[value="kept"]')!.click();
    document.querySelector<HTMLInputElement>('input[value="theme-a"]')!.click();
    await flush();

    expect(document.querySelector<HTMLInputElement>('input[value="kept"]')!.checked).toBe(false);
    expect(document.querySelector<HTMLInputElement>('input[value="theme-a"]')!.checked).toBe(false);
  });

  it('reverts optimistic checkbox changes when apply rejects', async () => {
    buildFixture();
    fetchMock.mockRejectedValueOnce(new Error('Network failed'));

    document.querySelector<HTMLInputElement>('input[value="kept"]')!.click();
    document.querySelector<HTMLInputElement>('input[value="theme-a"]')!.click();
    await flush();

    expect(document.querySelector<HTMLInputElement>('input[value="kept"]')!.checked).toBe(false);
    expect(document.querySelector<HTMLInputElement>('input[value="theme-a"]')!.checked).toBe(false);
  });

  it('reverts optimistic checkbox changes when apply returns no patch state', async () => {
    buildFixture();
    fetchMock.mockResolvedValueOnce({ ok: true, json: async () => ({ patch: null }) });

    document.querySelector<HTMLInputElement>('input[value="kept"]')!.click();
    document.querySelector<HTMLInputElement>('input[value="theme-a"]')!.click();
    await flush();

    expect(document.querySelector<HTMLInputElement>('input[value="kept"]')!.checked).toBe(false);
    expect(document.querySelector<HTMLInputElement>('input[value="theme-a"]')!.checked).toBe(false);
  });

  it('disables the hidden plan apply submit button', () => {
    buildFixture();

    const button = document.querySelector<HTMLButtonElement>('[data-cut-lab-plan-apply-submit]')!;
    expect(button.hidden).toBe(true);
    expect(button.disabled).toBe(true);
  });

  it('refreshes resolved floors from a decision patch', async () => {
    buildFixture();
    document.body.insertAdjacentHTML('beforeend', `<form><input name="CutLabStateJson" value='${stateJson}' /><input name="CardName" value="Card" /><input name="Decision" value="accept" /><input name="__RequestVerificationToken" value="token" /><button type="submit">Accept</button></form>`);
    fetchMock.mockResolvedValueOnce({ ok: true, json: async () => ({ patch: { ...patch, resolvedFloors: [{ roleKey: 'ramp', inPoolCount: 7, bracketValue: 2, commanderDisplay: 'None', floor: 2, defaultValue: 1, planDelta: 1, isUserSet: false, sourceLabel: 'Default', sourceDetail: 'Default for B2: 1' }] } }) });

    document.querySelector<HTMLFormElement>('form:not([data-cache-key])')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
    await flush();

    expect(document.querySelector<HTMLElement>('[data-cut-lab-floor-count-label]')!.textContent).toBe('7 in pool');
  });

  it('preserves persisted commander themes when the outage omits theme checkboxes', async () => {
    buildFixture();
    const persistedState = {
      intent: {
        planProfile: {
          genericStrategies: [],
          commanderThemes: [{ slug: 'theme-a' }],
          commanderThemesUnavailable: true,
        },
      },
    };
    document.querySelector<HTMLInputElement>('input[name="CutLabStateJson"]')!.value = JSON.stringify(persistedState);
    document.querySelectorAll<HTMLInputElement>('input[name="PlanThemes"]').forEach(input => { input.closest('label')!.remove(); });
    fetchMock.mockResolvedValueOnce(response(['kept'], []));

    document.querySelector<HTMLInputElement>('input[value="dropped"]')!.dispatchEvent(new Event('change', { bubbles: true }));
    await flush();

    const request = JSON.parse(fetchMock.mock.calls[0][1].body);
    const postedState = JSON.parse(request.cutLabStateJson);
    expect(postedState.intent.planProfile.commanderThemes).toEqual([{ slug: 'theme-a' }]);
    expect(postedState.intent.planProfile.commanderThemesUnavailable).toBe(true);
  });

  it('clears commander themes when rendered theme checkboxes are all unchecked', async () => {
    buildFixture();
    const persistedState = {
      intent: {
        planProfile: {
          genericStrategies: [],
          commanderThemes: [{ slug: 'theme-a' }],
          commanderThemesUnavailable: true,
        },
      },
    };
    document.querySelector<HTMLInputElement>('input[name="CutLabStateJson"]')!.value = JSON.stringify(persistedState);
    document.querySelectorAll<HTMLInputElement>('input[name="PlanThemes"]').forEach(input => { input.checked = false; });
    fetchMock.mockResolvedValueOnce(response(['kept'], []));

    document.querySelector<HTMLInputElement>('input[value="dropped"]')!.dispatchEvent(new Event('change', { bubbles: true }));
    await flush();

    const request = JSON.parse(fetchMock.mock.calls[0][1].body);
    const postedState = JSON.parse(request.cutLabStateJson);
    expect(postedState.intent.planProfile.commanderThemes).toEqual([]);
  });

  it('applies changes after the plan-panel root is replaced', async () => {
    buildFixture();
    const panel = document.querySelector('[data-cut-lab-plan-panel]')!;
    panel.outerHTML = '<div data-cut-lab-plan-panel><label><input type="checkbox" name="PlanStrategies" value="replacement" checked />Replacement</label></div>';
    fetchMock.mockResolvedValueOnce(response(['replacement'], []));

    document.querySelector<HTMLInputElement>('input[value="replacement"]')!.dispatchEvent(new Event('change', { bubbles: true }));
    await flush();

    expect(fetchMock).toHaveBeenCalledTimes(1);
  });

  it('reconciles server state, coalesces changes, and localizes apply errors', async () => {
    const checkbox = buildFixture();
    let resolveInFlight: ((value: unknown) => void) | undefined;
    const inFlight = new Promise(resolve => { resolveInFlight = resolve; });
    fetchMock
      .mockResolvedValueOnce(response(['kept'], ['theme-a']))
      .mockImplementationOnce(() => inFlight)
      .mockResolvedValueOnce(response(['kept'], ['theme-a']))
      .mockResolvedValueOnce({ ok: false, text: async () => 'Profile failed' });

    checkbox.dispatchEvent(new Event('change', { bubbles: true }));
    await flush();
    expect(document.querySelector<HTMLInputElement>('input[value="kept"]')!.checked).toBe(true);
    expect(checkbox.checked).toBe(false);
    expect(document.querySelector<HTMLInputElement>('input[value="theme-a"]')!.checked).toBe(true);
    expect(document.querySelector<HTMLInputElement>('input[value="theme-b"]')!.checked).toBe(false);

    checkbox.checked = true;
    checkbox.dispatchEvent(new Event('change', { bubbles: true }));
    await flush();
    checkbox.checked = false;
    checkbox.dispatchEvent(new Event('change', { bubbles: true }));
    expect(fetchMock).toHaveBeenCalledTimes(2);
    resolveInFlight!(response(['kept'], ['theme-a']));
    await flush();
    expect(fetchMock).toHaveBeenCalledTimes(3);

    checkbox.dispatchEvent(new Event('change', { bubbles: true }));
    await flush();
    expect(document.querySelector('[data-cut-lab-plan-panel] [data-cut-lab-decision-error]')?.textContent).toBe("Couldn't recalculate this cut — nothing changed. Try again.");
    expect(document.querySelector('.cutlab-proposal [data-cut-lab-decision-error]')).toBeNull();
  });
});
