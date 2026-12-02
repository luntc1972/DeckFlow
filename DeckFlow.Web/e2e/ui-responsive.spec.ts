import { expect, test } from './support/admin-fixtures';
import { submitImportPool } from './support/cut-lab-import';
import { withKnowledgeBaseEnabled } from './support/knowledge-base-flag';
import { cutLabPool, gotoOk } from './fixtures/cut-lab-pool';

// Guards the Phase-1 mobile UI changes so desktop behavior stays intact while
// mobile-specific navigation, layout defaults, and overflow fixes remain covered.

test('tool nav collapses on mobile and opens on desktop', async ({ page }) => {
  const isMobile = test.info().project.name.includes('mobile');
  const response = await gotoOk(page, '/deck-analysis');

  expect(response?.ok()).toBeTruthy();

  const toggle = page.locator('[data-tool-nav-menu-toggle]');
  const firstGroup = page.locator('.tool-nav__group').first();

  if (isMobile) {
    await expect(toggle).toBeVisible();
    await expect(firstGroup).not.toBeVisible();
    await expect(toggle).toHaveAttribute('aria-expanded', 'false');

    await toggle.click();

    await expect(toggle).toHaveAttribute('aria-expanded', 'true');
    await expect(firstGroup).toBeVisible();
    return;
  }

  await expect(toggle).toBeVisible();
  await toggle.click();
  await expect(firstGroup).toBeVisible();
});

test('verbosity layout picker available on mobile and defaults to Compact', async ({ page }) => {
  const isMobile = test.info().project.name.includes('mobile');
  const response = await gotoOk(page, '/deck-analysis');

  expect(response?.ok()).toBeTruthy();

  const picker = page.locator('[data-prompt-ui-mode-picker]');
  const form = page.locator('.prompt-packets-form');

  await expect(picker).toBeVisible();
  await expect(form).toBeVisible();

  if (isMobile) {
    await expect(form).toHaveAttribute('data-prompt-ui-mode', 'focused');
    await expect(page.locator('[data-prompt-ui-mode-button="focused"]')).toHaveClass(/is-active/);
    return;
  }

  await expect(form).toHaveAttribute('data-prompt-ui-mode', 'guided');
  await expect(page.locator('[data-prompt-ui-mode-button="guided"]')).toHaveClass(/is-active/);
});

test('download-session button is not the primary run-button on mobile', async ({ page }) => {
  const isMobile = test.info().project.name.includes('mobile');
  const response = await gotoOk(page, '/deck-analysis');

  expect(response?.ok()).toBeTruthy();

  const downloadButton = page.locator('.prompt-sticky-download__button');

  await expect(downloadButton).toBeVisible();

  if (!isMobile) {
    return;
  }

  const nextButton = page.locator('[data-prompt-next-step]').first();
  await expect(nextButton).toBeVisible();

  const downloadBackground = await downloadButton.evaluate((element) => getComputedStyle(element).backgroundColor);
  const nextBackground = await nextButton.evaluate((element) => getComputedStyle(element).backgroundColor);

  expect(downloadBackground).not.toBe(nextBackground);
});

test('mobile workflow stepper is compact (no hidden scroll, numbers shown)', async ({ page }) => {
  const isMobile = test.info().project.name.includes('mobile');
  const response = await gotoOk(page, '/deck-analysis');

  expect(response?.ok()).toBeTruthy();

  const nav = page.locator('.prompt-step-nav');
  await expect(nav).toBeVisible();
  expect(await nav.count()).toBeGreaterThan(0);

  const tabs = nav.locator('.prompt-step-tab');
  const firstTab = nav.locator('.prompt-step-tab').first();
  const firstNumber = firstTab.locator('.prompt-step-tab__num');
  const firstLabel = firstTab.locator('.prompt-step-tab__label');

  if (isMobile) {
    expect(await nav.evaluate((el) => el.scrollWidth <= el.clientWidth + 2)).toBe(true);
    await expect(nav).not.toHaveClass(/prompt-step-nav--labeled/);
    await expect(firstNumber).toBeVisible();
    await expect(firstLabel).toBeHidden();
    const tabMetrics = await tabs.evaluateAll(elements => elements.map(element => {
      const rect = element.getBoundingClientRect();
      return { width: rect.width, height: rect.height };
    }));
    expect(tabMetrics.every(tab => tab.width === 44 && tab.height === 44)).toBe(true);
    return;
  }

  await expect(firstLabel).toBeVisible();
  await expect(firstNumber).toBeHidden();
});

