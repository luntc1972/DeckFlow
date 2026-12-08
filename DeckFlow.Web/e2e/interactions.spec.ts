import { expect, test } from '@playwright/test';
test.describe.configure({ mode: 'serial' });

test('deck primer exposes bracket and section controls', async ({ page }) => {
  const response = await page.goto('/deck-primer');

  expect(response?.ok()).toBeTruthy();
  expect(await page.locator('script[src*="primer-selection.js"]').count()).toBeGreaterThan(0);
  await expect(page.locator('[data-primer-bracket]')).toBeVisible();
  await expect(page.locator('[data-primer-section-checkbox]').first()).toBeVisible();
});

for (const view of [
  { name: 'desktop', width: 1280, height: 900 },
  { name: 'mobile', width: 390, height: 844 },
]) {
  test(`deck primer step tabs are wired and scroll-navigate (${view.name})`, async ({ page }) => {
    const consoleErrors: string[] = [];
    page.on('console', (message) => {
      if (message.type() === 'error') {
        consoleErrors.push(message.text());
      }
    });

    await page.setViewportSize({ width: view.width, height: view.height });
    const response = await page.goto('/deck-primer');
    expect(response?.ok()).toBeTruthy();

    const tabs = page.locator('[data-primer-show-step]');
    await expect(tabs).toHaveCount(3);

    // Every tab's aria-controls target section must exist — the scroll-nav anchors.
    for (const id of ['primer-step-panel-1', 'primer-step-panel-2', 'primer-step-panel-3']) {
      await expect(page.locator(`#${id}`)).toHaveCount(1);
    }

    // Clicking a tab must run the handler: roving selection moves to the clicked tab.
    const step2 = tabs.nth(1);
    await step2.click();
    await expect(step2).toHaveAttribute('aria-selected', 'true');
    await expect(tabs.nth(0)).toHaveAttribute('aria-selected', 'false');

    expect(consoleErrors).toEqual([]);
  });
}

test('manabase hero keeps the deck-input tool above the mobile fold', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  const response = await page.goto('/manabase');
  expect(response?.ok()).toBeTruthy();

  // The long methodology copy is collapsed by default so the purpose + tool are reachable.
  const detail = page.locator('.hero-detail');
  await expect(detail).toHaveCount(1);
  expect(await detail.evaluate((el) => (el as HTMLDetailsElement).open)).toBe(false);

  // The deck-input method selector must sit within the mobile viewport (above the fold).
  const toolTop = await page.locator('#manabase-input-source').evaluate((el) => el.getBoundingClientRect().top);
  expect(toolTop).toBeLessThan(844);

  // "How it works" expands to reveal the full methodology.
  await page.locator('.hero-detail > summary').click();
  expect(await detail.evaluate((el) => (el as HTMLDetailsElement).open)).toBe(true);
});

test('manabase exposes a Load deck step before Analyze', async ({ page }) => {
  const response = await page.goto('/manabase');
  expect(response?.ok()).toBeTruthy();

  // Both submit buttons exist; Load posts to the dedicated detect-costs action.
  const loadButton = page.locator('.manabase-load-button');
  await expect(loadButton).toBeVisible();
  await expect(loadButton).toHaveAttribute('formaction', /\/manabase\/load$/);
  await expect(page.getByRole('button', { name: 'Analyze Mana Base' })).toBeVisible();
});
