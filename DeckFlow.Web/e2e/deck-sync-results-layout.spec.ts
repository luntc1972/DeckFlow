import type { Page } from '@playwright/test';
import { expect, test } from './support/admin-fixtures';

type Direction = 'ArchidektToMoxfield' | 'MoxfieldToMoxfield' | 'ArchidektToArchidekt';

const moxfieldDeck = '1 Sol Ring (CMM) 396\n99 Island';
const archidektDeck = '1x Sol Ring (C21) 263\n99x Island';

async function comparePastedDecks(page: Page, direction: Direction) {
  await page.goto('/sync');
  const intake = page.locator('#deck-sync-form');
  await intake.locator('select[name="Direction"]').selectOption(direction);
  await intake.locator('select[name="MoxfieldInputSource"]').selectOption('PasteText');
  await intake.locator('select[name="ArchidektInputSource"]').selectOption('PasteText');
  await intake.locator('textarea[name="MoxfieldText"]').fill(
    direction === 'ArchidektToArchidekt' ? '1x Sol Ring (CMM) 396\n99x Island' : moxfieldDeck,
  );
  await intake.locator('textarea[name="ArchidektText"]').fill(
    direction === 'MoxfieldToMoxfield' ? '1 Sol Ring (C21) 263\n99 Island' : archidektDeck,
  );

  const [response] = await Promise.all([
    page.waitForResponse('**/api/deck/diff'),
    intake.getByRole('button', { name: 'Run Compare' }).click(),
  ]);
  expect(response.ok(), await response.text()).toBe(true);
  const conflicts = page.locator('#deck-sync-conflicts-js');
  await expect(conflicts.locator('#deck-sync-conflicts-body > tr')).toHaveText([/Sol Ring/]);
  await expect(conflicts).toBeVisible();
  return conflicts;
}

test.describe('Deck Sync results', () => {
  test.use({ enabledTools: ['Deck Sync'] });

  for (const viewport of [{ width: 393, height: 851 }, { width: 1280, height: 900 }]) {
    test(`report fits the ${viewport.width}x${viewport.height} viewport and Select All works`, async ({ page }) => {
      await page.setViewportSize(viewport);
      const conflicts = await comparePastedDecks(page, 'ArchidektToMoxfield');
      const report = page.locator('#deck-sync-report');
      await expect(report).toBeVisible();
      await expect(report).toContainText(
        'Use the import or bulk edit flow that appends cards instead of replacing the full list unless you intend to overwrite the deck.',
      );

      const { scrollWidth, innerWidth } = await page.evaluate(() => ({
        scrollWidth: document.documentElement.scrollWidth,
        innerWidth: window.innerWidth,
      }));
      expect.soft(scrollWidth).toBeLessThanOrEqual(innerWidth);

      const sourceRadio = conflicts.getByRole('radio', { name: 'Archidekt', exact: true });
      await expect(sourceRadio).not.toBeChecked();
      await conflicts.getByRole('button', { name: 'Select All Archidekt', exact: true }).click();
      await expect(sourceRadio).toBeChecked();
    });
  }

  for (const [direction, target, targetLabel, sourceLabel] of [
    ['MoxfieldToMoxfield', 'Moxfield', 'Moxfield (target)', 'Moxfield (source)'],
    ['ArchidektToArchidekt', 'Archidekt', 'Archidekt (target)', 'Archidekt (source)'],
    ['ArchidektToMoxfield', 'Moxfield', 'Moxfield', 'Archidekt'],
  ] as const) {
    test(`${direction} labels printing choices and keeps the plain site name in import copy`, async ({ page }) => {
      const conflicts = await comparePastedDecks(page, direction);
      await expect(page.locator('#deck-sync-results p').filter({ hasText: 'Paste this into' })).toHaveText(
        `Paste this into ${target} to add only the cards that are missing from the target deck.`,
      );

      await expect.soft(conflicts.locator('#deck-sync-conflict-target')).toHaveText(targetLabel);
      await expect.soft(conflicts.locator('#deck-sync-conflict-source')).toHaveText(sourceLabel);
      await expect.soft(conflicts.locator('button[data-select-all-choice]')).toHaveText([
        `Select All ${targetLabel}`,
        `Select All ${sourceLabel}`,
      ]);
      await expect.soft(conflicts.locator('input[value="KeepArchidekt"]')).toHaveAccessibleName(targetLabel);
      await expect.soft(conflicts.locator('input[value="UseMoxfield"]')).toHaveAccessibleName(sourceLabel);
    });
  }
});
