import { expect } from '@playwright/test';
import type { Page, Response } from '@playwright/test';

interface PasteImportOptions {
  exact?: boolean;
  waitForResponse?: boolean;
}

export function pasteImport(
  page: Page, deck: string, options?: PasteImportOptions & { waitForResponse?: true },
): Promise<Response>;
export function pasteImport(
  page: Page, deck: string, options: PasteImportOptions & { waitForResponse: false },
): Promise<void>;
export async function pasteImport(
  page: Page, deck: string, { exact = false, waitForResponse = true }: PasteImportOptions = {},
): Promise<Response | void> {
  await page.locator('#deck-modules-input-source').selectOption('PasteText');
  await page.locator('#deck-modules-deck-text').fill(deck);
  const button = page.getByRole('button', { name: 'Import deck', exact });
  if (!waitForResponse) {
    await button.click();
    return;
  }

  const [response] = await Promise.all([
    page.waitForResponse('/deck-modules/import'),
    button.click(),
  ]);
  return response;
}

export async function addAlternative(
  page: Page, name: string, profile: 'Casual' | 'Cedh', plan: string,
): Promise<void> {
  await page.locator('[data-deck-modules-name]').fill(name);
  await page.locator('[data-deck-modules-profile]').selectOption(profile);
  await page.locator('[data-deck-modules-plan]').fill(plan);
  await page.locator('[data-deck-modules-add-alternative]').click();
}

export async function prepareDeck(page: Page, cardNames: readonly string[]) {
  await page.goto('/deck-modules');
  const response = await pasteImport(page, `Commander\n1 Krenko, Mob Boss\n\nDeck\n${cardNames.map(name => `1 ${name}`).join('\n')}`);
  expect(response.status()).toBe(200);
  await expect(page.locator('[data-deck-modules-entries="unassigned"] tr')).toHaveCount(cardNames.length);
  for (const name of ['Alpha Plan', 'Beta Plan']) {
    await addAlternative(page, name, 'Casual', `Build around ${name}.`);
  }
  await page.locator('[data-deck-modules-select-all="unassigned"]').check();
  await page.locator('[data-deck-modules-move="unassigned:core"]').click();
  await expect(page.locator('[data-deck-modules-entries="core"] tr')).toHaveCount(cardNames.length);
}