// The Knowledge Base describe holds the admin lock in beforeAll, so scope tool flags here.
test.describe('Cut Lab responsive behavior', () => {
  test.use({ enabledTools: ['Cut Lab'] });

  test('Cut Lab mobile workflow stepper shows its short step names', async ({ page }) => {
    const isMobile = test.info().project.name.includes('mobile');
    const response = await gotoOk(page, '/cut-lab');

    expect(response?.ok()).toBeTruthy();

    await page.locator('#cut-lab-input-source').selectOption('PasteText');
    await page.locator('#cut-lab-deck-text').fill(cutLabPool);
    await submitImportPool(page);

    const nav = page.locator('.prompt-step-nav');
    const tabs = nav.locator('.prompt-step-tab');
    await expect(tabs).toHaveCount(5);

    const fullNames = ['Review pool', 'Plan and lock', 'Cut', 'Check goals', 'Export'];
    const shortNames = ['Review', 'Plan', 'Cut', 'Goals', 'Export'];
    for (const [index, tab] of (await tabs.all()).entries()) {
      await expect(tab).toHaveAccessibleName(fullNames[index]);
      const label = tab.locator(isMobile ? '.prompt-step-tab__short-label' : '.prompt-step-tab__label');
      await expect(label).toHaveText(isMobile ? shortNames[index] : fullNames[index]);
      await expect(label).toBeVisible();
    }

    const cut = nav.getByRole('tab', { name: 'Cut', exact: true });
    const count = cut.locator('.prompt-step-tab__description');
    await expect(cut).toHaveAccessibleDescription(/^[1-9]\d* left$/);
    await expect(count).toBeVisible();

    if (!isMobile) {
      return;
    }

    const cutBounds = (await cut.boundingBox())!;
    const countBounds = (await count.boundingBox())!;
    expect(countBounds.x).toBeGreaterThanOrEqual(cutBounds.x);
    expect(countBounds.x + countBounds.width).toBeLessThanOrEqual(cutBounds.x + cutBounds.width);
    await expect(nav).toHaveClass(/prompt-step-nav--labeled/);

    const tabMetrics = await tabs.evaluateAll(elements => elements.map(element => {
      const rect = element.getBoundingClientRect();
      return { text: (element as HTMLElement).innerText.replace(/\s+/g, ''), width: rect.width, height: rect.height };
    }));
    expect(tabMetrics).toEqual(expect.arrayContaining([
      expect.objectContaining({ text: '1Review' }),
      expect.objectContaining({ text: '2Plan' }),
      expect.objectContaining({ text: expect.stringMatching(/^3Cut[1-9]\d*left$/) }),
      expect.objectContaining({ text: '4Goals' }),
      expect.objectContaining({ text: '5Export' }),
    ]));
    expect(tabMetrics.every(tab => tab.width >= 44 && tab.height >= 44)).toBe(true);
    // Why: The rail fits without scrolling since the G2 step-rail redesign.
    const navBounds = await nav.boundingBox();
    expect(navBounds).not.toBeNull();
    for (const tab of await tabs.all()) {
      const bounds = await tab.boundingBox();
      expect(bounds).not.toBeNull();
      expect(bounds!.x).toBeGreaterThanOrEqual(navBounds!.x - 0.5);
      expect(bounds!.y).toBeGreaterThanOrEqual(navBounds!.y - 0.5);
      expect(bounds!.x + bounds!.width).toBeLessThanOrEqual(navBounds!.x + navBounds!.width + 0.5);
      expect(bounds!.y + bounds!.height).toBeLessThanOrEqual(navBounds!.y + navBounds!.height + 0.5);
    }
    for (const label of await tabs.locator('.prompt-step-tab__label').all()) {
      expect(await label.evaluate(element => element.scrollWidth <= element.clientWidth + 1)).toBe(true);
    }
  });
});

test('deck primer section groups collapse on mobile', async ({ page }) => {
  const isMobile = test.info().project.name.includes('mobile');
  const response = await gotoOk(page, '/deck-primer');

  expect(response?.ok()).toBeTruthy();

  const groups = page.locator('details.primer-group');
  const groupCount = await groups.count();

  expect(groupCount).toBeGreaterThan(1);

  const firstGroup = groups.first();
  const secondGroup = groups.nth(1);

  if (isMobile) {
    expect(await firstGroup.evaluate((element) => (element as HTMLDetailsElement).open)).toBe(true);
    expect(await secondGroup.evaluate((element) => (element as HTMLDetailsElement).open)).toBe(false);
    return;
  }

  expect(await firstGroup.evaluate((element) => (element as HTMLDetailsElement).open)).toBe(true);
  expect(await secondGroup.evaluate((element) => (element as HTMLDetailsElement).open)).toBe(true);
});

