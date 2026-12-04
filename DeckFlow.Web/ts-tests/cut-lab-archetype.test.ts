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

const stateJson = JSON.stringify({ intent: { planProfile: { archetype: 'stax', genericStrategies: [], commanderThemes: [] } }, goals: { commanderByTurn: 4, engineByTurn: 5, representativeLineByTurn: 6 } });
const patch = { cutLabStateJson: stateJson, currentCount: 100, cardsRemaining: 0, canBuildExport: true, nextProposal: null, cutsMade: [], structuralFindings: [], whatifCardOutOptions: [], whatifCardInOptions: [], quantityTuners: [], addableBasics: [] };
const response = (archetype: string | null, outcome: 'Replaced' | 'Kept' | 'Unchanged' = 'Unchanged', goals: any = null, archetypeDefaultGoals: any = null) => ({ ok: true, json: async () => ({ patch, appliedStrategies: [], appliedThemes: [], appliedArchetype: archetype, appliedGoals: goals, archetypeDefaultGoals, goalOutcome: outcome }) });
const flush = async (): Promise<void> => { await Promise.resolve(); await Promise.resolve(); await new Promise(resolve => window.setTimeout(resolve, 0)); };

const buildFixture = (reasonHidden = false, startWithoutArchetype = false): HTMLInputElement => {
  const initialStateJson = startWithoutArchetype ? stateJson.replace('"archetype":"stax"', '"archetype":null') : stateJson;
  document.body.innerHTML = `<form data-cache-key="cut-lab"><input name="CutLabStateJson" value='${initialStateJson}' /><input name="__RequestVerificationToken" value="token" /><button data-cut-lab-plan-apply-submit>Apply plan</button></form><div data-cut-lab-plan-panel><label><input type="radio" name="PlanArchetype" value="" ${startWithoutArchetype ? 'checked' : ''} data-cut-lab-plan-archetype data-cut-lab-archetype-presets="" /><span class="cut-lab-plan-panel__row-name">None</span><span class="hidden" data-cut-lab-archetype-badge="choice">Your choice</span></label><label><input type="radio" name="PlanArchetype" value="stax" ${startWithoutArchetype ? '' : 'checked'} data-cut-lab-plan-archetype data-cut-lab-archetype-presets="stax" /><span class="cut-lab-plan-panel__row-name">Stax</span><span class="hidden" data-cut-lab-archetype-badge="choice">Your choice</span></label><label><input type="radio" name="PlanArchetype" value="turbo-combo" data-cut-lab-plan-archetype data-cut-lab-archetype-presets="combo" /><span class="cut-lab-plan-panel__row-name">Turbo</span><span data-cut-lab-archetype-badge="suggested">Suggested</span><span class="hidden" data-cut-lab-archetype-badge="choice">Your choice</span><span${reasonHidden ? ' class="hidden"' : ''} data-cut-lab-archetype-reason>Why suggested: Fast mana.</span></label><label class="cut-lab-plan-panel__row"><input type="checkbox" name="PlanStrategies" value="stax" /><span class="cut-lab-plan-panel__row-name">Stax strategy</span></label><p data-cut-lab-plan-zero-notice></p><p class="hidden" data-cut-lab-archetype-notice></p></div><form data-cut-lab-goals-form><input type="hidden" name="CutLabStateJson" /><input data-cut-lab-goal="commander" value="4" /><input data-cut-lab-goal="engine" value="5" /><input data-cut-lab-goal="representative-line" value="6" /></form><div class="cutlab-proposal"></div>`;
  document.dispatchEvent(new Event('DOMContentLoaded'));
  return document.querySelector<HTMLInputElement>('input[value="turbo-combo"]')!;
};

