import type { Page } from '@playwright/test';
import { expect, test } from './support/admin-fixtures';
import { addAlternative, pasteImport } from './support/deck-modules-import';

const deck = [
  'Commander',
  '1 Winota, Joiner of Forces',
  '',
  'Deck',
  '1 Sol Ring',
  '1 Arcane Signet',
  '1 Command Tower',
  '1 Mountain',
  '1 Plains',
  '1 Swords to Plowshares',
].join('\n');
const limitMessage = 'You already have 4 strategy alternatives, the maximum. Remove one to add another.';

test.use({ enabledTools: ['Deck Modules'] });

async function importDeck(page: Page) {
  const imported = await pasteImport(page, deck);
  expect(imported.status()).toBe(200);
  await expect(page.locator('[data-deck-modules-command-zone]')).toContainText('Winota, Joiner of Forces');
}

function alternativeForm(page: Page) {
  return {
    name: page.locator('[data-deck-modules-name]'),
    profile: page.locator('[data-deck-modules-profile]'),
    plan: page.locator('[data-deck-modules-plan]'),
    add: page.locator('[data-deck-modules-add-alternative]'),
    chips: page.locator('[data-deck-modules-alternative]'),
    error: page.locator('[data-deck-modules-feedback="configuration"] [data-deck-modules-error]'),
    editError: page.locator('[data-deck-modules-feedback="alternatives"] [data-deck-modules-error]'),
  };
}

async function addCombatAlternative(page: Page, name: string) {
  await addAlternative(page, name, 'Cedh', 'Trigger Winota early and pressure every combat.');
}

test('profile control shows Choose a profile after Add', async ({ page }) => {
  await page.goto('/deck-modules');
  await importDeck(page);
  const form = alternativeForm(page);
  const tools = page.locator('[data-deck-modules-selected-tools]');
  await expect(tools).toBeHidden();

  await addCombatAlternative(page, 'Plan A');
  await expect(tools).toBeVisible();
  await expect(form.profile).toHaveValue('');
  await expect(page.locator('.deck-modules__configuration .df-select__trigger')).toHaveText('Choose a profile');

  await form.name.fill('Plan B');
  await form.plan.fill('Build a board of cheap attackers.');
  await form.add.click();
  await expect(form.error).toHaveText('Enter a declared profile before adding the alternative.');
});

test('chip selects; Edit details and Done editing edit explicitly', async ({ page }) => {
  await page.goto('/deck-modules');
  await importDeck(page);
  const form = alternativeForm(page);
  await addCombatAlternative(page, 'Plan A');
  await addCombatAlternative(page, 'Plan B');

  const draftPlan = 'Hold back attackers until the board is clear.';
  await form.name.fill('Plan Z');
  await form.profile.selectOption('Casual');
  await form.plan.fill(draftPlan);

  const planA = form.chips.filter({ hasText: 'Plan A' });
  const planB = form.chips.filter({ hasText: 'Plan B' });
  for (const chip of [planB, planA]) {
    await chip.click();
    await expect(chip).toHaveAttribute('aria-pressed', 'true');
    await expect(form.name).toHaveValue('Plan Z');
    await expect(form.profile).toHaveValue('Casual');
    await expect(form.plan).toHaveValue(draftPlan);
  }

  await page.locator('[data-deck-modules-edit]').click();
  await expect(page.getByRole('heading', { name: 'Editing: Plan A', exact: true })).toBeVisible();
  await expect(form.add).toBeHidden();
  await form.name.fill('Plan A2');
  const done = page.getByRole('button', { name: 'Done editing', exact: true });
  await done.click();
  await expect(form.chips.and(page.locator('[aria-pressed="true"]'))).toContainText('Plan A2');
  await expect(done).toBeHidden();
  await expect(form.add).toBeVisible();
});

test('Edit details rejects a blank name with the edit wording and keeps the original name', async ({ page }) => {
  await page.goto('/deck-modules');
  await importDeck(page);
  const form = alternativeForm(page);
  await addCombatAlternative(page, 'Plan A');
  await addCombatAlternative(page, 'Plan B');
  await form.chips.filter({ hasText: 'Plan A' }).click();
  await page.locator('[data-deck-modules-edit]').click();

  const selected = form.chips.and(page.locator('[aria-pressed="true"]'));
  const heading = page.getByRole('heading', { name: 'Editing: Plan A', exact: true });
  const done = page.getByRole('button', { name: 'Done editing', exact: true });
  for (const name of ['', '   ']) {
    await form.name.fill(name);
    await expect(form.editError).toHaveText('Enter a strategy name before saving the alternative.');
    await expect(form.editError).not.toContainText('before adding');
    await expect(form.error).toBeEmpty();
    await expect(heading).toBeVisible();
    await expect(selected).toContainText('Plan A');
    await expect(form.chips).toHaveCount(2);
  }

  await form.name.fill('Plan A');
  await expect(form.editError).toBeEmpty();
  await expect(form.editError).not.toContainText('before adding');
  await form.name.fill('');
  await expect(form.editError).toHaveText('Enter a strategy name before saving the alternative.');
  await expect(form.editError).not.toContainText('before adding');
  await done.click();
  await expect(form.editError).toBeEmpty();
  await expect(done).toBeHidden();
  await expect(selected).toContainText('Plan A');
});

