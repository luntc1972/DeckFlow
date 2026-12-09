import type { Locator, Page } from '@playwright/test';
import { resolveE2EPort } from './e2e-port';

// Why: DeckModulesLegalityServiceCollectionExtensions.OffSpellings is canonical; E2eLegalityGuardParityTests pins parity.
export const lookupOffSpellings = ['false', '0', 'off', 'no', 'disabled'] as const;
// Why: plan 03-03's DeckModules.cshtml is the canonical producer; E2eLegalityGuardParityTests pins the attribute name.
export const legalityLookupPageAttribute = 'data-deck-modules-legality-lookup';

export type DeckModulesCompileReport = {
    diagnostics: Array<{ rule: string; affectedIdentifiers: string[] }>;
    isVerifiedLegal: boolean;
    legalityLookupDisabled?: boolean;
};

export function effectiveLegalityLookupValue(raw: string | undefined): string {
    return raw?.trim() || 'false';
}

export function legalityLookupExpectedOff(raw: string | undefined = process.env.DECKFLOW_DECK_MODULES_LEGALITY_LOOKUP): boolean {
    return lookupOffSpellings.some(value => value === effectiveLegalityLookupValue(raw).toLowerCase());
}

function restartGuidance(): string {
    return `The server on port ${resolveE2EPort()} was probably started without DECKFLOW_DECK_MODULES_LEGALITY_LOOKUP=false (a reused dev server) or is a stale build. Stop it and start it with scripts/run-web-test.sh.`;
}

export function assertLegalityLookupSignalOff(signal: string | null, raw?: string): void {
    if (!legalityLookupExpectedOff(raw)) return;
    if (signal !== 'off') {
        throw new Error(`The Deck Modules page reports legality lookup ${signal ?? 'missing'} before any compile was sent, but e2e requires it OFF. ${restartGuidance()}`);
    }
}

export async function assertPageLegalityLookupOff(page: Page, raw?: string): Promise<void> {
    const signal = await page.locator('[data-deck-modules]').first().getAttribute(legalityLookupPageAttribute);
    assertLegalityLookupSignalOff(signal, raw);
}

export function assertLegalityLookupOff(report: unknown, raw?: string): void {
    if (!legalityLookupExpectedOff(raw)) return;
    if (typeof report !== 'object' || report === null || !('legalityLookupDisabled' in report) || report.legalityLookupDisabled !== true) {
        throw new Error(`Deck Modules compile shows legality lookup ON, but e2e requires it OFF. ${restartGuidance()}`);
    }
}

export async function compileGuarded(page: Page, trigger: Locator): Promise<DeckModulesCompileReport> {
    await assertPageLegalityLookupOff(page);
    const report = await compileDeckModules(page, trigger);
    assertLegalityLookupOff(report);
    return report;
}

export async function compileDeckModules(page: Page, trigger: Locator): Promise<DeckModulesCompileReport> {
    const [response] = await Promise.all([
        page.waitForResponse(response => new URL(response.url()).pathname === '/deck-modules/compile'),
        trigger.click(),
    ]);
    if (response.status() !== 200) {
        throw new Error(`Deck Modules compile returned HTTP status ${response.status()}, expected 200.`);
    }
    return await response.json() as DeckModulesCompileReport;
}

export async function stubCompile(page: Page, overrideFor: (callIndex: number) => Record<string, unknown>, options?: { delayMsFor?: (callIndex: number) => number }): Promise<() => Promise<void>> {
  let callIndex = 0;
  let cached: Record<string, unknown> = {};
  await page.route('**/deck-modules/compile', async route => {
    const index = callIndex++;
    const delayMs = options?.delayMsFor?.(index) ?? 0;
    if (delayMs > 0) await new Promise(resolve => setTimeout(resolve, delayMs));
    if (index === 0) {
      const response = await route.fetch();
      cached = await response.json();
      assertLegalityLookupOff(cached);
      await route.fulfill({ response, json: { ...cached, ...overrideFor(index) } });
    } else {
      await route.fulfill({ status: 200, contentType: 'application/json', json: { ...cached, ...overrideFor(index) } });
    }
  });
  return () => page.unroute('**/deck-modules/compile');
}

export function clickCompile(page: Page): Promise<void> {
    return page.locator('[data-deck-modules-compile]').click();
}
