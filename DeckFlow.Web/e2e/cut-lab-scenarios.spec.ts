import { type Locator, type Page } from '@playwright/test';
import { expect, test } from './support/admin-fixtures';
import { expandCutLabSection, expandMobileCollapsibles } from './support/cut-lab-mobile-collapse';
import { openIntake } from './support/cut-lab-details';
import { waitForDecide } from './support/cut-lab-decide';
import { fillImportPool, importPool, submitImportPool } from './support/cut-lab-import';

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

const waitForCutRounds = async (page: Page): Promise<void> => {
  await expandCutLabSection(page, 'cut-lab-section-cut-rounds');
  await expect(page.getByRole('heading', { name: 'Cut rounds' })).toBeVisible();
  await expect(page.locator('.cutlab-round-banner')).toBeVisible();
  await expect(page.locator('.cutlab-round-banner > p')).toHaveText(/.+/);
  await expect(page.locator('.cutlab-proposal')).toBeVisible();
};

const acceptCurrentProposal = async (page: Page): Promise<string> => {
  const proposalHeading = await page.locator('.cutlab-proposal__heading').textContent();
  const cardName = proposalHeading?.replace(/^Proposed cut:\s*/, '').trim() ?? '';
  await waitForDecide(page, () => page.locator('.cutlab-proposal .cutlab-decision-btn--accept').click());
  return cardName;
};

const getMainStateInput = (page: Page): Locator =>
  page.locator('form[data-cache-key="cut-lab"] input[name="CutLabStateJson"]');

const getScenarioRow = (page: Page, scenarioName: string): Locator =>
  page.locator('.cutlab-scenarios__item').filter({
    has: page.locator('strong.cutlab-scenarios__name', { hasText: scenarioName }),
  });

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
    // Best-effort cleanup only; the test body performs the real assertions.
  }
};

const clearCutLabSessionCache = async (page: Page): Promise<void> => {
  await page.evaluate(() => {
    window.sessionStorage.removeItem('decksync-form-state-cut-lab');
    window.sessionStorage.removeItem('decksync-form-state-cut-lab:savedAt');
    window.sessionStorage.removeItem('deckflow.last-deck');
  });
};

test.afterEach(async ({ page }) => {
  await clearScenarioStorage(page);
});

const readDecisions = async (page: Page): Promise<unknown[]> =>
  JSON.parse(await getMainStateInput(page).inputValue()).decisions;

const expectNextUnlockedProposal = async (proposal: Locator, lockedCard: string): Promise<void> => {
  await expect(proposal).not.toHaveAttribute('data-cut-lab-card', lockedCard);
  await expect(proposal).toHaveAttribute('data-cut-lab-card', /.+/);
  for (const decision of ['accept', 'reject', 'defer']) {
    const button = proposal.locator(`.cutlab-decision-btn--${decision}`);
    await expect(button).toBeVisible();
    await expect(button).toBeEnabled();
  }
};

test('locking the current proposal via its pool row advances without recording a decision', async ({ page }) => {
  await importPool(page, oversizedPool, { commander: 'Zur the Enchanter' });
  await waitForCutRounds(page);

  const proposal = page.locator('.cutlab-proposal');
  const proposedCard = await proposal.getAttribute('data-cut-lab-card') ?? '';
  expect(proposedCard).not.toBe('');
  const decisionsBeforeLock = await readDecisions(page);
  const row = page.locator(`tr[data-cut-lab-card=${JSON.stringify(proposedCard)}]`);

  await expandCutLabSection(page, 'cut-lab-section-lock-pool');
  await row.locator('input[data-cut-lab-lock-card]').check();
  await expandCutLabSection(page, 'cut-lab-section-cut-rounds');

  await expectNextUnlockedProposal(proposal, proposedCard);
  expect(await readDecisions(page)).toEqual(decisionsBeforeLock);
});

