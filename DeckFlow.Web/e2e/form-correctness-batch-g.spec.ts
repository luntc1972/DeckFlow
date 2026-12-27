import type { Page } from '@playwright/test';
import { expect, test } from './support/admin-fixtures';

// Regression specs for Batch G — five form-correctness defects where the app did the
// wrong thing rather than the ugly thing. Sourced from the 2026-08-02 second front-end
// audit pass (.planning/todos/pending/2026-08-02-batch-g-form-correctness-defects.md).
//
// What this spec covers:
//   G1 — Enter (and mobile "Go") in a text field must run the current step's action,
//        not the sticky "Download session (.zip)" bar that happened to render first.
//   G2 — the IncludeCardVersions checkbox must never be display:none, or the browser
//        drops it from the POST and silently resets it on mobile.
//   G3 — the printing-conflict resolution form must be reachable with JavaScript on.
//   G4 — Bracket and Mana Base must persist pasted deck text like every other tool.
//
// G5 (the server-side Card Lookup line cap) is covered by DeckLookupControllerTests
// rather than here — it has no browser-observable surface.
//
// Run:
//   1. Start the app headless: scripts/run-web-test.sh (sets DECKFLOW_DISABLE_AUTO_BROWSER=true)
//   2. cd DeckFlow.Web && DECKFLOW_DISABLE_AUTO_BROWSER=true \
//        npx --no-install playwright test e2e/form-correctness-batch-g.spec.ts --reporter=line

const MOXFIELD_URL = 'https://moxfield.com/decks/example-deck-id';
// Why: a non-Moxfield URL is required because the bridge intercepts Moxfield URLs on these pages.
const ARCHIDEKT_URL = 'https://archidekt.com/decks/1234567';

const SAMPLE_DECK = ['1 Sol Ring', '1 Arcane Signet', '1 Command Tower'].join('\n');

/**
 * Blocks document-level form POSTs and records the path each one targeted.
 *
 * Why: these specs care about *which* action a keypress fires, not what the server
 * does with it. The POST is answered with 204 rather than aborted — a 204 leaves the
 * browser on the current page, whereas an abort navigates to chrome-error:// and
 * races any later navigation (such as an admin flag revert in afterEach).
 */
const captureNextPost = async (page: Page): Promise<() => string | null> => {
  let posted: string | null = null;
  await page.route('**/*', async route => {
    const request = route.request();
    if (request.method() === 'POST' && request.resourceType() === 'document') {
      posted = new URL(request.url()).pathname;
      await route.fulfill({ status: 204, body: '' });
      return;
    }
    await route.continue();
  });
  return () => posted;
};

/**
 * Counts clicks on the button a step marks as its intended Enter target.
 *
 * Asserting on the routed click rather than on a resulting POST keeps the spec
 * honest about what G1 actually fixed: some steps legitimately fail client-side
 * validation and never post, which says nothing about whether Enter was routed
 * to the right button.
 */
const spyDefaultAction = async (page: Page, selector: string): Promise<() => Promise<number>> => {
  await page.evaluate(sel => {
    const element = document.querySelector(sel);
    Object.assign(window, { __batchGClicks: 0 });
    element?.addEventListener('click', () => {
      Object.assign(window, { __batchGClicks: (window as unknown as { __batchGClicks: number }).__batchGClicks + 1 });
    });
  }, selector);

  return () => page.evaluate(() => (window as unknown as { __batchGClicks: number }).__batchGClicks);
};

/**
 * Picks a deck-input mode. Bracket and Mana Base render the URL and paste panels
 * as separate `hidden`-toggled fields driven by a `data-df-select` custom widget.
 */
const selectInputMode = async (page: Page, selectId: string, value: 'PublicUrl' | 'PasteText'): Promise<void> => {
  await page.locator(`#${selectId}`).selectOption(value);
};

type DeckTextTool = {
  path: string;
  selectId: string;
  textarea: string;
  cacheKey: string;
};

