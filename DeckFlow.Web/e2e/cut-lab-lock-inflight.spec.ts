import { type Locator, type Page, type Route } from '@playwright/test';
import { expect, test } from './support/admin-fixtures';
import { expandCutLabSection, expandMobileCollapsibles } from './support/cut-lab-mobile-collapse';
import { importPool } from './support/cut-lab-import';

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

const getMainStateInput = (page: Page): Locator =>
  page.locator('form[data-cache-key="cut-lab"] input[name="CutLabStateJson"]');

const getPlainsLock = (page: Page): Locator =>
  page.locator('tr[data-cut-lab-card="Plains"] input[data-cut-lab-lock-card]');

const isPlainsLockedInState = async (page: Page): Promise<boolean> => {
  const state = JSON.parse(await getMainStateInput(page).inputValue()) as {
    pool?: Array<{ name: string; isLocked?: boolean }>;
  };
  return state.pool?.find((card) => card.name === 'Plains')?.isLocked === true;
};

test('lock toggle during an in-flight what-if preview reverts and does not refresh', async ({ page }) => {
  await importPool(page, oversizedPool, { commander: 'Zur the Enchanter' });
  await expandCutLabSection(page, 'cut-lab-section-cut-rounds');
  await expect(page.locator('.cutlab-proposal')).toBeVisible();
  await expandMobileCollapsibles(page);

  // A what-if needs a card in the cut pile to restore.
  const proposalHeading = await page.locator('.cutlab-proposal__heading').textContent();
  const cutPileCard = proposalHeading?.replace(/^Proposed cut:\s*/, '').trim() ?? '';
  await page.locator('.cutlab-proposal .cutlab-decision-btn--accept').click();
  await expect(page.locator('[data-cut-lab-sticky-accepted]')).toContainText('1 cut so far', { timeout: 30_000 });

  const refreshRequests: string[] = [];
  page.on('request', (request) => {
    if (request.method() === 'POST' && request.url().includes('/api/cut-lab/refresh')) {
      refreshRequests.push(request.url());
    }
  });

  // Why: hold the preview POST open so the lock toggle lands while whatifSubmitInFlight is true.
  let releaseWhatif: (() => Promise<void>) | null = null;
  const whatifHeld = new Promise<void>((resolve) => {
    void page.route('**/api/cut-lab/whatif', async (route: Route) => {
      releaseWhatif = () => route.continue();
      resolve();
    });
  });

  await page.getByRole('tab', { name: 'Check goals' }).click();
  const cardOutOptions = await page.locator('select[data-cut-lab-whatif-card-out] option').evaluateAll((options) =>
    options.map((option) => (option as HTMLOptionElement).value));
  const cardOut = cardOutOptions.find((value) => value !== '' && value !== cutPileCard && value !== 'Plains');
  expect(cardOut, 'expected an eligible what-if card-out option').toBeTruthy();
  await page.locator('select[data-cut-lab-whatif-card-out]').selectOption(cardOut!);
  await page.locator('select[data-cut-lab-whatif-card-in]').selectOption(cutPileCard);
  await page.locator('[data-cut-lab-whatif-preview-submit]').click();
  await whatifHeld;

  const stateDuringFlight = await getMainStateInput(page).inputValue();
  await expandCutLabSection(page, 'cut-lab-section-lock-pool');
  const plainsLock = getPlainsLock(page);
  await expect(plainsLock).not.toBeChecked();
  await plainsLock.click();

  await expect(plainsLock).not.toBeChecked();
  await expect(getMainStateInput(page)).toHaveValue(stateDuringFlight);
  expect(refreshRequests).toEqual([]);

  await releaseWhatif!();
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