test('locking the current proposal via the card dialog advances without recording a decision', async ({ page }) => {
  await importPool(page, oversizedPool, { commander: 'Zur the Enchanter' });
  await waitForCutRounds(page);

  const proposal = page.locator('.cutlab-proposal');
  const proposedCard = await proposal.getAttribute('data-cut-lab-card') ?? '';
  expect(proposedCard).not.toBe('');
  const decisionsBeforeLock = await readDecisions(page);
  await proposal.locator('[data-cutlab-card-open]').click();
  await page.locator('[data-cutlab-modal-lock]').click();
  await page.locator('[data-cutlab-modal-close]').click();

  await expectNextUnlockedProposal(proposal, proposedCard);
  expect(await readDecisions(page)).toEqual(decisionsBeforeLock);
});

for (const { decision, section, undoAction } of [
  { decision: 'reject', section: 'kept', undoAction: 'keep' },
  { decision: 'defer', section: 'deferred', undoAction: 'defer' },
]) {
  test(`${decision} adds the proposal to ${section} and Undo removes it without recording a decision`, async ({ page }) => {
    await importPool(page, oversizedPool, { commander: 'Zur the Enchanter' });
    await waitForCutRounds(page);

    const proposal = page.locator('.cutlab-proposal');
    const proposedCard = await proposal.getAttribute('data-cut-lab-card') ?? '';
    expect(proposedCard).not.toBe('');
    const decisionsBefore = await readDecisions(page);

    await waitForDecide(page, () => proposal.locator(`.cutlab-decision-btn--${decision}`).click());
    const sectionId = `cut-lab-section-${section}`;
    const row = page.locator(`#${sectionId} .cutlab-cuts-made__row`).filter({ hasText: proposedCard });
    await expect(row).toHaveCount(1);
    await expandCutLabSection(page, sectionId);
    await expect(row).toBeVisible();
    expect(await readDecisions(page)).toHaveLength(decisionsBefore.length + 1);

    await waitForDecide(page, () => row.getByRole('button', { name: `Undo ${undoAction} for ${proposedCard}`, exact: true }).click());
    await expect(row).toHaveCount(0);
    expect(await readDecisions(page)).toEqual(decisionsBefore);
  });
}

