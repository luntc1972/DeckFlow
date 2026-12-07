import { afterEach, describe, expect, it, vi } from 'vitest';
import '../wwwroot/ts/cut-lab';

const stubMatchMedia = (): void => {
  vi.stubGlobal('matchMedia', vi.fn().mockImplementation((query: string) => ({
    matches: false,
    media: query,
    onchange: null,
    addListener: vi.fn(),
    removeListener: vi.fn(),
    addEventListener: vi.fn(),
    removeEventListener: vi.fn(),
    dispatchEvent: vi.fn(),
  } satisfies MediaQueryList)));
};

// Cut is deliberately disabled in this fixture to exercise generic disabled-tab navigation.
const renderFixture = (selectedStep = 1): void => {
  document.body.innerHTML = `
    <div class="prompt-step-nav" role="tablist" aria-label="Cut Lab workflow steps">
      <button type="button" role="tab" id="cut-lab-step-tab-1" data-cut-lab-step="1" aria-controls="cut-lab-step-panel-1" aria-selected="${selectedStep === 1}" tabindex="${selectedStep === 1 ? 0 : -1}">Review pool</button>
      <button type="button" role="tab" id="cut-lab-step-tab-2" data-cut-lab-step="2" aria-controls="cut-lab-step-panel-2" aria-selected="${selectedStep === 2}" tabindex="${selectedStep === 2 ? 0 : -1}">Plan and lock</button>
      <button type="button" role="tab" id="cut-lab-step-tab-3" data-cut-lab-step="3" aria-controls="cut-lab-step-panel-3" aria-disabled="true" aria-selected="false" tabindex="-1">Cut</button>
      <button type="button" role="tab" id="cut-lab-step-tab-4" data-cut-lab-step="4" aria-controls="cut-lab-step-panel-4" aria-selected="${selectedStep === 4}" tabindex="${selectedStep === 4 ? 0 : -1}">Check goals</button>
      <button type="submit" role="tab" id="cut-lab-step-tab-5" form="cut-lab-export-form" data-cut-lab-step="5" aria-controls="cut-lab-step-panel-5" aria-selected="${selectedStep === 5}" tabindex="${selectedStep === 5 ? 0 : -1}">Export</button>
    </div>
    <section role="tabpanel" id="cut-lab-step-panel-1" aria-labelledby="cut-lab-step-tab-1">Review pool</section>
    <section role="tabpanel" id="cut-lab-step-panel-2" aria-labelledby="cut-lab-step-tab-2">Plan<details id="cut-lab-section-plan-panel" data-cutlab-mobile-collapse open></details><details id="cut-lab-section-lock-pool" data-cutlab-mobile-collapse></details></section>
    <section role="tabpanel" id="cut-lab-step-panel-3" aria-labelledby="cut-lab-step-tab-3">Cut<details id="cut-lab-section-cut-rounds" data-cutlab-mobile-collapse open></details></section>
    <section role="tabpanel" id="cut-lab-step-panel-4" aria-labelledby="cut-lab-step-tab-4">Check goals<details id="cut-lab-section-goals" data-cutlab-mobile-collapse></details><details id="cut-lab-section-scenarios"></details></section>
    <section role="tabpanel" id="cut-lab-step-panel-5" aria-labelledby="cut-lab-step-tab-5">Export<details id="cut-lab-section-export" data-cutlab-mobile-collapse></details></section>
    <form id="cut-lab-export-form"></form>
  `;
};

const primarySectionIdsByStep = [
  'cut-lab-section-competes',
  'cut-lab-section-plan-panel',
  'cut-lab-section-cut-rounds',
  'cut-lab-section-goals',
];

const renderEnabledSteps = (selectedStep = 2): void => {
  renderFixture(selectedStep);
  document.getElementById('cut-lab-step-tab-3')!.removeAttribute('aria-disabled');
  document.getElementById('cut-lab-step-panel-1')!.insertAdjacentHTML('beforeend',
    '<details id="cut-lab-section-competes" data-cutlab-mobile-collapse></details>');
  (document.getElementById('cut-lab-section-goals') as HTMLDetailsElement).open = true;
};

