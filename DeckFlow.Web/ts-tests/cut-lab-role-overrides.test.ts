import { afterEach, beforeAll, describe, expect, it, vi } from 'vitest';

import '../wwwroot/ts/cut-lab';

let fetchMock: any;

interface CutLabUiPatch {
  cutLabStateJson: string;
  currentCount: number;
  cardsRemaining: number;
  canBuildExport: boolean;
  nextProposal: {
    isTerminal: boolean;
    isAtTarget: boolean;
    isNothingToCut: boolean;
    cardName: string;
    roundKey: string;
    roundLabel: string;
    roundBannerBody: string;
    findingSummary: string;
    findingCount: number;
    findingChips: string[];
  } | null;
  proposalDeltas: null;
  floorWarnings: Array<unknown>;
  cutsMade: Array<unknown>;
  structuralFindings: Array<unknown>;
  comboDataAvailable: boolean;
  categoryDataAvailable: boolean;
  whatifCardOutOptions: string[];
  whatifCardInOptions: string[];
  quantityTuners: Array<{
    cardName: string;
    currentQuantity: number;
    legalMax: number;
    removeDisabled: boolean;
    addDisabled: boolean;
    isLockedOrCommander: boolean;
    isVisible: boolean;
    roleLabel: string;
    isLegalMultiple: boolean;
    isAddedBasic: boolean;
  }>;
  addableBasics: string[];
}

beforeAll(() => {
  fetchMock = vi.fn();
  vi.stubGlobal('fetch', fetchMock);
});

afterEach(() => {
  // Why: a prototype-key regression writes role fields onto the global Object; undo it so one failure cannot leak into later tests.
  delete (Object as any).roles;
  delete (Object as any).roleKeys;
  delete (Object as any).roleEdited;
  document.body.innerHTML = '';
  fetchMock.mockReset();
});

const flushAdjustSubmit = async (): Promise<void> => {
  await Promise.resolve();
  await Promise.resolve();
  await new Promise(resolve => window.setTimeout(resolve, 0));
};

const buildStateJson = (islandQuantity: number, adjustmentDelta = 0): string => JSON.stringify({
  commander: 'Commander',
  pool: [
    { name: 'Commander', quantity: 1, typeLine: 'Legendary Creature', isCommander: true, isLocked: true, packageId: null },
    { name: 'Island', quantity: islandQuantity, typeLine: 'Basic Land — Island', isCommander: false, isLocked: false, packageId: null },
  ],
  packages: [],
  decisions: [],
  quantityAdjustments: adjustmentDelta === 0 ? [] : [{ name: 'Island', delta: adjustmentDelta, isAddedBasic: false }],
  baselineSnapshot: { metrics: [] },
  roleFloors: [],
  goals: {
    commanderByTurn: 3,
    engineByTurn: 2,
    representativeLineByTurn: 4,
  },
  intent: {
    primaryPlan: 'Hit exactly 100.',
    secondaryPlan: null,
    bracket: 3,
    playExperience: 'Focused',
    includeSideboard: false,
    includeMaybeboard: false,
  },
});

const buildPatch = (
  stateJson: string,
  overrides: Partial<CutLabUiPatch> = {},
): CutLabUiPatch => ({
  cutLabStateJson: stateJson,
  currentCount: 99,
  cardsRemaining: 0,
  canBuildExport: false,
  nextProposal: {
    isTerminal: false,
    isAtTarget: false,
    isNothingToCut: false,
    cardName: 'Island',
    roundKey: 'round-1',
    roundLabel: 'Round 1',
    roundBannerBody: 'Keep tuning basics.',
    findingSummary: "No structural finding flags this card — it's a preference call.",
    findingCount: 0,
    findingChips: [],
  },
  proposalDeltas: null,
  floorWarnings: [],
  cutsMade: [],
  structuralFindings: [],
  comboDataAvailable: true,
  categoryDataAvailable: true,
  whatifCardOutOptions: [],
  whatifCardInOptions: [],
  quantityTuners: [
    {
      cardName: 'Island',
      currentQuantity: 98,
      legalMax: 150,
      removeDisabled: false,
      addDisabled: false,
      isLockedOrCommander: false,
      isVisible: true,
      roleLabel: 'Lands',
      isLegalMultiple: true,
      isAddedBasic: false,
    },
  ],
  addableBasics: ['Plains', 'Swamp'],
  ...overrides,
});

