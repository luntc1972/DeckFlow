import { expect, test, type Page } from '@playwright/test';
import { acquireAdminLockForTest, releaseAdminLockForTest } from './support/admin-lock';
import { openDisclosure } from './support/disclosure';

// This spec never submits run or schedule forms because a harvest would reach archidekt.com; @resume needs the gate's isolated, seeded data dir.
type LockHandle = Awaited<ReturnType<typeof acquireAdminLockForTest>>;

let heldLock: LockHandle | null = null;
const rateLimitedMode = process.env.DECKFLOW_E2E_RATE_LIMITED;

test.describe.configure({ mode: 'serial' });

test.beforeEach(async ({ page }) => {
  heldLock = await acquireAdminLockForTest(page);
});

test.afterEach(async () => {
  await releaseAdminLockForTest(heldLock);
  heldLock = null;
});

async function expectRateLimitedBanner(page: Page): Promise<void> {
  const banner = page.locator('#harvest-rate-limited-banner');
  if (rateLimitedMode === '1') {
    await expect(banner).toBeVisible();
    await expect(banner).toHaveClass(/admin-banner--warning/);
    await expect(banner).toHaveAttribute('role', 'alert');
    await expect(banner).toContainText('UTC');
    await expect(banner.locator('form[action$="/resume-schedules" i] button[type="submit"]')).toBeVisible();
  } else if (rateLimitedMode === '0') {
    await expect(banner).toHaveCount(0);
  }
}

async function optionValues(page: Page, selector: string): Promise<string[]> {
  return page.locator(selector).evaluateAll((options) =>
    options.map((option) => (option as HTMLOptionElement).value),
  );
}

test('admin harvest controls render update, schedule and rate cards', async ({ page }) => {
  const response = await page.goto('/Admin/Harvest');
  expect(response?.ok()).toBeTruthy();
  expect(await optionValues(page, '#runKind option')).toEqual(['bulk', 'update']);
  await expect(page.locator('#harvest-bulk-schedule')).toBeVisible();
  await expect(page.locator('#harvest-update-schedule')).toBeVisible();
  expect(await optionValues(page, '#harvest-update-schedule #updateIntervalMinutes option')).toEqual(['', '15', '30', '60', '120']);
  expect(await optionValues(page, '#ratePerMinute option')).toEqual(['5', '10', '20']);
  await expect(page.locator('#ratePerMinute')).toHaveValue(/^(5|10|20)$/);
  await expectRateLimitedBanner(page);

  expect(await page.evaluate(() => document.documentElement.scrollWidth <= document.documentElement.clientWidth + 1)).toBeTruthy();
  const banner = page.locator('#harvest-rate-limited-banner');
  if (await banner.count()) {
    const box = await banner.boundingBox();
    expect(box).not.toBeNull();
    expect(box!.x + box!.width).toBeLessThanOrEqual(await page.evaluate(() => window.innerWidth) + 1);
  }
});