const settleToggles = (): Promise<void> => new Promise(resolve => setTimeout(resolve, 0));

const initialize = (): void => {
  stubMatchMedia();
  Object.defineProperty(HTMLElement.prototype, 'scrollIntoView', {
    configurable: true,
    writable: true,
    value: vi.fn(),
  });
  document.dispatchEvent(new Event('DOMContentLoaded'));
};

afterEach(() => {
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
  window.localStorage.clear();
  document.body.innerHTML = '';
});

const selectStep = (step: number): void => {
  document.getElementById(`cut-lab-step-tab-${step}`)!.click();
};

const getSection = (id: string): HTMLDetailsElement => document.getElementById(id) as HTMLDetailsElement;

describe('cut-lab step tabs', () => {
  it('reopens the primary section when entering each step with all sections saved closed', () => {
    renderEnabledSteps(1);
    document.getElementById('cut-lab-section-lock-pool')!.remove();
    window.localStorage.setItem('deckflow.cutlab.sections.v2', JSON.stringify(primarySectionIdsByStep.slice(1)));
    // Why: the pre-fix code reads only the legacy key, so seeding it too makes this test fail before the fix.
    window.localStorage.setItem('deckflow.cutlab.sections', JSON.stringify(primarySectionIdsByStep.slice(1)));
    initialize();

    for (const [index, id] of primarySectionIdsByStep.slice(1).entries()) {
      document.getElementById(`cut-lab-step-tab-${index + 2}`)!.click();
      const section = document.getElementById(id)!;
      expect.soft(section.closest('details:not([open])'), id).toBeNull();
    }
  });

  it('keeps other steps open and out of saved closed state after activating Review pool', async () => {
    renderEnabledSteps();
    initialize();
    await settleToggles();
    const otherSectionIds = primarySectionIdsByStep.slice(1);
    expect(otherSectionIds.every(id => document.getElementById(id)?.hasAttribute('open'))).toBe(true);
    window.localStorage.clear();
    expect(window.localStorage.getItem('deckflow.cutlab.sections.v2')).toBeNull();

    document.getElementById('cut-lab-step-tab-1')!.click();
    await settleToggles();

    const closedIds = JSON.parse(window.localStorage.getItem('deckflow.cutlab.sections.v2') ?? '[]') as string[];
    for (const id of otherSectionIds) {
      expect.soft(document.getElementById(id)?.hasAttribute('open'), id).toBe(true);
      expect.soft(closedIds, id).not.toContain(id);
    }
  });

  // Killing mutation: M4 - skip the initialization hide
  it('preserves the server-selected tab on load and shows one panel on click', () => {
    renderFixture();
    initialize();

    const visiblePanels = document.querySelectorAll<HTMLElement>('[role="tabpanel"]:not([hidden])');
    expect(visiblePanels).toHaveLength(1);
    expect(visiblePanels[0]?.id).toBe('cut-lab-step-panel-1');
    expect(document.getElementById('cut-lab-step-tab-1')?.classList.contains('is-active')).toBe(true);

    const goals = document.getElementById('cut-lab-step-tab-4') as HTMLButtonElement;
    goals.click();

    expect(document.querySelectorAll<HTMLElement>('[role="tabpanel"]:not([hidden])')).toHaveLength(1);
    expect(document.getElementById('cut-lab-step-panel-4')?.hasAttribute('hidden')).toBe(false);
    expect(goals.getAttribute('aria-selected')).toBe('true');
    expect(goals.getAttribute('tabindex')).toBe('0');
    expect(goals.classList.contains('is-active')).toBe(true);
    expect(document.getElementById('cut-lab-step-tab-1')?.getAttribute('aria-selected')).toBe('false');
  });

  it('allows a submit-type step tab to submit its export form natively', () => {
    renderFixture();
    initialize();
    const submit = vi.fn((event: SubmitEvent) => event.preventDefault());
    document.getElementById('cut-lab-export-form')?.addEventListener('submit', submit);

    (document.getElementById('cut-lab-step-tab-5') as HTMLButtonElement).click();

    expect(submit).toHaveBeenCalled();
    expect(document.getElementById('cut-lab-step-tab-5')?.getAttribute('aria-selected')).toBe('false');
  });

  it('places scenarios immediately before Constraints and keeps the step rail first', () => {
    renderFixture(2);
    const results = document.createElement('div');
    results.className = 'deck-history-results';
    results.append(...Array.from(document.body.childNodes));
    document.body.append(results);
    const rail = document.createElement('aside');
    rail.className = 'cutlab-step-rail';
    results.prepend(rail);
    const constraints = document.createElement('section');
    constraints.className = 'result-panel';
    constraints.innerHTML = '<details id="cut-lab-section-constraints"></details>';
    results.insertBefore(constraints, document.getElementById('cut-lab-step-panel-1'));

    initialize();

    const scenarios = document.getElementById('cut-lab-section-scenarios')!;
    expect(scenarios.compareDocumentPosition(constraints) & Node.DOCUMENT_POSITION_FOLLOWING).not.toBe(0);
    expect(scenarios.nextElementSibling).toBe(constraints);
    expect(results.firstElementChild).toBe(rail);
    expect(rail.compareDocumentPosition(scenarios) & Node.DOCUMENT_POSITION_FOLLOWING).not.toBe(0);
  });

  it('moves scenarios outside hidden step panels on initialization', () => {
    renderFixture(2);
    initialize();

    const scenarios = document.getElementById('cut-lab-section-scenarios');
    expect(scenarios?.closest('[role="tabpanel"]')).toBeNull();
    expect(scenarios?.closest('[hidden]')).toBeNull();
    expect(scenarios?.nextElementSibling?.id).toBe('cut-lab-step-panel-1');
  });

  // Killing mutation: M4 - skip the initialization hide
  it('hides every panel except the server-selected one for each selected step', () => {
    for (const step of [1, 2, 4, 5]) {
      renderFixture(step);
      initialize();
      expect(Array.from(document.querySelectorAll<HTMLElement>('[role="tabpanel"]:not([hidden])')).map(panel => panel.id)).toEqual([`cut-lab-step-panel-${step}`]);
    }
  });

  it('requires selecting Plan before the Lock your pool panel is visible after a Review pool load', () => {
    renderFixture(1);
    initialize();
    expect(document.getElementById('cut-lab-step-panel-2')?.hidden).toBe(true);
    document.getElementById('cut-lab-step-tab-2')?.click();
    expect(document.getElementById('cut-lab-step-panel-2')?.hidden).toBe(false);
  });
  // Killing mutation: M5 - route initialization through tab activation
  it('does not apply the default section collapse state on first load', () => {
    renderFixture();
    initialize();
    expect(document.getElementById('cut-lab-section-cut-rounds')?.hasAttribute('open')).toBe(true);
    expect(document.getElementById('cut-lab-section-lock-pool')?.hasAttribute('open')).toBe(false);
    expect(window.localStorage.getItem('deckflow.cutlab.sections.v2')).toBeNull();
  });

  it('opens the Review pool primary section and preserves open sections in other steps', () => {
    renderFixture(2);
    document.getElementById('cut-lab-step-panel-1')!.insertAdjacentHTML('beforeend', '<details id="cut-lab-section-competes" data-cutlab-mobile-collapse></details>');
    initialize();
    document.getElementById('cut-lab-step-tab-1')!.click();
    expect(document.getElementById('cut-lab-section-competes')!.hasAttribute('open')).toBe(true);
    expect(getSection('cut-lab-section-plan-panel').open).toBe(true);
    expect(getSection('cut-lab-section-cut-rounds').open).toBe(true);
  });

  it('keeps a step as-is when it already shows an open section', () => {
    renderFixture();
    getSection('cut-lab-section-plan-panel').open = false;
    getSection('cut-lab-section-lock-pool').open = true;
    initialize();

    selectStep(2);

    expect(getSection('cut-lab-section-lock-pool').open).toBe(true);
    expect(getSection('cut-lab-section-cut-rounds').open).toBe(true);
    expect(getSection('cut-lab-section-plan-panel').open).toBe(false);
  });

  it('keeps a user-closed non-primary section closed across tab visits and reload', async () => {
    renderEnabledSteps();
    getSection('cut-lab-section-plan-panel').open = false;
    getSection('cut-lab-section-lock-pool').open = true;
    initialize();
    getSection('cut-lab-section-lock-pool').open = false;
    await settleToggles();

    selectStep(1);
    selectStep(2);
    expect(getSection('cut-lab-section-plan-panel').open).toBe(true);
    expect(getSection('cut-lab-section-lock-pool').open).toBe(false);

    renderEnabledSteps();
    getSection('cut-lab-section-lock-pool').open = true;
    initialize();
    expect(getSection('cut-lab-section-lock-pool').open).toBe(false);
  });

  it('reopens Cut rounds on reentry and reload when open Tune quantities is hidden inside it', async () => {
    const renderDecide = (): void => {
      renderEnabledSteps(3);
      document.getElementById('cut-lab-step-tab-3')!.setAttribute('aria-selected', 'true');
      getSection('cut-lab-section-cut-rounds').innerHTML =
        '<details id="cut-lab-section-tune" data-cutlab-mobile-collapse open></details>';
      initialize();
    };

    renderDecide();
    getSection('cut-lab-section-cut-rounds').open = false;
    await settleToggles();
    expect(getSection('cut-lab-section-tune').open).toBe(true);

    selectStep(4);
    selectStep(3);
    expect(getSection('cut-lab-section-cut-rounds').open).toBe(true);
    await settleToggles();
    expect(JSON.parse(window.localStorage.getItem('deckflow.cutlab.sections.v2')!))
      .toContain('cut-lab-section-cut-rounds');

    renderDecide();
    expect(getSection('cut-lab-section-cut-rounds').open).toBe(true);
    expect(getSection('cut-lab-section-tune').closest('details:not([open])')).toBeNull();
  });

  it('ignores and removes the legacy saved closed IDs', () => {
    renderEnabledSteps();
    getSection('cut-lab-section-plan-panel').open = false;
    getSection('cut-lab-section-lock-pool').open = true;
    window.localStorage.setItem('deckflow.cutlab.sections', JSON.stringify(['cut-lab-section-lock-pool']));
    initialize();

    expect(getSection('cut-lab-section-lock-pool').open).toBe(true);
    expect(window.localStorage.getItem('deckflow.cutlab.sections')).toBeNull();
  });

  it.each(['{not-json', '{}', 'unavailable'])('opens the selected primary with %s storage', state => {
    renderEnabledSteps(1);
    if (state === 'unavailable') {
      vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => {
        throw new Error('Storage unavailable');
      });
    } else {
      window.localStorage.setItem('deckflow.cutlab.sections.v2', state);
    }

    initialize();

    expect(getSection('cut-lab-section-competes').open).toBe(true);
    expect(getSection('cut-lab-section-lock-pool').open).toBe(false);
  });

  // Killing mutation: M18 - no-op activation on click
  it('every entry path leaves exactly one panel visible when the server selected a tab', () => {
    const assertSelectedPanelVisible = (): void => {
      const visiblePanelIds = Array.from(document.querySelectorAll<HTMLElement>('[role="tabpanel"]:not([hidden])')).map(panel => panel.id);
      const selectedTab = document.querySelector<HTMLButtonElement>('[role="tab"][aria-selected="true"]');
      expect(visiblePanelIds).toHaveLength(1);
      expect(visiblePanelIds[0]).toBe(selectedTab?.getAttribute('aria-controls'));
    };

    renderFixture(2);
    initialize();
    assertSelectedPanelVisible();

    renderFixture(2);
    initialize();
    (document.getElementById('cut-lab-step-tab-4') as HTMLButtonElement).click();
    assertSelectedPanelVisible();
    expect(document.getElementById('cut-lab-step-tab-4')?.getAttribute('aria-selected')).toBe('true');
    expect(document.getElementById('cut-lab-step-tab-2')?.getAttribute('aria-selected')).toBe('false');
  });

  // Killing mutation: M1 - remove the activation guard
  // Killing mutation: M2 - skip aria-disabled tabs during traversal
  it('keeps aria-disabled tabs focusable and reachable by arrow navigation', () => {
    renderFixture(2);
    initialize();

    const plan = document.getElementById('cut-lab-step-tab-2') as HTMLButtonElement;
    const decide = document.getElementById('cut-lab-step-tab-3') as HTMLButtonElement;
    expect(decide.disabled).toBe(false);

    const visiblePanelIdsBefore = Array.from(document.querySelectorAll<HTMLElement>('[role="tabpanel"]:not([hidden])')).map(panel => panel.id);
    plan.focus();
    plan.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowRight', bubbles: true }));
    expect(document.activeElement).toBe(decide);
    expect(decide.getAttribute('aria-selected')).toBe('false');
    expect(Array.from(document.querySelectorAll<HTMLElement>('[role="tabpanel"]:not([hidden])')).map(panel => panel.id)).toEqual(visiblePanelIdsBefore);
    expect(plan.getAttribute('aria-selected')).toBe('true');
  });

  // Killing mutation: M21 - drop Home/End boundary navigation
  it('moves focus to the first and last tabs via Home and End', () => {
    renderFixture();
    initialize();

    const process = document.getElementById('cut-lab-step-tab-1') as HTMLButtonElement;
    const exportTab = document.getElementById('cut-lab-step-tab-5') as HTMLButtonElement;
    exportTab.focus();
    exportTab.dispatchEvent(new KeyboardEvent('keydown', { key: 'Home', bubbles: true }));
    expect(document.activeElement).toBe(process);
    expect(Array.from(document.querySelectorAll('[aria-disabled="true"]')).every(tab => tab.getAttribute('aria-selected') !== 'true')).toBe(true);

    process.focus();
    process.dispatchEvent(new KeyboardEvent('keydown', { key: 'End', bubbles: true }));
    expect(document.activeElement).toBe(exportTab);
    expect(Array.from(document.querySelectorAll('[aria-disabled="true"]')).every(tab => tab.getAttribute('aria-selected') !== 'true')).toBe(true);
  });

  // Killing mutation: M1 - remove the activation guard
  it('traverses the reserved tab across two ArrowRight presses then one ArrowLeft without ever selecting it', () => {
    renderFixture(2);
    initialize();

    const plan = document.getElementById('cut-lab-step-tab-2') as HTMLButtonElement;
    const decide = document.getElementById('cut-lab-step-tab-3') as HTMLButtonElement;
    const goals = document.getElementById('cut-lab-step-tab-4') as HTMLButtonElement;
    plan.focus();
    plan.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowRight', bubbles: true }));
    expect(document.activeElement).toBe(decide);
    expect(decide.getAttribute('aria-selected')).toBe('false');
    decide.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowRight', bubbles: true }));
    expect(document.activeElement).toBe(goals);
    expect(decide.getAttribute('aria-selected')).toBe('false');

    const visiblePanelIdsBefore = Array.from(document.querySelectorAll<HTMLElement>('[role="tabpanel"]:not([hidden])')).map(panel => panel.id);
    goals.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowLeft', bubbles: true }));
    expect(document.activeElement, 'arrowLeft: focus returns to Cut').toBe(decide);
    expect(decide.getAttribute('aria-selected'), 'arrowLeft: aria-selected stays false').toBe('false');
    expect(Array.from(document.querySelectorAll<HTMLElement>('[role="tabpanel"]:not([hidden])')).map(panel => panel.id), 'arrowLeft: visible-panel set unchanged').toEqual(visiblePanelIdsBefore);
  });

  // Killing mutation: M1 - remove the activation guard
  it('refuses to select an aria-disabled tab on a direct click', () => {
    renderFixture(2);
    initialize();

    const decide = document.getElementById('cut-lab-step-tab-3') as HTMLButtonElement;
    const visiblePanelIdsBefore = Array.from(document.querySelectorAll<HTMLElement>('[role="tabpanel"]:not([hidden])')).map(panel => panel.id);
    decide.click();
    expect(decide.getAttribute('aria-selected')).toBe('false');
    expect(Array.from(document.querySelectorAll<HTMLElement>('[role="tabpanel"]:not([hidden])')).map(panel => panel.id)).toEqual(visiblePanelIdsBefore);
  });

  // Why: D-4 keeps all content available when no tab is selected.
  // Killing mutation: M7 - hide panels on the no-selection path too
  it('leaves every panel visible when the server selected no tab, so content is never stranded behind an unselected tablist', () => {
    renderFixture(0);
    initialize();

    expect(document.querySelectorAll<HTMLElement>('[role="tabpanel"]:not([hidden])')).toHaveLength(5);
  });
});

 it('supports vertical arrows and preserves Home and End', () => {
  renderFixture(2);
  initialize();
  const tabs = document.querySelector<HTMLElement>('[role="tablist"]')!;
  tabs.setAttribute('aria-orientation', 'vertical');
  const plan = document.getElementById('cut-lab-step-tab-2')!;
  plan.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowDown', bubbles: true }));
  expect(document.activeElement?.id).toBe('cut-lab-step-tab-3');
  document.activeElement?.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowUp', bubbles: true }));
  expect(document.activeElement?.id).toBe('cut-lab-step-tab-2');
  plan.dispatchEvent(new KeyboardEvent('keydown', { key: 'Home', bubbles: true }));
  expect(document.activeElement?.id).toBe('cut-lab-step-tab-1');
  document.activeElement?.dispatchEvent(new KeyboardEvent('keydown', { key: 'End', bubbles: true }));
  expect(document.activeElement?.id).toBe('cut-lab-step-tab-5');
});