const buildFixture = (options: { includePlainsRow?: boolean; addableBasics?: string[]; stateWriters?: boolean } = {}): void => {
  const stateJson = buildStateJson(98);
  const addableBasics = options.addableBasics ?? ['Plains', 'Swamp'];
  const addBasicFormMarkup = addableBasics.length > 0
    ? `
      <form method="post" action="/cut-lab/adjust" data-cut-lab-adjust-form class="toolbar cutlab-tuner__add-basic">
        <input type="hidden" name="__RequestVerificationToken" value="token-123" />
        <input type="hidden" name="CutLabStateJson" value='${stateJson}' />
        <input type="hidden" name="Delta" value="1" />
        <input type="hidden" name="IsAddedBasic" value="true" />
        <label for="cut-lab-add-basic-select">Add a basic land</label>
        <select id="cut-lab-add-basic-select" name="CardName" data-cut-lab-add-basic-select required>
          <option value="" selected disabled>Choose a basic…</option>
          ${addableBasics.map(cardName => `<option value="${cardName}">${cardName}</option>`).join('')}
        </select>
        <button type="submit" class="run-button" data-cut-lab-adjust data-cut-lab-add-basic data-cut-lab-delta="1" data-cut-lab-added-basic="true">Add basic land</button>
      </form>`
    : '<p class="cutlab-floor-source-default">All basic land types are already in your working list. Use the steppers above to add more copies.</p>';
  const plainsRowMarkup = options.includePlainsRow
    ? `
        <tr data-cut-lab-tuner-row="Plains" data-cut-lab-quantity="1" data-cut-lab-legal-max="150">
          <td data-label="Card"><strong>Plains</strong><span class="kb-chip cutlab-tuner-badge--added">Added</span></td>
          <td data-label="Role">Lands</td>
          <td data-label="Quantity">
            <div class="cutlab-stepper">
              <form method="post" action="/cut-lab/adjust" data-cut-lab-adjust-form>
                <input type="hidden" name="__RequestVerificationToken" value="token-123" />
                <input type="hidden" name="CutLabStateJson" value='${stateJson}' />
                <input type="hidden" name="CardName" value="Plains" />
                <input type="hidden" name="Delta" value="-1" />
                <input type="hidden" name="IsAddedBasic" value="true" />
                <button type="submit" class="cutlab-stepper-btn" data-cut-lab-adjust data-cut-lab-card="Plains" data-cut-lab-delta="-1">−</button>
              </form>
              <span class="cutlab-stepper__count tabular" data-cut-lab-quantity-value>1</span>
              <form method="post" action="/cut-lab/adjust" data-cut-lab-adjust-form>
                <input type="hidden" name="__RequestVerificationToken" value="token-123" />
                <input type="hidden" name="CutLabStateJson" value='${stateJson}' />
                <input type="hidden" name="CardName" value="Plains" />
                <input type="hidden" name="Delta" value="1" />
                <input type="hidden" name="IsAddedBasic" value="true" />
                <button type="submit" class="cutlab-stepper-btn" data-cut-lab-adjust data-cut-lab-card="Plains" data-cut-lab-delta="1">+</button>
              </form>
            </div>
          </td>
        </tr>`
    : '';

  document.body.innerHTML = `
    <div class="error-banner hidden" role="alert"></div>
    <form data-cache-key="cut-lab">
      <input type="hidden" name="CutLabStateJson" value='${stateJson}' />
      <input type="radio" name="Bracket" value="3" checked />
      <input type="radio" name="PlayExperience" value="Focused" checked />
      <table>
        <tbody>
          <tr data-cut-lab-card="Commander" data-cut-lab-quantity="1" data-cut-lab-type-line="Legendary Creature" data-cut-lab-role="draw" data-cut-lab-commander="true">
            <td data-label="Select"><input type="checkbox" data-cut-lab-lock-card="Commander" checked disabled /></td>
            <td data-label="Card"><strong>1 × Commander</strong></td>
            <td data-label="Package assignment"><select data-cut-lab-package-card="Commander"><option value="">Unlocked pool</option></select></td>
          </tr>
        </tbody>
      </table>
    </form>
    <form id="cut-lab-export-form">
      <input type="hidden" name="CutLabStateJson" value='${stateJson}' />
      <button type="submit" class="run-button" disabled>Build export</button>
    </form>
    <section class="result-panel">
      <div class="cutlab-sticky-bar">
        <span data-cut-lab-sticky-locked>1 locked</span>
        <span data-cut-lab-sticky-current>99/100 cards</span>
        <span data-cut-lab-sticky-round>Round 1</span>
        <span data-cut-lab-sticky-remaining>1 to cut</span>
        <span data-cut-lab-sticky-accepted>0 cuts so far</span>
      </div>
      <button type="button" id="cut-lab-step-tab-5" class="prompt-step-tab" aria-disabled="true">Export</button>
    </section>
    <section class="result-panel">
      <div class="cutlab-round-banner">
        <p>Keep tuning basics.</p>
      </div>
      <div class="cutlab-proposal" data-cut-lab-card="Island" data-cut-lab-round="round-1">
        <p class="cutlab-proposal__heading">Proposed cut: Island</p>
        <form method="post">
          <input type="hidden" name="__RequestVerificationToken" value="token-123" />
          <input type="hidden" name="CutLabStateJson" value='${stateJson}' />
          <input type="hidden" name="CardName" value="Island" />
          <input type="hidden" name="Decision" value="accept" />
          <button type="submit" data-cut-lab-decision-submit>Accept</button>
        </form>
        <div class="cutlab-proposal__evidence">
          <p>Flagged by 1 findings:</p>
          <div class="kb-chip-area__chips">
            <span class="kb-chip">Mana</span>
          </div>
        </div>
      </div>
    </section>
    <section class="result-panel" data-cut-lab-structural-findings>
      <div class="panel-heading">
        <div data-cut-lab-findings-count-slot>
          <span class="cutlab-findings-count">1 structural finding</span>
        </div>
      </div>
      <div data-cut-lab-structural-findings-body>
        <div class="cutlab-finding">
          <p class="cutlab-finding__heading">Weak floor cases</p>
          <div class="cutlab-finding__item">
            <p class="cutlab-finding__lead">Existing structural issue.</p>
          </div>
        </div>
      </div>
      <p data-cut-lab-degradation="combo" class="hidden"></p>
      <p data-cut-lab-degradation="category" class="hidden"></p>
    </section>
    <section class="result-panel" data-cut-lab-cuts-made-section="true">
      <details class="cutlab-cuts-made" open>
        <summary>1 card</summary>
        <div class="cutlab-cuts-made__row">
          <span>Old Cut</span>
          <span class="prompt-size-note">cut in Round 1</span>
        </div>
      </details>
    </section>
    <section class="result-panel nested-panel cutlab-tuner">
      <div class="history-timeline__wrap">
        <table>
          <tbody>
            <tr data-cut-lab-tuner-row="Island" data-cut-lab-quantity="98" data-cut-lab-legal-max="150">
              <td data-label="Card"><strong>Island</strong></td>
              <td data-label="Role">Lands</td>
              <td data-label="Quantity">
                <div class="cutlab-stepper">
                  <form method="post" action="/cut-lab/adjust" data-cut-lab-adjust-form>
                    <input type="hidden" name="__RequestVerificationToken" value="token-123" />
                    <input type="hidden" name="CutLabStateJson" value='${stateJson}' />
                    <input type="hidden" name="CardName" value="Island" />
                    <input type="hidden" name="Delta" value="-1" />
                    <input type="hidden" name="IsAddedBasic" value="false" />
                    <button type="submit" class="cutlab-stepper-btn" data-cut-lab-adjust data-cut-lab-card="Island" data-cut-lab-delta="-1">−</button>
                  </form>
                  <span class="cutlab-stepper__count tabular" data-cut-lab-quantity-value>98</span>
                  <form method="post" action="/cut-lab/adjust" data-cut-lab-adjust-form>
                    <input type="hidden" name="__RequestVerificationToken" value="token-123" />
                    <input type="hidden" name="CutLabStateJson" value='${stateJson}' />
                    <input type="hidden" name="CardName" value="Island" />
                    <input type="hidden" name="Delta" value="1" />
                    <input type="hidden" name="IsAddedBasic" value="false" />
                    <button type="submit" class="cutlab-stepper-btn" data-cut-lab-adjust data-cut-lab-card="Island" data-cut-lab-delta="1">+</button>
                  </form>
                </div>
              </td>
            </tr>
            ${plainsRowMarkup}
          </tbody>
        </table>
      </div>
      ${addBasicFormMarkup}
    </section>
  `;

  if (options.stateWriters) {
    document.body.insertAdjacentHTML('beforeend', '<table><tbody><tr data-cut-lab-card="Test Writer" data-cut-lab-quantity="1"><td><select data-cut-lab-package-card><option value="">None</option><option value="test">Test</option></select></td></tr></tbody></table>');
    document.body.insertAdjacentHTML('beforeend', '<table><tbody><tr data-cut-lab-floor-row="draw"><td><input data-cut-lab-floor type="number" value="0" /></td></tr></tbody></table>');
  }
  document.dispatchEvent(new Event('DOMContentLoaded'));
};