test.describe('admin harvest responsive layout', () => {
  test.beforeEach(({}, testInfo) => {
    test.skip(testInfo.project.name !== 'chromium-desktop', 'Layout tests set their own viewport');
  });

  test('admin harvest desktop Overview shows live status with rate and "Totals and skipped decks" closed', async ({ page }) => {
    await page.setViewportSize({ width: 1280, height: 900 });
    await page.goto('/Admin/Harvest');

    await expect(page.locator('#harvest-rate-card')).toHaveJSProperty('open', false);
    await expect(page.locator('#harvest-totals')).toHaveJSProperty('open', false);
    await expect(page.locator('#harvest-status-live')).toBeVisible();
    await expect(page.locator('#harvest-maintenance-status')).toBeVisible();
  });

  test('admin harvest desktop action cards and schedule controls each fit on one row', async ({ page }) => {
    await page.setViewportSize({ width: 1280, height: 900 });
    await page.goto('/Admin/Harvest');

    const cardTops = await page.locator('.admin-harvest__actions > .admin-card:visible').evaluateAll((cards) =>
      cards.map((card) => card.getBoundingClientRect().top),
    );
    expect(cardTops).toEqual([cardTops[0], cardTops[0], cardTops[0]]);

    for (const id of ['harvest-bulk-schedule', 'harvest-update-schedule']) {
      const controls = page.locator(`#${id} .admin-harvest__schedule-controls`).locator('select:visible, button:visible');
      const bottoms = await controls.evaluateAll((elements) =>
        elements.map((element) => element.getBoundingClientRect().bottom),
      );
      expect(bottoms, id).toEqual([bottoms[0], bottoms[0], bottoms[0]]);
    }
  });

  test('admin harvest tablet last action card fills the second row', async ({ page }) => {
    await page.setViewportSize({ width: 1024, height: 900 });
    await page.goto('/Admin/Harvest');

    const actions = page.locator('#harvest-panel-overview .admin-harvest__actions > .admin-card:visible');
    await expect(actions).toHaveCount(3);

    const [first, second, third] = await actions.evaluateAll((cards) => cards.map((card) => {
      const { top, bottom, right } = card.getBoundingClientRect();
      return { top, bottom, right };
    }));
    expect(first.top).toBe(second.top);
    expect(third.top).toBeGreaterThanOrEqual(second.bottom);
    expect(Math.abs(third.right - second.right)).toBeLessThanOrEqual(1);
  });

  test('admin harvest desktop options fill every row in all 32 disclosure states', async ({ page }) => {
    await page.setViewportSize({ width: 1280, height: 900 });
    await page.goto('/Admin/Harvest');

    const disclosures = page.locator('#harvest-panel-overview .admin-harvest__options > details');
    await expect(disclosures).toHaveCount(5);
    for (let mask = 0; mask < 32; mask++) {
      const { cards, contentLeft, contentRight, columnGap, rowGap, hasHorizontalScroll } = await disclosures.evaluateAll(
        (elements: HTMLDetailsElement[], state) => {
          elements.forEach((element, index) => { element.open = Boolean(state & (1 << index)); });

          const container = elements[0].parentElement!;
          const bounds = container.getBoundingClientRect();
          const style = getComputedStyle(container);
          const cards = elements.map((element, index) => {
            const { left, right, top, bottom, width } = element.getBoundingClientRect();
            const summary = element.querySelector('summary')!;
            const title = document.createRange();
            title.selectNodeContents(summary.querySelector('.admin-card__title') ?? summary.firstChild!);
            const { left: summaryLeft, height: summaryHeight } = summary.getBoundingClientRect();
            const titleInset = title.getBoundingClientRect().left - summaryLeft;
            return { number: index + 1, open: element.open, left, right, top, bottom, width, summaryHeight, titleInset };
          });
          const { scrollWidth, clientWidth } = document.documentElement;
          return {
            cards,
            contentLeft: bounds.left + parseFloat(style.borderLeftWidth) + parseFloat(style.paddingLeft),
            contentRight: bounds.right - parseFloat(style.borderRightWidth) - parseFloat(style.paddingRight),
            columnGap: parseFloat(style.columnGap),
            rowGap: parseFloat(style.rowGap),
            hasHorizontalScroll: scrollWidth > clientWidth,
          };
        },
        mask,
      );
      const combination = cards.map((card) => card.open ? 'open' : 'closed').join(', ');
      expect(hasHorizontalScroll, `Horizontal scroll. Disclosures 1–5: ${combination}`).toBe(false);
      const titleInsets = cards.map((card) => card.titleInset);
      expect(Math.max(...titleInsets) - Math.min(...titleInsets), `Summary title inset spread. Disclosures 1–5: ${combination}`).toBeLessThanOrEqual(1);
      const rows = new Map<number, typeof cards>();
      for (const card of cards) {
        expect(card.titleInset, `Title inset for disclosure ${card.number}. Disclosures 1–5: ${combination}`).toBeLessThanOrEqual(40);
        expect(card.summaryHeight, `Summary height for disclosure ${card.number}. Disclosures 1–5: ${combination}`).toBeGreaterThanOrEqual(44);
        const row = rows.get(card.top) ?? [];
        row.push(card);
        rows.set(card.top, row);
      }

      let previousBottom: number | undefined;
      for (const [top, row] of rows) {
        const context = `Disclosures 1–5: ${combination}. Row: ${row.map((card) => card.number).join(', ')}`;
        expect(row.length, context).toBeLessThanOrEqual(2);
        if (row.length === 2) expect(Math.abs(row[0].width - row[1].width), context).toBeLessThanOrEqual(1);
        if (row.some((card) => card.open)) expect(row, context).toHaveLength(1);
        if (row.length === 1 && !row[0].open) expect(cards[row[0].number]?.open ?? true, context).toBe(true);
        if (previousBottom !== undefined) expect(Math.abs(top - previousBottom - rowGap), context).toBeLessThanOrEqual(1);
        for (const [index, card] of row.entries()) {
          const expectedLeft = index === 0 ? contentLeft : row[index - 1].right + columnGap;
          expect(Math.abs(card.left - expectedLeft), context).toBeLessThanOrEqual(1);
        }
        expect(Math.abs(row[row.length - 1].right - contentRight), context).toBeLessThanOrEqual(1);
        previousBottom = Math.max(...row.map((card) => card.bottom));
      }
      if (mask === 0) {
        expect([...rows.values()].map((row) => row.map((card) => card.number)), combination).toEqual([[1, 2], [3, 4], [5]]);
      }
    }
  });

  test('admin harvest desktop Run Log heading starts above 900px without the rate-limited banner', async ({ page }) => {
    await page.setViewportSize({ width: 1280, height: 900 });
    await page.goto('/Admin/Harvest');
    test.skip(await page.locator('#harvest-rate-limited-banner').count() > 0, 'The rate-limited banner adds height above the Run Log.');

    const heading = page.getByRole('heading', { name: 'Run Log', exact: true });
    await expect(heading).toBeVisible();
    expect((await heading.boundingBox())!.y).toBeLessThan(900);
  });

  test('admin harvest mobile Overview stacks cards with no sideways scroll and 44px touch targets', async ({ page }) => {
    await page.setViewportSize({ width: 390, height: 844 });
    await page.goto('/Admin/Harvest');

    const overview = page.locator('#harvest-panel-overview');
    const disclosures = overview.locator('.admin-harvest__options > details');
    const actions = overview.locator('.admin-harvest__actions > .admin-card');
    await expect(disclosures).toHaveCount(5);
    await expect(actions).toHaveCount(3);

    for (const open of [false, true]) {
      await overview.locator('details').evaluateAll((elements: HTMLDetailsElement[], open) => {
        for (const element of elements) element.open = open;
      }, open);

      for (const cards of [actions, disclosures]) {
        const bounds = await cards.evaluateAll((elements) => elements.map((element) => {
          const { left, top, bottom } = element.getBoundingClientRect();
          return { left, top, bottom };
        }));
        for (const [index, card] of bounds.entries()) {
          expect(card.left).toBe(bounds[0].left);
          if (index > 0) expect(card.top).toBeGreaterThanOrEqual(bounds[index - 1].bottom);
        }
      }

      expect(await page.evaluate(() => document.documentElement.scrollWidth <= document.documentElement.clientWidth)).toBeTruthy();
      const targets = await overview.locator(
        'summary:visible, button:visible, select:visible, input:not([type="checkbox"], [type="radio"], [type="hidden"]):visible',
      ).evaluateAll((elements) => elements.map((element) => ({
        label: element.id || element.getAttribute('name') || element.textContent?.trim() || element.tagName,
        height: element.getBoundingClientRect().height,
      })));
      for (const { label, height } of targets) expect(height, label).toBeGreaterThanOrEqual(44);
    }
  });
});

