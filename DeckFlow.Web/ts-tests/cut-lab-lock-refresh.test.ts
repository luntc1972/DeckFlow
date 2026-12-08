import { afterEach, describe, expect, it, vi } from 'vitest';
import '../wwwroot/ts/cut-lab';

const { lockControlSelector } = (globalThis as unknown as { DeckFlowCutLab: { lockControlSelector: string } }).DeckFlowCutLab;

const poolLock = (name: string): HTMLInputElement =>
  document.querySelector<HTMLInputElement>(`[data-cut-lab-lock-card="${name}"]`)!;

const changeLock = (checkbox: HTMLInputElement, checked: boolean): void => {
  checkbox.checked = checked;
  checkbox.dispatchEvent(new Event('change', { bubbles: true }));
};

const fixture = (options: { terminal?: boolean; rowCard?: string; endpoint?: string; packageContainer?: boolean } = {}): void => {
  const { terminal = false, rowCard = 'Counterspell', endpoint = '', packageContainer = false } = options;
  document.body.innerHTML = `
    <form data-cache-key="cut-lab" ${endpoint ? `data-cut-lab-refresh-api="${endpoint}"` : ''}>
      <input name="CutLabStateJson" type="hidden">
      <input name="__RequestVerificationToken" type="hidden" value="test-token">
      <table><tbody>
        ${['Counterspell', 'Island'].map((name, i) => `
          <tr data-cut-lab-card="${name}" data-cut-lab-role="${i === 0 ? 'interaction-targeted' : 'mana'}" data-cut-lab-quantity="1">
            <td><input type="checkbox" data-cut-lab-lock-control data-cut-lab-lock-card="${name}" ${terminal && i === 0 ? 'checked' : ''}></td>
            <td><select data-cut-lab-package-card="${name}"><option value="${i === 0 ? 'pkg' : ''}">Package</option></select></td>
          </tr>`).join('')}
      </tbody></table>
      ${packageContainer ? '<div data-cut-lab-package-id="pkg"><button type="button" data-cut-lab-package-delete="pkg">Delete package</button>' : ''}
      <input id="package-toggle" type="checkbox" data-cut-lab-lock-control data-cut-lab-package-toggle="pkg">
      ${packageContainer ? '</div>' : ''}
      <button type="button" data-cut-lab-lock-control data-cut-lab-lock-role="interaction-targeted">Lock all</button>
    </form>
    <div class="cutlab-proposal" ${terminal ? '' : 'data-cut-lab-card="Counterspell"'}>
      <div class="cutlab-proposal--pinned">
        <form data-cut-lab-decide-form><input name="CutLabStateJson" type="hidden"><input name="CardName" value="Counterspell"><input name="Decision" value="accept"><button type="submit">Accept</button></form>
        <button type="button" data-cut-lab-lock-control data-cut-lab-proposal-lock hidden>Lock</button>
      </div>
    </div>
    <script type="application/json" data-cut-lab-soft-keep-round-labels>{"island":"Server round label"}</script>
    <details id="cut-lab-section-kept">
      <summary>Kept</summary>
      <div class="cutlab-cuts-made__row"><button type="button" data-cut-lab-lock-control data-cut-lab-row-lock="${rowCard}" hidden>Lock</button></div>
    </details>
  `;
  document.dispatchEvent(new Event('DOMContentLoaded'));
};

const stateInput = (): HTMLInputElement =>
  document.querySelector<HTMLInputElement>('[data-cache-key="cut-lab"] input[name="CutLabStateJson"]')!;

const proposal = (): HTMLElement => document.querySelector<HTMLElement>('.cutlab-proposal')!;

const addFloorLock = (): void => {
  const floorLock = document.createElement('button');
  floorLock.setAttribute('data-cut-lab-floor-lock-role', 'mana');
  floorLock.setAttribute('data-cut-lab-lock-control', '');
  floorLock.disabled = true;
  document.body.append(floorLock);
};

const restartForm = (): HTMLFormElement => {
  const form = document.createElement('form');
  form.setAttribute('data-cut-lab-restart-rounds-form', '');
  form.innerHTML = '<input name="CutLabStateJson" type="hidden"><button type="submit">Re-run rounds</button>';
  document.body.append(form);
  return form;
};

const submit = (button: HTMLButtonElement): void => {
  button.form!.dispatchEvent(new SubmitEvent('submit', { bubbles: true, cancelable: true, submitter: button }));
};

const wrapSoftKeepSection = (sectionKind?: 'kept' | 'deferred') => {
  const details = document.querySelector<HTMLElement>('#cut-lab-section-kept')!;
  if (sectionKind !== undefined) details.id = `cut-lab-section-${sectionKind}`;
  const section = document.createElement('section');
  section.className = 'result-panel';
  details.before(section);
  section.append(details);
  return { details, section };
};

