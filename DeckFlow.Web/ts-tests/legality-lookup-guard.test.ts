import type { Locator, Page } from '@playwright/test';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import {
    assertLegalityLookupOff, assertLegalityLookupSignalOff, compileGuarded,
    effectiveLegalityLookupValue, legalityLookupExpectedOff, lookupOffSpellings,
    legalityLookupPageAttribute,
} from '../e2e/support/legality-lookup-guard';

const guidance = 'DECKFLOW_DECK_MODULES_LEGALITY_LOOKUP';
const launcher = 'scripts/run-web-test.sh';

it.each([[undefined, 'false'], ['', 'false'], ['   ', 'false'], ['true', 'true'], [' off ', 'off']])(
    'effectiveLegalityLookupValue(%s) returns %s', (raw, expected) => {
        expect(effectiveLegalityLookupValue(raw)).toBe(expected);
    });

it.each(['', '   ', ...lookupOffSpellings, ...lookupOffSpellings.map(value => value.toUpperCase())])(
    'legalityLookupExpectedOff(%s) is true', raw => {
        expect(legalityLookupExpectedOff(raw)).toBe(true);
    });

it.each(['true', '1', 'on', 'yes', 'enabled', 'maybe'])(
    'legalityLookupExpectedOff(%s) is false', raw => {
        expect(legalityLookupExpectedOff(raw)).toBe(false);
    });

it.each(['on', null])('rejects page signal %s before compile', signal => {
    for (const message of [guidance, launcher, 'before any compile']) {
        expect(() => assertLegalityLookupSignalOff(signal, 'false')).toThrow(message);
    }
    expect(() => assertLegalityLookupSignalOff(signal, 'true')).not.toThrow();
});

it('accepts off page signal', () => {
    expect(() => assertLegalityLookupSignalOff('off', 'false')).not.toThrow();
});

it.each([{ legalityLookupDisabled: false }, {}, null])('rejects response %j', report => {
    for (const message of [guidance, launcher]) {
        expect(() => assertLegalityLookupOff(report, 'false')).toThrow(message);
    }
    expect(() => assertLegalityLookupOff(report, 'true')).not.toThrow();
});

it('accepts disabled response', () => {
    expect(() => assertLegalityLookupOff({ legalityLookupDisabled: true }, 'false')).not.toThrow();
});

describe('compileGuarded', () => {
    const original = process.env.DECKFLOW_DECK_MODULES_LEGALITY_LOOKUP;
    const report = { diagnostics: [], isVerifiedLegal: false, legalityLookupDisabled: true };

    beforeEach(() => { delete process.env.DECKFLOW_DECK_MODULES_LEGALITY_LOOKUP; });
    afterEach(() => {
        if (original === undefined) delete process.env.DECKFLOW_DECK_MODULES_LEGALITY_LOOKUP;
        else process.env.DECKFLOW_DECK_MODULES_LEGALITY_LOOKUP = original;
    });

    function fixture(signal: string | null, status = 200, json: unknown = report) {
        const getAttribute = vi.fn().mockResolvedValue(signal);
        const first = vi.fn().mockReturnValue({ getAttribute });
        const locator = vi.fn().mockReturnValue({ first });
        const response = { status: () => status, json: vi.fn().mockResolvedValue(json) };
        const waitForResponse = vi.fn().mockResolvedValue(response);
        const click = vi.fn().mockResolvedValue(undefined);
        const page = { locator, waitForResponse } as unknown as Page;
        const trigger = { click } as unknown as Locator;
        return { page, trigger, locator, first, getAttribute, click, waitForResponse, response };
    }

    it('defaults unset environment to off', () => {
        expect(legalityLookupExpectedOff()).toBe(true);
    });

    it.each([['LookupOnPageSignal', 'on'], ['MissingPageSignal', null]] as const)(
        'compileGuarded_%s_RejectsWithoutClicking', async (_name, signal) => {
            const fake = fixture(signal);
            await expect(compileGuarded(fake.page, fake.trigger)).rejects.toThrow('before any compile');
            expect(fake.click).not.toHaveBeenCalled();
            expect(fake.waitForResponse).not.toHaveBeenCalled();
        });

    it('compileGuarded_Non200Response_ThrowsHttpStatusError', async () => {
        const fake = fixture('off', 500, {});
        const error = await compileGuarded(fake.page, fake.trigger).catch(error => error);
        expect(error).toBeInstanceOf(Error);
        expect(error.message).toContain('500');
        expect(error.message).not.toContain(guidance);
        expect(fake.response.json).not.toHaveBeenCalled();
    });

    it('compileGuarded_LookupOffPage_ReturnsReport', async () => {
        const fake = fixture('off');
        await expect(compileGuarded(fake.page, fake.trigger)).resolves.toBe(report);
        expect(fake.locator).toHaveBeenCalledWith('[data-deck-modules]');
        expect(fake.first).toHaveBeenCalledOnce();
        expect(fake.getAttribute).toHaveBeenCalledWith(legalityLookupPageAttribute);
        expect(fake.click).toHaveBeenCalledOnce();
        expect(fake.getAttribute.mock.invocationCallOrder[0]).toBeLessThan(fake.click.mock.invocationCallOrder[0]);
    });

    it('compileGuarded_LiveSmoke_SkipsLookupChecks', async () => {
        process.env.DECKFLOW_DECK_MODULES_LEGALITY_LOOKUP = 'true';
        const fake = fixture('on', 200, { legalityLookupDisabled: false });
        await expect(compileGuarded(fake.page, fake.trigger)).resolves.toEqual({ legalityLookupDisabled: false });
    });
});
