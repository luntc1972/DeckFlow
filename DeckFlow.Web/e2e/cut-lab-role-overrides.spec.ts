import { type Page } from '@playwright/test';
import { expect, test } from './support/admin-fixtures';
import { expandCutLabSection } from './support/cut-lab-mobile-collapse';
import { importPool } from './support/cut-lab-import';
import { resolveE2EPort } from './support/e2e-port';

const baseUrl = `http://localhost:${resolveE2EPort()}`;

const oversizedPool = [
  'Commander',
  '1 Zur the Enchanter',
  '',
  'Deck',
  '36 Plains',
  '36 Island',
  '20 Swamp',
  '1 Sol Ring',
  '1 Arcane Signet',
  '1 Fellwar Stone',
  '1 Mystic Remora',
  '1 Rhystic Study',
  '1 Swords to Plowshares',
  '1 Path to Exile',
  '1 Counterspell',
  '1 Dovin\'s Veto',
  '1 Demonic Tutor',
  '1 Enlightened Tutor',
  '1 Command Tower',
  '1 Exotic Orchard',
].join('\n');

test.describe.configure({ mode: 'serial' });
test.use({ enabledTools: ['Cut Lab'] });

const clearScenarioStorage = async (page: Page): Promise<void> => {
  if (page.isClosed()) {
    return;
  }

  try {
    if (!page.url().startsWith(baseUrl)) {
      await page.goto('/cut-lab');
    }

    await page.evaluate(() => {
      for (const key of Object.keys(window.localStorage)) {
        if (key === 'deckflow.cutlab.scenario-index' || key.startsWith('deckflow.cutlab.scenario.')) {
          window.localStorage.removeItem(key);
        }
      }
    });
  } catch {
    // Best-effort cleanup only.
  }
};

test.afterEach(async ({ page }) => {
  await clearScenarioStorage(page);
});

test('shows oracle-tag role markers when the flag is on', async ({ page }, testInfo) => {
  // Why: the flag lives on the shared web server; parallel projects toggling it race each other.
  test.skip(testInfo.project.name !== 'chromium-desktop', 'Flag-mutating test runs in one project only.');
  const flag = page.locator('tr[data-flag-key="analysis.cut-lab.oracle-tag-roles"]');
  const flagStatus = flag.locator('[data-label="Status"]');
  const openFlags = async (): Promise<void> => {
    const response = await page.goto('/Admin/Flags');
    expect(response?.ok()).toBeTruthy();
    await expect(flagStatus).toHaveText(/^(On|Off)$/);
  };
  const setFlag = async (enabled: boolean): Promise<void> => {
    const desired = enabled ? 'On' : 'Off';
    if ((await flagStatus.textContent())?.trim() === desired) return;
    await flag.getByRole('button', { name: enabled ? 'Enable' : 'Disable', exact: true }).click();
    await expect(page.locator('.admin-banner--success')).toBeVisible();
    await expect(flagStatus).toHaveText(desired);
  };

  await openFlags();
  const wasEnabled = (await flagStatus.textContent())?.trim() === 'On';
  try {
    await setFlag(true);
    await importPool(page, `${oversizedPool}\n1 Evacuation`, { commander: 'Zur the Enchanter' });
    const row = page.locator('tr[data-cut-lab-card="Evacuation"]');
    const roleCell = row.locator('[data-label="Type / role"]');
    const badge = roleCell.locator('.cutlab-role-tag-chip');
    await expect(badge).toHaveText('Tag role');
    await expect(badge).toHaveAttribute('title', 'Role from Scryfall oracle tags: Mass removal');
    await expect(roleCell.locator('.cutlab-role-list__tag')).toHaveAttribute('aria-label', 'role from oracle tags');

    const group = page.locator('details[data-cut-lab-group-role="interaction-mass"]');
    await expect(group.locator('[data-cut-lab-chip-card="Evacuation"]')).toHaveText('Evacuation ◆');
    await expect(group.getByText('◆ = role from Scryfall oracle tags.', { exact: true })).toHaveCount(1);

    await row.locator('[data-cutlab-card-open="Evacuation"]').click();
    const modal = page.locator('#cutlab-card-modal');
    await expect(modal.locator('[data-cut-lab-role-chips] .cutlab-role-chip--tag')).toContainText('Mass removal · tags');
    await expect(modal.getByText('"Mass removal" comes from Scryfall oracle tags, not DeckFlow\'s rules. Remove it if it\'s wrong.', { exact: true })).toBeVisible();
  } finally {
    await openFlags();
    await setFlag(wasEnabled);
  }
});

