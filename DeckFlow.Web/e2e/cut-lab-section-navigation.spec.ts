import { type Page } from '@playwright/test';
import { cutLabPool } from './fixtures/cut-lab-pool';
import { expect, test } from './support/admin-fixtures';
import { importPool } from './support/cut-lab-import';

const waitForSectionScroll = (page: Page): Promise<void> => page.evaluate(() => new Promise<void>(resolve => {
  let lastY = window.scrollY;
  let stableSince = performance.now();
  const check = (now: number): void => {
    if (window.scrollY !== lastY) {
      lastY = window.scrollY;
      stableSince = now;
    }
    if (now - stableSince >= 100) {
      resolve();
    } else {
      requestAnimationFrame(check);
    }
  };
  requestAnimationFrame(check);
}));

test.use({ enabledTools: ['Cut Lab'], reducedMotion: 'reduce' });

test('shows the initialized section rail only at desktop widths', async ({ page }, testInfo) => {
  await importPool(page, cutLabPool, { commander: 'Zur the Enchanter' });
  const rail = page.getByRole('navigation', { name: 'Sections', includeHidden: true });
  await expect(rail).toHaveCount(1);

  if (testInfo.project.name === 'chromium-mobile') {
    await expect(rail).toBeHidden();
    return;
  }

  await page.setViewportSize({ width: 1023, height: 600 });
  await expect(rail).toBeHidden();
  await page.setViewportSize({ width: 1024, height: 600 });
  await expect(rail).toBeVisible();

  const alwaysAvailable = rail.getByRole('list', { name: 'Always available' });
  await expect(alwaysAvailable.getByRole('button', { name: 'Scenarios' })).toHaveCount(1);
  await expect(alwaysAvailable.getByRole('button', { name: 'Constraints' })).toHaveCount(1);
  const checkGoals = page.getByRole('tab', { name: 'Check goals' });
  await checkGoals.click();
  await expect(rail.getByRole('button', { name: 'Scenarios' })).toHaveCount(1);
  await expect(rail.getByRole('list', { name: 'Check goals' }).getByRole('button', { name: 'Scenarios' })).toHaveCount(0);

  await page.getByRole('tab', { name: 'Cut', exact: true }).click();
  const tuneId = 'cut-lab-section-tune';
  await rail.getByRole('button', { name: 'Tune quantities' }).click();
  await expect(page.locator('#' + tuneId)).toBeFocused();
  await expect(page.locator('#' + tuneId + ' > summary')).toBeInViewport();
  await expect(page.locator('#cut-lab-reference')).toBeHidden();
});

const openPool = async (page: Page, width: number): Promise<void> => {
  await page.setViewportSize({ width, height: 900 });
  await importPool(page, cutLabPool, { landing: 'none' });
};

for (const [width, height] of [[640, 844], [620, 844], [600, 844], [480, 844], [390, 844], [360, 740], [320, 740]]) {
  test(`keeps Sections clear of back-to-top at ${width}x${height}`, async ({ page }) => {
    await page.setViewportSize({ width, height });
    await importPool(page, cutLabPool, { landing: 'none' });
    await page.evaluate(() => window.scrollTo({ top: document.documentElement.scrollHeight, behavior: 'instant' }));

    const sections = page.getByRole('button', { name: 'Sections', exact: true });
    const backToTop = page.locator('.back-to-top-button');
    await expect(sections).toBeVisible();
    await expect(backToTop).toBeVisible();
    await expect(backToTop).toHaveClass(/is-visible/);
    await expect(sections).toBeInViewport({ ratio: 1 });
    await expect(backToTop).toBeInViewport({ ratio: 1 });

    if (width === 390 || width === 640) {
      await expect.poll(() => backToTop.evaluate(button => {
        const { x, y, width, height } = button.getBoundingClientRect();
        const hit = document.elementFromPoint(x + width / 2, y + height / 2);
        return hit?.closest('.back-to-top-button') === button;
      }), { message: 'Back to top receives a hit at its center' }).toBe(true);
    }

    const sectionsBox = (await sections.boundingBox())!;
    const backToTopBox = (await backToTop.boundingBox())!;
    if (width === 620 || width === 640) {
      const tabs = page.locator('.cutlab-step-rail').getByRole('tab');
      const tabEdges = await tabs.evaluateAll(buttons => buttons.map(button => button.getBoundingClientRect().right));
      const rightmostControl = Math.max(sectionsBox.x + sectionsBox.width, ...tabEdges);
      const gap = backToTopBox.x - rightmostControl;
      expect(gap, 'Gap between the fixed step controls and back-to-top').toBeGreaterThanOrEqual(4);
    }

    const overlapWidth = Math.min(sectionsBox.x + sectionsBox.width, backToTopBox.x + backToTopBox.width)
      - Math.max(sectionsBox.x, backToTopBox.x);
    const overlapHeight = Math.min(sectionsBox.y + sectionsBox.height, backToTopBox.y + backToTopBox.height)
      - Math.max(sectionsBox.y, backToTopBox.y);
    expect(overlapWidth <= 0 || overlapHeight <= 0,
      `Sections ${JSON.stringify(sectionsBox)} intersects back-to-top ${JSON.stringify(backToTopBox)}`).toBe(true);
  });
}