const overrides = [{ name: 'Relentless Rats', added: ['draw'] }];
const api = (): any => (window as any).DeckFlowCutLab;
const editor = (ratTagRoleKeys?: string, ratRoleKeys = 'draw'): void => {
  const roleOptions: Array<[string, string]> = [['ramp', 'Ramp'], ['draw', 'Card draw'], ['other', 'Other'], ['interaction-targeted', 'Targeted removal'], ['interaction-mass', 'Mass interaction']];
  Object.defineProperty(HTMLDialogElement.prototype, 'showModal', { configurable: true, value: function (this: HTMLDialogElement) { this.setAttribute('open', ''); } });
  document.body.insertAdjacentHTML('beforeend', `
    <button data-cutlab-card-open="Plains">Plains</button>
    <button data-cutlab-card-open="Relentless Rats">Rats</button>
    <button data-cutlab-card-open="Commander">Commander</button>
    <button data-cutlab-card-open="Unknown">Unknown</button>
    <button data-cutlab-card-open="Plains" data-cutlab-card-view-only="true">View only</button>
    <script id="cutlab-card-text-data" type="application/json">${JSON.stringify({
      Plains: { roleEditable: 'true', roleLand: 'true', roles: 'Lands', roleKeys: 'lands' },
      'Relentless Rats': { roleEditable: 'true', roleEdited: 'true', roles: '<b>Card draw</b>', roleKeys: ratRoleKeys, tagRoleKeys: ratTagRoleKeys },
      Untouched: { roles: 'Card draw', roleKeys: 'draw', tagRoleKeys: ratTagRoleKeys },
      Commander: { oracleText: 'Commander', roleKeys: 'draw' },
    })}</script>
    <dialog id="cutlab-card-modal"><h2 id="cutlab-card-modal-title"></h2>
      <p data-cutlab-modal-oracle></p>
      <script type="application/json" data-cut-lab-role-options>${JSON.stringify(roleOptions)}</script><script type="application/json" data-cut-lab-role-labels>{"lands":"Lands","draw":"Card draw","ramp":"Ramp","other":"Other","interaction-targeted":"Targeted removal","interaction-mass":"Mass interaction"}</script><div data-cut-lab-role-block hidden><ul role="list" data-cut-lab-role-chips></ul>
        <form data-cut-lab-role-override-form><input name="CutLabStateJson" />
          <input type="hidden" name="originStep" data-cut-lab-role-origin-step /><input name="CardName" data-cut-lab-role-override-card />
          <div data-cut-lab-role-suggestions></div>
          <button data-cut-lab-role-reset hidden>Reset card roles</button>
        </form>
      </div>
    </dialog>`);
};
const openRoleCard = (name: string, viewOnly = false): void => {
  document.querySelector<HTMLButtonElement>(`[data-cutlab-card-open="${name}"]${viewOnly ? '[data-cutlab-card-view-only]' : ':not([data-cutlab-card-view-only])'}`)!.click();
};
const roleText = (name: string): string => document.querySelector(`[data-cut-lab-tuner-row="${name}"] td[data-label="Role"]`)?.textContent?.trim() ?? '';
const setupTuners = (includePlains: boolean): void => {
  buildFixture({ includePlainsRow: includePlains, addableBasics: ['Plains'] });
  const body = document.querySelector('[data-cut-lab-tuner-row="Island"]')!.parentElement!;
  body.querySelector('[data-cut-lab-tuner-row="Island"]')!.remove();
  body.insertAdjacentHTML('beforeend', `<tr data-cut-lab-tuner-row="Relentless Rats"><td data-label="Role">Card draw · Payoffs</td></tr><tr data-cut-lab-tuner-row="Persistent Petitioners"><td data-label="Role">Engines</td></tr>`);
  if (includePlains) body.querySelector('[data-cut-lab-tuner-row="Plains"] td[data-label="Role"]')!.textContent = 'Lands · Card draw';
};
const adjust = async (newBasic: boolean, patchOverrides: Partial<CutLabUiPatch> = {}): Promise<void> => {
  const rows = ['Relentless Rats', 'Persistent Petitioners', 'Plains'].map(cardName => ({
    cardName, currentQuantity: 2, legalMax: 150, removeDisabled: false, addDisabled: false,
    isLockedOrCommander: false, isVisible: true, isLegalMultiple: true,
    isAddedBasic: newBasic && cardName === 'Plains', roleLabel: cardName === 'Plains' ? (newBasic ? 'Lands' : 'Lands · Card draw') : '',
  }));
  fetchMock.mockResolvedValue({ ok: true, json: async () => ({ patch: buildPatch(buildStateJson(98), { quantityTuners: rows, ...patchOverrides }) }) });
  const button = document.querySelector<HTMLButtonElement>(newBasic ? '[data-cut-lab-add-basic]' : '[data-cut-lab-tuner-row="Plains"] [data-cut-lab-delta="1"]')!;
  if (newBasic) document.querySelector<HTMLSelectElement>('[data-cut-lab-add-basic-select]')!.value = 'Plains';
  button.closest('form')!.dispatchEvent(new SubmitEvent('submit', { bubbles: true, cancelable: true, submitter: button }));
  await flushAdjustSubmit();
  expect(fetchMock).toHaveBeenCalledTimes(1);
};