describe('cut-lab archetype picker', () => {
  it('Archetype rapid re-pick restores chain-start goals and shows applying state', async () => {
    buildFixture();
    const stateInput = document.querySelector<HTMLInputElement>('input[name="CutLabStateJson"]')!;
    const initialGoals = { commanderByTurn: 4, engineByTurn: 5, representativeLineByTurn: 6 };
    stateInput.value = JSON.stringify({ goals: initialGoals, goalsCustomized: true, intent: { planProfile: { archetype: null, genericStrategies: [], commanderThemes: [] } } });
    const stax = document.querySelector<HTMLInputElement>('input[value="stax"]')!;
    const none = document.querySelector<HTMLInputElement>('input[name="PlanArchetype"][value=""]')!;
    let resolveFirst: (value: unknown) => void;
    const staxGoals = { commanderByTurn: 2, engineByTurn: 3, representativeLineByTurn: 6 };
    const staxPatch = { ...patch, cutLabStateJson: JSON.stringify({ goals: staxGoals, goalsCustomized: false, intent: { planProfile: { archetype: 'stax', genericStrategies: [], commanderThemes: [] } } }) };
    const nonePatch = { ...patch, cutLabStateJson: JSON.stringify({ goals: initialGoals, goalsCustomized: true, intent: { planProfile: { archetype: null, genericStrategies: [], commanderThemes: [] } } }) };
    fetchMock.mockImplementationOnce(() => new Promise(resolve => { resolveFirst = resolve; }))
      .mockResolvedValueOnce({ ok: true, json: async () => ({ patch: nonePatch, appliedStrategies: [], appliedThemes: [], appliedArchetype: null, appliedGoals: initialGoals, goalOutcome: 'Unchanged' }) });

    stax.checked = true; stax.dispatchEvent(new Event('change', { bubbles: true }));
    await Promise.resolve();
    const wasBusy = stax.disabled
      && stax.closest('label')!.querySelector('.cut-lab-plan-panel__row-name')!.textContent!.includes(' · Applying…');
    none.checked = true; none.dispatchEvent(new Event('change', { bubbles: true }));
    resolveFirst!({ ok: true, json: async () => ({ patch: staxPatch, appliedStrategies: [], appliedThemes: [], appliedArchetype: 'stax', appliedGoals: staxGoals, goalOutcome: 'Replaced' }) });
    await flush(); await flush();

    expect(wasBusy).toBe(true);
    expect(JSON.parse(stateInput.value).goals).toEqual(initialGoals);
    expect(document.querySelector<HTMLInputElement>('[data-cut-lab-goal="commander"]')!.value).toBe('4');
    expect(document.querySelector('[data-cut-lab-archetype-notice]')!.textContent).toBe('Archetype cleared. Manual strategies and goals are unchanged.');
    expect(stax.closest('label')!.textContent).not.toContain('Applying…');
    expect(JSON.parse(fetchMock.mock.calls[0][1].body).chainStartGoalsCustomized).toBe(true);
    expect(JSON.parse(fetchMock.mock.calls[1][1].body).chainStartGoals).toEqual(initialGoals);
    expect(JSON.parse(fetchMock.mock.calls[1][1].body).chainStartGoalsCustomized).toBe(true);
  });

  it.each([[5, true], [6, false]])('posts goal turn %s with the expected provenance', (turn, customized) => {
    buildFixture();
    const stateInput = document.querySelector<HTMLInputElement>('input[name="CutLabStateJson"]')!;
    stateInput.value = JSON.stringify({
      ...JSON.parse(stateJson),
      goals: { commanderByTurn: 2, engineByTurn: 3, representativeLineByTurn: 6 },
      goalsCustomized: false,
    });
    document.querySelector<HTMLInputElement>('[data-cut-lab-goal="commander"]')!.value = '2';
    document.querySelector<HTMLInputElement>('[data-cut-lab-goal="engine"]')!.value = '3';
    document.querySelector<HTMLInputElement>('[data-cut-lab-goal="representative-line"]')!.value = String(turn);
    const goalsForm = document.querySelector<HTMLFormElement>('[data-cut-lab-goals-form]')!;

    const mainSubmit = vi.fn();
    stateInput.form!.addEventListener('submit', mainSubmit);
    const submitted = goalsForm.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));

    expect(submitted).toBe(true);
    expect(mainSubmit).not.toHaveBeenCalled();
    const postedState = new FormData(goalsForm).get('CutLabStateJson') as string;
    expect(JSON.parse(postedState)).toMatchObject({
      goals: { commanderByTurn: 2, engineByTurn: 3, representativeLineByTurn: turn },
      goalsCustomized: customized,
    });
  });

  it.each([
    { turn: '5', savedCustomized: false, expectedCustomized: true },
    { turn: '6', savedCustomized: null, expectedCustomized: null },
    { turn: '6', savedCustomized: false, expectedCustomized: false },
  ])('serializes goal turn $turn with $expectedCustomized provenance on main-form submit', ({ turn, savedCustomized, expectedCustomized }) => {
    buildFixture();
    const stateInput = document.querySelector<HTMLInputElement>('input[name="CutLabStateJson"]')!;
    stateInput.value = JSON.stringify({ ...JSON.parse(stateJson), goalsCustomized: savedCustomized });
    const lineInput = document.querySelector<HTMLInputElement>('[data-cut-lab-goal="representative-line"]')!;
    lineInput.value = turn;

    stateInput.form!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));

    const serialized = JSON.parse(stateInput.value);
    expect(serialized).toMatchObject({
      goals: { commanderByTurn: 4, engineByTurn: 5, representativeLineByTurn: Number(turn) },
      goalsCustomized: expectedCustomized,
    });
  });

  it('Archetype timeout uses archetype failure copy', async () => {
    buildFixture();
    const turbo = document.querySelector<HTMLInputElement>('input[value="turbo-combo"]')!;
    fetchMock.mockRejectedValueOnce(new DOMException('Aborted', 'AbortError'));
    turbo.checked = true; turbo.dispatchEvent(new Event('change', { bubbles: true })); await flush();
    expect(document.querySelector('[data-cut-lab-decision-error]')!.textContent).toBe("Couldn't apply the archetype. Your previous choice is restored — try again.");
  });
  it('uses the applied archetype to set and clear the Plan checkmark', async () => {
    buildFixture(false, true);
    const tab = document.createElement('button');
    tab.dataset.cutLabStep = '2';
    document.body.append(tab);
    const stax = document.querySelector<HTMLInputElement>('input[value="stax"]')!;
    const none = document.querySelector<HTMLInputElement>('input[name="PlanArchetype"][value=""]')!;
    fetchMock.mockResolvedValueOnce(response('stax')).mockResolvedValueOnce(response(null));

    stax.click();
    await flush();
    expect(tab.classList.contains('is-complete')).toBe(true);

    none.click();
    await flush();
    expect(tab.classList.contains('is-complete')).toBe(false);
  });

  it('clears Plan progress when a different pick receives No archetype', async () => {
    const turbo = buildFixture();
    const tab = document.createElement('button');
    tab.dataset.cutLabStep = '2';
    tab.classList.add('is-complete');
    document.body.append(tab);
    fetchMock.mockResolvedValueOnce(response(null));

    turbo.click();
    await flush();

    expect(tab.classList.contains('is-complete')).toBe(false);
  });

  it('Archetype pick sets implied chip on preset strategy rows and None clears it', async () => {
    buildFixture();
    const stax = document.querySelector<HTMLInputElement>('input[value="stax"]')!;
    const none = document.querySelector<HTMLInputElement>('input[name="PlanArchetype"][value=""]')!;
    const strategy = document.querySelector<HTMLInputElement>('input[name="PlanStrategies"][value="stax"]')!;
    fetchMock.mockResolvedValueOnce(response('stax')).mockResolvedValueOnce(response(null));

    stax.checked = true; stax.dispatchEvent(new Event('change', { bubbles: true })); await flush();
    expect(strategy.closest('label')!.classList.contains('cut-lab-plan-panel__row--implied')).toBe(true);
    expect(strategy.closest('label')!.querySelector('.cut-lab-plan-panel__badge--implied')!.textContent).toBe('Included by Stax');
    expect(strategy.checked).toBe(false);

    none.checked = true; none.dispatchEvent(new Event('change', { bubbles: true })); await flush();
    expect(strategy.closest('label')!.classList.contains('cut-lab-plan-panel__row--implied')).toBe(false);
    expect(strategy.closest('label')!.querySelector('.cut-lab-plan-panel__badge--implied')).toBeNull();
  });

  it('does not mark a manually checked preset strategy as implied', async () => {
    buildFixture();
    const stax = document.querySelector<HTMLInputElement>('input[value="stax"]')!;
    const strategy = document.querySelector<HTMLInputElement>('input[name="PlanStrategies"][value="stax"]')!;
    strategy.checked = true;
    fetchMock.mockResolvedValueOnce({ ok: true, json: async () => ({ ...await response('stax', 'Unchanged').json(), appliedStrategies: ['stax'] }) });
    stax.dispatchEvent(new Event('change', { bubbles: true })); await flush();
    expect(strategy.closest('label')!.classList.contains('cut-lab-plan-panel__row--implied')).toBe(false);
  });

  it('hides Suggested for the selected suggestion and restores it after another pick', async () => {
    const turbo = buildFixture();
    const stax = document.querySelector<HTMLInputElement>('input[value="stax"]')!;
    const suggested = turbo.closest('label')!.querySelector<HTMLElement>('[data-cut-lab-archetype-badge="suggested"]')!;
    const choice = turbo.closest('label')!.querySelector<HTMLElement>('[data-cut-lab-archetype-badge="choice"]')!;
    fetchMock.mockResolvedValueOnce(response('turbo-combo')).mockResolvedValueOnce(response('stax'));
    turbo.checked = true; turbo.dispatchEvent(new Event('change', { bubbles: true })); await flush();
    expect(suggested.classList.contains('hidden')).toBe(true); expect(choice.classList.contains('hidden')).toBe(false);
    expect(turbo.closest('label')!.querySelector('[data-cut-lab-archetype-reason]')!.classList.contains('hidden')).toBe(true);
    stax.checked = true; stax.dispatchEvent(new Event('change', { bubbles: true })); await flush();
    expect(suggested.classList.contains('hidden')).toBe(false);
  });

  it('keeps Why suggested visible after a strategy response before an archetype pick', async () => {
    buildFixture();
    const strategy = document.querySelector<HTMLInputElement>('input[name="PlanStrategies"]')!;
    const reason = document.querySelector<HTMLElement>('[data-cut-lab-archetype-reason]')!;
    fetchMock.mockResolvedValueOnce(response('stax'));

    expect(reason.classList.contains('hidden')).toBe(false);
    strategy.checked = true; strategy.dispatchEvent(new Event('change', { bubbles: true })); await flush();
    expect(reason.classList.contains('hidden')).toBe(false);
  });

  it('keeps a server-hidden Why suggested hidden after a strategy response', async () => {
    buildFixture(true);
    const strategy = document.querySelector<HTMLInputElement>('input[name="PlanStrategies"]')!;
    const reason = document.querySelector<HTMLElement>('[data-cut-lab-archetype-reason]')!;
    fetchMock.mockResolvedValueOnce(response('stax'));

    expect(reason.classList.contains('hidden')).toBe(true);
    strategy.checked = true; strategy.dispatchEvent(new Event('change', { bubbles: true })); await flush();
    expect(reason.classList.contains('hidden')).toBe(true);
  });

  it('keeps Why suggested hidden after picks away and back', async () => {
    const turbo = buildFixture();
    const stax = document.querySelector<HTMLInputElement>('input[value="stax"]')!;
    const reason = turbo.closest('label')!.querySelector<HTMLElement>('[data-cut-lab-archetype-reason]')!;
    fetchMock.mockResolvedValueOnce(response('stax')).mockResolvedValueOnce(response('turbo-combo'));

    expect(reason.classList.contains('hidden')).toBe(false);
    stax.checked = true; stax.dispatchEvent(new Event('change', { bubbles: true })); await flush();
    expect(reason.classList.contains('hidden')).toBe(true);
    turbo.checked = true; turbo.dispatchEvent(new Event('change', { bubbles: true })); await flush();
    expect(reason.classList.contains('hidden')).toBe(true);
  });

  it('hides Why suggested after picking the suggested archetype first', async () => {
    const turbo = buildFixture();
    const reason = turbo.closest('label')!.querySelector<HTMLElement>('[data-cut-lab-archetype-reason]')!;
    fetchMock.mockResolvedValueOnce(response('turbo-combo'));

    expect(reason.classList.contains('hidden')).toBe(false);
    turbo.checked = true; turbo.dispatchEvent(new Event('change', { bubbles: true })); await flush();
    expect(reason.classList.contains('hidden')).toBe(true);
  });

  it('hides Why suggested immediately when an archetype pick begins', async () => {
    const turbo = buildFixture();
    const reason = turbo.closest('label')!.querySelector<HTMLElement>('[data-cut-lab-archetype-reason]')!;
    let resolveResponse: ((value: unknown) => void) | undefined;
    fetchMock.mockImplementationOnce(() => new Promise(resolve => { resolveResponse = resolve; }));

    turbo.checked = true; turbo.dispatchEvent(new Event('change', { bubbles: true }));

    expect(reason.classList.contains('hidden')).toBe(true);
    resolveResponse!(response('turbo-combo'));
    await flush();
  });

  it('keeps the archetype notice hidden for a strategy apply with no archetype before or after', async () => {
    buildFixture();
    const stateInput = document.querySelector<HTMLInputElement>('input[name="CutLabStateJson"]')!;
    stateInput.value = JSON.stringify({ intent: { planProfile: { archetype: null, genericStrategies: [], commanderThemes: [] } } });
    const none = document.querySelector<HTMLInputElement>('input[name="PlanArchetype"][value=""]')!;
    const strategy = document.querySelector<HTMLInputElement>('input[name="PlanStrategies"]')!;
    none.checked = true; strategy.checked = true;
    fetchMock.mockResolvedValueOnce(response(null));
    strategy.dispatchEvent(new Event('change', { bubbles: true })); await flush();
    const notice = document.querySelector<HTMLElement>('[data-cut-lab-archetype-notice]')!;
    expect(notice.classList.contains('hidden')).toBe(true); expect(notice.textContent).not.toContain('Archetype cleared');
  });

  it('keeps unsubmitted goal edits after a no-archetype strategy apply with unchanged goals', async () => {
    buildFixture();
    const stateInput = document.querySelector<HTMLInputElement>('input[name="CutLabStateJson"]')!;
    const goals = { commanderByTurn: 4, engineByTurn: 5, representativeLineByTurn: 6 };
    stateInput.value = JSON.stringify({ goals, intent: { planProfile: { archetype: null, genericStrategies: [], commanderThemes: [] } } });
    const commander = document.querySelector<HTMLInputElement>('[data-cut-lab-goal="commander"]')!;
    const strategy = document.querySelector<HTMLInputElement>('input[name="PlanStrategies"]')!;
    commander.value = '7';
    strategy.checked = true;
    fetchMock.mockResolvedValueOnce(response(null, 'Unchanged', goals));

    strategy.dispatchEvent(new Event('change', { bubbles: true })); await flush();

    expect(commander.value).toBe('7');
  });

  it('writes Stax defaults when picking Stax from None', async () => {
    buildFixture();
    const stateInput = document.querySelector<HTMLInputElement>('input[name="CutLabStateJson"]')!;
    const defaultGoals = { commanderByTurn: 2, engineByTurn: 3, representativeLineByTurn: 6 };
    stateInput.value = JSON.stringify({ goals: { commanderByTurn: 4, engineByTurn: 5, representativeLineByTurn: 6 }, intent: { planProfile: { archetype: null, genericStrategies: [], commanderThemes: [] } } });
    const stax = document.querySelector<HTMLInputElement>('input[value="stax"]')!;
    fetchMock.mockResolvedValueOnce(response('stax', 'Replaced', defaultGoals));

    stax.checked = true; stax.dispatchEvent(new Event('change', { bubbles: true })); await flush();

    expect(document.querySelector<HTMLInputElement>('[data-cut-lab-goal="commander"]')!.value).toBe('2');
  });

  it('posts planProfile.archetype and priorArchetype for a radio pick', async () => {
    const radio = buildFixture(); fetchMock.mockResolvedValueOnce(response('turbo-combo'));
    radio.checked = true; radio.dispatchEvent(new Event('change', { bubbles: true })); await flush();
    const request = JSON.parse(fetchMock.mock.calls[0][1].body);
    expect(JSON.parse(request.cutLabStateJson).intent.planProfile.archetype).toBe('turbo-combo');
    expect(request.priorArchetype).toBe('stax');
  });

  it('writes replaced goals and shows the replacement notice', async () => {
    const radio = buildFixture(); fetchMock.mockResolvedValueOnce(response('turbo-combo', 'Replaced', { commanderByTurn: 2, engineByTurn: 3, representativeLineByTurn: 6 }));
    radio.checked = true; radio.dispatchEvent(new Event('change', { bubbles: true })); await flush();
    expect(document.querySelector<HTMLInputElement>('[data-cut-lab-goal="commander"]')!.value).toBe('2');
    expect(document.querySelector('[data-cut-lab-archetype-notice]')!.textContent).toBe('Goals set to Turbo defaults: commander by T2, engine by T3, line by T6. Change them in Step 4.');
  });

  it('updates all goal row labels and hides probabilities for changed turns when archetype defaults apply', async () => {
    const radio = buildFixture();
    const table = document.createElement('table');
    document.body.append(table);
    const body = table.createTBody();
    const goals = [
      ['commander', 'Commander', 3, 3],
      ['engine', 'Engine', 2, 3],
      ['representative-line', 'Representative line', 4, 5],
    ] as const;
    for (const [key, name, priorTurn] of goals) {
      const row = body.insertRow();
      row.className = 'cutlab-goal-row';
      row.insertCell().innerHTML = `<strong data-cut-lab-goal-turn="${priorTurn}">${name} by turn ${priorTurn}</strong>`;
      row.insertCell().append(document.querySelector(`[data-cut-lab-goal="${key}"]`)!);
      row.insertCell().innerHTML = '<span data-cut-lab-goal-metric>2.0%</span>';
      row.insertCell().innerHTML = '<span data-cut-lab-goal-metric>vs 2.0% baseline</span>';
    }
    fetchMock.mockResolvedValueOnce(response('turbo-combo', 'Replaced', { commanderByTurn: 3, engineByTurn: 3, representativeLineByTurn: 5 }));

    radio.checked = true;
    radio.dispatchEvent(new Event('change', { bubbles: true }));
    await flush();

    for (const [index, [, name, priorTurn, nextTurn]] of goals.entries()) {
      const row = body.rows[index];
      expect(row.querySelector('strong')?.textContent).toBe(`${name} by turn ${nextTurn}`);
      for (const metric of row.querySelectorAll<HTMLElement>('[data-cut-lab-goal-metric]')) {
        expect(metric.hidden).toBe(priorTurn !== nextTurn);
      }
    }
  });

  it('updates the goal label and hides stale probabilities while the turn is edited', () => {
    buildFixture();
    const input = document.querySelector<HTMLInputElement>('[data-cut-lab-goal="commander"]')!;
    const table = document.body.appendChild(document.createElement('table'));
    const row = table.insertRow();
    row.className = 'cutlab-goal-row';
    row.insertCell().innerHTML = '<strong data-cut-lab-goal-turn="3">Commander by turn 3</strong>';
    row.insertCell().append(input);
    row.insertCell().innerHTML = '<span data-cut-lab-goal-metric>7.0%</span>';
    row.insertCell().innerHTML = '<span data-cut-lab-goal-metric>vs 7.0% baseline</span>';
    const metrics = Array.from(row.querySelectorAll<HTMLElement>('[data-cut-lab-goal-metric]'));

    input.value = '5';
    input.dispatchEvent(new Event('input', { bubbles: true }));
    expect(row.querySelector('strong')?.textContent).toBe('Commander by turn 5');
    expect(metrics.map(metric => metric.hidden)).toEqual([true, true]);

    input.value = '3';
    input.dispatchEvent(new Event('input', { bubbles: true }));
    expect(row.querySelector('strong')?.textContent).toBe('Commander by turn 3');
    expect(metrics.map(metric => metric.hidden)).toEqual([false, false]);
  });

  it('keeps custom goals and shows archetype defaults in the kept notice', async () => {
    const radio = buildFixture(); fetchMock.mockResolvedValueOnce(response('turbo-combo', 'Kept', { commanderByTurn: 9, engineByTurn: 9, representativeLineByTurn: 9 }, { commanderByTurn: 2, engineByTurn: 3, representativeLineByTurn: 6 }));
    radio.checked = true; radio.dispatchEvent(new Event('change', { bubbles: true })); await flush();
    expect(document.querySelector<HTMLInputElement>('[data-cut-lab-goal="commander"]')!.value).toBe('9');
    expect(document.querySelector('[data-cut-lab-archetype-notice]')!.textContent).toBe('Your custom goals were kept. Turbo defaults would be T2 / T3 / T6 — change them in Step 4.');
  });

  it('archetype Kept without archetype defaults shows the no-numbers notice', async () => {
    const radio = buildFixture(); fetchMock.mockResolvedValueOnce(response('turbo-combo', 'Kept', { commanderByTurn: 9, engineByTurn: 9, representativeLineByTurn: 9 }));

    radio.checked = true; radio.dispatchEvent(new Event('change', { bubbles: true })); await flush();

    expect(document.querySelector('[data-cut-lab-archetype-notice]')!.textContent).toBe('Your custom goals were kept. Change them in Step 4.');
  });

  it('archetype Replaced with a missing goal input still checks the radio and renders the notice', async () => {
    const radio = buildFixture();
    document.querySelector('[data-cut-lab-goal="engine"]')!.remove();
    fetchMock.mockResolvedValueOnce(response('turbo-combo', 'Replaced', { commanderByTurn: 2, engineByTurn: 3, representativeLineByTurn: 6 }));

    radio.checked = true; radio.dispatchEvent(new Event('change', { bubbles: true })); await flush();

    expect(radio.checked).toBe(true);
    expect(document.querySelector('[data-cut-lab-archetype-notice]')!.textContent).toBe('Goals set to Turbo defaults: commander by T2, engine by T3, line by T6. Change them in Step 4.');
  });

  it('reverts the radio and shows an error after a failed response', async () => {
    const radio = buildFixture(); fetchMock.mockResolvedValueOnce({ ok: false, text: async () => 'Profile failed' });
    radio.checked = true; radio.dispatchEvent(new Event('change', { bubbles: true })); await flush();
    expect(document.querySelector<HTMLInputElement>('input[value="stax"]')!.checked).toBe(true);
    expect(document.querySelector('[data-cut-lab-decision-error]')!.textContent).toBe("Couldn't apply the archetype. Your previous choice is restored — try again.");
  });

  it('restores the last persisted archetype and goals when its queued pick fails', async () => {
    const radio = buildFixture(); let resolveFirst: ((value: unknown) => void) | undefined;
    const stax = document.querySelector<HTMLInputElement>('input[value="stax"]')!;
    fetchMock.mockImplementationOnce(() => new Promise(resolve => { resolveFirst = resolve; })).mockResolvedValueOnce({ ok: false, text: async () => 'Profile failed' });
    stax.checked = true; stax.dispatchEvent(new Event('change', { bubbles: true })); radio.checked = true; radio.dispatchEvent(new Event('change', { bubbles: true })); resolveFirst!(response('stax', 'Replaced', { commanderByTurn: 2, engineByTurn: 3, representativeLineByTurn: 6 })); await flush(); await flush();
    expect(stax.checked).toBe(true); expect(fetchMock).toHaveBeenCalledTimes(2);
    expect(document.querySelector('[data-cut-lab-decision-error]')!.textContent).toBe("Couldn't apply the archetype. Your previous choice is restored — try again.");
    expect(document.querySelector<HTMLInputElement>('[data-cut-lab-goal="commander"]')!.value).toBe('2');
    expect(document.querySelector<HTMLInputElement>('[data-cut-lab-goal="engine"]')!.value).toBe('3');
    expect(document.querySelector<HTMLInputElement>('[data-cut-lab-goal="representative-line"]')!.value).toBe('6');
    expect(document.querySelector('[data-cut-lab-archetype-notice]')!.textContent).toBe('Goals set to Stax defaults: commander by T2, engine by T3, line by T6. Change them in Step 4.');
  });

  it('keeps an unsubmitted goal edit when a queued chain leaves persisted goals unchanged', async () => {
    const radio = buildFixture();
    const none = document.querySelector<HTMLInputElement>('input[value=""]')!;
    const commander = document.querySelector<HTMLInputElement>('[data-cut-lab-goal="commander"]')!;
    commander.value = '9';
    fetchMock.mockResolvedValueOnce(response(null, 'Kept', { commanderByTurn: 4, engineByTurn: 5, representativeLineByTurn: 6 }))
      .mockResolvedValueOnce(response('stax', 'Kept', { commanderByTurn: 4, engineByTurn: 5, representativeLineByTurn: 6 }));

    none.checked = true; none.dispatchEvent(new Event('change', { bubbles: true }));
    radio.checked = true; radio.dispatchEvent(new Event('change', { bubbles: true })); await flush(); await flush();

    expect(fetchMock).toHaveBeenCalledTimes(2);
    expect(commander.value).toBe('9');
  });

  it('keeps the final queued pick busy and announces its net replacement', async () => {
    buildFixture();
    const stateInput = document.querySelector<HTMLInputElement>('input[name="CutLabStateJson"]')!;
    const none = document.querySelector<HTMLInputElement>('input[value=""]')!;
    const stax = document.querySelector<HTMLInputElement>('input[value="stax"]')!;
    const turbo = document.querySelector<HTMLInputElement>('input[value="turbo-combo"]')!;
    let resolveFirst: ((value: unknown) => void) | undefined;
    let resolveFinal: ((value: unknown) => void) | undefined;
    stateInput.value = JSON.stringify({ intent: { planProfile: { archetype: null, genericStrategies: [], commanderThemes: [] } }, goals: { commanderByTurn: 4, engineByTurn: 5, representativeLineByTurn: 6 } });
    none.checked = true;
    fetchMock.mockImplementationOnce(() => new Promise(resolve => { resolveFirst = resolve; })).mockImplementationOnce(() => new Promise(resolve => { resolveFinal = resolve; }));

    stax.checked = true; stax.dispatchEvent(new Event('change', { bubbles: true }));
    turbo.checked = true; turbo.dispatchEvent(new Event('change', { bubbles: true }));
    stax.checked = true; stax.dispatchEvent(new Event('change', { bubbles: true }));
    resolveFirst!(response('stax', 'Replaced', { commanderByTurn: 2, engineByTurn: 3, representativeLineByTurn: 6 })); await flush();

    expect(stax.closest('label')!.textContent).toContain('Applying…');
    expect(JSON.parse(fetchMock.mock.calls[1][1].body).chainStartArchetype).toBeNull();
    resolveFinal!(response('stax', 'Replaced', { commanderByTurn: 2, engineByTurn: 3, representativeLineByTurn: 6 })); await flush();
    expect(document.querySelector('[data-cut-lab-archetype-notice]')!.textContent).toBe('Goals set to Stax defaults: commander by T2, engine by T3, line by T6. Change them in Step 4.');
  });

  it('posts and applies a queued second pick when the first fails', async () => {
    const radio = buildFixture(); fetchMock.mockResolvedValueOnce({ ok: false, text: async () => 'Profile failed' }).mockResolvedValueOnce(response('stax'));
    radio.checked = true; radio.dispatchEvent(new Event('change', { bubbles: true })); document.querySelector<HTMLInputElement>('input[value="stax"]')!.checked = true; document.querySelector<HTMLInputElement>('input[value="stax"]')!.dispatchEvent(new Event('change', { bubbles: true })); await flush(); await flush();
    expect(fetchMock).toHaveBeenCalledTimes(2); expect(document.querySelector<HTMLInputElement>('input[value="stax"]')!.checked).toBe(true);
  });

  it('keeps the prior notice while an intermediate queued archetype response succeeds', async () => {
    const turbo = buildFixture();
    const none = document.querySelector<HTMLInputElement>('input[value=""]')!;
    const stax = document.querySelector<HTMLInputElement>('input[value="stax"]')!;
    let resolveStax: ((value: any) => void) | undefined;
    let resolveNone: ((value: any) => void) | undefined;
    fetchMock.mockResolvedValueOnce(response(null)).mockImplementationOnce(() => new Promise(resolve => { resolveStax = resolve; })).mockImplementationOnce(() => new Promise(resolve => { resolveNone = resolve; }));

    none.checked = true; none.dispatchEvent(new Event('change', { bubbles: true })); await flush();
    stax.checked = true; stax.dispatchEvent(new Event('change', { bubbles: true }));
    none.checked = true; none.dispatchEvent(new Event('change', { bubbles: true }));
    resolveStax!(response('stax', 'Replaced', { commanderByTurn: 2, engineByTurn: 3, representativeLineByTurn: 6 })); await flush();

    expect(none.checked).toBe(true);
    expect(document.querySelector('[data-cut-lab-archetype-notice]')!.textContent).not.toBe('Goals set to Stax defaults: commander by T2, engine by T3, line by T6. Change them in Step 4.');
    expect(document.querySelector<HTMLInputElement>('[data-cut-lab-goal="commander"]')!.value).toBe('2');
    resolveNone!(response(null)); await flush();
    expect(document.querySelector('[data-cut-lab-archetype-notice]')!.textContent).toBe('Archetype cleared. Manual strategies and goals are unchanged.');
  });

  it('announces the deferred net change when a queued pick rejects', async () => {
    const radio = buildFixture();
    const none = document.querySelector<HTMLInputElement>('input[value=""]')!;
    const stax = document.querySelector<HTMLInputElement>('input[value="stax"]')!;
    let resolveStax: ((value: unknown) => void) | undefined;
    fetchMock.mockImplementationOnce(() => new Promise(resolve => { resolveStax = resolve; })).mockRejectedValueOnce(new Error('Network failed'));

    none.checked = true; none.dispatchEvent(new Event('change', { bubbles: true }));
    stax.checked = true; stax.dispatchEvent(new Event('change', { bubbles: true }));
    radio.checked = true; radio.dispatchEvent(new Event('change', { bubbles: true }));
    resolveStax!(response('stax', 'Replaced', { commanderByTurn: 2, engineByTurn: 3, representativeLineByTurn: 6 })); await flush(); await flush();

    expect(document.querySelector('[data-cut-lab-archetype-notice]')!.textContent).toBe('Goals set to Stax defaults: commander by T2, engine by T3, line by T6. Change them in Step 4.');
  });

  it('does not reuse a prior chain deferred notice after that chain ends', async () => {
    buildFixture();
    const none = document.querySelector<HTMLInputElement>('input[value=""]')!;
    const stax = document.querySelector<HTMLInputElement>('input[value="stax"]')!;
    const turbo = document.querySelector<HTMLInputElement>('input[value="turbo-combo"]')!;
    let resolveStax: ((value: unknown) => void) | undefined;
    let resolveTurbo: ((value: unknown) => void) | undefined;
    fetchMock.mockImplementationOnce(() => new Promise(resolve => { resolveStax = resolve; })).mockImplementationOnce(() => new Promise(resolve => { resolveTurbo = resolve; })).mockResolvedValueOnce({ ok: false, text: async () => 'Profile failed' });

    none.checked = true; none.dispatchEvent(new Event('change', { bubbles: true }));
    stax.checked = true; stax.dispatchEvent(new Event('change', { bubbles: true }));
    turbo.checked = true; turbo.dispatchEvent(new Event('change', { bubbles: true }));
    resolveStax!(response('stax', 'Replaced', { commanderByTurn: 2, engineByTurn: 3, representativeLineByTurn: 6 })); await flush();
    resolveTurbo!(response('turbo-combo', 'Replaced', { commanderByTurn: 2, engineByTurn: 3, representativeLineByTurn: 6 })); await flush();
    none.checked = true; none.dispatchEvent(new Event('change', { bubbles: true })); await flush();

    expect(document.querySelector('[data-cut-lab-archetype-notice]')!.textContent).toBe('Goals set to Turbo defaults: commander by T2, engine by T3, line by T6. Change them in Step 4.');
  });

});


