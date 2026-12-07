import { expect, test } from './support/admin-fixtures';
import { compileGuarded } from './support/legality-lookup-guard';
import { addAlternative, pasteImport } from './support/deck-modules-import';

test.setTimeout(120_000);
test.use({ enabledTools: ['Deck Modules'] });

test('paste with Sideboard and Maybeboard fills Unassigned with badges and compiles the side card as IN', async ({ page }) => {
  await page.goto('/deck-modules');

  const howToSteps = page.locator('.deck-modules__howto-steps li');
  await expect(page.locator('[data-deck-modules] h1 + p'),
    'RED paste with Sideboard and Maybeboard fills Unassigned with badges and compiles the side card as IN:',
  ).toHaveText('Import a baseline, then assign its cards (mainboard, maybeboard and sideboard) to Core, an active Strategy, or its linked Mana Support. Cards you leave in Unassigned are left out of every configuration.');
  await expect(howToSteps.nth(0)).toHaveText('Import the baseline deck — paste a decklist or a public Moxfield/Archidekt URL, then Import deck. Maybeboard and sideboard cards are imported too and start in Unassigned. The command zone is read from the import (when pasting, put the commander under a Commander line) and cannot be edited here.');
  await expect(howToSteps.nth(2)).toHaveText('Assign the Unassigned cards you want to Core (shared by every alternative), the active alternative’s Strategy, or its linked Mana Support. A card left in Unassigned is left out of every configuration.');
  await expect(howToSteps.nth(3)).toHaveText("Balance the alternatives: each needs the same Strategy card count (Mana Support is not counted). Each alternative's chip also shows its Total (command zone, Core, Strategy and Mana Support together), which must reach 100 for a full deck. The balance line names any alternative that is off and by how much.");
  await expect(howToSteps.nth(4)).toHaveText('Compile modules for one 100-card configuration, its Commander checks against Scryfall card data (banned or not legal cards, copy limits and command zone color identity), and the IN/OUT/RESET swap checklist.');

  const importForm = page.locator('[data-deck-modules-import-form]');
  const pasteHint = importForm.locator('.deck-modules__hint--ink');
  await expect(pasteHint).toHaveText('When pasting: put the commander under a "Commander" line, followed by a blank line. "Maybeboard" and "Sideboard" sections are imported too.');
  await expect(importForm.locator('.deck-modules__hint--ink + button[type="submit"]')).toHaveText('Import deck');

  const importResponse = await pasteImport(page, [
    'Commander\n1 Tracer Commander',
    'Deck\n1 Tracer Main One\n1 Tracer Main Two',
    'Sideboard\n1 Tracer Side Card',
    'Maybeboard\n1 Tracer Maybe Card',
  ].join('\n\n'), { exact: true });
  expect(importResponse.status()).toBe(200);
  await expect(page.getByText('Baseline imported: 2 mainboard, 1 maybeboard and 1 sideboard cards. Add two alternatives to begin assignment.')).toBeVisible();

  const unassigned = page.locator('[data-deck-modules-entries="unassigned"]');
  const assertUnassigned = async () => {
    await expect(unassigned.locator('[data-deck-modules-select]')).toHaveCount(4);
    await expect(unassigned.getByRole('row').filter({ hasText: 'Tracer Side Card' }).locator('.deck-modules__origin')).toHaveText('Sideboard');
    await expect(unassigned.getByRole('row').filter({ hasText: 'Tracer Maybe Card' }).locator('.deck-modules__origin')).toHaveText('Maybeboard');
    for (const name of ['Tracer Main One', 'Tracer Main Two']) {
      const row = unassigned.getByRole('row').filter({ hasText: name });
      await expect(row).toBeVisible();
      await expect(row.locator('.deck-modules__origin')).toHaveCount(0);
    }
  };

  await assertUnassigned();
  const sideCheckbox = unassigned.getByRole('checkbox', { name: 'Select Tracer Side Card', exact: true });
  await expect(sideCheckbox).toBeVisible();
  await page.reload();
  await assertUnassigned();

  for (const name of ['Tracer Alpha', 'Tracer Beta']) {
    await addAlternative(page, name, 'Casual', name + ' game plan');
  }

  const alphaMeta = page.locator('[data-deck-modules-alternative]')
    .filter({ has: page.getByText('Tracer Alpha', { exact: true }) })
    .locator('.deck-modules__chip-meta');
  await expect(alphaMeta).toHaveText('Strategy 0 · Total 1 of 100 — 99 short');

  await sideCheckbox.check();
  await page.locator('[data-deck-modules-move="unassigned:core"]').click();
  const core = page.locator('[data-deck-modules-entries="core"]');
  await expect(core.getByRole('row').filter({ hasText: 'Tracer Side Card' }).locator('.deck-modules__origin')).toHaveText('Sideboard');
  await expect(alphaMeta).toHaveText('Strategy 0 · Total 2 of 100 — 98 short');

  const report = await compileGuarded(page, page.locator('[data-deck-modules-compile]'));
  const unverifiable = report.diagnostics.find(diagnostic => diagnostic.rule === 'UnverifiableCardFacts');
  expect(unverifiable?.affectedIdentifiers).toEqual(['Tracer Commander', 'Tracer Side Card']);
  await expect(page.locator('.deck-modules__report')).toBeVisible();
  const diagnostics = page.locator('[data-deck-modules-diagnostics]');
  const legality = diagnostics.locator('li').filter({ hasText: 'Legality was not checked' });
  await expect(legality).toHaveCount(1);
  await expect(legality).toHaveText('Legality was not checked: card lookup is turned off. This is not a finding about your deck.');
  await expect(diagnostics).not.toContainText('Tracer Main One');
  const add = page.locator('[data-deck-modules-swap="add"]');
  const remove = page.locator('[data-deck-modules-swap="remove"]');
  await expect(add).toContainText('Tracer Side Card');
  await expect(add).not.toContainText('Tracer Maybe Card');
  await expect(remove).not.toContainText('Tracer Maybe Card');
});
