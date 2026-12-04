import { expect, test } from './support/admin-fixtures';
import type { Page } from '@playwright/test';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';

const winotaDeck = readFileSync(join(__dirname, 'fixtures', 'winota-cedh.txt'), 'utf8').trim();
const labels = {
  unassigned: {
    core: 'Move selected to Core',
    strategy: 'Move selected to Strategy',
    mana: 'Move selected to Mana Support',
  },
  core: {
    unassigned: 'Return selected to Unassigned',
    strategy: 'Move selected to Strategy',
    mana: 'Move selected to Mana Support',
  },
  strategy: {
    unassigned: 'Return selected to Unassigned',
    core: 'Move selected to Core',
    mana: 'Move selected to Mana Support',
  },
  mana: {
    unassigned: 'Return selected to Unassigned',
    core: 'Move selected to Core',
    strategy: 'Move selected to Strategy',
  },
};

type Panel = keyof typeof labels;
type Bounds = { left: number; right: number; top: number; bottom: number };

test.setTimeout(180_000);
test.use({ enabledTools: ['Deck Modules'] });

async function importWinota(page: Page) {
  await page.goto('/deck-modules');
  await page.locator('#deck-modules-input-source').selectOption('PasteText');
  await page.locator('#deck-modules-deck-text').fill(winotaDeck);
  const importResponse = page.waitForResponse('/deck-modules/import');
  await page.getByRole('button', { name: 'Import deck' }).click();
  expect((await importResponse).status()).toBe(200);

  const checkboxes = page.locator('[data-deck-modules-entries="unassigned"] input[type="checkbox"]');
  await expect(checkboxes.first()).toBeAttached();
  const count = await checkboxes.count();
  expect(count).toBeGreaterThanOrEqual(150);
  return checkboxes;
}

function moveButtons(page: Page, panel: Panel) {
  return page.locator(`[data-deck-modules-move^="${panel}:"]`);
}

async function assertBarReachable(page: Page, panel: Panel, bounds: Bounds, minHeight: number) {
  const buttons = moveButtons(page, panel);
  await expect(buttons).toHaveCount(3);

  for (const button of await buttons.all()) {
    const label = (await button.getAttribute('data-deck-modules-move'))?.split(':')[1];
    const box = await button.evaluate(element => element.getBoundingClientRect().toJSON() as DOMRect);
    expect(
      box.left >= bounds.left - 1 && box.right <= bounds.right + 1 &&
      box.top >= bounds.top - 1 && box.bottom <= bounds.bottom + 1,
      `${panel} ${label} inside bounds`,
    ).toBe(true);
    expect(box.height, `${panel} ${label} min height`).toBeGreaterThanOrEqual(minHeight);

    const uncovered = await button.evaluate((element, { left, right, top, bottom }) => {
      const points = [
        [(left + right) / 2, (top + bottom) / 2],
        [left + 3, top + 3],
        [right - 3, top + 3],
        [left + 3, bottom - 3],
        [right - 3, bottom - 3],
      ];
      const previousPointerEvents = element.style.pointerEvents;
      // Why: aria-disabled .run-button styles set pointer-events: none, so elementFromPoint skips disabled buttons.
      element.style.pointerEvents = 'auto';
      try {
        return points.every(([x, y]) => element.contains(document.elementFromPoint(x, y)));
      } finally {
        element.style.pointerEvents = previousPointerEvents;
      }
    }, box);
    expect(uncovered, `${panel} ${label} not covered`).toBe(true);

    const backToTop = page.locator('#back-to-top-button');
    if (await backToTop.isVisible()) {
      const backToTopBox = await backToTop.evaluate(element => element.getBoundingClientRect().toJSON() as DOMRect);
      expect(
        box.right <= backToTopBox.left || box.left >= backToTopBox.right ||
        box.bottom <= backToTopBox.top || box.top >= backToTopBox.bottom,
        `${panel} ${label} clear of back-to-top`,
      ).toBe(true);
    }
  }
}

async function assertAccessibleNames(page: Page, panel: Panel) {
  for (const [target, label] of Object.entries(labels[panel])) {
    await expect(page.locator(`[data-deck-modules-move="${panel}:${target}"]`)).toHaveAccessibleName(label);
  }
}

async function scrollRowToViewportCentre(page: Page, panel: Panel, index: number) {
  const row = page.locator(`[data-deck-modules-entries="${panel}"] tr`).nth(index);
  const { box, bounds, scrollY } = await row.evaluate(element => {
    element.scrollIntoView({ block: 'center', behavior: 'instant' });
    return {
      box: element.getBoundingClientRect().toJSON() as DOMRect,
      bounds: { left: 0, right: window.innerWidth, top: 0, bottom: window.innerHeight },
      scrollY: window.scrollY,
    };
  });
  expect(scrollY).toBeGreaterThan(0);
  expect(box.top >= bounds.top && box.bottom <= bounds.bottom).toBe(true);
  return bounds;
}

