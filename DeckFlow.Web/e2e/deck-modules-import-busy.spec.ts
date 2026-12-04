import { expect, test } from './support/admin-fixtures';

test.use({ enabledTools: ['Deck Modules'] });

test('disables Import deck during the request and restores focus when it finishes', async ({ page }) => {
  await page.goto('/deck-modules');
  await page.locator('#deck-modules-input-source').selectOption('PasteText');
  await page.locator('#deck-modules-deck-text').fill('Commander\n1 Tracer Commander\n\nDeck\n1 Tracer Main One');

  const form = page.locator('[data-deck-modules-import-form]');
  const button = form.getByRole('button', { name: 'Import deck', exact: true });
  let releaseImport!: () => void;
  const importHeld = new Promise<void>(resolve => { releaseImport = resolve; });
  await page.route('**/deck-modules/import', async route => {
    await importHeld;
    await route.continue();
  }, { times: 1 });

  const response = page.waitForResponse('/deck-modules/import');
  try {
    await button.click();
    await expect(button).toBeDisabled();
    await expect(form).toHaveAttribute('aria-busy', 'true');
  } finally {
    releaseImport();
  }

  expect((await response).status()).toBe(200);
  await expect(button).toBeEnabled();
  await expect(form).not.toHaveAttribute('aria-busy');
  await expect.poll(() => page.evaluate(() => document.activeElement === document.body)).toBe(false);
});