describe('Cut Lab Plan accordion', () => {
  const profileId = 'cut-lab-section-plan-panel';
  const poolId = 'cut-lab-section-lock-pool';
  const packagesId = 'cut-lab-section-packages';
  const storageKey = 'deckflow.cutlab.sections.v2';

  const renderPlan = (openId: string, selectedStep = 2): void => {
    renderFixture(selectedStep);
    getSection(profileId).innerHTML = '<summary>Plan profile</summary>';
    getSection(poolId).innerHTML = `<summary>Lock your pool</summary>
      <details id="${packagesId}" data-cutlab-mobile-collapse><summary>Packages</summary></details>`;
    getSection(profileId).open = openId === profileId;
    getSection(poolId).open = openId === poolId;
  };

  const expectOnlyOpen = (openId: string): void => {
    expect(getSection(profileId).open).toBe(openId === profileId);
    expect(getSection(poolId).open).toBe(openId === poolId);
  };

  it.each([profileId, poolId])('clicking %s closes and saves its accordion peer', async id => {
    const peerId = id === profileId ? poolId : profileId;
    renderPlan(peerId);
    initialize();

    getSection(id).querySelector('summary')!.click();
    await settleToggles();

    expectOnlyOpen(id);
    const closed = JSON.parse(window.localStorage.getItem(storageKey) ?? '[]') as string[];
    expect(closed).toContain(peerId);
    expect(closed).not.toContain(id);
  });

  it.each([
    ['jump-link', profileId],
    ['jump-link', poolId],
    ['jump-link', packagesId],
    ['tab-link', profileId],
    ['tab-link', poolId],
    ['tab-link', packagesId],
  ])('%s to %s opens only its accordion member', (linkType, targetId) => {
    const openId = targetId === profileId ? profileId : poolId;
    renderPlan(openId === profileId ? poolId : profileId, linkType === 'tab-link' ? 1 : 2);
    const source = document.getElementById(`cut-lab-step-panel-${linkType === 'tab-link' ? 1 : 2}`)!;
    source.insertAdjacentHTML('beforeend', `<a data-cut-lab-${linkType} href="#${targetId}">Go</a>`);
    initialize();

    source.querySelector('a')!.click();

    expectOnlyOpen(openId);
    expect(getSection(packagesId).open).toBe(targetId === packagesId);
    expect(document.getElementById('cut-lab-step-panel-2')!.hidden).toBe(false);
  });

  it('a cross-step jump opens Lock your pool before showing Packages in the reference dialog', () => {
    renderPlan(profileId, 1);
    const reviewPanel = document.getElementById('cut-lab-step-panel-1')!;
    reviewPanel.insertAdjacentHTML('beforeend', `<a data-cut-lab-jump-link href="#${packagesId}">Packages</a>`);
    document.body.insertAdjacentHTML('beforeend',
      '<dialog id="cut-lab-reference"><div data-cut-lab-reference-body></div></dialog>');
    const dialog = document.querySelector<HTMLDialogElement>('#cut-lab-reference')!;
    dialog.showModal = vi.fn();
    initialize();

    reviewPanel.querySelector('a')!.click();

    expectOnlyOpen(poolId);
    expect(dialog.querySelector(`#${packagesId}`)).toBe(getSection(packagesId));
    expect(dialog.showModal).toHaveBeenCalledOnce();
    expect(reviewPanel.hidden).toBe(false);
  });

  it.each([profileId, poolId])('a cross-step jump to %s closes its accordion peer before showing the reference dialog', targetId => {
    renderPlan(targetId === profileId ? poolId : profileId, 1);
    const reviewPanel = document.getElementById('cut-lab-step-panel-1')!;
    reviewPanel.insertAdjacentHTML('beforeend', `<a data-cut-lab-jump-link href="#${targetId}">Go</a>`);
    document.body.insertAdjacentHTML('beforeend',
      '<dialog id="cut-lab-reference"><div data-cut-lab-reference-body></div></dialog>');
    const dialog = document.querySelector<HTMLDialogElement>('#cut-lab-reference')!;
    dialog.showModal = vi.fn();
    initialize();

    reviewPanel.querySelector('a')!.click();

    expectOnlyOpen(targetId);
    expect(dialog.querySelector(`#${targetId}`)).toBe(getSection(targetId));
    expect(dialog.showModal).toHaveBeenCalledOnce();
  });

  it('restores only Plan profile when both were saved open because it is the default Plan section', () => {
    renderPlan(profileId);
    window.localStorage.setItem(storageKey, JSON.stringify([packagesId]));
    initialize();

    expectOnlyOpen(profileId);
    const closed = JSON.parse(window.localStorage.getItem(storageKey)!) as string[];
    expect(closed).toContain(poolId);
    expect(closed).not.toContain(profileId);
  });

  it('opening Packages directly opens Lock your pool and closes Plan profile', async () => {
    renderPlan(profileId);
    initialize();

    getSection(packagesId).open = true;
    await settleToggles();

    expectOnlyOpen(poolId);
    expect(getSection(packagesId).open).toBe(true);
  });

  it('opens Plan profile on entry even when open Packages is hidden in the closed Lock your pool', () => {
    renderPlan('', 1);
    getSection(packagesId).open = true;
    initialize();

    selectStep(2);

    expectOnlyOpen(profileId);
    expect(getSection(packagesId).open).toBe(true);
  });
});
