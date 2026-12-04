import type { Locator, Page } from '@playwright/test';
import { expect, test } from './support/admin-fixtures';

test.use({ enabledTools: ['Deck Modules'] });

const deckText = [
  'Commander\n1 Tracer Commander',
  'Deck\n1 Tracer Main One\n1 Tracer Main Two\n1 Tracer Main Three',
].join('\n\n');
const restartMessage = 'Restart this draft? 1 alternative and 0 assigned cards will be discarded. This cannot be undone.';
const replaceMessage = 'Replace this draft with the new import? 1 alternative and 0 assigned cards will be discarded. This cannot be undone.';
const guardMessage = 'Add a strategy alternative before moving cards to Strategy or Mana Support.';
const unassignedCount = '[data-deck-modules-count="unassigned"]';
const alternativeChips = '[data-deck-modules-alternative]';

function importButton(page: Page): Locator {
  return page.getByRole('button', { name: 'Import deck', exact: true });
}

async function importDeck(page: Page): Promise<void> {
  await page.locator('#deck-modules-input-source').selectOption('PasteText');
  await page.locator('#deck-modules-deck-text').fill(deckText);
  const response = page.waitForResponse('/deck-modules/import');
  await importButton(page).click();
  expect((await response).status()).toBe(200);
  await expect(page.locator(unassignedCount)).toHaveText('3');
}

async function addAlternative(page: Page): Promise<void> {
  await page.locator('[data-deck-modules-name]').fill('Tracer Strategy');
  await page.locator('[data-deck-modules-profile]').selectOption('Casual');
  await page.locator('[data-deck-modules-plan]').fill('Tracer game plan');
  await page.locator('[data-deck-modules-add-alternative]').click();
  await expect(page.locator(alternativeChips)).toHaveCount(1);
}

async function handleConfirm(page: Page, button: Locator, message: string, decision: 'accept' | 'dismiss'): Promise<void> {
  const pendingDialog = page.waitForEvent('dialog');
  const click = button.click();
  const dialog = await pendingDialog;
  try {
    expect(dialog.type()).toBe('confirm');
    expect(dialog.message()).toBe(message);
  } finally {
    await dialog[decision]();
    await click;
  }
}

async function expectDisabledColor(button: Locator, referenceColor: string): Promise<void> {
  const colors = await button.evaluate((element, color) => {
    const reference = document.createElement('span');
    reference.style.color = color;
    element.closest('.deck-modules')!.append(reference);
    try {
      return {
        actual: getComputedStyle(element).color,
        expected: getComputedStyle(reference).color,
      };
    } finally {
      reference.remove();
    }
  }, referenceColor);
  expect(colors.actual).toBe(colors.expected);
}

test('asks before restarting a dirty draft', async ({ page }) => {
  await page.goto('/deck-modules');
  await importDeck(page);
  await addAlternative(page);

  const restart = page.locator('[data-deck-modules-restart]');
  await handleConfirm(page, restart, restartMessage, 'dismiss');
  await expect(page.locator(alternativeChips)).toHaveCount(1);

  await handleConfirm(page, restart, restartMessage, 'accept');
  await expect(page.locator('.deck-modules')).toHaveAttribute('data-deck-modules-stage', 'empty');
  await expect(page.locator('#deck-modules-deck-text')).toBeFocused();
});

test('asks before replacing a dirty draft by a second import', async ({ page }) => {
  await page.goto('/deck-modules');
  let imports = 0;
  page.on('request', request => {
    if (new URL(request.url()).pathname === '/deck-modules/import') {
      imports++;
    }
  });
  await importDeck(page);
  await addAlternative(page);
  await page.locator('#deck-modules-deck-text').fill(deckText);

  const button = importButton(page);
  await handleConfirm(page, button, replaceMessage, 'dismiss');
  await expect(page.locator(alternativeChips)).toHaveCount(1);
  expect(imports).toBe(1);

  await handleConfirm(page, button, replaceMessage, 'accept');
  await expect(page.locator(alternativeChips)).toHaveCount(0);
  expect(imports).toBe(2);
});

test('never loses a card moved toward a missing alternative', async ({ page }, testInfo) => {
  await page.goto('/deck-modules');
  await importDeck(page);

  const move = page.locator('[data-deck-modules-move="unassigned:strategy"]');
  const hint = page.locator('#deck-modules-unassigned-no-alternative-hint');
  const sourceError = page.locator('[data-deck-modules-feedback="unassigned"] [data-deck-modules-error]');
  await expect(move).toHaveAttribute('aria-disabled', 'true');
  await expect(hint).toBeVisible();
  await expect(hint).toHaveText(guardMessage);

  const unassigned = page.locator('[data-deck-modules-entries="unassigned"]');
  await unassigned.getByRole('checkbox').first().check();
  await move.focus();
  await expect(move).toBeFocused();
  await page.keyboard.press('Enter');
  await expect(page.locator(unassignedCount)).toHaveText('3');
  await expect(sourceError).toBeEmpty();

  if (testInfo.project.name === 'chromium-desktop') {
    await expectDisabledColor(move, 'var(--muted)');
    await page.emulateMedia({ forcedColors: 'active' });
    try {
      await expectDisabledColor(move, 'GrayText');
    } finally {
      await page.emulateMedia({ forcedColors: 'none' });
    }
  }

  // Bypass the UI gate to exercise the move refusal independently.
  await move.evaluate(button => button.removeAttribute('aria-disabled'));
  await move.press('Enter');
  await expect(sourceError).toHaveText(guardMessage);
  await expect(page.locator(unassignedCount)).toHaveText('3');
});

test('does not ask on a fresh import', async ({ page }) => {
  await page.goto('/deck-modules');
  const messages: string[] = [];
  page.on('dialog', async dialog => {
    messages.push(dialog.message());
    await dialog.dismiss();
  });

  await importDeck(page);
  await page.locator('[data-deck-modules-restart]').click();
  expect(messages).toEqual([]);
  await expect(page.locator('.deck-modules')).toHaveAttribute('data-deck-modules-stage', 'empty');

  await importDeck(page);
  await importDeck(page);
  expect(messages).toEqual([]);
});
