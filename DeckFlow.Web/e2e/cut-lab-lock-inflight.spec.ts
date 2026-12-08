import { type Locator, type Page, type Route } from '@playwright/test';
import { expect, test } from './support/admin-fixtures';
import { expandCutLabSection, expandMobileCollapsibles } from './support/cut-lab-mobile-collapse';
import { importPool } from './support/cut-lab-import';
import { oversizedPool, getMainStateInput, acceptCurrentProposal, chooseCardOut } from './support/cut-lab-whatif';

test.use({ enabledTools: ['Cut Lab'] });

const getPlainsLock = (page: Page): Locator =>
  page.locator('tr[data-cut-lab-card="Plains"] input[data-cut-lab-lock-card]');

const isPlainsLockedInState = async (page: Page): Promise<boolean> => {
  const state = JSON.parse(await getMainStateInput(page).inputValue()) as {
    pool?: Array<{ name: string; isLocked?: boolean }>;
  };
  return state.pool?.find((card) => card.name === 'Plains')?.isLocked === true;
};

test('lock controls are disabled during an in-flight what-if preview', async ({ page }) => {
  await importPool(page, oversizedPool, { commander: 'Zur the Enchanter' });
  await expandCutLabSection(page, 'cut-lab-section-cut-rounds');
  await expect(page.locator('.cutlab-proposal')).toBeVisible();
  await expandMobileCollapsibles(page);

  // A what-if needs a card in the cut pile to restore.
  const cutPileCard = await acceptCurrentProposal(page);
  await expect(page.locator('[data-cut-lab-sticky-accepted]')).toContainText('1 cut so far', { timeout: 30_000 });

  const refreshRequests: string[] = [];
  page.on('request', (request) => {
    if (request.method() === 'POST' && request.url().includes('/api/cut-lab/refresh')) {
      refreshRequests.push(request.url());
    }
  });

  // Why: hold the preview POST open to verify the lock control stays disabled.
  let releaseWhatif!: () => Promise<void>;
  const whatifHeld = new Promise<void>((resolve) => {
    void page.route('**/api/cut-lab/whatif', async (route: Route) => {
      releaseWhatif = () => route.continue();
      resolve();
    });
  });

  await page.getByRole('tab', { name: 'Check goals' }).click();
  const cardOut = await chooseCardOut(page, new Set([cutPileCard, 'Plains']));
  await page.locator('select[data-cut-lab-whatif-card-out]').selectOption(cardOut);
  await page.locator('select[data-cut-lab-whatif-card-in]').selectOption(cutPileCard);
  await page.locator('[data-cut-lab-whatif-preview-submit]').click();
  await whatifHeld;

  const stateDuringFlight = await getMainStateInput(page).inputValue();
  await expandCutLabSection(page, 'cut-lab-section-lock-pool');
  const plainsLock = getPlainsLock(page);
  await expect(plainsLock).not.toBeChecked();
  await expect(plainsLock).toBeDisabled();
  await expect(getMainStateInput(page)).toHaveValue(stateDuringFlight);
  expect(refreshRequests).toEqual([]);

  await releaseWhatif();
  await expect(plainsLock).toBeEnabled();
  await page.unroute('**/api/cut-lab/whatif');
  await page.getByRole('tab', { name: 'Check goals' }).click();
  await expect(page.locator('[data-cut-lab-whatif-delta-body] tr').first()).toBeVisible({ timeout: 30_000 });
  expect(await isPlainsLockedInState(page)).toBe(false);

  // Guard releases once the mutation settles: the same toggle now locks normally.
  await expandCutLabSection(page, 'cut-lab-section-lock-pool');
  await plainsLock.check();
  await expect(plainsLock).toBeChecked();
  await expect.poll(() => isPlainsLockedInState(page)).toBe(true);
});

test('lock refresh failure reverts the lock and shows an error', async ({ page }) => {
  await importPool(page, oversizedPool, { commander: 'Zur the Enchanter' });
  await expandCutLabSection(page, 'cut-lab-section-cut-rounds');
  await expect(page.locator('.cutlab-proposal')).toBeVisible();
  await expandMobileCollapsibles(page);

  const proposal = page.locator('.cutlab-proposal');
  const cardName = await proposal.getAttribute('data-cut-lab-card');
  await expandCutLabSection(page, 'cut-lab-section-lock-pool');
  const lock = page.locator(`tr[data-cut-lab-card="${cardName}"] input[data-cut-lab-lock-card]`);
  await expect(lock).not.toBeChecked();
  const stateBeforeLock = await getMainStateInput(page).inputValue();

  await page.route('**/api/cut-lab/refresh', route => route.fulfill({ status: 500 }));
  await lock.click();
  await expect(lock).not.toBeChecked();
  await expect(page.getByRole('alert')).toHaveText("Couldn't apply lock — try again.");
  await expect(getMainStateInput(page)).toHaveValue(stateBeforeLock);
});