const deckTextPersistenceTests = (tool: DeckTextTool): void => {
  test(`${tool.path} restores pasted deck text`, async ({ page }) => {
    await page.goto(tool.path);

    await expect(page.locator(`form[data-cache-key="${tool.cacheKey}"]`)).toHaveCount(1);

    await selectInputMode(page, tool.selectId, 'PasteText');
    await page.locator(tool.textarea).fill(SAMPLE_DECK);
    await page.locator(tool.textarea).blur();

    await page.goto('/');
    await page.goto(tool.path);

    await expect(page.locator(tool.textarea)).toHaveValue(SAMPLE_DECK);
  });

  test(`${tool.path} "Start over" clears the restored text`, async ({ page }) => {
    await page.goto(tool.path);
    await selectInputMode(page, tool.selectId, 'PasteText');
    await page.locator(tool.textarea).fill(SAMPLE_DECK);
    await page.locator(tool.textarea).blur();

    await page.locator('[data-clear-cache]').click();
    await page.waitForURL(`**${tool.path}`);

    await expect(page.locator(tool.textarea)).toHaveValue('');
  });
};

test.describe('G1 — Enter must not trigger the sticky download bar', () => {
  // Why: the download bar is the first submit in DOM order, which made it the form's
  // implicit default button. deck-sync.ts now demotes it to type="button" at runtime,
  // while the markup keeps type="submit" so the <noscript> download still works.
  for (const path of ['/deck-analysis', '/deck-comparison', '/cedh-meta-gap']) {
    test(`${path} demotes the download button out of implicit submission`, async ({ page }) => {
      await page.goto(path);
      const downloadButton = page.locator('button[data-prompt-download-submit]').first();
      await expect(downloadButton).toHaveAttribute('type', 'button');
    });
  }

  test('/deck-analysis Enter in the deck URL advances the workflow instead of downloading', async ({ page }) => {
    await page.goto('/deck-analysis');

    let downloadStarted = false;
    page.on('download', () => {
      downloadStarted = true;
    });
    // The demoted button fetches rather than navigating, so also watch the endpoint.
    let downloadPosted = false;
    await page.route('**/deck-analysis/download', async route => {
      downloadPosted = true;
      await route.abort();
    });

    await page.locator('input[name="DeckUrl"]').fill(MOXFIELD_URL);
    await page.locator('input[name="DeckUrl"]').press('Enter');

    // Step 1's marked default action is "Next: Analysis", so step 2 becomes visible.
    await expect(page.locator('[data-prompt-step="2"]')).toBeVisible();
    expect(downloadStarted).toBe(false);
    expect(downloadPosted).toBe(false);
  });

  test('/cedh-meta-gap Enter routes to the step action, never the download', async ({ page }) => {
    await page.goto('/cedh-meta-gap');
    const posted = await captureNextPost(page);
    const clicks = await spyDefaultAction(page, '[data-prompt-cedh-step="1"] [data-default-action]');

    await page.locator('input[name="DeckUrl"]').fill(MOXFIELD_URL);
    await page.locator('input[name="DeckUrl"]').press('Enter');

    await expect.poll(clicks).toBeGreaterThan(0);
    // Whether the step posts depends on client-side validation; what must never
    // happen is a download.
    expect(posted()).not.toBe('/cedh-meta-gap/download');
  });

  test('/manabase Enter runs the analysis, not the load-and-detect-costs path', async ({ page }) => {
    await page.goto('/manabase');
    const posted = await captureNextPost(page);

    await selectInputMode(page, 'manabase-input-source', 'PublicUrl');
    await page.locator('#manabase-deck-url').fill(ARCHIDEKT_URL);
    await page.locator('#manabase-deck-url').press('Enter');

    // "Load deck & detect costs" (formaction=/manabase/load) precedes "Analyze Mana Base"
    // in DOM order, so before the fix Enter ran the load path.
    await expect.poll(posted).toBe('/manabase');
  });

});

