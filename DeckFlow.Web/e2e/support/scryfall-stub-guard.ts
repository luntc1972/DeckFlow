import { expect, type Locator, type Page } from '@playwright/test';
import { resolveE2EStubPort } from './e2e-port';
import type { DeckModulesCompileReport } from './legality-lookup-guard';

// Why: E2eScryfallStubGuardParityTests pins the attribute to its Razor producer.
// Why: OutageSentinelPrefix_E2eGuard_MatchesStubHandler pins the browser's failure selector.
export const outageSentinelPrefix = 'E2E Outage Sentinel';

export const scryfallStubPageAttribute = 'data-deck-modules-scryfall-stub';
// Why: E2eScryfallStubGuardParityTests pins the active value to its Razor producer.
export const scryfallStubActiveValue = 'e2e';

// Why: browser-side defense in depth only; the server-side guarantee is
// assertScryfallStubServer plus the Scryfall handler swap.
export async function blockBrowserScryfall(page: Page): Promise<string[]> {
  const attempted: string[] = [];
  await page.context().route(url => /(^|\.)scryfall\.(com|io)$/i.test(url.hostname), async route => {
    attempted.push(route.request().url());
    await route.abort();
  });
  return attempted;
}

export async function openDeckModulesOnStubServer(page: Page): Promise<void> {
  // Why: flag writes go through the primary; the stub cache polls every 30 seconds.
  await expect.poll(async () => (await page.request.get('/deck-modules')).status(), {
    timeout: 45_000,
    intervals: [1_000],
  }).toBe(200);
  await page.goto('/deck-modules');
  await assertScryfallStubServer(page);
}

export async function assertScryfallStubServer(page: Page): Promise<void> {
  const panel = page.locator('[data-deck-modules]');
  const lookup = await panel.getAttribute('data-deck-modules-legality-lookup');
  const stub = await panel.getAttribute(scryfallStubPageAttribute);
  if (lookup !== 'on' || stub !== scryfallStubActiveValue) {
    throw new Error(`Expected lookup=on and stub=e2e on port ${resolveE2EStubPort()}, observed lookup=${lookup} and stub=${stub}. The server may have been reused without the stub, or WSLENV may not forward DECKFLOW_E2E_SCRYFALL_STUB. Stop whatever holds the port and rerun.`);
  }
}

export async function compileOnStubServer(page: Page, trigger: Locator): Promise<DeckModulesCompileReport> {
  await assertScryfallStubServer(page);
  const [response] = await Promise.all([
    page.waitForResponse(response => new URL(response.url()).pathname === '/deck-modules/compile'),
    trigger.click(),
  ]);
  if (response.status() !== 200) {
    throw new Error(`Deck Modules compile returned HTTP status ${response.status()}, expected 200.`);
  }
  const report = await response.json() as DeckModulesCompileReport;
  if (report.legalityLookupDisabled !== false) {
    throw new Error(`Expected legalityLookupDisabled=false, observed ${report.legalityLookupDisabled}.`);
  }
  return report;
}
