import { type Page } from '@playwright/test';
import { expect, test } from './support/admin-fixtures';
import { expandCutLabSection } from './support/cut-lab-mobile-collapse';
import { openRoleGroup } from './support/cut-lab-details';
import { importPool } from './support/cut-lab-import';
import { cutLabPool as oversizedPool } from './fixtures/cut-lab-pool';

test.describe.configure({ mode: 'serial' });
test.use({ enabledTools: ['Cut Lab'] });

const importPoolToDecide = async (page: Page): Promise<void> => {
  await importPool(page, oversizedPool, { commander: 'Zur the Enchanter' });
  await expandCutLabSection(page, 'cut-lab-section-competes');
  await openRoleGroup(page, 'Lands');
  await expect(page.locator('[data-cut-lab-lock-role="lands"]')).toBeVisible();
  const decideStep = page.locator('[role="tab"][aria-label="Cut"]');
  await decideStep.click();
  await expect(decideStep).toHaveAttribute('aria-selected', 'true');
};

test('G-1 preserves the five-slot wizard contract in document order', async ({ page }) => {
  await importPoolToDecide(page);

  await expect(page.locator('[role="tabpanel"]').evaluateAll((panels) => panels.map((panel) => panel.id))).resolves.toEqual([
    'cut-lab-step-panel-1',
    'cut-lab-step-panel-2',
    'cut-lab-step-panel-3',
    'cut-lab-step-panel-4',
    'cut-lab-step-panel-5',
  ]);
});

test('G-2 activates exactly one panel through native tab dispatch', async ({ page }) => {
  await importPoolToDecide(page);

  const tabs = page.locator('[role="tab"]:not([aria-disabled="true"])');
  const tabCount = await tabs.count();
  expect(tabCount).toBeGreaterThan(0);

  for (let index = 0; index < tabCount; index++) {
    await page.evaluate(() => window.scrollTo(0, 0));
    const tab = tabs.nth(index);
    const before = await page.locator('[role="tab"]').evaluateAll((buttons) => buttons.map((button) => button.getAttribute('aria-selected')));
    const beforePanels = await page.locator('[role="tabpanel"]').evaluateAll((panels) => panels.map((panel) => getComputedStyle(panel).display));
    await tab.evaluate((button) => {
      button.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true }));
    });

    const after = await page.locator('[role="tab"]').evaluateAll((buttons) => buttons.map((button) => button.getAttribute('aria-selected')));
    const afterPanels = await page.locator('[role="tabpanel"]').evaluateAll((panels) => panels.map((panel) => getComputedStyle(panel).display));
    expect(after).not.toEqual(before);
    expect(afterPanels).not.toEqual(beforePanels);
    await expect(tab).toHaveAttribute('aria-selected', 'true');
    await expect(page.locator('[role="tabpanel"]').evaluateAll((panels) => panels.filter((panel) => getComputedStyle(panel).display !== 'none').length)).resolves.toBe(1);
    await expect(page.locator('[role="tab"].is-active')).toHaveCount(1);
  }
});

test('shows an open section on the first and second visit to Process, Plan, Decide, and Goals', async ({ page }) => {
  await importPool(page, oversizedPool, { commander: 'Zur the Enchanter', landing: 'none' });

  const openSectionSummary = 'details[data-cutlab-mobile-collapse][open]:not(details:not([open]) *) > summary:visible';
  const initialPanel = page.locator('[role="tabpanel"]:visible');
  await expect(initialPanel.locator(openSectionSummary).first()).toBeVisible();

  for (const visit of [1, 2]) {
    for (const step of [1, 2, 3, 4]) {
      const tab = page.locator(`#cut-lab-step-tab-${step}`);
      const panel = page.locator(`#cut-lab-step-panel-${step}`);
      await tab.click();
      await expect(tab).toHaveAttribute('aria-selected', 'true');
      await expect(panel.locator(openSectionSummary).first(), `step ${step}, visit ${visit}`).toBeVisible();

      if (visit === 1) {
        await panel.locator('details[data-cutlab-mobile-collapse][open]').evaluateAll(sections => {
          for (const section of sections as HTMLDetailsElement[]) {
            section.open = false;
          }
        });
      }
    }
  }
});