test.describe('G2 — hidden form controls are dropped from the POST', () => {
  test('IncludeCardVersions renders and binds at every viewport', async ({ page }) => {
    await page.goto('/deck-analysis');

    const checkbox = page.locator('input[name="IncludeCardVersions"]');
    await expect(checkbox).toHaveCount(1);

    // A display:none control is omitted from form submission entirely, which is how
    // a mobile post silently reset this option to false. Assert the control itself is
    // laid out at the current project viewport (mobile project runs at 390px).
    const isRendered = await checkbox.evaluate(node => {
      const label = node.closest('label');
      return label !== null && window.getComputedStyle(label).display !== 'none';
    });
    expect(isRendered).toBe(true);

    // FormData is the ground truth: it reflects exactly what the browser would send.
    await checkbox.evaluate(node => {
      (node as HTMLInputElement).checked = true;
    });
    const submitted = await page.locator('form[data-prompt-packets-form]').evaluate(
      form => new FormData(form as HTMLFormElement).get('IncludeCardVersions')
    );
    expect(submitted).toBe('true');
  });
});

test.describe('G3 — printing-conflict resolution must be reachable with JS on', () => {
  // /sync is flag-gated (tool.deck-sync.enabled). Flag state persists in the dev
  // database, so the original value is captured and restored rather than assumed —
  // forcing it off here previously broke the /sync smoke, scripts and responsive specs.
  test.use({ enabledTools: ['Deck Sync'] });

  test('the JS-path conflicts panel is a form that posts to /resolve', async ({ page }) => {
    await page.goto('/sync');

    const resolveForm = page.locator('#deck-sync-conflicts-js');
    await expect(resolveForm).toHaveJSProperty('tagName', 'FORM');
    await expect(resolveForm).toHaveAttribute('data-deck-sync-resolve-form', '');

    const action = await resolveForm.evaluate(form => new URL((form as HTMLFormElement).action).pathname);
    expect(action).toBe('/resolve');

    // The "Use" column is what makes /resolve reachable; before the fix the JS path
    // rendered three read-only cells and the resolution form existed only in <noscript>.
    await expect(resolveForm.locator('thead th', { hasText: 'Use' })).toHaveCount(1);
    await expect(resolveForm.locator('button[type="submit"]')).toHaveCount(1);
  });

  for (const [direction, sourceSystem, targetSystem] of [
    ['MoxfieldToArchidekt', 'Moxfield', 'Archidekt'],
    ['ArchidektToMoxfield', 'Archidekt', 'Moxfield'],
    ['MoxfieldToMoxfield', 'Moxfield', 'Moxfield'],
    ['ArchidektToArchidekt', 'Archidekt', 'Archidekt'],
  ] as const) {
    test(`${direction} shows the target printing before the source printing`, async ({ page }) => {
      await page.route('**/api/deck/diff', async route => {
        await route.fulfill({
          json: {
            reportText: '',
            deltaText: '',
            fullImportText: '',
            instructionsText: '',
            sourceSystem,
            targetSystem,
            printingConflicts: [{
              cardName: 'Sol Ring',
              archidektSetCode: 'C21',
              archidektCollectorNumber: '263',
              moxfieldSetCode: 'CMM',
              moxfieldCollectorNumber: '396',
            }],
          },
        });
      });

      await page.goto('/sync');
      const intake = page.locator('#deck-sync-form');
      await intake.locator('select[name="Direction"]').selectOption(direction);
      await intake.locator('select[name="MoxfieldInputSource"]').selectOption('PasteText');
      await intake.locator('select[name="ArchidektInputSource"]').selectOption('PasteText');
      await intake.locator('textarea[name="MoxfieldText"]').fill('1 Sol Ring (CMM) 396');
      await intake.locator('textarea[name="ArchidektText"]').fill('1 Sol Ring (C21) 263');

      const [response] = await Promise.all([
        page.waitForResponse('**/api/deck/diff'),
        intake.getByRole('button', { name: 'Run Compare' }).click(),
      ]);
      expect(response.request().postDataJSON()).toMatchObject({ Direction: direction });

      const row = page.locator('#deck-sync-conflicts-body > tr');
      await expect(row).toBeVisible();
      await expect(row.locator('td:nth-child(-n+3)')).toHaveText(['Sol Ring', '(C21) 263', '(CMM) 396']);
    });
  }

  test('shows the generated swap checklist and clears it on the next compare', async ({ page }) => {
    const source = 'Commander\n1 Krenko, Mob Boss\n\nDeck\n98 Mountain\n1 Sol Ring (CMM) 396';
    const target = '1 Krenko, Mob Boss [Commander]\n98 Mountain\n1 Sol Ring (C21) 263';

    await page.goto('/sync');
    const intake = page.locator('#deck-sync-form');
    const compare = intake.getByRole('button', { name: 'Run Compare' });
    const targetText = intake.locator('textarea[name="ArchidektText"]');
    await intake.locator('select[name="MoxfieldInputSource"]').selectOption('PasteText');
    await intake.locator('select[name="ArchidektInputSource"]').selectOption('PasteText');
    await intake.locator('textarea[name="MoxfieldText"]').fill(source);
    await targetText.fill(target);
    await compare.click();

    const resolveForm = page.locator('#deck-sync-conflicts-js');
    await expect(resolveForm.getByRole('cell', { name: 'Sol Ring', exact: true })).toBeVisible();
    await resolveForm.locator('input[name="Resolutions[Sol Ring]"][value="UseMoxfield"]').check();
    await resolveForm.getByRole('button', { name: 'Generate Printing Swap Checklist' }).click();
    await expect(page).toHaveURL(/\/resolve$/);

    const checklist = page.locator('#swap-output');
    await expect(checklist).toBeVisible();
    await expect(checklist).toHaveValue(/Sol Ring/);

    await page.locator('details[data-cut-lab-intake-summary] > summary').click();
    await targetText.fill(target.replace('(C21) 263', '(CMM) 396'));
    await compare.click();
    await expect(resolveForm).toBeHidden();
    await expect(page.locator('#deck-sync-results')).toBeVisible();
    await expect(checklist).not.toBeVisible();
  });
});

