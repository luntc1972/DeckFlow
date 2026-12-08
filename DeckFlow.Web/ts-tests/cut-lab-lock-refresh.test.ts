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
  const errorCopy = "Couldn't apply lock — try again.";
  const assertReverted = (before: string): void => {
    expect(stateInput().value).toBe(before);
    expect(proposal().querySelector<HTMLInputElement>('input[name="CutLabStateJson"]')!.value).toBe(before);
    expect(poolLock('Counterspell').checked).toBe(false);
    expect(document.querySelector('[data-cut-lab-lock-refresh-error][role="alert"]')?.textContent).toBe(errorCopy);
  };

  it.each([
    ['NetworkError_RevertsStateCheckboxAndShowsError', () => Promise.reject(new Error('network failed'))],
    ['Non200_Reverts', () => Promise.resolve({ ok: false })],
    ['MissingState_Reverts', () => Promise.resolve({ ok: true, json: async () => ({ patch: {} }) })],
  ])('LockRefresh_%s', async (_name, fetchResponse) => {
    fixture();
    const before = stateInput().value;
    vi.stubGlobal('fetch', vi.fn(fetchResponse));
    changeLock(poolLock('Counterspell'), true);
    await vi.waitFor(() => assertReverted(before));
  });

  it('LockRefresh_PoolLockFails_ErrorRenderedNextToTrigger', async () => {
    fixture();
    const trigger = poolLock('Counterspell');
    const label = document.createElement('label');
    trigger.before(label);
    label.append(trigger);
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: false }));

    changeLock(trigger, true);

    await vi.waitFor(() => {
      const alert = label.nextElementSibling;
      expect(alert?.matches('[data-cut-lab-lock-refresh-error].cutlab-degradation-note[role="alert"]')).toBe(true);
      expect(alert?.textContent).toBe(errorCopy);
      expect(document.querySelectorAll('[data-cut-lab-lock-refresh-error]')).toHaveLength(1);
      expect(proposal().querySelector('[role="alert"]')).toBeNull();
    });
  });

  it('LockRefresh_ErrorClearedOnNextLockChange', async () => {
    fixture();
    const trigger = poolLock('Counterspell');
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: false }));

    changeLock(trigger, true);
    await vi.waitFor(() => expect(trigger.nextElementSibling?.matches('[data-cut-lab-lock-refresh-error]')).toBe(true));

    changeLock(poolLock('Island'), true);
    expect(document.querySelector('[data-cut-lab-lock-refresh-error]')).toBeNull();
    expect(poolLock('Island').checked).toBe(true);
  });

  it('LockRefresh_Timeout_Reverts', async () => {
    fixture();
    const before = stateInput().value;
    vi.useFakeTimers();
    try {
      vi.stubGlobal('fetch', vi.fn((_url: string, init: RequestInit) => new Promise((_resolve, reject) => {
        init.signal!.addEventListener('abort', () => reject(new DOMException('Aborted', 'AbortError')));
      })));
      changeLock(poolLock('Counterspell'), true);
      await vi.advanceTimersByTimeAsync(20001);
      assertReverted(before);
      expect(poolLock('Counterspell').disabled).toBe(false);
    } finally {
      vi.useRealTimers();
    }
  });

  it('LockRefresh_PackageToggleFails_AllMembersAndPackageStateRestored', async () => {
    fixture({ packageContainer: true });
    const island = poolLock('Island');
    const select = document.querySelector<HTMLSelectElement>('[data-cut-lab-package-card="Island"]')!;
    select.innerHTML = '<option value="pkg">Package</option>';
    select.dispatchEvent(new Event('change', { bubbles: true }));
    changeLock(island, true);
    const toggle = document.querySelector<HTMLInputElement>('#package-toggle')!;
    const before = stateInput().value;
    const members = [poolLock('Counterspell'), island];
    const memberStates = members.map(member => member.checked);
    const packageState = [toggle.checked, toggle.indeterminate];
    expect(memberStates).toEqual([false, true]);
    expect(packageState).toEqual([false, true]);
    vi.stubGlobal('fetch', vi.fn().mockRejectedValue(new Error('network failed')));
    changeLock(toggle, true);
    await vi.waitFor(() => expect(stateInput().value).toBe(before));
    expect(members.map(member => member.checked)).toEqual(memberStates);
    expect([toggle.checked, toggle.indeterminate]).toEqual(packageState);
  });

  it('LockRefresh_RoleLockAllFails_AriaPressedRestored', async () => {
    fixture();
    const button = document.querySelector<HTMLButtonElement>('[data-cut-lab-lock-role]')!;
    const before = stateInput().value;
    poolLock('Island').closest('tr')!.dataset.cutLabRole = 'interaction-targeted';
    const pressed = button.getAttribute('aria-pressed');
    vi.stubGlobal('fetch', vi.fn().mockRejectedValue(new Error('network failed')));
    button.click();
    expect(poolLock('Island').checked).toBe(true);
    await vi.waitFor(() => assertReverted(before));
    expect(poolLock('Island').checked).toBe(false);
    expect(button.getAttribute('aria-pressed')).toBe(pressed);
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

  });

  it.each([
    ['kept', 'Rejected', false],
    ['kept', 'Rejected', true],
    ['deferred', 2, false],
    ['deferred', 2, true],
  ] as const)('preserves %s list after a failed pool lock refresh (%s, initially locked: %s)', async (sectionKind, kind, initiallyLocked) => {
    mountSoftKeepFixture({ sectionKind, kind, initiallyLocked, proposalPanel: true });
    const row = () => document.querySelector(`#cut-lab-section-${sectionKind} .cutlab-cuts-made__row`);
    const fetchMock = vi.fn().mockRejectedValue(new Error('network failed'));
    vi.stubGlobal('fetch', fetchMock);

    const before = stateInput().value;
    const previousRow = row();
    changeLock(poolLock('Island'), !initiallyLocked);
    expect(fetchMock).toHaveBeenLastCalledWith('/api/cut-lab/refresh', expect.anything());
    await vi.waitFor(() => expect(stateInput().value).toBe(before));
    expect(poolLock('Island').checked).toBe(initiallyLocked);
    expect(row()).toBe(previousRow);
    expect(document.querySelector('[data-cut-lab-lock-refresh-error][role="alert"]')?.textContent).toBe(errorCopy);
  });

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



  it('RowLock_RefreshFails_RowStaysUnlockedWithDismissibleError', async () => {
    fixture({ rowCard: 'Island' });
    const fetchMock = vi.fn().mockRejectedValue(new Error('network failed'));
    vi.stubGlobal('fetch', fetchMock);
    const section = document.querySelector('#cut-lab-section-kept')!;

    section.querySelector<HTMLButtonElement>('[data-cut-lab-row-lock]:not([hidden])')?.click();

    expect(fetchMock).toHaveBeenCalledOnce();
    await vi.waitFor(() => expect(section.querySelector('[role="alert"]')).not.toBeNull());
    expect(section.querySelector('[data-cut-lab-row-lock]')).not.toBeNull();
    expect(poolLock('Island').checked).toBe(false);
    const alert = section.querySelector('[role="alert"]')!;
    expect(alert.firstChild?.textContent).toBe(errorCopy);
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

  it.each(paths)('LockRefresh_%s_TriggerBusyUntilSettled', async (path, lock) => {
    mount();
    const selectors: Record<string, string> = {
      'pool checkbox': '[data-cut-lab-lock-card="Counterspell"]',
      'package lock': '#package-toggle',
      'role Lock all': '[data-cut-lab-lock-role]',
      'proposal Lock': '[data-cut-lab-proposal-lock]',
      'Kept/Deferred row Lock': '[data-cut-lab-row-lock]',
    };
    const trigger = document.querySelector<HTMLElement>(selectors[path])!;
    const pending = deferredResponse();
    vi.stubGlobal('fetch', vi.fn().mockReturnValue(pending.promise));
    lock();
    try {
      expect(trigger.getAttribute('aria-busy')).toBe('true');
    } finally {
      pending.resolve(responseWithProposal('Next card'));
      await vi.waitFor(() => expect(proposal().dataset.cutLabCard).toBe('Next card'));
    }
    expect(trigger.hasAttribute('aria-busy')).toBe(false);
  });

  it('LockRefresh_Pending_LockControlsAndPackageDeleteDisabled', async () => {
    const packageDelete = mount();
    const trigger = poolLock('Counterspell');
    const pending = deferredResponse();
    vi.stubGlobal('fetch', vi.fn().mockReturnValue(pending.promise));
    changeLock(trigger, true);
    try {
      expect.soft(poolLock('Island').disabled).toBe(true);
      expect.soft(packageDelete.disabled).toBe(true);
      expect.soft(trigger.getAttribute('aria-busy')).toBe('true');
    } finally {
      pending.resolve(responseWithProposal('Next card'));
      await vi.waitFor(() => expect(proposal().dataset.cutLabCard).toBe('Next card'));
    }
    expect(poolLock('Island').disabled).toBe(false);
    expect(packageDelete.disabled).toBe(false);
    expect(trigger.hasAttribute('aria-busy')).toBe(false);
  });

  it.each(['whatifPreview', 'whatifCommit', 'planApply', 'adjust', 'roleOverride'] as const)(
    '%s_DuringLockRefresh_DoesNotStart', async kind => {
      mount();
      const pending = deferredResponse();
      const fetchMock = vi.fn().mockReturnValue(pending.promise);
      vi.stubGlobal('fetch', fetchMock);
      changeLock(poolLock('Counterspell'), true);
      try {
        start(kind);
        expect(fetchMock).toHaveBeenCalledTimes(1);
      } finally {
        pending.resolve(responseWithProposal('Next card'));
        await vi.waitFor(() => expect(poolLock('Counterspell').disabled).toBe(false));
      }
    });

  it('PlanApply_DuringLockRefresh_PanelRestoredNoRequest', async () => {
    mount();
    const pending = deferredResponse();
    const fetchMock = vi.fn().mockReturnValue(pending.promise);
    vi.stubGlobal('fetch', fetchMock);
    changeLock(poolLock('Counterspell'), true);
    try {
      start('planApply');
      expect.soft(document.querySelector<HTMLInputElement>('[name="PlanStrategies"]')!.checked).toBe(false);
      expect.soft(fetchMock).toHaveBeenCalledTimes(1);
    } finally {
      pending.resolve(responseWithProposal('Next card'));
      await vi.waitFor(() => expect(poolLock('Counterspell').disabled).toBe(false));
    }
  });

  it('LockRefresh_SecondLockClickWhilePending_RevertedAndSingleRequest', async () => {
    mount();
    const pending = deferredResponse();
    const fetchMock = vi.fn().mockReturnValue(pending.promise);
    vi.stubGlobal('fetch', fetchMock);
    changeLock(poolLock('Counterspell'), true);
    const firstSignal = fetchMock.mock.calls[0][1].signal as AbortSignal;
    const before = stateInput().value;
    try {
      poolLock('Island').disabled = false;
      changeLock(poolLock('Island'), true);
      expect.soft(poolLock('Island').checked).toBe(false);
      expect.soft(stateInput().value).toBe(before);
      expect.soft(fetchMock).toHaveBeenCalledTimes(1);
      expect.soft(firstSignal.aborted).toBe(false);
    } finally {
      pending.resolve(responseWithProposal('Next card'));
    }
    await vi.waitFor(() => expect(proposal().dataset.cutLabCard).toBe('Next card'));
  });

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

  it.each([
    ['LockControls_OverlappingMutations_PreviewSettlesFirst_RestoredAfterLast', true],
    ['LockControls_OverlappingMutations_DecisionSettlesFirst_RestoredAfterLast', false],
  ] as const)('%s', async (_name, previewFirst) => {
    const packageDelete = mount();
    const preview = deferredResponse();
    const decision = deferredResponse();
    const fetchMock = vi.fn().mockReturnValueOnce(preview.promise).mockReturnValueOnce(decision.promise);
    vi.stubGlobal('fetch', fetchMock);
    start('whatifPreview');
    const previewForm = document.querySelector<HTMLFormElement>('[data-cut-lab-whatif-form]')!;
    start('decision');
    expect(fetchMock).toHaveBeenCalledTimes(2);
    const expectDisabled = (disabled: boolean): void => {
      expect.soft(poolLock('Island').disabled).toBe(disabled);
      expect.soft(packageDelete.disabled).toBe(disabled);
    };
    const settlePreview = async (): Promise<void> => {
      preview.resolve(responseWithProposal('Preview card'));
      await vi.waitFor(() => expect(previewForm.hasAttribute('aria-busy')).toBe(false));
    };
    const settleDecision = async (): Promise<void> => {
      decision.resolve(responseWithProposal('Decision card'));
      await vi.waitFor(() => expect(proposal().dataset.cutLabCard).toBe('Decision card'));
    };
    expectDisabled(true);
    if (previewFirst) {
      await settlePreview();
      expectDisabled(true);
      await settleDecision();
    } else {
      await settleDecision();
      expectDisabled(true);
      await settlePreview();
    }
    expectDisabled(false);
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