test('G-3 keeps Decide page bulk below the desktop and mobile headroom thresholds', async ({ page }) => {
  await importPoolToDecide(page);

  const decideTab = page.locator('[role="tab"][aria-label="Cut"]');
  await expect(decideTab).toBeVisible();
  await expect(decideTab).toHaveAttribute('aria-disabled', 'false');
  await decideTab.click();
  await expect(decideTab).toHaveAttribute('aria-selected', 'true');
  // The section must be expanded or the height assertion is vacuous.
  await expandCutLabSection(page, 'cut-lab-section-cut-rounds');
  const panelId = await decideTab.getAttribute('aria-controls');
  expect(panelId, 'Decide tab should reference a panel with aria-controls').toBeTruthy();
  const height = await page.locator(`#${panelId!}`).evaluate((panel) => panel.scrollHeight);
  const limit = page.viewportSize()?.width === 390 ? 4_000 : 3_000;
  expect(height, `Decide panel measured ${height}px, should be below ${limit}px`).toBeLessThan(limit);
});

test('G-4 collapses intake after import and exposes the commander summary', async ({ page }) => {
  await importPoolToDecide(page);

  const deckTextarea = page.locator('#cut-lab-deck-text');
  await expect(deckTextarea).toHaveCount(1);
  const intakeIsCollapsed = await page.evaluate(() => {
    const textarea = document.querySelector('#cut-lab-deck-text');
    if (!textarea) return false;
    const disclosure = textarea.closest('details');
    return Boolean(disclosure && !disclosure.open);
  });
  expect(intakeIsCollapsed).toBe(true);
  const commanderSummary = page.locator('[data-cut-lab-intake-summary] > summary').filter({ hasText: 'Zur the Enchanter' });
  await expect(commanderSummary).toBeVisible();
  await commanderSummary.scrollIntoViewIfNeeded();
  await expect(commanderSummary).toBeInViewport();
});

const openScrollableCutProposal = async (page: Page): Promise<void> => {
  await importPoolToDecide(page);

  const decideTab = page.locator('[role="tab"][aria-label="Cut"]');
  await decideTab.click();
  await expect(decideTab).toHaveAttribute('aria-selected', 'true');
  // The Decide step no longer guarantees cut rounds is expanded; expand it through the UI before controls enter the accessibility tree.
  await expandCutLabSection(page, 'cut-lab-section-cut-rounds');
  const panelId = await decideTab.getAttribute('aria-controls');
  expect(panelId).toBeTruthy();
  await page.locator(`#${panelId!} .cutlab-proposal__body`).evaluate((body) => {
    const scrollDepth = document.createElement('div');
    scrollDepth.style.height = '1200px';
    scrollDepth.setAttribute('aria-hidden', 'true');
    body.appendChild(scrollDepth);
  });
};

const scrollThroughProposalEvidence = async (page: Page, selector = '.cutlab-proposal--pinned'): Promise<void> => {
  await page.locator(selector).evaluate((proposal) => {
    const start = window.scrollY + proposal.getBoundingClientRect().top;
    window.scrollTo({ top: start + 500, behavior: 'instant' });
  });
};

const expectHeadingBelowStickyBars = async (page: Page): Promise<void> => {
  const heading = page.locator('.cutlab-proposal--pinned .cutlab-proposal__heading');
  await expect.poll(() => heading.evaluate((element) => {
    const headingRect = element.getBoundingClientRect();
    const bars = document.querySelectorAll('.cutlab-step-rail, .cutlab-progress.cutlab-sticky-bar');
    const bottoms = Array.from(bars)
      .filter((bar) => getComputedStyle(bar).position === 'sticky')
      .map((bar) => bar.getBoundingClientRect())
      .filter((rect) => rect.height > 0 && rect.left < headingRect.right && rect.right > headingRect.left)
      .map((rect) => rect.bottom);
    return headingRect.top - Math.max(0, ...bottoms);
  }), 'proposal heading starts below the stacked sticky bars').toBeGreaterThanOrEqual(0);
};