for (const height of [900, 700]) {
  test(`leaves the Tune quantities heading uncovered after a Sections jump at 800×${height}`, async ({ page }) => {
    await page.setViewportSize({ width: 800, height });
    await importPool(page, cutLabPool, { landing: 'none' });
    await page.getByRole('tab', { name: 'Review pool' }).click();
    await page.getByRole('button', { name: 'Sections', exact: true }).click();
    const sheet = page.getByRole('dialog', { name: 'Sections' });
    await sheet.getByRole('button', { name: 'Tune quantities', exact: true }).click();
    await expect(sheet).toBeHidden();
    await waitForSectionScroll(page);

    const heading = page.locator('#cut-lab-section-tune > summary');
    await expect(heading).toBeInViewport({ ratio: 1 });
    for (const selector of ['.cutlab-proposal--pinned', '.cutlab-progress.cutlab-sticky-bar', '.cutlab-step-rail']) {
      const overlay = page.locator(selector);
      await expect(overlay).toBeVisible();
      await expect.poll(async () => {
        const [target, card] = await Promise.all([heading.boundingBox(), overlay.boundingBox()]);
        if (!target || !card) {
          throw new Error(`Expected bounding boxes for Tune quantities and ${selector}`);
        }

        return target.x < card.x + card.width && target.x + target.width > card.x
          && target.y < card.y + card.height && target.y + target.height > card.y;
      }, `Tune quantities heading does not intersect ${selector}`).toBe(false);
    }
  });
}

for (const width of [1440, 800, 390]) {
  for (const { step, label, section } of [
    { step: 'Cut', label: 'Tune quantities', section: 'tune' },
    { step: 'Plan and lock', label: 'Lock your pool', section: 'lock-pool' },
  ]) {
    test(`reaches ${label} from Review pool in two actions at ${width}px`, async ({ page }) => {
      await openPool(page, width);
      await page.getByRole('tab', { name: 'Review pool' }).click();

      if (width >= 1024) {
        await page.getByRole('tab', { name: step, exact: true }).click();
        await page.getByRole('navigation', { name: 'Sections' }).getByRole('button', { name: label, exact: true }).click();
      } else {
        const opener = page.getByRole('button', { name: 'Sections', exact: true });
        await expect(opener).toBeInViewport({ ratio: 1 });
        await opener.click();
        const sheet = page.getByRole('dialog', { name: 'Sections' });
        await sheet.getByRole('button', { name: label, exact: true }).click();
        await expect(sheet).toBeHidden();
      }

      const summary = page.locator(`#cut-lab-section-${section} > summary`);
      await expect(summary).toBeInViewport({ ratio: 1 });
      await expect.poll(() => summary.evaluate((header) => {
        const rect = header.getBoundingClientRect();
        const hit = document.elementFromPoint(rect.x + rect.width / 2, rect.y + rect.height / 2);
        return header.contains(hit);
      }), 'section summary centre receives pointer hits').toBe(true);
      await expect(page.locator(`#cut-lab-section-${section}`)).toBeFocused();
    });
  }
}

