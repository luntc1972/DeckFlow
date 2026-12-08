import type { Page } from '@playwright/test';
import { expect, test } from './support/admin-fixtures';
import { addAlternative, pasteImport } from './support/deck-modules-import';
import { assertLegalityLookupOff, assertPageLegalityLookupOff, compileGuarded, type DeckModulesCompileReport } from './support/legality-lookup-guard';

test.setTimeout(120_000);
test.use({ enabledTools: ['Deck Modules'] });

async function prepareDeck(page: Page) {
  await page.goto('/deck-modules');
  const response = await pasteImport(page, 'Commander\n1 Krenko, Mob Boss\n\nDeck\n1 Sol Ring\n1 Lightning Bolt');
  expect(response.status()).toBe(200);
  await expect(page.locator('[data-deck-modules-entries="unassigned"] tr')).toHaveCount(2);
  for (const name of ['Alpha Plan', 'Beta Plan']) {
    await addAlternative(page, name, 'Casual', `Build around ${name}.`);
  }
  await page.locator('[data-deck-modules-select-all="unassigned"]').check();
  await page.locator('[data-deck-modules-move="unassigned:core"]').click();
  await expect(page.locator('[data-deck-modules-entries="core"] tr')).toHaveCount(2);
}

async function compile(page: Page): Promise<DeckModulesCompileReport> {
  const report = await compileGuarded(page, page.locator('[data-deck-modules-compile]'));
  await expect(page.locator('.deck-modules__report')).toBeVisible();
  return report;
}

test('lookup off states once that legality was not checked', async ({ page }) => {
  await prepareDeck(page);
  const report = await compile(page);
  expect(report.diagnostics).toEqual(expect.arrayContaining([
    expect.objectContaining({ rule: 'UnverifiableCardFacts', affectedIdentifiers: expect.arrayContaining(['Sol Ring']) }),
  ]));
  expect(report.diagnostics).not.toEqual(expect.arrayContaining([expect.objectContaining({ rule: 'BannedCard' })]));
  expect(report.diagnostics).not.toEqual(expect.arrayContaining([expect.objectContaining({ rule: 'ColorIdentity' })]));

  const diagnostics = page.locator('[data-deck-modules-diagnostics] li');
  const notChecked = diagnostics.filter({ hasText: 'Legality was not checked' });
  await expect(notChecked).toHaveCount(1);
  await expect(notChecked).toHaveText('Legality was not checked: card lookup is turned off. This is not a finding about your deck.');
  await expect(diagnostics.filter({ hasText: 'Legality could not be verified for' })).toHaveCount(0);
  await expect(diagnostics.filter({ hasText: 'Color identity was not checked' })).toHaveCount(0);
  await expect(page.locator('[data-deck-modules-verified]')).toBeHidden();
});

test('verified line follows the compile response', async ({ page }) => {
  await prepareDeck(page);
  await assertPageLegalityLookupOff(page);
  await page.route('**/deck-modules/compile', async route => {
    const response = await route.fetch();
    const json = await response.json();
    assertLegalityLookupOff(json);
    await route.fulfill({ response, json: { ...json, diagnostics: [], isVerifiedLegal: true, legalityLookupDisabled: false } });
  });
  const [response] = await Promise.all([
    page.waitForResponse('/deck-modules/compile'),
    page.locator('[data-deck-modules-compile]').click(),
  ]);
  expect(response.status()).toBe(200);
  await expect(page.locator('.deck-modules__report')).toBeVisible();
  const verified = page.locator('[data-deck-modules-verified]');
  await expect(verified).toBeVisible();
  await expect(verified).toHaveText(
    'No legality findings. Checked with Scryfall card data: no banned or not legal cards, no card over its Commander copy limit, and no card outside the command zone color identity.');
  await expect(verified.locator('strong')).toHaveText('No legality findings.');
  await page.unroute('**/deck-modules/compile');
  await compile(page);
  await expect(verified).toBeHidden();
});
