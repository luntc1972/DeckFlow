import type { Page } from '@playwright/test';
import { expect, test } from './support/admin-fixtures';
import { addAlternative, pasteImport } from './support/deck-modules-import';
import { assertLegalityLookupOff, assertPageLegalityLookupOff } from './support/legality-lookup-guard';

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

async function stubCompile(page: Page, overrideFor: (callIndex: number) => Record<string, unknown>): Promise<void> {
  let callIndex = 0;
  let cached: Record<string, unknown> = {};
  await page.route('**/deck-modules/compile', async route => {
    const index = callIndex++;
    if (index === 0) {
      const response = await route.fetch();
      cached = await response.json();
      assertLegalityLookupOff(cached);
      await route.fulfill({ response, json: { ...cached, ...overrideFor(index) } });
    } else {
      await route.fulfill({ status: 200, contentType: 'application/json', json: { ...cached, ...overrideFor(index) } });
    }
  });
}

test('findings and notices render as two headed groups with distinct rails', async ({ page }, testInfo) => {
  test.skip(testInfo.project.name !== 'chromium-desktop', 'Report UX checks run once, on desktop Chromium');
  await prepareDeck(page);
  await assertPageLegalityLookupOff(page);
  await stubCompile(page, () => ({ diagnostics: [
    { rule: 'UnverifiableCardFacts', affectedIdentifiers: ['Lightning Bolt'] },
    { rule: 'BannedCard', affectedIdentifiers: ['Sol Ring'] },
  ], isVerifiedLegal: false, legalityLookupDisabled: false }));
  await Promise.all([
    page.waitForResponse(response => new URL(response.url()).pathname === '/deck-modules/compile'),
    page.locator('[data-deck-modules-compile]').click(),
  ]);
  const groups = page.locator('[data-deck-modules-diagnostic-group]');
  await expect(groups).toHaveCount(2);
  expect(await groups.evaluateAll(elements => elements.map(element => element.getAttribute('data-deck-modules-diagnostic-group')))).toEqual(['findings', 'notices']);
  await expect(groups.locator('h3')).toHaveText(['Findings', 'Notices']);
  await expect(groups.nth(0).locator('li')).toHaveText('Banned or not legal in Commander: Sol Ring.');
  await expect(groups.nth(1).locator('li')).toContainText('Legality could not be verified for 1 card');
  const rails = await groups.evaluateAll(elements => elements.map(element => {
    const style = getComputedStyle(element);
    return { width: style.borderInlineStartWidth, color: style.borderInlineStartColor };
  }));
  expect(rails.map(rail => rail.width)).toEqual(['4px', '4px']);
  expect(rails[0].color).not.toBe(rails[1].color);
  await expect(page.locator('.deck-modules__report').getByRole('heading', { name: 'Diagnostics', exact: true })).toHaveCount(0);
  await expect(page.locator('[data-deck-modules-verified]')).toBeHidden();
  await page.unroute('**/deck-modules/compile');
});


test('verified result is a railed panel between the diagnostics and the compiled deck', async ({ page }) => {
  await prepareDeck(page);
  await assertPageLegalityLookupOff(page);
  await stubCompile(page, () => ({ diagnostics: [], isVerifiedLegal: true, legalityLookupDisabled: false }));
  await Promise.all([
    page.waitForResponse(response => new URL(response.url()).pathname === '/deck-modules/compile'),
    page.locator('[data-deck-modules-compile]').click(),
  ]);
  const verified = page.locator('[data-deck-modules-verified]');
  await expect(verified).toBeVisible();
  await expect(verified.locator('strong')).toHaveText('No legality findings.');
  await expect(page.locator('[data-deck-modules-diagnostic-group]')).toHaveCount(0);
  await expect(verified).toHaveCSS('border-inline-start-width', '4px');
  expect(await page.evaluate(() => {
    const diagnostics = document.querySelector('[data-deck-modules-diagnostics]')!;
    const verified = document.querySelector('[data-deck-modules-verified]')!;
    const compiled = document.querySelector('[data-deck-modules-compiled]')!;
    return Boolean(diagnostics.compareDocumentPosition(verified) & Node.DOCUMENT_POSITION_FOLLOWING)
      && Boolean(verified.compareDocumentPosition(compiled) & Node.DOCUMENT_POSITION_FOLLOWING);
  })).toBe(true);
  await page.unroute('**/deck-modules/compile');
});