const expectPinnedAcceptButton = async (page: Page): Promise<void> => {
  await openScrollableCutProposal(page);
  await scrollThroughProposalEvidence(page);
  await expectHeadingBelowStickyBars(page);

  const acceptButton = page.getByRole('button', { name: 'Accept cut' });
  await expect(acceptButton).toBeVisible();
  const result = await acceptButton.evaluate((button) => {
    const rect = button.getBoundingClientRect();
    const hit = document.elementFromPoint(rect.x + rect.width / 2, rect.y + rect.height / 2);
    return {
      y: rect.y,
      bottom: rect.y + rect.height,
      innerHeight: window.innerHeight,
      isHit: hit === button || Boolean(hit && button.contains(hit)),
    };
  });

  expect(result.y, 'Accept button starts inside the viewport').toBeGreaterThanOrEqual(0);
  expect(result.bottom, 'Accept button is fully inside the viewport').toBeLessThanOrEqual(result.innerHeight);
  expect.soft(result.isHit, 'Accept button centre is not covered by another sticky layer').toBe(true);
};

test('G-5 keeps the complete Accept button visible and hit-testable while Decide evidence scrolls', async ({ page }) => {
  if ((page.viewportSize()?.width ?? 0) > 640) {
    await expectPinnedAcceptButton(page);
    return;
  }

  await openScrollableCutProposal(page);
  const proposal = page.locator('.cutlab-proposal');
  const heading = proposal.locator('.cutlab-proposal__heading');
  const accept = proposal.getByRole('button', { name: /^Accept cut for / });
  await expect(accept).toHaveCount(1);
  const cardName = await heading.locator('.cutlab-card-link').innerText();
  await scrollThroughProposalEvidence(page, '.cutlab-proposal');

  const acceptBounds = await accept.evaluate(button => {
    const rect = button.getBoundingClientRect();
    const hit = document.elementFromPoint(rect.left + rect.width / 2, rect.top + rect.height / 2);
    return {
      top: rect.top,
      bottom: rect.bottom,
      left: rect.left,
      right: rect.right,
      height: innerHeight,
      width: innerWidth,
      hit: button.contains(hit),
    };
  });
  expect(acceptBounds.top, 'the full Accept button starts inside the viewport').toBeGreaterThanOrEqual(0);
  expect(acceptBounds.bottom, 'the full Accept button ends inside the viewport').toBeLessThanOrEqual(acceptBounds.height);
  expect(acceptBounds.left, 'the Accept button fits within the left viewport edge').toBeGreaterThanOrEqual(0);
  expect(acceptBounds.right, 'the Accept button fits within the right viewport edge').toBeLessThanOrEqual(acceptBounds.width);
  expect(acceptBounds.hit, 'the Accept button receives pointer input').toBe(true);

  const strip = proposal.locator('.cutlab-proposal__decision-strip');
  await expect(strip.locator('.cutlab-proposal__decision-card')).toHaveText(cardName);
  const reject = strip.getByRole('button', { name: /^Reject cut for / });
  await expect(reject).toHaveCount(1);
  for (const button of [accept, reject]) {
    await expect(button).toHaveAttribute('type', 'submit');
    await button.click({ trial: true });
  }

  await expect.poll(() => strip.evaluate(element => {
    const bars = document.querySelectorAll('.cutlab-step-rail, .cutlab-progress.cutlab-sticky-bar');
    const bottom = Math.max(0, ...Array.from(bars)
      .filter(bar => getComputedStyle(bar).position === 'sticky')
      .map(bar => bar.getBoundingClientRect().bottom));
    return Math.abs(element.getBoundingClientRect().top - bottom);
  }), 'the decision strip sits directly below the stacked sticky bars').toBeLessThanOrEqual(4);
  expect(await heading.evaluate(element => element.getBoundingClientRect().bottom),
    'the full proposal heading scrolls away').toBeLessThanOrEqual(0);
});

