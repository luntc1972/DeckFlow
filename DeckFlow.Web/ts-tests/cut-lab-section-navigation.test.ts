import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import '../wwwroot/ts/cut-lab';

const scrollIntoView = vi.fn();
const scrollTo = vi.fn();
const frames: FrameRequestCallback[] = [];

const expectDeferredScrollTo = (target: HTMLElement, behavior: ScrollBehavior = 'smooth'): void => {
  vi.spyOn(target, 'getBoundingClientRect').mockReturnValue(new DOMRect(0, 375, 0, 0));
  expect(scrollTo).not.toHaveBeenCalled();
  frames.shift()!(0);
  expect(scrollTo).not.toHaveBeenCalled();
  frames.shift()!(16);
  expect(scrollTo).toHaveBeenCalledWith({ top: 375, behavior });
};

const section = (name: string): HTMLDetailsElement =>
  document.querySelector<HTMLDetailsElement>('#cut-lab-section-' + name)!;
const tab = (step: number): HTMLButtonElement =>
  document.querySelector<HTMLButtonElement>('[data-cut-lab-step="' + step + '"]')!;
const navigation = (): HTMLElement => document.querySelector('nav[aria-label="Sections"]')!;
const entries = (): HTMLButtonElement[] => Array.from(navigation().querySelectorAll('button'));
const entry = (label: string): HTMLButtonElement => {
  const button = entries().find(button => button.textContent === label);
  expect(button, label).toBeDefined();
  return button!;
};
const labels = (): string[] => entries().map(button => button.textContent!);

const initialize = (activeStep: number, disabledStep?: number): void => {
  document.body.innerHTML = `
    <form data-cache-key="cut-lab">
      <div class="cutlab-step-rail">
        <div class="prompt-step-nav" role="tablist">
          ${[1, 2, 3, 4, 5].map(step => `
            <button type="button" role="tab" data-cut-lab-step="${step}"
              aria-selected="${step === activeStep}" aria-disabled="${step === disabledStep}" aria-controls="cut-lab-step-panel-${step}">Step ${step}</button>
          `).join('')}
        </div>
        <nav class="cutlab-section-nav" aria-label="Sections"></nav>
        <button type="button" data-cut-lab-sections-open aria-controls="cut-lab-sections">Sections</button>
      </div>
      <section class="result-panel">
        <details id="cut-lab-section-constraints" data-cutlab-mobile-collapse><summary>Constraints</summary></details>
      </section>
      <section id="cut-lab-step-panel-1" role="tabpanel">
        <details id="cut-lab-section-competes" data-cutlab-mobile-collapse><summary>How your pool competes</summary></details>
      </section>
      <section id="cut-lab-step-panel-2" role="tabpanel">
        <details id="cut-lab-section-plan-panel" data-cutlab-mobile-collapse><summary>Plan profile</summary></details>
        <details id="cut-lab-section-lock-pool" data-cutlab-mobile-collapse><summary>Lock your pool</summary>
          <details id="cut-lab-section-packages" data-cutlab-mobile-collapse><summary>Packages</summary></details>
        </details>
      </section>
      <section id="cut-lab-step-panel-3" role="tabpanel">
        <details id="cut-lab-section-cut-rounds" data-cutlab-mobile-collapse><summary>Cut rounds</summary>
          <details id="cut-lab-section-lands-now" data-cut-lab-lands-disclosure><summary>Lands right now</summary></details>
          <details id="cut-lab-section-tune" data-cutlab-mobile-collapse><summary>Tune quantities</summary></details>
        </details>
      </section>
      <section id="cut-lab-step-panel-4" role="tabpanel">
        <details id="cut-lab-section-goals" data-cutlab-mobile-collapse><summary>Check goals</summary></details>
        <details id="cut-lab-section-scenarios" data-cutlab-mobile-collapse><summary>Scenarios</summary></details>
      </section>
      <section id="cut-lab-step-panel-5" role="tabpanel"></section>
      <dialog id="cut-lab-sections" aria-label="Sections">
        <button type="button" data-cut-lab-sections-close>Close</button>
        <div data-cut-lab-sections-list></div>
      </dialog>
      <dialog id="cut-lab-reference"><div data-cut-lab-reference-body></div></dialog>
    </form>`;
  const sheet = document.querySelector<HTMLDialogElement>('#cut-lab-sections')!;
  sheet.showModal = () => { sheet.open = true; };
  sheet.close = () => { sheet.open = false; };
  document.dispatchEvent(new Event('DOMContentLoaded'));
};

