import { beforeEach, describe, expect, it, vi } from 'vitest';

import '../wwwroot/ts/deck-modules';

interface DeckModulesApi { initialize(): void; buildExportText(report: unknown): string; legalityAnnouncement(report: unknown): string; }

const deckModulesApi = () => globalThis.DeckFlowDeckModules as DeckModulesApi;

const feedbackMarkup = (zone: string) =>
    `<div data-deck-modules-feedback="${zone}"><p data-deck-modules-live></p><p data-deck-modules-error></p></div>`;

const feedback = (zone: string, line: 'live' | 'error') =>
    document.querySelector(`[data-deck-modules-feedback="${zone}"] [data-deck-modules-${line}]`)!;

const noAlternativeMessage = 'Add a strategy alternative before moving cards to Strategy or Mana Support.';

const markup = () => `
<main data-deck-modules data-deck-modules-stage="empty">
  <p data-deck-modules-next></p>
  <form data-deck-modules-import-form><select name="DeckInputSource"><option value="PublicUrl">Use public deck URL</option><option value="PasteText">Paste text</option></select><div data-sync-panel="deck-modules-deck-url"><input name="DeckUrl"></div><div data-sync-panel="deck-modules-deck-text"><textarea name="DeckText"></textarea></div><button type="submit">Import deck</button></form>
  ${feedbackMarkup('import')}
  <div data-deck-modules-banners></div>
  <section data-deck-modules-configuration><h2 data-deck-modules-configuration-heading>Baseline strategy configuration</h2><input data-deck-modules-name><select data-deck-modules-profile><option value="">Choose a profile</option><option value="Casual">Casual</option><option value="Bracket4HighPower">Bracket 4 High Power</option><option value="Cedh">cEDH</option></select><textarea data-deck-modules-plan></textarea><button data-deck-modules-add-alternative>Add</button>
    <button data-deck-modules-finish-edit hidden>Done editing</button>
    ${feedbackMarkup('configuration')}
    <p id="deck-modules-limit-hint" data-deck-modules-limit-hint hidden>You already have 4 strategy alternatives, the maximum. Remove one to add another.</p>
    <div data-deck-modules-alternatives></div>
    <div data-deck-modules-selected-tools hidden><span data-deck-modules-selected-name></span><button data-deck-modules-edit>Edit details</button><button type="button" data-deck-modules-remove>Remove alternative</button></div>
    ${feedbackMarkup('alternatives')}
    <span data-deck-modules-summary-profile></span><span data-deck-modules-summary-plan></span></section>
  <section data-deck-modules-command-zone></section><p data-deck-modules-reconciliation></p>
  ${['unassigned', 'core', 'strategy', 'mana'].map(panel => `<section data-deck-modules-panel="${panel}"><span data-deck-modules-selected-count="${panel}"></span><span data-deck-modules-count="${panel}"></span>${panel === 'strategy' ? '<span data-deck-modules-active-name></span>' : ''}<input data-deck-modules-filter="${panel}"><table><thead><tr><th><input type="checkbox" data-deck-modules-select-all="${panel}"></th></tr></thead><tbody data-deck-modules-entries="${panel}"></tbody></table>${panel === 'unassigned' || panel === 'core' ? `<p id="deck-modules-${panel}-no-alternative-hint" data-deck-modules-no-alternative-hint hidden>${noAlternativeMessage}</p>` : ''}<button data-deck-modules-move="${panel}:unassigned">Move</button><button data-deck-modules-move="${panel}:core">Move</button><button data-deck-modules-move="${panel}:strategy">Move</button><button data-deck-modules-move="${panel}:mana">Move</button>${feedbackMarkup(panel)}</section>`).join('')}
  <p data-deck-modules-balance></p><p data-deck-modules-blocked-summary></p>${feedbackMarkup('actions')}<p id="deck-modules-compile-blocked" data-deck-modules-blocked="compile">Import a deck before compiling.</p><p id="deck-modules-analyze-blocked" data-deck-modules-blocked="analyze">Import a deck before analyzing.</p><p id="deck-modules-export-blocked" data-deck-modules-blocked="export">Import a deck before downloading compiled text.</p><p id="deck-modules-copy-blocked" data-deck-modules-blocked="copy">Import a deck before copying compiled text.</p><section data-deck-modules-empty></section><button data-deck-modules-compile aria-describedby="deck-modules-compile-blocked">Compile</button><button data-deck-modules-analyze aria-describedby="deck-modules-analyze-blocked">Analyze mana base</button><button data-deck-modules-export aria-describedby="deck-modules-export-blocked">Export</button><button data-deck-modules-copy aria-describedby="deck-modules-copy-blocked">Copy</button><button data-deck-modules-download>Download</button><button data-deck-modules-restart>Restart</button>
  <section class="deck-modules__report" data-deck-modules-report><span data-deck-modules-report-total></span><span data-deck-modules-report-strategy></span><span data-deck-modules-report-mana></span><div data-deck-modules-diagnostics></div><p class="deck-modules__verified" data-deck-modules-verified hidden></p><ul data-deck-modules-compiled></ul><ul data-deck-modules-swap="add"></ul><ul data-deck-modules-swap="remove"></ul><ul data-deck-modules-swap="reset"></ul></section>
  <section data-deck-modules-analysis hidden><p data-deck-modules-analysis-stale hidden>Cards changed since this analysis.</p><p data-deck-modules-core-only hidden></p><a data-deck-modules-manabase-handoff hidden></a><p data-deck-modules-handoff-note></p><span data-deck-modules-analysis-health></span><span data-deck-modules-analysis-lands></span><span data-deck-modules-analysis-target></span><span data-deck-modules-analysis-land-delta></span><span data-deck-modules-analysis-ramp></span><span data-deck-modules-analysis-hardtocast></span><table><tbody data-deck-modules-analysis-colors></tbody></table><div data-deck-modules-signals hidden><span data-deck-modules-bracket></span><span data-deck-modules-gamechanger-count></span><span data-deck-modules-permanent-fast-mana-count></span><ul data-deck-modules-gamechangers></ul><span data-deck-modules-combo-evidence></span><p data-deck-modules-provisional role="status" hidden>Combo evidence unavailable; bracket may be higher.</p><table data-deck-modules-interactions-table><tbody data-deck-modules-interactions></tbody></table><p data-deck-modules-interactions-unavailable hidden></p></div><div data-deck-modules-disclosure hidden><span data-deck-modules-declared-profile></span><p data-deck-modules-declared-plan></p><p data-deck-modules-profile-note hidden></p></div></section>
  <section data-deck-modules-comparison hidden><select data-deck-modules-compare-reference></select><select data-deck-modules-compare-other></select><button data-deck-modules-compare disabled>Compare</button><p data-deck-modules-comparison-message></p><table data-deck-modules-comparison-table><thead data-deck-modules-comparison-head></thead><tbody data-deck-modules-comparison-body></tbody></table></section>
</main>`;

const imported = { baselineToken: 'token with exact bytes ==', commandZone: [{ name: 'Commander', quantity: 1 }], baselineMainboardEntries: [{ name: 'Arcane Signet', quantity: 1 }, { name: 'Swords // Plowshares', quantity: 1 }, { name: 'Lightning Bolt', quantity: 1 }], importNotice: 'Imported.' };
const importDraft = async () => {
    if (!vi.isMockFunction(globalThis.fetch)) vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: true, json: async () => imported }));
    document.querySelector<HTMLInputElement>('input[name="DeckUrl"]')!.value = 'https://example.test/deck';
    document.querySelector<HTMLFormElement>('[data-deck-modules-import-form]')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
    await vi.waitFor(() => expect(document.querySelector('[data-deck-modules-count="unassigned"]')!.textContent).toBe('3'));
};

const submitEmptyImport = () => {
    document.querySelector<HTMLInputElement>('input[name="DeckUrl"]')!.value = '';
    document.querySelector<HTMLFormElement>('[data-deck-modules-import-form]')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
};

const compileResponse = () => ({ ok: true, json: async () => ({}) });
const compileFailure = () => ({ ok: false, json: async () => ({ message: '<b>Boom</b>' }) });

const analysis = { landCount: 29, targetLandCount: 31, landDelta: -2, health: 'Needs attention', rampSourceCount: 8, hardToCastCount: 2, isCoreOnly: false, attributedFindings: [{ displayColor: 'Blue', actualSources: 18, requiredSources: 20, deficit: -2, drivingSpell: 'Counterspell', strength: 'NamedCard', attributedCard: 'Ancient Tomb', swapDirection: 'added' }], analysisNotice: null };
const analyzeDeck = async () => {
    document.querySelector<HTMLButtonElement>('[data-deck-modules-analyze]')!.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    await vi.waitFor(() => expect(document.querySelector<HTMLElement>('[data-deck-modules-analysis]')!.hidden).toBe(false));
};

const addTwoAlternatives = () => {
    document.querySelector<HTMLInputElement>('[data-deck-modules-name]')!.value = 'Plan A'; document.querySelector<HTMLSelectElement>('[data-deck-modules-profile]')!.value = 'Cedh'; document.querySelector<HTMLTextAreaElement>('[data-deck-modules-plan]')!.value = 'A.'; document.querySelector<HTMLButtonElement>('[data-deck-modules-add-alternative]')!.click();
    document.querySelector<HTMLInputElement>('[data-deck-modules-name]')!.value = 'Plan B'; document.querySelector<HTMLSelectElement>('[data-deck-modules-profile]')!.value = 'Cedh'; document.querySelector<HTMLTextAreaElement>('[data-deck-modules-plan]')!.value = 'B.'; document.querySelector<HTMLButtonElement>('[data-deck-modules-add-alternative]')!.click();
};

const prepareComparison = async () => {
    deckModulesApi().initialize(); await importDraft();
    addTwoAlternatives();
    const stored = JSON.parse(window.sessionStorage.getItem('deckflow.deck-modules.v1')!); const ids = stored.alternatives.map((alternative: { id: string }) => alternative.id);
    document.querySelector<HTMLSelectElement>('[data-deck-modules-compare-reference]')!.value = ids[0]; const other = document.querySelector<HTMLSelectElement>('[data-deck-modules-compare-other]')!; other.value = ids[1]; other.dispatchEvent(new Event('change', { bubbles: true }));
    return { ids, stored };
};

const comparisonDelta = (reference: Record<string, unknown> = {}, other: Record<string, unknown> = {}) => ({ reference: { configurationName: 'Plan A', isAnalyzed: true, landCount: 30, landTargetDelta: 0, rampSourceCount: 8, hardToCastCount: 1, health: 'Healthy', ...reference }, columns: [{ configurationName: 'Plan B', isAnalyzed: true, landCount: 31, landCountDelta: 1, landTargetDelta: 1, rampSourceCount: 9, rampSourceCountDelta: 1, hardToCastCount: 2, hardToCastCountDelta: 1, health: 'Needs attention', ...other }], colorRows: [], interactionRows: [] });

const holdResponse = () => {
    let resolveResponse!: (response: Pick<Response, 'ok' | 'json'>) => void;
    const pending = new Promise<Pick<Response, 'ok' | 'json'>>(resolve => { resolveResponse = resolve; });
    return { pending, resolveResponse };
};

