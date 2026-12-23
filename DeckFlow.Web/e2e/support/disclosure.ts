import { expect, type Page } from '@playwright/test';

export async function openDisclosure(page: Page, id: string): Promise<void> {
  const disclosure = page.locator(`#${id}`);
  if (await disclosure.evaluate((element: HTMLDetailsElement) => !element.open)) {
    await disclosure.locator(':scope > summary').click();
  }
  await expect(disclosure).toHaveJSProperty('open', true);
}