beforeEach(() => {
  localStorage.clear();
  sessionStorage.clear();
  scrollIntoView.mockClear();
  scrollTo.mockClear();
  frames.length = 0;
  vi.stubGlobal('scrollTo', scrollTo);
  vi.stubGlobal('requestAnimationFrame', (callback: FrameRequestCallback) => frames.push(callback));
  vi.stubGlobal('matchMedia', vi.fn(() => ({ matches: false, addEventListener: vi.fn() })));
  Object.defineProperty(HTMLElement.prototype, 'scrollIntoView', { configurable: true, value: scrollIntoView });
});
afterEach(() => {
  document.body.innerHTML = '';
  vi.unstubAllGlobals();
});

describe('Cut Lab section rail', () => {
  it('jumps instantly when reduced motion is preferred', () => {
    vi.stubGlobal('matchMedia', vi.fn((query: string) => ({
      matches: query === '(prefers-reduced-motion: reduce)',
      addEventListener: vi.fn(),
    })));
    initialize(2);
    entry('Plan profile').click();
    expectDeferredScrollTo(section('plan-panel'), 'instant');
  });

  it('indexes initialized sections once in step order and keeps Scenarios with Constraints', () => {
    initialize(4);

    expect(section('scenarios').closest('[role="tabpanel"]')).toBeNull();
    expect(navigation().closest('[role="tablist"]')).toBeNull();
    expect(navigation().querySelector('[aria-label="Always available"]')?.textContent ?? '').toContain('Scenarios');
    expect(labels()).toEqual(['Check goals', 'Scenarios', 'Constraints']);
    const indexed = new Set(entries().map(button => button.getAttribute('aria-controls')));
    for (const [step, expected] of [
      [1, ['How your pool competes']],
      [2, ['Plan profile', 'Lock your pool', 'Packages']],
      [3, ['Cut rounds', 'Lands right now', 'Tune quantities']],
      [5, []],
    ] as const) {
      tab(step).click();
      expect(labels()).toEqual([...expected, 'Scenarios', 'Constraints']);
      entries().forEach(button => indexed.add(button.getAttribute('aria-controls')));
    }
    expect([...indexed].sort()).toEqual(Array.from(document.querySelectorAll(
      'details[data-cutlab-mobile-collapse][id], details[data-cut-lab-lands-disclosure][id]',
    ), details => details.id).sort());
  });

  it.each([
    [3, 'Tune quantities', 'tune', 'cut-rounds'],
    [3, 'Lands right now', 'lands-now', 'cut-rounds'],
    [2, 'Packages', 'packages', 'lock-pool'],
  ])('opens nested %s-step entry %s and restores its step if needed', (step, label, target, parent) => {
    initialize(step);
    const destination = entry(label);
    tab(1).click();
    section(parent).open = false;
    const submit = vi.fn();
    document.querySelector('form')!.addEventListener('submit', submit);
    scrollIntoView.mockClear();

    destination.click();

    expect(tab(step).getAttribute('aria-selected')).toBe('true');
    expect(section(parent).open).toBe(true);
    expect(section(target).open).toBe(true);
    expect(document.activeElement).toBe(section(target));
    expectDeferredScrollTo(section(target));
    expect(document.querySelector<HTMLDialogElement>('#cut-lab-reference')!.open).toBe(false);
    expect(submit).not.toHaveBeenCalled();
  });

  it.each([['Scenarios', 'scenarios'], ['Constraints', 'constraints']])('opens %s in place', (label, target) => {
    initialize(2);
    section(target).open = false;

    entry(label).click();

    expect(tab(2).getAttribute('aria-selected')).toBe('true');
    expect(section(target).open).toBe(true);
    expect(document.activeElement).toBe(section(target));
    expectDeferredScrollTo(section(target));
    expect(document.querySelector<HTMLDialogElement>('#cut-lab-reference')!.open).toBe(false);
  });

  it('keeps the Plan accordion and section-on-entry behavior after a jump', () => {
    initialize(1);
    section('plan-panel').open = false;
    section('lock-pool').open = false;
    tab(2).click();
    expect(section('plan-panel').open).toBe(true);

    entry('Lock your pool').click();

    expect(section('lock-pool').open).toBe(true);
    expect(section('plan-panel').open).toBe(false);
    expect(document.activeElement).toBe(section('lock-pool'));
    tab(1).click();
    tab(2).click();
    expect(section('lock-pool').open).toBe(true);
    expect(section('plan-panel').open).toBe(false);
  });

  it('ignores rendered disabled entries in the rail and sheet', () => {
    initialize(3, 3);
    const railEntry = entry('Tune quantities');
    const sheet = document.querySelector<HTMLDialogElement>('#cut-lab-sections')!;
    document.querySelector<HTMLButtonElement>('[data-cut-lab-sections-open]')!.click();
    const sheetEntry = sheet.querySelector<HTMLButtonElement>('[aria-controls="cut-lab-section-tune"]')!;
    const focused = document.activeElement;
    section('cut-rounds').open = false;
    scrollIntoView.mockClear();

    for (const destination of [railEntry, sheetEntry]) {
      expect(destination.disabled).toBe(true);
      const pointerDown = new Event('pointerdown', { bubbles: true, cancelable: true });
      destination.dispatchEvent(pointerDown);
      expect(pointerDown.defaultPrevented).toBe(true);
      destination.click();
      destination.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    }

    expect(tab(3).getAttribute('aria-selected')).toBe('true');
    expect(section('cut-rounds').open).toBe(false);
    expect(section('tune').open).toBe(false);
    expect(scrollIntoView).not.toHaveBeenCalled();
    expect(document.activeElement).toBe(focused);
    expect(sheet.open).toBe(true);
  });
});