const setSoftKeepDecisions = (
  decisions: { cardName: string; kind: string | number; round: string; ordinal: number }[],
  initiallyLocked?: boolean,
): void => {
  const state = JSON.parse(stateInput().value);
  if (initiallyLocked !== undefined) {
    state.pool.find((card: { name: string }) => card.name === 'Island').isLocked = initiallyLocked;
  }
  state.decisions = decisions;
  stateInput().value = JSON.stringify(state);
};

const mountSoftKeepFixture = (options: {
  sectionKind: 'kept' | 'deferred';
  kind: string | number;
  initiallyLocked: boolean;
  proposalPanel?: boolean;
}): void => {
  const { sectionKind, kind, initiallyLocked, proposalPanel = false } = options;
  fixture({ rowCard: 'Island' });
  const { section } = wrapSoftKeepSection(sectionKind);
  proposal().id = 'cut-lab-section-cut-rounds';
  if (proposalPanel) proposal().classList.add('result-panel');
  poolLock('Island').checked = initiallyLocked;
  setSoftKeepDecisions([
    { cardName: 'island', kind, round: 'round-1', ordinal: 2 },
    { cardName: 'Island', kind: 'Accepted', round: 'round-1', ordinal: 1 },
  ], initiallyLocked);
  if (initiallyLocked) section.remove();
};

const responseWithProposal = (cardName: string, state = { proposal: cardName }) => ({
  ok: true,
  json: async () => ({
    patch: {
      cutLabStateJson: JSON.stringify(state),
      currentCount: 101,
      cardsRemaining: 1,
      canBuildExport: false,
      whatifCardOutOptions: [],
      whatifCardInOptions: [],
      quantityTuners: [],
      addableBasics: [],
      floorWarnings: [],
      cutsMade: [],
      nextProposal: { isTerminal: false, cardName, roundKey: 'round-1', roundLabel: 'Round 1', findingChips: [], findingSummary: '' },
    },
  }),
});

const deferredResponse = <T = ReturnType<typeof responseWithProposal>>() => {
  let resolve!: (value: T) => void;
  const promise = new Promise<T>(complete => { resolve = complete; });
  return { promise, resolve };
};

afterEach(() => {
  vi.unstubAllGlobals();
  document.body.innerHTML = '';
});

const paths: [string, () => void][] = [
  ['pool checkbox', () => changeLock(poolLock('Counterspell'), true)],
  ['package lock', () => changeLock(document.querySelector<HTMLInputElement>('#package-toggle')!, true)],
  ['role Lock all', () => document.querySelector<HTMLButtonElement>('[data-cut-lab-lock-role]')!.click()],
  ['proposal Lock', () => document.querySelector<HTMLButtonElement>('[data-cut-lab-proposal-lock]:not([hidden])')!.click()],
  ['Kept/Deferred row Lock', () => document.querySelector<HTMLButtonElement>('[data-cut-lab-row-lock]:not([hidden])')!.click()],
];