for (const width of [1440, 390]) {
  test(`Lock your pool closes Plan profile from the Plan landing position at ${width}px`, async ({ page }) => {
    await openPool(page, width);
    await page.getByRole('tab', { name: 'Plan and lock', exact: true }).click();
    await expect(page.getByRole('tab', { name: 'Plan and lock', exact: true })).toHaveAttribute('aria-selected', 'true');
    const profile = page.locator('#cut-lab-section-plan-panel');
    await expect(profile).toHaveJSProperty('open', true);

    if (width >= 1024) {
      await page.getByRole('navigation', { name: 'Sections' }).getByRole('button', { name: 'Lock your pool' }).click();
    } else {
      const opener = page.getByRole('button', { name: 'Sections', exact: true });
      await opener.focus();
      await page.keyboard.press('Enter');
      const sheet = page.getByRole('dialog', { name: 'Sections' });
      const initialEntry = sheet.getByRole('button', { name: 'Plan profile' });
      await expect(initialEntry).toBeFocused();
      const disabledExport = sheet.getByRole('button', { name: 'Export', exact: true });
      await expect(disabledExport).toBeDisabled();
      await disabledExport.click({ force: true });
      await expect(initialEntry).toBeFocused();
      await expect(profile).toHaveJSProperty('open', true);
      await page.keyboard.press('Escape');
      await expect(opener).toBeFocused();
      await page.keyboard.press('Enter');
      await page.keyboard.press('Tab');
      await expect(sheet.getByRole('button', { name: 'Lock your pool' })).toBeFocused();
      await page.keyboard.press('Enter');
      await expect(sheet).toBeHidden();
    }

    await expect(profile).toHaveJSProperty('open', false);
    await expect(page.locator('#cut-lab-section-lock-pool > summary')).toBeInViewport({ ratio: 1 });
  });
}

test('releases the section jump space once the natural scroll range can hold the viewport', async ({ page }) => {
  await page.emulateMedia({ reducedMotion: 'no-preference' });
  await page.setViewportSize({ width: 390, height: 844 });
  await importPool(page, cutLabPool, { landing: 'none' });
  // Keep the Goals landing near the document end regardless of the fixture's content.
  await page.addStyleTag({ content: `
    #cut-lab-step-panel-4 > :not(#cut-lab-section-goals),
    #cut-lab-section-goals > :not(summary),
    footer { display: none !important; }
  ` });
  const results = page.locator('.deck-history-results');
  await page.getByRole('button', { name: 'Sections', exact: true }).click();
  await page.getByRole('dialog', { name: 'Sections' }).getByRole('button', { name: 'Goals', exact: true }).click();

  const getSpace = () => results.evaluate(el => (el as HTMLElement).style.getPropertyValue('--cutlab-section-jump-space'));
  await expect.poll(getSpace).not.toBe('');
  await waitForSectionScroll(page);

  const retreatTo = await results.evaluate(element => {
    const spacer = Number.parseFloat((element as HTMLElement).style.getPropertyValue('--cutlab-section-jump-space'));
    const scroller = document.scrollingElement!;
    const top = Math.max(0, scroller.scrollHeight - scroller.clientHeight - spacer - 20);
    window.scrollTo({ top, behavior: 'instant' });
    return top;
  });
  await expect.poll(getSpace, { message: 'Temporary space is released after scrolling back into the natural range' }).toBe('');
  expect(await page.evaluate(() => window.scrollY)).toBeCloseTo(retreatTo, 0);
});

for (const [width, height] of [[1440, 900], [800, 900], [390, 844]]) {
  test(`aligns collapsed Sections headings at ${width}x${height}`, async ({ page }) => {
    await page.emulateMedia({ reducedMotion: 'no-preference' });
    await page.setViewportSize({ width, height });
    await importPool(page, cutLabPool, { landing: 'none' });

    for (const [label, id, step] of [
      ['Structural findings', 'structural', 1],
      ['Plan profile', 'plan-panel', 2],
      ['Packages', 'packages', 2],
      ['Tune quantities', 'tune', 3],
      ['Goals', 'goals', 4],
    ] as const) {
      if (width >= 1024) {
        await page.locator(`#cut-lab-step-tab-${step}`).click();
      }
      const target = page.locator(`#cut-lab-section-${id}`);
      await target.evaluate((details: HTMLDetailsElement) => { details.open = false; });
      const navigation = width >= 1024
        ? page.getByRole('navigation', { name: 'Sections' })
        : page.getByRole('dialog', { name: 'Sections' });
      if (width < 1024) {
        await page.getByRole('button', { name: 'Sections', exact: true }).click();
      }
      await navigation.getByRole('button', { name: label, exact: true }).click();
      await expect.soft(target, label).toHaveAttribute('open', '');
      await waitForSectionScroll(page);
      await expect.configure({ soft: true }).poll(() => target.evaluate(details => {
        const heading = details.querySelector('summary')!.getBoundingClientRect();
        const bars = [
          document.querySelector('.cutlab-step-rail'),
          details.closest('[role="tabpanel"]')?.querySelector('.cutlab-sticky-bar'),
        ];
        const pinnedBottoms = bars.flatMap(bar => {
          if (!bar) return [];
          const style = getComputedStyle(bar);
          const rect = bar.getBoundingClientRect();
          const pinned = style.position === 'sticky' && Math.abs(rect.top - parseFloat(style.top)) <= 1;
          return pinned && rect.height > 0 && rect.left < heading.right && rect.right > heading.left
            ? [rect.bottom]
            : [];
        });
        const gap = heading.top - Math.max(0, ...pinnedBottoms);
        return gap >= 0 && gap <= 48 ? 'aligned' : `gap: ${gap}px after sticky offset`;
      }), { message: label, timeout: 2500 }).toBe('aligned');
    }
  });
}