test('edits card roles, preserves them through locks, and resets inferred roles', async ({ page }) => {
  await importPool(page, oversizedPool, { commander: 'Zur the Enchanter' });
  const solRing = page.locator('tr[data-cut-lab-card="Sol Ring"]');
  const roleCell = solRing.locator('[data-label="Type / role"]');
  const mainState = page.locator('form[data-cache-key="cut-lab"] input[name="CutLabStateJson"]');
  const editor = page.locator('#cutlab-card-modal');
  const openSolRing = async (): Promise<void> => { await solRing.locator('[data-cutlab-card-open="Sol Ring"]').click(); };

  await expect(roleCell).toContainText('Ramp');
  await expect(page.locator('tr[data-cut-lab-card="Zur the Enchanter"] [data-cut-lab-role-edit-card]')).toHaveCount(0);
  await openSolRing();
  await expect(editor.locator('[name="CardName"]')).toHaveValue('Sol Ring');
  await expect(editor.locator('select')).toHaveCount(0);
  const suggestedCardDraw = editor.getByRole('button', { name: 'Add Card draw role', exact: true });
  const compactRemove = editor.locator('[data-cut-lab-role-remove="ramp"]');
  const [chipBox, suggestionBox, removeBox] = await Promise.all([
    editor.locator('[data-cut-lab-role-chips] .kb-chip').last().boundingBox(),
    suggestedCardDraw.boundingBox(),
    compactRemove.boundingBox(),
  ]);
  expect(chipBox).not.toBeNull();
  expect(suggestionBox).not.toBeNull();
  expect(removeBox).not.toBeNull();
  if (page.viewportSize()!.width >= 600) {
    expect(suggestionBox!.y).toBeLessThan(chipBox!.y + chipBox!.height);
    expect(chipBox!.y).toBeLessThan(suggestionBox!.y + suggestionBox!.height);
  }
  expect(removeBox!.width).toBeLessThan(44);
  expect(await compactRemove.evaluate(element => getComputedStyle(element, '::before').width)).toBe('44px');
  const marker = 'role-edit-navigation-marker';
  await page.evaluate(value => { (window as any).__roleEditMarker = value; }, marker);
  const scrollY = await page.evaluate(() => window.scrollY);
  await suggestedCardDraw.click();
  await expect(editor.locator('[data-cut-lab-role-status]')).toHaveText('Roles updated.');
  expect(await page.evaluate(() => (window as any).__roleEditMarker)).toBe(marker);
  expect(await page.evaluate(() => window.scrollY)).toBe(scrollY);
  await expect(editor).toHaveAttribute('open', '');
  await expect(editor.locator('[data-cut-lab-role-chips]')).toContainText('Card draw');
  await expect(editor.locator('[data-cut-lab-role-block]')).not.toHaveAttribute('aria-busy', 'true');
  const more = editor.getByRole('button', { name: '+ More…', exact: true });
  await more.click();
  // Why: Card draw was already added via the suggested pill above, so add a still-offered role: Engines.
  await editor.getByRole('button', { name: 'Add Engines role', exact: true }).click();
  await expect(editor.locator('[data-cut-lab-role-chips]')).toContainText('Engines');
  await expect(page.locator('details[data-cut-lab-group-role="engines"] [data-cut-lab-chip-card="Sol Ring"]')).toHaveCount(1);
  await editor.getByRole('button', { name: 'Close', exact: true }).click();
  await expandCutLabSection(page, 'cut-lab-section-lock-pool');
  await expect(roleCell).toContainText('Card draw');
  await expect(solRing.locator('.cutlab-role-edited-chip')).toHaveText('Edited');
  await expect(mainState).toHaveValue(/"roleOverrides":\[\{"name":"Sol Ring"/);

  await openSolRing();
  const removeRamp = editor.getByRole('button', { name: 'Remove Ramp role', exact: true });
  const box = await removeRamp.boundingBox();
  expect(box!.width).toBeLessThan(44);
  expect(box!.height).toBeLessThan(44);
  const removeTarget = await removeRamp.evaluate(button => {
    const style = getComputedStyle(button, '::before');
    return { width: style.width, height: style.height };
  });
  expect(removeTarget).toEqual({ width: '44px', height: '44px' });
  let removeRequests = 0;
  page.on('request', request => { if (request.url().endsWith('/api/cut-lab/role-override')) removeRequests++; });
  await removeRamp.evaluate(button => { (button as HTMLButtonElement).click(); (button as HTMLButtonElement).click(); });
  await expect(editor.locator('[data-cut-lab-role-status]')).toHaveText('Roles updated.');
  expect(removeRequests).toBe(1);
  await expect(editor.locator('[data-cut-lab-role-chips]')).not.toContainText('Ramp');
  await expect(roleCell).not.toContainText('Ramp');
  await editor.getByRole('button', { name: 'Close', exact: true }).click();
  await expandCutLabSection(page, 'cut-lab-section-lock-pool');
  await expect(roleCell).not.toContainText('Ramp');
  await expect(roleCell).toContainText('Card draw');

  const lock = page.locator('[data-cut-lab-lock-card="Arcane Signet"]');
  await lock.setChecked(!(await lock.isChecked()));
  await expect(mainState).toHaveValue(/"roleOverrides":\[\{"name":"Sol Ring"/);
  for (const input of await page.locator('input[name="CutLabStateJson"]').all()) {
    await expect(input).toHaveValue(/"roleOverrides":\[\{"name":"Sol Ring"/);
  }

  await openSolRing();
  await editor.getByRole('button', { name: 'Reset card roles', exact: true }).click();
  await expect(editor.locator('[data-cut-lab-role-chips]')).toContainText('Ramp');
  await expect(editor.getByRole('button', { name: 'Reset card roles', exact: true })).toBeHidden();
  await expect(solRing.locator('.cutlab-role-edited-chip')).toHaveCount(0);
  await editor.getByRole('button', { name: 'Close', exact: true }).click();
  await expandCutLabSection(page, 'cut-lab-section-lock-pool');
  await expect(solRing.locator('.cutlab-role-edited-chip')).toHaveCount(0);
  await expect(roleCell).toContainText('Ramp');
  await expect(roleCell).not.toContainText('Card draw');
  await page.locator('tr[data-cut-lab-card="Plains"] [data-cutlab-card-open="Plains"]').click();
  await expect(editor.locator('[data-cut-lab-role-status]')).toBeEmpty();
  await expect(editor.locator('[data-cut-lab-role-chips]')).toContainText('Lands');
  await expect(editor.locator('[data-cut-lab-role-chips] button')).toHaveCount(0);
  await editor.getByRole('button', { name: '+ More…', exact: true }).click();
  await expect(editor.locator('[data-cut-lab-role-suggest="ramp"]')).toHaveCount(0);
  await expect(editor.locator('[data-cut-lab-role-suggest="lands"]')).toHaveCount(0);
  await editor.getByRole('button', { name: 'Close', exact: true }).click();
  // Exercise the same view-only opener used by Cuts made without changing the pool.
  await page.evaluate(() => {
    const opener = document.createElement('button');
    opener.dataset.cutlabCardOpen = 'Plains';
    opener.dataset.cutlabCardViewOnly = 'true';
    opener.id = 'role-test-view-only';
    opener.textContent = 'View Plains';
    document.body.append(opener);
  });
  await page.locator('#role-test-view-only').click();
  await expect(editor.locator('[data-cut-lab-role-chips]')).toContainText('Lands');
  await expect(editor.locator('[data-cut-lab-role-override-form]')).toBeHidden();
  await expect(editor.locator('[data-cut-lab-role-chips] button')).toHaveCount(0);
  await editor.getByRole('button', { name: 'Close', exact: true }).click();
  await page.locator('tr[data-cut-lab-card="Zur the Enchanter"] [data-cutlab-card-open]').click();
  await expect(editor.locator('[data-cut-lab-role-block]')).toBeVisible();
  await expect(editor.locator('[data-cut-lab-role-override-form]')).toBeHidden();
  await expect(editor.locator('[data-cut-lab-role-chips] li')).not.toHaveCount(0);
  await expect(editor.locator('[data-cut-lab-role-chips] button')).toHaveCount(0);
  await expect(page.locator('#cut-lab-role-editor')).toHaveCount(0);
  await expect(page.locator('[data-cut-lab-role-edit-card]')).toHaveCount(0);
});