describe('role overrides', () => {
  const suggestedRoles = (): Array<string | undefined> => Array.from(document.querySelectorAll<HTMLButtonElement>('[data-cut-lab-role-suggest]'), button => button.dataset.cutLabRoleSuggest);

  it.each([
    [1, 'Review pool', 'Process'],
    [2, 'Plan and lock', 'Plan'],
    [3, 'Cut', 'Decide'],
    [4, 'Check goals', 'Goals'],
    [5, 'Export', 'Export'],
  ])('records the wire origin for step %i (%s) on every open', (step, label, origin) => {
    buildFixture(); editor();
    const tab = document.createElement('button');
    tab.setAttribute('role', 'tab');
    tab.setAttribute('data-cut-lab-step', String(step));
    tab.setAttribute('aria-selected', 'true');
    tab.setAttribute('aria-label', label);
    document.body.append(tab);
    openRoleCard('Plains');
    expect(document.querySelector<HTMLInputElement>('[data-cut-lab-role-origin-step]')?.value).toBe(origin);
    tab.setAttribute('data-cut-lab-step', '3');
    tab.setAttribute('aria-label', 'Cut');
    openRoleCard('Plains');
    expect(document.querySelector<HTMLInputElement>('[data-cut-lab-role-origin-step]')?.value).toBe('Decide');
  });
  it('collapses More and clears previous-card feedback when opening another card', () => {
    buildFixture(); editor(); openRoleCard('Relentless Rats');
    const block = document.querySelector('[data-cut-lab-role-block]')!;
    block.insertAdjacentHTML('afterbegin', '<p data-cut-lab-role-status role="status">Roles updated.</p>');
    document.querySelector<HTMLButtonElement>('[data-cut-lab-role-more]')!.click();
    expect(suggestedRoles()).toHaveLength(4);
    openRoleCard('Plains');
    expect(suggestedRoles()).toHaveLength(3);
    expect(document.querySelector('[data-cut-lab-role-more]')!.getAttribute('aria-expanded')).toBe('false');
    expect(block.querySelector('[data-cut-lab-role-status]')!.textContent).toBe('');
  });
  it('offers only missing roles and never Ramp for a land', () => {
    buildFixture(); editor();
    openRoleCard('Plains');
    document.querySelector<HTMLButtonElement>('[data-cut-lab-role-more]')!.click();
    expect(suggestedRoles()).toEqual(['draw', 'other', 'interaction-targeted', 'interaction-mass']);
    openRoleCard('Relentless Rats');
    document.querySelector<HTMLButtonElement>('[data-cut-lab-role-more]')!.click();
    expect(suggestedRoles()).toEqual(['ramp', 'other', 'interaction-targeted', 'interaction-mass']);
  });
  it('renders at most three suggested roles from filtered options and has no select', () => {
    buildFixture();
    editor();
    openRoleCard('Relentless Rats');
    const suggestions = Array.from(document.querySelectorAll<HTMLButtonElement>('[data-cut-lab-role-suggest]'));
    expect(suggestions.map(button => button.dataset.cutLabRoleSuggest)).toEqual(['ramp', 'other', 'interaction-targeted']);
    expect(document.querySelector('#cutlab-card-modal select')).toBeNull();
  });
  it('renders More only above three options and expands the pills in place', () => {
    buildFixture();
    editor();
    const data = document.querySelector('#cutlab-card-text-data')!;
    const entries = JSON.parse(data.textContent!);
    entries.Plains.roleKeys = 'lands draw';
    data.textContent = JSON.stringify(entries);
    openRoleCard('Relentless Rats');
    const more = document.querySelector<HTMLButtonElement>('[data-cut-lab-role-more]')!;
    expect(more).not.toBeNull();
    expect(more.getAttribute('aria-expanded')).toBe('false');
    more.click();
    expect(suggestedRoles()).toHaveLength(4);
    const expanded = document.querySelector<HTMLButtonElement>('[data-cut-lab-role-more]')!;
    expect(expanded.getAttribute('aria-expanded')).toBe('true');
    expect(expanded.textContent).toBe('Show fewer');
    expanded.click();
    expect(suggestedRoles()).toHaveLength(3);
    openRoleCard('Plains');
    expect(document.querySelector('[data-cut-lab-role-more]')).toBeNull();
  });
  it('does not render suggested roles when editing is unavailable or view-only', () => {
    buildFixture(); editor();
    openRoleCard('Commander');
    expect(document.querySelector('[data-cut-lab-role-suggestions]')!.childElementCount).toBe(0);
    openRoleCard('Plains', true);
    expect(document.querySelector('[data-cut-lab-role-suggestions]')!.childElementCount).toBe(0);
  });
  it.each(['lands draw other interaction-targeted interaction-mass', 'ramp draw other interaction-targeted interaction-mass'])('offers no suggestions when no legal option remains: %s', keys => {
    buildFixture(); editor();
    const data = document.querySelector('#cutlab-card-text-data')!;
    const entries = JSON.parse(data.textContent!);
    entries.Plains.roleKeys = keys;
    entries.Plains.roleLand = keys.startsWith('lands ') ? 'true' : 'false';
    data.textContent = JSON.stringify(entries);
    openRoleCard('Plains');
    expect(document.querySelector('[data-cut-lab-role-more]')).toBeNull();
    expect(document.querySelector('[data-cut-lab-role-suggestions]')!.childElementCount).toBe(0);
  });
  it('serializes only non-empty overrides', () => {
    const state = JSON.parse(buildStateJson(98));
    expect(JSON.parse(api().buildCutLabStateJson(state))).not.toHaveProperty('roleOverrides');
    expect(JSON.parse(api().buildCutLabStateJson({ ...state, roleOverrides: [] }))).not.toHaveProperty('roleOverrides');
    expect(JSON.parse(api().buildCutLabStateJson({ ...state, roleOverrides: overrides })).roleOverrides).toEqual(overrides);
  });
  it('preserves overrides in every state input after a lock toggle', () => {
    buildFixture(); editor();
    document.querySelectorAll<HTMLInputElement>('[name="CutLabStateJson"]').forEach(input => { input.value = JSON.stringify({ ...JSON.parse(buildStateJson(98)), roleOverrides: overrides }); });
    const lock = document.querySelector<HTMLInputElement>('[data-cut-lab-lock-card]')!;
    lock.disabled = false; lock.checked = false; lock.dispatchEvent(new Event('change', { bubbles: true }));
    document.querySelectorAll<HTMLInputElement>('[name="CutLabStateJson"]').forEach(input => expect(JSON.parse(input.value).roleOverrides).toEqual(overrides));
  });
  it('renders labelled li chips, remove controls, and Reset only for edited cards', () => {
    buildFixture(); editor(); openRoleCard('Relentless Rats');
    const chips = document.querySelector('[data-cut-lab-role-chips]')!;
    expect(chips.children.length).toBe(1);
    expect(chips.firstElementChild!.tagName).toBe('LI');
    expect(chips.textContent).toContain('Card draw');
    expect(chips.querySelector('button')!.getAttribute('aria-label')).toBe('Remove Card draw role');
    expect(document.querySelector<HTMLElement>('[data-cut-lab-role-reset]')!.hidden).toBe(false);
    openRoleCard('Plains');
    expect(chips.textContent).toContain('(fixed)');
    expect(chips.querySelector('button')).toBeNull();
    expect(document.querySelector<HTMLElement>('[data-cut-lab-role-reset]')!.hidden).toBe(true);
  });
  it.each(['Commander', 'Unknown', 'view-only'])('renders read-only roles or hides an unknown card: %s', name => {
    buildFixture(); editor(); openRoleCard('Relentless Rats');
    openRoleCard(name === 'view-only' ? 'Plains' : name, name === 'view-only');
    const block = document.querySelector<HTMLElement>('[data-cut-lab-role-block]')!;
    expect(block.hidden).toBe(name === 'Unknown');
    expect(block.querySelector('form')!.hidden).toBe(true);
    expect(block.querySelector('[data-cut-lab-role-chips] button')).toBeNull();
  });
  it('carries nonland labels through an adjust patch', async () => {
    setupTuners(true); await adjust(false);
    expect.soft(roleText('Plains')).toBe('Lands · Card draw');
    expect.soft(roleText('Relentless Rats')).toBe('Card draw · Payoffs');
    expect.soft(roleText('Persistent Petitioners')).toBe('Engines');
  });
  it('keeps a new basic server label and existing nonland labels', async () => {
    setupTuners(false); await adjust(true);
    expect.soft(roleText('Plains')).toBe('Lands');
    expect.soft(roleText('Relentless Rats')).toBe('Card draw · Payoffs');
  });
});