describe('Cut Lab lock refresh', () => {
  it('RefreshSoftKeeps_PrototypeCardName_UsesRoundFallback', async () => {
    mountSoftKeepFixture({ sectionKind: 'kept', kind: 'Rejected', initiallyLocked: false, proposalPanel: true });
    setSoftKeepDecisions([
      { cardName: 'constructor', kind: 'Rejected', round: 'round-1', ordinal: 1 },
    ]);
    vi.stubGlobal('fetch', vi.fn().mockRejectedValue(new Error('network failed')));

    changeLock(poolLock('Counterspell'), true);

    const row = () => document.querySelector('#cut-lab-section-kept .cutlab-cuts-made__row');
    await vi.waitFor(() => expect(row()?.textContent).toContain('round-1'));
  });

  it.each(paths)('refreshes from %s with the canonical lock and applies the patch', async (_path, lock) => {
    fixture();
    const fetchMock = vi.fn().mockResolvedValue(responseWithProposal('Next card'));
    vi.stubGlobal('fetch', fetchMock);

    lock();

    expect(fetchMock).toHaveBeenCalledOnce();
    expect(poolLock('Counterspell').checked).toBe(true);
    const [url, request] = fetchMock.mock.calls[0];
    expect(url).toBe('/api/cut-lab/refresh');
    expect(request.method).toBe('POST');
    expect(JSON.parse(request.body)).toEqual({ cutLabStateJson: stateInput().value });
    expect(JSON.parse(stateInput().value).pool).toContainEqual(expect.objectContaining({ name: 'Counterspell', isLocked: true }));
    expect(proposal().querySelector<HTMLButtonElement>('button[type="submit"]')!.disabled).toBe(true);
    await vi.waitFor(() => expect(proposal().dataset.cutLabCard).toBe('Next card'));
    expect(JSON.parse(stateInput().value)).toEqual({ proposal: 'Next card' });
  });

  it.each(['accept', 'reject', 'defer', 'undo'])('disables card locks during %s and restores them before the next request', async action => {
    fixture();
    const modalLock = document.createElement('button');
    modalLock.setAttribute('data-cutlab-modal-lock', '');
    modalLock.setAttribute('data-cut-lab-lock-control', '');
    document.body.append(modalLock);
    addFloorLock();
    expect(lockControlSelector).toBe('[data-cut-lab-lock-control]');
    const controls = Array.from(document.querySelectorAll<HTMLInputElement | HTMLButtonElement>(lockControlSelector));
    expect(controls).toHaveLength(8);
    const before = controls.map(control => control.disabled);
    const state = JSON.parse(stateInput().value);
    expect(state.pool).toContainEqual(expect.objectContaining({ name: 'Island', isLocked: false }));
    const pending = deferredResponse();
    const fetchMock = vi.fn().mockReturnValueOnce(pending.promise).mockResolvedValue(responseWithProposal('Next card'));
    vi.stubGlobal('fetch', fetchMock);
    const button = proposal().querySelector<HTMLButtonElement>('button[type="submit"]')!;
    button.form!.querySelector<HTMLInputElement>('input[name="Decision"]')!.value = action;
    submit(button);
    expect(fetchMock.mock.calls[0][0]).toBe('/api/cut-lab/decide');
    expect(controls.map(control => control.disabled)).toEqual(controls.map(() => true));
    pending.resolve(responseWithProposal('Next card', { ...state, proposal: 'Next card' }));
    await vi.waitFor(() => expect(proposal().dataset.cutLabCard).toBe('Next card'));
    expect(controls.map(control => control.disabled)).toEqual(before);
    changeLock(poolLock('Island'), true);
    expect(JSON.parse(stateInput().value).pool).toContainEqual(expect.objectContaining({ name: 'Island', isLocked: true }));
    const next = proposal().querySelector<HTMLButtonElement>('button[type="submit"]')!;
    submit(next);
    expect(JSON.parse(JSON.parse(fetchMock.mock.calls[1][1].body).cutLabStateJson).pool)
      .toContainEqual(expect.objectContaining({ name: 'Island', isLocked: true }));
    await vi.waitFor(() => expect(next.disabled).toBe(false));
  });

  it('restores card locks after a failed decision', async () => {
    fixture();
    const lock = poolLock('Island');
    const pending = deferredResponse();
    vi.stubGlobal('fetch', vi.fn().mockReturnValue(pending.promise));
    const button = proposal().querySelector<HTMLButtonElement>('button[type="submit"]')!;
    submit(button);
    expect(lock.disabled).toBe(true);
    pending.resolve({ ...responseWithProposal('Counterspell'), ok: false });
    await vi.waitFor(() => expect(lock.disabled).toBe(false));
  });

  it('preserves a pending decision when a lock change is dispatched during it', async () => {
    fixture();
    const state = JSON.parse(stateInput().value);
    const decisionState = { ...state, proposal: 'Decision card' };
    const decision = deferredResponse();
    const fetchMock = vi.fn().mockReturnValueOnce(decision.promise).mockResolvedValue(responseWithProposal('Next card'));
    vi.stubGlobal('fetch', fetchMock);
    const button = proposal().querySelector<HTMLButtonElement>('button[type="submit"]')!;
    submit(button);
    expect(fetchMock.mock.calls[0][0]).toBe('/api/cut-lab/decide');
    try {
      changeLock(poolLock('Counterspell'), true);
      expect(poolLock('Counterspell').checked).toBe(false);
      expect(JSON.parse(stateInput().value)).toEqual(state);
      expect(fetchMock).toHaveBeenCalledTimes(1);
    } finally {
      decision.resolve(responseWithProposal('Decision card', decisionState));
      await vi.waitFor(() => expect(proposal().dataset.cutLabCard).toBe('Decision card'));
    }
    expect(JSON.parse(stateInput().value)).toEqual(decisionState);
    const next = proposal().querySelector<HTMLButtonElement>('button[type="submit"]')!;
    submit(next);
    expect(JSON.parse(JSON.parse(fetchMock.mock.calls[1][1].body).cutLabStateJson)).toEqual(decisionState);
    await vi.waitFor(() => expect(next.disabled).toBe(false));
  });

  it('drops a pending lock refresh while plan-apply is in flight', async () => {
    fixture({ endpoint: '/custom/refresh' });
    const panel = document.createElement('div');
    panel.setAttribute('data-cut-lab-plan-panel', '');
    panel.innerHTML = '<label><input type="checkbox" name="PlanStrategies" value="control">Control</label>';
    document.body.append(panel);
    const strategy = panel.querySelector<HTMLInputElement>('input')!;
    const refresh = deferredResponse();
    const pending = deferredResponse();
    const fetchMock = vi.fn()
      .mockReturnValueOnce(refresh.promise)
      .mockReturnValueOnce(pending.promise)
      .mockResolvedValue(responseWithProposal('Next card'));
    vi.stubGlobal('fetch', fetchMock);

    changeLock(poolLock('Counterspell'), true);
    expect(fetchMock.mock.calls[0][0]).toBe('/custom/refresh');
    const before = stateInput().value;
    const beforeProposal = proposal().dataset.cutLabCard;
    const button = proposal().querySelector<HTMLButtonElement>('button[type="submit"]')!;
    expect(button.disabled).toBe(true);

    expect(strategy.disabled).toBe(false);
    strategy.click();
    expect(fetchMock).toHaveBeenCalledTimes(2);
    expect(fetchMock.mock.calls[1][0]).toBe('/api/cut-lab/plan-apply');
    const mutationState = {
      ...JSON.parse(JSON.parse(fetchMock.mock.calls[1][1].body).cutLabStateJson),
      proposal: 'Mutation card',
    };

    try {
      refresh.resolve(responseWithProposal('Stale card'));
      await new Promise(resolve => setTimeout(resolve, 0));
      expect(proposal().dataset.cutLabCard).toBe(beforeProposal);
      expect(stateInput().value).toBe(before);
    } finally {
      pending.resolve(responseWithProposal('Mutation card', mutationState));
      await vi.waitFor(() => expect(proposal().dataset.cutLabCard).toBe('Mutation card'));
    }
    expect(JSON.parse(stateInput().value)).toEqual(mutationState);
    const next = proposal().querySelector<HTMLButtonElement>('button[type="submit"]')!;
    submit(next);
    expect(fetchMock).toHaveBeenCalledTimes(3);
    expect(JSON.parse(JSON.parse(fetchMock.mock.calls[2][1].body).cutLabStateJson)).toEqual(mutationState);
    await vi.waitFor(() => expect(next.disabled).toBe(false));
  });

  it.each([true, false])('disables card locks during restart rounds and restores them afterwards (ok: %s)', async ok => {
    fixture();
    addFloorLock();
    expect(lockControlSelector).toBe('[data-cut-lab-lock-control]');
    const controls = Array.from(document.querySelectorAll<HTMLInputElement | HTMLButtonElement>(lockControlSelector));
    expect(controls).toHaveLength(7);
    const before = controls.map(control => control.disabled);
    const state = JSON.parse(stateInput().value);
    const restart = deferredResponse();
    const fetchMock = vi.fn().mockReturnValueOnce(restart.promise).mockResolvedValue(responseWithProposal('Next card'));
    vi.stubGlobal('fetch', fetchMock);
    vi.stubGlobal('confirm', vi.fn(() => true));
    const form = restartForm();
    submit(form.querySelector('button')!);
    expect(fetchMock).toHaveBeenCalledOnce();
    expect(controls.map(control => control.disabled)).toEqual(controls.map(() => true));
    restart.resolve(ok
      ? responseWithProposal('Restarted card', { ...state, proposal: 'Restarted card' })
      : { ...responseWithProposal('Restarted card'), ok: false });
    await vi.waitFor(() => expect(controls.map(control => control.disabled)).toEqual(before));
    changeLock(poolLock('Island'), true);
    expect(JSON.parse(stateInput().value).pool).toContainEqual(expect.objectContaining({ name: 'Island', isLocked: true }));
  });

  it('ignores restart rounds while lock refresh is pending', async () => {
    fixture();
    const refresh = deferredResponse();
    const fetchMock = vi.fn().mockReturnValue(refresh.promise);
    vi.stubGlobal('fetch', fetchMock);
    vi.stubGlobal('confirm', vi.fn(() => true));
    const form = restartForm();
    changeLock(poolLock('Counterspell'), true);
    submit(form.querySelector('button')!);
    expect(fetchMock).toHaveBeenCalledOnce();
    refresh.resolve(responseWithProposal('Next card'));
    await vi.waitFor(() => expect(proposal().dataset.cutLabCard).toBe('Next card'));
  });

  it('refreshes a non-proposal row lock through the configured endpoint', async () => {
    fixture({ rowCard: 'Island', endpoint: '/custom/refresh' });
    const fetchMock = vi.fn().mockResolvedValue(responseWithProposal('Next card'));
    vi.stubGlobal('fetch', fetchMock);

    document.querySelector<HTMLButtonElement>('[data-cut-lab-row-lock]:not([hidden])')?.click();

    expect(fetchMock).toHaveBeenCalledWith('/custom/refresh', expect.objectContaining({ method: 'POST' }));
    expect(poolLock('Island').checked).toBe(true);
    await vi.waitFor(() => expect(proposal().dataset.cutLabCard).toBe('Next card'));
  });

  it.each([
    ['kept', 'Rejected', false],
    ['kept', 'Rejected', true],
    ['deferred', 2, false],
    ['deferred', 2, true],
  ] as const)('refreshes %s list for a pool lock change (initially locked: %s %s)', async (sectionKind, kind, initiallyLocked) => {
    mountSoftKeepFixture({ sectionKind, kind, initiallyLocked });
    const row = () => document.querySelector(`#cut-lab-section-${sectionKind} .cutlab-cuts-made__row`);
    const fetchMock = vi.fn(async (_url: string, request: RequestInit) => {
      const serializedState = JSON.parse(request.body as string).cutLabStateJson;
      const locked = JSON.parse(serializedState).pool.find((card: { name: string }) => card.name === 'Island').isLocked;
      const response = responseWithProposal('Counterspell');
      const { patch } = await response.json();
      return { ok: true, json: async () => ({ patch: {
        ...patch, cutLabStateJson: serializedState,
        softKeepRoundLabels: { island: "Patched server label" },
        [sectionKind]: locked ? [] : [{ cardName: 'Island', roundKey: 'round-1', roundLabel: 'Round 1', ordinal: 2 }],
      } }) };
    });
    vi.stubGlobal('fetch', fetchMock);

    for (const locked of [!initiallyLocked, initiallyLocked]) {
      changeLock(poolLock('Island'), locked);
      expect(fetchMock).toHaveBeenLastCalledWith('/api/cut-lab/refresh', expect.anything());
      await vi.waitFor(() => expect(Boolean(row())).toBe(!locked));
    }
    expect(fetchMock).toHaveBeenCalledTimes(2);
    fetchMock.mockRejectedValue(new Error('network failed'));
    if (!initiallyLocked) {
      changeLock(poolLock('Island'), true);
      await vi.waitFor(() => expect(row()).toBeNull());
    }
    changeLock(poolLock('Island'), false);
    await vi.waitFor(() => expect(row()?.textContent).toContain('Patched server label'));
  });

  it.each([
    ['kept', 'Rejected', false],
    ['kept', 'Rejected', true],
    ['deferred', 2, false],
    ['deferred', 2, true],
  ] as const)('rebuilds %s list after a failed pool lock refresh (%s, initially locked: %s)', async (sectionKind, kind, initiallyLocked) => {
    mountSoftKeepFixture({ sectionKind, kind, initiallyLocked, proposalPanel: true });
    const row = () => document.querySelector(`#cut-lab-section-${sectionKind} .cutlab-cuts-made__row`);
    const fetchMock = vi.fn().mockRejectedValue(new Error('network failed'));
    vi.stubGlobal('fetch', fetchMock);

    for (const locked of [!initiallyLocked, initiallyLocked]) {
      changeLock(poolLock('Island'), locked);
      expect(fetchMock).toHaveBeenLastCalledWith('/api/cut-lab/refresh', expect.anything());
      await vi.waitFor(() => expect(Boolean(row())).toBe(!locked));
      if (!locked) expect(row()?.textContent).toContain("Server round label");
    }
    expect(fetchMock).toHaveBeenCalledTimes(2);
  });

  it.each(paths.filter(([path]) => path === 'package lock' || path === 'role Lock all'))(
    'rebuilds kept list after a failed %s refresh', async (_path, lock) => {
      fixture();
      wrapSoftKeepSection();
      proposal().id = 'cut-lab-section-cut-rounds';
      proposal().classList.add('result-panel');
      setSoftKeepDecisions([
        { cardName: 'Counterspell', kind: 'Rejected', round: 'round-1', ordinal: 1 },
      ]);
      const row = () => document.querySelector('#cut-lab-section-kept .cutlab-cuts-made__row');
      const fetchMock = vi.fn().mockRejectedValue(new Error('network failed'));
      vi.stubGlobal('fetch', fetchMock);

      expect(row()).not.toBeNull();
      expect(poolLock('Counterspell').checked).toBe(false);
      lock();

      expect(fetchMock).toHaveBeenCalledOnce();
      expect(fetchMock).toHaveBeenCalledWith('/api/cut-lab/refresh', expect.anything());
      expect(poolLock('Counterspell').checked).toBe(true);
      expect(JSON.parse(stateInput().value).pool).toContainEqual(expect.objectContaining({ name: 'Counterspell', isLocked: true }));
      await vi.waitFor(() => expect(row()).toBeNull());
    },
  );

  it('keeps non-proposal pool locks and non-terminal unlocks local', () => {
    fixture();
    const fetchMock = vi.fn();
    vi.stubGlobal('fetch', fetchMock);

    changeLock(poolLock('Island'), true);
    changeLock(poolLock('Island'), false);

    expect(fetchMock).not.toHaveBeenCalled();
    expect(poolLock('Island').checked).toBe(false);
  });

  it('refreshes when an unlock leaves a terminal proposal eligible to advance', async () => {
    fixture({ terminal: true });
    const fetchMock = vi.fn().mockResolvedValue(responseWithProposal('Counterspell'));
    vi.stubGlobal('fetch', fetchMock);

    changeLock(poolLock('Counterspell'), false);

    expect(fetchMock).toHaveBeenCalledOnce();
    await vi.waitFor(() => expect(proposal().dataset.cutLabCard).toBe('Counterspell'));
  });

  it('drops a lock response after a local unlock even when fetch ignores abort', async () => {
    fixture();
    const pending = deferredResponse();
    const fetchMock = vi.fn().mockReturnValue(pending.promise);
    vi.stubGlobal('fetch', fetchMock);

    changeLock(poolLock('Counterspell'), true);
    expect(fetchMock).toHaveBeenCalledOnce();
    changeLock(poolLock('Counterspell'), false);
    expect(fetchMock).toHaveBeenCalledOnce();
    expect(fetchMock.mock.calls[0][1].signal.aborted).toBe(true);
    pending.resolve(responseWithProposal('Stale proposal'));
    await pending.promise;
    await Promise.resolve();

    expect(proposal().dataset.cutLabCard).toBe('Counterspell');
    expect(proposal().querySelector<HTMLButtonElement>('button[type="submit"]')!.disabled).toBe(false);
    expect(JSON.parse(stateInput().value).pool).toContainEqual(expect.objectContaining({ name: 'Counterspell', isLocked: false }));
  });

  it('applies only the latest of overlapping package and role locks', async () => {
    fixture();
    const first = deferredResponse();
    const latest = deferredResponse();
    const fetchMock = vi.fn().mockReturnValueOnce(first.promise).mockReturnValueOnce(latest.promise);
    vi.stubGlobal('fetch', fetchMock);

    changeLock(document.querySelector<HTMLInputElement>('#package-toggle')!, true);
    document.querySelector<HTMLButtonElement>('[data-cut-lab-lock-role]')!.dataset.cutLabLockRole = 'mana';
    document.querySelector<HTMLButtonElement>('[data-cut-lab-lock-role]')!.click();

    expect(fetchMock).toHaveBeenCalledTimes(2);
    expect(fetchMock.mock.calls[0][1].signal.aborted).toBe(true);
    latest.resolve(responseWithProposal('Latest proposal'));
    await vi.waitFor(() => expect(proposal().dataset.cutLabCard).toBe('Latest proposal'));
    first.resolve(responseWithProposal('Stale proposal'));
    await first.promise;
    await Promise.resolve();

    expect(proposal().dataset.cutLabCard).toBe('Latest proposal');
    expect(JSON.parse(stateInput().value)).toEqual({ proposal: 'Latest proposal' });
  });

  it('rebuilds kept rows after the latest overlapping row lock refresh fails', async () => {
    fixture({ rowCard: 'Island' });
    proposal().dataset.cutLabCard = 'Next card';
    const { details } = wrapSoftKeepSection();
    const firstRow = details.querySelector('.cutlab-cuts-made__row')!.cloneNode(true) as HTMLElement;
    firstRow.querySelector<HTMLButtonElement>('[data-cut-lab-row-lock]')!.dataset.cutLabRowLock = 'Counterspell';
    details.append(firstRow);
    setSoftKeepDecisions([
      { cardName: 'Counterspell', kind: 'Rejected', round: 'round-1', ordinal: 1 },
      { cardName: 'Island', kind: 'Rejected', round: 'round-1', ordinal: 2 },
    ]);
    const pending = deferredResponse();
    const fetchMock = vi.fn().mockReturnValueOnce(pending.promise).mockRejectedValueOnce(new Error('network failed'));
    vi.stubGlobal('fetch', fetchMock);

    changeLock(poolLock('Counterspell'), true);
    details.querySelector<HTMLButtonElement>('[data-cut-lab-row-lock="Island"]:not([hidden])')!.click();

    expect(fetchMock).toHaveBeenCalledTimes(2);
    expect(fetchMock.mock.calls[0][1].signal.aborted).toBe(true);
    await vi.waitFor(() => expect(document.querySelector('#cut-lab-section-kept [data-cut-lab-row-lock-error][role="alert"]')?.textContent)
      .toContain('Card locked. Could not refresh Cut Lab.'));
    expect(document.querySelectorAll('#cut-lab-section-kept .cutlab-cuts-made__row')).toHaveLength(0);
    expect(poolLock('Counterspell').checked).toBe(true);
    expect(poolLock('Island').checked).toBe(true);
    pending.resolve(responseWithProposal('Stale proposal'));
    await pending.promise;
  });

  it('removes a locked non-proposal row and shows a dismissible error in its section on failure', async () => {
    fixture({ rowCard: 'Island' });
    const fetchMock = vi.fn().mockRejectedValue(new Error('network failed'));
    vi.stubGlobal('fetch', fetchMock);
    const section = document.querySelector('#cut-lab-section-kept')!;

    section.querySelector<HTMLButtonElement>('[data-cut-lab-row-lock]:not([hidden])')?.click();

    expect(fetchMock).toHaveBeenCalledOnce();
    await vi.waitFor(() => expect(section.querySelector('[role="alert"]')).not.toBeNull());
    expect(section.querySelector('[data-cut-lab-row-lock]')).toBeNull();
    expect(poolLock('Island').checked).toBe(true);
    const alert = section.querySelector('[role="alert"]')!;
    expect(alert.textContent).toMatch(/refresh/i);
    alert.querySelector<HTMLButtonElement>('button')!.click();
    expect(section.querySelector('[role="alert"]')).toBeNull();
  });
});

