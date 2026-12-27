import type { Locator, Page } from '@playwright/test';
import { expect, test } from './support/admin-fixtures';

type Direction = 'ArchidektToMoxfield' | 'MoxfieldToMoxfield' | 'ArchidektToArchidekt';

async function comparePastedDecks(page: Page, direction: Direction, card = 'Sol Ring') {
  const intake = page.locator('#deck-sync-form');
  if (!(await intake.isVisible())) {
    await page.locator('details.cutlab-intake > summary').click();
  }
  await intake.locator('select[name="Direction"]').selectOption(direction);
  await intake.locator('select[name="MoxfieldInputSource"]').selectOption('PasteText');
  await intake.locator('select[name="ArchidektInputSource"]').selectOption('PasteText');
  await intake.locator('textarea[name="MoxfieldText"]').fill(
    direction === 'ArchidektToArchidekt' ? `1x ${card} (CMM) 396\n99x Island` : `1 ${card} (CMM) 396\n99 Island`,
  );
  await intake.locator('textarea[name="ArchidektText"]').fill(
    direction === 'MoxfieldToMoxfield' ? `1 ${card} (C21) 263\n99 Island` : `1x ${card} (C21) 263\n99x Island`,
  );

  const [response] = await Promise.all([
    page.waitForResponse('**/api/deck/diff'),
    intake.getByRole('button', { name: 'Run Compare' }).click(),
  ]);
  expect(response.ok(), await response.text()).toBe(true);
  const conflicts = page.locator('#deck-sync-conflicts-js');
  await expect(conflicts.locator('#deck-sync-conflicts-body > tr')).toHaveText([new RegExp(card)]);
  await expect(conflicts).toBeVisible();
  return conflicts;
}

async function expectPrintingLabels(
  page: Page, conflicts: Locator, target: string, targetLabel: string, sourceLabel: string,
) {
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
}

test.describe('Deck Sync results', () => {
  test.use({ enabledTools: ['Deck Sync'] });

  for (const viewport of [{ width: 393, height: 851 }, { width: 1280, height: 900 }]) {
    test(`report and instructions fit the ${viewport.width}x${viewport.height} viewport and printing choices work`, async ({ page }) => {
      await page.setViewportSize(viewport);
      await page.goto('/sync');
      // This card's name forces horizontal overflow without relying on the site labels.
      const conflicts = await comparePastedDecks(page, 'ArchidektToMoxfield', 'Asmoranomardicadaistinaculdacar');
      const report = page.locator('#deck-sync-report');
      await expect(report).toBeVisible();
      await expect(report).toContainText(
        'Use the import or bulk edit flow that appends cards instead of replacing the full list unless you intend to overwrite the deck.',
      );

      const pageOverflow = () => page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth);
      expect.soft(await pageOverflow()).toBeLessThanOrEqual(0);

      await page.getByText('How to import safely', { exact: true }).click();
      await expect(page.locator('#deck-sync-instructions')).toBeVisible();
      expect.soft(await pageOverflow()).toBeLessThanOrEqual(0);

      if (viewport.width === 393) {
        const wrapper = conflicts.getByRole('region', { name: 'Printing Conflicts' });
        expect(await wrapper.evaluate(element => element.scrollWidth)).toBeGreaterThan(
          await wrapper.evaluate(element => element.clientWidth),
        );
        for (const cell of await wrapper.locator('th, .choice-cell label').all()) {
          await expect(cell).toHaveCSS('overflow-wrap', 'normal');
          await expect(cell).toHaveCSS('word-break', 'normal');
        }
      }

      const sourceRadio = conflicts.getByRole('radio', { name: 'Archidekt', exact: true });
      await expect(sourceRadio).not.toBeChecked();
      await conflicts.getByRole('button', { name: 'Select All Archidekt', exact: true }).click();
      await expect(sourceRadio).toBeChecked();

      await conflicts.getByRole('radio', { name: 'Moxfield', exact: true }).check();
      await expect(sourceRadio).not.toBeChecked();
      await sourceRadio.click();
      await expect(sourceRadio).toBeChecked();
    });
  }

  for (const [direction, target, targetLabel, sourceLabel] of [
    ['MoxfieldToMoxfield', 'Moxfield', 'Moxfield (target)', 'Moxfield (source)'],
    ['ArchidektToArchidekt', 'Archidekt', 'Archidekt (target)', 'Archidekt (source)'],
    ['ArchidektToMoxfield', 'Moxfield', 'Moxfield', 'Archidekt'],
  ] as const) {
    test(`${direction} labels printing choices and keeps the plain site name in import copy`, async ({ page }) => {
      await page.goto('/sync');
      const conflicts = await comparePastedDecks(page, direction);
      await expectPrintingLabels(page, conflicts, target, targetLabel, sourceLabel);

      if (direction !== 'ArchidektToMoxfield') {
        const crossSiteConflicts = await comparePastedDecks(page, 'ArchidektToMoxfield');
        await expectPrintingLabels(page, crossSiteConflicts, 'Moxfield', 'Moxfield', 'Archidekt');
      }
    });
  }
});