for (const [width, height] of [[800, 900], [800, 700], [700, 700], [641, 600], [1023, 600]]) {
  test(`G-5 keeps the proposal controls and count bar hit-testable at ${width}×${height}`, async ({ page }) => {
    await page.setViewportSize({ width, height });
    await openScrollableCutProposal(page);

    await scrollThroughProposalEvidence(page);
    await expectHeadingBelowStickyBars(page);
    const proposal = page.locator('.cutlab-proposal--pinned');
    const heading = proposal.locator('.cutlab-proposal__heading');
    const labelHit = await heading.evaluate((element) => {
      const label = element.firstChild;
      if (!(label instanceof Text) || !label.data.startsWith('Proposed cut:')) {
        throw new Error('Expected the proposal heading to start with the Proposed cut: text node');
      }
      const range = document.createRange();
      range.selectNodeContents(label);
      const rect = range.getBoundingClientRect();
      const hit = document.elementFromPoint(rect.x + rect.width / 2, rect.y + rect.height / 2);
      return { insideHeading: element.contains(hit), hitClass: hit?.className };
    });
    expect.soft(labelHit.insideHeading, `while pinned: Proposed cut: label (hit ${labelHit.hitClass})`).toBe(true);
    for (const target of [
      heading,
      heading.locator('button'),
      proposal.getByRole('button', { name: 'Accept cut' }),
    ]) {
      const result = await target.evaluate((element) => {
        const rect = element.getBoundingClientRect();
        const hit = document.elementFromPoint(rect.x + rect.width / 2, rect.y + rect.height / 2);
        return {
          visible: rect.top >= 0 && rect.bottom <= window.innerHeight,
          hit: element.contains(hit),
          target: element.textContent?.trim(),
          hitClass: hit?.className,
        };
      });
      expect.soft(result, `while pinned: ${result.target} (hit ${result.hitClass})`).toMatchObject({ visible: true, hit: true });
    }
    await expectStickyBarBelowRail(page, '.cutlab-progress.cutlab-sticky-bar');
  });
}

test('keeps the Review pool count bar hit-testable below the rail at 800px', async ({ page }) => {
  await page.setViewportSize({ width: 800, height: 900 });
  await importPoolToDecide(page);
  await page.getByRole('tab', { name: 'Plan and lock' }).click();
  await expandCutLabSection(page, 'cut-lab-section-lock-pool');
  await page.locator('.cutlab-sticky-bar--pool').evaluate((bar) => {
    window.scrollTo(0, bar.getBoundingClientRect().top + window.scrollY + 150);
  });
  await expectStickyBarBelowRail(page, '.cutlab-sticky-bar--pool');
});

const expectStickyBarBelowRail = async (page: Page, selector: string): Promise<void> => {
  await expect.poll(() => page.locator(selector).evaluate((bar) => {
    const rail = document.querySelector('.cutlab-step-rail')!;
    const railRect = rail.getBoundingClientRect();
    const rect = bar.getBoundingClientRect();
    const hit = document.elementFromPoint(rect.x + rect.width / 2, rect.y + rect.height / 2);
    return { railIsStuck: railRect.top === 0, belowRail: rect.top >= railRect.bottom, hit: bar.contains(hit) };
  }), 'count bar is below the stuck rail and receives pointer hits').toEqual({
    railIsStuck: true,
    belowRail: true,
    hit: true,
  });
};