test('admin harvest rate card saves an allow-listed rate', async ({ page }) => {
  const response = await page.goto('/Admin/Harvest');
  expect(response?.ok()).toBeTruthy();
  const rate = page.locator('#ratePerMinute');
  const original = await rate.inputValue();
  const selected = ['10', '5', '20'].find((candidate) => candidate !== original);
  expect(selected).toBeDefined();

  const saveRate = async (value: string): Promise<void> => {
    await openDisclosure(page, 'harvest-rate-card');
    await rate.selectOption(value);
    const [postResponse] = await Promise.all([
      page.waitForResponse((candidate) => candidate.request().method() === 'POST' && new URL(candidate.url()).pathname.toLowerCase() === '/admin/harvest/rate'),
      page.locator('#harvest-rate-card button[type="submit"]').click(),
    ]);
    expect(postResponse.status()).toBeLessThan(400);
  };

  try {
    await saveRate(selected!);
    await expect(page.locator('[data-harvest-action-banner]')).toHaveText(`Archidekt rate set to ${selected} requests per minute.`);
    await expect(page.locator('#harvest-rate-card')).toHaveJSProperty('open', true);
    await expect(rate).toHaveValue(selected!);
    if (rateLimitedMode === '1') {
      await expect(page.locator('#harvest-rate-limited-banner')).toBeVisible();
    }
  } finally {
    await saveRate(original);
  }
});

test('@resume admin harvest resume schedules clears the rate-limited banner', async ({ page }) => {
  test.skip(rateLimitedMode !== '1', 'The 06-12 gate seeds the isolated data directory with a rate-limited marker.');
  const response = await page.goto('/Admin/Harvest');
  expect(response?.ok()).toBeTruthy();
  await expect(page.locator('#harvest-rate-limited-banner')).toBeVisible();
  const [postResponse] = await Promise.all([
    page.waitForResponse((candidate) => candidate.request().method() === 'POST' && new URL(candidate.url()).pathname.toLowerCase() === '/admin/harvest/resume-schedules'),
    page.locator('#harvest-rate-limited-banner button[type="submit"]').click(),
  ]);
  expect(postResponse.status()).toBeLessThan(400);
  await expect(page.locator('[data-harvest-action-banner]')).toHaveText('Rate-limit pause cleared. Both schedules resumed.');
  await expect(page.locator('#harvest-rate-limited-banner')).toHaveCount(0);
});