test('saves a named scenario, then restores the saved session after a fresh import', async ({ page }) => {
  const savedBracket = '4';
  const freshBracket = '1';
  const scenarioName = 'Locked tutor line';

  await importPool(page, oversizedPool, { bracket: savedBracket, commander: 'Zur the Enchanter' });
  const initialProposal = (await page.locator('.cutlab-proposal__heading').textContent())?.replace(/^Proposed cut:\s*/, '').trim();
  const lockedCard = initialProposal === 'Rhystic Study' ? 'Counterspell' : 'Rhystic Study';
  await page.locator(`tr[data-cut-lab-card="${lockedCard}"] input[data-cut-lab-lock-card]`).check();
  await waitForCutRounds(page);
  await expect(page.locator('.cutlab-proposal__heading')).not.toContainText(lockedCard);
  const acceptedCard = await acceptCurrentProposal(page);
  await expandCutLabSection(page, 'cut-lab-section-goals');
  await page.locator('input[data-cut-lab-goal="commander"]').fill('5');
  await expandMobileCollapsibles(page);

  await expect(page.locator('[data-cut-lab-sticky-accepted]')).toContainText('1 cut so far');
  await expect(page.locator('.cutlab-cuts-made__row')).toContainText(acceptedCard);

  await page.locator('input[data-cut-lab-scenario-name]').fill(scenarioName);
  await page.locator('[data-cut-lab-scenario-save]').click();

  await expect(page.locator('[data-cut-lab-scenario-status]')).toHaveText('Scenario saved.');
  await expect(getScenarioRow(page, scenarioName)).toBeVisible();
  await expect(getMainStateInput(page)).toHaveValue(new RegExp(`"cardName":"${acceptedCard.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')}"`));
  await expect(getMainStateInput(page)).toHaveValue(new RegExp(`"name":"${lockedCard}".*"isLocked":true`));
  await expect(getMainStateInput(page)).toHaveValue(/"goals":\{"commanderByTurn":5/);

  await openIntake(page);
  await page.locator('[data-clear-cache]').click();
  await expect(page.getByRole('heading', { name: 'No pool imported yet' })).toBeVisible({ timeout: 30_000 });
  await clearCutLabSessionCache(page);
  await page.evaluate(() => {
    const stateInput = document.querySelector<HTMLInputElement>('form[data-cache-key="cut-lab"] input[name="CutLabStateJson"]');
    if (stateInput) {
      stateInput.value = '';
    }
  });
  await fillImportPool(page, oversizedPool, { bracket: freshBracket });
  await submitImportPool(page);
  await waitForCutRounds(page);
  await expandMobileCollapsibles(page);

  await expect(page.locator('[data-cut-lab-sticky-accepted]')).toContainText('0 cuts so far');
  await expect(page.locator('.cutlab-cuts-made__row')).toHaveCount(0);
  await expect(page.locator(`tr[data-cut-lab-card="${lockedCard}"] input[data-cut-lab-lock-card]`)).not.toBeChecked();
  await expect(page.locator('input[data-cut-lab-goal="commander"]')).toHaveValue('3');
  await expect(page.locator(`input[name="Bracket"][value="${freshBracket}"]`)).toBeChecked();

  await Promise.all([
    page.waitForNavigation(),
    getScenarioRow(page, scenarioName).getByRole('button', { name: 'Load' }).click(),
  ]);

  await expandCutLabSection(page, 'cut-lab-section-lock-pool');
  await expect(page.getByRole('heading', { name: 'Lock your pool' })).toBeVisible({ timeout: 30_000 });
  await expandMobileCollapsibles(page);
  await expect(page.locator(`input[name="Bracket"][value="${savedBracket}"]`)).toBeChecked();
  await expect(page.locator('input[data-cut-lab-goal="commander"]')).toHaveValue('5');
  await expect(page.locator(`tr[data-cut-lab-card="${lockedCard}"] input[data-cut-lab-lock-card]`)).toBeChecked();
  await expect(page.locator('[data-cut-lab-sticky-accepted]')).toContainText('1 cut so far');
  await expect(page.locator('.cutlab-cuts-made__row').filter({ hasText: acceptedCard })).toContainText(acceptedCard);
  expect((await page.locator('select[data-cut-lab-whatif-card-in] option').allTextContents()).map(text => text.trim())).toContain(acceptedCard);
  await expect(getScenarioRow(page, scenarioName)).toBeVisible();
});

test('blocks the 21st saved scenario with the documented cap message', async ({ page }) => {
  await importPool(page, oversizedPool, { commander: 'Zur the Enchanter' });
  await waitForCutRounds(page);
  await expandMobileCollapsibles(page);

  const stateJson = await getMainStateInput(page).inputValue();
  await page.evaluate((savedState) => {
    const index = Array.from({ length: 20 }, (_, slot) => ({
      id: `seed-${slot + 1}`,
      name: `Seed ${slot + 1}`,
      savedAt: new Date(Date.UTC(2026, 6, 20, 12, slot, 0)).toISOString(),
    }));

    window.localStorage.setItem('deckflow.cutlab.scenario-index', JSON.stringify(index));
    for (const entry of index) {
      window.localStorage.setItem(`deckflow.cutlab.scenario.${entry.id}`, savedState);
    }
  }, stateJson);

  await page.locator('input[data-cut-lab-scenario-name]').fill('Overflow slot');
  await page.locator('[data-cut-lab-scenario-save]').click();

  await expect(page.locator('[data-cut-lab-scenario-status]')).toHaveText('Delete a scenario first (max 20).');
});
