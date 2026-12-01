import { afterEach, beforeAll, describe, expect, it, vi } from 'vitest';
import '../wwwroot/ts/cut-lab';

interface CutLabStateSnapshot {
  pool: Array<{
    name: string;
    isLocked: boolean;
  }>;
}

let showModalSpy: ReturnType<typeof vi.fn>;
let closeSpy: ReturnType<typeof vi.fn>;

beforeAll(() => {
  showModalSpy = vi.fn(function showModal(this: HTMLDialogElement) {
    this.setAttribute('open', '');
  });
  closeSpy = vi.fn(function close(this: HTMLDialogElement) {
    this.removeAttribute('open');
  });

  Object.defineProperty(HTMLDialogElement.prototype, 'showModal', {
    configurable: true,
    value: showModalSpy,
  });

  Object.defineProperty(HTMLDialogElement.prototype, 'close', {
    configurable: true,
    value: closeSpy,
  });
});

afterEach(() => {
  document.body.innerHTML = '';
  vi.unstubAllGlobals();
  showModalSpy.mockClear();
  closeSpy.mockClear();
});

const buildFixture = (withProposal = false): void => {
  document.body.innerHTML = `
    <form data-cache-key="cut-lab">
      <input type="hidden" name="CutLabStateJson" value="" />
      <input type="hidden" name="CutLabStateJson" value="" />
      <input type="radio" name="Bracket" value="3" checked />
      <input type="radio" name="PlayExperience" value="Focused" checked />
      <table>
        <tbody>
          <tr data-cut-lab-card="Counterspell" data-cut-lab-type-line="Instant" data-cut-lab-role="interaction-targeted" data-cut-lab-quantity="1" data-cut-lab-commander="false">
            <td data-label="Lock"><input type="checkbox" data-cut-lab-lock-card="Counterspell" /></td>
            <td data-label="Card">
              <button type="button" data-cutlab-card-open="Counterspell">Counterspell</button>
            </td>
            <td data-label="Package">
              <select data-cut-lab-package-card="Counterspell"><option value="">Unlocked pool</option></select>
            </td>
          </tr>
          <tr data-cut-lab-card="Atraxa, Praetors' Voice" data-cut-lab-type-line="Legendary Creature — Angel Horror" data-cut-lab-role="commander" data-cut-lab-quantity="1" data-cut-lab-commander="true">
            <td data-label="Lock"><input type="checkbox" data-cut-lab-lock-card="Atraxa, Praetors' Voice" checked disabled /></td>
            <td data-label="Card">
              <button type="button" data-cutlab-card-open="Atraxa, Praetors' Voice">Atraxa, Praetors' Voice</button>
            </td>
            <td data-label="Package">
              <select data-cut-lab-package-card="Atraxa, Praetors' Voice"><option value="">Unlocked pool</option></select>
            </td>
          </tr>
          <tr data-cut-lab-card="Mystery Card" data-cut-lab-type-line="Artifact" data-cut-lab-role="" data-cut-lab-quantity="1" data-cut-lab-commander="false">
            <td data-label="Lock"><input type="checkbox" data-cut-lab-lock-card="Mystery Card" /></td>
            <td data-label="Card">
              <button type="button" data-cutlab-card-open="Mystery Card">Mystery Card</button>
            </td>
            <td data-label="Package">
              <select data-cut-lab-package-card="Mystery Card"><option value="">Unlocked pool</option></select>
            </td>
          </tr>
        </tbody>
      </table>
      <div class="kb-chip-area__chips">
        <button type="button" class="kb-chip cutlab-role-chip" data-cut-lab-chip-card="Counterspell" data-cutlab-card-open="Counterspell" aria-pressed="false">
          Counterspell
        </button>
      </div>
    </form>
    <script type="application/json" id="cutlab-card-text-data">{"Counterspell":{"typeLine":"Instant","manaCost":"{U}{U}","setCode":"TMP","collectorNumber":"55","oracleText":"Counter target spell.","comboContext":"Infinite cards"},"Atraxa, Praetors' Voice":{"typeLine":"Legendary Creature — Angel Horror","manaCost":"{G}{W}{U}{B}","oracleText":"Flying, vigilance, deathtouch, lifelink","power":"4","toughness":"4"}}</script>
    <dialog id="cutlab-card-modal" class="cutlab-card-modal" aria-labelledby="cutlab-card-modal-title">
      <div class="cutlab-card-modal__panel">
        <h2 id="cutlab-card-modal-title"></h2>
        <div class="cutlab-card-modal__body">
          <p data-cutlab-modal-meta></p>
          <p data-cutlab-modal-castability hidden></p>
          <p data-cutlab-modal-oracle></p>
          <p data-cutlab-modal-combo></p>
        </div>
        <div class="cutlab-card-modal__actions">
          <button type="button" data-cutlab-modal-lock></button>
          <button type="button" data-cutlab-modal-close>Close</button>
        </div>
      </div>
    </dialog>
  `;

  if (withProposal) {
    document.body.insertAdjacentHTML('beforeend', `
      <div class="cutlab-proposal" data-cut-lab-card="Counterspell">
        <div class="cutlab-proposal--pinned">
          <div class="cutlab-proposal__pinned-actions">
            ${['accept', 'reject', 'defer'].map(decision => `
              <form data-cut-lab-decide-form><button type="submit" class="cutlab-decision-btn--${decision}">${decision}</button></form>
            `).join('')}
          </div>
        </div>
        <div class="cutlab-proposal__body">Evidence and metrics</div>
      </div>
    `);
  }

  document.dispatchEvent(new Event('DOMContentLoaded'));
};

