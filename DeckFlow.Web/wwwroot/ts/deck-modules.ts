interface Window {
  DeckFlow?: {
    attachDfSelect?: () => void;
    refreshDfSelect?: (select: HTMLSelectElement) => void;
  };
}

(() => {
    const storageKey = 'deckflow.deck-modules.v1';
    const version = 1;
    type Entry = { name: string; quantity: number; board?: string };
    type Alternative = { id: string; name: string; profile: string; playPlan: string; mainboardEntries: Entry[]; manaSupportName: string; manaSupportEntries: Entry[] };
    // WR-16: mirrors the full ConfigurationAnalysisResult JSON contract (server-side in
    // ConfigurationAnalysisResult.cs). `analysisKey?: never` did not express "this member must not
    // exist" -- it declared an optional property of type never, so `{ analysisKey: undefined }`
    // still type-checked; the no-AnalysisKey-on-this-record invariant is already enforced
    // server-side (see the record's remarks and the advisory tests), so it is simply omitted here
    // rather than declared and forbidden.
    type ConfigurationAnalysisSnapshot = { manabaseHandoffKey?: string; configurationId?: string; configurationName?: string; analyzedCardCount?: number; landCount: number; targetLandCount: number; landDelta: number; health: string; rampSourceCount: number; hardToCastCount: number; isCoreOnly: boolean; attributedFindings: { displayColor: string; actualSources: number; requiredSources: number; deficit: number; drivingSpell: string; strength: 'None' | 'ModuleMembership' | 'NamedCard'; attributedCard?: string | null; attributedModule?: string | null; swapDirection?: 'added' | 'removed' | null }[]; unresolvedCardNames?: string[]; analysisNotice?: string | null; signals?: { bracketNumber: number; gameChangers: string[]; gameChangerCount: number; permanentFastManaGameChangerCount: number; gameChangerCategoryCounts?: Record<string, number>; massLandDenialCards: string[]; extraTurnCards: string[]; comboEvidenceStatus: 'Unavailable' | 'CheckedNone' | 'Found'; isProvisional: boolean; floorReasonCodes: string[]; rulesetId: string; rulesetEffectiveDate: string; interactionAttributionAvailable: boolean; interactionsByModule: { moduleName: string; interactionCount: number }[]; declared: { profile: string; playPlan: string; isDeclared: boolean; profileDisagreementNote: string | null } | null } | null };
    type Draft = { version: number; baselineToken: string; commandZone: Entry[]; baselineMainboardEntries: Entry[]; unassignedEntries: Entry[]; coreEntries: Entry[]; alternatives: Alternative[]; selectedAlternativeId: string; analysis?: ConfigurationAnalysisSnapshot; analysisKey?: string; analysisStale?: boolean; comparisonAnalyses?: Record<string, { analysis: ConfigurationAnalysisSnapshot; analysisKey: string }> };
    type ComparisonSide = { configurationId: string; analysisKey: string; analysis?: ConfigurationAnalysisSnapshot };
    type Panel = 'unassigned' | 'core' | 'strategy' | 'mana';
    type FeedbackZone = 'import' | 'configuration' | 'alternatives' | Panel | 'actions';
    let draft: Draft | null = null;
    let draftRevision = 0;
    let restartRevision = 0;
    let importing = false;
    type ImportSubmitRecord = { revision: number };
    const pendingImportSubmits: ImportSubmitRecord[] = [];
    const importSubmitRecords = new WeakMap<Event, ImportSubmitRecord>();
    const markDraftChanged = (): void => { draftRevision++; reportRetained = false; };
    let importNotice: string | undefined;
    let compilation: Record<string, unknown> | null = null;
    let editingAlternative = false;
    // Why (WR-08): analyze() is the expensive path -- the full manabase pipeline with
    // ClassifyPlanRoles: true, including Scryfall-backed lookups (CLAUDE.md records live
    // Cloudflare IP blocks from impatient double-clicks). These in-flight flags gate
    // Analyze/Compile/Compare so a double-click cannot fire concurrent requests, and late
    // responses cannot land out of order and overwrite a newer result.
    let analyzing = false;
    let compiling = false;
    let reportRetained = false;
    let comparing = false;
    // WR-11: re-initializing against the same page element previously double-registered every
    // listener and leaked a MutationObserver (observeHandoff() existed only because renderHandoff()
    // was never called from render()/renderAnalysis() directly). Aborting the previous controller before
    // registering a fresh set of listeners makes initialize() idempotent.
    let listenerController: AbortController | null = null;

    const root = () => document.querySelector<HTMLElement>('[data-deck-modules]');
    const query = <T extends Element>(selector: string) => root()?.querySelector<T>(selector) ?? null;
    const renderHandoff = () => { const analysis = draft?.analysis; const handoff = query<HTMLAnchorElement>('[data-deck-modules-manabase-handoff]'); const note = query<HTMLElement>('[data-deck-modules-handoff-note]'); if (!handoff || !note) return; const key = analysis?.manabaseHandoffKey; handoff.hidden = !key; handoff.href = key ? `/manabase?handoff=${encodeURIComponent(key)}` : '#'; note.textContent = `The handed-off result is available for a few minutes. It is not a saved or shareable link.${draft?.analysisStale ? ' It will show the earlier configuration.' : ''}`; };
    const total = (items: Entry[]) => items.reduce((sum, item) => sum + item.quantity, 0);
    const active = () => draft?.alternatives.find(item => item.id === draft?.selectedAlternativeId) ?? draft?.alternatives[0] ?? null;
    // Why (WR-15): the server models ManabaseMode as a first-class request field that participates
    // in the cache key, but the UI could only ever post 'Casual' -- a cEDH-declared configuration
    // was analysed against casual thresholds, quietly contradicting the declared-profile disclosure
    // rendered right next to the numbers. Bracket4HighPower maps to Focused (ManabaseMode.cs
    // documents it as the mid-power profile between Casual and Cedh).
    const manabaseModeForProfile = (profile: string | undefined): 'Casual' | 'Focused' | 'Cedh' => profile === 'Cedh' ? 'Cedh' : profile === 'Bracket4HighPower' ? 'Focused' : 'Casual';
    const feedbackLine = (zone: FeedbackZone, line: 'live' | 'error') =>
        `[data-deck-modules-feedback="${zone}"] [data-deck-modules-${line}]`;
    const clearZone = (zone: FeedbackZone) => {
        setTextIfChanged(feedbackLine(zone, 'live'), '');
        setTextIfChanged(feedbackLine(zone, 'error'), '');
    };
    const announce = (text: string, zone: FeedbackZone) => {
        setTextIfChanged(feedbackLine(zone, 'error'), '');
        setTextIfChanged(feedbackLine(zone, 'live'), text);
    };
    const error = (text: string, zone: FeedbackZone) => {
        setTextIfChanged(feedbackLine(zone, 'live'), '');
        setTextIfChanged(feedbackLine(zone, 'error'), text);
    };
    const save = () => { try { if (draft) sessionStorage.setItem(storageKey, JSON.stringify(draft)); } catch { /* Browser storage is optional. */ } };
    const clear = () => { try { sessionStorage.removeItem(storageKey); } catch { /* Browser storage is optional. */ } };
    const restore = () => {
        try {
            const raw = sessionStorage.getItem(storageKey);
            if (!raw) return;
            const stored = JSON.parse(raw) as Draft;
            if (stored.version !== version) return;

            const usesLegacySignals = (analysis?: ConfigurationAnalysisSnapshot) => analysis?.signals && !analysis.signals.rulesetId;
            if (usesLegacySignals(stored.analysis)) {
                delete stored.analysis;
                delete stored.analysisKey;
                delete stored.analysisStale;
            }
            const comparisons = stored.comparisonAnalyses;
            if (comparisons) {
                for (const [id, snapshot] of Object.entries(comparisons)) {
                    if (usesLegacySignals(snapshot.analysis)) delete comparisons[id];
                }
            }
            draft = stored;
        } catch { /* Invalid session drafts are ignored. */ }
    };
    const panelEntries = (panel: Panel): Entry[] => {
        const alternative = active();
        if (!draft || (panel === 'strategy' || panel === 'mana') && !alternative) return [];
        return panel === 'unassigned' ? draft.unassignedEntries : panel === 'core' ? draft.coreEntries : panel === 'strategy' ? alternative!.mainboardEntries : alternative!.manaSupportEntries;
    };
    const panelTitle = (panel: Panel) => panel === 'unassigned' ? 'Unassigned' : panel === 'core' ? 'Core' : panel === 'strategy' ? 'Strategy' : 'Mana Support';
    const addText = (parent: Element, tag: string, text: string) => { const element = document.createElement(tag); element.textContent = text; parent.append(element); return element; };
    const comparisonElements = () => {
        const panel = query<HTMLElement>('[data-deck-modules-comparison]');
        return {
            panel,
            reference: panel?.querySelector<HTMLSelectElement>('[data-deck-modules-compare-reference]') ?? null,
            other: panel?.querySelector<HTMLSelectElement>('[data-deck-modules-compare-other]') ?? null,
            button: panel?.querySelector<HTMLButtonElement>('[data-deck-modules-compare]') ?? null,
            message: panel?.querySelector<HTMLElement>('[data-deck-modules-comparison-message]') ?? null,
            head: panel?.querySelector<HTMLTableSectionElement>('[data-deck-modules-comparison-head]') ?? null,
            body: panel?.querySelector<HTMLTableSectionElement>('[data-deck-modules-comparison-body]') ?? null,
        };
    };
    const comparisonText = (value: unknown) => value === null || value === undefined ? 'Not analysed' : String(value);
    const comparisonDelta = (value: unknown) => value === 0 ? 'No change' : comparisonText(value);

    const swapBoardOf = (entry: Entry) => {
        const board = entry.board?.toLowerCase();
        return board === 'sideboard' || board === 'maybeboard' ? board : undefined;
    };
    const isSwapOrigin = (entry: Entry) => swapBoardOf(entry) !== undefined;
    const originLabel = (entry: Entry) => {
        switch (swapBoardOf(entry)) {
            case 'sideboard': return 'Sideboard';
            case 'maybeboard': return 'Maybeboard';
            default: return '';
        }
    };
    const panelRowCheckboxes = (panel: Panel) =>
        Array.from(root()?.querySelectorAll<HTMLInputElement>(`[data-deck-modules-select^="${panel}:"]`) ?? []);
    const isShown = (input: HTMLInputElement) => input.closest('tr[hidden]') === null;
    const renderPanelSelection = (panel: Panel, shown: number, shownChecked: number, checked: number) => {
        const header = query<HTMLInputElement>(`[data-deck-modules-select-all="${panel}"]`);
        if (header) {
            header.checked = shown > 0 && shownChecked === shown;
            header.indeterminate = shownChecked > 0 && shownChecked < shown;
        }
        const count = query<HTMLElement>(`[data-deck-modules-selected-count="${panel}"]`);
        if (count) count.textContent = `${checked} selected`;
    };
    const syncPanelSelection = (panel: Panel) => {
        const inputs = panelRowCheckboxes(panel);
        const shown = inputs.filter(isShown);
        renderPanelSelection(panel, shown.length, shown.filter(input => input.checked).length,
            inputs.filter(input => input.checked).length);
    };
    const handlePanelSelectionChange = (target: HTMLInputElement) => {
        const headerPanel = target.dataset.deckModulesSelectAll as Panel | undefined;
        if (headerPanel) {
            panelRowCheckboxes(headerPanel).filter(isShown).forEach(input => { input.checked = target.checked; });
            syncPanelSelection(headerPanel);
            return;
        }

        const rowPanel = target.dataset.deckModulesSelect?.split(':')[0] as Panel | undefined;
        if (rowPanel) syncPanelSelection(rowPanel);
    };
    const renderRows = (panel: Panel) => {
        const body = query<HTMLTableSectionElement>(`[data-deck-modules-entries="${panel}"]`);
        if (!body) return;
        const selected = new Set<string>();
        const occurrences = new Map<string, number>();
        body.querySelectorAll<HTMLInputElement>('[data-deck-modules-select]').forEach(input => {
            const name = input.getAttribute('aria-label')?.slice(7);
            const occurrence = occurrences.get(name ?? '') ?? 0;
            if (input.checked) selected.add(`${name ?? ''}:${occurrence}`);
            if (name !== undefined) occurrences.set(name, occurrence + 1);
        });
        body.replaceChildren();
        const filter = query<HTMLInputElement>(`[data-deck-modules-filter="${panel}"]`)?.value.toLocaleLowerCase() ?? '';
        occurrences.clear();
        let shown = 0;
        let shownChecked = 0;
        let checked = 0;
        panelEntries(panel).forEach((entry, index) => {
            const occurrence = occurrences.get(entry.name) ?? 0; occurrences.set(entry.name, occurrence + 1);
            const row = document.createElement('tr'); if (filter && !entry.name.toLocaleLowerCase().includes(filter)) row.setAttribute('hidden', 'hidden');
            const select = document.createElement('input'); select.type = 'checkbox'; select.setAttribute('data-deck-modules-select', `${panel}:${index}`); select.setAttribute('aria-label', `Select ${entry.name}`); select.checked = selected.has(`${entry.name}:${occurrence}`);
            const selectCell = document.createElement('td'); selectCell.append(select); row.append(selectCell);
            addText(row, 'td', entry.quantity.toString());
            const cardCell = addText(row, 'td', entry.name);
            const origin = originLabel(entry);
            if (origin) addText(cardCell, 'span', origin).className = 'deck-modules__origin';
            body.append(row);
            if (select.checked) checked++;
            if (isShown(select)) {
                shown++;
                if (select.checked) shownChecked++;
            }
        });
        renderPanelSelection(panel, shown, shownChecked, checked);
    };
    const assignedEntries = (draft: Draft): Entry[][] => {
        const groups = [draft.coreEntries];
        for (const alternative of draft.alternatives) {
            groups.push(alternative.mainboardEntries, alternative.manaSupportEntries);
        }
        return groups;
    };
    const swapOriginQuantity = (draft: Draft) =>
        assignedEntries(draft).reduce((sum, entries) => sum + total(entries.filter(isSwapOrigin)),
            total(draft.unassignedEntries.filter(isSwapOrigin)));
    const renderPanels = () => {
        const activeName = query<HTMLElement>('[data-deck-modules-active-name]'); if (activeName) activeName.textContent = active()?.name ?? '';
        (['unassigned', 'core', 'strategy', 'mana'] as Panel[]).forEach(panel => {
            const count = query<HTMLElement>(`[data-deck-modules-count="${panel}"]`); if (count) count.textContent = total(panelEntries(panel)).toString(); renderRows(panel);
        });
        const reconciliation = query<HTMLElement>('[data-deck-modules-reconciliation]');
        if (reconciliation && draft) reconciliation.textContent = `${total(draft.unassignedEntries) + total(draft.coreEntries) + total(panelEntries('strategy')) + total(panelEntries('mana'))} of ${total(draft.baselineMainboardEntries) + swapOriginQuantity(draft)} baseline cards assigned or unassigned.`;
    };
    const chipMetaText = (strategy: number, configurationTotal: number) => {
        const label = `Strategy ${strategy} · Total ${configurationTotal} of 100`;
        if (configurationTotal < 100) return `${label} — ${100 - configurationTotal} short`;
        if (configurationTotal > 100) return `${label} — ${configurationTotal - 100} over`;
        return label;
    };
    const renderAlternatives = () => {
        const holder = query<HTMLElement>('[data-deck-modules-alternatives]');
        if (!holder) return;
        holder.replaceChildren();
        if (!draft) return;
        const selected = active();
        const sharedTotal = total(draft.commandZone) + total(draft.coreEntries);
        draft.alternatives.forEach(alternative => {
            const button = document.createElement('button');
            button.type = 'button';
            button.setAttribute('data-deck-modules-alternative', alternative.id);
            button.setAttribute('aria-pressed', String(alternative.id === selected?.id));

            const name = document.createElement('span');
            name.className = 'deck-modules__chip-name';
            name.textContent = alternative.name;

            const strategy = total(alternative.mainboardEntries);
            const configurationTotal = sharedTotal + strategy + total(alternative.manaSupportEntries);
            const meta = document.createElement('span');
            meta.className = 'deck-modules__chip-meta';
            meta.classList.toggle('deck-modules__chip-meta--off', configurationTotal !== 100);
            meta.textContent = chipMetaText(strategy, configurationTotal);

            button.append(name, meta);
            holder.append(button);
        });
    };
    const balanced = () => { const alternative = active(); return !!draft && !!alternative && draft.alternatives.length >= 2 && draft.alternatives.every(item => total(item.mainboardEntries) === total(alternative.mainboardEntries)); };
    const setTextIfChanged = (selector: string, value: string) => { const element = query<HTMLElement>(selector); if (element && element.textContent !== value) element.textContent = value; };
    const nextStep = () => {
        if (!draft) return 'Start by importing a baseline deck below.';
        if (draft.alternatives.length === 0) return 'Baseline imported. Name your first strategy alternative — you need 2 to 4.';
        if (draft.alternatives.length === 1) return '1 of 2 alternatives. Add one more before you can compile.';
        const current = active(); const different = draft.alternatives.find(item => total(item.mainboardEntries) !== total(current?.mainboardEntries ?? []));
        if (current && different) return `${different.name} has ${total(different.mainboardEntries)} strategy cards; ${current.name} has ${total(current.mainboardEntries)}. Match them to enable Compile.`;
        if (!compilation) {
            const unassigned = total(draft.unassignedEntries);
            const leftover = unassigned > 0
                ? `${unassigned} ${unassigned === 1 ? 'card' : 'cards'} left in Unassigned will be left out of every configuration. `
                : '';
            return `Ready. ${leftover}Compile modules for the 100-card list and the IN/OUT/RESET checklist.`;
        }
        return 'Compiled. Optional: Analyze mana base, or compare two configurations.';
    };
    const blockedReason = (action: 'compile' | 'analyze' | 'export' | 'copy', okay: boolean, balanceMessage: string) => {
        const actionLabel = { compile: 'compiling', analyze: 'analyzing', export: 'downloading compiled text', copy: 'copying compiled text' }[action];
        if (!okay) {
            if (!balanceMessage) return draft ? `Add at least two alternatives before ${actionLabel}.` : `Import a deck before ${actionLabel}.`;
            return balanceMessage === 'Add at least two alternatives.' ? `${balanceMessage} before ${actionLabel}.` : `${balanceMessage}. Balance alternatives before ${actionLabel}.`;
        }
        if (action === 'compile') return compiling ? 'Compilation is running.' : '';
        if (action === 'analyze') return analyzing ? 'Analysis is running.' : '';
        if (action === 'export' && compilation?.isStructurallyValid === false) return 'Resolve the compilation diagnostics before downloading compiled text.';
        return compilation ? '' : 'Compile first — there is nothing to download yet.';
    };
    const noAlternativeMessage = 'Add a strategy alternative before moving cards to Strategy or Mana Support.';
    const setAriaDisabled = (button: HTMLButtonElement, disabled: boolean, reasonId?: string | null) => {
        button.setAttribute('aria-disabled', String(disabled));
        if (!disabled || reasonId === null) button.removeAttribute('aria-describedby');
        else if (reasonId !== undefined) button.setAttribute('aria-describedby', reasonId);
    };
    const renderAlternativeMoves = () => {
        const unavailable = Boolean(draft && !active());
        root()?.querySelectorAll<HTMLElement>('[data-deck-modules-no-alternative-hint]').forEach(hint => {
            hint.hidden = !unavailable;
            hint.parentElement?.querySelectorAll<HTMLButtonElement>(
                '[data-deck-modules-move$=":strategy"], [data-deck-modules-move$=":mana"]',
            ).forEach(button => setAriaDisabled(button, unavailable, hint.id));
        });
    };
    const renderBalance = () => {
        const status = query<HTMLElement>('[data-deck-modules-balance]'); const okay = balanced(); const current = active();
        const report = query<HTMLElement>('.deck-modules__report, [data-deck-modules-report]');
        if (report) {
            const hidden = compilation === null && !(compiling && reportRetained);
            if (report.hidden !== hidden) report.hidden = hidden;
            if (compiling && report.getAttribute('aria-busy') !== 'true') report.setAttribute('aria-busy', 'true');
            else if (!compiling && report.hasAttribute('aria-busy')) report.removeAttribute('aria-busy');
        }
        const balanceMessage = okay ? 'Alternatives are balanced.' : draft && current ? draft.alternatives.filter(item => total(item.mainboardEntries) !== total(current.mainboardEntries)).map(item => `${item.name}: unbalanced — ${total(item.mainboardEntries)} cards, expected ${total(current.mainboardEntries)}`).join('; ') || 'Add at least two alternatives.' : '';
        if (status) status.textContent = balanceMessage;
        const actions: Array<{ action: 'compile' | 'analyze' | 'export' | 'copy'; disabled: boolean }> = [
            { action: 'compile', disabled: !okay || compiling },
            { action: 'analyze', disabled: !okay || analyzing },
            { action: 'export', disabled: !okay || !compilation || compilation.isStructurallyValid === false },
            { action: 'copy', disabled: !okay || !compilation },
        ];
        let summaryReason = '';
        actions.forEach(({ action, disabled }) => {
            const button = query<HTMLButtonElement>(`[data-deck-modules-${action}]`); const reason = blockedReason(action, okay, balanceMessage); const description = query<HTMLElement>(`[data-deck-modules-blocked="${action}"]`);
            if (!summaryReason && disabled && reason) summaryReason = reason;
            if (button) {
                if (action === 'compile') {
                    const idleLabel = button.dataset.deckModulesCompileLabel ??= button.textContent ?? '';
                    const label = compiling ? 'Compiling…' : idleLabel;
                    if (button.textContent !== label) {
                        if (compiling) {
                            const progress = document.createElement('span');
                            progress.className = 'cutlab-busy-spinner';
                            progress.setAttribute('aria-hidden', 'true');
                            button.replaceChildren(progress, document.createTextNode(label));
                        } else {
                            button.replaceChildren(document.createTextNode(label));
                        }
                    }
                }
                setAriaDisabled(button, disabled, reason && description ? description.id : null);
            }
            if (description) description.textContent = disabled ? reason : '';
        });
        setTextIfChanged('[data-deck-modules-blocked-summary]', summaryReason);
    };
    const hasEmptyCommandZone = () => draft?.commandZone.length === 0;
    const renderCommandZone = () => {
        const holder = query<HTMLElement>('[data-deck-modules-command-zone]');
        if (!holder) return;
        holder.replaceChildren();
        if (hasEmptyCommandZone()) {
            addText(holder, 'p', 'No commander detected.');
        }
        draft?.commandZone.forEach(entry => addText(holder, 'p', `${entry.quantity} ${entry.name}`));
    };

    const renderBanner = (container: HTMLElement, role: 'status' | 'alert', message: string | undefined) => {
        const existing = container.querySelector<HTMLDivElement>(`div.warning-banner[role="${role}"]`);
        if (!message) {
            existing?.remove();
            return;
        }

        if (existing) {
            if (existing.textContent !== message) existing.textContent = message;
            return;
        }

        const banner = document.createElement('div');
        banner.className = 'warning-banner';
        banner.setAttribute('role', role);
        banner.textContent = message;
        if (role === 'status') container.prepend(banner);
        else container.append(banner);
    };

    const emptyCommanderWarning = 'No commander was found in this import. When pasting, put your commander under a "Commander" line followed by a blank line; for a URL, set the commander on the deck at its source. Then import again.';
    const renderBanners = () => {
        const container = query<HTMLElement>('[data-deck-modules-banners]');
        if (!container) return;
        renderBanner(container, 'status', importNotice);
        renderBanner(container, 'alert', hasEmptyCommandZone() ? emptyCommanderWarning : '');
    };

    const alternativeLimit = 4;
    const alternativeLimitMessage = `You already have ${alternativeLimit} strategy alternatives, the maximum. Remove one to add another.`;

    const renderAlternativeControls = (alternative: Alternative | null) => {
        const tools = query<HTMLElement>('[data-deck-modules-selected-tools]');
        const add = query<HTMLButtonElement>('[data-deck-modules-add-alternative]');
        const done = query<HTMLButtonElement>('[data-deck-modules-finish-edit]');
        const hint = query<HTMLElement>('[data-deck-modules-limit-hint]');
        const editing = editingAlternative && alternative !== null;
        const atLimit = (draft?.alternatives.length ?? 0) >= alternativeLimit;

        if (tools) tools.hidden = !alternative;
        setTextIfChanged('[data-deck-modules-selected-name]', alternative?.name ?? '');
        setTextIfChanged('[data-deck-modules-configuration-heading]',
            editing ? `Editing: ${alternative.name}` : 'Baseline strategy configuration');
        if (done) done.hidden = !editing;
        if (hint) hint.hidden = !atLimit;
        if (add) {
            add.hidden = editing;
            setAriaDisabled(add, atLimit, hint?.id || undefined);
        }
    };

    const render = () => { renderBanners(); const page = root(); if (page) { if (!draft) page.setAttribute('data-deck-modules-stage', 'empty'); else page.removeAttribute('data-deck-modules-stage'); } setTextIfChanged('[data-deck-modules-next]', nextStep()); const alternative = active(); const summaryProfile = query<HTMLElement>('[data-deck-modules-summary-profile]'); if (summaryProfile) {
        // Why (WR-13): alternative.profile round-trips through sessionStorage and is restored
        // without validation. Building a dynamic attribute selector from it (`option[value="${...}"]`)
        // let a value containing `"` or `]` throw a querySelector SyntaxError, aborting the rest of
        // render() -- panels, balance state, analysis, and the comparison picker all stopped
        // updating with no error surfaced. Look the label up by value comparison instead.
        const profile = query<HTMLSelectElement>('[data-deck-modules-profile]');
        const option = [...(profile?.options ?? [])].find(item => item.value === alternative?.profile);
        summaryProfile.textContent = alternative ? option?.textContent ?? alternative.profile : 'Not selected';
    } const summaryPlan = query<HTMLElement>('[data-deck-modules-summary-plan]'); if (summaryPlan) summaryPlan.textContent = alternative?.playPlan ?? 'Not entered'; if (editingAlternative && alternative) { const name = query<HTMLInputElement>('[data-deck-modules-name]'); if (name) name.value = alternative.name; const profile = query<HTMLSelectElement>('[data-deck-modules-profile]'); if (profile && profile.value !== alternative.profile) {
        profile.value = alternative.profile;
        window.DeckFlow?.refreshDfSelect?.(profile);
    } const plan = query<HTMLTextAreaElement>('[data-deck-modules-plan]'); if (plan) plan.value = alternative.playPlan; } renderCommandZone(); renderAlternatives(); renderAlternativeControls(alternative); renderPanels(); renderAlternativeMoves(); renderBalance(); renderAnalysis(); renderComparisonPicker(); save(); };
    const selected = (panel: Panel) => Array.from(root()?.querySelectorAll<HTMLInputElement>(`[data-deck-modules-select^="${panel}:"]:checked`) ?? []).map(input => Number(input.dataset.deckModulesSelect?.split(':')[1])).sort((a, b) => b - a);
    // Why (CR-05): a comparison snapshot recorded by analyze() describes the alternative as it
    // stood at that moment. Any draft mutation that can change an alternative's numbers --
    // moving cards, adding an alternative, or editing name/profile/plan -- must drop every
    // stored snapshot, not just mark the single-configuration panel stale, or compare() would
    // silently post and render outdated numbers with no staleness signal of its own.
    const invalidateAnalyses = () => {
        if (!draft) return;
        if (draft.analysis) draft.analysisStale = true;
        draft.comparisonAnalyses = {};
    };
    const move = (from: Panel, to: Panel) => {
        if ((to === 'strategy' || to === 'mana') && !active()) {
            error(noAlternativeMessage, from);
            return;
        }
        clearZone(from);
        if (!draft || from === to) return; compilation = null; invalidateAnalyses(); const source = panelEntries(from); const destination = panelEntries(to); const picks = selected(from); if (!picks.length) { announce(`Select cards in ${panelTitle(from)} first.`, from); return; }
        const previousCount = destination.length;
        picks.forEach(index => { const [entry] = source.splice(index, 1); if (entry) destination.push(entry); });
        // A remaining row with the same card name must not inherit a moved row's check.
        panelRowCheckboxes(from).forEach(input => { input.checked = false; });
        if (destination.length > previousCount) markDraftChanged();
        render();
        const destinationFilter = query<HTMLInputElement>(`[data-deck-modules-filter="${to}"]`);
        if (window.matchMedia?.('(max-width: 760px)')?.matches) {
            destinationFilter?.focus({ preventScroll: true });
        } else {
            destinationFilter?.focus();
        }
        announce(`Moved ${picks.length} card entries from ${panelTitle(from)} to ${panelTitle(to)}.`, from);
    };
    // WR-09: the single fetch-options primitive shared by request() and compare()'s local post(),
    // so the header/body construction cannot drift between the two call sites.
    const postJson = (url: string, body: unknown) => fetch(url, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) });
    const request = async (url: string, body: unknown) => { const response = await postJson(url, body); if (!response.ok) { const detail = await response.json().catch(() => ({})) as { message?: string }; throw new Error(detail.message ?? 'Deck Modules request failed.'); } return response; };
    const configurationPayload = (draft: Draft) => ({
        baselineToken: draft.baselineToken,
        commandZone: draft.commandZone,
        baselineMainboardEntries: draft.baselineMainboardEntries,
        coreEntries: draft.coreEntries,
        alternatives: draft.alternatives,
        selectedAlternativeId: draft.selectedAlternativeId,
    });
    const compile = async () => {
        clearZone('actions');
        if (!draft || !balanced() || compiling) return;
        const startRevision = draftRevision;
        const isCurrent = () => startRevision === draftRevision;
        compiling = true;
        reportRetained = compilation !== null;
        // Discard the compilation so Export and Copy cannot use the report being replaced.
        compilation = null;
        renderBalance();
        try {
            const response = await request('/deck-modules/compile', configurationPayload(draft));
            const report = await response.json() as Record<string, unknown>;
            if (!isCurrent()) return;
            compilation = report;
            const summary = renderReport(report);
            announce(announceDiagnostics(summary), 'actions');
        } catch (exception) {
            if (!isCurrent()) return;
            const message = exception instanceof Error ? exception.message : 'Deck Modules compilation failed.';
            error(message.includes('expired') && !message.toLowerCase().includes('import') ? `${message} Import again to continue.` : message, 'actions');
        } finally {
            compiling = false;
            reportRetained = false;
            renderBalance();
        }
    };
    const renderList = (selector: string, entries: unknown) => { const list = query<HTMLElement>(selector); if (!list) return; list.replaceChildren(); (Array.isArray(entries) ? entries : []).forEach(entry => { const item = entry as Entry; addText(list, 'li', `${item.quantity} ${item.name}`); }); };
    const inlineDiagnosticLimit = 10;
    const legalityNotCheckedSentence = 'Legality was not checked: card lookup is turned off. This is not a finding about your deck.';
    const verifiedLegalSentence = 'Checked with Scryfall card data: no banned or not legal cards, no card over its Commander copy limit, and no card outside the command zone color identity.';
    const plural = (n: number, word: string) => n === 1 ? word : word + 's';
    const unverifiableSentence = (identifiers: string[], limit = inlineDiagnosticLimit) => {
        const n = identifiers.length;
        const noun = plural(n, 'card');
        const shown = identifiers.slice(0, limit).join('; ');
        const rest = n - limit;
        const more = rest > 0 ? `; and ${rest} more` : '';
        return `Legality could not be verified for ${n} ${noun} (this is not a finding about your deck): ${shown}${more}.`;
    };
    const diagnosticIdentifiers = (item: { affectedIdentifiers?: unknown }) => Array.isArray(item.affectedIdentifiers) && item.affectedIdentifiers.every(identifier => typeof identifier === 'string') ? item.affectedIdentifiers as string[] : [];
    type DiagnosticTier = 'finding' | 'notice';
    type DiagnosticRule = { tier: DiagnosticTier; render: (identifiers: string[], labelFor: (id: string) => string) => string };
    const diagnosticRules = new Map<string, DiagnosticRule>([
        ['MissingSelection', { tier: 'finding', render: () => 'Select a strategy before compiling.' }],
        ['UnknownStrategy', { tier: 'finding', render: () => 'The selected strategy is not part of this configuration. Select a strategy, then compile again.' }],
        ['InvalidQuantity', { tier: 'finding', render: identifiers => `Quantity must be greater than zero: ${identifiers.join('; ')}.` }],
        ['EmptyCommandZone', { tier: 'finding', render: () => 'The imported command zone is empty.' }],
        ['MissingLinkedManaSupport', { tier: 'finding', render: (identifiers, labelFor) => `Missing linked Mana Support for: ${identifiers.map(labelFor).join('; ')}.` }],
        ['StrategyCount', { tier: 'finding', render: (identifiers, labelFor) => `A project needs between two and four strategy modules; found ${identifiers.length}: ${identifiers.map(labelFor).join('; ')}.` }],
        ['UnequalStrategySize', { tier: 'finding', render: (identifiers, labelFor) => `Strategy modules hold unequal card counts: ${identifiers.map(labelFor).join('; ')}.` }],
        ['Overlap', { tier: 'finding', render: identifiers => `Card assigned to more than one source: ${identifiers.join('; ')}.` }],
        ['CommandZoneMutation', { tier: 'finding', render: identifiers => `Configurable entries cannot occupy the command zone: ${identifiers.join('; ')}.` }],
        ['TotalCardCount', { tier: 'finding', render: identifiers => `Compiled deck has ${identifiers[0]} cards; a Commander deck needs exactly 100.` }],
        ['BannedCard', { tier: 'finding', render: identifiers => `Banned or not legal in Commander: ${identifiers.join('; ')}.` }],
        ['Singleton', { tier: 'finding', render: identifiers => `More copies than Commander allows: ${identifiers.join('; ')}.` }],
        ['ColorIdentity', { tier: 'finding', render: identifiers => `Outside the command zone color identity: ${identifiers.join('; ')}.` }],
        ['UnverifiableCardFacts', { tier: 'notice', render: identifiers => unverifiableSentence(identifiers) }],
        ['ColorIdentityUnchecked', { tier: 'notice', render: identifiers => `Color identity was not checked because the commander could not be verified: ${identifiers.join('; ')}.` }],
    ]);
    const lookupDependentRules = new Set([...diagnosticRules].filter(([, rule]) => rule.tier === 'notice').map(([key]) => key));
    const diagnosticRuleFor = (item: unknown): DiagnosticRule | undefined => {
        const rule = item && typeof item === 'object' ? (item as { rule?: unknown }).rule : undefined;
        return typeof rule === 'string' ? diagnosticRules.get(rule) : undefined;
    };
    const diagnosticTier = (item: unknown): DiagnosticTier => diagnosticRuleFor(item)?.tier ?? 'finding';
    const visibleDiagnostics = (report: Record<string, unknown>): unknown[] => {
        const items: unknown[] = Array.isArray(report.diagnostics) ? report.diagnostics : [];
        return items.filter(item => !(report.legalityLookupDisabled === true && item && typeof item === 'object' && lookupDependentRules.has((item as { rule: string }).rule)));
    };
    // Keep the rendered all-clear and its announcement on the same condition.
    const verifiedLegalShown = (report: Record<string, unknown>): boolean =>
        report.legalityLookupDisabled !== true && Array.isArray(report.diagnostics) && report.diagnostics.length === 0 && report.isVerifiedLegal === true;
    const partitionDiagnostics = (report: Record<string, unknown>) => {
        const findings: unknown[] = [];
        const notices: unknown[] = [];
        for (const item of visibleDiagnostics(report)) {
            (diagnosticTier(item) === 'finding' ? findings : notices).push(item);
        }
        return { findings, notices, verified: verifiedLegalShown(report), lookupDisabled: report.legalityLookupDisabled === true };
    };
    const announceDiagnostics = (summary: ReturnType<typeof partitionDiagnostics>): string => {
        const { findings: { length: findings }, notices: { length: notices }, verified, lookupDisabled } = summary;
        const findingText = (count: number) => `${count} ${plural(count, 'legality finding')}`;
        const noticeText = (count: number) => `${count} ${plural(count, 'notice')}`;
        if (lookupDisabled) return `Compiled.${findings ? ` ${findingText(findings)}.` : ''} Legality was not checked.`;
        if (findings === 0 && notices === 0) return verified ? 'Compiled. No legality findings.' : 'Compiled.';
        return `Compiled. ${findings ? findingText(findings) : 'No legality findings'}${notices ? `, ${noticeText(notices)}` : ''}.`;
    };
    const legalityAnnouncement = (value: unknown): string =>
        announceDiagnostics(partitionDiagnostics(value && typeof value === 'object' ? value as Record<string, unknown> : {}));
    const strategyLabel = (id: string): string => {
        const direct = draft?.alternatives.find(alternative => alternative.id === id)?.name.trim();
        if (direct) return direct;
        if (id.endsWith(':mana-support')) {
            const strategyId = id.slice(0, -':mana-support'.length);
            const linked = draft?.alternatives.find(alternative => alternative.id === strategyId)?.name.trim();
            if (linked) return linked;
        }
        return 'Unnamed strategy';
    };
    const genericDiagnosticSentence = (identifiers: string[]): string => {
        const cards = identifiers.length ? `: ${identifiers.join('; ')}` : '';
        return `This configuration has a problem that needs attention${cards}. Review your strategies and compile again.`;
    };
    const renderDiagnostic = (item: unknown, identifiers: string[], labelFor: (id: string) => string) => {
        const rule = diagnosticRuleFor(item);
        return rule ? rule.render(identifiers, labelFor) : genericDiagnosticSentence(identifiers);
    };
    const appendDiagnostic = (parent: HTMLElement, item: unknown) => {
        const identifiers = item && typeof item === 'object' ? diagnosticIdentifiers(item as { affectedIdentifiers?: unknown }) : [];
        const li = addText(parent, 'li', renderDiagnostic(item, identifiers, strategyLabel));
        if (!item || typeof item !== 'object' || (item as { rule?: unknown }).rule !== 'UnverifiableCardFacts') return;
        const remaining = identifiers.slice(inlineDiagnosticLimit);
        if (!remaining.length) return;
        const details = document.createElement('details');
        addText(details, 'summary', `Show the other ${remaining.length} ${plural(remaining.length, 'card')}`);
        const list = document.createElement('ul');
        list.tabIndex = 0;
        list.setAttribute('aria-label', 'Other cards that could not be verified');
        remaining.forEach(name => addText(list, 'li', name));
        details.append(list);
        li.append(details);
    };
    const renderDiagnostics = (report: Record<string, unknown>) => {
        const summary = partitionDiagnostics(report);
        const { lookupDisabled } = summary;
        const diagnostics = query<HTMLElement>('[data-deck-modules-diagnostics]');
        if (diagnostics) {
            diagnostics.replaceChildren();
            for (const { tier, key, title } of [
                { tier: 'finding', key: 'findings', title: 'Findings' },
                { tier: 'notice', key: 'notices', title: 'Notices' },
            ] as const) {
                const grouped = summary[key];
                const notChecked = tier === 'notice' && lookupDisabled;
                if (!grouped.length && !notChecked) continue;
                const group = document.createElement('div');
                group.className = `deck-modules__diagnostic-group deck-modules__diagnostic-group--${tier}`;
                group.setAttribute('data-deck-modules-diagnostic-group', key);
                addText(group, 'h3', title);
                const list = document.createElement('ul');
                grouped.forEach(item => appendDiagnostic(list, item));
                if (notChecked) addText(list, 'li', legalityNotCheckedSentence);
                group.append(list);
                diagnostics.append(group);
            }
        }
        const verified = query<HTMLElement>('[data-deck-modules-verified]');
        if (verified) {
            const show = summary.verified;
            verified.hidden = !show;
            if (show) {
                const strong = document.createElement('strong');
                strong.textContent = 'No legality findings.';
                verified.replaceChildren(strong, document.createTextNode(' ' + verifiedLegalSentence));
            } else {
                verified.replaceChildren();
            }
        }
        return summary;
    };
    const renderReport = (report: Record<string, unknown>) => { const set = (selector: string, value: unknown) => { const target = query<HTMLElement>(selector); if (target) target.textContent = String(value ?? ''); }; set('[data-deck-modules-report-total]', report.totalCardCount); set('[data-deck-modules-report-strategy]', report.selectedStrategyName); set('[data-deck-modules-report-mana]', report.selectedManaSupportModuleName); renderList('[data-deck-modules-compiled]', report.entries); const summary = renderDiagnostics(report); const swap = report.swapPlan as Record<string, unknown> | undefined; renderList('[data-deck-modules-swap="add"]', swap?.toAdd); renderList('[data-deck-modules-swap="remove"]', swap?.toRemove); renderList('[data-deck-modules-swap="reset"]', swap?.toReset); return summary; };
    const seedDraft = (baseline: Pick<Draft, 'baselineToken' | 'commandZone' | 'baselineMainboardEntries'>, swapPoolEntries: Entry[] = []): Draft => ({
        ...baseline,
        version,
        unassignedEntries: [...baseline.baselineMainboardEntries, ...swapPoolEntries],
        coreEntries: [],
        alternatives: [],
        selectedAlternativeId: '',
    });
    const importSummary = (baselineMainboardEntries: Entry[], swapPoolEntries?: Entry[]) => {
        const next = 'Add two alternatives to begin assignment.';
        const original = `Baseline imported. ${next}`;
        if (!Array.isArray(swapPoolEntries)) return original;

        const boardCounts = [
            ['mainboard', total(baselineMainboardEntries)],
            ['maybeboard', total(swapPoolEntries.filter(entry => swapBoardOf(entry) === 'maybeboard'))],
            ['sideboard', total(swapPoolEntries.filter(entry => swapBoardOf(entry) === 'sideboard'))],
        ] as const;
        const nonzero = boardCounts.filter(([, count]) => count !== 0);
        if (nonzero.length === 0) return original;

        const counts = nonzero.map(([board, count]) => `${count} ${board}`);
        const summary = [counts.slice(0, -1).join(', '), counts[counts.length - 1]].filter(Boolean).join(' and ');
        const noun = nonzero.length === 1 && nonzero[0][1] === 1 ? 'card' : 'cards';
        return `Baseline imported: ${summary} ${noun}. ${next}`;
    };
    const importFormSelector = '[data-deck-modules-import-form]';
    const readImportInput = (form: HTMLFormElement) => {
        const selectedSource = form.querySelector<HTMLSelectElement>('select[name="DeckInputSource"]')?.value;
        const url = form.querySelector<HTMLInputElement>('input[name="DeckUrl"]')?.value.trim() ?? '';
        const pasteText = form.querySelector<HTMLTextAreaElement>('textarea[name="DeckText"]')?.value.trim() ?? '';
        if (pasteText && (selectedSource === 'PasteText' || !url)) return { activeSource: 'PasteText', pasteText };
        return url ? { activeSource: 'PublicUrl', url } : null;
    };
    const isDirty = () => Boolean(draft && (draft.alternatives.length || draft.coreEntries.length));
    const discardWarning = () => {
        const alternatives = draft?.alternatives ?? [];
        const assignedCards = draft ? assignedEntries(draft).reduce((sum, entries) => sum + total(entries), 0) : 0;
        const alternativeCount = alternatives.length;
        const alternativeLabel = alternativeCount === 1 ? 'alternative' : 'alternatives';
        const cardLabel = assignedCards === 1 ? 'card' : 'cards';
        return `${alternativeCount} ${alternativeLabel} and ${assignedCards} assigned ${cardLabel} will be discarded. This cannot be undone.`;
    };
    const confirmReimport = () => window.confirm(`Replace this draft with the new import? ${discardWarning()}`);
    const announceImportInProgress = () => announce('An import is already running.', 'import');
    const guardImportSubmit = (event: Event) => {
        const form = event.target;
        if (!(form instanceof HTMLFormElement) || !form.matches(importFormSelector)) return;

        if (form.dataset.extensionBridgeBypass === 'true') {
            const record = pendingImportSubmits.shift();
            if (record) importSubmitRecords.set(event, record);
            return;
        }

        if (importing || (isDirty() && readImportInput(form) && !confirmReimport())) {
            event.preventDefault();
            event.stopPropagation();
            if (importing) announceImportInProgress();
            return;
        }

        const record = { revision: draftRevision };
        pendingImportSubmits.push(record);
        importSubmitRecords.set(event, record);
    };
    const importDeck = async (form: HTMLFormElement, record?: ImportSubmitRecord) => {
        if (importing) {
            announceImportInProgress();
            return;
        }
        const input = readImportInput(form);
        if (!input) {
            error('Enter a deck URL or paste a decklist.', 'import');
            return;
        }
        if (record && record.revision < restartRevision) return;
        if (record?.revision !== draftRevision && isDirty() && !confirmReimport()) return;

        const submitButton = form.querySelector<HTMLButtonElement>('button[type="submit"]');
        const restoreSubmitFocus = document.activeElement === submitButton;
        importing = true;
        form.setAttribute('aria-busy', 'true');
        if (submitButton) submitButton.disabled = true;
        const startRevision = draftRevision;
        clearZone('import');
        try {
            const response = await request('/deck-modules/import', input);
            const imported = await response.json() as Omit<Draft, 'version' | 'unassignedEntries' | 'coreEntries' | 'alternatives' | 'selectedAlternativeId'> & { importNotice?: string; swapPoolEntries?: Entry[] };
            if (startRevision < restartRevision) return;
            if (startRevision !== draftRevision && isDirty() && !confirmReimport()) return;

            const { importNotice: notice, swapPoolEntries, ...baseline } = imported;
            compilation = null; editingAlternative = false;
            draft = seedDraft(baseline, swapPoolEntries);
            markDraftChanged();
            importNotice = notice;
            render();
            announce(importSummary(baseline.baselineMainboardEntries, swapPoolEntries), 'import');
        } catch (exception) {
            if (startRevision >= restartRevision) {
                error(exception instanceof Error ? exception.message : 'Deck import failed.', 'import');
            }
        } finally {
            importing = false;
            form.removeAttribute('aria-busy');
            if (submitButton) {
                submitButton.disabled = false;
                if (restoreSubmitFocus && document.activeElement === document.body) {
                    submitButton.focus({ preventScroll: true });
                }
            }
        }
    };
    const focusImportField = () => {
        const fields = query<HTMLFormElement>(importFormSelector)?.querySelectorAll<HTMLInputElement | HTMLTextAreaElement>('input, textarea');
        const visible = Array.from(fields ?? []).find(field => {
            const panel = field.closest('[data-sync-panel]');
            return panel && !panel.classList.contains('hidden');
        });
        visible?.focus();
    };
    const alternativeValidationError = (
        name: string,
        verb: 'adding' | 'saving',
        { profile, playPlan, currentId }: { profile?: string; playPlan?: string; currentId?: string },
    ) => {
        const fields: string[] = [];
        if (!name) fields.push('a strategy name');
        if (profile === '') fields.push('a declared profile');
        if (playPlan === '') fields.push('a one-sentence play plan');
        const lastField = fields.pop();
        if (lastField) {
            const missingFields = fields.length ? `${fields.join(', ')} and ${lastField}` : lastField;
            return `Enter ${missingFields} before ${verb} the alternative.`;
        }
        if (draft?.alternatives.some(alternative =>
            alternative.id !== currentId && alternative.name.trim().toLowerCase() === name.toLowerCase(),
        )) {
            return `An alternative named "${name}" already exists. Choose a different name.`;
        }
        return undefined;
    };
    const resetAlternativeEditor = () => {
        if (editingAlternative) setTextIfChanged(feedbackLine('alternatives', 'error'), '');
        editingAlternative = false;
        const name = query<HTMLInputElement>('[data-deck-modules-name]');
        const profile = query<HTMLSelectElement>('[data-deck-modules-profile]');
        const plan = query<HTMLTextAreaElement>('[data-deck-modules-plan]');
        if (name) name.value = '';
        if (profile) {
            profile.value = '';
            window.DeckFlow?.refreshDfSelect?.(profile);
        }
        if (plan) plan.value = '';
    };

    const finishAlternativeEdit = () => {
        resetAlternativeEditor();
        render();
        query<HTMLButtonElement>('[data-deck-modules-alternative][aria-pressed="true"]')?.focus();
    };

    const removeAlternative = () => {
        const alternative = active();
        if (!draft || !alternative) return;

        const returned = total(alternative.mainboardEntries) + total(alternative.manaSupportEntries);
        const cardLabel = returned === 1 ? 'card' : 'cards';
        const name = alternative.name;
        if (returned > 0 &&
            !window.confirm(`Remove "${name}"? Its ${returned} assigned ${cardLabel} return to Unassigned. This cannot be undone.`)) return;

        draft.unassignedEntries.push(...alternative.mainboardEntries, ...alternative.manaSupportEntries);
        draft.alternatives = draft.alternatives.filter(item => item.id !== alternative.id);
        draft.selectedAlternativeId = draft.alternatives[0]?.id ?? '';
        compilation = null;
        invalidateAnalyses();
        markDraftChanged();
        if (editingAlternative) resetAlternativeEditor();
        render();

        const returnedMessage = returned > 0 ? ` ${returned} ${cardLabel} returned to Unassigned.` : '';
        announce(`Removed "${name}".${returnedMessage}`, 'alternatives');
        const focusTarget = query<HTMLElement>('[data-deck-modules-alternative][aria-pressed="true"]')
            ?? query<HTMLInputElement>('[data-deck-modules-name]');
        focusTarget?.focus();
    };

    const addAlternative = () => {
        clearZone('configuration');
        if (!draft || editingAlternative) return;
        if (draft.alternatives.length >= alternativeLimit) {
            error(alternativeLimitMessage, 'configuration');
            return;
        }
        const nameInput = query<HTMLInputElement>('[data-deck-modules-name]');
        const profileInput = query<HTMLSelectElement>('[data-deck-modules-profile]');
        const planInput = query<HTMLTextAreaElement>('[data-deck-modules-plan]');
        const name = nameInput?.value.trim() ?? '';
        const profile = profileInput?.value ?? '';
        const playPlan = planInput?.value.trim() ?? '';
        const validationError = alternativeValidationError(name, 'adding', { profile, playPlan });
        if (validationError) {
            error(validationError, 'configuration');
            return;
        }
        compilation = null;
        invalidateAnalyses();
        const alternative = { id: crypto.randomUUID?.() ?? `${Date.now()}-${draft.alternatives.length}`, name, profile, playPlan, mainboardEntries: [], manaSupportName: `${name} Mana Support`, manaSupportEntries: [] };
        draft.alternatives.push(alternative);
        draft.selectedAlternativeId = alternative.id;
        markDraftChanged();
        resetAlternativeEditor();
        render();
        nameInput?.focus();
        announce(`Added "${name}". You now have ${draft.alternatives.length} of ${alternativeLimit} alternatives.`, 'configuration');
    };
    const normalizeLine = (value: unknown) => String(value ?? '').replace(/\r|\n/g, ' ').trim();
    const exportLegalityRules = new Set(['BannedCard', 'Singleton', 'ColorIdentity', 'ColorIdentityUnchecked', 'UnverifiableCardFacts', 'EmptyCommandZone']);
    const legalityExportLines = (report: Record<string, unknown>): string[] => {
        if (!Array.isArray(report.diagnostics)) return [];
        const lines: string[] = [];
        for (const item of report.diagnostics) {
            if (!item || typeof item !== 'object' || !exportLegalityRules.has(item.rule)) continue;
            if (report.legalityLookupDisabled === true && lookupDependentRules.has(item.rule)) continue;
            const identifiers = diagnosticIdentifiers(item);
            lines.push(item.rule === 'UnverifiableCardFacts'
                ? unverifiableSentence(identifiers, Number.POSITIVE_INFINITY)
                : renderDiagnostic(item, identifiers, strategyLabel));
        }
        if (report.legalityLookupDisabled === true) lines.push(legalityNotCheckedSentence);
        else if (report.diagnostics.length === 0 && report.isVerifiedLegal === true) lines.push(verifiedLegalSentence);
        return lines;
    };
    const buildExportText = (report: unknown) => { const compilationReport = report as { commandZoneEntries?: Entry[]; mainboardEntries?: Entry[]; swapPlan?: { toAdd?: Entry[]; toRemove?: Entry[]; toReset?: Entry[] } }; let text = ''; const appendEntries = (heading: string, entries: Entry[] | undefined) => { text += `== ${heading} ==\n`; (entries ?? []).forEach(entry => { text += `${entry.quantity} ${normalizeLine(entry.name)}\n`; }); text += '\n'; }; const appendSwapEntries = (prefix: string, sign: string, entries: Entry[] | undefined) => { (entries ?? []).forEach(entry => { text += `${prefix} - ${sign}${entry.quantity} ${normalizeLine(entry.name)}\n`; }); }; appendEntries('Command Zone', compilationReport.commandZoneEntries); appendEntries('Mainboard', compilationReport.mainboardEntries); appendSwapEntries('IN', '+', compilationReport.swapPlan?.toAdd); appendSwapEntries('OUT', '-', compilationReport.swapPlan?.toRemove); appendSwapEntries('RESET', '-', compilationReport.swapPlan?.toReset); const legality = legalityExportLines(report as Record<string, unknown>).map(normalizeLine); if (legality.length) { if (!text.endsWith('\n\n')) text += '\n'; text += '== Legality ==\n' + legality.join('\n') + '\n'; } return text; };
    const copy = async () => {
        clearZone('actions');
        if (!compilation) return; try { await navigator.clipboard.writeText(buildExportText(compilation)); announce('Compilation copied.', 'actions'); } catch { announce('Copy failed; select the compiled list and copy it manually.', 'actions'); } };
    const renderAnalysis = () => { const analysis = draft?.analysis; const panel = query<HTMLElement>('[data-deck-modules-analysis]'); if (panel) panel.hidden = !analysis; renderHandoff(); if (!analysis) return; const set = (selector: string, value: unknown) => { const target = query<HTMLElement>(selector); if (target) target.textContent = String(value ?? ''); }; set('[data-deck-modules-analysis-health]', analysis.health); set('[data-deck-modules-analysis-lands]', analysis.landCount); set('[data-deck-modules-analysis-target]', analysis.targetLandCount); set('[data-deck-modules-analysis-land-delta]', analysis.landDelta); set('[data-deck-modules-analysis-ramp]', analysis.rampSourceCount); set('[data-deck-modules-analysis-hardtocast]', analysis.hardToCastCount); const coreOnly = query<HTMLElement>('[data-deck-modules-core-only]'); if (coreOnly) { coreOnly.textContent = String(analysis.analysisNotice ?? ''); coreOnly.hidden = !analysis.analysisNotice; } const colors = query<HTMLTableSectionElement>('[data-deck-modules-analysis-colors]'); if (colors) { colors.replaceChildren(); analysis.attributedFindings.forEach(row => { const entry = document.createElement('tr'); addText(entry, 'th', row.displayColor); addText(entry, 'td', `${row.actualSources} / ${row.requiredSources}`); addText(entry, 'td', String(row.deficit)); const spell = addText(entry, 'td', row.drivingSpell); if (row.strength === 'NamedCard' && row.attributedCard && row.swapDirection) { const cause = addText(spell, 'span', `${row.swapDirection} ${row.attributedCard}`); cause.className = 'deck-modules__cause--named'; cause.dataset.deckModulesCause = 'named'; } else if (row.strength === 'ModuleMembership' && row.attributedModule) { const cause = addText(spell, 'span', `likely from ${row.attributedModule}`); cause.className = 'deck-modules__cause--inferred'; cause.dataset.deckModulesCause = 'inferred'; } colors.append(entry); }); }
        const signals = query<HTMLElement>('[data-deck-modules-signals]');
        if (signals) signals.hidden = !analysis.signals;
        if (signals && analysis.signals) {
            const summary = analysis.signals;
            set('[data-deck-modules-bracket]', `Bracket ${summary.bracketNumber}`);
            set('[data-deck-modules-gamechanger-count]', summary.gameChangerCount);
            set('[data-deck-modules-permanent-fast-mana-count]', summary.permanentFastManaGameChangerCount);
            const gameChangers = query<HTMLUListElement>('[data-deck-modules-gamechangers]');
            if (gameChangers) {
                gameChangers.replaceChildren();
                summary.gameChangers.forEach(card => addText(gameChangers, 'li', card));
            }
            const evidenceLabels = { Unavailable: 'Unavailable', CheckedNone: 'Checked, none found', Found: 'Found' };
            set('[data-deck-modules-combo-evidence]', evidenceLabels[summary.comboEvidenceStatus]);
            const provisional = query<HTMLElement>('[data-deck-modules-provisional]');
            if (provisional) provisional.hidden = !summary.isProvisional;

            const interactions = query<HTMLTableSectionElement>('[data-deck-modules-interactions]');
            const interactionTable = interactions?.closest('table');
            const unavailable = query<HTMLElement>('[data-deck-modules-interactions-unavailable]');
            const available = summary.interactionAttributionAvailable;
            if (interactions) {
                interactions.replaceChildren();
                if (available) summary.interactionsByModule.forEach(row => {
                    const entry = document.createElement('tr');
                    addText(entry, 'th', row.moduleName);
                    addText(entry, 'td', String(row.interactionCount));
                    interactions.append(entry);
                });
            }
            if (interactionTable) interactionTable.hidden = !available;
            if (unavailable) unavailable.hidden = available;
        }
        const disclosure = query<HTMLElement>('[data-deck-modules-disclosure]'); const declared = analysis.signals?.declared; if (disclosure) { disclosure.hidden = !declared; if (declared) { set('[data-deck-modules-declared-profile]', declared.profile); set('[data-deck-modules-declared-plan]', declared.playPlan); const profileNote = query<HTMLElement>('[data-deck-modules-profile-note]'); if (profileNote) { profileNote.textContent = declared.profileDisagreementNote ?? ''; profileNote.hidden = !declared.profileDisagreementNote; } } } const stale = query<HTMLElement>('[data-deck-modules-analysis-stale]'); if (stale) stale.hidden = !draft?.analysisStale; };
    const analyze = async () => {
        clearZone('actions');
        if (!draft || !balanced() || analyzing) return;
        const startRevision = draftRevision;
        const isCurrent = () => startRevision === draftRevision;
        analyzing = true;
        renderBalance();
        try {
            const response = await request('/deck-modules/analyze', {
                configuration: configurationPayload(draft),
                mode: manabaseModeForProfile(active()?.profile),
            });
            const payload = await response.json() as { analysisKey: string; analysis: ConfigurationAnalysisSnapshot };
            if (!isCurrent()) return;
            draft.analysis = payload.analysis;
            draft.analysisKey = payload.analysisKey;
            draft.analysisStale = false;
            draft.comparisonAnalyses ??= {};
            draft.comparisonAnalyses[draft.selectedAlternativeId] = { analysis: payload.analysis, analysisKey: payload.analysisKey };
            save();
            renderAnalysis();
        } catch (exception) {
            if (!isCurrent()) return;
            error(exception instanceof Error ? exception.message : 'Deck Modules analysis failed.', 'actions');
        } finally {
            analyzing = false;
            renderBalance();
        }
    };
    const legalityChangedNotice = 'Legality changed since you compiled: the downloaded file has the current result. Compile again to update the report and Copy.';
    const legalityLinesOfExportText = (text: string): string[] => {
        const lines = text.split(/\r?\n/);
        const heading = lines.lastIndexOf('== Legality ==');
        if (heading < 0) return [];
        const legality = lines.slice(heading + 1);
        while (legality[legality.length - 1] === '') legality.pop();
        return legality;
    };
    const download = async () => {
        clearZone('actions');
        if (!draft || !compilation) return;
        // Capture the displayed result before an edit or recompile can replace it.
        const expectedLegality = legalityExportLines(compilation).map(normalizeLine);
        try {
            const response = await request('/deck-modules/export', configurationPayload(draft));
            const text = await response.text();
            const actualLegality = legalityLinesOfExportText(text);
            if (actualLegality.length !== expectedLegality.length || actualLegality.some((line, index) => line !== expectedLegality[index])) {
                announce(legalityChangedNotice, 'actions');
            }
            const blob = new Blob([text], { type: 'text/plain;charset=utf-8' });
            const link = document.createElement('a');
            link.href = URL.createObjectURL(blob);
            link.download = 'deck-modules.txt';
            link.click();
            URL.revokeObjectURL(link.href);
        } catch (exception) {
            error(exception instanceof Error ? exception.message : 'Deck Modules export failed.', 'actions');
        }
    };
    const validateComparisonSelection = () => {
        const { reference, other, button, message } = comparisonElements();
        if (!reference || !other) return;
        const same = !!reference.value && reference.value === other.value;
        if (button) button.disabled = !reference.value || !other.value || same || comparing;
        if (message) message.textContent = same ? 'Choose two different alternatives.' : '';
    };
    const renderComparisonPicker = () => {
        const { panel, reference, other } = comparisonElements();
        if (!panel || !reference || !other) return;
        const alternatives = draft?.alternatives ?? [];
        panel.hidden = alternatives.length < 2;
        const fill = (control: HTMLSelectElement, selectedValue: string) => {
            control.replaceChildren();
            alternatives.forEach(alternative => {
                const option = new Option(alternative.name, alternative.id);
                option.selected = alternative.id === selectedValue;
                control.add(option);
            });
        };
        const referenceValue = alternatives.some(item => item.id === reference.value) ? reference.value : alternatives[0]?.id ?? '';
        const otherValue = alternatives.some(item => item.id === other.value) ? other.value : alternatives.find(item => item.id !== referenceValue)?.id ?? referenceValue;
        fill(reference, referenceValue); fill(other, otherValue);
        validateComparisonSelection();
    };
    const appendComparisonRow = (body: HTMLTableSectionElement, label: string, values: unknown[], deltas: unknown[] = []) => {
        const row = document.createElement('tr');
        (addText(row, 'th', label) as HTMLTableCellElement).scope = 'row';
        values.forEach((value, index) => {
            const deltaText = deltas[index] === undefined || deltas[index] === null ? '' : ` (${comparisonDelta(deltas[index])})`;
            addText(row, 'td', `${comparisonText(value)}${deltaText}`);
        });
        body.append(row);
    };
    const appendComparisonRowsFrom = (body: HTMLTableSectionElement, rows: any[], label: (row: any) => string, value: (entry: any) => unknown, deltaOf: (entry: any) => unknown) =>
        rows.forEach((row: any) => appendComparisonRow(body, label(row), (row.values ?? []).map((entry: any) => entry.isPresent ? value(entry) : null), (row.values ?? []).map(deltaOf)));
    const renderComparisonDelta = (head: HTMLTableSectionElement, body: HTMLTableSectionElement, payload: Record<string, any>) => {
        const columns = [payload.reference, ...(payload.columns ?? [])];
        head.replaceChildren(); body.replaceChildren();
        const header = document.createElement('tr'); header.append(document.createElement('th'));
        columns.forEach((column: any) => { (addText(header, 'th', `${column.configurationName ?? 'Not analysed'}${column.isCoreOnly ? ' — Core-only analysis' : ''}`) as HTMLTableCellElement).scope = 'col'; });
        head.append(header);
        const metricRows: [string, string, string?][] = [
            ['Land count', 'landCount', 'landCountDelta'],
            ['Land target delta', 'landTargetDelta'],
            ['Ramp source count', 'rampSourceCount', 'rampSourceCountDelta'],
            ['Hard-to-cast count', 'hardToCastCount', 'hardToCastCountDelta'],
            ['Health', 'health'],
        ];
        metricRows.forEach(([label, field, deltaField]) => appendComparisonRow(body, label, columns.map((column: any) => column.isAnalyzed ? column[field] : null), deltaField ? columns.map((column: any) => column[deltaField]) : []));
        appendComparisonRowsFrom(body, payload.colorRows ?? [], (row: any) => `${row.displayColor} sources`, (entry: any) => `${entry.actualSources} / ${entry.requiredSources}`, (entry: any) => entry.actualSourcesDelta);
        appendComparisonRowsFrom(body, payload.interactionRows ?? [], (row: any) => `${row.moduleName} interactions`, (entry: any) => entry.interactionCount, (entry: any) => entry.delta);
    };
    const compare = async () => {
        const { reference, other, button, message, head, body } = comparisonElements();
        if (!draft || !reference || !other || !message || !head || !body || comparing) return;
        if (reference.value === other.value) { message.textContent = 'Choose two different alternatives.'; return; }
        const startRevision = draftRevision;
        const isCurrent = () => startRevision === draftRevision;
        // Why (WR-08): disable only the trigger here -- calling the full validateComparisonSelection()
        // (which also clears the message element) in the finally below would stomp whatever
        // message the request just set (e.g. "Analyse Plan B first.").
        comparing = true; if (button) button.disabled = true;
        try {
        // Why: D-13 -- an expired server-side cache falls back to the analysis snapshot each
        // alternative recorded the moment it was last analysed (see analyze()), so recovery
        // costs one extra round trip and never a fresh resolution pass.
        const build = (includeAnalysis: boolean): ComparisonSide[] => [reference.value, other.value].map(configurationId => {
            const stored = draft?.comparisonAnalyses?.[configurationId];
            return { configurationId, analysisKey: stored?.analysisKey ?? '', ...(includeAnalysis && stored ? { analysis: stored.analysis } : {}) };
        });
        const post = (sides: ComparisonSide[]) => postJson('/deck-modules/compare', { sides, referenceConfigurationId: reference.value });
        let response = await post(build(false));
        if (!isCurrent()) return;
        if (!response.ok) {
            const failure = await response.json().catch(() => ({})) as { message?: string; missingConfigurationIds?: string[] };
            if (!isCurrent()) return;
            if (response.status !== 409 || !failure.missingConfigurationIds) { message.textContent = failure.message ?? 'Configuration comparison failed.'; return; }
            const missing = failure.missingConfigurationIds.find(id => !draft?.comparisonAnalyses?.[id]);
            if (missing) { message.textContent = `Analyse ${draft.alternatives.find(item => item.id === missing)?.name ?? 'that alternative'} first.`; return; }
            response = await post(build(true));
            if (!isCurrent()) return;
            if (!response.ok) { message.textContent = 'Configuration comparison failed.'; return; }
        }
        const delta = await response.json() as Record<string, any>;
        if (!isCurrent()) return;
        renderComparisonDelta(head, body, delta); message.textContent = '';
        } catch {
            if (!isCurrent()) return;
            // WR-09: a network fault rejects postJson()'s fetch promise; without this catch the
            // rejection propagated out of `void compare()` as an unhandled promise rejection and
            // the panel silently did nothing.
            message.textContent = 'Configuration comparison failed.';
        } finally { comparing = false; if (button) button.disabled = reference.value === other.value; }
    };
    const initialize = () => {
        const page = root(); if (!page) return;
        listenerController?.abort(); listenerController = new AbortController(); const { signal } = listenerController;
        markDraftChanged();
        pendingImportSubmits.length = 0;
        restartRevision = 0;
        importing = false;
        draft = null; importNotice = undefined; compilation = null; editingAlternative = false; restore(); render();
        // Window capture runs before the extension bridge's document capture listener.
        window.addEventListener('submit', guardImportSubmit, { capture: true, signal });
        page.addEventListener('submit', event => {
            const form = event.target;
            if (event.defaultPrevented || !(form instanceof HTMLFormElement) || !form.matches(importFormSelector)) return;
            event.preventDefault();
            const record = importSubmitRecords.get(event);
            // An unintercepted submit consumes its own record, leaving pending bridge submits in order.
            if (record) {
                const index = pendingImportSubmits.indexOf(record);
                if (index !== -1) pendingImportSubmits.splice(index, 1);
            }
            void importDeck(form, record);
        }, { signal });
        page.addEventListener('input', event => { const target = event.target as HTMLElement; const panel = target.getAttribute('data-deck-modules-filter') as Panel | null; if (panel) { renderRows(panel); return; } if (!editingAlternative || !active() || !target.matches('[data-deck-modules-name], [data-deck-modules-profile], [data-deck-modules-plan]')) return; const alternative = active()!;
            const value = (target as HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement).value;
            if (target.hasAttribute('data-deck-modules-name')) {
                const name = value.trim();
                const validationError = alternativeValidationError(name, 'saving', { currentId: alternative.id });
                if (validationError) {
                    error(validationError, 'alternatives');
                    return;
                }
                setTextIfChanged(feedbackLine('alternatives', 'error'), '');
                if (alternative.name === name) return;
                alternative.name = name;
                alternative.manaSupportName = `${name} Mana Support`;
            } else if (target.hasAttribute('data-deck-modules-profile')) {
                if (alternative.profile === value) return;
                alternative.profile = value;
            } else {
                if (alternative.playPlan === value) return;
                alternative.playPlan = value;
            }
            markDraftChanged();
            compilation = null; invalidateAnalyses(); render(); }, { signal });
        page.addEventListener('change', event => {
            const target = event.target as Element;
            if (target instanceof HTMLInputElement) handlePanelSelectionChange(target);
            if (target.matches('[data-deck-modules-compare-reference], [data-deck-modules-compare-other]')) validateComparisonSelection();
        }, { signal });
        const activate = (target: HTMLElement) => {
            if (target.hasAttribute('data-deck-modules-add-alternative')) {
                addAlternative();
                return;
            }
            if (target.hasAttribute('data-deck-modules-edit') && active()) {
                editingAlternative = true;
                render();
                query<HTMLInputElement>('[data-deck-modules-name]')?.focus();
                return;
            }
            if (target.hasAttribute('data-deck-modules-remove')) {
                removeAlternative();
                return;
            }
            if (target.hasAttribute('data-deck-modules-finish-edit') && editingAlternative) {
                finishAlternativeEdit();
                return;
            }
            if (target.getAttribute('aria-disabled') === 'true') return;
            const moveSpec = target.dataset.deckModulesMove;
            if (moveSpec) {
                const [from, to] = moveSpec.split(':') as [Panel, Panel];
                move(from, to);
                return;
            }
            const alternativeId = target.dataset.deckModulesAlternative;
            if (alternativeId && draft) {
                if (draft.selectedAlternativeId !== alternativeId) markDraftChanged();
                draft.selectedAlternativeId = alternativeId;
                compilation = null;
                if (draft.analysis) draft.analysisStale = true;
                if (editingAlternative) finishAlternativeEdit();
                else render();
                return;
            }
            if (target.hasAttribute('data-deck-modules-compile')) void compile(); else if (target.hasAttribute('data-deck-modules-export')) void download(); else if (target.hasAttribute('data-deck-modules-copy')) void copy(); else if (target.hasAttribute('data-deck-modules-analyze')) void analyze(); else if (target.hasAttribute('data-deck-modules-compare')) void compare(); else if (target.hasAttribute('data-deck-modules-restart')) {
            if (isDirty() && !window.confirm(`Restart this draft? ${discardWarning()}`)) return;
            markDraftChanged();
            restartRevision = draftRevision;
            draft = null;
            importNotice = undefined;
            compilation = null;
            editingAlternative = false;
            clear();
            render();
            focusImportField();
            if (importing) clearZone('import');
            else announce('Draft cleared.', 'import');
        } };
        page.addEventListener('click', event => { const target = (event.target as Element).closest<HTMLElement>('[data-deck-modules-move], [data-deck-modules-add-alternative], [data-deck-modules-alternative], [data-deck-modules-edit], [data-deck-modules-remove], [data-deck-modules-finish-edit], [data-deck-modules-compile], [data-deck-modules-export], [data-deck-modules-copy], [data-deck-modules-analyze], [data-deck-modules-compare], [data-deck-modules-restart]'); if (target) activate(target); }, { signal });
        page.addEventListener('keydown', event => { if (event.key === 'Enter' || event.key === ' ') { const target = (event.target as Element).closest<HTMLElement>('[data-deck-modules-move]'); if (target) { event.preventDefault(); activate(target); } } }, { signal });
    };
    (globalThis as unknown as { DeckFlowDeckModules: { initialize: () => void; buildExportText: (report: unknown) => string; legalityAnnouncement: (report: unknown) => string } }).DeckFlowDeckModules = { initialize, buildExportText, legalityAnnouncement };
    document.addEventListener('DOMContentLoaded', initialize, { once: true });
})();
