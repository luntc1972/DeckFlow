import type { Locator, Page } from '@playwright/test';
import { expect, test } from './support/admin-fixtures';
import { parseCssColor, contrastRatio, effectiveBackgroundColor } from './support/contrast';
import { deckModulesThemes } from './support/deck-modules-themes';
import { resolveE2EPort } from './support/e2e-port';
import { addAlternative, pasteImport, prepareDeck } from './support/deck-modules-import';
import { assertPageLegalityLookupOff, clickCompile, stubCompile, type DeckModulesCompileReport } from './support/legality-lookup-guard';

const baseUrl = `http://localhost:${resolveE2EPort()}`;

async function railRatio(locator: Locator, theme: string, failures: string[]) {
  const rails = await locator.evaluateAll(elements => elements.map(element => {
    const style = getComputedStyle(element);
    return { color: style.borderInlineStartColor, width: style.borderInlineStartWidth, style: style.borderInlineStartStyle };
  }));
  return Promise.all(rails.map(async (rail, index) => {
    const background = await effectiveBackgroundColor(locator.nth(index));
    const ratio = contrastRatio(parseCssColor(rail.color), background);
    expect(parseFloat(rail.width), `${theme}: rail ${index} width`).toBeGreaterThan(0);
    expect(rail.style, `${theme}: rail ${index} style`).not.toBe('none');
    if (ratio < 3) failures.push(`${theme}: rail ${index} ratio ${ratio.toFixed(2)}, ${rail.color} against ${JSON.stringify(background)}`);
    return rail.color;
  }));
}

function reportEnvelope(diagnostics: DeckModulesCompileReport['diagnostics'], isVerifiedLegal = false): DeckModulesCompileReport {
  return { diagnostics, isVerifiedLegal, legalityLookupDisabled: false };
}