// R2-2/F-1: guard production-rendered markup; overlap precondition prevents a vacuous hit test.
test('G-6 lets a workflow control beneath the pinned proposal receive a click', async ({ page }) => {
  await importPoolToDecide(page);

  const decideTab = page.locator('[role="tab"][aria-label="Cut"]');
  await decideTab.click();
  await expect(decideTab).toHaveAttribute('aria-selected', 'true');
  // The Decide step no longer guarantees cut rounds is expanded; expand it through the UI before controls enter the accessibility tree.
  await expandCutLabSection(page, 'cut-lab-section-cut-rounds');
  // Expand Tune quantities purely to give the page enough scroll room for the sticky proposal to reach maximum travel; without it the overlap precondition is unreachable rather than false.
  await expandCutLabSection(page, 'cut-lab-section-tune');

  const details = page.locator('details[data-cut-lab-delta-expander]');
  const summary = details.locator(':scope > summary');
  await expect(summary, 'details[data-cut-lab-delta-expander] > summary is absent: proposal rendered without metric deltas and the guard has lost its target').toBeVisible();
  const wasOpen = await details.evaluate((element) => (element as HTMLDetailsElement).open);

  const measure = () => page.evaluate(() => {
    const pinnedSelector = matchMedia('(max-width: 640px)').matches
      ? '.cutlab-proposal__decision-strip'
      : '.cutlab-proposal--pinned';
    const pinned = document.querySelector<HTMLElement>(pinnedSelector);
    const summary = document.querySelector<HTMLElement>('details[data-cut-lab-delta-expander] > summary');
    if (!pinned || !summary) throw new Error('Pinned proposal or delta-expander summary was not rendered.');

    const pinnedRect = pinned.getBoundingClientRect();
    const summaryRect = summary.getBoundingClientRect();
    const x = summaryRect.x + summaryRect.width / 2;
    const y = summaryRect.y + summaryRect.height / 2;
    const hit = document.elementFromPoint(x, y);
    const capturingRects = [...pinned.querySelectorAll<HTMLElement>('.cutlab-proposal__pinned-actions, button')]
      .map((element) => element.getBoundingClientRect())
      .filter((rect) => rect.left <= x && x <= rect.right)
      .sort((left, right) => left.top - right.top);
    const gaps: Array<[number, number]> = [];
    let coveredBottom = pinnedRect.top;
    for (const rect of capturingRects) {
      const top = Math.max(rect.top, pinnedRect.top);
      const bottom = Math.min(rect.bottom, pinnedRect.bottom);
      if (bottom <= top) continue;
      if (top > coveredBottom) gaps.push([coveredBottom - pinnedRect.top, top - pinnedRect.top]);
      coveredBottom = Math.max(coveredBottom, bottom);
    }
    if (coveredBottom < pinnedRect.bottom) gaps.push([coveredBottom - pinnedRect.top, pinnedRect.bottom - pinnedRect.top]);
    const capturedByChild = capturingRects.some((rect) => y >= rect.top && y <= rect.bottom);
    return {
      pinnedRect: { left: pinnedRect.left, top: pinnedRect.top, right: pinnedRect.right, bottom: pinnedRect.bottom },
      summaryRect: { left: summaryRect.left, top: summaryRect.top, right: summaryRect.right, bottom: summaryRect.bottom },
      capturingRects: capturingRects.map((rect) => ({ left: rect.left, top: rect.top, right: rect.right, bottom: rect.bottom })),
      gaps,
      x,
      y,
      overlaps: x >= pinnedRect.left && x <= pinnedRect.right && y >= pinnedRect.top && y <= pinnedRect.bottom,
      capturedByChild,
      passesThrough: x >= pinnedRect.left && x <= pinnedRect.right && y >= pinnedRect.top && y <= pinnedRect.bottom && !capturedByChild,
      d: y - pinnedRect.top,
      isSummaryHit: hit === summary || Boolean(hit && summary.contains(hit)),
      hit: hit?.outerHTML ?? null,
      scrollY: window.scrollY,
      scrollHeight: document.documentElement.scrollHeight,
    };
  });

  // Why: d = summaryCentre - pinnedTop is monotone non-increasing in scrollY and is maximal at scroll top.
  // Measuring it anywhere else (mobile leaves the page saturated at scrollY 2008) reports the FLOOR, and the
  // reachability filter below then discards every band the summary could actually still descend through.
  await page.evaluate(() => window.scrollTo(0, 0));
  const initial = await measure();
  const targetGap = initial.gaps
    .filter(([top, bottom]) => (top + bottom) / 2 <= initial.d)
    .sort(([leftTop, leftBottom], [rightTop, rightBottom]) => (rightTop + rightBottom) - (leftTop + leftBottom))[0];
  if (!targetGap) throw new Error(`No reachable pinned pass-through gap; gaps=${JSON.stringify(initial.gaps)} d=${initial.d}`);

  const targetD = (targetGap[0] + targetGap[1]) / 2;
  let result = initial;
  let lo = 0;
  let hi = await page.evaluate(() => document.documentElement.scrollHeight - window.innerHeight);
  for (let attempt = 0; attempt < 30; attempt++) {
    const mid = (lo + hi) / 2;
    await page.evaluate((scrollY) => window.scrollTo(0, scrollY), mid);
    result = await measure();
    if (result.passesThrough) break;
    if (result.d > targetD) lo = mid;
    else hi = mid;
  }

  expect(result.passesThrough, `delta-expander summary centre must pass through pinned proposal; pinned=${JSON.stringify(result.pinnedRect)} summary=${JSON.stringify(result.summaryRect)} capturingRects=${JSON.stringify(result.capturingRects)} gaps=${JSON.stringify(result.gaps)} d=${result.d} targetD=${targetD} scrollY=${result.scrollY} scrollHeight=${result.scrollHeight}`).toBe(true);
  expect(result.isSummaryHit, `delta-expander summary centre must not be covered; elementFromPoint returned ${result.hit}`).toBe(true);
  await page.mouse.click(result.x, result.y);
  expect(await details.evaluate((element) => (element as HTMLDetailsElement).open), 'delta-expander open state flips after its centre receives a real click').toBe(!wasOpen);
});

