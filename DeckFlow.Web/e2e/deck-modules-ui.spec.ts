import { expect, test } from './support/admin-fixtures';
import { compileGuarded, type DeckModulesCompileReport } from './support/legality-lookup-guard';

import { addAlternative, pasteImport } from './support/deck-modules-import';
import type { Locator } from '@playwright/test';
import { readFileSync } from 'node:fs';

function expectedLookupOffAnnouncement(report: DeckModulesCompileReport): string {
  if (report.legalityLookupDisabled !== true) throw new Error('Legality lookup must be off.');
  const findings = (report.diagnostics ?? []).filter(item => item.rule !== 'UnverifiableCardFacts' && item.rule !== 'ColorIdentityUnchecked').length;
  return findings === 0 ? 'Compiled. Legality was not checked.' : `Compiled. ${findings} legality finding${findings === 1 ? '' : 's'}. Legality was not checked.`;
}
import { join } from 'node:path';
import { assignWithKeyboard } from './support/deck-modules-assign';

const winotaDeck = readFileSync(join(__dirname, 'fixtures', 'winota-cedh.txt'), 'utf8').trim();
const missingCommanderWarning = 'No commander was found in this import. When pasting, put your commander under a "Commander" line followed by a blank line; for a URL, set the commander on the deck at its source. Then import again.';

test.describe.configure({ mode: 'serial' });
test.setTimeout(120_000);
test.use({ enabledTools: ['Deck Modules'] });

test('shows blank-slate guidance before import and contextual guidance after import', async ({ page }) => {
  await page.goto('/deck-modules');
  await expect(page.locator('[data-deck-modules-next]')).toHaveText('Start by importing a baseline deck below.');
  await expect(page.locator('[data-deck-modules-empty]')).toBeVisible();
  await expect(page.locator('[data-deck-modules-compile]')).toHaveAttribute('aria-disabled', 'true');
  await expect(page.locator('.deck-modules__howto')).not.toHaveAttribute('open');

  const importResponse = await pasteImport(page, winotaDeck);
  expect(importResponse.status()).toBe(200);

  await expect(page.locator('[data-deck-modules-empty]')).toBeHidden();
  await expect(page.locator('[data-deck-modules-next]')).toHaveText('Baseline imported. Name your first strategy alternative — you need 2 to 4.');
});

test('imports pasted decklist when hidden URL input contains a scheme-less URL', async ({ page }) => {
  await page.goto('/deck-modules');
  await page.locator('input[name="DeckUrl"]').fill('moxfield.com/decks/abc');
  const importResponse = await pasteImport(page, winotaDeck);

  expect(importResponse.status()).toBe(200);
});

test('uses the desktop hybrid top layout after import', async ({ page }, testInfo) => {
  test.skip(testInfo.project.name !== 'chromium-desktop', 'Desktop-only layout check.');

  await page.goto('/deck-modules');
  const importResponse = await pasteImport(page, winotaDeck);
  expect(importResponse.status()).toBe(200);

  await expect(page.locator('.deck-modules__commander [data-deck-modules-restart]')).toHaveCount(1);
  await expect(page.locator('.deck-modules__overview [data-deck-modules-alternatives]')).toHaveCount(1);
  await expect(page.locator('.deck-modules__overview [data-deck-modules-balance]')).toHaveCount(1);

  const nameBox = await page.locator('[data-deck-modules-name]').boundingBox();
  const profileBox = await page.locator('.deck-modules__configuration .df-select__trigger').boundingBox();
  expect(nameBox).not.toBeNull();
  expect(profileBox).not.toBeNull();
  expect(Math.abs(nameBox!.y - profileBox!.y)).toBeLessThanOrEqual(4);
  await expect(page.locator('.deck-modules__unassigned')).toHaveAttribute('open', '');

  const coreBox = await page.locator('[data-deck-modules-entries="core"]').locator('xpath=ancestor::section[1]').boundingBox();
  const pathBox = await page.locator('.deck-modules__path').boundingBox();
  const howtoBox = await page.locator('.deck-modules__howto').boundingBox();
  const workspaceBox = await page.locator('.deck-modules__workspace').boundingBox();
  const actionsBox = await page.locator('.deck-modules__actions').boundingBox();
  expect(coreBox).not.toBeNull();
  expect(pathBox).not.toBeNull();
  expect(howtoBox).not.toBeNull();
  expect(workspaceBox).not.toBeNull();
  expect(actionsBox).not.toBeNull();
  expect(Math.abs(coreBox!.y - pathBox!.y)).toBeLessThanOrEqual(8);
  expect(coreBox!.x).toBeLessThan(pathBox!.x);
  expect(coreBox!.width).toBeLessThan(pathBox!.width);
  expect(Math.abs(howtoBox!.width - workspaceBox!.width)).toBeLessThanOrEqual(1);
  expect(actionsBox!.y).toBeGreaterThan(workspaceBox!.y + workspaceBox!.height - 1);
});