describe('Cut Lab locks during an adjust request', () => {
  const holdAdjust = () => {
    fixture({ endpoint: '/api/cut-lab/refresh', packageContainer: true });
    const form = document.createElement('form');
    form.setAttribute('data-cut-lab-adjust-form', '');
    form.innerHTML = '<input name="CutLabStateJson"><input name="CardName" value="Island"><input name="Delta" value="1"><button type="submit">Adjust</button>';
    form.querySelector<HTMLInputElement>('[name="CutLabStateJson"]')!.value = stateInput().value;
    document.body.append(form);
    const pending = deferredResponse<Response>();
    const fetchMock = vi.fn().mockImplementation((url: string) =>
      url === '/api/cut-lab/adjust' ? pending.promise : Promise.reject(new Error('unexpected refresh')));
    vi.stubGlobal('fetch', fetchMock);
    const before = stateInput().value;
    form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(fetchMock.mock.calls[0][0]).toBe('/api/cut-lab/adjust');
    return {
      before,
      fetchMock,
      async release() {
        pending.resolve(new Response(null, { status: 500 }));
        await vi.waitFor(() => expect(form.querySelector('button')!.disabled).toBe(false));
      },
    };
  };

  const expectUnchanged = (held: ReturnType<typeof holdAdjust>) => {
    expect(poolLock('Counterspell').checked).toBe(false);
    expect(stateInput().value).toBe(held.before);
    expect(held.fetchMock).toHaveBeenCalledTimes(1);
  };

  let held: ReturnType<typeof holdAdjust> | undefined;

  afterEach(async () => {
    await held?.release();
    held = undefined;
  });

  it.each(paths)('%s during a mutation reverts locks and keeps state', (_path, lock) => {
    held = holdAdjust();
    lock();
    expectUnchanged(held);
    const toggle = document.querySelector<HTMLInputElement>('#package-toggle')!;
    expect(toggle.checked).toBe(false);
    expect(toggle.indeterminate).toBe(false);
  });

  it('DeletePackage_MutationInFlight_NoConfirmNoRemoval', async () => {
    held = holdAdjust();
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(true);
    try {
      document.querySelector<HTMLButtonElement>('[data-cut-lab-package-delete]')!.click();
      expect(confirm).not.toHaveBeenCalled();
      expect(document.querySelector('[data-cut-lab-package-id="pkg"]')).not.toBeNull();
      expect(document.querySelector('[data-cut-lab-package-card="Counterspell"] option[value="pkg"]')).not.toBeNull();
      expectUnchanged(held);
    } finally {
      confirm.mockRestore();
    }
  });

  it('PoolLockToggle_AfterMutationSettles_LocksNormally', async () => {
    held = holdAdjust();
    changeLock(poolLock('Counterspell'), true);
    expectUnchanged(held);
    const settled = held;
    await settled.release();
    held = undefined;
    changeLock(poolLock('Counterspell'), true);
    expect(JSON.parse(stateInput().value).pool).toContainEqual(expect.objectContaining({ name: 'Counterspell', isLocked: true }));
    expect(settled.fetchMock.mock.calls[1][0]).toBe('/api/cut-lab/refresh');
  });
});