test.describe('content kb responsive behavior', () => {
  withKnowledgeBaseEnabled();

test('content kb filters collapse on mobile', async ({ page }) => {
  const isMobile = test.info().project.name.includes('mobile');
  const response = await gotoOk(page, '/content-kb');

  expect(response?.ok()).toBeTruthy();

  const filters = page.locator('details.kb-filters');
  const filterCount = await filters.count();

  if (filterCount === 0) {
    test.skip();
  }

  if (isMobile) {
    expect(await filters.evaluate((element) => (element as HTMLDetailsElement).open)).toBe(false);

    await page.locator('.kb-filters__summary').click();

    expect(await filters.evaluate((element) => (element as HTMLDetailsElement).open)).toBe(true);
    return;
  }

  expect(await filters.evaluate((element) => (element as HTMLDetailsElement).open)).toBe(true);
});

test('content kb card is tappable', async ({ page }) => {
  const response = await gotoOk(page, '/content-kb');

  expect(response?.ok()).toBeTruthy();

  const cards = page.locator('[data-kb-entry]');
  if ((await cards.count()) === 0) {
    test.skip();
  }

  const firstCard = cards.first();
  const titleLink = firstCard.locator('.hub-card__title a');
  const detailHref = await titleLink.getAttribute('href');

  expect(detailHref).toBeTruthy();

  await firstCard.locator('.hub-card__description').click();

  expect(page.url()).toContain(detailHref ?? '/content-kb/');
});

test('content kb search box is not oversized on desktop', async ({ page }) => {
  const isMobile = test.info().project.name.includes('mobile');
  if (isMobile) {
    // Mobile stacks the filter bar in a column; this guards the desktop-only
    // sizing regression (search input formerly stretched full-width and grew
    // vertically to the open filters block height).
    test.skip();
  }

  const response = await gotoOk(page, '/content-kb');
  expect(response?.ok()).toBeTruthy();

  const search = page.locator('[data-kb-search]');
  const bar = page.locator('.kb-filter-bar');
  const details = page.locator('details.kb-filters');

  await expect(search).toBeVisible();

  const searchBox = await search.boundingBox();
  const barBox = await bar.boundingBox();
  const detailsBox = await details.boundingBox();

  expect(searchBox).not.toBeNull();
  expect(barBox).not.toBeNull();
  expect(detailsBox).not.toBeNull();

  // Horizontal: `flex: 0 1 22rem` caps the search input (~352px @ 16px root)
  // instead of letting it stretch across the whole filter bar.
  expect(searchBox!.width).toBeLessThanOrEqual(420);
  expect(searchBox!.width).toBeLessThan(barBox!.width * 0.75);

  // Vertical: `align-items: flex-start` keeps the search input at its natural
  // control height rather than stretching to fill the filter bar. (The Filters
  // disclosure now lays its selects out as a horizontal grid on an inner wrapper,
  // so the open block is short — we no longer assert it is taller than the search
  // box; the search-box height cap is the real regression guard.)
  expect(searchBox!.height).toBeLessThanOrEqual(60);
});

test('content kb enhanced filters do not create desktop horizontal overflow', async ({ page }) => {
  if (test.info().project.name.includes('mobile')) {
    test.skip();
  }

  const response = await gotoOk(page, '/content-kb');
  expect(response?.ok()).toBeTruthy();

  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth + 1)).toBeTruthy();
});

});

for (const route of ['/deck-analysis', '/deck-primer', '/sync', '/card-lookup']) {
  test(`no horizontal overflow on key pages: ${route}`, async ({ page }) => {
    const response = await gotoOk(page, route);

    expect(response?.ok()).toBeTruthy();
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth + 1)).toBeTruthy();
  });
}

test('readonly output textareas get a readable height on mobile without uncapping inputs', async ({ page }) => {
  const isMobile = test.info().project.name.includes('mobile');
  await gotoOk(page, '/judge-questions');

  await page.locator('[data-judge-result]').evaluate((element) => element.classList.remove('hidden'));

  const outputHeight = await page.locator('#judge-prompt-output').evaluate((element) => element.clientHeight);
  const viewportHeight = await page.evaluate(() => window.innerHeight);

  if (isMobile) {
    expect(outputHeight).toBeGreaterThanOrEqual(0.4 * viewportHeight);

    const inputHeight = await page.locator('#judge-question-text').evaluate((element) => element.clientHeight);
    expect(inputHeight).toBeLessThanOrEqual(200);
  } else {
    expect(outputHeight).toBeGreaterThanOrEqual(200);
    expect(outputHeight).toBeLessThanOrEqual(400);
  }
});