test('stacks workspace without horizontal overflow on mobile', async ({ page }, testInfo) => {
  test.skip(testInfo.project.name !== 'chromium-mobile', 'Mobile-only layout check.');

  await page.goto('/deck-modules');
  const importResponse = await pasteImport(page, winotaDeck);
  expect(importResponse.status()).toBe(200);

  const coreBox = await page.locator('[data-deck-modules-entries="core"]').locator('xpath=ancestor::section[1]').boundingBox();
  const pathBox = await page.locator('.deck-modules__path').boundingBox();
  expect(coreBox).not.toBeNull();
  expect(pathBox).not.toBeNull();
  expect(pathBox!.y).toBeGreaterThan(coreBox!.y + coreBox!.height - 4);
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBeTruthy();
});

test('warns about a missing commander and clears after a Commander re-import', async ({ page }) => {
  const dialogs: string[] = [];
  page.on('dialog', async dialog => {
    dialogs.push(dialog.message());
    await dialog.dismiss();
  });

  await page.goto('/deck-modules');
  const banner = page.locator('[data-deck-modules-banners]').getByRole('alert');

  const initialImport = await pasteImport(page, winotaDeck);
  expect(initialImport.status()).toBe(200);
  await expect(banner).toHaveText(missingCommanderWarning);

  await page.reload();
  await expect(banner).toHaveText(missingCommanderWarning);

  const reimport = await pasteImport(page, 'Commander\n1 Winota, Joiner of Forces\n\n1 Sol Ring');
  expect(reimport.status()).toBe(200);
  await expect(banner).toHaveCount(0);
  await expect(page.locator('[data-deck-modules-command-zone]')).toContainText('Winota, Joiner of Forces');
  expect(dialogs).toEqual([]);
});

