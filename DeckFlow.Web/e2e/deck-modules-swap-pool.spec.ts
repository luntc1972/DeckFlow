import { expect, test } from './support/admin-fixtures';

test.setTimeout(120_000);
test.use({ enabledTools: ['Deck Modules'] });

test('paste with Sideboard and Maybeboard fills Unassigned with badges and compiles the side card as IN', async ({ page }) => {
  await page.goto('/deck-modules');
  await page.locator('#deck-modules-input-source').selectOption('PasteText');
  await page.locator('#deck-modules-deck-text').fill([
    'Commander\n1 Tracer Commander',
    'Deck\n1 Tracer Main One\n1 Tracer Main Two',
    'Sideboard\n1 Tracer Side Card',
    'Maybeboard\n1 Tracer Maybe Card',
  ].join('\n\n'));

  const importResponse = page.waitForResponse('/deck-modules/import');
  await page.getByRole('button', { name: 'Import deck', exact: true }).click();
  expect((await importResponse).status()).toBe(200);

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
    await page.locator('[data-deck-modules-name]').fill(name);
    await page.locator('[data-deck-modules-profile]').selectOption('Casual');
    await page.locator('[data-deck-modules-plan]').fill(name + ' game plan');
    await page.locator('[data-deck-modules-add-alternative]').click();
  }

  await sideCheckbox.check();
  await page.locator('[data-deck-modules-move="unassigned:core"]').click();
  const core = page.locator('[data-deck-modules-entries="core"]');
  await expect(core.getByRole('row').filter({ hasText: 'Tracer Side Card' }).locator('.deck-modules__origin')).toHaveText('Sideboard');

  await page.locator('[data-deck-modules-compile]').click();
  await expect(page.locator('.deck-modules__report')).toBeVisible();
  const add = page.locator('[data-deck-modules-swap="add"]');
  const remove = page.locator('[data-deck-modules-swap="remove"]');
  await expect(add).toContainText('Tracer Side Card');
  await expect(add).not.toContainText('Tracer Maybe Card');
  await expect(remove).not.toContainText('Tracer Maybe Card');
});
