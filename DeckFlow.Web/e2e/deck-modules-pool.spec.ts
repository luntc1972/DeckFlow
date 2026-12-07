import type { Page } from '@playwright/test';
import * as fs from 'node:fs';
import { compileGuarded, type DeckModulesCompileReport } from './support/legality-lookup-guard';
import { expect, test } from './support/admin-fixtures';
import { addAlternative, pasteImport } from './support/deck-modules-import';
import { buildPoolDeckText } from './support/deck-modules-pool';

test.use({ enabledTools: ['Deck Modules'], permissions: ['clipboard-read', 'clipboard-write'] });
test.describe.configure({ timeout: 300_000 });

function rows(page: Page, panel: string) {
  return page.locator(`[data-deck-modules-entries="${panel}"] tr`);
}

function chip(page: Page, name: string) {
  return page.locator('[data-deck-modules-alternative]').filter({ hasText: name });
}

async function importPool(page: Page, deck: string) {
  await page.goto('/deck-modules');
  await pasteImport(page, deck, { waitForResponse: false });
}

async function moveFiltered(page: Page, from: string, filterText: string, to: string) {
  const filter = page.locator(`[data-deck-modules-filter="${from}"]`);
  await filter.fill(filterText);
  const shown = rows(page, from).filter({ visible: true });
  const count = await shown.count();
  expect(count).toBeGreaterThan(0);
  await page.locator(`[data-deck-modules-select-all="${from}"]`).check();
  const move = page.locator(`[data-deck-modules-move="${from}:${to}"]`);
  const bar = page.locator('.deck-modules__move-bar').filter({ has: move });
  await expect(bar.locator(`[data-deck-modules-selected-count="${from}"]`)).toHaveText(`${count} selected`);
  await move.click();
  await filter.clear();
  await expect(rows(page, to)).toHaveCount(count);
}

async function addAndExpectSelected(page: Page, name: string) {
  await addAlternative(page, name, 'Casual', `Build around ${name}.`);
  await expect(chip(page, name)).toHaveAttribute('aria-pressed', 'true');
}

async function assignAlternatives(page: Page) {
  await addAndExpectSelected(page, 'Alpha Plan');
  await addAndExpectSelected(page, 'Beta Plan');
  await moveFiltered(page, 'unassigned', 'Beta Card', 'strategy');
  await moveFiltered(page, 'unassigned', 'Beta Land', 'mana');
  await chip(page, 'Alpha Plan').click();
  await moveFiltered(page, 'unassigned', 'Alpha Card', 'strategy');
  await moveFiltered(page, 'unassigned', 'Alpha Land', 'mana');
}

async function compile(page: Page, strategy: string, total: string): Promise<DeckModulesCompileReport> {
  const compilation = await compileGuarded(page, page.locator('[data-deck-modules-compile]'));
  const report = page.locator('.deck-modules__report');
  await expect(report).toBeVisible();
  await expect(report.locator('[data-deck-modules-report-strategy]')).toHaveText(strategy);
  await expect(report.locator('[data-deck-modules-report-total]')).toHaveText(total);
  return compilation;
}

test('compiles two 100-card configurations from a 118-card pool', async ({ page }) => {
  await importPool(page, buildPoolDeckText());
  await expect(page.locator('[data-deck-modules-feedback="import"] [role="status"]'))
    .toContainText(/99 mainboard.*19 sideboard/);
  await expect(rows(page, 'unassigned')).toHaveCount(118);

  await moveFiltered(page, 'unassigned', 'Core Card', 'core');
  await expect(rows(page, 'core')).toHaveCount(80);
  await assignAlternatives(page);
  await expect(chip(page, 'Alpha Plan')).toContainText('Total 100 of 100');
  await expect(chip(page, 'Beta Plan')).toContainText('Total 100 of 100');
  await expect(rows(page, 'unassigned')).toHaveCount(0);

  const totalDiagnostics = page.locator('[data-deck-modules-diagnostics] li')
    .filter({ hasText: 'Compiled deck has' });
  const report = await compile(page, 'Alpha Plan', '100');
  await expect(totalDiagnostics).toHaveCount(0);
  const unverifiable = report.diagnostics.find(diagnostic => diagnostic.rule === 'UnverifiableCardFacts');
  expect(unverifiable).toBeDefined();
  const identifiers = unverifiable!.affectedIdentifiers;
  expect(identifiers).toHaveLength(100);
  expect(new Set(identifiers).size).toBe(100);
  const diagnostics = page.locator('[data-deck-modules-diagnostics] li');
  const legality = diagnostics.filter({ hasText: 'Legality was not checked' });
  const notChecked = 'Legality was not checked: card lookup is turned off. This is not a finding about your deck.';
  await expect(legality).toHaveCount(1);
  await expect(legality).toHaveText(notChecked);
  await expect(diagnostics.filter({ hasText: 'Legality could not be verified for' })).toHaveCount(0);

  const [download] = await Promise.all([
    page.waitForEvent('download'),
    page.locator('[data-deck-modules-export]').click(),
  ]);
  expect(download.suggestedFilename()).toMatch(/\.txt$/);
  const exported = await fs.promises.readFile(await download.path(), 'utf8');
  expect(exported.replace(/\r\n/g, '\n')).toContain(`== Legality ==\n${notChecked}`);
  expect(exported).not.toContain('Legality could not be verified for');
  await page.locator('[data-deck-modules-copy]').click();
  await expect(page.locator('[data-deck-modules-feedback="actions"] [role="status"]')).toHaveText('Compilation copied.');
  await chip(page, 'Beta Plan').click();
  await compile(page, 'Beta Plan', '100');
  await expect(totalDiagnostics).toHaveCount(0);
});

test('shows a duplicate placed twice as 101', async ({ page }, testInfo) => {
  test.skip(testInfo.project.name !== 'chromium-desktop', 'O6 runs on chromium-desktop only');
  await importPool(page, buildPoolDeckText({ includeO6Duplicate: true }));
  const duplicateRows = rows(page, 'unassigned').filter({ hasText: 'Core Card 01' });
  await expect(duplicateRows).toHaveCount(2);
  await expect(duplicateRows.locator('.deck-modules__origin')).toHaveText(['Sideboard']);

  await moveFiltered(page, 'unassigned', 'Core Card', 'core');
  await expect(rows(page, 'core')).toHaveCount(81);
  await assignAlternatives(page);
  await expect(chip(page, 'Alpha Plan')).toHaveAttribute('aria-pressed', 'true');
  await expect(chip(page, 'Alpha Plan')).toContainText('Total 101 of 100 — 1 over');

  await compile(page, 'Alpha Plan', '101');
  await expect(page.locator('[data-deck-modules-diagnostics] li')
    .filter({ hasText: /^Compiled deck has 101 cards/ })).toHaveCount(1);
});
