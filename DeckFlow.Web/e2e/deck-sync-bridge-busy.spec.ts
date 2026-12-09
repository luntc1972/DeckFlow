import { expect, test } from '@playwright/test';

test('convert deck shows inline bridge guidance and clears the busy overlay when the extension is missing', async ({ page }) => {
  const response = await page.goto('/convert');
  expect(response?.ok()).toBeTruthy();

  await page.locator('select[name="InputSource"]').selectOption('PublicUrl');
  await page.locator('input[name="DeckUrl"]').fill('https://www.moxfield.com/decks/test-deckflow-bridge');
  await page.getByRole('button', { name: 'Convert' }).click();

  const error = page.locator('form input[name="DeckUrl"] + [role="alert"]');
  await expect(error).toBeVisible();
  await expect(error).toContainText('Moxfield URLs require the DeckFlow Bridge extension.');
  await expect(error.getByRole('link', { name: 'Open the install page' })).toHaveAttribute('href', '/deckflow-bridge');
  await expect(page.locator('#busy-indicator')).toBeHidden();
});