test('Decide callout opens Plan and follows non-commander locks without reload', async ({ page }) => {
  await importPoolToDecide(page);
  await page.evaluate(() => document.documentElement.setAttribute('data-t2c-document', 'original'));
  const callout = page.locator('p.cutlab-lock-callout[data-cut-lab-lock-callout]');
  await expect(page.locator('tr[data-cut-lab-commander="true"] input[data-cut-lab-lock-card]')).toBeChecked();
  await expect(page.locator('tr[data-cut-lab-commander="false"] input[data-cut-lab-lock-card]:checked')).toHaveCount(0);
  await expect(callout).toBeVisible();
  await expect(callout).toContainText('Only your commander is locked.');
  await callout.getByRole('link', { name: 'Lock your pool', exact: true }).click();
  await expect(page.getByRole('tab', { name: 'Plan and lock', exact: true })).toHaveAttribute('aria-selected', 'true');
  const lockPool = page.locator('#cut-lab-section-lock-pool');
  await expect(lockPool).toHaveAttribute('open', '');
  await expect(lockPool).toBeInViewport();
  await expect(page.locator('dialog#cut-lab-reference')).not.toHaveAttribute('open', '');
  const lock = lockPool.locator('tr[data-cut-lab-card="Plains"] input[data-cut-lab-lock-card]');
  await lock.check();
  await expect(callout).toHaveAttribute('hidden', '');
  await page.getByRole('tab', { name: 'Cut', exact: true }).click();
  await expect(callout).toBeHidden();
  await page.getByRole('tab', { name: 'Plan and lock', exact: true }).click();
  await expandCutLabSection(page, 'cut-lab-section-lock-pool');
  await lock.uncheck();
  await expect(callout).not.toHaveAttribute('hidden', '');
  await page.getByRole('tab', { name: 'Cut', exact: true }).click();
  await expect(callout).toBeVisible();
  await expect(page.locator('html')).toHaveAttribute('data-t2c-document', 'original');
});