async function scrollUnassignedPanel(page: Page, width: number) {
  await page.setViewportSize({ width, height: 900 });
  await importWinota(page);
  const panel = page.locator('.deck-modules__assignment[aria-labelledby="deck-modules-unassigned-heading"]');
  const { bounds, target, actual } = await panel.evaluate(element => {
    element.scrollIntoView({ block: 'center', behavior: 'instant' });
    const rows = element.querySelector('[data-deck-modules-entries="unassigned"] tr');
    const scroller = [element, ...element.querySelectorAll('*')].find(candidate =>
      rows && candidate.contains(rows) &&
      ['auto', 'scroll'].includes(getComputedStyle(candidate).overflowY) &&
      candidate.scrollHeight - candidate.clientHeight > 1);
    if (!scroller) {
      throw new Error('No scroll container found for Unassigned rows');
    }
    const target = (scroller.scrollHeight - scroller.clientHeight) / 2;
    scroller.scrollTop = target;
    const { left, top } = element.getBoundingClientRect();
    const clientLeft = left + element.clientLeft;
    const clientTop = top + element.clientTop;
    return {
      bounds: {
        left: clientLeft,
        right: clientLeft + element.clientWidth,
        top: clientTop,
        bottom: clientTop + element.clientHeight,
      },
      target,
      actual: scroller.scrollTop,
    };
  });
  expect(actual).toBeGreaterThan(0);
  expect(Math.abs(actual - target)).toBeLessThanOrEqual(1);
  return bounds;
}

test('phone 390: Unassigned Move bar stays in the viewport mid-list', async ({ page }, testInfo) => {
  test.skip(testInfo.project.name !== 'chromium-mobile', 'Mobile-only layout check.');
  await importWinota(page);
  const bounds = await scrollRowToViewportCentre(page, 'unassigned', 74);
  await assertBarReachable(page, 'unassigned', bounds, 44);
  await assertAccessibleNames(page, 'unassigned');
});

test('phone 390: Strategy Move bar stays in the viewport mid-list', async ({ page }, testInfo) => {
  test.skip(testInfo.project.name !== 'chromium-mobile', 'Mobile-only layout check.');
  const checkboxes = await importWinota(page);
  await page.locator('#deck-modules-name').fill('Winota strategy');
  await page.locator('#deck-modules-profile').selectOption('Casual');
  await page.locator('#deck-modules-plan').fill('Develop a board of non-Human attackers for Winota.');
  await page.locator('[data-deck-modules-add-alternative]').click();
  await checkboxes.evaluateAll(elements => {
    for (const checkbox of elements.slice(0, 60) as HTMLInputElement[]) {
      checkbox.checked = true;
    }
  });
  await page.locator('[data-deck-modules-move="unassigned:strategy"]').click();
  await expect(page.locator('[data-deck-modules-entries="strategy"] tr')).toHaveCount(60);

  const ancestors = await moveButtons(page, 'strategy').first().evaluate(button => {
    const ancestors = [];
    for (let element = button.parentElement; element; element = element.parentElement) {
      const { overflow, position } = getComputedStyle(element);
      ancestors.push({ tag: element.tagName, className: element.className, overflow, position });
    }
    return ancestors;
  });
  await testInfo.attach('ancestors', {
    body: JSON.stringify(ancestors, null, 2),
    contentType: 'application/json',
  });

  const bounds = await scrollRowToViewportCentre(page, 'strategy', 29);
  await assertBarReachable(page, 'strategy', bounds, 44);
  await assertAccessibleNames(page, 'strategy');
});

test('tablet 800: Unassigned Move bar stays inside the panel scrollport', async ({ page }, testInfo) => {
  test.skip(testInfo.project.name !== 'chromium-desktop', 'Desktop project layout check.');
  const bounds = await scrollUnassignedPanel(page, 800);
  await assertBarReachable(page, 'unassigned', bounds, 44);
});

test('desktop 1280: Unassigned Move bar stays inside the panel scrollport', async ({ page }, testInfo) => {
  test.skip(testInfo.project.name !== 'chromium-desktop', 'Desktop project layout check.');
  const bounds = await scrollUnassignedPanel(page, 1280);
  await assertBarReachable(page, 'unassigned', bounds, 41);
  await assertAccessibleNames(page, 'unassigned');
});