it('ServerPatch_RefreshesFloorAndChipLockState', async () => {
  buildFixture();
  document.querySelector('form')!.insertAdjacentHTML('beforeend', `
    <button type="button" data-cut-lab-lock-role="ramp" aria-pressed="false">Lock all ramp</button>
    <button type="button" data-cut-lab-floor-lock-role="ramp" data-cut-lab-floor-lock-label="Ramp" aria-pressed="false">Lock all</button>
    <table><tbody><tr data-cut-lab-card="Sol Ring" data-cut-lab-role="ramp"><td><input type="checkbox" data-cut-lab-lock-card="Sol Ring" checked /></td></tr></tbody></table>`);
  fetchMock.mockResolvedValueOnce(response('turbo-combo'));
  const turbo = document.querySelector<HTMLInputElement>('input[value="turbo-combo"]')!;
  turbo.checked = true;
  turbo.dispatchEvent(new Event('change', { bubbles: true }));
  await flush();
  expect(fetchMock).toHaveBeenCalled();
  expect(document.querySelector('[data-cut-lab-lock-role="ramp"]')?.getAttribute('aria-pressed')).toBe('true');
  const floor = document.querySelector('[data-cut-lab-floor-lock-role="ramp"]')!;
  expect(floor.textContent).toBe('Unlock all');
  expect(floor.getAttribute('aria-pressed')).toBe('true');
  expect(floor.getAttribute('aria-label')).toBe('Unlock all Ramp from Role floors');
});