describe('DeckFlowDeckModules', () => {
    beforeEach(() => { document.body.innerHTML = markup(); window.sessionStorage.clear(); vi.unstubAllGlobals(); });

    describe('panel selection', () => {
        const rows = (panel = 'unassigned') =>
            Array.from(document.querySelectorAll<HTMLTableRowElement>(`[data-deck-modules-entries="${panel}"] tr`));
        const rowCheckboxes = () => rows().map(row => row.querySelector<HTMLInputElement>('input')!);
        const header = (panel = 'unassigned') =>
            document.querySelector<HTMLInputElement>(`[data-deck-modules-select-all="${panel}"]`)!;
        const selectedCount = (panel = 'unassigned') =>
            document.querySelector(`[data-deck-modules-selected-count="${panel}"]`)!.textContent;
        const filter = (value: string) => {
            const input = document.querySelector<HTMLInputElement>('[data-deck-modules-filter="unassigned"]')!;
            input.value = value;
            input.dispatchEvent(new Event('input', { bubbles: true }));
        };
        const moveToCore = () =>
            document.querySelector<HTMLButtonElement>('[data-deck-modules-move="unassigned:core"]')!.click();

        beforeEach(async () => {
            deckModulesApi().initialize();
            await importDraft();
        });

        it('selectAll_ChecksEveryShownRowOnly', () => {
            filter('s');
            expect(rows().map(row => row.hidden)).toEqual([false, false, true]);
            header().click();

            expect(rowCheckboxes().map(input => input.checked),
                'RED selectAll_ChecksEveryShownRowOnly').toEqual([true, true, false]);
            expect(selectedCount()).toBe('2 selected');
        });

        it('selectAll_UncheckClearsShownRowsOnly', () => {
            rowCheckboxes()[2].click();
            filter('s');
            header().click();
            header().click();

            expect(rowCheckboxes().map(input => input.checked)).toEqual([false, false, true]);
            expect(selectedCount(), 'RED selectAll_UncheckClearsShownRowsOnly').toBe('1 selected');
        });

        it('selectAll_ShowsMixedStateForPartialSelection', () => {
            rowCheckboxes()[0].click();

            expect(header().indeterminate, 'RED selectAll_ShowsMixedStateForPartialSelection').toBe(true);
            expect(header().checked).toBe(false);
            rowCheckboxes()[1].click();
            rowCheckboxes()[2].click();
            expect(header().checked).toBe(true);
            expect(header().indeterminate).toBe(false);
        });

        it('selectAll_NoShownRows_StaysClear', () => {
            expect(rows('core')).toHaveLength(0);
            expect(header('core').checked).toBe(false);
            expect(header('core').indeterminate).toBe(false);

            filter('no matching card');
            expect(rows().every(row => row.hidden)).toBe(true);
            expect(header().checked).toBe(false);
            expect(header().indeterminate).toBe(false);
            expect(selectedCount(), 'RED selectAll_NoShownRows_StaysClear').toBe('0 selected');
            expect(selectedCount('core')).toBe('0 selected');

            header().click();
            expect(header().checked).toBe(false);
            expect(header().indeterminate).toBe(false);
            filter('');
            expect(rowCheckboxes().every(input => !input.checked)).toBe(true);

            header().click();
            filter('no matching card');
            expect(header().checked).toBe(false);
            expect(header().indeterminate).toBe(false);
            expect(selectedCount()).toBe('3 selected');
        });

        it('selectedCount_IncludesHiddenRowsAndMoveUsesThem', () => {
            rowCheckboxes()[2].click();
            filter('s');
            expect(rows()[2].hidden).toBe(true);

            expect(selectedCount(), 'RED selectedCount_IncludesHiddenRowsAndMoveUsesThem').toBe('1 selected');
            moveToCore();
            expect(rows('core')).toHaveLength(1);
            expect(rows('core')[0].cells[2].textContent).toContain('Lightning Bolt');
        });

        it('selectedCount_ResetsAfterMove', () => {
            header().click();
            moveToCore();

            expect(selectedCount(), 'RED selectedCount_ResetsAfterMove').toBe('0 selected');
            expect(header().checked).toBe(false);
            expect(header().indeterminate).toBe(false);
            expect(rows('core')).toHaveLength(3);
        });

        it('selectAll_FilterChange_RecomputesHeaderState', () => {
            rowCheckboxes()[0].click();
            rowCheckboxes()[1].click();
            const wasMixed = header().indeterminate;
            filter('s');

            expect(header().checked, 'RED selectAll_FilterChange_RecomputesHeaderState').toBe(true);
            expect(header().indeterminate).toBe(false);
            expect(wasMixed).toBe(true);
            filter('');
            expect(header().checked).toBe(false);
            expect(header().indeterminate).toBe(true);
        });
    });

    it('move_GuardWithoutAlternative_KeepsTheCard', async () => {
        deckModulesApi().initialize();
        await importDraft();

        const storedDraft = () => JSON.parse(window.sessionStorage.getItem('deckflow.deck-modules.v1')!);
        const selectFirst = (panel: string) => {
            document.querySelector<HTMLInputElement>(`[data-deck-modules-entries="${panel}"] input`)!.checked = true;
        };
        const move = (spec: string) => document.querySelector<HTMLButtonElement>(`[data-deck-modules-move="${spec}"]`)!;

        move('unassigned:strategy').removeAttribute('aria-disabled');
        selectFirst('unassigned');
        move('unassigned:strategy').click();

        expect(document.querySelector('[data-deck-modules-count="unassigned"]')!.textContent,
            'RED move_GuardWithoutAlternative_KeepsTheCard').toBe('3');
        expect(storedDraft().unassignedEntries).toEqual(imported.baselineMainboardEntries);
        expect(feedback('unassigned', 'error').textContent).toBe(noAlternativeMessage);

        selectFirst('unassigned');
        move('unassigned:core').click();
        move('core:mana').removeAttribute('aria-disabled');
        selectFirst('core');
        move('core:mana').click();

        expect(document.querySelector('[data-deck-modules-count="unassigned"]')!.textContent).toBe('2');
        expect(document.querySelector('[data-deck-modules-count="core"]')!.textContent).toBe('1');
        expect(storedDraft().coreEntries).toHaveLength(1);
        expect(feedback('core', 'error').textContent).toBe(noAlternativeMessage);
    });

    it('render_NoAlternative_DisablesStrategyAndManaMovesWithHint', async () => {
        deckModulesApi().initialize();
        await importDraft();

        const panels = ['unassigned', 'core'].map(panel => ({
            hint: document.querySelector<HTMLElement>(`#deck-modules-${panel}-no-alternative-hint`)!,
            buttons: ['strategy', 'mana'].map(target =>
                document.querySelector<HTMLButtonElement>(`[data-deck-modules-move="${panel}:${target}"]`)!),
        }));
        for (const { hint, buttons } of panels) {
            for (const button of buttons) {
                expect(button.getAttribute('aria-disabled'),
                    'RED render_NoAlternative_DisablesStrategyAndManaMovesWithHint').toBe('true');
                expect(button.getAttribute('aria-describedby')).toBe(hint.id);
                expect(button.disabled).toBe(false);
            }
            expect(hint.hidden).toBe(false);
            expect(hint.textContent).toBe(noAlternativeMessage);
        }

        document.querySelector<HTMLInputElement>('[data-deck-modules-name]')!.value = 'Plan A';
        document.querySelector<HTMLSelectElement>('[data-deck-modules-profile]')!.value = 'Cedh';
        document.querySelector<HTMLTextAreaElement>('[data-deck-modules-plan]')!.value = 'Plan A.';
        document.querySelector<HTMLButtonElement>('[data-deck-modules-add-alternative]')!.click();

        for (const { hint, buttons } of panels) {
            for (const button of buttons) {
                expect(button.getAttribute('aria-disabled')).toBe('false');
                expect(button.hasAttribute('aria-describedby')).toBe(false);
            }
            expect(hint.hidden).toBe(true);
        }
    });

    it('move_KeyboardOnDisabledStrategyButton_DoesNothing', async () => {
        deckModulesApi().initialize();
        await importDraft();

        document.querySelector<HTMLInputElement>('[data-deck-modules-entries="unassigned"] input')!.checked = true;
        const button = document.querySelector<HTMLButtonElement>('[data-deck-modules-move="unassigned:strategy"]')!;
        const enter = new KeyboardEvent('keydown', { key: 'Enter', bubbles: true, cancelable: true });
        button.dispatchEvent(enter);

        expect(enter.defaultPrevented).toBe(true);
        expect(feedback('unassigned', 'error').textContent).toBe('');

        expect(document.querySelector('[data-deck-modules-count="unassigned"]')!.textContent,
            'RED move_KeyboardOnDisabledStrategyButton_DoesNothing').toBe('3');
        expect(document.querySelector('[data-deck-modules-count="strategy"]')!.textContent).toBe('0');
    });

    const importBanners = () => document.querySelectorAll('[data-deck-modules-banners] .warning-banner[role="status"]');

    const emptyCommanderWarning = 'No commander was found in this import. When pasting, put your commander under a "Commander" line followed by a blank line; for a URL, set the commander on the deck at its source. Then import again.';
    const emptyCommanderImport = { ...imported, commandZone: [], importNotice: 'Imported.' };
    const commandZone = () => document.querySelector('[data-deck-modules-command-zone]')!;
    const commanderAlerts = () => document.querySelectorAll('[data-deck-modules-banners] .warning-banner[role="alert"]');
    const expectCommanderAlert = (message?: string) => {
        const alerts = commanderAlerts();
        expect(Array.from(alerts, banner => banner.textContent), message).toEqual([emptyCommanderWarning]);
        return alerts[0];
    };

    it('render_EmptyCommandZone_ShowsBannerAndStripText', async () => {
        await prepareConfirmation(false, emptyCommanderImport);

        const banners = document.querySelectorAll('[data-deck-modules-banners] .warning-banner');
        expect(banners.length, 'RED render_EmptyCommandZone_ShowsBannerAndStripText').toBe(2);
        expect(banners[0].getAttribute('role')).toBe('status');
        expect(banners[0].textContent).toBe('Imported.');
        expect(banners[1].getAttribute('role')).toBe('alert');
        expect(banners[1].textContent).toBe(emptyCommanderWarning);
        expect(commandZone().textContent).toBe('No commander detected.');
    });

    it('render_EmptyCommandZone_BannerSurvivesMoveAndMessages', async () => {
        await prepareConfirmation(false, emptyCommanderImport);
        const banner = expectCommanderAlert('RED render_EmptyCommandZone_BannerSurvivesMoveAndMessages');

        document.querySelector<HTMLInputElement>('[data-deck-modules-entries="unassigned"] input[aria-label="Select Arcane Signet"]')!.checked = true;
        document.querySelector<HTMLButtonElement>('[data-deck-modules-move="unassigned:core"]')!.click();
        expect(document.querySelector('[data-deck-modules-count="core"]')!.textContent).toBe('1');
        expect(expectCommanderAlert()).toBe(banner);

        document.querySelector<HTMLButtonElement>('[data-deck-modules-add-alternative]')!.click();
        expect(feedback('configuration', 'error').textContent).toContain('Enter a strategy name');
        expect(expectCommanderAlert()).toBe(banner);
    });

    it('render_EmptyCommandZone_BannerReturnsAfterReload', async () => {
        await prepareConfirmation(false, emptyCommanderImport);
        expectCommanderAlert('RED render_EmptyCommandZone_BannerReturnsAfterReload');
        expect(storedDraft()).not.toBeNull();

        document.body.innerHTML = markup();
        deckModulesApi().initialize();

        expectCommanderAlert();
        expect(commandZone().textContent).toBe('No commander detected.');
    });

    it('render_EmptyCommandZone_FailedReimportKeepsBanner', async () => {
        const { confirm, fetch } = await prepareConfirmation(false, emptyCommanderImport);
        const banner = expectCommanderAlert('RED render_EmptyCommandZone_FailedReimportKeepsBanner');

        fetch.mockResolvedValueOnce({ ok: false, json: async () => ({ message: 'Import failed.' }) });
        await importDraft();
        await vi.waitFor(() => expect(feedback('import', 'error').textContent).toBe('Import failed.'));

        expect(confirm).not.toHaveBeenCalled();
        expect(expectCommanderAlert()).toBe(banner);
    });

    it('render_EmptyCommandZone_RemovedByImportWithCommander', async () => {
        const { confirm, fetch } = await prepareConfirmation(false, emptyCommanderImport);
        expectCommanderAlert('RED render_EmptyCommandZone_RemovedByImportWithCommander');

        fetch.mockResolvedValueOnce({ ok: true, json: async () => imported });
        await importDraft();
        await vi.waitFor(() => expect(commandZone().textContent).toBe('1 Commander'));

        expect(confirm).not.toHaveBeenCalled();
        expect(commanderAlerts().length).toBe(0);
    });

    it('render_EmptyCommandZone_RemovedByRestart', async () => {
        await prepareConfirmation(false, emptyCommanderImport);
        expectCommanderAlert('RED render_EmptyCommandZone_RemovedByRestart');

        restartButton().click();

        expect(storedDraft()).toBeNull();
        expect(commanderAlerts().length).toBe(0);
        expect(commandZone().textContent).toBe('');
    });

    it('render_CommandZonePresent_ShowsNoEmptyCommanderBanner', async () => {
        await prepareConfirmation(false);

        expect(commanderAlerts().length).toBe(0);
        expect(commandZone().textContent).toBe('1 Commander');
    });

    it('importNotice_ShowsPersistentBannerUntilRestartOrNextImport', async () => {
        vi.stubGlobal('confirm', vi.fn().mockReturnValue(true));
        const notice = '<i>Imported.</i>';
        const { importNotice: _, ...withoutNotice } = imported;
        const withNotice = { ...withoutNotice, importNotice: notice };
        const fetchMock = vi.fn().mockResolvedValue({ ok: true, json: async () => withNotice });
        vi.stubGlobal('fetch', fetchMock);
        deckModulesApi().initialize();

        await importDraft();
        const banners = importBanners();
        expect(banners.length, 'RED importNotice_ShowsPersistentBannerUntilRestartOrNextImport').toBe(1);
        const banner = banners[0];
        expect(banner.textContent).toBe(notice);
        expect(banner.children.length).toBe(0);

        document.querySelector<HTMLInputElement>('[data-deck-modules-entries="unassigned"] input[aria-label="Select Arcane Signet"]')!.checked = true;
        document.querySelector<HTMLButtonElement>('[data-deck-modules-move="unassigned:core"]')!.click();
        expect(document.querySelector('[data-deck-modules-count="core"]')!.textContent).toBe('1');
        expect(importBanners().length).toBe(1);
        expect(importBanners()[0]).toBe(banner);

        submitEmptyImport();
        expect(feedback('import', 'error').textContent).toBe('Enter a deck URL or paste a decklist.');
        expect(importBanners().length).toBe(1);
        expect(importBanners()[0]).toBe(banner);

        fetchMock.mockResolvedValueOnce({ ok: false, json: async () => ({ message: 'Import failed.' }) });
        const form = document.querySelector<HTMLFormElement>('[data-deck-modules-import-form]')!;
        document.querySelector<HTMLInputElement>('input[name="DeckUrl"]')!.value = 'https://example.test/deck';
        form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
        await vi.waitFor(() => expect(feedback('import', 'error').textContent).toBe('Import failed.'));
        expect(fetchMock).toHaveBeenCalledTimes(2);
        expect(importBanners().length).toBe(1);
        expect(importBanners()[0]).toBe(banner);

        fetchMock.mockResolvedValueOnce({ ok: true, json: async () => withoutNotice });
        await importDraft();
        expect(importBanners().length).toBe(0);

        form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
        await vi.waitFor(() => expect(importBanners().length).toBe(1));
        expect(importBanners()[0].textContent).toBe(notice);

        document.querySelector<HTMLButtonElement>('[data-deck-modules-restart]')!.click();
        expect(importBanners().length).toBe(0);
    });

    const importForm = () => document.querySelector<HTMLFormElement>('[data-deck-modules-import-form]')!;
    const restartButton = () => document.querySelector<HTMLButtonElement>('[data-deck-modules-restart]')!;
    const storedDraft = () => window.sessionStorage.getItem('deckflow.deck-modules.v1');
    const alternativeButtons = () => document.querySelectorAll<HTMLButtonElement>('[data-deck-modules-alternative]');
    const submitImport = () => importForm().dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));

    const prepareConfirmation = async (allowed: boolean, response = imported) => {
        const confirm = vi.fn().mockReturnValue(allowed);
        const fetch = vi.fn().mockResolvedValue({ ok: true, json: async () => response });
        vi.stubGlobal('confirm', confirm);
        vi.stubGlobal('fetch', fetch);
        deckModulesApi().initialize();
        importForm().querySelector<HTMLInputElement>('input[name="DeckUrl"]')!.value = 'https://example.test/deck';
        submitImport();
        const quantity = response.baselineMainboardEntries.reduce((sum, entry) => sum + entry.quantity, 0);
        await vi.waitFor(() => expect(document.querySelector('[data-deck-modules-count="unassigned"]')!.textContent).toBe(String(quantity)));
        return { confirm, fetch };
    };

    const addConfirmationAlternative = () => {
        document.querySelector<HTMLInputElement>('[data-deck-modules-name]')!.value = 'Plan A';
        document.querySelector<HTMLSelectElement>('[data-deck-modules-profile]')!.value = 'Cedh';
        document.querySelector<HTMLTextAreaElement>('[data-deck-modules-plan]')!.value = 'A.';
        document.querySelector<HTMLButtonElement>('[data-deck-modules-add-alternative]')!.click();
    };

    const assignForConfirmation = (name: string, panel: string) => {
        document.querySelector<HTMLInputElement>(`[data-deck-modules-entries="unassigned"] input[aria-label="Select ${name}"]`)!.checked = true;
        document.querySelector<HTMLButtonElement>(`[data-deck-modules-move="unassigned:${panel}"]`)!.click();
    };

    const prepareCountedDraft = async () => {
        const baselineMainboardEntries = imported.baselineMainboardEntries.map((entry, index) =>
            index === 0 ? { ...entry, quantity: 2 } : entry);
        const mocks = await prepareConfirmation(true, { ...imported, baselineMainboardEntries });
        addTwoAlternatives();
        assignForConfirmation('Arcane Signet', 'core');
        alternativeButtons()[0].click();
        assignForConfirmation('Swords // Plowshares', 'strategy');
        // Rendering a move replaces the alternative buttons.
        alternativeButtons()[1].click();
        assignForConfirmation('Lightning Bolt', 'mana');
        const stored = JSON.parse(storedDraft()!);
        expect(stored.coreEntries[0].quantity).toBe(2);
        expect(stored.alternatives[0].mainboardEntries[0].quantity).toBe(1);
        expect(stored.alternatives[1].manaSupportEntries[0].quantity).toBe(1);
        return mocks;
    };

    const bridgeStandIn = (resubmit: boolean, autoRelease = true) => {
        const calls = vi.fn();
        const form = importForm();
        let armed = true;
        const releases: Array<() => void> = [];
        const intercept = (event: Event) => {
            if (event.target !== form) return;
            if (form.dataset.extensionBridgeBypass === 'true') {
                delete form.dataset.extensionBridgeBypass;
                return;
            }

            if (!armed) return;

            event.preventDefault();
            calls();
            if (resubmit) {
                const release = () => {
                    form.querySelector<HTMLTextAreaElement>('textarea[name="DeckText"]')!.value = 'Fetched Card';
                    form.dataset.extensionBridgeBypass = 'true';
                    submitImport();
                };
                releases.push(release);
                if (autoRelease) void Promise.resolve().then(release);
            }
        };
        document.addEventListener('submit', intercept, { capture: true });
        return {
            calls,
            disarm: () => { armed = false; },
            releases,
            remove: () => document.removeEventListener('submit', intercept, { capture: true }),
        };
    };

    const restartOne = 'Restart this draft? 1 alternative and 0 assigned cards will be discarded. This cannot be undone.';
    const replaceOne = 'Replace this draft with the new import? 1 alternative and 0 assigned cards will be discarded. This cannot be undone.';

    it('restart_FreshImport_DoesNotConfirm', async () => {
        const { confirm } = await prepareConfirmation(false);
        restartButton().click();
        expect(confirm).not.toHaveBeenCalled();
        expect(document.querySelector('[data-deck-modules]')!.getAttribute('data-deck-modules-stage')).toBe('empty');
    });

    it('restart_DirtyDraft_CancelKeepsDraft', async () => {
        const { confirm } = await prepareConfirmation(false);
        addConfirmationAlternative();
        const stored = storedDraft();
        const restart = restartButton();
        restart.focus();
        restart.click();

        expect(confirm, 'RED restart_DirtyDraft_CancelKeepsDraft').toHaveBeenCalledExactlyOnceWith(restartOne);
        expect(alternativeButtons()).toHaveLength(1);
        expect(storedDraft()).toBe(stored);
        expect(document.activeElement).toBe(restart);
    });

    it('restart_DirtyDraft_ConfirmClearsAndFocusesImportField', async () => {
        const { confirm } = await prepareConfirmation(true);
        addConfirmationAlternative();
        const form = importForm();
        form.querySelector('input[name="DeckUrl"]')!.closest('[data-sync-panel]')!.classList.add('hidden');
        const paste = form.querySelector('textarea[name="DeckText"]');
        expect(importBanners()).toHaveLength(1);
        restartButton().click();

        expect(confirm, 'RED restart_DirtyDraft_ConfirmClearsAndFocusesImportField').toHaveBeenCalledExactlyOnceWith(restartOne);
        expect(alternativeButtons()).toHaveLength(0);
        expect(storedDraft()).toBeNull();
        expect(feedback('import', 'live').textContent).toBe('Draft cleared.');
        expect(importBanners()).toHaveLength(0);
        expect(document.activeElement).toBe(paste);
    });

    it('restart_Copy_CountsAlternativesAndAssignedCards', async () => {
        const { confirm } = await prepareCountedDraft();
        restartButton().click();
        expect(confirm, 'RED restart_Copy_CountsAlternativesAndAssignedCards').toHaveBeenCalledExactlyOnceWith(
            'Restart this draft? 2 alternatives and 4 assigned cards will be discarded. This cannot be undone.');
    });

    it('restart_CoreCardOnly_IsDirty', async () => {
        const { confirm } = await prepareConfirmation(false);
        assignForConfirmation('Arcane Signet', 'core');
        restartButton().click();
        expect(confirm, 'RED restart_CoreCardOnly_IsDirty').toHaveBeenCalledExactlyOnceWith(
            'Restart this draft? 0 alternatives and 1 assigned card will be discarded. This cannot be undone.');
    });

    it('import_DirtyDraft_CancelSendsNoRequest', async () => {
        const { confirm, fetch } = await prepareConfirmation(false);
        addConfirmationAlternative();
        const stored = storedDraft();
        submitImport();

        expect(confirm, 'RED import_DirtyDraft_CancelSendsNoRequest').toHaveBeenCalledExactlyOnceWith(replaceOne);
        expect(fetch).toHaveBeenCalledTimes(1);
        expect(alternativeButtons()).toHaveLength(1);
        expect(storedDraft()).toBe(stored);
    });

    it('import_DirtyDraft_ConfirmReplacesDraft', async () => {
        const { confirm, fetch } = await prepareCountedDraft();
        submitImport();

        expect(confirm, 'RED import_DirtyDraft_ConfirmReplacesDraft').toHaveBeenCalledExactlyOnceWith(
            'Replace this draft with the new import? 2 alternatives and 4 assigned cards will be discarded. This cannot be undone.');
        expect(fetch).toHaveBeenCalledTimes(2);
        await vi.waitFor(() => expect(alternativeButtons()).toHaveLength(0));
    });

    it('import_FreshDraft_DoesNotConfirm', async () => {
        const { confirm, fetch } = await prepareConfirmation(false);
        submitImport();

        expect(confirm).not.toHaveBeenCalled();
        expect(fetch).toHaveBeenCalledTimes(2);
    });

    it('import_DirtyDraftViaBridge_CancelSendsNothingAndLeavesFormUntouched', async () => {
        const { confirm, fetch } = await prepareConfirmation(false);
        addConfirmationAlternative();
        const stored = storedDraft();
        const form = importForm();
        const url = form.querySelector<HTMLInputElement>('input[name="DeckUrl"]')!;
        const paste = form.querySelector<HTMLTextAreaElement>('textarea[name="DeckText"]')!;
        const source = form.querySelector<HTMLSelectElement>('select[name="DeckInputSource"]')!;
        url.value = 'https://moxfield.com/decks/example';
        paste.value = 'Existing Card';
        source.value = 'PublicUrl';
        const message = feedback('import', 'live').textContent;
        fetch.mockClear();
        const bridge = bridgeStandIn(false);
        try {
            expect(submitImport()).toBe(false);

            expect(confirm, 'RED import_DirtyDraftViaBridge_CancelSendsNothingAndLeavesFormUntouched').toHaveBeenCalledExactlyOnceWith(replaceOne);
            expect(bridge.calls).not.toHaveBeenCalled();
            expect(fetch).not.toHaveBeenCalled();
            expect(url.value).toBe('https://moxfield.com/decks/example');
            expect(paste.value).toBe('Existing Card');
            expect(source.value).toBe('PublicUrl');
            expect(form.dataset.extensionBridgeBypass).toBeUndefined();
            expect(alternativeButtons()).toHaveLength(1);
            expect(storedDraft()).toBe(stored);
            expect(feedback('import', 'live').textContent).toBe(message);
            expect(feedback('import', 'error').textContent).toBe('');
        } finally {
            bridge.remove();
        }
    });

    it('import_Reinitialized_RegistersOnlyOneCaptureListener', async () => {
        const { confirm, fetch } = await prepareConfirmation(true);
        addConfirmationAlternative();
        // Reinitializing must remove the previous window capture listener.
        deckModulesApi().initialize();
        importForm().querySelector<HTMLInputElement>('input[name="DeckUrl"]')!.value = 'https://moxfield.com/decks/example';
        fetch.mockClear();
        const bridge = bridgeStandIn(true);
        try {
            submitImport();
            await vi.waitFor(() => expect(alternativeButtons()).toHaveLength(0));

            expect(confirm, 'RED import_Reinitialized_RegistersOnlyOneCaptureListener').toHaveBeenCalledExactlyOnceWith(replaceOne);
            expect(bridge.calls).toHaveBeenCalledTimes(1);
            expect(fetch).toHaveBeenCalledTimes(1);
            expect(importForm().dataset.extensionBridgeBypass).toBeUndefined();
        } finally {
            bridge.remove();
        }
    });

    it('import_DirtyDraftViaBridge_ConfirmAsksOnceAcrossBypassResubmit', async () => {
        const { confirm, fetch } = await prepareConfirmation(true);
        importForm().querySelector<HTMLInputElement>('input[name="DeckUrl"]')!.value = 'https://moxfield.com/decks/example';
        const bridge = bridgeStandIn(true);
        try {
            addConfirmationAlternative();
            submitImport();
            await vi.waitFor(() => expect(alternativeButtons()).toHaveLength(0));

            expect(confirm).toHaveBeenCalledExactlyOnceWith(replaceOne);
            expect(bridge.calls).toHaveBeenCalledTimes(1);
            expect(fetch).toHaveBeenCalledTimes(2);
        } finally {
            bridge.remove();
        }
    });

    it('import_CanceledBridgeBypass_ConsumesItsSubmitRecord', async () => {
        const { confirm, fetch } = await prepareConfirmation(true);
        addConfirmationAlternative();
        const form = importForm();
        form.querySelector<HTMLInputElement>('input[name="DeckUrl"]')!.value = 'https://moxfield.com/decks/example';
        const bridge = bridgeStandIn(true, false);
        try {
            submitImport();
            // Cancel after window capture so the page handler cannot consume the bypass record.
            form.addEventListener('submit', event => event.preventDefault(), { once: true });
            bridge.releases[0]();
            expect(fetch).toHaveBeenCalledTimes(1);

            assignForConfirmation('Arcane Signet', 'core');
            confirm.mockClear();
            submitImport();
            bridge.releases[1]();
            await vi.waitFor(() => expect(alternativeButtons()).toHaveLength(0));

            expect(confirm).toHaveBeenCalledExactlyOnceWith(
                'Replace this draft with the new import? 1 alternative and 1 assigned card will be discarded. This cannot be undone.');
            expect(fetch).toHaveBeenCalledTimes(2);
        } finally {
            bridge.remove();
        }
    });

    const nextImport = { ...imported, baselineMainboardEntries: [{ name: 'Sol Ring', quantity: 1 }] };
    const startPendingImport = (fetch: ReturnType<typeof vi.fn>, submit = submitImport) => {
        const { pending, resolveResponse } = holdResponse();
        fetch.mockReturnValueOnce(pending);
        submit();
        expect(fetch).toHaveBeenCalledTimes(2);
        return async (ok = true) => {
            resolveResponse({ ok, json: async () => ok ? nextImport : { message: 'Import failed.' } });
            // Let the fetch and response-body continuations finish before inspecting the UI.
            await new Promise<void>(done => setTimeout(done, 0));
        };
    };
    const unassignedRows = () => document.querySelectorAll('[data-deck-modules-entries="unassigned"] input[aria-label^="Select "]');
    const expectNextImport = () => {
        expect(alternativeButtons()).toHaveLength(0);
        expect(unassignedRows()).toHaveLength(1);
        expect(unassignedRows()[0].getAttribute('aria-label')).toBe('Select Sol Ring');
    };

    it.each([true, false])('import_PendingRequest_SetsAndClearsFormAndButtonBusy (success: %s)', async ok => {
        const { fetch } = await prepareConfirmation(true);
        const form = importForm();
        const button = form.querySelector<HTMLButtonElement>('button[type="submit"]')!;
        const release = startPendingImport(fetch);

        try {
            expect(form.getAttribute('aria-busy')).toBe('true');
            expect(button.disabled).toBe(true);
        } finally {
            await release(ok);
        }
        expect(form.hasAttribute('aria-busy')).toBe(false);
        expect(button.disabled).toBe(false);
    });

    it('import_PendingRequest_BlockedSubmitAnnouncesStatusWithoutError', async () => {
        const { confirm, fetch } = await prepareConfirmation(true);
        const release = startPendingImport(fetch);

        try {
            expect(submitImport()).toBe(false);
            expect(feedback('import', 'live').textContent).toBe('An import is already running.');
            expect(feedback('import', 'error').textContent).toBe('');
            expect(confirm).not.toHaveBeenCalled();
            expect(fetch).toHaveBeenCalledTimes(2);
        } finally {
            await release();
        }
    });

    it('import_PendingRequest_BlockedBridgeBypassAnnouncesStatusWithoutError', async () => {
        const { fetch } = await prepareConfirmation(true);
        const bridge = bridgeStandIn(true, false);
        try {
            submitImport();
            bridge.disarm();
            const release = startPendingImport(fetch);
            try {
                bridge.releases[0]();
                expect(feedback('import', 'live').textContent).toBe('An import is already running.');
                expect(feedback('import', 'error').textContent).toBe('');
                expect(fetch).toHaveBeenCalledTimes(2);
            } finally {
                await release();
            }
        } finally {
            bridge.remove();
        }
    });

    it('import_DraftChangedWhileRequestPending_CancelKeepsNewerDraft', async () => {
        const { confirm, fetch } = await prepareConfirmation(false);
        const release = startPendingImport(fetch);
        expect(confirm).not.toHaveBeenCalled();
        addConfirmationAlternative();
        const stored = storedDraft();
        const live = feedback('import', 'live').textContent;
        const error = feedback('import', 'error').textContent;
        await release();

        expect(confirm, 'RED import_DraftChangedWhileRequestPending_CancelKeepsNewerDraft').toHaveBeenCalledExactlyOnceWith(replaceOne);
        expect(alternativeButtons()).toHaveLength(1);
        expect(storedDraft()).toBe(stored);
        expect(feedback('import', 'live').textContent).toBe(live);
        expect(feedback('import', 'error').textContent).toBe(error);
    });

    it('import_DraftChangedWhileRequestPending_ConfirmAppliesResponse', async () => {
        const { confirm, fetch } = await prepareConfirmation(true);
        const release = startPendingImport(fetch);
        expect(confirm).not.toHaveBeenCalled();
        addConfirmationAlternative();
        await release();

        expect(confirm, 'RED import_DraftChangedWhileRequestPending_ConfirmAppliesResponse').toHaveBeenCalledExactlyOnceWith(replaceOne);
        expectNextImport();
    });

    it('import_UnchangedDraftWhilePending_AppliesWithoutConfirm', async () => {
        const { confirm, fetch } = await prepareConfirmation(false);
        await startPendingImport(fetch)();

        expect(confirm).not.toHaveBeenCalled();
        expectNextImport();
    });

    it('import_RestartWhileRequestPending_DiscardsResponse', async () => {
        const { confirm, fetch } = await prepareConfirmation(true);
        addConfirmationAlternative();
        const release = startPendingImport(fetch);
        expect(confirm).toHaveBeenCalledExactlyOnceWith(replaceOne);
        restartButton().click();
        expect(confirm).toHaveBeenNthCalledWith(2, restartOne);
        const stored = storedDraft();
        await release();

        expect(unassignedRows().length, 'RED import_RestartWhileRequestPending_DiscardsResponse').toBe(0);
        expect(storedDraft()).toBe(stored);
        expect(confirm).toHaveBeenCalledTimes(2);
        expect(feedback('import', 'live').textContent).toBe('');
        expect(feedback('import', 'error').textContent).toBe('');
    });

    it('import_FailedResponseAfterRestart_WritesNoError', async () => {
        const { confirm, fetch } = await prepareConfirmation(false);
        const release = startPendingImport(fetch);
        restartButton().click();
        await release(false);

        expect(feedback('import', 'error').textContent, 'RED import_FailedResponseAfterRestart_WritesNoError').toBe('');
        expect(document.querySelector('[data-deck-modules-stage]')!.getAttribute('data-deck-modules-stage')).toBe('empty');
        expect(storedDraft()).toBeNull();
        expect(confirm).not.toHaveBeenCalled();
    });

    it('import_SecondSubmitWhilePending_SendsNoSecondRequest', async () => {
        const { confirm, fetch } = await prepareConfirmation(true);
        const release = startPendingImport(fetch);
        assignForConfirmation('Arcane Signet', 'core');
        try {
            submitImport();
            expect(fetch.mock.calls.length, 'RED import_SecondSubmitWhilePending_SendsNoSecondRequest').toBe(2);
            expect(confirm).not.toHaveBeenCalled();
        } finally {
            await release();
        }

        expect(confirm).toHaveBeenCalledExactlyOnceWith(
            'Replace this draft with the new import? 0 alternatives and 1 assigned card will be discarded. This cannot be undone.');
        expectNextImport();
    });

    it('import_BypassWhileImporting_SendsNoSecondRequest', async () => {
        const { confirm, fetch } = await prepareConfirmation(false);
        const bridge = bridgeStandIn(true, false);
        try {
            submitImport();
            expect(bridge.calls).toHaveBeenCalledTimes(1);
            expect(fetch).toHaveBeenCalledTimes(1);
            bridge.disarm();
            const release = startPendingImport(fetch);
            try {
                bridge.releases[0]();
                expect(fetch.mock.calls.length, 'RED import_BypassWhileImporting_SendsNoSecondRequest').toBe(2);
            } finally {
                await release();
            }

            expectNextImport();
            expect(confirm).not.toHaveBeenCalled();
        } finally {
            bridge.remove();
        }
    });

    it('import_DraftChangedDuringBridgeFetch_AsksBeforeRequest', async () => {
        const { confirm, fetch } = await prepareConfirmation(false);
        const bridge = bridgeStandIn(true, false);
        try {
            submitImport();
            expect(fetch).toHaveBeenCalledTimes(1);
            addConfirmationAlternative();
            const stored = storedDraft();
            bridge.releases[0]();

            expect(confirm.mock.calls.length, 'RED import_DraftChangedDuringBridgeFetch_AsksBeforeRequest').toBe(1);
            expect(confirm).toHaveBeenCalledExactlyOnceWith(replaceOne);
            expect(fetch).toHaveBeenCalledTimes(1);
            expect(alternativeButtons()).toHaveLength(1);
            expect(storedDraft()).toBe(stored);
        } finally {
            bridge.remove();
        }
    });

    it('import_RestartDuringOneBridgeFetch_DropsLateResubmit', async () => {
        const { confirm, fetch } = await prepareConfirmation(false);
        const bridge = bridgeStandIn(true, false);
        try {
            submitImport();
            expect(fetch).toHaveBeenCalledTimes(1);
            restartButton().click();
            bridge.releases[0]();

            expect(fetch.mock.calls.length, 'RED import_RestartDuringOneBridgeFetch_DropsLateResubmit').toBe(1);
            expect(document.querySelector('[data-deck-modules]')!.getAttribute('data-deck-modules-stage')).toBe('empty');
            expect(unassignedRows()).toHaveLength(0);
            expect(storedDraft()).toBeNull();
            expect(feedback('import', 'error').textContent).toBe('');
            expect(confirm).not.toHaveBeenCalled();
        } finally {
            bridge.remove();
        }
    });

    it('import_StaggeredBridgeCompletions_AsksAfterEdit', async () => {
        const { confirm, fetch } = await prepareConfirmation(false);
        const bridge = bridgeStandIn(true, false);
        try {
            submitImport();
            submitImport();
            expect(bridge.calls).toHaveBeenCalledTimes(2);
            expect(fetch).toHaveBeenCalledTimes(1);
            const resolveFirstRequest = startPendingImport(fetch, bridge.releases[0]);
            expect(confirm).not.toHaveBeenCalled();
            await resolveFirstRequest();
            expectNextImport();

            assignForConfirmation('Sol Ring', 'core');
            const stored = storedDraft();
            bridge.releases[1]();

            expect(fetch.mock.calls.length, 'RED import_StaggeredBridgeCompletions_AsksAfterEdit').toBe(2);
            expect(confirm).toHaveBeenCalledExactlyOnceWith(
                'Replace this draft with the new import? 0 alternatives and 1 assigned card will be discarded. This cannot be undone.');
            expect(document.querySelector('[data-deck-modules-entries="core"] input[aria-label="Select Sol Ring"]')).not.toBeNull();
            expect(storedDraft()).toBe(stored);
        } finally {
            bridge.remove();
        }
    });

    it('importNotice_NotShownAfterReload', async () => {
        const api = deckModulesApi();
        api.initialize();
        await importDraft();
        expect(importBanners().length, 'RED importNotice_NotShownAfterReload').toBe(1);
        const stored = window.sessionStorage.getItem('deckflow.deck-modules.v1');
        expect(stored).not.toBeNull();
        expect(JSON.parse(stored!)).not.toHaveProperty('importNotice');

        api.initialize();
        expect(document.querySelector('[data-deck-modules-count="unassigned"]')!.textContent).toBe('3');
        expect(importBanners().length).toBe(0);
    });

    const importPoolDraft = async (response: typeof imported, count: string) => {
        const fetchMock = vi.fn().mockResolvedValue({ ok: true, json: async () => response });
        vi.stubGlobal('fetch', fetchMock);
        deckModulesApi().initialize();
        document.querySelector<HTMLInputElement>('input[name="DeckUrl"]')!.value = 'https://example.test/deck';
        document.querySelector<HTMLFormElement>('[data-deck-modules-import-form]')!
            .dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
        await vi.waitFor(() => expect(document.querySelector('[data-deck-modules-count="unassigned"]')!.textContent).toBe(count));
        return fetchMock;
    };

    const unassignedCardCells = () => Array.from(
        document.querySelectorAll<HTMLTableRowElement>('[data-deck-modules-entries="unassigned"] tr'),
        row => row.cells[2],
    );

    const moveSideCardToCore = () => {
        document.querySelector<HTMLInputElement>('[data-deck-modules-entries="unassigned"] input[aria-label="Select Side Card"]')!.checked = true;
        document.querySelector<HTMLButtonElement>('[data-deck-modules-move="unassigned:core"]')!.click();
    };

    it('importDeck_SwapPoolEntries_SeedUnassignedAfterBaseline', async () => {
        const response = { ...imported, swapPoolEntries: [
            { name: 'Side Card', quantity: 1, board: 'sideboard' },
            { name: 'Maybe Card', quantity: 2, board: 'Maybeboard' },
            { name: 'Able Side', quantity: 1, board: 'sideboard' },
        ] };

        await importPoolDraft(response, '7');

        expect(unassignedCardCells().map(cell => cell.firstChild?.textContent)).toEqual([
            ...imported.baselineMainboardEntries.map(entry => entry.name), 'Side Card', 'Maybe Card', 'Able Side',
        ]);
    });

    it('renderRows_SwapBoardEntry_ShowsOriginBadgeOnly', async () => {
        const response = { ...imported, swapPoolEntries: [
            { name: 'Side Card', quantity: 1, board: 'sideboard' },
            { name: 'Maybe Card', quantity: 2, board: 'Maybeboard' },
            { name: '<b>Markup Side</b>', quantity: 1, board: 'sideboard' },
        ], baselineMainboardEntries: [
            { ...imported.baselineMainboardEntries[0], board: 'mainboard' },
            ...imported.baselineMainboardEntries.slice(1),
        ] };

        await importPoolDraft(response, '7');

        const [firstBaseline, secondBaseline, thirdBaseline, side, maybe, literal] = unassignedCardCells();
        for (const cell of [firstBaseline, secondBaseline, thirdBaseline]) {
            expect(cell.closest('tr')!.querySelector('.deck-modules__origin')).toBeNull();
        }
        expect(Array.from(side.closest('tr')!.querySelectorAll('.deck-modules__origin'), badge => badge.textContent)).toEqual(['Sideboard']);
        expect(Array.from(maybe.closest('tr')!.querySelectorAll('.deck-modules__origin'), badge => badge.textContent)).toEqual(['Maybeboard']);
        expect(side.closest('tr')!.querySelector('input[type="checkbox"]')!.getAttribute('aria-label')).toBe('Select Side Card');
        expect(literal.textContent?.startsWith('<b>Markup Side</b>')).toBe(true);
        expect(literal.querySelector('b')).toBeNull();
        expect(literal.children).toHaveLength(1);
        expect(literal.firstElementChild?.matches('.deck-modules__origin')).toBe(true);
    });

    it('move_SwapBoardEntry_KeepsBadgeInDestination', async () => {
        const response = { ...imported, swapPoolEntries: [{ name: 'Side Card', quantity: 1, board: 'sideboard' }] };
        await importPoolDraft(response, '4');

        moveSideCardToCore();

        const coreRow = document.querySelector('[data-deck-modules-entries="core"] tr')!;
        expect(coreRow.textContent).toContain('Side Card');
        expect(coreRow.querySelector('.deck-modules__origin')?.textContent).toBe('Sideboard');
    });

    it('importDeck_SwapPoolEntries_NotStoredAndBaselineNotWidened', async () => {
        const response = { ...imported, swapPoolEntries: [{ name: 'Side Card', quantity: 1, board: 'sideboard' }] };
        await importPoolDraft(response, '4');

        const stored = JSON.parse(window.sessionStorage.getItem('deckflow.deck-modules.v1')!);
        expect(stored).not.toHaveProperty('swapPoolEntries');
        expect(stored.baselineMainboardEntries).toHaveLength(3);
        expect(stored.version).toBe(1);
    });

    it('restore_CurrentBuildDraft_RendersWithoutBadgesOrMessage', () => {
        const entries = [
            { name: 'Stored Mainboard Card', quantity: 1, board: 'mainboard' },
            { name: 'Stored Card Without Board', quantity: 1 },
        ];
        window.sessionStorage.setItem('deckflow.deck-modules.v1', JSON.stringify({
            version: 1,
            baselineToken: imported.baselineToken,
            commandZone: imported.commandZone,
            baselineMainboardEntries: entries,
            unassignedEntries: entries,
            coreEntries: [],
            alternatives: [],
            selectedAlternativeId: '',
        }));

        deckModulesApi().initialize();

        expect(unassignedCardCells().map(cell => cell.textContent)).toEqual(entries.map(entry => entry.name));
        expect(document.querySelector('.deck-modules__origin')).toBeNull();
        document.querySelectorAll('[data-deck-modules-error]').forEach(line => expect(line.textContent).toBe(''));
    });

    it('compile_SwapCardInCore_PostsOriginalBoardAndUnwidenedBaseline', async () => {
        const response = { ...imported, swapPoolEntries: [{ name: 'Side Card', quantity: 1, board: 'sideboard' }] };
        const fetchMock = await importPoolDraft(response, '4');
        moveSideCardToCore();
        addTwoAlternatives();

        document.querySelector<HTMLButtonElement>('[data-deck-modules-compile]')!.click();

        await vi.waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(2));
        const request = JSON.parse(fetchMock.mock.calls[1][1].body);
        expect(request.coreEntries[0]).toMatchObject({ name: 'Side Card', board: 'sideboard' });
        expect(request.baselineMainboardEntries).toEqual(imported.baselineMainboardEntries);
    });

    it('initialize_PreventedBridgeSubmit_DoesNotImportUntilBypassResubmit', async () => {
        const fetchMock = vi.fn().mockResolvedValue({ ok: true, json: async () => imported });
        vi.stubGlobal('fetch', fetchMock);
        deckModulesApi().initialize();
        const form = document.querySelector<HTMLFormElement>('[data-deck-modules-import-form]')!;
        const interceptedSubmit = new Event('submit', { bubbles: true, cancelable: true });
        interceptedSubmit.preventDefault();

        form.dispatchEvent(interceptedSubmit);

        expect(fetchMock).not.toHaveBeenCalled();
        form.querySelector<HTMLInputElement>('input[name="DeckUrl"]')!.value = 'https://example.test/deck';
        form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
        await vi.waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(1));
    });

    it('initialize_EmptyDraft_SetsGuidanceStageAndNextAction', () => {
        deckModulesApi().initialize();
        expect(document.querySelector('[data-deck-modules]')!.getAttribute('data-deck-modules-stage')).toBe('empty');
        expect(document.querySelector('[data-deck-modules-next]')!.textContent).toBe('Start by importing a baseline deck below.');
    });

    it('serverRenderedEmptyStage_IsPresentBeforeInitialization', () => {
        expect(document.querySelector('[data-deck-modules]')!.getAttribute('data-deck-modules-stage')).toBe('empty');
    });

    it('importDeck_PasteTextMode_PostsPasteTextPayload', async () => {
        const fetchMock = vi.fn().mockResolvedValue({ ok: true, json: async () => imported });
        vi.stubGlobal('fetch', fetchMock);
        deckModulesApi().initialize();
        document.querySelector<HTMLSelectElement>('select[name="DeckInputSource"]')!.value = 'PasteText';
        document.querySelector<HTMLTextAreaElement>('textarea[name="DeckText"]')!.value = '  1 Sol Ring  ';
        document.querySelector<HTMLFormElement>('[data-deck-modules-import-form]')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
        await vi.waitFor(() => expect(fetchMock).toHaveBeenCalled());
        expect(JSON.parse(fetchMock.mock.calls[0][1].body)).toEqual({ activeSource: 'PasteText', pasteText: '1 Sol Ring' });
    });

    it('importDeck_PasteTextModeWithEmptyText_FallsBackToUrl', async () => {
        const fetchMock = vi.fn().mockResolvedValue({ ok: true, json: async () => imported });
        vi.stubGlobal('fetch', fetchMock);
        deckModulesApi().initialize();
        document.querySelector<HTMLSelectElement>('select[name="DeckInputSource"]')!.value = 'PasteText';
        document.querySelector<HTMLInputElement>('input[name="DeckUrl"]')!.value = '  https://example.test/deck  ';
        document.querySelector<HTMLFormElement>('[data-deck-modules-import-form]')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
        await vi.waitFor(() => expect(fetchMock).toHaveBeenCalled());
        expect(JSON.parse(fetchMock.mock.calls[0][1].body)).toEqual({ activeSource: 'PublicUrl', url: 'https://example.test/deck' });
    });

    it('renderBalance_EnabledCompileHasNoBlockedDescriptionAndDisabledExportHasItsOwnReason', async () => {
        deckModulesApi().initialize(); await importDraft(); addTwoAlternatives();
        const compile = document.querySelector<HTMLButtonElement>('[data-deck-modules-compile]')!;
        const exportButton = document.querySelector<HTMLButtonElement>('[data-deck-modules-export]')!;
        expect(compile.getAttribute('aria-disabled')).toBe('false');
        expect(compile.hasAttribute('aria-describedby')).toBe(false);
        expect(exportButton.getAttribute('aria-describedby')).toBe('deck-modules-export-blocked');
        expect(document.querySelector('[data-deck-modules-blocked="export"]')!.textContent).toBe('Compile first — there is nothing to download yet.');
    });

    it('renderBalance_StructurallyInvalidCompilation_BlocksDownloadButAllowsCopy', async () => {
        deckModulesApi().initialize(); await importDraft(); addTwoAlternatives();
        const fetchMock = vi.fn().mockResolvedValue({ ok: true, json: async () => ({ isStructurallyValid: false, diagnostics: [{ rule: 'TotalCardCount' }] }) });
        vi.stubGlobal('fetch', fetchMock);
        const compile = document.querySelector<HTMLButtonElement>('[data-deck-modules-compile]')!;
        const exportButton = document.querySelector<HTMLButtonElement>('[data-deck-modules-export]')!;
        const copy = document.querySelector<HTMLButtonElement>('[data-deck-modules-copy]')!;
        compile.click();
        await vi.waitFor(() => expect(compile.getAttribute('aria-disabled')).toBe('false'));
        expect(exportButton.getAttribute('aria-disabled')).toBe('true');
        expect(exportButton.getAttribute('aria-describedby')).toBe('deck-modules-export-blocked');
        expect(document.querySelector('[data-deck-modules-blocked="export"]')!.textContent).toBe('Resolve the compilation diagnostics before downloading compiled text.');
        expect(copy.getAttribute('aria-disabled')).toBe('false');
        exportButton.click();
        expect(fetchMock).toHaveBeenCalledTimes(1);
        expect(fetchMock).not.toHaveBeenCalledWith('/deck-modules/export', expect.anything());
    });

    it('renderBalance_StructurallyValidCompilationWithBannedCard_AllowsDownload', async () => {
        deckModulesApi().initialize(); await importDraft(); addTwoAlternatives();
        vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: true, json: async () => ({ isStructurallyValid: true, diagnostics: [{ rule: 'BannedCard' }] }) }));
        const compile = document.querySelector<HTMLButtonElement>('[data-deck-modules-compile]')!;
        compile.click();
        await vi.waitFor(() => expect(compile.getAttribute('aria-disabled')).toBe('false'));
        expect(document.querySelector('[data-deck-modules-export]')!.getAttribute('aria-disabled')).toBe('false');
    });

    it('renderBalance_RecompileToStructurallyValid_ReenablesDownload', async () => {
        deckModulesApi().initialize(); await importDraft(); addTwoAlternatives();
        vi.stubGlobal('fetch', vi.fn()
            .mockResolvedValueOnce({ ok: true, json: async () => ({ isStructurallyValid: false, diagnostics: [{ rule: 'TotalCardCount' }] }) })
            .mockResolvedValueOnce({ ok: true, json: async () => ({ isStructurallyValid: true, diagnostics: [] }) }));
        const compile = document.querySelector<HTMLButtonElement>('[data-deck-modules-compile]')!;
        const exportButton = document.querySelector<HTMLButtonElement>('[data-deck-modules-export]')!;
        compile.click();
        await vi.waitFor(() => expect(compile.getAttribute('aria-disabled')).toBe('false'));
        expect(exportButton.getAttribute('aria-disabled')).toBe('true');
        compile.click();
        await vi.waitFor(() => expect(compile.getAttribute('aria-disabled')).toBe('false'));
        expect(exportButton.getAttribute('aria-disabled')).toBe('false');
        expect(exportButton.hasAttribute('aria-describedby')).toBe(false);
    });

    it('renderBalance_UnbalancedAlternatives_PunctuatesBlockedSummary', async () => {
        deckModulesApi().initialize(); await importDraft(); addTwoAlternatives();
        const stored = JSON.parse(window.sessionStorage.getItem('deckflow.deck-modules.v1')!);
        stored.alternatives[0].mainboardEntries = [{ name: 'Strategy Card', quantity: 1 }];
        stored.alternatives[1].mainboardEntries = [];
        window.sessionStorage.setItem('deckflow.deck-modules.v1', JSON.stringify(stored));
        deckModulesApi().initialize();

        expect(document.querySelector('[data-deck-modules-blocked-summary]')!.textContent).toBe('Plan A: unbalanced — 1 cards, expected 0. Balance alternatives before compiling.');
    });

    it('renderBalance_DisabledActionsUseTheirOwnDescriptions', () => {
        deckModulesApi().initialize();
        const expectedReasons = {
            compile: 'Import a deck before compiling.',
            analyze: 'Import a deck before analyzing.',
            export: 'Import a deck before downloading compiled text.',
            copy: 'Import a deck before copying compiled text.',
        };
        (Object.keys(expectedReasons) as Array<keyof typeof expectedReasons>).forEach(action => {
            const button = document.querySelector<HTMLButtonElement>(`[data-deck-modules-${action}]`)!;
            expect(button.getAttribute('aria-describedby')).toBe(`deck-modules-${action}-blocked`);
            expect(document.querySelector(`[data-deck-modules-blocked="${action}"]`)!.textContent).toBe(expectedReasons[action]);
        });
    });

    it('renderBalance_SummaryUsesFirstBlockedActionReason', () => {
        deckModulesApi().initialize();
        expect(document.querySelector('[data-deck-modules-blocked-summary]')!.textContent).toBe('Import a deck before compiling.');
    });

    it('renderBalance_SummaryUsesExportReasonWhenBalancedAndUncompiled', async () => {
        deckModulesApi().initialize(); await importDraft(); addTwoAlternatives();
        expect(document.querySelector('[data-deck-modules-blocked-summary]')!.textContent).toBe('Compile first — there is nothing to download yet.');
    });

    it('renderBalance_SummaryClearsWhenCompilationExists', async () => {
        const compilation = { totalCardCount: 3, diagnostics: [] };
        vi.stubGlobal('fetch', vi.fn().mockResolvedValueOnce({ ok: true, json: async () => imported }).mockResolvedValueOnce({ ok: true, json: async () => compilation }));
        deckModulesApi().initialize(); await importDraft(); addTwoAlternatives();
        document.querySelector<HTMLButtonElement>('[data-deck-modules-compile]')!.click();
        await vi.waitFor(() => expect(document.querySelector('[data-deck-modules-blocked-summary]')!.textContent).toBe(''));
    });

    it('render_OneUnassignedCardUsesSingularNextStep', async () => {
        vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: true, json: async () => ({ ...imported, baselineMainboardEntries: [{ name: 'Arcane Signet', quantity: 1 }] }) }));
        deckModulesApi().initialize();
        document.querySelector<HTMLInputElement>('input[name="DeckUrl"]')!.value = 'https://example.test/deck';
        document.querySelector<HTMLFormElement>('[data-deck-modules-import-form]')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
        await vi.waitFor(() => expect(document.querySelector('[data-deck-modules-count="unassigned"]')!.textContent).toBe('1'));
        addTwoAlternatives();
        expect(document.querySelector('[data-deck-modules-next]')!.textContent).toBe('Ready. 1 card left in Unassigned will be left out of every configuration. Compile modules for the 100-card list and the IN/OUT/RESET checklist.');
    });

    it('render_NoUnassignedCards_KeepsOriginalReadyLine', async () => {
        deckModulesApi().initialize();
        await importDraft();
        addTwoAlternatives();
        document.querySelectorAll<HTMLInputElement>('[data-deck-modules-entries="unassigned"] input')
            .forEach(input => { input.checked = true; });
        document.querySelector<HTMLButtonElement>('[data-deck-modules-move="unassigned:core"]')!.click();

        expect(document.querySelector('[data-deck-modules-next]')!.textContent)
            .toBe('Ready. Compile modules for the 100-card list and the IN/OUT/RESET checklist.');
    });

    it('render_UnbalancedWithUnassigned_ShowsBalanceLineFirst', async () => {
        deckModulesApi().initialize();
        await importDraft();
        addTwoAlternatives();
        document.querySelector<HTMLInputElement>('[data-deck-modules-entries="unassigned"] input')!.checked = true;
        document.querySelector<HTMLButtonElement>('[data-deck-modules-move="unassigned:strategy"]')!.click();

        expect(document.querySelector('[data-deck-modules-next]')!.textContent)
            .toContain('Match them to enable Compile.');
    });

    const importWithSwapPool = {
        ...imported,
        swapPoolEntries: [
            { name: 'Side Card', quantity: 1, board: 'sideboard' },
            { name: 'Maybe Card', quantity: 2, board: 'maybeboard' },
        ],
    };

    it('importDeck_WithSwapPool_AnnouncesPerBoardCounts', async () => {
        await importPoolDraft(importWithSwapPool, '6');

        expect(feedback('import', 'live').textContent)
            .toBe('Baseline imported: 3 mainboard, 2 maybeboard and 1 sideboard cards. Add two alternatives to begin assignment.');
    });

    it('importDeck_WithEmptySwapPool_AnnouncesMainboardOnly', async () => {
        const response = { ...imported, swapPoolEntries: [] };
        await importPoolDraft(response, '3');

        expect(feedback('import', 'live').textContent)
            .toBe('Baseline imported: 3 mainboard cards. Add two alternatives to begin assignment.');
    });

    it('importDeck_OneMainboardCard_UsesSingularNoun', async () => {
        const response = { ...imported, baselineMainboardEntries: imported.baselineMainboardEntries.slice(0, 1), swapPoolEntries: [] };
        await importPoolDraft(response, '1');

        expect(feedback('import', 'live').textContent)
            .toBe('Baseline imported: 1 mainboard card. Add two alternatives to begin assignment.');
    });

    it('importDeck_WithoutSwapPoolField_AnnouncesOriginalSentence', async () => {
        await importPoolDraft(imported, '3');

        expect(feedback('import', 'live').textContent)
            .toBe('Baseline imported. Add two alternatives to begin assignment.');
    });

    it('move_WithoutSelection_WritesOnlyToSourcePanelZone', async () => {
        deckModulesApi().initialize();
        await importDraft();
        // Start with empty feedback so any message outside Core comes from the Move.
        feedback('import', 'live').textContent = '';

        document.querySelector<HTMLButtonElement>('[data-deck-modules-move="core:unassigned"]')!.click();

        expect(feedback('core', 'live').textContent, 'RED move_WithoutSelection_WritesOnlyToSourcePanelZone')
            .toBe('Select cards in Core first.');
        expect(feedback('core', 'error').textContent).toBe('');
        for (const zone of ['import', 'configuration', 'unassigned', 'strategy', 'mana', 'actions']) {
            expect(feedback(zone, 'live').textContent).toBe('');
            expect(feedback(zone, 'error').textContent).toBe('');
        }
    });

    it('move_Success_WritesToSourcePanelZone', async () => {
        deckModulesApi().initialize();
        await importDraft();
        document.querySelector<HTMLInputElement>('[data-deck-modules-entries="unassigned"] input[aria-label="Select Arcane Signet"]')!.checked = true;

        document.querySelector<HTMLButtonElement>('[data-deck-modules-move="unassigned:core"]')!.click();

        expect(feedback('unassigned', 'live').textContent, 'RED move_Success_WritesToSourcePanelZone')
            .toBe('Moved 1 card entries from Unassigned to Core.');
    });

    const expectMoveToFocusCore = async (phoneWidth: boolean | undefined, focusArgs: FocusOptions[], message?: string) => {
        vi.stubGlobal('matchMedia', phoneWidth === undefined
            ? undefined
            : (query: string) => ({ matches: phoneWidth && query === '(max-width: 760px)' }));
        deckModulesApi().initialize();
        await importDraft();
        document.querySelector<HTMLInputElement>('[data-deck-modules-select^="unassigned:"]')!.checked = true;
        const coreFilter = document.querySelector<HTMLInputElement>('[data-deck-modules-filter="core"]')!;
        const focus = vi.spyOn(HTMLElement.prototype, 'focus');

        try {
            document.querySelector<HTMLButtonElement>('[data-deck-modules-move="unassigned:core"]')!.click();

            expect(document.activeElement).toBe(coreFilter);
            expect(focus.mock.contexts.at(-1)).toBe(coreFilter);
            expect(focus.mock.lastCall, message).toEqual(focusArgs);
        } finally {
            focus.mockRestore();
        }
    };

    it('move_AtPhoneWidth_FocusesDestinationWithoutScroll', async () => {
        await expectMoveToFocusCore(true, [{ preventScroll: true }], 'RED move_AtPhoneWidth_FocusesDestinationWithoutScroll');
    });

    it('move_AboveSevenSixty_FocusesWithDefaultScroll', async () => {
        await expectMoveToFocusCore(false, []);
    });

    it('move_WithoutMatchMedia_UsesDesktopFocus', async () => {
        await expectMoveToFocusCore(undefined, []);
    });


    const announcementCases = (() => {
        const diagnostic = (rule: string) => ({ rule, affectedIdentifiers: ['A', 'B', 'C'] });
        const cases: [unknown, string][] = [
            [{ diagnostics: [], isVerifiedLegal: true }, 'Compiled. No legality findings.'],
            [{ diagnostics: [], isVerifiedLegal: false }, 'Compiled.'],
            [{}, 'Compiled.'],
            [null, 'Compiled.'],
        ];
        for (const [rules, text] of [
            [['BannedCard'], 'Compiled. 1 legality finding.'],
            [['BannedCard', 'Singleton'], 'Compiled. 2 legality findings.'],
            [['UnverifiableCardFacts'], 'Compiled. No legality findings, 1 notice.'],
            [['UnverifiableCardFacts', 'ColorIdentityUnchecked'], 'Compiled. No legality findings, 2 notices.'],
            [['BannedCard', 'Singleton', 'UnverifiableCardFacts'], 'Compiled. 2 legality findings, 1 notice.'],
            [['BannedCard', 'UnverifiableCardFacts', 'ColorIdentityUnchecked'], 'Compiled. 1 legality finding, 2 notices.'],
            [['FutureRule'], 'Compiled. 1 legality finding.'],
        ] as [string[], string][]) cases.push([{ diagnostics: rules.map(diagnostic) }, text]);
        cases.push([{ diagnostics: ['oops'] }, 'Compiled. 1 legality finding.']);
        for (const [rules, text] of [
            [['UnverifiableCardFacts', 'ColorIdentityUnchecked'], 'Compiled. Legality was not checked.'],
            [[], 'Compiled. Legality was not checked.'],
            [['TotalCardCount', 'UnverifiableCardFacts'], 'Compiled. 1 legality finding. Legality was not checked.'],
            [['BannedCard', 'Overlap'], 'Compiled. 2 legality findings. Legality was not checked.'],
        ] as [string[], string][]) cases.push([{ diagnostics: rules.map(diagnostic), legalityLookupDisabled: true, isVerifiedLegal: true }, text]);
        return cases;
    })();
    it.each(announcementCases.map(([report, expected], index) => ({
        scenario: `EveryRow${index + 1}`, report, expected
    })))('legalityAnnouncement_$scenario_ReturnsSpecText', ({ report, expected }) => {
        expect(deckModulesApi().legalityAnnouncement(report), JSON.stringify(report)).toBe(expected);
    });
    it('legalityAnnouncement_CountsItemsNotCards', () => {
        expect(deckModulesApi().legalityAnnouncement({ diagnostics: [{ rule: 'BannedCard', affectedIdentifiers: ['A', 'B', 'C'] }] })).toBe('Compiled. 1 legality finding.');
    });
    it('legalityAnnouncement_DiagnosticsPresentButVerifiedLegal_NeverClaimsAllClear', () => {
        expect(deckModulesApi().legalityAnnouncement({ diagnostics: [{ rule: 'UnverifiableCardFacts' }], isVerifiedLegal: true })).toBe('Compiled. No legality findings, 1 notice.');
    });
    it('compile_FindingAndNoticeReport_AnnouncesBothCounts', async () => {
        await prepareAlternativeForm(); addTwoAlternatives();
        vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: true, json: async () => ({ diagnostics: [{ rule: 'BannedCard', affectedIdentifiers: ['Black Lotus'] }, { rule: 'UnverifiableCardFacts', affectedIdentifiers: ['Sol Ring'] }] }) }));
        document.querySelector<HTMLButtonElement>('[data-deck-modules-compile]')!.click();
        await vi.waitFor(() => expect(document.querySelector('[data-deck-modules-feedback="actions"] [data-deck-modules-live]')!.textContent).toBe('Compiled. 1 legality finding, 1 notice.'));
    });

    it('compile_SuccessAndFailure_WriteToActionsZone', async () => {
        deckModulesApi().initialize();
        await importDraft();
        addTwoAlternatives();
        vi.stubGlobal('fetch', vi.fn().mockResolvedValueOnce(compileResponse()).mockResolvedValueOnce(compileFailure()));
        const compile = document.querySelector<HTMLButtonElement>('[data-deck-modules-compile]')!;

        compile.click();

        await vi.waitFor(() => expect(feedback('actions', 'live').textContent, 'RED compile_SuccessAndFailure_WriteToActionsZone')
            .toBe('Compiled.'));

        compile.click();

        const error = feedback('actions', 'error');
        await vi.waitFor(() => expect(error.textContent).toBe('<b>Boom</b>'));
        expect(error.childElementCount).toBe(0);
        expect(feedback('actions', 'live').textContent).toBe('');
    });

    it.each([
        ['Your Deck Modules session has expired or is invalid. Re-import the deck to continue.', 'Your Deck Modules session has expired or is invalid. Re-import the deck to continue.'],
        ['Session expired.', 'Session expired. Import again to continue.'],
        ['Session expired. IMPORT the deck again.', 'Session expired. IMPORT the deck again.'],
    ])('compile_ExpiredSession_ShowsSingleImportHint (%s)', async (message, expected) => {
        deckModulesApi().initialize();
        await importDraft();
        addTwoAlternatives();
        vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: false, json: async () => ({ message }) }));
        document.querySelector<HTMLButtonElement>('[data-deck-modules-compile]')!.click();
        await vi.waitFor(() => expect(feedback('actions', 'error').textContent).toBe(expected));
    });

    it('restart_WritesDraftClearedToImportZone', async () => {
        deckModulesApi().initialize();
        await importDraft();
        submitEmptyImport();
        expect(feedback('import', 'error').textContent).toBe('Enter a deck URL or paste a decklist.');
        document.querySelector<HTMLButtonElement>('[data-deck-modules-restart]')!.click();

        expect(feedback('import', 'live').textContent).toBe('Draft cleared.');
        expect(feedback('import', 'error').textContent, 'RED restart_WritesDraftClearedToImportZone').toBe('');
    });

    it('importZone_StatusAndErrorClearEachOther', async () => {
        deckModulesApi().initialize();
        submitEmptyImport();
        expect(feedback('import', 'error').textContent).toBe('Enter a deck URL or paste a decklist.');
        await importDraft();

        expect(feedback('import', 'live').textContent).toBe('Baseline imported. Add two alternatives to begin assignment.');
        expect(feedback('import', 'error').textContent, 'RED importZone_StatusAndErrorClearEachOther').toBe('');

        submitEmptyImport();

        expect(feedback('import', 'error').textContent).toBe('Enter a deck URL or paste a decklist.');
        expect(feedback('import', 'live').textContent).toBe('');
    });

    it('actionStart_ClearsItsZoneFirst', async () => {
        deckModulesApi().initialize();
        await importDraft();
        const importSummary = 'Baseline imported. Add two alternatives to begin assignment.';
        expect(feedback('import', 'live').textContent).toBe(importSummary);

        document.querySelector<HTMLButtonElement>('[data-deck-modules-add-alternative]')!.click();

        const configurationError = feedback('configuration', 'error');
        expect(configurationError.textContent, 'RED actionStart_ClearsItsZoneFirst').toContain('Enter a strategy name');
        addTwoAlternatives();
        expect(configurationError.textContent).toBe('');
        expect(feedback('import', 'live').textContent).toBe(importSummary);

        const compile = document.querySelector<HTMLButtonElement>('[data-deck-modules-compile]')!;
        const actionsError = feedback('actions', 'error');
        const actionsLive = feedback('actions', 'live');
        vi.stubGlobal('fetch', vi.fn().mockResolvedValueOnce(compileFailure()));
        compile.click();
        await vi.waitFor(() => expect(actionsError.textContent).toBe('<b>Boom</b>'));

        const { pending: pendingCompile, resolveResponse: resolveCompile } = holdResponse();
        const fetchMock = vi.fn().mockReturnValueOnce(pendingCompile);
        vi.stubGlobal('fetch', fetchMock);
        const configurationLive = feedback('configuration', 'live');
        const previousConfigurationLive = configurationLive.textContent;
        compile.click();

        try {
            expect(fetchMock).toHaveBeenCalledTimes(1);
            expect(actionsError.textContent).toBe('');
            expect(actionsLive.textContent).toBe('');
            expect(feedback('import', 'live').textContent).toBe(importSummary);
            expect(configurationError.textContent).toBe('');
            expect(configurationLive.textContent).toBe(previousConfigurationLive);
        } finally {
            resolveCompile(compileResponse());
            await vi.waitFor(() => expect(compile.getAttribute('aria-disabled')).toBe('false'));
        }
    });

    it('renderPanels_SwapCardsCountInReconciliationDenominator', async () => {
        await importPoolDraft(importWithSwapPool, '6');
        const reconciliation = document.querySelector('[data-deck-modules-reconciliation]')!;
        expect(reconciliation.textContent).toBe('6 of 6 baseline cards assigned or unassigned.');

        addTwoAlternatives();
        const selectAlternative = (index: number) =>
            document.querySelectorAll<HTMLButtonElement>('[data-deck-modules-alternative]')[index].click();
        selectAlternative(0);
        document.querySelector<HTMLInputElement>('[data-deck-modules-entries="unassigned"] input[aria-label="Select Side Card"]')!.checked = true;
        document.querySelector<HTMLButtonElement>('[data-deck-modules-move="unassigned:strategy"]')!.click();
        document.querySelector<HTMLInputElement>('[data-deck-modules-entries="unassigned"] input[aria-label="Select Maybe Card"]')!.checked = true;
        document.querySelector<HTMLButtonElement>('[data-deck-modules-move="unassigned:mana"]')!.click();
        expect(reconciliation.textContent).toBe('6 of 6 baseline cards assigned or unassigned.');

        selectAlternative(1);
        expect(reconciliation.textContent).toBe('3 of 6 baseline cards assigned or unassigned.');

        selectAlternative(0);
        expect(reconciliation.textContent).toBe('6 of 6 baseline cards assigned or unassigned.');
    });

    it('importDeck_EmptyInputs_ShowsErrorWithoutPosting', async () => {
        const fetchMock = vi.fn();
        vi.stubGlobal('fetch', fetchMock);
        deckModulesApi().initialize();
        document.querySelector<HTMLFormElement>('[data-deck-modules-import-form]')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
        await vi.waitFor(() => expect(feedback('import', 'error').textContent).toBe('Enter a deck URL or paste a decklist.'));
        expect(fetchMock).not.toHaveBeenCalled();
    });

    it('importDeck_PublicUrlMode_PostsUrlPayload', async () => {
        const fetchMock = vi.fn().mockResolvedValue({ ok: true, json: async () => imported });
        vi.stubGlobal('fetch', fetchMock);
        deckModulesApi().initialize();
        document.querySelector<HTMLInputElement>('input[name="DeckUrl"]')!.value = '  https://example.test/deck  ';
        document.querySelector<HTMLFormElement>('[data-deck-modules-import-form]')!.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
        await vi.waitFor(() => expect(fetchMock).toHaveBeenCalled());
        expect(JSON.parse(fetchMock.mock.calls[0][1].body)).toEqual({ activeSource: 'PublicUrl', url: 'https://example.test/deck' });
    });

    it('initialize_Filtering_HidesRowsWithoutChangingStateOrCount', async () => {
        deckModulesApi().initialize(); await importDraft();
        const filter = document.querySelector<HTMLInputElement>('[data-deck-modules-filter="unassigned"]')!;
        filter.value = 'arcane'; filter.dispatchEvent(new Event('input', { bubbles: true }));
        expect(document.querySelectorAll('[data-deck-modules-entries="unassigned"] tr:not([hidden])')).toHaveLength(1);
        expect(document.querySelector('[data-deck-modules-count="unassigned"]')!.textContent).toBe('3');
    });

    it('initialize_Filtering_PreservesSelectionAcrossFilterRerenders', async () => {
        deckModulesApi().initialize(); await importDraft();
        const filter = document.querySelector<HTMLInputElement>('[data-deck-modules-filter="unassigned"]')!;
        const arcane = document.querySelector<HTMLInputElement>('[data-deck-modules-select="unassigned:0"]')!;
        arcane.checked = true;
        filter.value = 'lightning'; filter.dispatchEvent(new Event('input', { bubbles: true }));
        expect(document.querySelector<HTMLInputElement>('[data-deck-modules-select="unassigned:0"]')!.checked).toBe(true);
        document.querySelector<HTMLButtonElement>('[data-deck-modules-move="unassigned:core"]')!.click();
        expect(document.querySelector('[data-deck-modules-count="core"]')!.textContent).toBe('1');
    });

    it('initialize_MoveSelected_DoesNotCarrySelectionToNextEntry', async () => {
        deckModulesApi().initialize(); await importDraft();
        document.querySelector<HTMLInputElement>('[data-deck-modules-select="unassigned:0"]')!.checked = true;
        document.querySelector<HTMLButtonElement>('[data-deck-modules-move="unassigned:core"]')!.click();
        expect(document.querySelectorAll('[data-deck-modules-entries="unassigned"] [data-deck-modules-select]:checked')).toHaveLength(0);
    });

    it('initialize_ReportIsHiddenUntilCompilation', async () => {
        deckModulesApi().initialize();
        const report = document.querySelector<HTMLElement>('[data-deck-modules-report]')!;
        expect(report.hidden).toBe(true);
        await importDraft();
        expect(report.hidden).toBe(true);
    });

    const prepareDiagnosticReports = async (...reports: Record<string, unknown>[]) => {
        const fetchMock = vi.fn().mockResolvedValueOnce({ ok: true, json: async () => imported });
        for (const report of reports) fetchMock.mockResolvedValueOnce({ ok: true, json: async () => report });
        vi.stubGlobal('fetch', fetchMock);
        deckModulesApi().initialize();
        await importDraft();
        addTwoAlternatives();
    };
    const compileDiagnosticReport = async () => {
        document.querySelector<HTMLButtonElement>('[data-deck-modules-compile]')!.click();
        await vi.waitFor(() => expect(document.querySelector<HTMLButtonElement>('[data-deck-modules-copy]')!.getAttribute('aria-disabled')).toBe('false'));
    };
    const diagnosticGroups = () => Array.from(document.querySelectorAll<HTMLElement>('[data-deck-modules-diagnostic-group]'));
    const tierItems = (tier: string) => Array.from(document.querySelectorAll<HTMLElement>(`[data-deck-modules-diagnostic-group="${tier}"] > ul > li`));
    const diagnosticRuleNames = ['MissingSelection', 'UnknownStrategy', 'InvalidQuantity', 'EmptyCommandZone', 'MissingLinkedManaSupport', 'StrategyCount', 'UnequalStrategySize', 'Overlap', 'CommandZoneMutation', 'TotalCardCount', 'BannedCard', 'Singleton', 'ColorIdentity', 'UnverifiableCardFacts', 'ColorIdentityUnchecked', 'FutureRule'];
    it.each<{ name: string; report: Record<string, unknown>; verify: () => void }>([
        {
            name: 'renderDiagnostics_FindingAndNotice_RendersFindingsGroupBeforeNoticesGroup',
            report: { diagnostics: [{ rule: 'UnverifiableCardFacts', affectedIdentifiers: ['Sol Ring'] }, { rule: 'BannedCard', affectedIdentifiers: ['Black Lotus'] }] },
            verify: () => {
                expect(diagnosticGroups().map(group => group.dataset.deckModulesDiagnosticGroup)).toEqual(['findings', 'notices']);
                expect(diagnosticGroups().map(group => group.querySelector('h3')?.textContent)).toEqual(['Findings', 'Notices']);
                expect(diagnosticGroups()[0].classList.contains('deck-modules__diagnostic-group--finding')).toBe(true);
                expect(diagnosticGroups()[1].classList.contains('deck-modules__diagnostic-group--notice')).toBe(true);
                expect(tierItems('findings').map(item => item.textContent)).toEqual(['Banned or not legal in Commander: Black Lotus.']);
                expect(tierItems('notices')[0].textContent).toMatch(/^Legality could not be verified for 1 card/);
            }
        },
        {
            name: 'renderDiagnostics_OnlyFindings_RendersNoNoticesGroup',
            report: { diagnostics: [{ rule: 'TotalCardCount', affectedIdentifiers: ['99'] }] },
            verify: () => {
                expect(diagnosticGroups().map(group => group.dataset.deckModulesDiagnosticGroup)).toEqual(['findings']);
                expect(document.querySelector('[data-deck-modules-diagnostics]')!.textContent).not.toContain('Notices');
            }
        },
        {
            name: 'renderDiagnostics_OnlyNotices_RendersNoFindingsGroup',
            report: { diagnostics: [{ rule: 'ColorIdentityUnchecked', affectedIdentifiers: ['Commander'] }] },
            verify: () => {
                expect(diagnosticGroups().map(group => group.dataset.deckModulesDiagnosticGroup)).toEqual(['notices']);
                expect(document.querySelector('[data-deck-modules-diagnostics]')!.textContent).not.toContain('Findings');
            }
        },
        {
            name: 'renderDiagnostics_NoDiagnostics_RendersNoGroup',
            report: { diagnostics: [] },
            verify: () => {
                expect(document.querySelector('[data-deck-modules-diagnostics]')!.childElementCount).toBe(0);
            }
        },
        {
            name: 'renderDiagnostics_LookupDisabled_PutsNotCheckedSentenceInNotices',
            report: { legalityLookupDisabled: true, diagnostics: [{ rule: 'TotalCardCount', affectedIdentifiers: ['99'] }, { rule: 'UnverifiableCardFacts', affectedIdentifiers: ['Sol Ring'] }] },
            verify: () => {
                expect(tierItems('findings').map(item => item.textContent)).toEqual(['Compiled deck has 99 cards; a Commander deck needs exactly 100.']);
                expect(tierItems('notices').map(item => item.textContent)).toEqual(['Legality was not checked: card lookup is turned off. This is not a finding about your deck.']);
            }
        },
        {
            name: 'renderDiagnostics_EveryServerRule_LandsInItsTier',
            report: { diagnostics: diagnosticRuleNames.map(rule => ({ rule, affectedIdentifiers: ['Card A'] })) },
            verify: () => {
                expect(tierItems('findings')).toHaveLength(14);
                expect(tierItems('notices')).toHaveLength(2);
                expect(tierItems('notices')[0].textContent).toContain('Legality could not be verified');
                expect(tierItems('notices')[1].textContent).toContain('Color identity was not checked');
            }
        }
    ])('$name', async ({ report, verify }) => {
        await prepareDiagnosticReports(report);
        await compileDiagnosticReport();
        verify();
    });
    const genericProblem = 'This configuration has a problem that needs attention. Review your strategies and compile again.';
    const genericCards = (cards: string) => `This configuration has a problem that needs attention: ${cards}. Review your strategies and compile again.`;
    const diagnosticText = () => document.querySelector('[data-deck-modules-diagnostics]')!.textContent!;
    const strategyIds = () => Array.from(document.querySelectorAll<HTMLElement>('[data-deck-modules-alternative]')).map(button => button.dataset.deckModulesAlternative!);
    const prepareStrategyReport = async () => {
        const report: Record<string, unknown> = { diagnostics: [] };
        await prepareDiagnosticReports(report);
        return { report, ids: strategyIds() };
    };
    it('diagnosticRules_EveryServerRule_RendersSpecText', async () => {
        const { report, ids: [idA, idB] } = await prepareStrategyReport();
        const rules = ['MissingSelection', 'UnknownStrategy', 'InvalidQuantity', 'EmptyCommandZone', 'MissingLinkedManaSupport', 'StrategyCount', 'UnequalStrategySize', 'Overlap', 'CommandZoneMutation', 'TotalCardCount', 'BannedCard', 'Singleton', 'ColorIdentity', 'UnverifiableCardFacts', 'ColorIdentityUnchecked'];
        report.diagnostics = rules.map(rule => ({ rule, affectedIdentifiers: rule === 'MissingSelection' ? ['selection'] : rule === 'UnknownStrategy' ? ['missing-strategy-id'] : rule === 'MissingLinkedManaSupport' ? [idA + ':mana-support'] : ['StrategyCount', 'UnequalStrategySize'].includes(rule) ? [idA, idB] : rule === 'TotalCardCount' ? ['99'] : ['Card A', 'Card B'] }));
        await compileDiagnosticReport();
        expect([...tierItems('findings'), ...tierItems('notices')].map(item => item.textContent)).toEqual([
            'Select a strategy before compiling.',
            'The selected strategy is not part of this configuration. Select a strategy, then compile again.',
            'Quantity must be greater than zero: Card A; Card B.',
            'The imported command zone is empty.',
            'Missing linked Mana Support for: Plan A.',
            'A project needs between two and four strategy modules; found 2: Plan A; Plan B.',
            'Strategy modules hold unequal card counts: Plan A; Plan B.',
            'Card assigned to more than one source: Card A; Card B.',
            'Configurable entries cannot occupy the command zone: Card A; Card B.',
            'Compiled deck has 99 cards; a Commander deck needs exactly 100.',
            'Banned or not legal in Commander: Card A; Card B.',
            'More copies than Commander allows: Card A; Card B.',
            'Outside the command zone color identity: Card A; Card B.',
            'Legality could not be verified for 2 cards (this is not a finding about your deck): Card A; Card B.',
            'Color identity was not checked because the commander could not be verified: Card A; Card B.',
        ]);
    });
    it('renderDiagnostic_StrategyRules_ShowDisplayNamesNotIds', async () => {
        const { report, ids } = await prepareStrategyReport();
        report.diagnostics = ['StrategyCount', 'UnequalStrategySize', 'MissingLinkedManaSupport'].map(rule => ({ rule, affectedIdentifiers: rule === 'MissingLinkedManaSupport' ? [ids[0] + ':mana-support'] : ids }));
        await compileDiagnosticReport();
        expect(diagnosticText()).toContain('Plan A');
        expect(diagnosticText()).toContain('Plan B');
        ids.forEach(id => expect(diagnosticText()).not.toContain(id));
        expect(diagnosticText()).not.toContain(':mana-support');
    });
    it('renderDiagnostic_UnresolvedStrategyId_ShowsUnnamedStrategy', async () => {
        await prepareDiagnosticReports({ diagnostics: [{ rule: 'StrategyCount', affectedIdentifiers: ['ghost-1'] }, { rule: 'MissingLinkedManaSupport', affectedIdentifiers: ['ghost-2:mana-support'] }] });
        await compileDiagnosticReport();
        expect(tierItems('findings').map(item => item.textContent)).toEqual(['A project needs between two and four strategy modules; found 1: Unnamed strategy.', 'Missing linked Mana Support for: Unnamed strategy.']);
        expect(diagnosticText()).not.toContain('ghost');
    });
    it('renderDiagnostic_UnknownStrategy_ShowsNoIdentifier', async () => {
        await prepareDiagnosticReports({ diagnostics: [{ rule: 'UnknownStrategy', affectedIdentifiers: ['3f2c9a-strategy'] }] });
        await compileDiagnosticReport();
        expect(tierItems('findings').map(item => item.textContent)).toEqual(['The selected strategy is not part of this configuration. Select a strategy, then compile again.']);
    });
    it('renderDiagnostic_UnknownRule_RendersGenericSentenceWithoutRuleName', async () => {
        await prepareDiagnosticReports({ diagnostics: [{ rule: 'FutureRule', affectedIdentifiers: ['Card X'] }] });
        await compileDiagnosticReport();
        expect(tierItems('findings').map(item => item.textContent)).toEqual([genericCards('Card X')]);
        expect(diagnosticText()).not.toContain('FutureRule');
    });
    it('renderDiagnostic_UnknownRuleWithoutIdentifiers_RendersGenericSentence', async () => {
        await prepareDiagnosticReports({ diagnostics: [{ rule: 'FutureRule' }] });
        await compileDiagnosticReport();
        expect(tierItems('findings').map(item => item.textContent)).toEqual([genericProblem]);
    });
    it('renderDiagnostic_PrototypeKeyRule_RendersGenericSentence', async () => {
        await prepareDiagnosticReports({ diagnostics: ['constructor', 'toString', 'hasOwnProperty', '__proto__'].map(rule => ({ rule, affectedIdentifiers: ['Card Z'] })) });
        await compileDiagnosticReport();
        expect(tierItems('findings').map(item => item.textContent)).toEqual(Array(4).fill(genericCards('Card Z')));
        for (const text of ['function', '[native code]', '[object']) expect(diagnosticText()).not.toContain(text);
    });
    it('renderDiagnostic_NonObjectOrRulelessItem_RendersGenericSentence', async () => {
        await prepareDiagnosticReports({ diagnostics: ['oops', 42, null, { affectedIdentifiers: ['Card Y'] }, { rule: 7 }] });
        await compileDiagnosticReport();
        expect(tierItems('findings').map(item => item.textContent)).toEqual([genericProblem, genericProblem, genericProblem, genericCards('Card Y'), genericProblem]);
        for (const text of ['[object Object]', 'oops', '{', '"']) expect(diagnosticText()).not.toContain(text);
    });
    it('renderDiagnostic_StrategyNameWithMarkup_RendersAsText', async () => {
        const { report } = await prepareStrategyReport();
        const name = '<img src=x onerror=alert(1)>';
        document.querySelector<HTMLInputElement>('[data-deck-modules-name]')!.value = name;
        document.querySelector<HTMLSelectElement>('[data-deck-modules-profile]')!.value = 'Cedh';
        document.querySelector<HTMLTextAreaElement>('[data-deck-modules-plan]')!.value = 'C.';
        document.querySelector<HTMLButtonElement>('[data-deck-modules-add-alternative]')!.click();
        report.diagnostics = [{ rule: 'StrategyCount', affectedIdentifiers: [strategyIds()[2]] }];
        await compileDiagnosticReport();
        expect(tierItems('findings')[0].textContent).toContain(name);
        expect(document.querySelector('[data-deck-modules-diagnostics] img')).toBeNull();
    });
    const unverifiable = (names: string[]) => ({ diagnostics: [{ rule: 'UnverifiableCardFacts', affectedIdentifiers: names }] });
    const diagnosticItem = () => document.querySelector<HTMLElement>('[data-deck-modules-diagnostics] li')!;
    const inlineSentence = (item: HTMLElement) => Array.from(item.childNodes).filter(node => node.nodeType === Node.TEXT_NODE).map(node => node.textContent).join('');
    const verifiedLine = () => document.querySelector<HTMLElement>('[data-deck-modules-verified]')!;
    const verifiedReport = { diagnostics: [], isVerifiedLegal: true };
    const verifiedText = 'Checked with Scryfall card data: no banned or not legal cards, no card over its Commander copy limit, and no card outside the command zone color identity.';

    const notCheckedText = 'Legality was not checked: card lookup is turned off. This is not a finding about your deck.';

    const lookupDisabledNames = Array.from({ length: 100 }, (_, index) => `Unverified Card ${index + 1}`);
    it.each<{ name: string; report: Record<string, unknown>; verify: () => void }>([
        {
            name: 'renderDiagnostics_LookupDisabled_ShowsOneNotCheckedSentence',
            report: { legalityLookupDisabled: true, diagnostics: [
                ...unverifiable(lookupDisabledNames).diagnostics,
                { rule: 'ColorIdentityUnchecked', affectedIdentifiers: ['Commander'] }
            ] },
            verify: () => {
                const items = document.querySelectorAll('[data-deck-modules-diagnostics] li');
                expect(items).toHaveLength(1);
                expect(items[0].textContent).toBe(notCheckedText);
                expect(document.querySelector('[data-deck-modules-diagnostics] details')).toBeNull();
            }
        },
        {
            name: 'renderDiagnostics_LookupDisabledWithStructuralDiagnostic_ShowsStructuralItemAndOneSentence',
            report: { legalityLookupDisabled: true, diagnostics: [
                { rule: 'TotalCardCount', affectedIdentifiers: ['99'] },
                ...unverifiable(['Sol Ring']).diagnostics
            ] },
            verify: () => {
                expect([...document.querySelectorAll('[data-deck-modules-diagnostics] li')].map(item => item.textContent)).toEqual([
                    'Compiled deck has 99 cards; a Commander deck needs exactly 100.',
                    notCheckedText
                ]);
            }
        },
        {
            name: 'renderDiagnostics_LookupDisabledAndVerifiedLegal_HidesVerifiedLine',
            report: { ...verifiedReport, legalityLookupDisabled: true },
            verify: () => {
                expect(verifiedLine().hidden).toBe(true);
                expect(verifiedLine().textContent).toBe('');
                expect([...document.querySelectorAll('[data-deck-modules-diagnostics] li')].map(item => item.textContent)).toEqual([notCheckedText]);
            }
        },
        {
            name: 'renderDiagnostics_LookupDisabledWithNoLookupDiagnostics_StillShowsSentenceOnce',
            report: { diagnostics: [], legalityLookupDisabled: true },
            verify: () => {
                expect([...document.querySelectorAll('[data-deck-modules-diagnostics] li')].map(item => item.textContent)).toEqual([notCheckedText]);
            }
        }
    ])('$name', async ({ report, verify }) => {
        await prepareDiagnosticReports(report);
        await compileDiagnosticReport();
        verify();
    });

    it('renderDiagnostics_LookupDisabledFalse_RendersUnverifiableAsBefore', async () => {
        const names = Array.from({ length: 100 }, (_, index) => `Unverified Card ${index + 1}`);
        await prepareDiagnosticReports({ ...unverifiable(names), legalityLookupDisabled: false });
        await compileDiagnosticReport();
        const item = diagnosticItem();
        expect(inlineSentence(item)).toBe(`Legality could not be verified for 100 cards (this is not a finding about your deck): ${names.slice(0, 10).join('; ')}; and 90 more.`);
        expect(tierItems('notices')).toHaveLength(1);
        const details = item.querySelector('details')!;
        expect(item.querySelectorAll('details')).toHaveLength(1);
        expect(details.open).toBe(false);
        expect(details.querySelector('summary')!.textContent).toBe('Show the other 90 cards');
        expect(Array.from(details.querySelectorAll('ul > li'), li => li.textContent)).toEqual(names.slice(10));
        expect(verifiedLine().hidden).toBe(true);
    });

    it('renderDiagnostics_RecompileAfterLookupOff_DropsSentence', async () => {
        await prepareDiagnosticReports({ ...unverifiable(['Sol Ring']), legalityLookupDisabled: true }, { ...verifiedReport, legalityLookupDisabled: false });
        await compileDiagnosticReport();
        expect(diagnosticItem().textContent).toBe(notCheckedText);
        expect(verifiedLine().hidden).toBe(true);
        await compileDiagnosticReport();
        expect(document.querySelectorAll('[data-deck-modules-diagnostics] li')).toHaveLength(0);
        expect(verifiedLine().hidden).toBe(false);
        expect(verifiedLine().textContent).toBe(`No legality findings. ${verifiedText}`);
    });

    it('renderDiagnostic_UnverifiableCardFacts_NamesUpToTenInlineAndTheRestInDetails', async () => {
        const names = Array.from({ length: 100 }, (_, index) => `Unverified Card ${index + 1}`);
        await prepareDiagnosticReports(unverifiable(names));
        await compileDiagnosticReport();
        const item = diagnosticItem();
        expect(inlineSentence(item), 'RED renderDiagnostic_UnverifiableCardFacts_NamesUpToTenInlineAndTheRestInDetails').toBe(`Legality could not be verified for 100 cards (this is not a finding about your deck): ${names.slice(0, 10).join('; ')}; and 90 more.`);
        const details = item.querySelector('details')!;
        expect(item.querySelectorAll('details')).toHaveLength(1);
        expect(details.open).toBe(false);
        expect(details.querySelector('summary')!.textContent).toBe('Show the other 90 cards');
        expect(Array.from(details.querySelectorAll('ul > li'), li => li.textContent)).toEqual(names.slice(10));
    });

    it('renderDiagnostic_UnverifiableCardFacts_SingleCardUsesSingularNoun', async () => {
        await prepareDiagnosticReports(unverifiable(['Sol Ring']));
        await compileDiagnosticReport();
        expect(diagnosticItem().textContent, 'RED renderDiagnostic_UnverifiableCardFacts_SingleCardUsesSingularNoun').toBe('Legality could not be verified for 1 card (this is not a finding about your deck): Sol Ring.');
        expect(diagnosticItem().querySelector('details')).toBeNull();
    });

    it('renderDiagnostic_UnverifiableCardFacts_TenNamesAllInline', async () => {
        const names = Array.from({ length: 10 }, (_, index) => `Card ${index + 1}`);
        await prepareDiagnosticReports(unverifiable(names));
        await compileDiagnosticReport();
        expect(diagnosticItem().textContent, 'RED renderDiagnostic_UnverifiableCardFacts_TenNamesAllInline').toBe(`Legality could not be verified for 10 cards (this is not a finding about your deck): ${names.join('; ')}.`);
        expect(diagnosticItem().querySelector('details')).toBeNull();
    });

    it('renderDiagnostic_UnverifiableCardFacts_ElevenNamesPutOneInDetails', async () => {
        const names = Array.from({ length: 11 }, (_, index) => `Card ${index + 1}`);
        await prepareDiagnosticReports(unverifiable(names));
        await compileDiagnosticReport();
        expect(inlineSentence(diagnosticItem()), 'RED renderDiagnostic_UnverifiableCardFacts_ElevenNamesPutOneInDetails').toBe(`Legality could not be verified for 11 cards (this is not a finding about your deck): ${names.slice(0, 10).join('; ')}; and 1 more.`);
        const details = diagnosticItem().querySelector('details')!;
        expect(details.querySelector('summary')!.textContent).toBe('Show the other 1 card');
        expect(Array.from(details.querySelectorAll('ul > li'), li => li.textContent)).toEqual(['Card 11']);
    });

    it('renderDiagnostic_UnverifiableOverflow_ListIsNamedFocusableAndUnpunctuated', async () => {
        const names = Array.from({ length: 12 }, (_, index) => `Card ${index + 1}`);
        await prepareDiagnosticReports(unverifiable(names));
        await compileDiagnosticReport();
        const details = diagnosticItem().querySelector('details')!;
        const list = details.querySelector('ul')!;
        expect(list).not.toBeNull();
        expect(list.tabIndex).toBe(0);
        expect(list.getAttribute('aria-label')).toBe('Other cards that could not be verified');
        expect(Array.from(details.childNodes).filter(node => node.nodeType === Node.TEXT_NODE && node.textContent?.trim())).toHaveLength(0);
        for (const li of list.querySelectorAll('li')) {
            expect(li.textContent).not.toContain('; ');
            expect(li.textContent?.endsWith('.')).toBe(false);
        }
    });

    it('renderDiagnostic_UnverifiableOverflow_EveryNameReachable', async () => {
        const names = Array.from({ length: 100 }, (_, index) => `Card ${index + 1}`);
        await prepareDiagnosticReports(unverifiable(names));
        await compileDiagnosticReport();
        const item = diagnosticItem();
        expect(inlineSentence(item)).toBe(`Legality could not be verified for 100 cards (this is not a finding about your deck): ${names.slice(0, 10).join('; ')}; and 90 more.`);
        expect(Array.from(item.querySelectorAll('details ul > li'), li => li.textContent)).toEqual(names.slice(10));
    });

    it('renderDiagnostic_LegalityRules_UseNewTexts', async () => {
        await prepareDiagnosticReports({ diagnostics: ['BannedCard', 'Singleton', 'ColorIdentity', 'ColorIdentityUnchecked'].map(rule => ({ rule, affectedIdentifiers: ['Card A', 'Card B'] })) });
        await compileDiagnosticReport();
        expect([...document.querySelectorAll('[data-deck-modules-diagnostics] li')].map(item => item.textContent), 'RED renderDiagnostic_LegalityRules_UseNewTexts').toEqual([
            'Banned or not legal in Commander: Card A; Card B.',
            'More copies than Commander allows: Card A; Card B.',
            'Outside the command zone color identity: Card A; Card B.',
            'Color identity was not checked because the commander could not be verified: Card A; Card B.'
        ]);
    });

    it('renderReport_VerifiedLegalWithNoDiagnostics_ShowsVerifiedLine', async () => {
        await prepareDiagnosticReports(verifiedReport);
        await compileDiagnosticReport();
        expect(verifiedLine().hidden, 'RED renderReport_VerifiedLegalWithNoDiagnostics_ShowsVerifiedLine').toBe(false);
        expect(verifiedLine().firstElementChild?.tagName).toBe('STRONG');
        expect(verifiedLine().firstElementChild?.textContent).toBe('No legality findings.');
        expect(verifiedLine().textContent).toBe(`No legality findings. ${verifiedText}`);
    });

    it('renderReport_VerifiedShown_RendersNoDiagnosticGroup', async () => {
        await prepareDiagnosticReports(verifiedReport);
        await compileDiagnosticReport();
        expect(diagnosticGroups()).toHaveLength(0);
    });

    it('renderReport_VerifiedThenFinding_ClearsLead', async () => {
        await prepareDiagnosticReports(verifiedReport, { diagnostics: [{ rule: 'BannedCard', affectedIdentifiers: ['Black Lotus'] }], isVerifiedLegal: true });
        await compileDiagnosticReport();
        expect(verifiedLine().querySelector('strong')?.textContent).toBe('No legality findings.');
        await compileDiagnosticReport();
        expect(verifiedLine().hidden).toBe(true);
        expect(verifiedLine().textContent).toBe('');
        expect(verifiedLine().querySelector('strong')).toBeNull();
    });

    it('renderReport_NotVerifiedNoDiagnostics_RendersNothing', async () => {
        await prepareDiagnosticReports({ diagnostics: [], isVerifiedLegal: false, legalityLookupDisabled: false });
        await compileDiagnosticReport();
        expect(document.querySelector('[data-deck-modules-diagnostics]')!.children).toHaveLength(0);
        expect(verifiedLine().hidden).toBe(true);
        expect(verifiedLine().textContent).toBe('');
    });

    it('renderReport_DiagnosticsPresent_HidesVerifiedLine', async () => {
        const report = { ...unverifiable(['Sol Ring']), isVerifiedLegal: true };
        await prepareDiagnosticReports(report, verifiedReport, report);
        await compileDiagnosticReport();
        expect(verifiedLine().hidden).toBe(true);
        expect(verifiedLine().textContent).toBe('');
        await compileDiagnosticReport();
        await compileDiagnosticReport();
        expect(verifiedLine().hidden).toBe(true);
        expect(verifiedLine().textContent).toBe('');
    });

    it('renderReport_IsVerifiedLegalFalse_HidesVerifiedLine', async () => {
        await prepareDiagnosticReports({ diagnostics: [], isVerifiedLegal: false }, { diagnostics: [] });
        await compileDiagnosticReport();
        expect(verifiedLine().hidden).toBe(true);
        await compileDiagnosticReport();
        expect(verifiedLine().hidden).toBe(true);
    });

    it('renderDiagnostic_CardNameWithMarkup_RendersAsText', async () => {
        const markup = '<img src=x onerror=alert(1)>';
        const names = Array.from({ length: 11 }, (_, index) => index === 2 || index === 10 ? markup : `Card ${index + 1}`);
        await prepareDiagnosticReports(unverifiable(names));
        await compileDiagnosticReport();
        expect(inlineSentence(diagnosticItem()), 'RED renderDiagnostic_CardNameWithMarkup_RendersAsText').toContain(markup);
        expect(Array.from(diagnosticItem().querySelectorAll('details li'), li => li.textContent)).toContain(markup);
        expect(document.querySelector('[data-deck-modules-diagnostics] img')).toBeNull();
    });

    it('initialize_ReportIsRevealedAfterCompilation', async () => {
        const compilation = { totalCardCount: 3, diagnostics: [{ rule: 'TotalCardCount', affectedIdentifiers: ['3'] }, { rule: 'BannedCard', affectedIdentifiers: ['Black Lotus', 'Winota, Joiner of Forces'] }, { rule: 'FutureRule', affectedIdentifiers: ['Card X'] }] };
        const fetchMock = vi.fn().mockResolvedValueOnce({ ok: true, json: async () => imported }).mockResolvedValueOnce({ ok: true, json: async () => compilation }); vi.stubGlobal('fetch', fetchMock);
        deckModulesApi().initialize(); await importDraft();
        document.querySelector<HTMLInputElement>('[data-deck-modules-name]')!.value = 'Turbo'; document.querySelector<HTMLSelectElement>('[data-deck-modules-profile]')!.value = 'Cedh'; document.querySelector<HTMLTextAreaElement>('[data-deck-modules-plan]')!.value = 'Win quickly.'; document.querySelector<HTMLButtonElement>('[data-deck-modules-add-alternative]')!.click();
        document.querySelector<HTMLInputElement>('[data-deck-modules-name]')!.value = 'Midrange'; document.querySelector<HTMLSelectElement>('[data-deck-modules-profile]')!.value = 'Cedh'; document.querySelector<HTMLTextAreaElement>('[data-deck-modules-plan]')!.value = 'Win later.'; document.querySelector<HTMLButtonElement>('[data-deck-modules-add-alternative]')!.click();
        document.querySelector<HTMLButtonElement>('[data-deck-modules-compile]')!.click(); await vi.waitFor(() => expect(document.querySelector<HTMLButtonElement>('[data-deck-modules-copy]')!.getAttribute('aria-disabled')).toBe('false'));
        expect(document.querySelector<HTMLElement>('[data-deck-modules-report]')!.hidden).toBe(false);
        expect([...document.querySelectorAll('[data-deck-modules-diagnostics] li')].map(item => item.textContent)).toEqual(['Compiled deck has 3 cards; a Commander deck needs exactly 100.', 'Banned or not legal in Commander: Black Lotus; Winota, Joiner of Forces.', 'This configuration has a problem that needs attention: Card X. Review your strategies and compile again.']);
        expect(document.querySelector('[data-deck-modules-diagnostics]')!.textContent).not.toContain('[object Object]');
    });

    it('buildExportText_Compilation_FormatsDecklistAndSwapPlan', () => {
        const report = { commandZoneEntries: [{ name: "Krenko's Command", quantity: 1 }], mainboardEntries: [{ name: 'Sol Ring', quantity: 1 }], swapPlan: { toAdd: [{ name: 'Sol Ring', quantity: 1, action: 'Add' }], toRemove: [{ name: 'Llanowar Elves', quantity: 1, action: 'Remove' }], toReset: [{ name: 'Arcane Signet', quantity: 1, action: 'Remove' }] } };
        expect(deckModulesApi().buildExportText(report)).toBe("== Command Zone ==\n1 Krenko's Command\n\n== Mainboard ==\n1 Sol Ring\n\nIN - +1 Sol Ring\nOUT - -1 Llanowar Elves\nRESET - -1 Arcane Signet\n");
    });

    const exportText = (report: Record<string, unknown>) => deckModulesApi().buildExportText(report);
    const exportBase = '== Command Zone ==\n\n== Mainboard ==\n\n';
    const legalitySection = (...lines: string[]) => '== Legality ==\n' + lines.join('\n') + '\n';
    const emptyCommandZoneDiagnostic = { rule: 'EmptyCommandZone', affectedIdentifiers: ['command zone'] };
    const emptyCommandZoneText = 'The imported command zone is empty.';

    it('buildExportText_LookupDisabled_EndsWithNotCheckedSection', () => {
        expect(exportText({ ...unverifiable(['Sol Ring']), legalityLookupDisabled: true })).toBe(exportBase + legalitySection(notCheckedText));
    });

    it('buildExportText_HundredUnverifiable_ListsEveryName', () => {
        const names = Array.from({ length: 100 }, (_, index) => `Card ${index + 1}`);
        expect(exportText(unverifiable(names))).toBe(exportBase + legalitySection('Legality could not be verified for 100 cards (this is not a finding about your deck): ' + names.join('; ') + '.'));
    });

    it('buildExportText_VerifiedLegal_EndsWithVerifiedSentence', () => {
        expect(exportText(verifiedReport)).toBe(exportBase + legalitySection(verifiedText));
    });

    it('buildExportText_EmptySwapPlan_HasExactlyOneBlankLineBeforeLegality', () => {
        expect(exportText({ ...verifiedReport, swapPlan: { toAdd: [], toRemove: [], toReset: [] } })).toBe(exportBase + legalitySection(verifiedText));
    });

    it('buildExportText_EmptyCommandZone_HasEmptyCommandZoneLine', () => {
        expect(exportText({ diagnostics: [emptyCommandZoneDiagnostic], isVerifiedLegal: false })).toBe(exportBase + legalitySection(emptyCommandZoneText));
    });

    it('buildExportText_LookupDisabledWithEmptyCommandZone_EmptyCommandZoneLineThenNotCheckedSentence', () => {
        expect(exportText({ diagnostics: [emptyCommandZoneDiagnostic, ...unverifiable(['Sol Ring']).diagnostics], legalityLookupDisabled: true })).toBe(exportBase + legalitySection(emptyCommandZoneText, notCheckedText));
    });

    const changedNotice = 'Legality changed since you compiled: the downloaded file has the current result. Compile again to update the report and Copy.';
    const unverifiedDownload = exportBase + legalitySection('Legality could not be verified for 1 card (this is not a finding about your deck): Sol Ring.');
    const withDownload = async (exercise: (click: ReturnType<typeof vi.spyOn>) => Promise<void>) => {
        await prepareDiagnosticReports(verifiedReport);
        await compileDiagnosticReport();
        const create = Object.getOwnPropertyDescriptor(URL, 'createObjectURL');
        const revoke = Object.getOwnPropertyDescriptor(URL, 'revokeObjectURL');
        Object.defineProperty(URL, 'createObjectURL', { configurable: true, value: vi.fn(() => 'blob:test') });
        Object.defineProperty(URL, 'revokeObjectURL', { configurable: true, value: vi.fn() });
        const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => {});
        try {
            await exercise(click);
        } finally {
            click.mockRestore();
            if (create) Object.defineProperty(URL, 'createObjectURL', create);
            else Reflect.deleteProperty(URL, 'createObjectURL');
            if (revoke) Object.defineProperty(URL, 'revokeObjectURL', revoke);
            else Reflect.deleteProperty(URL, 'revokeObjectURL');
        }
    };
    const clickDownload = () => document.querySelector<HTMLButtonElement>('[data-deck-modules-export]')!.click();
    const actionsLine = (line: 'live' | 'error') => document.querySelector(`[data-deck-modules-feedback="actions"] [data-deck-modules-${line}]`)!.textContent;

    it('download_ExportLegalityDiffersFromDisplayed_AnnouncesLegalityChanged', async () => {
        await withDownload(async click => {
            vi.mocked(fetch).mockResolvedValueOnce({ ok: true, text: async () => unverifiedDownload } as Response);
            clickDownload();
            await vi.waitFor(() => expect(click).toHaveBeenCalledOnce());
            expect(actionsLine('live')).toBe(changedNotice);
            expect(actionsLine('error')).toBe('');
        });
    });

    it('download_CompilationClearedWhileExportPending_StillDownloadsAndComparesSnapshot', async () => {
        await withDownload(async click => {
            let resolve!: (response: Response) => void;
            vi.mocked(fetch).mockReturnValueOnce(new Promise<Response>(done => { resolve = done; }));
            clickDownload();
            expect(vi.mocked(fetch)).toHaveBeenLastCalledWith('/deck-modules/export', expect.anything());
            document.querySelectorAll<HTMLButtonElement>('[data-deck-modules-alternative]')[1].click();
            expect(document.querySelector('[data-deck-modules-copy]')!.getAttribute('aria-disabled')).toBe('true');
            resolve({ ok: true, text: async () => exportBase + legalitySection(verifiedText) } as Response);
            await vi.waitFor(() => expect(click).toHaveBeenCalledOnce());
            // The returned legality matches the clicked report, not the now-cleared state.
            expect(actionsLine('live')).toBe('');
            expect(actionsLine('error')).toBe('');
        });
    });

    it.each(['LF', 'CRLF'])('download_ExportLegalityMatchesDisplayed_NoNotice (%s)', async ending => {
        await withDownload(async click => {
            const text = exportBase + legalitySection(verifiedText);
            vi.mocked(fetch).mockResolvedValueOnce({ ok: true, text: async () => ending === 'CRLF' ? text.replace(/\n/g, '\r\n') : text } as Response);
            clickDownload();
            await vi.waitFor(() => expect(click).toHaveBeenCalledOnce());
            expect(actionsLine('live')).toBe('');
            expect(actionsLine('error')).toBe('');
        });
    });

    it('initialize_CalledTwiceOnTheSamePageElement_DoesNotDoubleRegisterListeners', async () => {
        // WR-11: re-initializing against the same page element previously double-registered every
        // listener (initializeWithHandoff also leaked a MutationObserver on top). A single click
        // must fire its handler exactly once no matter how many times initialize() ran.
        deckModulesApi().initialize();
        deckModulesApi().initialize();
        await importDraft();
        document.querySelector<HTMLInputElement>('[data-deck-modules-name]')!.value = 'Plan A';
        document.querySelector<HTMLSelectElement>('[data-deck-modules-profile]')!.value = 'Cedh';
        document.querySelector<HTMLTextAreaElement>('[data-deck-modules-plan]')!.value = 'Win.';
        document.querySelector<HTMLButtonElement>('[data-deck-modules-add-alternative]')!.click();
        const stored = JSON.parse(window.sessionStorage.getItem('deckflow.deck-modules.v1')!);
        expect(stored.alternatives).toHaveLength(1);
    });

    it('initialize_AddAlternativeWithoutName_ReportsValidationError', async () => {
        deckModulesApi().initialize(); await importDraft(); document.querySelector<HTMLTextAreaElement>('[data-deck-modules-plan]')!.value = 'Win with cards.'; document.querySelector<HTMLButtonElement>('[data-deck-modules-add-alternative]')!.click();
        expect(feedback('configuration', 'error').textContent, 'RED initialize_AddAlternativeWithoutName_ReportsValidationError')
            .toBe('Enter a strategy name and a declared profile before adding the alternative.');
    });

    it('addAlternative_MissingFields_ListsExactlyTheMissingFields', async () => {
        deckModulesApi().initialize();
        await importDraft();
        const add = document.querySelector<HTMLButtonElement>('[data-deck-modules-add-alternative]')!;
        const error = feedback('configuration', 'error');

        add.click();
        expect(error.textContent, 'RED addAlternative_MissingFields_ListsExactlyTheMissingFields')
            .toBe('Enter a strategy name, a declared profile and a one-sentence play plan before adding the alternative.');

        document.querySelector<HTMLInputElement>('[data-deck-modules-name]')!.value = 'Plan A';
        document.querySelector<HTMLTextAreaElement>('[data-deck-modules-plan]')!.value = 'Win quickly.';
        add.click();
        expect(error.textContent).toBe('Enter a declared profile before adding the alternative.');
    });

    it('addAlternative_Success_ClearsFormAndRefreshesProfileWidget', async () => {
        const refresh = vi.fn();
        vi.stubGlobal('DeckFlow', { ...window.DeckFlow, refreshDfSelect: refresh });
        deckModulesApi().initialize();
        await importDraft();
        const name = document.querySelector<HTMLInputElement>('[data-deck-modules-name]')!;
        const profile = document.querySelector<HTMLSelectElement>('[data-deck-modules-profile]')!;
        const plan = document.querySelector<HTMLTextAreaElement>('[data-deck-modules-plan]')!;
        name.value = 'Plan A';
        profile.value = 'Cedh';
        plan.value = 'Win quickly.';
        refresh.mockClear();

        document.querySelector<HTMLButtonElement>('[data-deck-modules-add-alternative]')!.click();
        expect(name.value).toBe('');
        expect(profile.value).toBe('');
        expect(plan.value).toBe('');
        expect(refresh, 'RED addAlternative_Success_ClearsFormAndRefreshesProfileWidget')
            .toHaveBeenLastCalledWith(profile);
        expect(feedback('configuration', 'live').textContent)
            .toBe('Added "Plan A". You now have 1 of 4 alternatives.');
    });

    it('addAlternative_WithoutDeckFlowNamespace_StillAdds', async () => {
        vi.stubGlobal('DeckFlow', undefined);
        delete window.DeckFlow;
        deckModulesApi().initialize();
        await importDraft();
        document.querySelector<HTMLInputElement>('[data-deck-modules-name]')!.value = 'Plan A';
        document.querySelector<HTMLSelectElement>('[data-deck-modules-profile]')!.value = 'Cedh';
        document.querySelector<HTMLTextAreaElement>('[data-deck-modules-plan]')!.value = 'Win quickly.';

        expect(() => document.querySelector<HTMLButtonElement>('[data-deck-modules-add-alternative]')!.click())
            .not.toThrow();
        expect(document.querySelector('[data-deck-modules-alternatives]')!.textContent).toContain('Plan A');
    });

    it('initialize_CompiledDraftThenMove_DisablesCopyAndExport', async () => {
        const fetchMock = vi.fn().mockResolvedValue({ ok: true, json: async () => imported }); vi.stubGlobal('fetch', fetchMock); deckModulesApi().initialize(); await importDraft(); document.querySelector<HTMLInputElement>('[data-deck-modules-name]')!.value = 'Turbo'; document.querySelector<HTMLSelectElement>('[data-deck-modules-profile]')!.value = 'Cedh'; document.querySelector<HTMLTextAreaElement>('[data-deck-modules-plan]')!.value = 'Win quickly.'; document.querySelector<HTMLButtonElement>('[data-deck-modules-add-alternative]')!.click(); document.querySelector<HTMLInputElement>('[data-deck-modules-name]')!.value = 'Midrange'; document.querySelector<HTMLSelectElement>('[data-deck-modules-profile]')!.value = 'Cedh'; document.querySelector<HTMLTextAreaElement>('[data-deck-modules-plan]')!.value = 'Win later.'; document.querySelector<HTMLButtonElement>('[data-deck-modules-add-alternative]')!.click();
        expect(document.querySelector<HTMLButtonElement>('[data-deck-modules-copy]')!.getAttribute('aria-disabled')).toBe('true'); expect(document.querySelector<HTMLButtonElement>('[data-deck-modules-export]')!.getAttribute('aria-disabled')).toBe('true'); document.querySelector<HTMLButtonElement>('[data-deck-modules-compile]')!.click(); await vi.waitFor(() => expect(document.querySelector<HTMLButtonElement>('[data-deck-modules-copy]')!.getAttribute('aria-disabled')).toBe('false')); expect(document.querySelector<HTMLButtonElement>('[data-deck-modules-export]')!.getAttribute('aria-disabled')).toBe('false'); document.querySelector<HTMLInputElement>('[data-deck-modules-entries="unassigned"] input')!.checked = true; document.querySelector<HTMLButtonElement>('[data-deck-modules-move="unassigned:strategy"]')!.click(); expect(document.querySelector<HTMLButtonElement>('[data-deck-modules-copy]')!.getAttribute('aria-disabled')).toBe('true'); expect(document.querySelector<HTMLButtonElement>('[data-deck-modules-export]')!.getAttribute('aria-disabled')).toBe('true');
    });

    it('initialize_MoveSelectedUnassignedToCore_UpdatesCountsAndTables', async () => {
        deckModulesApi().initialize(); await importDraft();
        document.querySelector<HTMLInputElement>('[data-deck-modules-entries="unassigned"] input')!.checked = true;
        document.querySelector<HTMLButtonElement>('[data-deck-modules-move="unassigned:core"]')!.click();
        expect(document.querySelector('[data-deck-modules-count="unassigned"]')!.textContent).toBe('2');
        expect(document.querySelector('[data-deck-modules-count="core"]')!.textContent).toBe('1');
        expect(document.querySelector('[data-deck-modules-entries="core"]')!.textContent).toContain('Arcane Signet');
    });

    it('initialize_KeyboardMoveSelectedCard_MovesAndFocusesDestination', async () => {
        deckModulesApi().initialize(); await importDraft();
        document.querySelector<HTMLInputElement>('[data-deck-modules-entries="unassigned"] input')!.checked = true;
        const move = document.querySelector<HTMLButtonElement>('[data-deck-modules-move="unassigned:core"]')!;
        move.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true }));
        expect(document.activeElement).toBe(document.querySelector('[data-deck-modules-filter="core"]'));
    });

    it('initialize_SelectAlternative_SwitchesStrategyAndManaPanels', async () => {
        deckModulesApi().initialize(); await importDraft();
        document.querySelector<HTMLInputElement>('[data-deck-modules-name]')!.value = 'Plan A'; document.querySelector<HTMLSelectElement>('[data-deck-modules-profile]')!.value = 'Cedh'; document.querySelector<HTMLTextAreaElement>('[data-deck-modules-plan]')!.value = 'Win with cards.';
        document.querySelector<HTMLButtonElement>('[data-deck-modules-add-alternative]')!.click(); document.querySelector<HTMLInputElement>('[data-deck-modules-name]')!.value = 'Plan B'; document.querySelector<HTMLSelectElement>('[data-deck-modules-profile]')!.value = 'Cedh'; document.querySelector<HTMLTextAreaElement>('[data-deck-modules-plan]')!.value = 'Win another way.'; document.querySelector<HTMLButtonElement>('[data-deck-modules-add-alternative]')!.click(); document.querySelectorAll<HTMLButtonElement>('[data-deck-modules-alternative]')[1].click();
        const chip = document.querySelectorAll<HTMLButtonElement>('[data-deck-modules-alternative]')[1];
        expect(chip.querySelector('.deck-modules__chip-name')?.textContent, 'RED initialize_SelectAlternative_SwitchesStrategyAndManaPanels')
            .toBe('Plan B');
        expect(chip.querySelector('.deck-modules__chip-meta')?.textContent)
            .toBe('Strategy 0 · Total 1 of 100 — 99 short');
    });

    it('renderAlternatives_TotalCountsCommandZoneCoreStrategyAndMana', async () => {
        deckModulesApi().initialize();
        await importDraft();
        addTwoAlternatives();
        document.querySelectorAll<HTMLButtonElement>('[data-deck-modules-alternative]')[1].click();
        for (const destination of ['core', 'strategy', 'mana']) {
            document.querySelector<HTMLInputElement>('[data-deck-modules-entries="unassigned"] input')!.checked = true;
            document.querySelector<HTMLButtonElement>(`[data-deck-modules-move="unassigned:${destination}"]`)!.click();
        }

        const chips = document.querySelectorAll('[data-deck-modules-alternative]');
        expect(chips[1].getAttribute('aria-pressed')).toBe('true');
        expect(chips[1].querySelector('.deck-modules__chip-meta')?.textContent, 'RED renderAlternatives_TotalCountsCommandZoneCoreStrategyAndMana')
            .toBe('Strategy 1 · Total 4 of 100 — 96 short');
        expect(chips[0].querySelector('.deck-modules__chip-meta')?.textContent)
            .toBe('Strategy 0 · Total 2 of 100 — 98 short');
    });

    const restoreChipTotalDraft = (
        coreQuantity: number,
        unassignedEntries: { name: string; quantity: number; board: string }[] = [],
    ) => {
        const coreEntries = [{ name: 'Shared Core', quantity: coreQuantity }];
        const mainboardEntries = [{ name: 'Strategy Card', quantity: 5 }];
        const manaSupportEntries = [{ name: 'Mana Card', quantity: 4 }];
        window.sessionStorage.setItem('deckflow.deck-modules.v1', JSON.stringify({
            version: 1,
            baselineToken: imported.baselineToken,
            commandZone: imported.commandZone,
            baselineMainboardEntries: [
                ...coreEntries, ...mainboardEntries, ...manaSupportEntries,
                ...unassignedEntries.filter(entry => entry.board === 'mainboard'),
            ],
            unassignedEntries,
            coreEntries,
            alternatives: [{
                id: 'plan-a',
                name: 'Plan A',
                profile: 'Cedh',
                playPlan: 'A.',
                mainboardEntries,
                manaSupportName: 'Plan A mana support',
                manaSupportEntries,
            }],
            selectedAlternativeId: 'plan-a',
        }));
        deckModulesApi().initialize();
    };

    it('renderAlternatives_TotalExactly100_HasNoShortOrOver', () => {
        restoreChipTotalDraft(90);

        const meta = document.querySelector('[aria-pressed="true"] .deck-modules__chip-meta');
        expect(meta?.textContent, 'RED renderAlternatives_TotalExactly100_HasNoShortOrOver')
            .toBe('Strategy 5 · Total 100 of 100');
        expect(meta!.classList.contains('deck-modules__chip-meta--off')).toBe(false);
    });

    it('renderAlternatives_O6DuplicatePlacedTwice_ShowsOneOver', () => {
        restoreChipTotalDraft(89, [
            { name: 'Core Card 01', quantity: 1, board: 'mainboard' },
            { name: 'Core Card 01', quantity: 1, board: 'sideboard' },
        ]);
        const checkboxes = document.querySelectorAll<HTMLInputElement>(
            '[data-deck-modules-entries="unassigned"] input[aria-label="Select Core Card 01"]',
        );
        expect(checkboxes).toHaveLength(2);
        checkboxes.forEach(checkbox => { checkbox.checked = true; });
        document.querySelector<HTMLButtonElement>('[data-deck-modules-move="unassigned:core"]')!.click();

        const duplicates = Array.from(document.querySelectorAll<HTMLTableRowElement>('[data-deck-modules-entries="core"] tr'))
            .filter(row => row.cells[2].textContent?.includes('Core Card 01'));
        expect(duplicates).toHaveLength(2);
        expect(duplicates.flatMap(row => Array.from(row.querySelectorAll('.deck-modules__origin'), badge => badge.textContent)))
            .toEqual(['Sideboard']);
        const meta = document.querySelector('[aria-pressed="true"] .deck-modules__chip-meta');
        expect(meta?.textContent, 'RED renderAlternatives_O6DuplicatePlacedTwice_ShowsOneOver')
            .toBe('Strategy 5 · Total 101 of 100 — 1 over');
        expect(meta!.classList.contains('deck-modules__chip-meta--off')).toBe(true);
    });

    it('initialize_UnbalancedAlternatives_DisablesCompileAndExport', async () => {
        document.querySelector<HTMLSelectElement>('[data-deck-modules-profile]')!.value = 'Cedh';
        deckModulesApi().initialize(); await importDraft();
        document.querySelector<HTMLInputElement>('[data-deck-modules-name]')!.value = 'Plan A'; document.querySelector<HTMLTextAreaElement>('[data-deck-modules-plan]')!.value = 'Win with cards.'; document.querySelector<HTMLButtonElement>('[data-deck-modules-add-alternative]')!.click(); document.querySelector<HTMLInputElement>('[data-deck-modules-name]')!.value = 'Plan B'; document.querySelector<HTMLSelectElement>('[data-deck-modules-profile]')!.value = 'Cedh'; document.querySelector<HTMLTextAreaElement>('[data-deck-modules-plan]')!.value = 'Win another way.'; document.querySelector<HTMLButtonElement>('[data-deck-modules-add-alternative]')!.click();
        document.querySelector<HTMLInputElement>('[data-deck-modules-entries="unassigned"] input')!.checked = true; document.querySelector<HTMLButtonElement>('[data-deck-modules-move="unassigned:strategy"]')!.click();
        expect(document.querySelector('[data-deck-modules-balance]')!.textContent).toContain('unbalanced');
        expect(document.querySelector<HTMLButtonElement>('[data-deck-modules-compile]')!.getAttribute('aria-disabled')).toBe('true'); expect(document.querySelector<HTMLButtonElement>('[data-deck-modules-export]')!.getAttribute('aria-disabled')).toBe('true');
        document.querySelectorAll<HTMLButtonElement>('[data-deck-modules-alternative]')[0].click(); document.querySelector<HTMLInputElement>('[data-deck-modules-entries="unassigned"] input')!.checked = true; document.querySelector<HTMLButtonElement>('[data-deck-modules-move="unassigned:strategy"]')!.click();
        expect(document.querySelector<HTMLButtonElement>('[data-deck-modules-compile]')!.getAttribute('aria-disabled')).toBe('false'); expect(document.querySelector<HTMLButtonElement>('[data-deck-modules-export]')!.getAttribute('aria-disabled')).toBe('true'); expect(document.querySelector<HTMLButtonElement>('[data-deck-modules-copy]')!.getAttribute('aria-disabled')).toBe('true');
    });

    it('initialize_BrokenStorageMalformedAndWrongVersion_DegradesWithoutApplyingDraft', () => {
        vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => { throw new Error('blocked'); }); expect(() => deckModulesApi().initialize()).not.toThrow(); vi.restoreAllMocks();
        window.sessionStorage.setItem('deckflow.deck-modules.v1', '{'); expect(() => deckModulesApi().initialize()).not.toThrow();
        window.sessionStorage.setItem('deckflow.deck-modules.v1', JSON.stringify({ version: 9, baselineToken: 'old' })); deckModulesApi().initialize();
        expect(document.querySelector('[data-deck-modules-count="unassigned"]')!.textContent).toBe('0');
    });

    it('initialize_ClipboardRejects_AnnouncesFallback', async () => {
        document.querySelector<HTMLSelectElement>('[data-deck-modules-profile]')!.value = 'Cedh';
        const fetchMock = vi.fn().mockResolvedValue({ ok: true, json: async () => imported }); vi.stubGlobal('fetch', fetchMock); vi.stubGlobal('navigator', { clipboard: { writeText: vi.fn().mockRejectedValue(new Error('denied')) } }); deckModulesApi().initialize(); await importDraft(); document.querySelector<HTMLInputElement>('[data-deck-modules-name]')!.value = 'Plan A'; document.querySelector<HTMLTextAreaElement>('[data-deck-modules-plan]')!.value = 'Win with cards.'; document.querySelector<HTMLButtonElement>('[data-deck-modules-add-alternative]')!.click(); document.querySelector<HTMLInputElement>('[data-deck-modules-name]')!.value = 'Plan B'; document.querySelector<HTMLSelectElement>('[data-deck-modules-profile]')!.value = 'Cedh'; document.querySelector<HTMLTextAreaElement>('[data-deck-modules-plan]')!.value = 'Win another way.'; document.querySelector<HTMLButtonElement>('[data-deck-modules-add-alternative]')!.click(); document.querySelector<HTMLButtonElement>('[data-deck-modules-compile]')!.click(); await vi.waitFor(() => expect(document.querySelector<HTMLButtonElement>('[data-deck-modules-copy]')!.getAttribute('aria-disabled')).toBe('false')); document.querySelector<HTMLButtonElement>('[data-deck-modules-copy]')!.click();
        await vi.waitFor(() => expect(feedback('actions', 'live').textContent).toContain('Copy failed'));
    });

    it('initialize_Compile_EchoesBaselineTokenByteForByte', async () => {
        const fetchMock = vi.fn().mockResolvedValue({ ok: true, json: async () => imported }); vi.stubGlobal('fetch', fetchMock); deckModulesApi().initialize(); await importDraft(); document.querySelector<HTMLInputElement>('[data-deck-modules-name]')!.value = 'Plan A'; document.querySelector<HTMLSelectElement>('[data-deck-modules-profile]')!.value = 'Cedh'; document.querySelector<HTMLTextAreaElement>('[data-deck-modules-plan]')!.value = 'Win with cards.'; document.querySelector<HTMLButtonElement>('[data-deck-modules-add-alternative]')!.click(); document.querySelector<HTMLInputElement>('[data-deck-modules-name]')!.value = 'Plan B'; document.querySelector<HTMLSelectElement>('[data-deck-modules-profile]')!.value = 'Cedh'; document.querySelector<HTMLTextAreaElement>('[data-deck-modules-plan]')!.value = 'Win another way.'; document.querySelector<HTMLButtonElement>('[data-deck-modules-add-alternative]')!.click(); document.querySelector<HTMLButtonElement>('[data-deck-modules-compile]')!.click();
        await vi.waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(2)); expect(JSON.parse(fetchMock.mock.calls[1][1].body).baselineToken).toBe('token with exact bytes ==');
    });

    const alternativeForm = () => ({
        name: document.querySelector<HTMLInputElement>('[data-deck-modules-name]')!,
        profile: document.querySelector<HTMLSelectElement>('[data-deck-modules-profile]')!,
        plan: document.querySelector<HTMLTextAreaElement>('[data-deck-modules-plan]')!,
        heading: document.querySelector<HTMLElement>('[data-deck-modules-configuration-heading]')!,
        add: document.querySelector<HTMLButtonElement>('[data-deck-modules-add-alternative]')!,
        edit: document.querySelector<HTMLButtonElement>('[data-deck-modules-edit]')!,
        done: document.querySelector<HTMLButtonElement>('[data-deck-modules-finish-edit]')!,
    });
    const alternativeChips = () => [...document.querySelectorAll<HTMLButtonElement>('[data-deck-modules-alternative]')];

    const prepareAlternativeForm = async () => {
        deckModulesApi().initialize();
        await importDraft();
        return alternativeForm();
    };

    const typeAlternative = (name: string) => {
        const fields = alternativeForm();
        fields.name.value = name;
        fields.name.dispatchEvent(new Event('input', { bubbles: true }));
        fields.profile.value = 'Casual';
        fields.profile.dispatchEvent(new Event('change', { bubbles: true }));
        fields.plan.value = 'Win with cards.';
        fields.plan.dispatchEvent(new Event('input', { bubbles: true }));
    };

    const removeSelectedAlternative = () =>
        document.querySelector<HTMLButtonElement>('[data-deck-modules-remove]')!.click();
    const unassignedCount = () => document.querySelector('[data-deck-modules-count="unassigned"]')!.textContent;
    const savedRemovalDraft = () => JSON.parse(window.sessionStorage.getItem('deckflow.deck-modules.v1')!);
    const removalPrompt = 'Remove "Plan B"? Its 3 assigned cards return to Unassigned. This cannot be undone.';

    const prepareRemovalWithCards = async () => {
        const twin = { name: 'Twin Card', quantity: 2, board: 'mainboard' };
        const side = { name: 'Side Card', quantity: 1, board: 'sideboard' };
        const response = {
            ...imported,
            baselineMainboardEntries: [...imported.baselineMainboardEntries, twin],
            swapPoolEntries: [side],
        };
        await importPoolDraft(response, '6');
        const importedCount = unassignedCount();
        addTwoAlternatives();
        const moveCard = (name: string, panel: 'strategy' | 'mana') => {
            document.querySelector<HTMLInputElement>(
                `[data-deck-modules-entries="unassigned"] input[aria-label="Select ${name}"]`,
            )!.checked = true;
            document.querySelector<HTMLButtonElement>(`[data-deck-modules-move="unassigned:${panel}"]`)!.click();
        };
        moveCard(twin.name, 'strategy');
        moveCard(side.name, 'mana');

        const draft = savedRemovalDraft();
        const selected = draft.alternatives[1];
        expect(selected.name).toBe('Plan B');
        expect(draft.selectedAlternativeId).toBe(selected.id);
        expect(selected.mainboardEntries).toEqual([expect.objectContaining(twin)]);
        expect(selected.manaSupportEntries).toEqual([expect.objectContaining(side)]);
        return { twin, side, importedCount };
    };

    it('removeAlternative_WithCards_ConfirmsAndReturnsCards', async () => {
        const { twin, side, importedCount } = await prepareRemovalWithCards();
        const confirm = vi.fn(() => true);
        vi.stubGlobal('confirm', confirm);

        removeSelectedAlternative();

        expect(confirm, 'RED removeAlternative_WithCards_ConfirmsAndReturnsCards').toHaveBeenCalledExactlyOnceWith(removalPrompt);
        const chips = alternativeChips();
        expect(chips).toHaveLength(1);
        const [chip] = chips;
        expect(chip.querySelector('.deck-modules__chip-name')!.textContent).toBe('Plan A');
        expect(chip.getAttribute('aria-pressed')).toBe('true');
        expect(unassignedCount()).toBe(importedCount);
        expect(feedback('alternatives', 'live').textContent).toBe('Removed "Plan B". 3 cards returned to Unassigned.');
        expect(document.activeElement).toBe(chip);

        const rows = Array.from(document.querySelectorAll<HTMLTableRowElement>('[data-deck-modules-entries="unassigned"] tr'));
        const rowFor = (name: string) => rows.find(row => row.cells[2].firstChild?.textContent === name)!;
        expect(rowFor(twin.name).cells[1].textContent).toBe('2');
        expect(rowFor(twin.name).querySelector('.deck-modules__origin')).toBeNull();
        expect(rowFor(side.name).cells[1].textContent).toBe('1');
        expect(rowFor(side.name).querySelector('.deck-modules__origin')?.textContent).toBe('Sideboard');
        const draft = savedRemovalDraft();
        expect(draft.unassignedEntries).toEqual(expect.arrayContaining([expect.objectContaining(twin), expect.objectContaining(side)]));
        expect(draft.alternatives).toHaveLength(1);
        expect(draft.selectedAlternativeId).toBe(draft.alternatives[0].id);
    });

    it('removeAlternative_Cancel_ChangesNothing', async () => {
        await prepareRemovalWithCards();
        const confirm = vi.fn(() => false);
        vi.stubGlobal('confirm', confirm);
        const counts = () => Array.from(document.querySelectorAll('[data-deck-modules-count]'), count => count.textContent);
        const beforeCounts = counts();
        const beforeDraft = savedRemovalDraft();

        removeSelectedAlternative();

        expect(confirm, 'RED removeAlternative_Cancel_ChangesNothing').toHaveBeenCalledExactlyOnceWith(removalPrompt);
        expect(alternativeChips()).toHaveLength(2);
        expect(counts()).toEqual(beforeCounts);
        expect(savedRemovalDraft()).toEqual(beforeDraft);
        expect(feedback('alternatives', 'live').textContent).toBe('');
        expect(feedback('alternatives', 'error').textContent).toBe('');
    });

    it('removeAlternative_LastEmpty_NoConfirmAndFocusesName', async () => {
        const form = await prepareAlternativeForm();
        typeAlternative('Plan A');
        form.add.click();
        const confirm = vi.fn();
        vi.stubGlobal('confirm', confirm);

        removeSelectedAlternative();

        expect(feedback('alternatives', 'live').textContent, 'RED removeAlternative_LastEmpty_NoConfirmAndFocusesName')
            .toBe('Removed "Plan A".');
        expect(confirm).not.toHaveBeenCalled();
        expect(alternativeChips()).toHaveLength(0);
        expect(document.querySelector<HTMLElement>('[data-deck-modules-selected-tools]')!.hidden).toBe(true);
        expect(document.activeElement).toBe(form.name);
    });

    it('removeAlternative_WhileEditing_ExitsEditMode', async () => {
        const form = await prepareAlternativeForm();
        addTwoAlternatives();
        form.edit.click();
        expect(form.heading.textContent).toBe('Editing: Plan B');

        removeSelectedAlternative();

        expect(form.heading.textContent, 'RED removeAlternative_WhileEditing_ExitsEditMode').toBe('Baseline strategy configuration');
        expect(form.name.value).toBe('');
        expect(form.profile.value).toBe('');
        expect(form.plan.value).toBe('');
        expect(form.done.hidden).toBe(true);
    });

    it('removeAlternative_BelowLimit_ReenablesAdd', async () => {
        const form = await prepareAlternativeForm();
        const hint = document.querySelector<HTMLElement>('[data-deck-modules-limit-hint]')!;
        for (const name of ['Plan A', 'Plan B', 'Plan C', 'Plan D']) {
            typeAlternative(name);
            form.add.click();
        }
        expect(alternativeChips()).toHaveLength(4);
        expect(form.add.getAttribute('aria-disabled')).toBe('true');
        const confirm = vi.fn();
        vi.stubGlobal('confirm', confirm);

        removeSelectedAlternative();

        expect(form.add.getAttribute('aria-disabled'), 'RED removeAlternative_BelowLimit_ReenablesAdd').toBe('false');
        expect(form.add.hasAttribute('aria-describedby')).toBe(false);
        expect(hint.hidden).toBe(true);
        expect(alternativeChips()).toHaveLength(3);
        expect(confirm).not.toHaveBeenCalled();
    });

    const inputAlternativeName = (nameInput: HTMLInputElement, name: string) => {
        nameInput.value = name;
        nameInput.dispatchEvent(new Event('input', { bubbles: true }));
    };

    it('edit_RenameToDuplicate_IsRejected', async () => {
        const form = await prepareAlternativeForm();
        addTwoAlternatives();
        typeAlternative('  pLaN A  ');
        form.add.click();
        const addError = feedback('configuration', 'error').textContent;
        expect(addError).toBe('An alternative named "pLaN A" already exists. Choose a different name.');
        form.edit.click();
        const previousDraft = savedRemovalDraft();

        inputAlternativeName(form.name, '  pLaN A  ');

        expect(savedRemovalDraft()).toEqual(previousDraft);
        expect(feedback('alternatives', 'error').textContent).toBe(addError);
    });

    it('edit_RenameToBlank_IsRejected', async () => {
        const form = await prepareAlternativeForm();
        addTwoAlternatives();
        typeAlternative('   ');
        form.add.click();
        const addError = feedback('configuration', 'error').textContent;
        expect(addError).toBe('Enter a strategy name before adding the alternative.');
        form.edit.click();
        const previousDraft = savedRemovalDraft();

        inputAlternativeName(form.name, '   ');

        expect(savedRemovalDraft()).toEqual(previousDraft);
        expect(feedback('alternatives', 'error').textContent)
            .toBe('Enter a strategy name before saving the alternative.');
    });

    it('edit_RenameBackToValid_CommitsAndClearsError', async () => {
        const form = await prepareAlternativeForm();
        addTwoAlternatives();
        form.edit.click();

        inputAlternativeName(form.name, 'Plan A');
        expect(feedback('alternatives', 'error').textContent).toContain('already exists');

        inputAlternativeName(form.name, 'Plan B');
        expect(feedback('alternatives', 'error').textContent).toBe('');
        expect(savedRemovalDraft().alternatives[1].name).toBe('Plan B');

        inputAlternativeName(form.name, '   ');
        expect(feedback('alternatives', 'error').textContent).toContain('Enter a strategy name');

        inputAlternativeName(form.name, '  Plan C  ');
        expect(feedback('alternatives', 'error').textContent).toBe('');
        expect(savedRemovalDraft().alternatives[1]).toMatchObject({
            name: 'Plan C',
            manaSupportName: 'Plan C Mana Support',
        });
    });

    it('chipClick_SelectsWithoutEnteringEditMode', async () => {
        const form = await prepareAlternativeForm();
        addTwoAlternatives();
        typeAlternative('Plan C');

        alternativeChips()[0].click();

        expect(form.name.value, 'RED chipClick_SelectsWithoutEnteringEditMode').toBe('Plan C');
        expect(form.profile.value).toBe('Casual');
        expect(form.plan.value).toBe('Win with cards.');
        expect(form.heading.textContent).toBe('Baseline strategy configuration');
        expect(form.add.hidden).toBe(false);
        expect(alternativeChips()[0].getAttribute('aria-pressed')).toBe('true');
    });

    it('chipClick_ThenAdd_CreatesANewAlternative', async () => {
        const form = await prepareAlternativeForm();
        addTwoAlternatives();

        alternativeChips()[0].click();
        typeAlternative('Plan C');
        form.add.click();

        const names = alternativeChips().map(chip => chip.querySelector('.deck-modules__chip-name')!.textContent);
        expect(names, 'RED chipClick_ThenAdd_CreatesANewAlternative').toEqual(['Plan A', 'Plan B', 'Plan C']);
    });

    it('editDetails_EntersEditModeAndDoneEditingExits', async () => {
        const form = await prepareAlternativeForm();
        addTwoAlternatives();

        form.edit.click();

        expect(form.heading.textContent, 'RED editDetails_EntersEditModeAndDoneEditingExits').toBe('Editing: Plan B');
        expect(form.name.value).toBe('Plan B');
        expect(form.add.hidden).toBe(true);
        expect(form.done.hidden).toBe(false);
        expect(document.activeElement).toBe(form.name);
        form.name.value = 'Plan B2';
        form.name.dispatchEvent(new Event('input', { bubbles: true }));
        expect(alternativeChips()[1].querySelector('.deck-modules__chip-name')!.textContent).toBe('Plan B2');
        expect(form.heading.textContent).toBe('Editing: Plan B2');

        form.done.click();

        expect([form.name.value, form.profile.value, form.plan.value]).toEqual(['', '', '']);
        expect(form.heading.textContent).toBe('Baseline strategy configuration');
        expect(form.add.hidden).toBe(false);
        expect(form.done.hidden).toBe(true);
        expect(document.activeElement).toBe(alternativeChips()[1]);
    });

    it('editDetails_LoadsProfileAndRefreshesWidget', async () => {
        const form = await prepareAlternativeForm();
        addTwoAlternatives();
        const refresh = vi.fn();
        vi.stubGlobal('DeckFlow', { ...window.DeckFlow, refreshDfSelect: refresh });

        form.edit.click();

        expect(form.profile.value, 'RED editDetails_LoadsProfileAndRefreshesWidget').toBe('Cedh');
        expect(refresh).toHaveBeenCalledWith(form.profile);
    });

    it('chipClick_WhileEditing_EndsEditMode', async () => {
        const form = await prepareAlternativeForm();
        addTwoAlternatives();
        form.edit.click();

        alternativeChips()[0].click();

        expect(form.heading.textContent).toBe('Baseline strategy configuration');
        expect([form.name.value, form.profile.value, form.plan.value], 'RED chipClick_WhileEditing_EndsEditMode')
            .toEqual(['', '', '']);
        expect(document.activeElement).toBe(alternativeChips()[0]);
    });

    it('addAlternative_DuplicateName_IsRejected', async () => {
        const form = await prepareAlternativeForm();
        typeAlternative('Plan A');
        form.add.click();

        typeAlternative(' plan a ');
        form.add.click();

        expect(feedback('configuration', 'error').textContent, 'RED addAlternative_DuplicateName_IsRejected')
            .toBe('An alternative named "plan a" already exists. Choose a different name.');
        expect(alternativeChips()).toHaveLength(1);
    });

    it('addAlternative_AtLimit_DisablesAddAndExplains', async () => {
        const form = await prepareAlternativeForm();
        addTwoAlternatives();
        for (const name of ['Plan C', 'Plan D']) {
            typeAlternative(name);
            form.add.click();
        }
        const hint = document.querySelector<HTMLElement>('[data-deck-modules-limit-hint]')!;
        const error = feedback('configuration', 'error');
        const limit = 'You already have 4 strategy alternatives, the maximum. Remove one to add another.';

        expect(form.add.getAttribute('aria-disabled'), 'RED addAlternative_AtLimit_DisablesAddAndExplains').toBe('true');
        expect(form.add.getAttribute('aria-describedby')).toBe(hint.id);
        expect(hint.hidden).toBe(false);
        expect(hint.textContent).toBe(limit);
        expect(error.textContent).not.toContain(limit);

        form.add.click();

        expect(error.textContent).toBe(limit);
        expect(alternativeChips()).toHaveLength(4);
    });

    it('initialize_AddAlternative_DisplaysProfileLabelAndPreservesValue', async () => {
        const fetchMock = vi.fn().mockResolvedValue({ ok: true, json: async () => imported }); vi.stubGlobal('fetch', fetchMock);
        deckModulesApi().initialize(); await importDraft();
        document.querySelector<HTMLInputElement>('[data-deck-modules-name]')!.value = 'Plan A';
        document.querySelector<HTMLSelectElement>('[data-deck-modules-profile]')!.value = 'Cedh';
        document.querySelector<HTMLTextAreaElement>('[data-deck-modules-plan]')!.value = 'Win with cards.';
        document.querySelector<HTMLButtonElement>('[data-deck-modules-add-alternative]')!.click();
        expect(document.querySelector('[data-deck-modules-summary-profile]')!.textContent).toBe('cEDH');
        document.querySelector<HTMLInputElement>('[data-deck-modules-name]')!.value = 'Plan B';
        document.querySelector<HTMLSelectElement>('[data-deck-modules-profile]')!.value = 'Cedh';
        document.querySelector<HTMLTextAreaElement>('[data-deck-modules-plan]')!.value = 'Win another way.';
        document.querySelector<HTMLButtonElement>('[data-deck-modules-add-alternative]')!.click();
        document.querySelector<HTMLInputElement>('[data-deck-modules-entries="unassigned"] input')!.checked = true;
        document.querySelector<HTMLButtonElement>('[data-deck-modules-move="unassigned:strategy"]')!.click();
        document.querySelectorAll<HTMLButtonElement>('[data-deck-modules-alternative]')[0].click();
        document.querySelector<HTMLInputElement>('[data-deck-modules-entries="unassigned"] input')!.checked = true;
        document.querySelector<HTMLButtonElement>('[data-deck-modules-move="unassigned:strategy"]')!.click();
        document.querySelector<HTMLButtonElement>('[data-deck-modules-compile]')!.click();
        await vi.waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(2));
        expect(JSON.parse(fetchMock.mock.calls[1][1].body).alternatives.find((alternative: { profile: string }) => alternative.profile === 'Cedh')).toBeTruthy();
        document.querySelector<HTMLButtonElement>('[data-deck-modules-edit]')!.click();
        expect(document.querySelector<HTMLSelectElement>('[data-deck-modules-profile]')!.value).toBe('Cedh');
    });

    it('initialize_AnalysisSucceeds_PersistsAndRendersSnapshot', async () => {
        vi.stubGlobal('fetch', vi.fn().mockImplementation((url: string) => Promise.resolve({ ok: true, json: async () => url === '/deck-modules/analyze' ? { analysisKey: 'analysis-key', analysis } : imported })));
        deckModulesApi().initialize(); await importDraft(); addTwoAlternatives(); await analyzeDeck();
        const stored = JSON.parse(window.sessionStorage.getItem('deckflow.deck-modules.v1')!);
        expect(stored.analysis).toEqual(analysis); expect(stored.analysisKey).toBe('analysis-key'); expect(document.querySelector('[data-deck-modules-analysis-health]')!.textContent).toBe('Needs attention');
    });

    it('initialize_AnalyzeClickedWhileUnbalanced_DoesNotCallAnalyzeEndpoint', async () => {
        const fetchMock = vi.fn().mockResolvedValue({ ok: true, json: async () => imported });
        vi.stubGlobal('fetch', fetchMock);

        deckModulesApi().initialize(); await importDraft();
        const analyzeButton = document.querySelector<HTMLButtonElement>('[data-deck-modules-analyze]')!;
        expect(analyzeButton.getAttribute('aria-disabled')).toBe('true');
        analyzeButton.dispatchEvent(new MouseEvent('click', { bubbles: true }));

        expect(fetchMock.mock.calls.filter(call => call[0] === '/deck-modules/analyze')).toHaveLength(0);
    });

    it('initialize_AnalyzeCedhAlternative_PostsCedhMode', async () => {
        // WR-15: the analysis mode was hardcoded to 'Casual' regardless of the selected
        // alternative's declared profile, quietly contradicting the declared-profile disclosure
        // rendered next to the numbers for a cEDH-declared configuration.
        const fetchMock = vi.fn().mockImplementation((url: string) => Promise.resolve({ ok: true, json: async () => url === '/deck-modules/analyze' ? { analysisKey: 'analysis-key', analysis } : imported }));
        vi.stubGlobal('fetch', fetchMock);
        deckModulesApi().initialize(); await importDraft();
        document.querySelector<HTMLInputElement>('[data-deck-modules-name]')!.value = 'Plan A';
        document.querySelector<HTMLSelectElement>('[data-deck-modules-profile]')!.value = 'Cedh';
        document.querySelector<HTMLTextAreaElement>('[data-deck-modules-plan]')!.value = 'Win fast.';
        document.querySelector<HTMLButtonElement>('[data-deck-modules-add-alternative]')!.click();
        addTwoAlternatives();
        await analyzeDeck();
        const analyzeCall = fetchMock.mock.calls.find(call => call[0] === '/deck-modules/analyze')!;
        expect(JSON.parse(analyzeCall[1].body).mode).toBe('Cedh');
    });

    it('initialize_AnalyzeBracket4Alternative_PostsFocusedMode', async () => {
        const fetchMock = vi.fn().mockImplementation((url: string) => Promise.resolve({ ok: true, json: async () => url === '/deck-modules/analyze' ? { analysisKey: 'analysis-key', analysis } : imported }));
        vi.stubGlobal('fetch', fetchMock);
        deckModulesApi().initialize(); await importDraft();
        document.querySelector<HTMLInputElement>('[data-deck-modules-name]')!.value = 'Plan A';
        document.querySelector<HTMLSelectElement>('[data-deck-modules-profile]')!.value = 'Bracket4HighPower';
        document.querySelector<HTMLTextAreaElement>('[data-deck-modules-plan]')!.value = 'Win eventually.';
        document.querySelector<HTMLButtonElement>('[data-deck-modules-add-alternative]')!.click();
        document.querySelector<HTMLInputElement>('[data-deck-modules-name]')!.value = 'Plan B'; document.querySelector<HTMLSelectElement>('[data-deck-modules-profile]')!.value = 'Bracket4HighPower'; document.querySelector<HTMLTextAreaElement>('[data-deck-modules-plan]')!.value = 'Win eventually.'; document.querySelector<HTMLButtonElement>('[data-deck-modules-add-alternative]')!.click();
        await analyzeDeck();
        const analyzeCall = fetchMock.mock.calls.find(call => call[0] === '/deck-modules/analyze')!;
        expect(JSON.parse(analyzeCall[1].body).mode).toBe('Focused');
    });

    it('analyze_ResponseAfterDraftChange_IsNotApplied', async () => {
        await prepareAlternativeForm();
        for (const name of ['Plan A', 'Plan B', 'Plan C']) {
            typeAlternative(name);
            alternativeForm().add.click();
            document.querySelector<HTMLInputElement>('[data-deck-modules-entries="unassigned"] input')!.checked = true;
            document.querySelector<HTMLButtonElement>('[data-deck-modules-move="unassigned:strategy"]')!.click();
        }

        const [planA, planB, planC] = alternativeChips();
        planB.click();
        const planAId = planA.getAttribute('data-deck-modules-alternative');
        const planCId = planC.getAttribute('data-deck-modules-alternative');
        const first = holdResponse();
        const second = holdResponse();
        const fetchMock = vi.fn().mockReturnValueOnce(first.pending).mockReturnValueOnce(second.pending);
        vi.stubGlobal('fetch', fetchMock);
        vi.spyOn(window, 'confirm').mockReturnValue(true);
        const button = document.querySelector<HTMLButtonElement>('[data-deck-modules-analyze]')!;
        const result = document.querySelector<HTMLElement>('[data-deck-modules-analysis]')!;
        const storedAnalysis = () => {
            const { analysis, analysisKey, analysisStale, comparisonAnalyses } = savedRemovalDraft();
            return { analysis, analysisKey, analysisStale, comparisonAnalyses };
        };

        button.click();
        expect(fetchMock).toHaveBeenCalledTimes(1);
        removeSelectedAlternative();
        expect(savedRemovalDraft().selectedAlternativeId).toBe(planAId);
        expect(unassignedCount()).toBe('1');
        const afterRemove = storedAnalysis();

        first.resolveResponse({ ok: true, json: async () => ({ analysisKey: 'discarded-key', analysis }) });
        await vi.waitFor(() => expect(button.getAttribute('aria-disabled')).toBe('false'));
        expect(storedAnalysis(), 'RED analyze_ResponseAfterDraftChange_IsNotApplied').toEqual(afterRemove);
        expect(result.hidden).toBe(true);
        expect(feedback('actions', 'live').textContent).toBe('');
        expect(feedback('actions', 'error').textContent).toBe('');

        button.click();
        expect(fetchMock).toHaveBeenCalledTimes(2);
        expect(fetchMock.mock.calls[1][0]).toBe('/deck-modules/analyze');
        const { configuration } = JSON.parse(fetchMock.mock.calls[1][1].body);
        expect(configuration.selectedAlternativeId).toBe(planAId);
        expect(configuration.alternatives).toMatchObject([
            { id: planAId, name: 'Plan A' },
            { id: planCId, name: 'Plan C' },
        ]);
        second.resolveResponse({ ok: true, json: async () => ({ analysisKey: 'current-key', analysis }) });
        await vi.waitFor(() => expect(result.hidden).toBe(false));
        expect(storedAnalysis().analysisKey).toBe('current-key');
    });

    const startComparisonAndMoveCard = async () => {
        vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: true, json: async () => imported }));
        const { ids, stored } = await prepareComparison();
        const sides = [
            { configurationId: ids[0], analysisKey: 'analysis-1' },
            { configurationId: ids[1], analysisKey: 'analysis-2' },
        ];
        stored.comparisonAnalyses = Object.fromEntries(sides.map(({ configurationId, analysisKey }) =>
            [configurationId, { analysisKey, analysis }]));
        window.sessionStorage.setItem('deckflow.deck-modules.v1', JSON.stringify(stored));
        document.body.innerHTML = markup();
        deckModulesApi().initialize();

        const response = holdResponse();
        const compareMock = vi.fn().mockReturnValue(response.pending);
        vi.stubGlobal('fetch', compareMock);
        const button = document.querySelector<HTMLButtonElement>('[data-deck-modules-compare]')!;
        const body = document.querySelector<HTMLTableSectionElement>('[data-deck-modules-comparison-body]')!;
        const message = document.querySelector<HTMLElement>('[data-deck-modules-comparison-message]')!;
        button.click();
        expect(button.disabled).toBe(true);
        expect(compareMock).toHaveBeenCalledTimes(1);
        expect(compareMock.mock.calls[0][0]).toBe('/deck-modules/compare');
        expect(JSON.parse(compareMock.mock.calls[0][1].body).sides).toEqual(sides);

        const countBeforeMove = Number(unassignedCount());
        document.querySelector<HTMLInputElement>('[data-deck-modules-entries="unassigned"] input')!.checked = true;
        document.querySelector<HTMLButtonElement>('[data-deck-modules-move="unassigned:core"]')!.click();
        expect(unassignedCount()).toBe(String(countBeforeMove - 1));
        expect(button.disabled).toBe(true);
        return { response, button, body, message };
    };

    it('compare_ResponseAfterDraftChange_IsNotApplied', async () => {
        const { response, button, body, message } = await startComparisonAndMoveCard();
        expect(body.rows).toHaveLength(0);
        const currentMessage = 'Current draft message.';
        message.textContent = currentMessage;

        response.resolveResponse({ ok: true, json: async () => comparisonDelta() });
        await vi.waitFor(() => expect(button.disabled).toBe(false));
        expect.soft(body.rows, 'RED compare_ResponseAfterDraftChange_IsNotApplied: stale delta rendered').toHaveLength(0);
        expect(message.textContent, 'RED compare_ResponseAfterDraftChange_IsNotApplied: current message overwritten').toBe(currentMessage);
    });

    it('compare_FailureAfterDraftChange_WritesNoMessage', async () => {
        const { response, button, message } = await startComparisonAndMoveCard();
        expect(message.textContent).toBe('');

        response.resolveResponse({ ok: false, json: async () => ({ message: 'Stale comparison failure.' }) });
        await vi.waitFor(() => expect(button.disabled).toBe(false));
        expect(message.textContent, 'RED compare_FailureAfterDraftChange_WritesNoMessage: stale failure message written').toBe('');
    });

    const preparePendingCompile = async (previous: boolean) => {
        await prepareAlternativeForm(); addTwoAlternatives();
        const button = document.querySelector<HTMLButtonElement>('[data-deck-modules-compile]')!;
        const report = document.querySelector<HTMLElement>('.deck-modules__report')!;
        if (previous) {
            vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: true, json: async () => ({ diagnostics: [{ rule: 'BannedCard', affectedIdentifiers: ['Black Lotus'] }] }) }));
            button.click();
            await vi.waitFor(() => expect(report.hidden).toBe(false));
        }
        const held = holdResponse();
        vi.stubGlobal('fetch', vi.fn().mockReturnValue(held.pending));
        const idleLabel = button.textContent;
        button.focus(); button.click();
        const finish = async (failure = false) => {
            held.resolveResponse(failure ? compileFailure() : compileResponse());
            await vi.waitFor(() => expect(button.getAttribute('aria-disabled')).toBe('false'));
        };
        const edit = () => {
            document.querySelector<HTMLInputElement>('[data-deck-modules-entries="unassigned"] input')!.checked = true;
            document.querySelector<HTMLButtonElement>('[data-deck-modules-move="unassigned:core"]')!.click();
        };
        const restored = () => {
            expect(button.textContent).toBe(idleLabel);
            expect(button.querySelector('.cutlab-busy-spinner')).toBeNull();
            expect(report.hasAttribute('aria-busy')).toBe(false);
        };
        return { button, report, finish, edit, restored };
    };
    it('compile_Pending_ShowsSpinnerAndCompilingLabel', async () => {
        const { button, report, finish } = await preparePendingCompile(false);
        expect(button.firstElementChild?.matches('span.cutlab-busy-spinner')).toBe(true);
        expect(button.firstElementChild?.getAttribute('aria-hidden')).toBe('true');
        expect(button.textContent).toBe('Compiling…');
        expect(button.getAttribute('aria-disabled')).toBe('true');
        expect(button.hasAttribute('disabled')).toBe(false);
        expect(document.querySelector('[data-deck-modules-blocked="compile"]')!.textContent).toBe('Compilation is running.');
        expect(report.getAttribute('aria-busy')).toBe('true');
        await finish();
    });
    it('compile_Pending_KeepsFocusOnCompileButton', async () => {
        const { button, finish } = await preparePendingCompile(false);
        expect(button.textContent).toBe('Compiling…');
        expect(document.activeElement).toBe(button);
        await finish();
        expect(document.activeElement).toBe(button);
    });
    it('compile_PendingWithPreviousReport_KeepsReportVisible', async () => {
        const { report, finish } = await preparePendingCompile(true);
        expect(report.hidden).toBe(false);
        expect(report.querySelector('li')!.textContent).toBe('Banned or not legal in Commander: Black Lotus.');
        for (const action of ['copy', 'export']) expect(document.querySelector(`[data-deck-modules-${action}]`)!.getAttribute('aria-disabled')).toBe('true');
        await finish();
    });
    it('compile_PendingWithoutPreviousReport_KeepsReportHidden', async () => {
        const { report, finish } = await preparePendingCompile(false);
        expect(report.hidden).toBe(true);
        expect(report.getAttribute('aria-busy')).toBe('true');
        await finish();
        expect(report.hasAttribute('aria-busy')).toBe(false);
    });
    it('compile_DraftEditWhilePending_HidesKeptReport', async () => {
        const { report, finish, edit } = await preparePendingCompile(true);
        expect(report.hidden).toBe(false);
        edit(); expect(report.hidden).toBe(true);
        await finish();
        expect(report.hidden).toBe(true);
        expect(report.hasAttribute('aria-busy')).toBe(false);
    });
    it.each([
        { scenario: 'Success', hadReport: false, failure: false, superseded: false, expected: 'RestoresLabelAndClearsBusy' },
        { scenario: 'Failure', hadReport: true, failure: true, superseded: false, expected: 'RestoresLabelClearsBusyAndHidesReport' },
        { scenario: 'Superseded', hadReport: false, failure: false, superseded: true, expected: 'RestoresLabelAndClearsBusy' }
    ])('compile_$scenario_$expected', async ({ hadReport, failure, superseded }) => {
        const { button, report, finish, edit, restored } = await preparePendingCompile(hadReport);
        expect(button.textContent).toBe('Compiling…');
        if (!failure) expect(report.getAttribute('aria-busy')).toBe('true');
        if (superseded) edit();
        await finish(failure);
        restored();
        if (failure) {
            expect(report.hidden).toBe(true);
            expect(document.querySelector('[data-deck-modules-feedback="actions"] [data-deck-modules-error]')!.textContent).toBe('<b>Boom</b>');
        }
        if (superseded) {
            expect(document.querySelector('[data-deck-modules-feedback="actions"] [data-deck-modules-live]')!.textContent).toBe('');
        }
    });

    it('compile_ResponseAfterDraftChange_DoesNotRestoreReport', async () => {
        await prepareAlternativeForm();
        addTwoAlternatives();
        const first = holdResponse();
        const second = holdResponse();
        const fetchMock = vi.fn().mockReturnValueOnce(first.pending).mockReturnValueOnce(second.pending);
        vi.stubGlobal('fetch', fetchMock);
        const button = document.querySelector<HTMLButtonElement>('[data-deck-modules-compile]')!;
        const report = document.querySelector<HTMLElement>('.deck-modules__report')!;
        const moveToCore = () => {
            document.querySelector<HTMLInputElement>('[data-deck-modules-entries="unassigned"] input')!.checked = true;
            document.querySelector<HTMLButtonElement>('[data-deck-modules-move="unassigned:core"]')!.click();
        };

        button.click();
        expect(fetchMock).toHaveBeenCalledTimes(1);
        moveToCore();
        expect(unassignedCount()).toBe('2');
        expect(report.hidden).toBe(true);
        first.resolveResponse(compileResponse());
        await vi.waitFor(() => expect(button.getAttribute('aria-disabled')).toBe('false'));
        expect(report.hidden, 'RED compile_ResponseAfterDraftChange_DoesNotRestoreReport').toBe(true);
        expect(document.querySelector('[data-deck-modules-export]')!.getAttribute('aria-disabled')).toBe('true');
        expect(document.querySelector('[data-deck-modules-copy]')!.getAttribute('aria-disabled')).toBe('true');
        expect(feedback('actions', 'live').textContent).toBe('');
        expect(feedback('actions', 'error').textContent).toBe('');

        button.click();
        expect(fetchMock).toHaveBeenCalledTimes(2);
        expect(fetchMock.mock.calls[1][0]).toBe('/deck-modules/compile');
        moveToCore();
        expect(unassignedCount()).toBe('1');
        second.resolveResponse(compileFailure());
        await vi.waitFor(() => expect(button.getAttribute('aria-disabled')).toBe('false'));
        expect(feedback('actions', 'error').textContent).toBe('');
    });

    it('initialize_AnalyzeDoubleClickWhileInFlight_FiresOnlyOneRequest', async () => {
        // WR-08: analyze() is the expensive Scryfall-backed path; an impatient double-click must
        // not fire concurrent analyses (CLAUDE.md records live Cloudflare IP blocks from this).
        let resolveAnalyze: ((value: unknown) => void) | null = null;
        const fetchMock = vi.fn().mockImplementation((url: string) => url === '/deck-modules/analyze'
            ? new Promise(resolve => { resolveAnalyze = resolve; }).then(() => ({ ok: true, json: async () => ({ analysisKey: 'analysis-key', analysis }) }))
            : Promise.resolve({ ok: true, json: async () => imported }));
        vi.stubGlobal('fetch', fetchMock);
        deckModulesApi().initialize(); await importDraft(); addTwoAlternatives();
        const button = document.querySelector<HTMLButtonElement>('[data-deck-modules-analyze]')!;
        button.dispatchEvent(new MouseEvent('click', { bubbles: true }));
        await vi.waitFor(() => expect(fetchMock.mock.calls.filter(call => call[0] === '/deck-modules/analyze')).toHaveLength(1));
        expect(button.getAttribute('aria-disabled')).toBe('true');
        button.dispatchEvent(new MouseEvent('click', { bubbles: true }));
        button.dispatchEvent(new MouseEvent('click', { bubbles: true }));
        resolveAnalyze!(undefined);
        await vi.waitFor(() => expect(document.querySelector<HTMLElement>('[data-deck-modules-analysis]')!.hidden).toBe(false));
        expect(fetchMock.mock.calls.filter(call => call[0] === '/deck-modules/analyze')).toHaveLength(1);
    });

    it('initialize_AnalysisWithHandoffKey_ShowsEncodedFullReportLink', async () => {
        const handoffAnalysis = { ...analysis, manabaseHandoffKey: 'handoff key' };
        vi.stubGlobal('fetch', vi.fn().mockImplementation((url: string) => Promise.resolve({ ok: true, json: async () => url === '/deck-modules/analyze' ? { analysisKey: 'analysis-key', analysis: handoffAnalysis } : imported })));
        deckModulesApi().initialize(); await importDraft(); addTwoAlternatives(); await analyzeDeck();
        const handoff = document.querySelector<HTMLAnchorElement>('[data-deck-modules-manabase-handoff]')!;
        await vi.waitFor(() => expect(handoff.hidden).toBe(false)); expect(handoff.href).toContain('/manabase?handoff=handoff%20key');
    });

    it('initialize_StaleAnalysisWithHandoffKey_KeepsLinkAndExplainsEarlierConfiguration', async () => {
        const handoffAnalysis = { ...analysis, manabaseHandoffKey: 'handoff-key' };
        window.sessionStorage.setItem('deckflow.deck-modules.v1', JSON.stringify({ version: 1, baselineToken: 'token', commandZone: [], baselineMainboardEntries: [], unassignedEntries: [], coreEntries: [], alternatives: [], selectedAlternativeId: '', analysis: handoffAnalysis, analysisKey: 'analysis-key', analysisStale: true }));
        deckModulesApi().initialize();
        await vi.waitFor(() => expect(document.querySelector<HTMLAnchorElement>('[data-deck-modules-manabase-handoff]')!.hidden).toBe(false));
        expect(document.querySelector<HTMLElement>('[data-deck-modules-handoff-note]')!.textContent).toContain('earlier configuration');
    });

    it('initialize_NamedAttributedFinding_RendersNamedCause', async () => {
        vi.stubGlobal('fetch', vi.fn().mockImplementation((url: string) => Promise.resolve({ ok: true, json: async () => url === '/deck-modules/analyze' ? { analysisKey: 'analysis-key', analysis } : imported })));
        deckModulesApi().initialize(); await importDraft(); addTwoAlternatives(); await analyzeDeck();
        expect(document.querySelector('[data-deck-modules-cause="named"]')).not.toBeNull();
    });

    it('initialize_InferredAttributedFinding_RendersInferredCause', async () => {
        const inferred = { ...analysis, attributedFindings: [{ ...analysis.attributedFindings[0], strength: 'ModuleMembership', attributedCard: null, attributedModule: 'Strategy B', swapDirection: null }] };
        vi.stubGlobal('fetch', vi.fn().mockImplementation((url: string) => Promise.resolve({ ok: true, json: async () => url === '/deck-modules/analyze' ? { analysisKey: 'analysis-key', analysis: inferred } : imported })));
        deckModulesApi().initialize(); await importDraft(); addTwoAlternatives(); await analyzeDeck();
        expect(document.querySelector('[data-deck-modules-cause="inferred"]')).not.toBeNull();
    });

    it('initialize_UnattributedFinding_RendersNoCause', async () => {
        const none = { ...analysis, attributedFindings: [{ ...analysis.attributedFindings[0], strength: 'None', attributedCard: null, attributedModule: null, swapDirection: null }] };
        vi.stubGlobal('fetch', vi.fn().mockImplementation((url: string) => Promise.resolve({ ok: true, json: async () => url === '/deck-modules/analyze' ? { analysisKey: 'analysis-key', analysis: none } : imported })));
        deckModulesApi().initialize(); await importDraft(); addTwoAlternatives(); await analyzeDeck();
        expect(document.querySelector('[data-deck-modules-cause]')).toBeNull();
    });

    it('initialize_AnalysisThenPanelMove_PreservesNumbersAndShowsStaleMarker', async () => {
        vi.stubGlobal('fetch', vi.fn().mockImplementation((url: string) => Promise.resolve({ ok: true, json: async () => url === '/deck-modules/analyze' ? { analysisKey: 'analysis-key', analysis } : imported })));
        deckModulesApi().initialize(); await importDraft(); addTwoAlternatives(); await analyzeDeck();
        const health = document.querySelector('[data-deck-modules-analysis-health]')!.textContent; document.querySelector<HTMLInputElement>('[data-deck-modules-entries="unassigned"] input')!.checked = true; document.querySelector<HTMLButtonElement>('[data-deck-modules-move="unassigned:core"]')!.click();
        expect(document.querySelector('[data-deck-modules-analysis-health]')!.textContent).toBe(health); expect(document.querySelector<HTMLElement>('[data-deck-modules-analysis-stale]')!.hidden).toBe(false);
    });

    it('initialize_AnalysisThenAlternativeSelection_ShowsStaleMarker', async () => {
        vi.stubGlobal('fetch', vi.fn().mockImplementation((url: string) => Promise.resolve({ ok: true, json: async () => url === '/deck-modules/analyze' ? { analysisKey: 'analysis-key', analysis } : imported })));
        deckModulesApi().initialize(); await importDraft(); addTwoAlternatives(); await analyzeDeck();
        document.querySelector<HTMLInputElement>('[data-deck-modules-name]')!.value = 'Plan A'; document.querySelector<HTMLSelectElement>('[data-deck-modules-profile]')!.value = 'Cedh'; document.querySelector<HTMLTextAreaElement>('[data-deck-modules-plan]')!.value = 'Win.'; document.querySelector<HTMLButtonElement>('[data-deck-modules-add-alternative]')!.click(); document.querySelector<HTMLInputElement>('[data-deck-modules-name]')!.value = 'Plan B'; document.querySelector<HTMLSelectElement>('[data-deck-modules-profile]')!.value = 'Cedh'; document.querySelector<HTMLTextAreaElement>('[data-deck-modules-plan]')!.value = 'Win later.'; document.querySelector<HTMLButtonElement>('[data-deck-modules-add-alternative]')!.click(); document.querySelectorAll<HTMLButtonElement>('[data-deck-modules-alternative]')[0].click();
        expect(document.querySelector<HTMLElement>('[data-deck-modules-analysis-stale]')!.hidden).toBe(false);
    });

    it('initialize_AnalysisThenAddAlternative_ShowsStaleMarker', async () => {
        // CR-03: addAlternative() re-points selectedAlternativeId at the new alternative, so a
        // prior analysis must be marked stale the same way move()/selection/edit already do --
        // otherwise the panel keeps showing the previous alternative's numbers as current.
        vi.stubGlobal('fetch', vi.fn().mockImplementation((url: string) => Promise.resolve({ ok: true, json: async () => url === '/deck-modules/analyze' ? { analysisKey: 'analysis-key', analysis } : imported })));
        deckModulesApi().initialize(); await importDraft(); addTwoAlternatives();
        document.querySelector<HTMLInputElement>('[data-deck-modules-name]')!.value = 'Plan C'; document.querySelector<HTMLSelectElement>('[data-deck-modules-profile]')!.value = 'Cedh'; document.querySelector<HTMLTextAreaElement>('[data-deck-modules-plan]')!.value = 'Win.'; document.querySelector<HTMLButtonElement>('[data-deck-modules-add-alternative]')!.click();
        await analyzeDeck();
        document.querySelector<HTMLInputElement>('[data-deck-modules-name]')!.value = 'Plan D'; document.querySelector<HTMLSelectElement>('[data-deck-modules-profile]')!.value = 'Cedh'; document.querySelector<HTMLTextAreaElement>('[data-deck-modules-plan]')!.value = 'Win later.'; document.querySelector<HTMLButtonElement>('[data-deck-modules-add-alternative]')!.click();
        expect(document.querySelector<HTMLElement>('[data-deck-modules-analysis-stale]')!.hidden).toBe(false);
    });

    it('initialize_AnalysisThenAlternativeEdit_ShowsStaleMarker', async () => {
        vi.stubGlobal('fetch', vi.fn().mockImplementation((url: string) => Promise.resolve({ ok: true, json: async () => url === '/deck-modules/analyze' ? { analysisKey: 'analysis-key', analysis } : imported })));
        deckModulesApi().initialize(); await importDraft(); addTwoAlternatives(); document.querySelector<HTMLButtonElement>('[data-deck-modules-edit]')!.click(); await analyzeDeck();
        const name = document.querySelector<HTMLInputElement>('[data-deck-modules-name]')!; name.value = 'Edited'; name.dispatchEvent(new Event('input', { bubbles: true }));
        expect(document.querySelector<HTMLElement>('[data-deck-modules-analysis-stale]')!.hidden).toBe(false);
    });

    it('initialize_ReanalyzeAfterStale_ReplacesNumbersAndHidesMarker', async () => {
        const refreshed = { ...analysis, health: 'Healthy' }; const fetchMock = vi.fn().mockImplementation((url: string) => Promise.resolve({ ok: true, json: async () => url === '/deck-modules/analyze' ? { analysisKey: 'analysis-key', analysis: fetchMock.mock.calls.filter(call => call[0] === '/deck-modules/analyze').length === 1 ? analysis : refreshed } : imported })); vi.stubGlobal('fetch', fetchMock);
        deckModulesApi().initialize(); await importDraft(); addTwoAlternatives(); await analyzeDeck(); document.querySelector<HTMLInputElement>('[data-deck-modules-entries="unassigned"] input')!.checked = true; document.querySelector<HTMLButtonElement>('[data-deck-modules-move="unassigned:core"]')!.click(); await analyzeDeck(); await vi.waitFor(() => expect(document.querySelector('[data-deck-modules-analysis-health]')!.textContent).toBe('Healthy'));
        expect(document.querySelector('[data-deck-modules-analysis-health]')!.textContent).toBe('Healthy'); expect(document.querySelector<HTMLElement>('[data-deck-modules-analysis-stale]')!.hidden).toBe(true);
    });

    it('initialize_StoredAnalysis_RestoresSnapshotAndStaleState', async () => {
        window.sessionStorage.setItem('deckflow.deck-modules.v1', JSON.stringify({ version: 1, baselineToken: 'token', commandZone: [], baselineMainboardEntries: [], unassignedEntries: [], coreEntries: [], alternatives: [], selectedAlternativeId: '', analysis, analysisKey: 'analysis-key', analysisStale: true }));
        deckModulesApi().initialize();
        expect(document.querySelector<HTMLElement>('[data-deck-modules-analysis]')!.hidden).toBe(false); expect(document.querySelector('[data-deck-modules-analysis-health]')!.textContent).toBe('Needs attention'); expect(document.querySelector<HTMLElement>('[data-deck-modules-analysis-stale]')!.hidden).toBe(false);
    });

    it('initialize_MalformedRestoredProfileValue_DoesNotAbortRenderWithSyntaxError', () => {
        // WR-13: alternative.profile round-trips through sessionStorage unvalidated. Building a
        // dynamic attribute selector from it (`option[value="${...}"]`) let a value containing `"`
        // throw a querySelector SyntaxError, aborting the rest of render() -- panels, balance
        // state, and the comparison picker all stopped updating with no error surfaced.
        window.sessionStorage.setItem('deckflow.deck-modules.v1', JSON.stringify({
            version: 1, baselineToken: 'token', commandZone: [], baselineMainboardEntries: [{ name: 'Sol Ring', quantity: 1 }], unassignedEntries: [{ name: 'Sol Ring', quantity: 1 }], coreEntries: [],
            alternatives: [{ id: 'a', name: 'Plan A', profile: 'Cedh"][malformed', playPlan: 'Win.', mainboardEntries: [], manaSupportName: 'Mana', manaSupportEntries: [] }],
            selectedAlternativeId: 'a',
        }));

        expect(() => deckModulesApi().initialize()).not.toThrow();
        // Panels rendered past the malformed-selector line rather than aborting.
        expect(document.querySelector('[data-deck-modules-count="unassigned"]')!.textContent).toBe('1');
        expect(document.querySelector<HTMLElement>('[data-deck-modules-summary-profile]')!.textContent).toBe('Cedh"][malformed');
    });

    it('initialize_StoredDraftWithoutAnalysis_HidesAnalysisPanelWithoutThrowing', () => {
        window.sessionStorage.setItem('deckflow.deck-modules.v1', JSON.stringify({ version: 1, baselineToken: 'token', commandZone: [], baselineMainboardEntries: [], unassignedEntries: [], coreEntries: [], alternatives: [], selectedAlternativeId: '' }));
        expect(() => deckModulesApi().initialize()).not.toThrow(); expect(document.querySelector<HTMLElement>('[data-deck-modules-analysis]')!.hidden).toBe(true);
    });

    it.each([
        { status: 'Unavailable', label: 'Unavailable', provisional: true, bracket: 3, fastManaCount: 0 },
        { status: 'Unavailable', label: 'Unavailable', provisional: false, bracket: 4, fastManaCount: 1 },
        { status: 'CheckedNone', label: 'Checked, none found', provisional: false, bracket: 4, fastManaCount: 1 },
        { status: 'Found', label: 'Found', provisional: false, bracket: 4, fastManaCount: 1 },
    ])('initialize_CommanderSignals_RendersCountsAndEvidence ($status, provisional=$provisional)', async ({ status, label, provisional, bracket, fastManaCount }) => {
        const gameChangers = fastManaCount ? ['Cyclonic Rift', 'Mana Vault'] : ['Cyclonic Rift'];
        const signals = {
            bracketNumber: bracket, gameChangers, gameChangerCount: gameChangers.length,
            permanentFastManaGameChangerCount: fastManaCount, massLandDenialCards: [], extraTurnCards: [],
            comboEvidenceStatus: status, isProvisional: provisional, floorReasonCodes: [],
            rulesetId: 'commander-2026-12-14', rulesetEffectiveDate: '2026-12-14',
            interactionAttributionAvailable: false, interactionsByModule: [], declared: null,
        };
        vi.stubGlobal('fetch', vi.fn().mockImplementation((url: string) => Promise.resolve({
            ok: true,
            json: async () => url === '/deck-modules/analyze' ? { analysisKey: 'analysis-key', analysis: { ...analysis, signals } } : imported,
        })));

        deckModulesApi().initialize(); await importDraft(); addTwoAlternatives(); await analyzeDeck();

        expect(document.querySelector('[data-deck-modules-bracket]')?.textContent).toBe(`Bracket ${bracket}`);
        expect(document.querySelector('[data-deck-modules-gamechanger-count]')?.textContent).toBe(String(gameChangers.length));
        expect(document.querySelector('[data-deck-modules-permanent-fast-mana-count]')?.textContent).toBe(String(fastManaCount));
        expect(document.querySelector('[data-deck-modules-combo-evidence]')?.textContent).toBe(label);
        const note = document.querySelector<HTMLElement>('[data-deck-modules-provisional]')!;
        expect(note.hidden).toBe(!provisional);
        expect(note.textContent).toBe('Combo evidence unavailable; bracket may be higher.');
    });

    it('initialize_LegacySignalSnapshot_DiscardsCachedAnalysisAndKeepsDraft', async () => {
        deckModulesApi().initialize(); await importDraft(); addTwoAlternatives();
        const key = 'deckflow.deck-modules.v1';
        const stored = JSON.parse(window.sessionStorage.getItem(key)!);
        const alternativeId = stored.selectedAlternativeId;
        const legacyAnalysis = { ...analysis, signals: { bracketNumber: 4, gameChangers: ['Mana Vault'] } };
        stored.analysis = legacyAnalysis;
        stored.analysisKey = 'legacy-analysis-key';
        stored.comparisonAnalyses = { [alternativeId]: { analysis: legacyAnalysis, analysisKey: 'legacy-analysis-key' } };
        window.sessionStorage.setItem(key, JSON.stringify(stored));

        deckModulesApi().initialize();

        expect(document.querySelector<HTMLElement>('[data-deck-modules-analysis]')?.hidden).toBe(true);
        const restored = JSON.parse(window.sessionStorage.getItem(key)!);
        expect(restored.alternatives.some((alternative: { id: string }) => alternative.id === alternativeId)).toBe(true);
        expect(restored.analysisKey).toBeUndefined();
        expect(restored.comparisonAnalyses[alternativeId]).toBeUndefined();
    });

    it('initialize_CurrentSignalSnapshot_RestoresCachedAnalysis', async () => {
        deckModulesApi().initialize(); await importDraft(); addTwoAlternatives();
        const key = 'deckflow.deck-modules.v1';
        const stored = JSON.parse(window.sessionStorage.getItem(key)!);
        const alternativeId = stored.selectedAlternativeId;
        const currentAnalysis = {
            ...analysis,
            signals: {
                bracketNumber: 4, gameChangers: ['Mana Vault'], gameChangerCount: 1,
                permanentFastManaGameChangerCount: 1, massLandDenialCards: [], extraTurnCards: [],
                comboEvidenceStatus: 'CheckedNone', isProvisional: false, floorReasonCodes: [],
                rulesetId: 'commander-2026-12-14', rulesetEffectiveDate: '2026-12-14',
                interactionAttributionAvailable: false, interactionsByModule: [], declared: null,
            },
        };
        const comparisonSnapshot = { analysis: currentAnalysis, analysisKey: 'current-comparison-key' };
        stored.analysis = currentAnalysis;
        stored.analysisKey = 'current-analysis-key';
        stored.comparisonAnalyses = { [alternativeId]: comparisonSnapshot };
        window.sessionStorage.setItem(key, JSON.stringify(stored));

        deckModulesApi().initialize();

        expect(document.querySelector<HTMLElement>('[data-deck-modules-analysis]')?.hidden).toBe(false);
        expect(document.querySelector('[data-deck-modules-bracket]')?.textContent).toBe('Bracket 4');
        expect(document.querySelector('[data-deck-modules-gamechanger-count]')?.textContent).toBe('1');
        const restored = JSON.parse(window.sessionStorage.getItem(key)!);
        expect(restored.analysis).toEqual(currentAnalysis);
        expect(restored.analysisKey).toBe('current-analysis-key');
        expect(restored.comparisonAnalyses[alternativeId]).toEqual(comparisonSnapshot);
    });

    it('initialize_DeclaredPlayPlan_RendersAngleBracketsAsText', async () => {
        const playPlan = 'Win with <b>combat</b>.';
        const declaredAnalysis = { ...analysis, signals: { bracketNumber: 4, gameChangers: [], gameChangerCount: 0, permanentFastManaGameChangerCount: 0, massLandDenialCards: [], extraTurnCards: [], comboEvidenceStatus: 'Unavailable', isProvisional: false, floorReasonCodes: [], rulesetId: 'commander-2026-12-14', rulesetEffectiveDate: '2026-12-14', interactionAttributionAvailable: false, interactionsByModule: [], declared: { profile: 'Bracket 4 High Power', playPlan, isDeclared: true, profileDisagreementNote: null } } };
        vi.stubGlobal('fetch', vi.fn().mockImplementation((url: string) => Promise.resolve({ ok: true, json: async () => url === '/deck-modules/analyze' ? { analysisKey: 'analysis-key', analysis: declaredAnalysis } : imported })));

        deckModulesApi().initialize(); await importDraft(); addTwoAlternatives(); await analyzeDeck();

        const plan = document.querySelector('[data-deck-modules-declared-plan]')!;
        expect(plan.textContent).toBe(playPlan); expect(plan.querySelector('b')).toBeNull();
    });

    it('initialize_InteractionAttributionUnavailable_ShowsUnavailableLineAndHidesTable', async () => {
        const unavailableAnalysis = { ...analysis, signals: { bracketNumber: 4, gameChangers: [], gameChangerCount: 0, permanentFastManaGameChangerCount: 0, massLandDenialCards: [], extraTurnCards: [], comboEvidenceStatus: 'Unavailable', isProvisional: false, floorReasonCodes: [], rulesetId: 'commander-2026-12-14', rulesetEffectiveDate: '2026-12-14', interactionAttributionAvailable: false, interactionsByModule: [], declared: null } };
        vi.stubGlobal('fetch', vi.fn().mockImplementation((url: string) => Promise.resolve({ ok: true, json: async () => url === '/deck-modules/analyze' ? { analysisKey: 'analysis-key', analysis: unavailableAnalysis } : imported })));

        deckModulesApi().initialize(); await importDraft(); addTwoAlternatives(); await analyzeDeck();

        expect(document.querySelector<HTMLElement>('[data-deck-modules-interactions-unavailable]')!.hidden).toBe(false);
        expect(document.querySelector<HTMLElement>('[data-deck-modules-interactions]')!.closest('table')!.hidden).toBe(true);
    });

    it('initialize_InteractionRowsAvailable_RendersIntoTheTbodyWithoutDestroyingIt', async () => {
        // WR-10: data-deck-modules-interactions previously lived on both the <table> and its
        // <tbody>, so query() resolved to the (first-in-document-order) <table> and
        // replaceChildren() deleted the <tbody> outright, appending rows as direct <table>
        // children instead. The outer hook is now data-deck-modules-interactions-table, so the
        // attribute identifies exactly one element and the rows must land inside a surviving
        // <tbody>.
        const availableAnalysis = { ...analysis, signals: { bracketNumber: 4, gameChangers: [], gameChangerCount: 0, permanentFastManaGameChangerCount: 0, massLandDenialCards: [], extraTurnCards: [], comboEvidenceStatus: 'Unavailable', isProvisional: false, floorReasonCodes: [], rulesetId: 'commander-2026-12-14', rulesetEffectiveDate: '2026-12-14', interactionAttributionAvailable: true, interactionsByModule: [{ moduleName: 'Strategy', interactionCount: 2 }], declared: null } };
        vi.stubGlobal('fetch', vi.fn().mockImplementation((url: string) => Promise.resolve({ ok: true, json: async () => url === '/deck-modules/analyze' ? { analysisKey: 'analysis-key', analysis: availableAnalysis } : imported })));

        deckModulesApi().initialize(); await importDraft(); addTwoAlternatives(); await analyzeDeck();

        const tbody = document.querySelector<HTMLElement>('[data-deck-modules-interactions]')!;
        expect(tbody.tagName).toBe('TBODY');
        expect(tbody.parentElement?.tagName).toBe('TABLE');
        expect(tbody.querySelectorAll('tr')).toHaveLength(1);
        expect(tbody.textContent).toContain('Strategy');
    });

    it('initialize_ComparisonPicker_ListsCompiledAlternativesAndRejectsSameSide', async () => {
        deckModulesApi().initialize(); await importDraft();
        document.querySelector<HTMLInputElement>('[data-deck-modules-name]')!.value = 'Plan A'; document.querySelector<HTMLSelectElement>('[data-deck-modules-profile]')!.value = 'Cedh'; document.querySelector<HTMLTextAreaElement>('[data-deck-modules-plan]')!.value = 'Win.';
        document.querySelector<HTMLButtonElement>('[data-deck-modules-add-alternative]')!.click(); document.querySelector<HTMLInputElement>('[data-deck-modules-name]')!.value = 'Plan B'; document.querySelector<HTMLSelectElement>('[data-deck-modules-profile]')!.value = 'Cedh'; document.querySelector<HTMLTextAreaElement>('[data-deck-modules-plan]')!.value = 'Win differently.'; document.querySelector<HTMLButtonElement>('[data-deck-modules-add-alternative]')!.click();
        const reference = document.querySelector<HTMLSelectElement>('[data-deck-modules-compare-reference]')!;
        const other = document.querySelector<HTMLSelectElement>('[data-deck-modules-compare-other]')!;
        expect(reference.options).toHaveLength(2); expect(other.options).toHaveLength(2);
        other.value = reference.value; other.dispatchEvent(new Event('change', { bubbles: true }));
        expect(document.querySelector<HTMLElement>('[data-deck-modules-comparison-message]')!.textContent).toContain('different');
    });

    it('initialize_ComparisonCacheMiss_RepostsStoredPayloadWithoutAnalyzing', async () => {
        const delta = { reference: { configurationName: 'Plan A', isAnalyzed: true, landCount: 30, landTargetDelta: 0, rampSourceCount: 8, hardToCastCount: 1, health: 'Healthy' }, columns: [{ configurationName: 'Plan B', isAnalyzed: true, landCount: 30, landCountDelta: 0, landTargetDelta: 0, rampSourceCount: 8, rampSourceCountDelta: 0, hardToCastCount: 1, hardToCastCountDelta: 0, health: 'Healthy', isCoreOnly: true }], colorRows: [], interactionRows: [] };
        let ids: string[] = []; const fetchMock = vi.fn().mockImplementation((url: string) => Promise.resolve(url === '/deck-modules/compare' && fetchMock.mock.calls.filter(call => call[0] === url).length === 1 ? { ok: false, status: 409, json: async () => ({ missingConfigurationIds: ids }) } : { ok: true, status: 200, json: async () => url === '/deck-modules/compare' ? delta : imported }));
        vi.stubGlobal('fetch', fetchMock); deckModulesApi().initialize(); await importDraft();
        document.querySelector<HTMLInputElement>('[data-deck-modules-name]')!.value = 'Plan A'; document.querySelector<HTMLSelectElement>('[data-deck-modules-profile]')!.value = 'Cedh'; document.querySelector<HTMLTextAreaElement>('[data-deck-modules-plan]')!.value = 'A.'; document.querySelector<HTMLButtonElement>('[data-deck-modules-add-alternative]')!.click();
        document.querySelector<HTMLInputElement>('[data-deck-modules-name]')!.value = 'Plan B'; document.querySelector<HTMLSelectElement>('[data-deck-modules-profile]')!.value = 'Cedh'; document.querySelector<HTMLTextAreaElement>('[data-deck-modules-plan]')!.value = 'B.'; document.querySelector<HTMLButtonElement>('[data-deck-modules-add-alternative]')!.click();
        const stored = JSON.parse(window.sessionStorage.getItem('deckflow.deck-modules.v1')!); ids = stored.alternatives.map((alternative: { id: string }) => alternative.id); stored.comparisonAnalyses = Object.fromEntries(ids.map((id, index) => [id, { analysis, analysisKey: `${index}-key` }])); window.sessionStorage.setItem('deckflow.deck-modules.v1', JSON.stringify(stored));
        // comparisonAnalyses is held in-memory (populated by analyze(), mirroring what a live tab
        // actually holds), so simulate a reload against a fresh page element.
        document.body.innerHTML = markup(); deckModulesApi().initialize();
        document.querySelector<HTMLSelectElement>('[data-deck-modules-compare-reference]')!.value = ids[0]; const other = document.querySelector<HTMLSelectElement>('[data-deck-modules-compare-other]')!; other.value = ids[1]; other.dispatchEvent(new Event('change', { bubbles: true })); document.querySelector<HTMLButtonElement>('[data-deck-modules-compare]')!.click();
        await vi.waitFor(() => expect(fetchMock.mock.calls.filter(call => call[0] === '/deck-modules/compare')).toHaveLength(2));
        expect(fetchMock.mock.calls.filter(call => call[0] === '/deck-modules/analyze')).toHaveLength(0); expect(document.querySelector('[data-deck-modules-comparison-body]')!.textContent).toContain('No change');
    });

    it('initialize_ComparisonAnalysedSides_PostsOnceAndRendersTwoColumns', async () => {
        const fetchMock = vi.fn().mockImplementation((url: string) => Promise.resolve({ ok: true, status: 200, json: async () => url === '/deck-modules/compare' ? comparisonDelta() : imported })); vi.stubGlobal('fetch', fetchMock);
        const { ids, stored } = await prepareComparison(); stored.comparisonAnalyses = Object.fromEntries(ids.map((id, index) => [id, { analysis, analysisKey: `${index}-key` }])); window.sessionStorage.setItem('deckflow.deck-modules.v1', JSON.stringify(stored));
        document.querySelector<HTMLButtonElement>('[data-deck-modules-compare]')!.click();
        await vi.waitFor(() => expect(document.querySelectorAll('[data-deck-modules-comparison-body] tr:first-child td')).toHaveLength(2));
        expect(fetchMock.mock.calls.filter(call => call[0] === '/deck-modules/compare')).toHaveLength(1);
    });

    it('initialize_ComparisonCacheMissWithoutStoredAnalysis_PromptsToAnalyseAndDoesNotRetry', async () => {
        const fetchMock = vi.fn().mockImplementation((url: string) => Promise.resolve(url === '/deck-modules/compare' ? { ok: false, status: 409, json: async () => ({ missingConfigurationIds: [secondId] }) } : { ok: true, status: 200, json: async () => imported })); let secondId = '';
        vi.stubGlobal('fetch', fetchMock); const { ids, stored } = await prepareComparison(); secondId = ids[1]; stored.comparisonAnalyses = { [ids[0]]: { analysis, analysisKey: 'first-key' } }; window.sessionStorage.setItem('deckflow.deck-modules.v1', JSON.stringify(stored));
        document.querySelector<HTMLButtonElement>('[data-deck-modules-compare]')!.click();
        await vi.waitFor(() => expect(document.querySelector<HTMLElement>('[data-deck-modules-comparison-message]')!.textContent).toBe('Analyse Plan B first.'));
        expect(fetchMock.mock.calls.filter(call => call[0] === '/deck-modules/compare')).toHaveLength(1);
    });

    it('initialize_ComparisonNetworkFault_ShowsFailureMessageInsteadOfUnhandledRejection', async () => {
        // WR-09: a network fault rejects postJson()'s fetch promise; without a catch, the
        // rejection propagated out of `void compare()` as an unhandled promise rejection and the
        // panel silently did nothing -- no message rendered at all.
        const fetchMock = vi.fn().mockImplementation((url: string) => url === '/deck-modules/compare' ? Promise.reject(new TypeError('Failed to fetch')) : Promise.resolve({ ok: true, status: 200, json: async () => imported }));
        vi.stubGlobal('fetch', fetchMock);
        await prepareComparison();
        document.querySelector<HTMLButtonElement>('[data-deck-modules-compare]')!.click();
        await vi.waitFor(() => expect(document.querySelector<HTMLElement>('[data-deck-modules-comparison-message]')!.textContent).toBe('Configuration comparison failed.'));
    });

    it('initialize_ComparisonAfterMoveInvalidatesSnapshots_PromptsToReanalyseInsteadOfRenderingStaleTable', async () => {
        // CR-05: comparisonAnalyses snapshots must be invalidated by the same mutations that mark
        // the single-configuration panel stale, or Compare silently posts and renders outdated
        // numbers with no staleness signal of its own.
        let ids: string[] = [];
        const fetchMock = vi.fn().mockImplementation((url: string) => Promise.resolve(
            url === '/deck-modules/compare' ? { ok: false, status: 409, json: async () => ({ missingConfigurationIds: ids }) }
                : url === '/deck-modules/analyze' ? { ok: true, status: 200, json: async () => ({ analysisKey: 'analysis-key', analysis }) }
                    : { ok: true, status: 200, json: async () => imported }));
        vi.stubGlobal('fetch', fetchMock);
        deckModulesApi().initialize(); await importDraft(); addTwoAlternatives();
        await analyzeDeck();
        document.querySelectorAll<HTMLButtonElement>('[data-deck-modules-alternative]')[0].click();
        await analyzeDeck();
        const stored = JSON.parse(window.sessionStorage.getItem('deckflow.deck-modules.v1')!); ids = stored.alternatives.map((alternative: { id: string }) => alternative.id);
        document.querySelector<HTMLSelectElement>('[data-deck-modules-compare-reference]')!.value = ids[0]; const other = document.querySelector<HTMLSelectElement>('[data-deck-modules-compare-other]')!; other.value = ids[1]; other.dispatchEvent(new Event('change', { bubbles: true }));
        // Move a card -- this must invalidate every stored comparison snapshot, not just the
        // single-configuration analysis panel.
        document.querySelector<HTMLInputElement>('[data-deck-modules-entries="unassigned"] input')!.checked = true; document.querySelector<HTMLButtonElement>('[data-deck-modules-move="unassigned:core"]')!.click();
        document.querySelector<HTMLButtonElement>('[data-deck-modules-compare]')!.click();
        await vi.waitFor(() => expect(document.querySelector<HTMLElement>('[data-deck-modules-comparison-message]')!.textContent).toContain('first.'));
        expect(document.querySelectorAll('[data-deck-modules-comparison-body] tr')).toHaveLength(0);
    });

    it('initialize_ComparisonNotAnalysedColumn_MarksEveryMetricWhileOtherValuesRender', async () => {
        const fetchMock = vi.fn().mockImplementation((url: string) => Promise.resolve({ ok: true, status: 200, json: async () => url === '/deck-modules/compare' ? comparisonDelta({ isAnalyzed: false }) : imported })); vi.stubGlobal('fetch', fetchMock);
        await prepareComparison(); document.querySelector<HTMLButtonElement>('[data-deck-modules-compare]')!.click();
        await vi.waitFor(() => expect(document.querySelectorAll('[data-deck-modules-comparison-body] tr')).toHaveLength(5));
        document.querySelectorAll('[data-deck-modules-comparison-body] tr').forEach(row => { expect(row.querySelectorAll('td')[0].textContent).toBe('Not analysed'); expect(row.querySelectorAll('td')[1].textContent).not.toBe('Not analysed'); });
    });

    it('initialize_ComparisonCoreOnlyColumn_MarksHeaderAsIncomplete', async () => {
        const fetchMock = vi.fn().mockImplementation((url: string) => Promise.resolve({ ok: true, status: 200, json: async () => url === '/deck-modules/compare' ? comparisonDelta({}, { isCoreOnly: true }) : imported })); vi.stubGlobal('fetch', fetchMock);
        await prepareComparison(); document.querySelector<HTMLButtonElement>('[data-deck-modules-compare]')!.click();
        await vi.waitFor(() => expect(document.querySelectorAll('[data-deck-modules-comparison-head] th')).toHaveLength(3));
        expect(document.querySelectorAll('[data-deck-modules-comparison-head] th')[2].textContent).toBe('Plan B — Core-only analysis');
    });

    it('initialize_ComparisonColorRow_RendersSameCellCountAsMetricRows', async () => {
        // CR-01: ColorRows.Values must carry one value per analysis (reference included) so the
        // rendered row aligns 1:1 with the [Reference, ...Columns] header -- same td count as the
        // metric rows above it, not one short.
        const delta = { ...comparisonDelta(), colorRows: [{ color: 'U', displayColor: 'Blue', values: [{ configurationId: 'a', actualSources: 18, requiredSources: 20, actualSourcesDelta: null, isPresent: true }, { configurationId: 'b', actualSources: 20, requiredSources: 20, actualSourcesDelta: 2, isPresent: true }] }] };
        const fetchMock = vi.fn().mockImplementation((url: string) => Promise.resolve({ ok: true, status: 200, json: async () => url === '/deck-modules/compare' ? delta : imported })); vi.stubGlobal('fetch', fetchMock);
        await prepareComparison(); document.querySelector<HTMLButtonElement>('[data-deck-modules-compare]')!.click();
        await vi.waitFor(() => expect(document.querySelectorAll('[data-deck-modules-comparison-body] tr')).toHaveLength(6));
        const rows = document.querySelectorAll('[data-deck-modules-comparison-body] tr');
        const metricCellCount = rows[0].querySelectorAll('td').length;
        const colorRow = Array.from(rows).find(row => row.querySelector('th')?.textContent === 'Blue sources')!;
        expect(colorRow.querySelectorAll('td')).toHaveLength(metricCellCount);
    });
});
