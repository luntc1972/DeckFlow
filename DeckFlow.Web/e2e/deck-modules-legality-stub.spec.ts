// Why: success decks must run first and the outage test last (05-03), because the
// singleton resolver's 2-minute outage gate persists across requests. Re-runs inside
// that window work only because the Findings names are already in the positive cache.
import { promises as fs } from 'node:fs';
import type { Page } from '@playwright/test';
import { expect, test } from './support/admin-fixtures';
import { addAlternative, pasteImport } from './support/deck-modules-import';
import { blockLiveScryfall, compileOnStubServer, openDeckModulesOnStubServer, outageSentinelPrefix } from './support/scryfall-stub-guard';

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
  if (report.diagnostics.some(diagnostic => diagnostic.rule === 'UnverifiableCardFacts')) {
    throw new Error("The stub server's legality resolver is inside its 2-minute outage window from an earlier outage test. Stop the reused stub server or wait 2 minutes and rerun.");
  }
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


test('with the Scryfall stub failing, compile names unverifiable cards and Download and Copy still deliver the configuration', async ({ page }) => {
  const attempted = await blockLiveScryfall(page);
  const commander = `${outageSentinelPrefix} Commander`;
  const land = `${outageSentinelPrefix} Land`;
  const spell = `${outageSentinelPrefix} Spell`;
  await prepareStubDeck(page, `Commander\n1 ${commander}\n\nDeck\n98 ${land}\n1 ${spell}`, 2);
  const report = await compileOnStubServer(page, page.locator('[data-deck-modules-compile]'));
  expect(report.diagnostics.map(diagnostic => diagnostic.rule).sort()).toEqual(['ColorIdentityUnchecked', 'UnverifiableCardFacts']);
  expect(report.isVerifiedLegal).toBe(false);
  expect(report.legalityLookupDisabled).toBe(false);
  const actions = page.locator('[data-deck-modules-feedback="actions"]');
  await expect(actions.locator('[data-deck-modules-live]')).toHaveText('Compiled. No legality findings, 2 notices.');
  await expect(page.locator('[data-deck-modules-diagnostic-group="findings"]')).toHaveCount(0);
  await expect(page.locator('[data-deck-modules-verified]')).toBeHidden();
  const notices = page.locator('[data-deck-modules-diagnostic-group="notices"] li');
  await expect(notices).toHaveCount(2);
  const unverifiable = 'Legality could not be verified for 3 cards (this is not a finding about your deck):';
  const unchecked = `Color identity was not checked because the commander could not be verified: ${commander}.`;
  const notice = notices.filter({ hasText: unverifiable });
  await expect(notice).toHaveCount(1);
  expect((await notice.innerText()).startsWith(unverifiable)).toBe(true);
  for (const name of [commander, land, spell]) {
    await expect(notice).toContainText(name);
  }
  await expect(notices.getByText(unchecked, { exact: true })).toHaveCount(1);
  const strategy = (await page.locator('[data-deck-modules-report-strategy]').innerText()).trim();
  const sanitized = strategy.replace(/[^\p{L}\p{N}_-]/gu, '-').replace(/^-+|-+$/g, '') || 'export';
  const [download] = await Promise.all([
    page.waitForEvent('download'),
    page.locator('[data-deck-modules-export]').click(),
  ]);
  expect(download.suggestedFilename()).toBe(`deck-modules-${sanitized}.txt`);
  const downloadPath = await download.path();
  expect(downloadPath).not.toBeNull();
  const exported = (await fs.readFile(downloadPath!, 'utf8')).replace(/\r\n/g, '\n');
  await expect(actions.locator('[data-deck-modules-live]')).not.toContainText('Legality changed since you compiled');
  await expect(actions.locator('[data-deck-modules-error]')).toBeEmpty();
  await page.locator('[data-deck-modules-copy]').click();
  await expect(actions.locator('[data-deck-modules-live]')).toHaveText('Compilation copied.');
  const copied = (await page.evaluate(() => navigator.clipboard.readText())).replace(/\r\n/g, '\n');
  for (const text of [exported, copied]) {
    for (const line of ['== Command Zone ==', `1 ${commander}`, '== Mainboard ==', `98 ${land}`, `1 ${spell}`, '== Legality ==', unchecked]) {
      expect(text.split('\n')).toContain(line);
    }
    const unverifiableLine = text.split('\n').find(line => line.startsWith(unverifiable));
    expect(unverifiableLine).toBeDefined();
    for (const name of [commander, land, spell]) {
      expect(unverifiableLine).toContain(name);
    }
    expect(text).not.toContain('Checked with Scryfall card data');
  }
  const legalityLines = (text: string): string => text.slice(text.lastIndexOf('== Legality ==')).trimEnd();
  expect(legalityLines(copied)).toBe(legalityLines(exported));
  await expect(actions.locator('[data-deck-modules-error]')).toBeEmpty();
  expect(attempted.filter(url => url.startsWith('https://api.scryfall.com/'))).toEqual([]);
});
