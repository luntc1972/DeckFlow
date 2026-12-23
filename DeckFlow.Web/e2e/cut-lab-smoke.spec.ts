import { join } from 'node:path';
import { expect, test } from './support/admin-fixtures';
import { setToolEnabled } from './support/admin-tools';
import { expandCutLabSection, expandMobileCollapsibles } from './support/cut-lab-mobile-collapse';
import { openIntake } from './support/cut-lab-details';
import { waitForDecide } from './support/cut-lab-decide';
import { importPool, importPoolToLandsGroup, submitImportPool } from './support/cut-lab-import';
import { uiDesignDir } from './support/ui-design-dir';

import { resolveE2EPort } from './support/e2e-port';

const baseUrl = `http://localhost:${resolveE2EPort()}`;
const screenshotDir = uiDesignDir('cut-lab');

const themes = [
  { name: 'classic', cookie: 'site.css' },
  { name: 'azorius', cookie: 'site-azorius.css' },
  { name: 'nyx', cookie: 'site-nyx.css' },
] as const;

const viewports = [
  { name: 'desktop', width: 1440, height: 2200 },
  { name: 'mobile', width: 430, height: 2200 },
] as const;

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

test('/cut-lab renders the intake, intent controls, and hidden state field when the flag is ON', async ({ page }) => {
  const response = await page.goto('/cut-lab');
  expect(response?.ok(), '/cut-lab should return 200 with flag ON').toBeTruthy();

  const mainStateInput = page.locator('form[data-cache-key="cut-lab"] input[name="CutLabStateJson"]');
  await expect(page.locator('h1')).toHaveText('Cut Lab');
  await expect(page.locator('form[action="/cut-lab"]').first()).toHaveAttribute('data-cache-key', 'cut-lab');
  await expect(mainStateInput).toHaveCount(1);
  await expect(page.locator('#cut-lab-input-source')).toBeVisible();
  await expect(page.locator('#cut-lab-deck-url')).toBeVisible();
  await expect(page.locator('input[name="Bracket"][value="1"]')).toBeVisible();
  await expect(page.locator('input[name="PlayExperience"][value="Focused"]')).toBeVisible();
  await expect(page.getByRole('heading', { name: 'No pool imported yet' })).toBeVisible();
});

test('imports a pool, locks lands and a package, then preserves those edits across a resubmit', async ({ page }) => {
  await importPoolToLandsGroup(page, oversizedPool);
  await expandMobileCollapsibles(page);

  const landsLockButton = page.locator('[data-cut-lab-lock-role="lands"]');
  await expect(landsLockButton).toHaveAttribute('aria-pressed', 'false');
  await landsLockButton.click();
  await expect(page.locator('tr[data-cut-lab-card="Plains"] input[data-cut-lab-lock-card]')).toBeChecked();
  await expect(page.locator('tr[data-cut-lab-card="Island"] input[data-cut-lab-lock-card]')).toBeChecked();
  await expect(landsLockButton).toHaveAttribute('aria-pressed', 'true');

  await expandCutLabSection(page, 'cut-lab-section-lock-pool');
  const solRingPackageSelect = page.locator('select[data-cut-lab-package-card="Sol Ring"]');
  await solRingPackageSelect.selectOption('__new__');
  await page.locator('[data-cut-lab-new-package-input]').fill('Fast mana');
  await page.locator('[data-cut-lab-new-package-save]').click();
  await page.locator('select[data-cut-lab-package-card="Arcane Signet"]').selectOption({ label: 'Fast mana' });
  await page.locator('[data-cut-lab-package-id]').filter({ hasText: 'Fast mana' }).locator('input[data-cut-lab-package-toggle]').check();

  const hiddenState = page.locator('form[data-cache-key="cut-lab"] input[name="CutLabStateJson"]');
  await expect(hiddenState).toHaveValue(/"commander":"Zur the Enchanter"/);
  await expect(hiddenState).toHaveValue(/"name":"Plains".*"isLocked":true/);
  await expect(hiddenState).toHaveValue(/"name":"Fast mana"/);

  await openIntake(page);
  await submitImportPool(page);
  await expandCutLabSection(page, 'cut-lab-section-lock-pool');
  await expect(page.getByRole('heading', { name: 'Lock your pool' })).toBeVisible({ timeout: 30_000 });
  await expandCutLabSection(page, 'cut-lab-section-packages');

  await expect(page.locator('[data-cut-lab-package-id]').filter({ hasText: 'Fast mana' })).toBeVisible({ timeout: 30_000 });
  await expect(page.locator('[data-cut-lab-package-id]').filter({ hasText: 'Fast mana' }).locator('input[data-cut-lab-package-toggle]')).toBeChecked();
  await expect(page.locator('tr[data-cut-lab-card="Plains"] input[data-cut-lab-lock-card]')).toBeChecked();
  await expect(page.locator('tr[data-cut-lab-card="Island"] input[data-cut-lab-lock-card]')).toBeChecked();
  await expect(page.locator('tr[data-cut-lab-card="Zur the Enchanter"] .cutlab-lock-badge--commander')).toContainText('Commander · Always locked');
  await expect(page.locator('tr[data-cut-lab-card="Zur the Enchanter"] input[data-cut-lab-lock-card]')).toBeChecked();
  await expect(page.locator('tr[data-cut-lab-card="Zur the Enchanter"] input[data-cut-lab-lock-card]')).toBeDisabled();
  await expect(page.locator('[data-cut-lab-lock-count]')).toHaveText(/^\d+ cards in pool · \d+ locked$/);
  await expect(page.getByText('No banned cards found')).toBeVisible();
});