test.describe('G4 — deck text must survive navigating away and back', () => {
  deckTextPersistenceTests({ path: '/manabase', selectId: 'manabase-input-source', textarea: '#manabase-deck-text', cacheKey: 'manabase' });
});

// Bracket Check is flag-gated (tool.bracket.enabled), so its Batch G coverage lives
// here behind a transient admin toggle. The original flag value is captured and
// restored — flag state persists in the dev database.
test.describe('Bracket — G1 and G4 behind the tool flag', () => {
  test.use({ enabledTools: ['Bracket Check'] });

  test('Enter classifies the deck instead of doing nothing useful', async ({ page }) => {
    await page.goto('/bracket');
    const posted = await captureNextPost(page);

    await selectInputMode(page, 'bracket-input-source', 'PublicUrl');
    await page.locator('#bracket-deck-url').fill(ARCHIDEKT_URL);
    // Why: Playwright 1.64's locator.press waits for the navigation the keypress starts, and
    // the stubbed 204 never commits one, so it hung until the test timeout. The keyboard API
    // does not wait.
    await page.locator('#bracket-deck-url').focus();
    await page.keyboard.press('Enter');

    await expect.poll(posted).toBe('/bracket');

    // Drop the interceptor so afterEach's admin navigation is not routed.
    await page.unroute('**/*');
  });

  deckTextPersistenceTests({ path: '/bracket', selectId: 'bracket-input-source', textarea: '#bracket-deck-text', cacheKey: 'bracket' });
});
