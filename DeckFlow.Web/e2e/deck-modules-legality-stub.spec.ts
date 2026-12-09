// Why: success decks must run first and the outage test last (05-03), because the
// singleton resolver's outage gate persists across requests.
import type { Page } from '@playwright/test';
import { expect, test } from './support/admin-fixtures';
import { addAlternative, pasteImport } from './support/deck-modules-import';
import { blockLiveScryfall, compileOnStubServer, openDeckModulesOnStubServer } from './support/scryfall-stub-guard';

test.use({ enabledTools: ['Deck Modules'], permissions: ['clipboard-read', 'clipboard-write'] });
test.describe.configure({ mode: 'serial', timeout: 180_000 });

async function prepareStubDeck(page: Page, deckText: string, rowCount: number): Promise<void> {
  await openDeckModulesOnStubServer(page);
  const response = await pasteImport(page, deckText);
  expect(response.status()).toBe(200);
  await expect(page.locator('[data-deck-modules-entries="unassigned"] tr')).toHaveCount(rowCount);
  for (const name of ['Alpha Plan', 'Beta Plan']) {
    await addAlternative(page, name, 'Casual', `Build around ${name}.`);
  }
  await page.locator('[data-deck-modules-select-all="unassigned"]').check();
  await page.locator('[data-deck-modules-move="unassigned:core"]').click();
  await expect(page.locator('[data-deck-modules-entries="core"] tr')).toHaveCount(rowCount);
}

test('lookup on against the Scryfall stub reports banned, over-cap and off-colour cards as findings', async ({ page }) => {
  const attempted = await blockLiveScryfall(page);
  await prepareStubDeck(page, 'Commander\n1 Krenko, Mob Boss\n\nDeck\n2 Sol Ring\n1 Mana Crypt\n1 Counterspell\n8 Seven Dwarves\n87 Mountain', 5);
  const report = await compileOnStubServer(page, page.locator('[data-deck-modules-compile]'));
  expect(report.diagnostics.map(diagnostic => diagnostic.rule).sort()).toEqual(['BannedCard', 'ColorIdentity', 'Singleton']);
  expect(report.isVerifiedLegal).toBe(false);
  expect(report.legalityLookupDisabled).toBe(false);
  await expect(page.locator('[data-deck-modules-feedback="actions"] [data-deck-modules-live]')).toHaveText('Compiled. 3 legality findings.');
  const findings = page.locator('[data-deck-modules-diagnostic-group="findings"] li');
  await expect(findings).toHaveCount(3);
  await expect(findings.getByText('Banned or not legal in Commander: Mana Crypt.', { exact: true })).toHaveCount(1);
  await expect(findings.getByText('Outside the command zone color identity: Counterspell.', { exact: true })).toHaveCount(1);
  const singleton = findings.filter({ hasText: 'More copies than Commander allows:' });
  await expect(singleton).toContainText('Sol Ring');
  await expect(singleton).toContainText('Seven Dwarves');
  for (const name of ['Mana Crypt', 'Counterspell', 'Mountain', 'Krenko']) {
    await expect(singleton).not.toContainText(name);
  }
  await expect(page.locator('[data-deck-modules-verified]')).toBeHidden();
  await expect(page.getByText('Compiled deck has', { exact: false })).toHaveCount(0);
  await expect(page.locator('[data-deck-modules-diagnostic-group="notices"]')).toHaveCount(0);
  await expect(page.locator('[data-deck-modules-report-total]')).toHaveText('100');
  expect(attempted.filter(url => url.startsWith('https://api.scryfall.com/'))).toEqual([]);
});