describe('JSON role edits', () => {
  const setup = (stateWriters = false, tagRoleKeys?: string): HTMLFormElement => {
    buildFixture({ stateWriters }); editor(tagRoleKeys); openRoleCard('Relentless Rats');
    document.querySelector('form[data-cache-key="cut-lab"]')!.insertAdjacentHTML('beforeend', '<input name="__RequestVerificationToken" value="token-123" />');
    document.querySelector('dialog')!.insertAdjacentHTML('beforeend', '<button data-cutlab-modal-lock>Lock</button><button data-cutlab-modal-close>Close</button>');
    const block = document.querySelector('[data-cut-lab-role-block]')!;
    block.insertAdjacentHTML('afterbegin', '<p data-cut-lab-role-status role="status" tabindex="-1"></p>');
    const form = block.querySelector('form')!;
    form.action = '/cut-lab/role-override';
    return form;
  };
  // Why: Add now happens by clicking a suggested-role pill (the old select + Add button are gone); Rats' first missing role is Ramp.
  const submit = (form: HTMLFormElement): void => {
    form.querySelector<HTMLButtonElement>('[data-cut-lab-role-suggest="ramp"]')!.click();
  };
  const rats = 'Relentless Rats';
  const tagModalChip = '[data-cut-lab-role-chips] .cutlab-role-chip--tag';
  const poolBadge = '.cutlab-role-tag-chip';
  const marker = '<span class="cutlab-role-list__tag" aria-label="role from oracle tags">◆</span>';
  const legend = '◆ = role from Scryfall oracle tags.';
  const tagRow = (name = rats) => document.querySelector(`tr[data-cut-lab-card="${name}"] td[data-label="Type / role"]`)!;
  const roleList = (name = rats) => tagRow(name).querySelector('.cutlab-role-list')?.outerHTML;
  const group = (key: string) => document.querySelector(`details[data-cut-lab-group-role="${key}"]`)!;
  const groupChip = (key: string, name = rats) => group(key).querySelector(`[data-cut-lab-chip-card="${name}"]`);
  const groupHelp = (key: string) => [...group(key).querySelectorAll('.cutlab-role-group__help')].map(help => help.textContent);
  const addTagSurfaces = (includeUntouched = false): void => {
    const names = includeUntouched ? [rats, 'Untouched'] : [rats];
    document.body.insertAdjacentHTML('beforeend', `
      <table><tbody>${names.map(name => `
        <tr data-cut-lab-card="${name}" data-cut-lab-role="draw" data-cut-lab-quantity="2"><td data-label="Type / role">Creature
          <div class="cutlab-role-list">Card draw${marker}</div>
          <span class="cutlab-role-edited-chip">Edited</span>
          <span class="cutlab-role-tag-chip" title="Role from Scryfall oracle tags: Card draw">Tag role</span>
        </td></tr>`).join('')}</tbody></table>
      <details data-cut-lab-group-role="draw"><div class="kb-chip-area__chips">${names.map(name => `
        <button type="button" data-cut-lab-chip-card="${name}" data-cutlab-card-open="${name}" aria-label="${name}, role from oracle tags">${name} ×2 ◆</button>`).join('')}
      </div><p class="cutlab-role-group__help">${legend}</p>
      <p class="kb-chip-area__empty-hint" hidden>No card draw cards detected in this pool.</p>
      <p class="cutlab-role-group__help">Existing group help.</p></details>
      <details data-cut-lab-group-role="ramp"><div class="kb-chip-area__chips" hidden></div></details>`);
  };
  const patchTaggedRoles = async (
    control: string,
    roleKeys: string[],
    tagRoleKeysByCardName: Record<string, string[]> | null,
    roleEdited = true,
  ): Promise<void> => {
    const labels: Record<string, string> = { draw: 'Card draw', ramp: 'Ramp', 'interaction-mass': 'Mass interaction' };
    fetchMock.mockResolvedValueOnce({ ok: true, headers: new Headers(), json: async () => ({
      cardName: rats, roleKeys, roleLabel: roleKeys.map(key => labels[key]).join(' · '), roleEdited,
      patch: { ...buildPatch(buildStateJson(98), { nextProposal: null, quantityTuners: [] }), tagRoleKeysByCardName },
    }) });
    document.querySelector<HTMLButtonElement>(control)!.click();
    await flushAdjustSubmit();
  };
  const removeDraw = '[data-cut-lab-role-remove="draw"]';
  const addRamp = '[data-cut-lab-role-suggest="ramp"]';
  const reset = '[data-cut-lab-role-reset]';

  it('marks tag-sourced role chips and explains them', () => {
    buildFixture();
    editor('draw,interaction-mass', 'draw interaction-mass ramp');
    openRoleCard(rats);
    expect([...document.querySelectorAll(tagModalChip)].map(chip => chip.textContent)).toEqual(['Card draw · tags×', 'Mass interaction · tags×']);
    const block = document.querySelector('[data-cut-lab-role-block]');
    for (const label of ['Card draw', 'Mass interaction']) {
      expect(block?.textContent).toContain(`"${label}" comes from Scryfall oracle tags, not DeckFlow's rules. Remove it if it's wrong.`);
    }
  });

  it('no tag marker when tagRoleKeys is empty', () => {
    setup(false, '');
    expect(document.querySelector(tagModalChip)).toBeNull();
    expect(document.querySelector('[data-cut-lab-role-block]')?.textContent).not.toContain('comes from Scryfall oracle tags');
  });

  it('removing a tag role drops its marker after the JSON patch', async () => {
    setup(false, 'draw');
    addTagSurfaces();
    await patchTaggedRoles(removeDraw, ['ramp'], {});
    expect(document.querySelector(tagModalChip)).toBeNull();
    expect(tagRow().querySelector(poolBadge)).toBeNull();
    expect(roleList()).toBe('<div class="cutlab-role-list">Ramp</div>');
  });

  it('re-adding a removed tag role shows it unmarked', async () => {
    setup(false, 'draw');
    addTagSurfaces();
    await patchTaggedRoles(removeDraw, ['ramp'], {});
    await patchTaggedRoles('[data-cut-lab-role-suggest="draw"]', ['ramp', 'draw'], {});
    expect(document.querySelector('[data-cut-lab-role-chips]')?.textContent).toContain('Card draw');
    expect(document.querySelector(tagModalChip)).toBeNull();
    expect(groupChip('draw')?.textContent).toBe('Relentless Rats ×2');
    expect(tagRow().querySelector(poolBadge)).toBeNull();
  });

  it('reset restores tag markers without reload', async () => {
    setup(false, 'draw');
    addTagSurfaces();
    await patchTaggedRoles(removeDraw, ['ramp'], {});
    await patchTaggedRoles(reset, ['draw', 'interaction-mass', 'ramp'], { [rats]: ['draw', 'interaction-mass'] }, false);
    expect(document.querySelectorAll(tagModalChip)).toHaveLength(2);
    expect(tagRow().querySelector(poolBadge)?.outerHTML).toBe('<span class="cutlab-role-tag-chip" title="Role from Scryfall oracle tags: Card draw, Mass interaction">Tag role</span>');
    expect(roleList()).toBe(`<div class="cutlab-role-list">Card draw${marker} · Mass interaction${marker} · Ramp</div>`);
    expect(tagRow().querySelector('.cutlab-role-edited-chip')).toBeNull();
  });

  it('cloned group chip takes marker from its own group', async () => {
    setup(false, 'draw');
    addTagSurfaces();
    await patchTaggedRoles(addRamp, ['draw', 'ramp'], { [rats]: ['draw'] });
    expect(groupChip('draw')?.textContent).toBe('Relentless Rats ×2 ◆');
    expect(groupChip('draw')?.getAttribute('aria-label')).toBe('Relentless Rats, role from oracle tags');
    expect(groupChip('ramp')?.textContent).toBe('Relentless Rats ×2');
    expect(groupChip('ramp')?.hasAttribute('aria-label')).toBe(false);
    expect(groupHelp('ramp')).toEqual([]);
  });

  it('group legend appears and disappears with its last tag member', async () => {
    setup(false, 'draw');
    addTagSurfaces();
    await patchTaggedRoles(addRamp, ['draw', 'ramp'], {});
    expect(groupChip('draw')?.textContent).toBe('Relentless Rats ×2');
    expect(groupChip('draw')?.hasAttribute('aria-label')).toBe(false);
    expect(groupHelp('draw')).toEqual(['Existing group help.']);
    await patchTaggedRoles(reset, ['draw'], { [rats]: ['draw'] }, false);
    expect(groupHelp('draw')).toEqual([legend, 'Existing group help.']);
  });

  it('full patch with empty provenance clears markers on untouched cards', async () => {
    buildFixture({ includePlainsRow: true });
    editor('draw');
    addTagSurfaces(true);
    openRoleCard('Untouched');
    expect(document.querySelector(tagModalChip)?.textContent).toBe('Card draw · tags');
    await adjust(false, { tagRoleKeysByCardName: {} });
    expect(tagRow('Untouched').querySelector(poolBadge)).toBeNull();
    expect(roleList('Untouched')).toBe('<div class="cutlab-role-list">Card draw</div>');
    expect(groupChip('draw', 'Untouched')?.textContent).toBe('Untouched ×2');
    expect(groupChip('draw', 'Untouched')?.hasAttribute('aria-label')).toBe(false);
    expect(groupHelp('draw')).toEqual(['Existing group help.']);
    expect(document.querySelector('[data-cut-lab-role-chips]')?.textContent).toBe('Card draw');
    expect(document.querySelector(tagModalChip)).toBeNull();
    openRoleCard(rats);
    expect(document.querySelector(tagModalChip)).toBeNull();
  });

  it('null provenance in a partial patch leaves markers alone', async () => {
    setup(false, 'draw');
    addTagSurfaces(true);
    await patchTaggedRoles(addRamp, ['draw', 'ramp'], null);
    expect(document.querySelector(tagModalChip)?.textContent).toContain('Card draw · tags');
    expect(roleList()).toBe(`<div class="cutlab-role-list">Card draw${marker} · Ramp</div>`);
    expect(tagRow().querySelector('.cutlab-role-edited-chip')?.nextElementSibling?.className).toBe('cutlab-role-tag-chip');
    expect(tagRow('Untouched').querySelector(poolBadge)?.getAttribute('title')).toBe('Role from Scryfall oracle tags: Card draw');
    expect(groupChip('draw', 'Untouched')?.textContent).toBe('Untouched ×2 ◆');
    expect(groupHelp('draw')).toContain(legend);
    openRoleCard('Untouched');
    expect(document.querySelector(tagModalChip)?.textContent).toBe('Card draw · tags');
  });
  it('keeps constructor role edits on card data without mutating global Object', async () => {
    const form = setup();
    document.body.insertAdjacentHTML('beforeend', '<button data-cutlab-card-open="constructor">constructor</button>');
    fetchMock.mockResolvedValueOnce({ ok: true, headers: new Headers(), json: async () => ({
      patch: buildPatch(buildStateJson(98), { nextProposal: null, quantityTuners: [] }),
      cardName: 'constructor', roleKeys: ['draw'], roleLabel: 'Card draw', roleEdited: true,
    }) });
    submit(form);
    await flushAdjustSubmit();
    for (const key of ['roles', 'roleKeys', 'roleEdited']) {
      expect(Object).not.toHaveProperty(key);
    }
    openRoleCard('constructor');
    expect(document.querySelector('[data-cut-lab-role-chips]')?.textContent).toContain('Card draw');
  });
  it('reads an own __proto__ card-text JSON entry through the modal', () => {
    buildFixture(); editor();
    document.querySelector('#cutlab-card-text-data')!.textContent = '{"__proto__":{"oracleText":"Prototype card text","roles":"Card draw","roleKeys":"draw"}}';
    document.body.insertAdjacentHTML('beforeend', '<button data-cutlab-card-open="__proto__">__proto__</button>');
    openRoleCard('__proto__');
    expect(document.querySelector('[data-cutlab-modal-oracle]')?.textContent).toBe('Prototype card text');
    expect(document.querySelector('[data-cut-lab-role-chips]')?.textContent).toContain('Card draw');
  });
  it('inserts role chips by alphabetical rank despite commander-first pool rows', async () => {
    const form = setup();
    document.body.insertAdjacentHTML('beforeend', `
      <table><tbody><tr data-cut-lab-card="Relentless Rats" data-cut-lab-sort-order="0" data-cut-lab-quantity="2" data-cut-lab-role="ramp"><td data-label="Type / role"></td></tr></tbody></table>
      <details data-cut-lab-group-role="ramp"><div class="kb-chip-area__chips"><span data-cut-lab-chip-card="Relentless Rats">Rats</span></div></details>
      <details data-cut-lab-group-role="draw"><div class="kb-chip-area__chips"><span data-cut-lab-chip-card="Commander">Commander</span></div></details>`);
    const commander = document.querySelector<HTMLElement>('tr[data-cut-lab-card="Commander"]')!;
    commander.dataset.cutLabSortOrder = '1';
    const group = document.querySelector('[data-cut-lab-group-role="draw"] .kb-chip-area__chips')!;
    fetchMock.mockResolvedValueOnce({ ok: true, headers: new Headers(), json: async () => ({
      patch: buildPatch(buildStateJson(98), { nextProposal: null, quantityTuners: [] }),
      cardName: 'Relentless Rats', roleKeys: ['draw'], roleLabel: 'Card draw', roleEdited: true,
    }) });
    submit(form);
    await flushAdjustSubmit();
    expect(Array.from(group.querySelectorAll<HTMLElement>('[data-cut-lab-chip-card]'))
      .map(chip => chip.dataset.cutLabChipCard)).toEqual(['Relentless Rats', 'Commander']);
  });

  it('posts Remove with the chip key and marks controls busy while pending', async () => {
    setup();
    let finish!: (value: unknown) => void;
    fetchMock.mockReturnValue(new Promise(resolve => { finish = resolve; }));
    const remove = document.querySelector<HTMLButtonElement>('[data-cut-lab-role-remove="draw"]')!;
    remove.click(); remove.click();
    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(JSON.parse(fetchMock.mock.calls[0][1].body)).toMatchObject({ operation: 'Remove', role: 'draw' });
    expect(document.querySelector('[data-cut-lab-role-block]')!.getAttribute('aria-busy')).toBe('true');
    expect(remove.disabled).toBe(true);
    finish({ ok: true, json: async () => ({ unchanged: true }) });
    await flushAdjustSubmit();
    expect(document.querySelector('dialog')!.hasAttribute('open')).toBe(true);
  });
  it('posts an Add edit as JSON to the role-override endpoint', async () => {
    const form = setup();
    fetchMock.mockResolvedValue({ ok: true, json: async () => ({ unchanged: true }) });
    submit(form); await flushAdjustSubmit();
    expect(fetchMock).toHaveBeenCalledTimes(1);
    const [url, init] = fetchMock.mock.calls[0];
    expect(url).toBe('/api/cut-lab/role-override');
    expect(JSON.parse(init.body)).toMatchObject({ cardName: 'Relentless Rats', role: 'ramp', operation: 'Add' });
    expect(JSON.parse(init.body).cutLabStateJson).toBe(document.querySelector<HTMLInputElement>('#cutlab-form input[name="CutLabStateJson"]')?.value ?? document.querySelector<HTMLInputElement>('input[name="CutLabStateJson"]')!.value);
    expect(init.headers.RequestVerificationToken).toBe('token-123');
    expect(document.querySelector('[data-cut-lab-role-status]')!.textContent).toBe('No change to roles.');
  });
  it('posts a suggested role Add with the clicked role', async () => {
    setup();
    fetchMock.mockResolvedValue({ ok: true, json: async () => ({ unchanged: true }) });
    document.querySelector<HTMLButtonElement>('[data-cut-lab-role-suggest="ramp"]')!.click();
    await flushAdjustSubmit();
    const [url, init] = fetchMock.mock.calls[0];
    expect(url).toBe('/api/cut-lab/role-override');
    expect(JSON.parse(init.body)).toMatchObject({ cardName: 'Relentless Rats', role: 'ramp', operation: 'Add' });
  });
  it('shows the server message and restores controls on a 400', async () => {
    const form = setup();
    fetchMock.mockResolvedValue({ ok: false, json: async () => ({ message: 'Refused edit' }) });
    submit(form); await flushAdjustSubmit();
    expect(document.querySelector('[data-cut-lab-role-status]')!.textContent).toBe('Refused edit');
    expect(form.querySelector<HTMLButtonElement>('[data-cut-lab-role-suggest]')!.disabled).toBe(false);
  });
  it('blocks state writers and a second role submit while pending', async () => {
    const form = setup(true); let finish!: (value: unknown) => void; fetchMock.mockReturnValue(new Promise(resolve => { finish = resolve; }));
    submit(form); submit(form);
    const stateInput = document.querySelector<HTMLInputElement>('form[data-cache-key="cut-lab"] input[name="CutLabStateJson"]')!;
    const priorState = stateInput.value;
    const floor = document.querySelector<HTMLInputElement>('[data-cut-lab-floor]')!;
    floor.value = '7'; floor.dispatchEvent(new Event('input', { bubbles: true })); floor.dispatchEvent(new Event('change', { bubbles: true }));
    const packageSelect = document.querySelector<HTMLSelectElement>('[data-cut-lab-package-card]')!;
    packageSelect.value = 'test'; packageSelect.dispatchEvent(new Event('change', { bubbles: true }));
    expect(stateInput.value).toBe(priorState);
    expect(document.querySelector<HTMLButtonElement>('[data-cutlab-modal-lock]')!.disabled).toBe(true);
    expect(document.querySelector<HTMLButtonElement>('[data-cutlab-modal-close]')!.disabled).toBe(true);
    const cancel = new Event('cancel', { cancelable: true });
    document.querySelector('dialog')!.dispatchEvent(cancel);
    expect(cancel.defaultPrevented).toBe(true);
    document.body.insertAdjacentHTML('beforeend', '<input type="checkbox" data-cut-lab-lock-card="Island"><form data-goals-test></form><form data-export-test></form>');
    const lock = document.querySelector<HTMLInputElement>('[data-cut-lab-lock-card="Island"]')!;
    const checked = lock.checked; lock.click(); expect(lock.checked).toBe(checked);
    for (const selector of ['[data-goals-test]', '[data-export-test]']) {
      const event = new Event('submit', { bubbles: true, cancelable: true });
      document.querySelector(selector)!.dispatchEvent(event); expect(event.defaultPrevented).toBe(true);
    }
    const event = new Event('submit', { bubbles: true, cancelable: true });
    document.querySelector('form')!.dispatchEvent(event);
    expect(event.defaultPrevented).toBe(true);
    expect(fetchMock).toHaveBeenCalledTimes(1);
    finish({ ok: true, json: async () => ({ unchanged: true }) });
    await flushAdjustSubmit();
  });
  it.each([
    { before: 'ramp', after: ['draw'], label: 'Card draw' },
    { before: 'ramp', after: ['other'], label: 'Other' },
    { before: 'interaction-targeted', after: ['interaction-mass'], label: 'Mass interaction' },
  ])('patches roles, quantities, cache and groups from $before to $after', async ({ before, after, label }) => {
    const form = setup();
    document.body.insertAdjacentHTML('beforeend', `<table><tbody><tr data-cut-lab-card="Relentless Rats" data-cut-lab-quantity="2" data-cut-lab-role="${before}"><td data-label="Type / role"><span class="cutlab-role-list">Old</span></td></tr></tbody></table>
      <div data-type-chip><span data-cut-lab-chip-card="Relentless Rats">Type</span></div><div data-finding-chip><span data-cut-lab-chip-card="Relentless Rats">Finding</span></div>
      ${['ramp', 'draw', 'interaction-targeted', 'interaction-mass', 'other'].map(key => `<details data-cut-lab-group-role="${key}"><span data-cut-lab-group-count="${key}"></span><span data-cut-lab-group-locked="${key}"></span><div class="kb-chip-area__chips">${key === before ? '<span data-cut-lab-chip-card="Relentless Rats">Rats</span>' : ''}</div><p class="kb-chip-area__empty-hint"></p></details>`).join('')}`);
    fetchMock.mockResolvedValue({ ok: true, json: async () => ({ cardName: 'Relentless Rats', roleKeys: after, roleLabel: label, roleEdited: true, patch: buildPatch(buildStateJson(98), { nextProposal: null, quantityTuners: [] }) }) });
    submit(form); await flushAdjustSubmit();
    expect(document.querySelector('[data-cut-lab-role-status]')!.textContent).toBe('Roles updated.');
    const row = document.querySelector<HTMLElement>('tr[data-cut-lab-card="Relentless Rats"]')!;
    expect(row.dataset.cutLabRole).toBe(after.join(' '));
    expect(row.querySelector('.cutlab-role-list')!.textContent).toBe(label);
    expect(row.querySelector('.cutlab-role-edited-chip')!.textContent).toBe('Edited');
    const target = document.querySelector(`[data-cut-lab-group-role="${after[0]}"]`)!;
    expect(target.querySelector('[data-cut-lab-group-count]')!.textContent).toBe(after[0] === 'draw' ? '3' : '2');
    expect(target.querySelectorAll('[data-cut-lab-chip-card]')).toHaveLength(1);
    expect(target.querySelector('[data-cut-lab-group-locked]')!.textContent).toBe(after[0] === 'draw' ? '1' : '0');
    expect(target.querySelector<HTMLElement>('.kb-chip-area__empty-hint')!.hidden).toBe(true);
    expect(document.querySelector(`[data-cut-lab-group-role="${before}"] [data-cut-lab-chip-card]`)).toBeNull();
    expect(document.querySelector('[data-type-chip]')!.textContent).toBe('Type');
    expect(document.querySelector('[data-finding-chip]')!.textContent).toBe('Finding');
    expect(document.querySelector('dialog')!.hasAttribute('open')).toBe(true);
    expect(document.querySelector('[data-cut-lab-role-chips]')!.textContent).toContain(label);
  });
  it('does not start a role edit while an adjust mutation is pending', async () => {
    const form = setup();
    let finish!: (value: unknown) => void;
    fetchMock.mockReturnValue(new Promise(resolve => { finish = resolve; }));
    document.querySelector<HTMLButtonElement>('button[data-cut-lab-adjust]')!.click();
    expect(fetchMock).toHaveBeenCalledTimes(1);
    submit(form);
    expect(fetchMock).toHaveBeenCalledTimes(1);
    finish({ ok: true, json: async () => ({ patch: buildPatch(buildStateJson(98)) }) });
    await flushAdjustSubmit();
  });
  it('re-posts the canonical origin for the renamed Cut tab on a formFallback 400', async () => {
    const form = setup();
    document.body.insertAdjacentHTML('beforeend', '<button role="tab" data-cut-lab-step="3" aria-selected="true" aria-label="Cut"></button>');
    openRoleCard('Relentless Rats');
    const native = vi.spyOn(HTMLFormElement.prototype, 'submit').mockImplementation(() => {});
    fetchMock.mockResolvedValue({ ok: false, json: async () => ({ formFallback: true }) });
    submit(form); await flushAdjustSubmit();
    expect(native).toHaveBeenCalledTimes(1);
    const posted = native.mock.instances[0] as HTMLFormElement;
    expect(posted.action).toBe(form.action);
    expect(new FormData(posted).get('originStep')).toBe('Decide');
    expect(new FormData(posted).get('Operation')).toBe('Add');
    expect(new FormData(posted).get('CardName')).toBe('Relentless Rats');
    expect(form.querySelector<HTMLButtonElement>('[data-cut-lab-role-suggest]')!.disabled).toBe(true);
    native.mockRestore();
  });

});