describe('cut-lab card modal', () => {
  it('posts the dialog lock and renders the next proposal from refresh', async () => {
    buildFixture(true);
    const fetchMock = vi.fn().mockResolvedValue({
      ok: true,
      json: async () => ({
        patch: {
          cutLabStateJson: '{}',
          currentCount: 101,
          cardsRemaining: 1,
          canBuildExport: false,
          whatifCardOutOptions: [],
          whatifCardInOptions: [],
          quantityTuners: [],
          addableBasics: [],
          floorWarnings: [],
          cutsMade: [],
          nextProposal: { isTerminal: false, cardName: 'Next card', roundKey: 'round-1', roundLabel: 'Round 1', findingChips: [], findingSummary: '' },
        },
      }),
    });
    vi.stubGlobal('fetch', fetchMock);
    document.querySelector<HTMLButtonElement>('[data-cutlab-card-open="Counterspell"]')!.click();
    document.querySelector<HTMLButtonElement>('[data-cutlab-modal-lock]')!.click();

    expect(fetchMock).toHaveBeenCalledWith('/api/cut-lab/refresh', expect.objectContaining({ method: 'POST' }));
    const { cutLabStateJson } = JSON.parse(fetchMock.mock.calls[0][1].body);
    expect((JSON.parse(cutLabStateJson) as CutLabStateSnapshot).pool)
      .toContainEqual(expect.objectContaining({ name: 'Counterspell', isLocked: true }));
    await vi.waitFor(() => expect(document.querySelector('.cutlab-proposal')?.getAttribute('data-cut-lab-card')).toBe('Next card'));
  });

  it('disables proposal decisions and shows the lock message when dialog refresh fails, then restores decisions on unlock', async () => {
    buildFixture(true);
    const fetchMock = vi.fn().mockRejectedValue(new Error('network failed'));
    vi.stubGlobal('fetch', fetchMock);
    document.querySelector<HTMLButtonElement>('[data-cutlab-card-open="Counterspell"]')!.click();
    const lockButton = document.querySelector<HTMLButtonElement>('[data-cutlab-modal-lock]')!;
    const proposal = document.querySelector<HTMLElement>('.cutlab-proposal')!;
    const buttons = proposal.querySelectorAll<HTMLButtonElement>('button[type="submit"]');
    expect(buttons).toHaveLength(3);

    lockButton.click();

    expect(fetchMock).toHaveBeenCalledOnce();
    await vi.waitFor(() => expect(proposal.querySelector('[data-cut-lab-decision-error]')).not.toBeNull());
    buttons.forEach(button => expect(button.disabled).toBe(true));
    const message = proposal.querySelector<HTMLElement>('[data-cut-lab-decision-error]')!;
    expect(message).not.toBeNull();
    expect(message.textContent).toBe('Counterspell is locked. Unlock it before deciding.');
    expect(message.hidden).toBe(false);
    expect(message.classList.contains('hidden')).toBe(false);

    lockButton.click();

    expect(fetchMock).toHaveBeenCalledOnce();
    buttons.forEach(button => expect(button.disabled).toBe(false));
    expect(proposal.querySelector('[data-cut-lab-decision-error]')).toBeNull();
  });

  it('places the lock alert immediately after decisions and before evidence on refresh failure', async () => {
    buildFixture(true);
    const fetchMock = vi.fn().mockResolvedValue({ ok: false });
    vi.stubGlobal('fetch', fetchMock);
    const checkbox = document.querySelector<HTMLInputElement>('[data-cut-lab-lock-card="Counterspell"]')!;
    checkbox.checked = true;
    checkbox.dispatchEvent(new Event('change', { bubbles: true }));

    expect(fetchMock).toHaveBeenCalledOnce();
    await vi.waitFor(() => expect(document.querySelector('[data-cut-lab-decision-error]')).not.toBeNull());
    const pinned = document.querySelector('.cutlab-proposal--pinned')!;
    const message = document.querySelector('[data-cut-lab-decision-error]')!;
    expect(pinned.nextElementSibling).toBe(message);
    expect(message.getAttribute('role')).toBe('alert');
    expect(message.nextElementSibling?.classList.contains('cutlab-proposal__body')).toBe(true);
  });

  it('opens from a trigger, populates the dialog, and toggles the canonical pool lock state', () => {
    buildFixture();
    const fetchMock = vi.fn();
    vi.stubGlobal('fetch', fetchMock);

    const trigger = document.querySelector<HTMLButtonElement>('button[data-cut-lab-chip-card="Counterspell"]');
    const title = document.getElementById('cutlab-card-modal-title');
    const meta = document.querySelector<HTMLElement>('[data-cutlab-modal-meta]');
    const oracle = document.querySelector<HTMLElement>('[data-cutlab-modal-oracle]');
    const lockButton = document.querySelector<HTMLButtonElement>('[data-cutlab-modal-lock]');
    const closeButton = document.querySelector<HTMLButtonElement>('[data-cutlab-modal-close]');
    const checkbox = document.querySelector<HTMLInputElement>('input[data-cut-lab-lock-card="Counterspell"]');

    trigger?.click();

    expect(showModalSpy).toHaveBeenCalledTimes(1);
    expect(title?.textContent).toBe('Counterspell');
    expect(meta?.textContent).toBe('Instant · {U}{U} · TMP #55');
    expect(oracle?.textContent).toContain('Counter target spell.');
    expect(lockButton?.textContent).toBe('Lock');
    expect(checkbox?.checked).toBe(false);

    lockButton?.click();

    expect(checkbox?.checked).toBe(true);
    expect(lockButton?.textContent).toBe('Unlock');
    expect(fetchMock).not.toHaveBeenCalled();

    Array.from(document.querySelectorAll<HTMLInputElement>('input[name="CutLabStateJson"]')).forEach(input => {
      const parsed = JSON.parse(input.value) as CutLabStateSnapshot;
      expect(parsed.pool.find(card => card.name === 'Counterspell')?.isLocked).toBe(true);
    });

    closeButton?.click();

    expect(closeSpy).toHaveBeenCalledTimes(1);
  });

  it('renders the castability line when popup data includes cmc and cast rate', () => {
    document.body.innerHTML = `
      <form data-cache-key="cut-lab">
        <input type="hidden" name="CutLabStateJson" value="" />
        <input type="radio" name="Bracket" value="3" checked />
        <input type="radio" name="PlayExperience" value="Focused" checked />
        <table>
          <tbody>
            <tr data-cut-lab-card="Counterspell" data-cut-lab-type-line="Instant" data-cut-lab-role="interaction-targeted" data-cut-lab-quantity="1" data-cut-lab-commander="false">
              <td data-label="Lock"><input type="checkbox" data-cut-lab-lock-card="Counterspell" /></td>
              <td data-label="Card">
                <button type="button" data-cutlab-card-open="Counterspell">Counterspell</button>
              </td>
              <td data-label="Package">
                <select data-cut-lab-package-card="Counterspell"><option value="">Unlocked pool</option></select>
              </td>
            </tr>
            <tr data-cut-lab-card="Command Tower" data-cut-lab-type-line="Land" data-cut-lab-role="lands" data-cut-lab-quantity="1" data-cut-lab-commander="false">
              <td data-label="Lock"><input type="checkbox" data-cut-lab-lock-card="Command Tower" /></td>
              <td data-label="Card">
                <button type="button" data-cutlab-card-open="Command Tower">Command Tower</button>
              </td>
              <td data-label="Package">
                <select data-cut-lab-package-card="Command Tower"><option value="">Unlocked pool</option></select>
              </td>
            </tr>
          </tbody>
        </table>
      </form>
      <script type="application/json" id="cutlab-card-text-data">{"Counterspell":{"typeLine":"Instant","manaCost":"{U}{U}","oracleText":"Counter target spell.","cmc":2,"castPercent":82},"Command Tower":{"typeLine":"Land","oracleText":"Add one mana of any color in your commander's color identity."}}</script>
      <dialog id="cutlab-card-modal" class="cutlab-card-modal" aria-labelledby="cutlab-card-modal-title">
        <div class="cutlab-card-modal__panel">
          <h2 id="cutlab-card-modal-title"></h2>
          <div class="cutlab-card-modal__body">
            <p data-cutlab-modal-meta></p>
            <p data-cutlab-modal-castability hidden></p>
            <p data-cutlab-modal-oracle></p>
          </div>
          <div class="cutlab-card-modal__actions">
            <button type="button" data-cutlab-modal-lock></button>
            <button type="button" data-cutlab-modal-close>Close</button>
          </div>
        </div>
      </dialog>
    `;

    document.dispatchEvent(new Event('DOMContentLoaded'));

    const castability = document.querySelector<HTMLElement>('[data-cutlab-modal-castability]');
    document.querySelector<HTMLButtonElement>('button[data-cutlab-card-open="Counterspell"]')?.click();

    expect(castability?.textContent).toBe('CMC 2 · Cast by turn 2: 82% at your current pool size');
    expect(castability?.hidden).toBe(false);

    document.querySelector<HTMLButtonElement>('button[data-cutlab-card-open="Command Tower"]')?.click();

    expect(castability?.hidden).toBe(true);
  });

  it('renders the missing-data fallback and disables the modal lock button for commander cards', () => {
    buildFixture();

    const mysteryTrigger = document.querySelector<HTMLButtonElement>('button[data-cutlab-card-open="Mystery Card"]');
    const commanderTrigger = document.querySelector<HTMLButtonElement>('button[data-cutlab-card-open="Atraxa, Praetors\\\' Voice"]');
    const meta = document.querySelector<HTMLElement>('[data-cutlab-modal-meta]');
    const oracle = document.querySelector<HTMLElement>('[data-cutlab-modal-oracle]');
    const lockButton = document.querySelector<HTMLButtonElement>('[data-cutlab-modal-lock]');

    mysteryTrigger?.click();

    expect(meta?.textContent).not.toContain('/');
    expect(oracle?.textContent).toBe('No card text available.');
    expect(lockButton?.disabled).toBe(false);

    commanderTrigger?.click();

    expect(meta?.textContent).toBe('Legendary Creature — Angel Horror · {G}{W}{U}{B} · 4/4');
    expect(lockButton?.disabled).toBe(true);
    expect(lockButton?.textContent).toBe('Locked');
  });
});