describe('Cut Lab sections sheet', () => {
  it('opens at the active step, contains keyboard focus, and returns focus on Escape or Close', () => {
    initialize(2);
    const opener = document.querySelector<HTMLButtonElement>('[data-cut-lab-sections-open]')!;
    const sheet = document.querySelector<HTMLDialogElement>('#cut-lab-sections')!;
    const close = sheet.querySelector<HTMLButtonElement>('[data-cut-lab-sections-close]')!;
    const last = sheet.querySelector<HTMLButtonElement>('[aria-controls="cut-lab-section-constraints"]')!;
    opener.click();
    expect(sheet.open).toBe(true);
    expect(document.activeElement?.textContent).toBe('Plan profile');

    const tabAtBoundary = (button: HTMLButtonElement, shiftKey: boolean): void => {
      button.focus();
      const event = new KeyboardEvent('keydown', { key: 'Tab', bubbles: true, cancelable: true, shiftKey });
      button.dispatchEvent(event);
      expect(event.defaultPrevented).toBe(true);
    };
    tabAtBoundary(close, true);
    expect(document.activeElement).toBe(last);
    tabAtBoundary(last, false);
    expect(document.activeElement).toBe(close);

    sheet.dispatchEvent(new Event('cancel', { cancelable: true }));
    expect(sheet.open).toBe(false);
    expect(document.activeElement).toBe(opener);

    opener.click();
    close.click();
    expect(sheet.open).toBe(false);
    expect(document.activeElement).toBe(opener);
  });

  it('closes on selection and lands focus on the chosen section', () => {
    initialize(1);
    const sheet = document.querySelector<HTMLDialogElement>('#cut-lab-sections')!;
    document.querySelector<HTMLButtonElement>('[data-cut-lab-sections-open]')!.click();
    sheet.querySelector<HTMLButtonElement>('[aria-controls="cut-lab-section-lock-pool"]')!.click();

    expect(sheet.open).toBe(false);
    expect(tab(2).getAttribute('aria-selected')).toBe('true');
    expect(section('plan-panel').open).toBe(false);
    expect(section('lock-pool').open).toBe(true);
    expect(document.activeElement).toBe(section('lock-pool'));
  });
});