test('restores a cut through the shared form with JavaScript disabled', async ({ browser }) => {
  const context = await browser.newContext({
    javaScriptEnabled: false,
    httpCredentials: {
      username: process.env.FEEDBACK_ADMIN_USER ?? 'admin',
      password: process.env.FEEDBACK_ADMIN_PASSWORD ?? 'changeme-local',
      send: 'always',
    },
  });

  try {
    const page = await context.newPage();
    await importPool(page, oversizedPool, { scriptsDisabled: true, landing: 'none' });
    await expandCutLabSection(page, 'cut-lab-section-cut-rounds', false);
    await waitForDecide(page, () => page.getByRole('button', { name: /^Accept cut/ }).click(), { navigation: true });
    await expandCutLabSection(page, 'cut-lab-section-cuts-made', false);

    const restore = page.locator('button[form="cut-lab-restore-form"]');
    await expect(restore).toBeVisible();
    const cardName = await restore.getAttribute('value');
    expect(cardName).toBeTruthy();

    const response = await waitForDecide(page, () => restore.click(), { navigation: true });
    const posted = new URLSearchParams(response.request().postData() ?? '');
    expect(posted.get('CardName')).toBe(cardName);
    expect(posted.get('Decision')).toBe('restore');
    expect(posted.get('CutLabStateJson')).toBeTruthy();
    await expect(page.locator('.cutlab-cuts-made__row')).toHaveCount(0);
  } finally {
    await context.close();
  }
});

test('captures imported Cut Lab screenshots across themes and viewports', async ({ page }) => {
  for (const viewport of viewports) {
    await page.setViewportSize({ width: viewport.width, height: viewport.height });

    for (const theme of themes) {
      await page.context().clearCookies();
      await page.context().addCookies([{ name: 'deckflow-theme', value: theme.cookie, url: baseUrl }]);
      await importPoolToLandsGroup(page, oversizedPool);

      const screenshotPath = join(
        screenshotDir,
        `cut-lab-${theme.name}-${viewport.name}-${test.info().project.name}.png`,
      );
      await page.screenshot({ path: screenshotPath, fullPage: true });
    }
  }
});

test('with tool.cut-lab.enabled OFF, /cut-lab returns 404 and the Home tile is absent', async ({ page }) => {
  await setToolEnabled(page, 'Cut Lab', false);

  const response = await page.goto('/cut-lab');
  expect(response?.status(), '/cut-lab should be 404 with flag OFF').toBe(404);

  await page.goto('/');
  await expect(page.locator('.hub-card[href$="/cut-lab"]')).toHaveCount(0);
});

test('results toolbar Start over clears the Cut Lab form cache', async ({ page }) => {
  await importPool(page, oversizedPool, { landing: 'none' });

  await expect(page.locator('details.cutlab-intake')).toHaveJSProperty('open', false);
  await page.locator('.deck-history-results .toolbar')
    .getByRole('button', { name: 'Start over', exact: true })
    .click();

  await expect(page).toHaveURL('/cut-lab');
  await expect(page.getByRole('heading', { name: 'No pool imported yet' })).toBeVisible();
  expect(await page.evaluate(() => window.sessionStorage.getItem('decksync-form-state-cut-lab'))).toBeNull();
  await expect(page.locator('#cut-lab-deck-text')).toHaveValue('');
});
