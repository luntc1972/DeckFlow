import { type Locator, type Page } from '@playwright/test';

export const oversizedPool = [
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

export const acceptCurrentProposal = async (page: Page): Promise<string> => {
  const proposalHeading = await page.locator('.cutlab-proposal__heading').textContent();
  const cardName = proposalHeading?.replace(/^Proposed cut:\s*/, '').trim() ?? '';
  await page.locator('.cutlab-proposal .cutlab-decision-btn--accept').click();
  return cardName;
};

export const getMainStateInput = (page: Page): Locator =>
  page.locator('form[data-cache-key="cut-lab"] input[name="CutLabStateJson"]');

export const getSelectOptions = async (page: Page, selector: string): Promise<string[]> =>
  page.locator(`${selector} option`).evaluateAll((options) =>
    options.map((option) => (option as HTMLOptionElement).value));

export const chooseCardOut = async (page: Page, excluded: ReadonlySet<string>): Promise<string> => {
  const options = await getSelectOptions(page, 'select[data-cut-lab-whatif-card-out]');
  const cardOut = options.find((value) => value !== '' && !excluded.has(value));
  if (!cardOut) {
    throw new Error('Expected at least one eligible what-if card-out option.');
  }

  return cardOut;
};