test('Manage packages opens Plan with Lock your pool and Packages in viewport', async ({ page }) => {
  await importPoolToDecide(page);
  await page.getByRole('link', { name: 'Manage packages', exact: true }).click();
  await expect(page.getByRole('tab', { name: 'Plan and lock', exact: true })).toHaveAttribute('aria-selected', 'true');
  await expect(page.locator('#cut-lab-section-lock-pool')).toHaveAttribute('open', '');
  const packages = page.locator('#cut-lab-section-packages');
  await expect(packages).toHaveAttribute('open', '');
  await expect(packages).toBeInViewport();
  await expect(page.locator('dialog#cut-lab-reference')).not.toHaveAttribute('open', '');
});

test('restart rounds wraps inside its Decide card at 390px', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await importPoolToDecide(page);
  await expandCutLabSection(page, 'cut-lab-section-cut-rounds');
  const restart = page.locator('[data-cut-lab-restart-rounds]');
  await expect(restart).toBeVisible();
  const bounds = await restart.evaluate((button) => {
    const card = button.closest('.result-panel');
    if (!card) throw new Error('Restart rounds must have a containing card.');
    const buttonBox = button.getBoundingClientRect();
    const cardBox = card.getBoundingClientRect();
    return {
      left: buttonBox.left, right: buttonBox.right,
      cardLeft: cardBox.left, cardRight: cardBox.right,
      scrollWidth: button.scrollWidth, clientWidth: button.clientWidth,
      whiteSpace: getComputedStyle(button).whiteSpace,
    };
  });
  expect(bounds.left).toBeGreaterThanOrEqual(bounds.cardLeft);
  expect(bounds.right).toBeLessThanOrEqual(bounds.cardRight);
  expect(bounds.scrollWidth).toBeLessThanOrEqual(bounds.clientWidth);
  expect(bounds.whiteSpace).not.toBe('nowrap');
});

test('lands on Review pool after importing and labels disclosures once', async ({ page }) => {
  await importPool(page, oversizedPool, { commander: 'Zur the Enchanter', landing: 'none' });

  await expect.soft(page.getByRole('tab', { name: 'Review pool' })).toHaveAttribute('aria-selected', 'true');
  const titles = [
    ['constraints', 'Constraints'],
    ['competes', 'How your pool competes'],
    ['by-type', 'By type'],
    ['by-subtype', 'By subtype'],
    ['structural', 'Structural findings'],
    ['role-floors', 'Role floors'],
    ['plan-panel', 'Plan profile'],
    ['lock-pool', 'Lock your pool'],
    ['packages', 'Packages'],
    ['cut-rounds', 'Cut rounds'],
    ['tune', 'Tune quantities'],
    ['goals', 'Goals'],
    ['export', 'Export'],
  ];
  for (const [id, title] of titles) {
    const details = page.locator(`#cut-lab-section-${id}`);
    const summary = details.locator(':scope > summary');
    await expect.soft(summary).toHaveText(title);
    await expect.soft(summary.getByRole('heading', { name: title, exact: true, includeHidden: true })).toHaveCount(1, { timeout: 700 });
    await expect.soft(details.getByRole('heading', { name: title, exact: true, includeHidden: true })).toHaveCount(1, { timeout: 700 });
  }
});

test('returns to the goals table after recalculating', async ({ page }) => {
  await importPool(page, oversizedPool, { commander: 'Zur the Enchanter', landing: 'none' });
  const goalsTab = page.getByRole('tab', { name: 'Check goals' });
  await goalsTab.click();
  const goals = page.locator('#cut-lab-section-goals');
  if (await goals.getAttribute('open') === null) {
    await goals.locator('summary').click();
  }
  const target = goals.getByRole('spinbutton').first();
  const nextTurn = await target.inputValue() === '7' ? '8' : '7';
  await target.fill(nextTurn);
  await goals.getByRole('button', { name: 'Recalculate goals' }).click();
  await expect.soft(page).toHaveURL(/\/cut-lab\/goals$/);
  await expect.soft(target).toHaveValue(nextTurn);
  await expect.soft(goalsTab).toHaveAttribute('aria-selected', 'true');
  await expect.soft(goals.locator('summary')).toBeInViewport({ ratio: 1 });
  await expect(goals).toBeFocused();
});