test('imports, assigns, compiles, and remains usable at the current viewport', async ({ page }, testInfo) => {
  const response = await page.goto('/deck-modules');
  expect(response?.ok(), '/deck-modules should return 200 with flag ON').toBeTruthy();

  await expect(page.getByRole('heading', { name: 'Deck Modules' })).toBeVisible();
  await expect(page.locator('.tool-nav__link.is-active')).toHaveText('Deck Modules');
  await expect(page.locator('.deck-modules__report')).toBeHidden();
  await expect(page.locator('[data-deck-modules-copy]')).toBeDisabled();
  await expect(page.locator('[data-deck-modules-export]')).toBeDisabled();
  await expect(page.locator('[data-deck-modules]').getByRole('button', { name: /share|save|project/i })).toHaveCount(0);

  const importResponse = await pasteImport(page, winotaDeck);
  const imported = await importResponse;
  expect(imported.status()).toBe(200);
  await expect(page.locator('[data-deck-modules-banners]').getByRole('alert')).toHaveText(missingCommanderWarning);
  await expect(page.locator('[data-deck-modules-command-zone]')).toContainText('No commander detected.');
  await expect(page.locator('[data-deck-modules-entries="unassigned"] [data-deck-modules-select]')).not.toHaveCount(0);

  await addAlternative(page, 'Winota Combat', 'Cedh', 'Trigger Winota early and pressure every combat.');
  await expect(page.locator('[data-deck-modules-alternative]')).toHaveCount(1);
  await expect(page.locator('[data-deck-modules-summary-profile]')).toHaveText('cEDH');
  await expect(page.locator('[data-deck-modules-summary-plan]')).toContainText('Trigger Winota early');

  await assignWithKeyboard(page, 'unassigned', 'core');
  await assignWithKeyboard(page, 'unassigned', 'strategy');
  await assignWithKeyboard(page, 'unassigned', 'mana');
  await expect(page.locator('[data-deck-modules-feedback="unassigned"] [data-deck-modules-live]')).toContainText('Moved 1 card entries');

  await addAlternative(page, 'Winota Stax', 'Cedh', 'Lock opponents while Winota supplies pressure.');
  await expect(page.locator('[data-deck-modules-alternative]')).toHaveCount(2);
  await expect(page.locator('[data-deck-modules-active-name]')).toHaveText('Winota Stax');

  await assignWithKeyboard(page, 'unassigned', 'strategy');
  await assignWithKeyboard(page, 'unassigned', 'mana');
  await expect(page.locator('[data-deck-modules-balance]')).toHaveText('Alternatives are balanced.');
  await expect(page.locator('[data-deck-modules-compile]')).toBeEnabled();

  const outline = await page.locator('[data-deck-modules-move="unassigned:core"]').evaluate(element => {
    const style = getComputedStyle(element);
    return `${style.outlineStyle}:${style.outlineWidth}`;
  });
  expect(outline).not.toBe('none:0px');

  await compileGuarded(page, page.locator('[data-deck-modules-compile]'));
  await expect(page.locator('.deck-modules__report')).toBeVisible();
  await expect(page.locator('[data-deck-modules-report-total]')).toHaveText('3');
  await expect(page.locator('[data-deck-modules-diagnostics] li')).toContainText(['The imported command zone is empty.', 'Compiled deck has 3 cards; a Commander deck needs exactly 100.']);
  await expect(page.locator('[data-deck-modules-diagnostics]')).not.toContainText('[object Object]');
  await expect(page.locator('[data-deck-modules-report-strategy]')).toHaveText('Winota Stax');
  await expect(page.locator('[data-deck-modules-report-mana]')).toHaveText('Winota Stax Mana Support');
  await expect(page.locator('[data-deck-modules-swap="add"]')).toBeAttached();
  await expect(page.locator('[data-deck-modules-swap="reset"]')).toBeAttached();
  await expect(page.locator('[data-deck-modules-swap="remove"] li')).not.toHaveCount(0);
  await expect(page.locator('[data-deck-modules-copy]')).toBeEnabled();
  await expect(page.locator('[data-deck-modules-export]')).toBeEnabled();

  await page.screenshot({ path: testInfo.outputPath(`deck-modules-${testInfo.project.name}.png`), fullPage: true });
  const overflow = await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth);
  expect(overflow).toBeTruthy();

  if (testInfo.project.name === 'chromium-mobile') {
    await expect(page.locator('.deck-modules__assignment').first()).toBeVisible();
    await expect(page.locator('[data-deck-modules-active-name]')).toBeVisible();
    await expect(page.locator('[data-deck-modules-compile]')).toBeVisible();
  }
});