for (const [width, height, position] of [[1440, 900, 'sticky']] as const) {
  test(`positions the proposal at ${width}px while reading its metric breakdown`, async ({ page }) => {
    await page.setViewportSize({ width, height });
    await importPool(page, cutLabPool, { landing: 'none' });
    await page.getByRole('tab', { name: /^Cut\b/ }).click();

    const proposal = page.locator('.cutlab-proposal--pinned');
    await expect(proposal.getByRole('button', { name: /^Accept cut/ })).toBeVisible();
    const metrics = page.locator('[data-cut-lab-delta-expander]');
    await metrics.locator('summary').click();
    await expect(metrics).toHaveAttribute('open', '');

    await expect(proposal).toHaveCSS('position', position);
  });
}

test('F-18 limits pinned chrome to a quarter of the viewport while reading metrics on mobile', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await importPool(page, cutLabPool, { landing: 'none' });
  await page.getByRole('tab', { name: /^Cut\b/ }).click();

  const metrics = page.locator('[data-cut-lab-delta-expander]');
  await metrics.locator('summary').click();
  await expect(metrics).toHaveAttribute('open', '');
  await metrics.evaluate(element => {
    // Guarantee enough travel to pin the decision strip while the metrics scroll.
    const spacer = document.createElement('div');
    spacer.style.height = '100vh';
    spacer.setAttribute('aria-hidden', 'true');
    element.after(spacer);
    const top = window.scrollY + element.getBoundingClientRect().top;
    window.scrollTo({ top: top + 100, behavior: 'instant' });
  });

  const strip = page.locator('.cutlab-proposal__decision-strip');
  await expect(strip).toHaveCSS('position', 'sticky');
  const chrome = await strip.evaluate(element => {
    const stripBounds = element.getBoundingClientRect();
    const rail = document.querySelector('.cutlab-step-rail')!;
    const countBar = document.querySelector('.cutlab-progress.cutlab-sticky-bar')!;
    return {
      height: stripBounds.bottom + rail.getBoundingClientRect().height,
      stripTop: stripBounds.top,
      countBottom: countBar.getBoundingClientRect().bottom,
      countHeight: countBar.getBoundingClientRect().height,
      stripHeight: stripBounds.height,
      railHeight: rail.getBoundingClientRect().height,
      viewportHeight: window.innerHeight,
    };
  });
  expect(Math.abs(chrome.stripTop - chrome.countBottom), 'strip is pinned under the count bar').toBeLessThanOrEqual(4);
  expect(chrome.height, `combined pinned height (count ${chrome.countHeight}, strip ${chrome.stripHeight}, rail ${chrome.railHeight})`)
    .toBeLessThanOrEqual(chrome.viewportHeight * 0.25);
  expect(await metrics.evaluate(element => element.getBoundingClientRect().top),
    'metric breakdown scrolls with the evidence').toBeLessThan(0);
});

test('paints the mobile workflow backdrop through the right edge', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await importPool(page, cutLabPool, { landing: 'none' });
  const rail = page.locator('.cutlab-step-rail');
  await expect(rail).toBeVisible();
  const edge = await rail.evaluate(element => element.getBoundingClientRect().right);
  expect(edge).toBe(390);
});