test('wraps long Structural findings combo badges on a phone', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto('/cut-lab');
  await page.locator('.cutlab-workspace').evaluate(workspace => {
    const finding = document.createElement('div');
    finding.className = 'cutlab-finding__item';
    finding.innerHTML = `<div class="kb-chip-area__chips">
      <button class="kb-chip cutlab-role-chip" type="button">
        <span>Underworld Breach</span>
        <span class="cutlab-combo-badge cutlab-combo-badge--near">Combo option: add Chandra, Hope's Beacon and The One Ring</span>
      </button>
    </div>`;
    // Model the narrow content column inside the mobile Structural findings card.
    finding.style.maxWidth = '14rem';
    workspace.append(finding);
  });
  const badge = page.getByText("Combo option: add Chandra, Hope's Beacon and The One Ring");
  await expect(badge).toBeVisible();
  expect(await badge.evaluate(element => {
    const text = document.createRange();
    text.selectNodeContents(element);
    return text.getClientRects().length;
  })).toBeGreaterThan(1);
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBe(390);
});

test('moves focus to Cut Lab heading after Back to top', async ({ page }) => {
  await page.goto('/cut-lab');
  await page.evaluate(() => {
    document.body.style.minHeight = '200vh';
    window.scrollTo(0, 500);
  });
  const backToTop = page.getByRole('button', { name: 'Back to top' });
  await backToTop.press('Enter');
  await expect(page.getByRole('heading', { name: 'Cut Lab', exact: true })).toBeFocused();
});

test('new package opens its editor and updates the row label', async ({ page }) => {
  await importPool(page, oversizedPool, { commander: 'Zur the Enchanter' });
  await page.getByRole('tab', { name: 'Plan and lock' }).click();
  await expandCutLabSection(page, 'cut-lab-section-lock-pool');
  const select = page.locator('select[data-cut-lab-package-card]').first();
  await select.selectOption('__new__');
  const input = page.locator('[data-cut-lab-new-package-input]');
  await expect(input).toBeVisible();
  await expect(input).toBeFocused();
  await expect(input).toBeInViewport();
  await input.fill('Test package');
  await page.locator('[data-cut-lab-new-package-save]').click();
  await expect(select.locator('option:checked')).toHaveText('Test package');
  await expect(select.locator('..').locator('.df-select__trigger')).toHaveText('Test package');
});

test('desktop pool scroll keeps the count and focused row unobscured', async ({ page, isMobile }) => {
  test.skip(isMobile, 'Desktop geometry only');
  await page.setViewportSize({ width: 1440, height: 900 });
  await importPool(page, oversizedPool, { commander: 'Zur the Enchanter' });
  await page.getByRole('tab', { name: 'Plan and lock' }).click();
  await page.getByRole('navigation', { name: 'Sections' }).getByRole('button', { name: 'Lock your pool', exact: true }).click();
  const section = page.locator('#cut-lab-section-lock-pool');
  await expect(section.locator('summary').first()).toBeInViewport({ ratio: 1 });
  const region = section.locator('.history-timeline__wrap');
  const count = section.locator('.cutlab-sticky-bar--pool');
  await expect.poll(() => region.evaluate(el => el.scrollHeight > el.clientHeight)).toBe(true);
  const lock = region.locator('tbody input[type="checkbox"]:enabled').last();
  await lock.focus();
  await expect(lock).toBeFocused();
  await expect.poll(async () => {
    const bar = await count.boundingBox();
    const row = await lock.locator('xpath=ancestor::tr').boundingBox();
    const scroll = await region.boundingBox();
    return !!bar && !!row && !!scroll && bar.y >= 0 && row.y >= bar.y + bar.height - 1
      && row.y + row.height <= Math.min(900, scroll.y + scroll.height) + 1;
  }).toBe(true);
  await expect.poll(() => region.evaluate(el => el.scrollTop)).toBeGreaterThan(0);
});