describe('Cut Lab lock controls during mutations', () => {
  type MutationKind = 'whatifPreview' | 'whatifCommit' | 'planApply' | 'adjust' | 'roleOverride' | 'decision' | 'restart';

  const start = (kind: MutationKind): void => {
    if (kind === 'decision' || kind === 'restart') {
      if (kind === 'restart') vi.stubGlobal('confirm', vi.fn(() => true));
      submit((kind === 'decision' ? proposal() : restartForm()).querySelector<HTMLButtonElement>('button[type="submit"]')!);
      return;
    }
    if (kind === 'planApply') {
      document.body.insertAdjacentHTML('beforeend', '<div data-cut-lab-plan-panel><input type="checkbox" name="PlanStrategies" value="control"></div>');
      document.querySelector<HTMLInputElement>('[name="PlanStrategies"]')!.click();
      return;
    }
    const form = document.createElement('form');
    if (kind === 'adjust') {
      form.setAttribute('data-cut-lab-adjust-form', '');
      form.innerHTML = '<input name="CutLabStateJson"><input name="CardName" value="Island"><input name="Delta" value="1"><button type="submit">Adjust</button>';
    } else if (kind === 'roleOverride') {
      const block = document.createElement('div');
      block.setAttribute('data-cut-lab-role-block', '');
      document.body.append(block);
      block.append(form);
      form.setAttribute('data-cut-lab-role-override-form', '');
      form.innerHTML = '<input name="CardName" value="Island"><button type="submit" value="Reset">Reset</button>';
    } else {
      form.setAttribute('data-cut-lab-whatif-form', '');
      form.innerHTML = `<input name="CutLabStateJson"><select data-cut-lab-whatif-card-out><option>Island</option></select>
        <select data-cut-lab-whatif-card-in><option>Counterspell</option></select>
        <button type="submit" value="${kind === 'whatifPreview' ? 'preview' : 'keep'}">Swap</button>`;
    }
    if (!form.isConnected) document.body.append(form);
    submit(form.querySelector<HTMLButtonElement>('button')!);
  };

  const mount = (): HTMLButtonElement => {
    fixture();
    const button = document.createElement('button');
    button.setAttribute('data-cut-lab-package-delete', 'pkg');
    document.body.append(button);
    return button;
  };

  it.each(['whatifPreview', 'whatifCommit', 'planApply', 'adjust', 'roleOverride', 'decision', 'restart'] as const)(
    'LockControls_%s_InFlight_DisabledThenRestored', async kind => {
      const packageDelete = mount();
      addFloorLock();
      const pending = deferredResponse<unknown>();
      const fetchMock = vi.fn().mockReturnValue(pending.promise);
      vi.stubGlobal('fetch', fetchMock);
      start(kind);
      expect(fetchMock).toHaveBeenCalledTimes(1);
      try {
        expect.soft(poolLock('Island').disabled).toBe(true);
        expect.soft(packageDelete.disabled).toBe(true);
      } finally {
        pending.resolve(kind === 'roleOverride'
          ? { ok: true, json: async () => ({ unchanged: true }) }
          : responseWithProposal('Next card'));
        await vi.waitFor(() => expect(poolLock('Island').disabled).toBe(false));
      }
      expect(packageDelete.disabled).toBe(false);
      expect(document.querySelector<HTMLButtonElement>('[data-cut-lab-floor-lock-role]')!.disabled).toBe(true);
    });

  it('LockControls_MutationFails_ControlsRestored', async () => {
    const packageDelete = mount();
    let reject!: (reason: Error) => void;
    const pending = new Promise<Response>((_, fail) => { reject = fail; });
    vi.stubGlobal('fetch', vi.fn().mockReturnValue(pending));
    start('adjust');
    expect.soft(poolLock('Island').disabled).toBe(true);
    expect.soft(packageDelete.disabled).toBe(true);
    reject(new Error('network failure'));
    await vi.waitFor(() => expect(poolLock('Island').disabled).toBe(false));
    expect(packageDelete.disabled).toBe(false);
  });

  it('CardModalLockButton_MutationInFlight_Disabled', async () => {
    mount();
    document.body.insertAdjacentHTML('beforeend', `<dialog id="cutlab-card-modal" open>
      <h2 id="cutlab-card-modal-title"></h2><p data-cutlab-modal-oracle></p>
      <div class="cutlab-card-modal__actions"></div></dialog>
      <button data-cutlab-card-open="Island">Open</button>`);
    document.querySelector<HTMLButtonElement>('[data-cutlab-card-open="Island"]')!.click();
    const modalLock = document.querySelector<HTMLButtonElement>('[data-cutlab-modal-lock]')!;
    expect(modalLock.disabled).toBe(false);
    const pending = deferredResponse<unknown>();
    vi.stubGlobal('fetch', vi.fn().mockReturnValue(pending.promise));
    start('adjust');
    expect.soft(modalLock.disabled).toBe(true);
    pending.resolve(responseWithProposal('Next card'));
    await vi.waitFor(() => expect(modalLock.disabled).toBe(false));
    expect(modalLock.textContent).toBe('Lock');
  });
});