test('places feedback next to the control that caused it', async ({ page }) => {
  const feedback = (zone: string) => page.locator(`[data-deck-modules-feedback="${zone}"]`);
  const expectEmptyZone = async (zone: Locator) => {
    await expect(zone).toHaveCSS('position', 'absolute');
    const box = await zone.boundingBox();
    expect(box).not.toBeNull();
    expect(box!.height).toBeLessThanOrEqual(1);
  };
  const expectBelow = async (upper: Locator, lower: Locator) => {
    const upperBox = await upper.boundingBox();
    const lowerBox = await lower.boundingBox();
    expect(upperBox).not.toBeNull();
    expect(lowerBox).not.toBeNull();
    const gap = lowerBox!.y - (upperBox!.y + upperBox!.height);
    expect(gap).toBeGreaterThanOrEqual(0);
    expect(gap).toBeLessThanOrEqual(160);
  };
  const expectPanelZone = async (panel: string) => {
    await expect(feedback(panel).locator('xpath=..')).toHaveClass(/\bdeck-modules__move-bar\b/);
    const panelSection = page.locator(`[data-deck-modules-entries="${panel}"]`).locator('xpath=ancestor::section[1]');
    await expect(panelSection.locator(`[data-deck-modules-feedback="${panel}"]`)).toHaveCount(1);
  };
  const addAndExpectCount = async (name: string, plan: string, count: number) => {
    await addAlternative(page, name, 'Cedh', plan);
    await expect(page.locator('[data-deck-modules-alternative]')).toHaveCount(count);
  };

  await page.goto('/deck-modules');
  const importButton = page.getByRole('button', { name: 'Import deck' });
  const importError = feedback('import').locator('[data-deck-modules-error]');
  await expectEmptyZone(feedback('import'));
  await importButton.click();
  await expect(importError).toBeVisible();
  await expectBelow(importButton, importError);

  const importResponse = await pasteImport(page, winotaDeck);
  expect(importResponse.status()).toBe(200);

  const addButton = page.locator('[data-deck-modules-add-alternative]');
  const configurationError = feedback('configuration').locator('[data-deck-modules-error]');
  await expectEmptyZone(feedback('configuration'));
  await addButton.click();
  await expect(configurationError).toBeVisible();
  await expectBelow(addButton, configurationError);

  const moveButton = page.locator('[data-deck-modules-move="unassigned:core"]');
  const unassignedLive = feedback('unassigned').locator('[data-deck-modules-live]');
  await expectEmptyZone(feedback('unassigned'));
  // Start with room around the control so the preceding Add click does not set the scroll position for this check.
  await moveButton.evaluate(button => button.scrollIntoView({ block: 'center', behavior: 'instant' }));
  await moveButton.click();
  await expect(unassignedLive).toHaveText('Select cards in Unassigned first.');
  const viewport = page.viewportSize()!;
  for (const [label, element] of [['move feedback', unassignedLive], ['Move button', moveButton]] as const) {
    const box = await element.boundingBox();
    expect(box, `${label} has a bounding box`).not.toBeNull();
    expect(box!.x, `${label} left edge`).toBeGreaterThanOrEqual(0);
    expect(box!.y, `${label} top edge`).toBeGreaterThanOrEqual(0);
    expect(box!.x + box!.width, `${label} right edge`).toBeLessThanOrEqual(viewport.width);
    expect(box!.y + box!.height, `${label} bottom edge`).toBeLessThanOrEqual(viewport.height);
  }

  await expect(page.locator('.deck-modules > [data-deck-modules-live], .deck-modules > [data-deck-modules-error]')).toHaveCount(0);
  await expect(page.locator('section.deck-modules > form + [data-deck-modules-feedback="import"]')).toHaveCount(1);
  await expect(page.locator('.deck-modules__configuration > [data-deck-modules-feedback="configuration"]')).toHaveCount(1);
  await expectPanelZone('unassigned');
  await expectPanelZone('core');
  await expect(page.locator('.deck-modules__actions > [data-deck-modules-blocked-summary] + [data-deck-modules-feedback="actions"]')).toHaveCount(1);
  await expectEmptyZone(feedback('core'));
  await expectEmptyZone(feedback('actions'));

  await addAndExpectCount('Winota Combat', 'Trigger Winota early and pressure every combat.', 1);
  await expectPanelZone('strategy');
  await expectPanelZone('mana');
  await expectEmptyZone(feedback('strategy'));
  await expectEmptyZone(feedback('mana'));
  await assignWithKeyboard(page, 'unassigned', 'core');
  await assignWithKeyboard(page, 'unassigned', 'strategy');
  await assignWithKeyboard(page, 'unassigned', 'mana');

  await addAndExpectCount('Winota Stax', 'Lock opponents while Winota supplies pressure.', 2);
  await assignWithKeyboard(page, 'unassigned', 'strategy');
  await assignWithKeyboard(page, 'unassigned', 'mana');
  await expect(page.locator('[data-deck-modules-balance]')).toHaveText('Alternatives are balanced.');

  const compileButton = page.locator('[data-deck-modules-compile]');
  await expect(compileButton).toBeEnabled();
  const report = await compileGuarded(page, compileButton);
  await expect(feedback('actions').locator('[data-deck-modules-live]')).toHaveText(expectedLookupOffAnnouncement(report));
  await expectBelow(feedback('actions'), compileButton);
});
