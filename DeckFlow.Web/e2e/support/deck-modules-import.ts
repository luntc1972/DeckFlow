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