test.describe('report UX', () => {
test.setTimeout(120_000);
test.use({ enabledTools: ['Deck Modules'] });

test.describe('desktop measurements', () => {
test.skip(() => test.info().project.name !== 'chromium-desktop', 'Desktop-only report UX measurements');

test('report rails keep 3:1 contrast against their panel in every theme', async ({ page }) => {
  test.setTimeout(300_000);
  await page.setViewportSize({ width: 1280, height: 900 });
  await page.emulateMedia({ reducedMotion: 'reduce' });
  await prepareDeck(page, ['Sol Ring', 'Lightning Bolt']);
  await assertPageLegalityLookupOff(page);
  const dispose = await stubCompile(page, index => index % 2 === 0
    ? reportEnvelope([
      { rule: 'BannedCard', affectedIdentifiers: ['Sol Ring'] },
      { rule: 'UnverifiableCardFacts', affectedIdentifiers: ['Lightning Bolt'] },
    ])
    : reportEnvelope([], true));

  const failures: string[] = [];
  const loadedThemes = new Set<string>();
  const button = page.locator('[data-deck-modules-compile]');
  const compile = async () => {
    const response = page.waitForResponse(r => r.request().method() === 'POST' && new URL(r.url()).pathname === '/deck-modules/compile');
    await clickCompile(page);
    await response;
    await expect(button).toHaveText('Compile modules');
  };
  for (const theme of deckModulesThemes) {
    await page.context().addCookies([{ name: 'deckflow-theme', value: theme.cookie, url: baseUrl }]);
    await page.reload();
    await expect(button).toBeVisible();
    const stylesheetPath = await page.evaluate(() => {
      const stylesheet = document.querySelector<HTMLLinkElement>('#theme-stylesheet');
      return stylesheet?.sheet ? new URL(stylesheet.href).pathname : null;
    });
    expect(stylesheetPath?.endsWith(`/css/${theme.cookie}`), `${theme.name}: expected stylesheet`).toBeTruthy();
    loadedThemes.add(stylesheetPath!);

    await compile();
    for (const groupName of ['findings', 'notices']) {
      const group = page.locator(`[data-deck-modules-diagnostic-group="${groupName}"]`);
      await expect(group.locator('h3')).toBeVisible();
      await expect(group.locator('h3')).toHaveText(groupName === 'findings' ? 'Findings' : 'Notices');
    }
    const railColors = await railRatio(page.locator('[data-deck-modules-diagnostic-group="findings"], [data-deck-modules-diagnostic-group="notices"]'), theme.name, failures);
    expect(railColors).toHaveLength(2);
    if (railColors[0] === railColors[1]) failures.push(`${theme.name}: findings and notices rails are equal (${railColors[0]})`);

    await compile();
    const verified = page.locator('[data-deck-modules-verified]');
    await expect(verified).toBeVisible();
    expect(await railRatio(verified, theme.name, failures)).toHaveLength(1);
  }
  expect(failures).toEqual([]);
  expect(loadedThemes.size).toBe(24);
  await dispose();
});

test('long strategy and card names wrap without horizontal scroll at 360px', async ({ page }) => {
  const strategyName = 'Q'.repeat(60);
  const cardName = 'X'.repeat(60);
  await page.goto('/deck-modules');
  const imported = await pasteImport(page, 'Commander\n1 Krenko, Mob Boss\n\nDeck\n1 Sol Ring\n1 Lightning Bolt');
  expect(imported.status()).toBe(200);
  await expect(page.locator('[data-deck-modules-entries="unassigned"] tr')).toHaveCount(2);
  await addAlternative(page, strategyName, 'Casual', 'Build a board.');
  await addAlternative(page, 'Beta Plan', 'Casual', 'Build a board.');
  await page.locator('[data-deck-modules-select-all="unassigned"]').check();
  await page.locator('[data-deck-modules-move="unassigned:core"]').click();
  await expect(page.locator('[data-deck-modules-entries="core"] tr')).toHaveCount(2);
  const ids = await page.locator('[data-deck-modules-alternative]').evaluateAll(elements => elements.map(el => el.getAttribute('data-deck-modules-alternative')!));
  expect(ids).toHaveLength(2);
  await assertPageLegalityLookupOff(page);
  await page.setViewportSize({ width: 360, height: 800 });
  const dispose = await stubCompile(page, () => reportEnvelope([
    { rule: 'StrategyCount', affectedIdentifiers: ids },
    { rule: 'BannedCard', affectedIdentifiers: [cardName] },
  ]));
  const response = page.waitForResponse(r => r.request().method() === 'POST' && new URL(r.url()).pathname === '/deck-modules/compile');
  await clickCompile(page);
  await response;
  const findings = page.locator('[data-deck-modules-diagnostic-group="findings"]');
  await expect(findings.locator('li').filter({ hasText: strategyName })).toHaveCount(1);
  await expect(findings.locator('li').filter({ hasText: cardName })).toHaveCount(1);
  for (const id of ids) await expect(findings).not.toContainText(id);
  const widths = await page.evaluate(() => [
    document.querySelector('.deck-modules__report')!,
    ...document.querySelectorAll('[data-deck-modules-diagnostic-group]'),
    document.documentElement,
  ].map(el => ({ element: el.className, scrollWidth: el.scrollWidth, clientWidth: el.clientWidth })));
  for (const width of widths) expect(width.scrollWidth, JSON.stringify(width)).toBeLessThanOrEqual(width.clientWidth);
  await dispose();
});

test('progress and rails survive reduced motion and forced colors', async ({ page }) => {
  await page.emulateMedia({ reducedMotion: 'reduce' });
  await prepareDeck(page, ['Sol Ring', 'Lightning Bolt']);
  await assertPageLegalityLookupOff(page);
  const dispose = await stubCompile(page, () => reportEnvelope([
    { rule: 'BannedCard', affectedIdentifiers: ['Sol Ring'] },
    { rule: 'UnverifiableCardFacts', affectedIdentifiers: ['Lightning Bolt'] },
  ]), { delayMsFor: () => 3000 });
  const response = page.waitForResponse(r => r.request().method() === 'POST' && new URL(r.url()).pathname === '/deck-modules/compile');
  const button = page.locator('[data-deck-modules-compile]');
  await clickCompile(page);
  await expect(button).toHaveText('Compiling…');
  const spinner = button.locator('.cutlab-busy-spinner');
  await expect(spinner).toBeVisible();
  await expect(spinner).toHaveCSS('animation-iteration-count', '1');
  await response;
  await expect(button).toHaveText('Compile modules');
  await page.emulateMedia({ forcedColors: 'active' });
  const groups = page.locator('[data-deck-modules-diagnostic-group]');
  await expect(groups).toHaveCount(2);
  for (const group of await groups.all()) {
    await expect(group).toHaveCSS('border-inline-start-style', 'solid');
    await expect(group).toHaveCSS('border-inline-start-width', '4px');
  }
  await dispose();
});

test('findings and notices render as two headed groups with distinct rails', async ({ page }) => {
  await prepareDeck(page, ['Sol Ring', 'Lightning Bolt']);
  await assertPageLegalityLookupOff(page);
  const dispose = await stubCompile(page, () => reportEnvelope([
    { rule: 'UnverifiableCardFacts', affectedIdentifiers: ['Lightning Bolt'] },
    { rule: 'BannedCard', affectedIdentifiers: ['Sol Ring'] },
  ]));
  await Promise.all([
    page.waitForResponse(response => new URL(response.url()).pathname === '/deck-modules/compile'),
    clickCompile(page),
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
  await dispose();
});

});

test('verified result is a railed panel between the diagnostics and the compiled deck', async ({ page }) => {
  await prepareDeck(page, ['Sol Ring', 'Lightning Bolt']);
  await assertPageLegalityLookupOff(page);
  const dispose = await stubCompile(page, () => reportEnvelope([], true));
  await Promise.all([
    page.waitForResponse(response => new URL(response.url()).pathname === '/deck-modules/compile'),
    clickCompile(page),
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
  await dispose();
});

test('unverifiable overflow lists every remaining name in a capped, keyboard-reachable list', async ({ page }) => {
  await prepareDeck(page, ['Sol Ring', 'Lightning Bolt']);
  await assertPageLegalityLookupOff(page);
  const names = Array.from({ length: 100 }, (_, index) => `Unverified Card ${index + 1}`);
  const dispose = await stubCompile(page, () => reportEnvelope([{ rule: 'UnverifiableCardFacts', affectedIdentifiers: names }]));
  await Promise.all([
    page.waitForResponse(response => new URL(response.url()).pathname === '/deck-modules/compile'),
    clickCompile(page),
  ]);
  const notices = page.locator('[data-deck-modules-diagnostic-group="notices"]');
  const summary = notices.locator('summary');
  await expect(summary).toHaveText('Show the other 90 cards');
  await summary.click();
  const list = notices.locator('details ul');
  const items = list.locator('li');
  await expect(items).toHaveCount(90);
  await expect(items.first()).toHaveText('Unverified Card 11');
  await expect(items.last()).toHaveText('Unverified Card 100');
  await expect(list).toHaveAttribute('tabindex', '0');
  await expect(list).toHaveAttribute('aria-label', 'Other cards that could not be verified');
  expect(await list.evaluate(el => ({
    overflow: getComputedStyle(el).overflowY,
    scrollable: el.scrollHeight > el.clientHeight,
    capped: el.clientHeight <= 16 * parseFloat(getComputedStyle(document.documentElement).fontSize),
  }))).toEqual({ overflow: 'auto', scrollable: true, capped: true });
  await summary.focus();
  await summary.press('Tab');
  await expect(list).toBeFocused();
  expect(await page.locator('.deck-modules__report').evaluate(el => el.scrollWidth <= el.clientWidth)).toBe(true);
  await dispose();
});

test('compile announces finding and notice counts in the status line', async ({ page }) => {
  await prepareDeck(page, ['Sol Ring', 'Lightning Bolt']);
  await assertPageLegalityLookupOff(page);
  const dispose = await stubCompile(page, () => reportEnvelope([
    { rule: 'BannedCard', affectedIdentifiers: ['Sol Ring'] },
    { rule: 'UnverifiableCardFacts', affectedIdentifiers: ['Lightning Bolt'] },
  ]));
  await clickCompile(page);
  const live = page.locator('[data-deck-modules-feedback="actions"] [data-deck-modules-live]');
  await expect(live).toHaveText('Compiled. 1 legality finding, 1 notice.');
  await expect(live).toHaveAttribute('role', 'status');
  await dispose();
});

test('slow compile shows progress, keeps the previous report and focus, then restores', async ({ page }) => {
  await prepareDeck(page, ['Sol Ring', 'Lightning Bolt']);
  await assertPageLegalityLookupOff(page);
  const dispose = await stubCompile(page, () => reportEnvelope([{ rule: 'BannedCard', affectedIdentifiers: ['Sol Ring'] }]), { delayMsFor: index => index === 0 ? 0 : 3000 });
  const button = page.locator('[data-deck-modules-compile]');
  const report = page.locator('.deck-modules__report');
  const finding = report.locator('[data-deck-modules-diagnostic-group="findings"] li');
  await Promise.all([page.waitForResponse(response => new URL(response.url()).pathname === '/deck-modules/compile'), clickCompile(page)]);
  await expect(finding).toHaveText('Banned or not legal in Commander: Sol Ring.');
  await button.focus();
  const response = page.waitForResponse(response => new URL(response.url()).pathname === '/deck-modules/compile');
  await button.press('Enter');
  await expect(button).toHaveText('Compiling…');
  await expect(button.locator('.cutlab-busy-spinner')).toBeVisible();
  await expect(button.locator('.cutlab-busy-spinner')).toHaveAttribute('aria-hidden', 'true');
  await expect(button).toHaveAttribute('aria-disabled', 'true');
  await expect(button).not.toHaveAttribute('disabled');
  await expect(button).toBeFocused();
  await expect(report).toHaveAttribute('aria-busy', 'true');
  await expect(report).toBeVisible();
  await expect(finding).toHaveText('Banned or not legal in Commander: Sol Ring.');
  await response;
  await expect(button).toHaveText('Compile modules');
  await expect(button.locator('.cutlab-busy-spinner')).toHaveCount(0);
  await expect(report).not.toHaveAttribute('aria-busy');
  await expect(page.locator('[data-deck-modules-feedback="actions"] [data-deck-modules-live]')).toHaveText('Compiled. 1 legality finding.');
  await expect(button).toBeFocused();
  await dispose();
});
});