test('Edit details rejects a duplicate name and then applies a valid rename', async ({ page }) => {
  await page.goto('/deck-modules');
  await importDeck(page);
  const form = alternativeForm(page);
  await addCombatAlternative(page, 'Plan A');
  await addCombatAlternative(page, 'Plan B');
  await form.chips.filter({ hasText: 'Plan A' }).click();
  await page.locator('[data-deck-modules-edit]').click();

  const selected = form.chips.and(page.locator('[aria-pressed="true"]'));
  const heading = page.getByRole('heading', { name: 'Editing: Plan A', exact: true });
  await form.name.fill('Plan B');
  await expect(form.editError).toHaveText('An alternative named "Plan B" already exists. Choose a different name.');
  await expect(form.chips.filter({ hasText: 'Plan B' })).toHaveCount(1);
  await expect(heading).toBeVisible();
  await expect(selected).toContainText('Plan A');
  await expect(form.chips).toHaveCount(2);

  await form.name.fill('  plan b  ');
  await expect(form.editError).toHaveText('An alternative named "plan b" already exists. Choose a different name.');
  await expect(heading).toBeVisible();
  await expect(selected).toContainText('Plan A');
  await expect(form.chips.filter({ hasText: 'Plan B' })).toHaveCount(1);
  await expect(form.chips).toHaveCount(2);

  await form.name.fill('Plan A2');
  await expect(form.editError).toBeEmpty();
  await expect(page.getByRole('heading', { name: 'Editing: Plan A2', exact: true })).toBeVisible();
  await page.getByRole('button', { name: 'Done editing', exact: true }).click();
  await expect(selected).toContainText('Plan A2');
  await expect(form.chips.filter({ hasText: 'Plan B' })).toHaveCount(1);
  await expect(form.chips).toHaveCount(2);
});

test('removes an alternative and returns its cards', async ({ page }) => {
  await page.goto('/deck-modules');
  await importDeck(page);
  const form = alternativeForm(page);
  await addCombatAlternative(page, 'Plan A');
  await addCombatAlternative(page, 'Plan B');
  const planB = form.chips.filter({ hasText: 'Plan B' });
  await planB.click();
  await expect(planB).toHaveAttribute('aria-pressed', 'true');

  const unassigned = page.locator('[data-deck-modules-count="unassigned"]');
  await expect(unassigned).toHaveText('6');
  await page.getByRole('checkbox', { name: 'Select Sol Ring', exact: true }).check();
  await page.getByRole('checkbox', { name: 'Select Arcane Signet', exact: true }).check();
  await page.locator('[data-deck-modules-move="unassigned:strategy"]').click();
  await expect(unassigned).toHaveText('4');

  const pendingDialog = page.waitForEvent('dialog');
  const removal = page.getByRole('button', { name: 'Remove alternative', exact: true }).click();
  const dialog = await pendingDialog;
  expect(dialog.message()).toBe('Remove "Plan B"? Its 2 assigned cards return to Unassigned. This cannot be undone.');
  await dialog.accept();
  await removal;

  await expect(unassigned).toHaveText('6');
  await expect(form.chips).toHaveCount(1);
  await expect(form.chips).toContainText('Plan A');
  await expect(page.locator('[data-deck-modules-feedback="alternatives"] [data-deck-modules-live]'))
    .toHaveText('Removed "Plan B". 2 cards returned to Unassigned.');
});

test('rejects a duplicate and explains the four-alternative limit', async ({ page }) => {
  await page.goto('/deck-modules');
  await importDeck(page);
  const form = alternativeForm(page);
  await addCombatAlternative(page, 'Plan A');
  await addCombatAlternative(page, 'Plan A');
  await expect(form.error).toHaveText('An alternative named "Plan A" already exists. Choose a different name.');
  await expect(form.chips).toHaveCount(1);

  for (const name of ['Plan B', 'Plan C', 'Plan D']) {
    await addCombatAlternative(page, name);
  }
  await expect(form.add).toHaveAttribute('aria-disabled', 'true');
  const hint = page.locator('[data-deck-modules-limit-hint]');
  await expect(hint).toBeVisible();
  await expect(hint).toHaveText(limitMessage);
  await expect(form.error).not.toContainText(limitMessage);

  await form.add.focus();
  await expect(form.add).toBeFocused();
  await page.keyboard.press('Enter');
  await expect(form.error).toHaveText(limitMessage);
  await expect(form.chips).toHaveCount(4);

  await page.reload();
  await expect(form.chips).toHaveCount(4);
  await expect(form.error).toBeEmpty();
  await form.add.scrollIntoViewIfNeeded();
  const box = await form.add.boundingBox();
  if (!box) {
    throw new Error('Add strategy alternative has no visible bounding box after draft restoration.');
  }
  await page.mouse.click(box.x + box.width / 2, box.y + box.height / 2);
  await expect(form.error).toHaveText(limitMessage);
  await expect(form.chips).toHaveCount(4);
});
