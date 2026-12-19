interface CutLabPoolSnapshotCard {
  name: string;
  quantity: number;
  typeLine: string;
  isCommander: boolean;
  isLocked: boolean;
  packageId: string | null;
}

interface CutLabPackageSnapshot {
  id: string;
  name: string;
  locked: boolean;
}

interface CutLabPlanProfileThemeSnapshot {
  slug: string;
  displayName?: string;
  deckCount?: number;
}

interface CutLabPlanProfileSnapshot {
  archetype?: string | null;
  genericStrategies: string[];
  commanderThemes: CutLabPlanProfileThemeSnapshot[];
  commanderThemesUnavailable?: boolean;
}

interface CutLabIntentSnapshot {
  primaryPlan: string;
  secondaryPlan: string | null;
  // Why: null means the plan panel has never been presented (server may pre-check top themes);
  // a non-null profile — even with empty arrays — means it was presented and the user's checked
  // set, however sparse, is authoritative. See CutLabPageService.BuildPlanProfile (PLPR-02).
  planProfile: CutLabPlanProfileSnapshot | null;
  bracket: number | null;
  playExperience: string;
  includeSideboard: boolean;
  includeMaybeboard: boolean;
}

interface CutLabRoleFloorSnapshot {
  role: string;
  floor: number;
  isUserSet: boolean;
}

interface CutLabQuantityAdjustmentSnapshot {
  name: string;
  delta: number;
  isAddedBasic?: boolean;
}

interface CutLabRoleOverrideSnapshot {
  name: string;
  added?: string[];
  removed?: string[];
}

interface CutLabOriginalEntrySnapshot {
  name: string;
  quantity: number;
  board: string;
  setCode?: string | null;
  collectorNumber?: string | null;
  category?: string | null;
}

interface CutLabStateSnapshot {
  /** Scale recorded when the session was created or saved. Legacy payloads may omit it. */
  bracketScale?: 'Old' | 'December2026' | null;
  originalEntries?: CutLabOriginalEntrySnapshot[];
  roleOverrides?: CutLabRoleOverrideSnapshot[];
  commander: string;
  pool: CutLabPoolSnapshotCard[];
  packages: CutLabPackageSnapshot[];
  decisions?: CutLabStateDecision[];
  quantityAdjustments?: CutLabQuantityAdjustmentSnapshot[];
  baselineSnapshot?: unknown;
  baselineRoleSource?: string | null;
  intent: CutLabIntentSnapshot;
  roleFloors: CutLabRoleFloorSnapshot[];
  goalsCustomized?: boolean | null;
  goals: {
    commanderByTurn: number;
    engineByTurn: number;
    representativeLineByTurn: number;
  };
}

interface CutLabStateDecision {
  cardName: string;
  kind: 'Accepted' | 'Rejected' | 'Deferred' | 0 | 1 | 2;
  round: string;
  ordinal: number;
  checkedCommanderThemesAvailable?: boolean | null;
}

interface CutLabCardTextEntry {
  roleEditable?: string;
  roleLand?: string;
  roleEdited?: string;
  roles?: string;
  roleKeys?: string;
  tagRoleKeys?: string;
  typeLine?: string;
  manaCost?: string;
  power?: string;
  toughness?: string;
  setCode?: string;
  collectorNumber?: string;
  oracleText?: string;
  comboContext?: string;
  cmc?: number;
  castPercent?: number;
}

interface Window {
  DeckFlow?: {
    attachDfSelect?: () => void;
    refreshDfSelect?: (select: HTMLSelectElement) => void;
  };
}

const cutLabDecisionActions = ['accept', 'reject', 'defer', 'restore', 'undo'] as const;
type CutLabDecisionAction = typeof cutLabDecisionActions[number];

const isCutLabDecisionAction = (decision: string | undefined): decision is CutLabDecisionAction =>
  cutLabDecisionActions.some(action => action === decision);
type CutLabMetricDirection = 'Up' | 'Down' | 'None';
type CutLabMetricUnit = 'Percent' | 'Cards';
type CutLabMetricKind =
  | 'CommanderOnTime'
  | 'KeepableHand'
  | 'ManaColorReliability'
  | 'EarlyInteraction'
  | 'PlanPresence'
  | 'CommanderByTurn'
  | 'EngineByTurn'
  | 'RepresentativeLineByTurn'
  | 'Flood'
  | 'Screw'
  | 'Curve';

interface CutLabDecisionNextProposal {
  isTerminal: boolean;
  isAtTarget: boolean;
  isNothingToCut: boolean;
  cardName: string;
  roundKey: string;
  roundLabel: string;
  roundBannerBody: string;
  findingSummary: string;
  findingCount: number;
  findingChips: string[];
  glanceLine?: string;
}

interface CutLabDecisionMetricDelta {
  kind: CutLabMetricKind;
  label: string;
  before: number;
  after: number;
  delta: number;
  unit: CutLabMetricUnit;
  direction: CutLabMetricDirection;
  isMeaningful: boolean;
}

interface CutLabDecisionProposalDeltas {
  cardName: string;
  changedFamilyCount: number;
  deltas: CutLabDecisionMetricDelta[];
}

interface CutLabDecisionFloorWarning {
  role: string;
  newCount: number;
  floor: number;
  message: string;
}

interface CutLabDecisionCutRecord {
  cardName: string;
  roundKey: string;
  roundLabel: string;
  ordinal: number;
}

interface CutLabDecisionFinding {
  kind: string;
  heading: string;
  lead: string;
  evidence: string[];
  roles: string[];
}

interface CutLabDecisionFindingGroup {
  kind: string;
  heading: string;
  items: CutLabDecisionFinding[];
}

interface CutLabQuantityTunerRow {
  cardName: string;
  currentQuantity: number;
  legalMax: number;
  removeDisabled: boolean;
  addDisabled: boolean;
  isLockedOrCommander: boolean;
  isVisible: boolean;
  roleLabel: string;
  isLegalMultiple: boolean;
  isAddedBasic: boolean;
}

interface CutLabRoleOverrideResponse {
  patch?: CutLabUiPatch;
  unchanged?: boolean;
  formFallback?: boolean;
  message?: string;
  cardName: string;
  roleKeys: string[];
  roleLabel: string;
  roleEdited: boolean;
}

interface CutLabUiPatch {
  roleKeysByCardName?: Record<string, string>;
  tagRoleKeysByCardName?: Record<string, string[]> | null;
  cutLabStateJson: string;
  currentCount: number;
  cardsRemaining: number;
  landsSummary?: string;
  resolvedFloors?: CutLabFloorRow[];
  canBuildExport: boolean;
  cardTextByCardName?: Record<string, CutLabCardTextEntry>;
  nextProposal: CutLabDecisionNextProposal | null;
  proposalDeltas: CutLabDecisionProposalDeltas | null;
  lockedOvershootAdvisory?: {
    cardsOverTarget: number;
    hiddenCount: number;
    groups: Array<{
      roleLabel: string;
      cardNames: string[];
    }>;
  } | null;
  floorWarnings: CutLabDecisionFloorWarning[];
  cutsMade: CutLabDecisionCutRecord[];
  kept?: CutLabDecisionCutRecord[];
  deferred?: CutLabDecisionCutRecord[];
  structuralFindings: CutLabDecisionFindingGroup[];
  comboBadgeByCardName: Record<string, { badgeState: 'CompletePiece' | 'NeedsPartner'; context: string }>;
  comboDataAvailable: boolean;
  categoryDataAvailable: boolean;
  whatifCardOutOptions: string[];
  whatifCardInOptions: string[];
  quantityTuners: CutLabQuantityTunerRow[];
  addableBasics: string[];
}

interface CutLabPatchResponse {
  patch?: CutLabUiPatch | null;
  appliedStrategies?: string[];
  appliedThemes?: string[];
  thinThemeDataNote?: string | null;
  commanderThemesUnavailable?: boolean;
  appliedArchetype?: string | null;
  appliedGoals?: { commanderByTurn?: number; engineByTurn?: number; representativeLineByTurn?: number } | null;
  archetypeDefaultGoals?: { commanderByTurn?: number; engineByTurn?: number; representativeLineByTurn?: number } | null;
  goalOutcome?: 'Unchanged' | 'Replaced' | 'Kept' | null;
}

function afterLayout(fn: () => void): void {
  window.requestAnimationFrame(() => window.requestAnimationFrame(fn));
}

function toSlug(name: string): string {
  return name
    .toLowerCase()
    .replace(/[^a-z0-9]+/g, '-')
    .replace(/^-+|-+$/g, '')
    .slice(0, 60)
    .replace(/-+$/g, '');
}

function goalsEqual(a: NonNullable<CutLabPatchResponse['appliedGoals']>, b: CutLabPatchResponse['appliedGoals']): boolean {
  return a.commanderByTurn === b?.commanderByTurn &&
    a.engineByTurn === b?.engineByTurn &&
    a.representativeLineByTurn === b?.representativeLineByTurn;
}

interface CutLabFloorRow {
  roleKey: string;
  inPoolCount: number;
  lockedCount: number;
  bracketValue: number;
  commanderDisplay: string;
  floor: number;
  defaultValue: number;
  planDelta: number;
  isUserSet: boolean;
  sourceLabel: string;
  sourceDetail: string;
}

interface ScenarioIndexEntry {
  id: string;
  name: string;
  savedAt: string;
}

type SaveScenarioResult = 'ok' | 'invalid' | 'cap-reached' | 'quota-exceeded' | 'disabled';

interface CutLabWhatifResponse extends CutLabPatchResponse {
  cutLabStateJson: string | null;
  cardOut: string;
  cardIn: string;
  deltas: CutLabDecisionMetricDelta[];
  changedFamilyCount: number;
}

type PackageCheckboxState = 'checked' | 'unchecked' | 'indeterminate';

interface CutLabFloorDomRow {
  row: HTMLTableRowElement;
  input: HTMLInputElement;
}

interface CutLabSubtypeEntry {
  name: string;
  typeLine: string;
  isLocked: boolean;
  isCommander: boolean;
}

interface CutLabApi {
  readonly lockControlSelector: string;
  toDisplayCardName(text: string): string;
  computePackageCheckboxState(memberLocked: boolean[]): PackageCheckboxState;
  hasRoleToken(roleList: string | null | undefined, role: string): boolean;
  isLandRole(roleList: string | null | undefined): boolean;
  filterPoolBySubtype(entries: CutLabSubtypeEntry[], query: string): CutLabSubtypeEntry[];
  buildCutLabStateJson(snapshot: CutLabStateSnapshot): string;
  saveScenario(name: string, stateJson: string): SaveScenarioResult;
  listScenarios(): ScenarioIndexEntry[];
  loadScenario(id: string): string | null;
  deleteScenario(id: string): boolean;
}

interface CutLabRoot {
  DeckFlowCutLab?: CutLabApi;
  DeckFlow?: {
    clearLastDeck?: () => void;
  };
}

interface PendingNewPackageTarget {
  select: HTMLSelectElement;
}

const newPackageOptionValue = '__new__';
// Why: more suggested-role pills than this crowds the modal, so the rest sit behind "+ More…".
const MaxSuggestedRoles = 3;
const unlockedPoolOptionValue = '';
const lockControlSelector = '[data-cut-lab-lock-control]';
const cutLabAntiForgeryFieldName = '__RequestVerificationToken';
const cutLabAdjustAction = '/cut-lab/adjust';
const cutLabAdjustApiEndpoint = '/api/cut-lab/adjust';
const cutLabRestartRoundsApiEndpoint = '/api/cut-lab/restart-rounds';
const cutLabWhatifApiEndpoint = '/api/cut-lab/whatif';
const cutLabWhatifCommitApiEndpoint = '/api/cut-lab/whatif/commit';
const cutLabPlanApplyApiEndpoint = '/api/cut-lab/plan-apply';
const cutLabRoleOverrideApiEndpoint = '/api/cut-lab/role-override';
const cutLabDecisionTimeoutMs = 20000;
const cutLabNothingToCutCopy = 'No more cards are queued. Use Re-run all rounds to reconsider rejected cards. Use Tune quantities to remove basic land copies, or review your locks and packages to make more cuts available.';
const cutLabDecisionBusyCopy = 'Recalculating…';
const cutLabLockRefreshErrorCopy = "Couldn't apply lock — try again.";
const cutLabDecisionErrorCopy = "Couldn't recalculate this cut — nothing changed. Try again.";
const cutLabArchetypeApplyErrorCopy = "Couldn't apply the archetype. Your previous choice is restored — try again.";
const cutLabDecisionTimeoutCopy = 'This is taking longer than expected. Try again in a moment.';
const cutLabWhatifPreviewErrorCopy = "Couldn't preview this swap — nothing changed. Try again.";
const cutLabWhatifKeepErrorCopy = "Couldn't keep this swap — nothing changed. Try again.";
const cutLabWhatifPreviewSummaryCopy = 'deck numbers moved.';
const SCENARIO_INDEX_KEY = 'deckflow.cutlab.scenario-index';
const SCENARIO_SLOT_PREFIX = 'deckflow.cutlab.scenario.';
const CUT_LAB_SECTION_STORAGE_KEY = 'deckflow.cutlab.sections.v2';
const LEGACY_CUT_LAB_SECTION_STORAGE_KEY = 'deckflow.cutlab.sections';
const MAX_SCENARIO_SLOTS = 20;
const DECEMBER_2026_BRACKET_SCALE = 'December2026';

function markSavedBracketScale(stateJson: string): string {
  const state = JSON.parse(stateJson) as Partial<CutLabStateSnapshot>;
  return JSON.stringify({ ...state, bracketScale: DECEMBER_2026_BRACKET_SCALE });
}

const formatCountLabel = (count: number, singular: string, plural: string): string =>
  count === 1 ? `1 ${singular}` : `${count} ${plural}`;

const formatCutsMadeCount = (count: number): string => formatCountLabel(count, 'card', 'cards');

const formatCutsAcceptedSoFar = (count: number): string => `${formatCountLabel(count, 'cut', 'cuts')} so far`;

const cutLabExportCountReadyCopy = '✅ Card count = 100';

const cutLabExportCountLockedHelperCopy = 'Reach 100 cards to unlock the finished-list export.';

const formatCutLabExportCount = (currentCount: number): string =>
  currentCount === 100 ? cutLabExportCountReadyCopy : `❌ Card count = ${currentCount}`;

const formatStructuralFindingsCount = (count: number): string => formatCountLabel(count, 'structural finding', 'structural findings');

(function (root: CutLabRoot): void {
  const normalizeAsciiCase = (value: string): string =>
    value.replace(/[A-Z]/g, character => String.fromCharCode(character.charCodeAt(0) + 32));

  // Why: display only; card identity stays canonical.
  const toDisplayCardName = (text: string): string => text.split(' // ').join(' / ');

  const frontFaceTypeLine = (typeLine: string): string =>
    typeLine.split('//')[0]?.trim() ?? '';

  const getScenarioSlotKey = (id: string): string => `${SCENARIO_SLOT_PREFIX}${id}`;
  const planProfileId = 'cut-lab-section-plan-panel';
  const lockPoolId = 'cut-lab-section-lock-pool';
  const planAccordionPeerIds = new Map([
    [planProfileId, lockPoolId],
    [lockPoolId, planProfileId],
  ]);
  const primarySectionIdsByStep = new Map<number, string>([
    [1, 'cut-lab-section-competes'],
    [2, planProfileId],
    [3, 'cut-lab-section-cut-rounds'],
    [4, 'cut-lab-section-goals'],
    [5, 'cut-lab-section-export'],
  ]);
  // These values match the role override POST contract in CutLabSteps.FromOrigin.
  const roleOriginByStep = new Map<number, string>([
    [1, 'Process'],
    [2, 'Plan'],
    [3, 'Decide'],
    [4, 'Goals'],
    [5, 'Export'],
  ]);
  const legacyAuxiliarySectionIds = new Set<string>([
    'cut-lab-section-packages',
    'cut-lab-section-scenarios',
    'cut-lab-section-whatif',
  ]);

  const getLocalStorage = (): Storage | null => {
    try {
      return window.localStorage;
    } catch {
      return null;
    }
  };

  const isQuotaExceededError = (error: unknown): boolean =>
    error instanceof DOMException && (error.name === 'QuotaExceededError' || error.code === 22);

  const parseJsonStringArray = (value: string): string[] | null => {
    try {
      const parsed = JSON.parse(value) as unknown;
      if (!Array.isArray(parsed)) {
        return null;
      }

      // Type-guard to strings only; dedupeIds owns trimming/empty-filtering/dedupe.
      const ids: string[] = [];
      parsed.forEach(item => {
        if (typeof item === 'string') {
          ids.push(item);
        }
      });
      return ids;
    } catch {
      return null;
    }
  };

  const dedupeIds = (ids: string[]): string[] => {
    const seen = new Set<string>();
    const ordered: string[] = [];

    ids.forEach(id => {
      const normalized = id.trim();
      if (normalized === '' || seen.has(normalized)) {
        return;
      }

      seen.add(normalized);
      ordered.push(normalized);
    });

    return ordered;
  };

  const getSectionCollapsibles = (root: ParentNode = document): HTMLDetailsElement[] =>
    Array.from(root.querySelectorAll<HTMLDetailsElement>('details[data-cutlab-mobile-collapse]'))
      .filter(details => details.id.trim().length > 0);

  const readCollapsedSectionIds = (): string[] | null => {
    const storage = getLocalStorage();
    try {
      if (storage && storage.getItem(LEGACY_CUT_LAB_SECTION_STORAGE_KEY) !== null) {
        storage.removeItem(LEGACY_CUT_LAB_SECTION_STORAGE_KEY);
      }
    } catch {
      // A failed legacy cleanup should not prevent reading the current key.
    }

    try {
      const raw = storage?.getItem(CUT_LAB_SECTION_STORAGE_KEY);
      return raw == null ? null : parseJsonStringArray(raw);
    } catch {
      return null;
    }
  };

  const collapsedSectionIds = new Set<string>();
  const observedSectionState = new WeakMap<HTMLDetailsElement, boolean>();

  const persistSectionCollapseState = (): void => {
    try {
      getLocalStorage()?.setItem(CUT_LAB_SECTION_STORAGE_KEY, JSON.stringify(dedupeIds([...collapsedSectionIds])));
    } catch {
      // Storage is best-effort and must not block navigation.
    }
  };

  const rememberSectionState = (details: HTMLDetailsElement): void => {
    if (observedSectionState.get(details) === details.open) {
      return;
    }
    observedSectionState.set(details, details.open);
    if (details.open) {
      collapsedSectionIds.delete(details.id);
    } else {
      collapsedSectionIds.add(details.id);
    }
    persistSectionCollapseState();
  };

  const closePlanAccordionPeer = (details: HTMLDetailsElement): void => {
    const peerId = planAccordionPeerIds.get(details.id);
    const peer = peerId && document.getElementById(peerId);
    if (peer instanceof HTMLDetailsElement && peer.open) {
      peer.open = false;
      rememberSectionState(peer);
    }
  };

  const handleSectionToggle = (details: HTMLDetailsElement): void => {
    if (details.open && !observedSectionState.get(details)) {
      closePlanAccordionPeer(details);
      if (details.id === 'cut-lab-section-packages' && details.closest(`#${lockPoolId}`)) {
        openDisclosurePath(details, true);
      }
    }
    rememberSectionState(details);
  };

  const initializeSectionCollapseState = (): void => {
    const savedIds = readCollapsedSectionIds();
    const savedClosed = savedIds && new Set(dedupeIds(savedIds));
    const useLegacyMobileDefaults = !savedClosed && getStepTabs().length === 0
      && typeof window.matchMedia === 'function' && window.matchMedia('(max-width: 767px)').matches;

    collapsedSectionIds.clear();
    getSectionCollapsibles().forEach(details => {
      if (details.hasAttribute('data-scroll-on-load')) {
        details.open = true;
      } else if (savedClosed) {
        details.open = !savedClosed.has(details.id);
      } else if (useLegacyMobileDefaults && legacyAuxiliarySectionIds.has(details.id)) {
        details.open = false;
      }

      observedSectionState.set(details, details.open);
      if (!details.open) {
        collapsedSectionIds.add(details.id);
      }
      details.addEventListener('toggle', () => handleSectionToggle(details));
      if (planAccordionPeerIds.has(details.id)) {
        details.querySelector(':scope > summary')?.addEventListener('click', event => {
          event.preventDefault();
          if (details.open) {
            details.open = false;
            rememberSectionState(details);
          } else {
            openDisclosurePath(details, true);
          }
        });
      }
    });

    // Older saves could open both. Keep the primary Plan section and record the peer's close.
    const profile = document.getElementById(planProfileId);
    if (profile instanceof HTMLDetailsElement && profile.open) {
      closePlanAccordionPeer(profile);
    }
  };

  const openDisclosurePath = (target: HTMLElement, remember: boolean): void => {
    for (let node: HTMLElement | null = target; node; node = node.parentElement) {
      if (!(node instanceof HTMLDetailsElement) || node.open) {
        continue;
      }
      const isSection = observedSectionState.has(node);
      if (isSection && !remember) {
        // Capture a pending user close before opening the section for this visit.
        rememberSectionState(node);
        observedSectionState.set(node, true);
      }
      closePlanAccordionPeer(node);
      node.open = true;
      if (isSection && remember) {
        rememberSectionState(node);
      }
    }
  };

  const ensureStepHasOpenSection = (step: number, panel: HTMLElement): void => {
    const sections = getSectionCollapsibles(panel);
    if (sections.some(details => !details.closest('details:not([open])'))) {
      return;
    }

    const primary = sections.find(details => details.id === primarySectionIdsByStep.get(step));
    if (primary) {
      openDisclosurePath(primary, false);
    }
  };

  const focusJumpTarget = (target: HTMLElement): void => {
    target.setAttribute('tabindex', '-1');
    target.focus({ preventScroll: true });
  };

  const getStickyBarHeight = (bar: HTMLElement | null): number => {
    if (!bar) {
      return 0;
    }

    const position = window.getComputedStyle(bar).position;
    return position === 'sticky' || position === 'fixed' ? bar.getBoundingClientRect().height : 0;
  };

  const sectionJumpTop = (target: HTMLElement, results: HTMLElement | null, panel: Element | null): number => {
    const heading = target.getBoundingClientRect();
    const gap = Number.parseFloat(getComputedStyle(document.documentElement).fontSize) || 0;
    const candidates: { element: Element; inset: number }[] = [];
    for (const element of [results?.querySelector('.cutlab-step-rail'), panel?.querySelector('.cutlab-sticky-bar')]) {
      if (!element) continue;
      const style = getComputedStyle(element);
      const inset = Number.parseFloat(style.top);
      if (style.position === 'sticky' && Number.isFinite(inset)) {
        candidates.push({ element, inset });
      }
    }

    // Measure normal-flow positions even if a bar is currently pinned at the old scroll position.
    candidates.forEach(({ element }) => element.classList.add('cutlab-measure-sticky'));
    let offset = gap;
    for (const { element, inset } of candidates) {
      const rect = element.getBoundingClientRect();
      const parentBottom = element.parentElement?.getBoundingClientRect().bottom ?? 0;
      const pinnedBottom = inset + rect.height;
      const landing = heading.top - gap - pinnedBottom;
      if (rect.height > 0 && rect.left < heading.right && rect.right > heading.left
        && rect.top <= landing + inset && parentBottom >= landing + pinnedBottom) {
        offset = Math.max(offset, gap + pinnedBottom);
      }
    }
    candidates.forEach(({ element }) => element.classList.remove('cutlab-measure-sticky'));

    return Math.max(0, window.scrollY + heading.top - offset);
  };

  let sectionJumpVersion = 0;
  let stopWatchingJumpSpace: (() => void) | undefined;
  const jumpSpaceProperty = '--cutlab-section-jump-space';

  const watchJumpSpace = (results: HTMLElement, scroller: Element, space: number): void => {
    let timer = 0;
    const releaseWhenInRange = (): void => {
      window.clearTimeout(timer);
      // Wait for the scroll to settle before testing the range, including during smooth jumps.
      timer = window.setTimeout(() => {
        const naturalMax = scroller.scrollHeight - scroller.clientHeight - space;
        if (window.scrollY <= Math.max(0, naturalMax)) {
          results.style.removeProperty(jumpSpaceProperty);
          stopWatchingJumpSpace?.();
        }
      }, 150);
    };
    const observer = typeof ResizeObserver === 'function' ? new ResizeObserver(releaseWhenInRange) : null;
    observer?.observe(results);
    window.addEventListener('scroll', releaseWhenInRange, { passive: true });
    window.addEventListener('resize', releaseWhenInRange);
    stopWatchingJumpSpace = () => {
      window.clearTimeout(timer);
      observer?.disconnect();
      window.removeEventListener('scroll', releaseWhenInRange);
      window.removeEventListener('resize', releaseWhenInRange);
      stopWatchingJumpSpace = undefined;
    };
    releaseWhenInRange();
  };

  const scrollJumpTargetIntoView = (target: HTMLElement, alignSection = false): void => {
    if (typeof target.scrollIntoView !== 'function') {
      return;
    }

    const panel = target.parentElement?.closest('[role="tabpanel"]') ?? null;
    const prefersReduced = typeof window.matchMedia === 'function'
      && window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    if (alignSection) {
      const results = target.closest<HTMLElement>('.deck-history-results');
      const version = ++sectionJumpVersion;
      stopWatchingJumpSpace?.();

      // Wait for the expanded section to reach layout before measuring the needed scroll range.
      afterLayout(() => {
        if (version !== sectionJumpVersion) return;

        const scroller = document.scrollingElement;
        const behavior = prefersReduced ? 'instant' : 'smooth';
        const top = sectionJumpTop(target, results, panel);
        if (results && scroller) {
          const previousSpace = Number.parseFloat(results.style.getPropertyValue(jumpSpaceProperty)) || 0;
          const naturalMax = scroller.scrollHeight - scroller.clientHeight - previousSpace;
          // A second jump may start while the viewport still depends on the previous jump's space.
          const desiredTop = Math.max(top, window.scrollY);
          if (desiredTop > Math.max(0, naturalMax)) {
            // Overflow can extend the scroll range beyond the normal-flow body. Padding must
            // reach past that overflow before it can extend the document's scroll range.
            const naturalBodyBottom = document.body.getBoundingClientRect().bottom + window.scrollY - previousSpace;
            const space = Math.ceil(desiredTop - Math.max(0, Math.min(naturalMax, naturalBodyBottom - scroller.clientHeight)));
            results.style.setProperty(jumpSpaceProperty, `${space}px`);
            // Padding can change which bars remain pinned at the landing position.
            window.requestAnimationFrame(() => {
              if (version !== sectionJumpVersion) return;

              window.scrollTo({ top: sectionJumpTop(target, results, panel), behavior });
              watchJumpSpace(results, scroller, space);
            });
            return;
          }
          results.style.removeProperty(jumpSpaceProperty);
        }
        window.scrollTo({ top, behavior });
      });
      return;
    }

    if (panel) {
      const barHeight = getStickyBarHeight(panel.querySelector<HTMLElement>('.cutlab-sticky-bar'));
      target.style.setProperty('--cutlab-jump-bar-height', `${barHeight}px`);
    }

    target.scrollIntoView({ behavior: prefersReduced ? 'auto' : 'smooth', block: 'start' });
  };

  const getStepTabs = (): HTMLButtonElement[] => Array.from(
    document.querySelectorAll<HTMLButtonElement>('[role="tab"][data-cut-lab-step]')
  );

  const getSelectedStepTab = (): HTMLButtonElement | undefined =>
    getStepTabs().find(tab => tab.getAttribute('aria-selected') === 'true');

  const getStepTabById = (step: number): HTMLButtonElement | null =>
    (document.getElementById(`cut-lab-step-tab-${step}`) as HTMLButtonElement | null)
    ?? document.querySelector<HTMLButtonElement>(`[data-cut-lab-step="${step}"]`);

  const getStepTabForPanel = (panel: HTMLElement | null): HTMLButtonElement | undefined =>
    getStepTabs().find(button => `cut-lab-step-panel-${button.dataset.cutLabStep}` === panel?.id);

  const relocateScenarioSection = (): void => {
    const scenarios = document.getElementById('cut-lab-section-scenarios');
    if (!scenarios || !scenarios.closest('[role="tabpanel"]')) {
      return;
    }

    const constraintsPanel = document.getElementById('cut-lab-section-constraints')?.closest('.result-panel');
    const insertionPoint = constraintsPanel ?? document.querySelector<HTMLElement>('[role="tabpanel"]');
    // Why: Scenarios precedes Constraints while leaving the step rail first; older layouts fall back to the first panel.
    insertionPoint?.parentElement?.insertBefore(scenarios, insertionPoint);
  };

  const sectionIndex = new Map<number | null, HTMLDetailsElement[]>();
  const alwaysAvailableSectionIds = new Set(['cut-lab-section-scenarios', 'cut-lab-section-constraints']);

  const indexSections = (): void => {
    sectionIndex.clear();
    const sections = document.querySelectorAll<HTMLDetailsElement>(
      'details[data-cutlab-mobile-collapse][id], details[data-cut-lab-lands-disclosure][id]'
    );
    sections.forEach(section => {
      const panel = section.closest<HTMLElement>('[role="tabpanel"]');
      const tab = getStepTabForPanel(panel);
      if (!tab && !alwaysAvailableSectionIds.has(section.id)) {
        return;
      }
      const step = tab ? Number(tab.dataset.cutLabStep) : null;
      const group = sectionIndex.get(step) ?? [];
      group.push(section);
      sectionIndex.set(step, group);
    });
  };

  const renderSectionGroups = (
    container: HTMLElement,
    tabs: HTMLButtonElement[],
    showStepHeadings: boolean,
    beforeJump?: () => void,
  ): void => {
    container.replaceChildren();
    for (const tab of [...tabs, null]) {
      const step = tab ? Number(tab.dataset.cutLabStep) : null;
      const sections = sectionIndex.get(step);
      if (!sections?.length) {
        continue;
      }

      const label = tab ? tab.getAttribute('aria-label') ?? tab.textContent?.trim() ?? '' : 'Always available';
      if (showStepHeadings || !tab) {
        const heading = document.createElement('p');
        heading.textContent = label;
        container.append(heading);
      }
      const list = document.createElement('ul');
      list.setAttribute('aria-label', label);
      for (const section of sections) {
        const item = document.createElement('li');
        const entry = document.createElement('button');
        entry.type = 'button';
        entry.textContent = section.querySelector(':scope > summary')?.textContent?.trim() ?? '';
        entry.setAttribute('aria-controls', section.id);
        if (tab) {
          entry.dataset.cutLabSectionStep = tab.dataset.cutLabStep;
          entry.disabled = tab.getAttribute('aria-disabled') === 'true';
        }
        entry.addEventListener('pointerdown', event => {
          // Native disabled buttons can still blur the focused element on pointer activation.
          if (entry.disabled) {
            event.preventDefault();
          }
        });
        entry.addEventListener('click', () => switchTabAndOpen(section.id, beforeJump));
        item.append(entry);
        list.append(item);
      }
      container.append(list);
    }
  };

  const renderSectionNavigation = (tab: HTMLButtonElement): void => {
    const navigation = document.querySelector<HTMLElement>('.cutlab-section-nav');
    if (navigation) {
      renderSectionGroups(navigation, [tab], false);
      navigation.hidden = navigation.childElementCount === 0;
    }
  };

  const attachSectionsSheet = (): void => {
    const opener = document.querySelector<HTMLButtonElement>('[data-cut-lab-sections-open]');
    const sheet = document.querySelector<HTMLDialogElement>('#cut-lab-sections');
    const close = sheet?.querySelector<HTMLButtonElement>('[data-cut-lab-sections-close]');
    const list = sheet?.querySelector<HTMLElement>('[data-cut-lab-sections-list]');
    if (!opener || !sheet || !close || !list) {
      return;
    }

    renderSectionGroups(list, getStepTabs(), true, () => sheet.close());
    opener.hidden = false;
    opener.addEventListener('click', () => {
      const activeStep = getSelectedStepTab()?.dataset.cutLabStep;
      const firstEntry = list.querySelector<HTMLButtonElement>(
        `[data-cut-lab-section-step="${activeStep}"]:enabled`
      );
      sheet.showModal();
      (firstEntry ?? close).focus();
    });

    const dismiss = (): void => {
      sheet.close();
      opener.focus({ preventScroll: true });
    };
    close.addEventListener('click', dismiss);
    sheet.addEventListener('cancel', event => {
      event.preventDefault();
      dismiss();
    });
    sheet.addEventListener('keydown', event => {
      if (event.key !== 'Tab') {
        return;
      }
      const entries = list.querySelectorAll<HTMLButtonElement>('button:enabled');
      const last = entries[entries.length - 1] ?? close;
      if (event.shiftKey ? document.activeElement === close : document.activeElement === last) {
        event.preventDefault();
        (event.shiftKey ? last : close).focus();
      }
    });
  };

  // Why: This is the single writer of step-panel hidden state, without collapse, ARIA or focus behavior.
  const setVisibleStepPanel = (step: number): boolean => {
    const panels = Array.from(document.querySelectorAll<HTMLElement>('[role="tabpanel"]'));
    const targetPanel = panels.find(panel => panel.id === `cut-lab-step-panel-${step}`);
    if (!targetPanel) {
      return false;
    }

    panels.forEach(panel => {
      panel.toggleAttribute('hidden', panel !== targetPanel);
    });
    return true;
  };

  const activateStepTab = (button: HTMLButtonElement, focusPanel: boolean): void => {
    const step = Number(button.dataset.cutLabStep);
    if (!Number.isInteger(step)) {
      return;
    }
    // Why: R2-1 keeps focus and selection separate concerns in a roving tablist; this function owns selection only.
    if (button.getAttribute('aria-disabled') === 'true') {
      return;
    }

    if (!setVisibleStepPanel(step)) {
      return;
    }
    const targetPanel = document.getElementById(`cut-lab-step-panel-${step}`) as HTMLElement;

    ensureStepHasOpenSection(step, targetPanel);

    getStepTabs().forEach(tab => {
      const isActive = tab === button;
      tab.setAttribute('aria-selected', isActive ? 'true' : 'false');
      tab.setAttribute('tabindex', isActive ? '0' : '-1');
      tab.classList.toggle('is-active', isActive);
    });
    renderSectionNavigation(button);
    updateStickyOffsets();

    if (focusPanel) {
      sectionJumpVersion++;
      stopWatchingJumpSpace?.();
      targetPanel.closest<HTMLElement>('.deck-history-results')?.style.removeProperty(jumpSpaceProperty);
      focusJumpTarget(targetPanel);
      scrollJumpTargetIntoView(targetPanel);
    }
  };

  const attachStepTabHandler = (): void => {
    const tablist = document.querySelector<HTMLElement>('.prompt-step-nav[role="tablist"]');
    if (!tablist) {
      return;
    }

    const selectedTab = getSelectedStepTab();
    if (!selectedTab) {
      return;
    }

    getStepTabs().forEach(tab => {
      tab.classList.toggle('is-active', tab === selectedTab);
    });
    const selectedStep = Number(selectedTab.dataset.cutLabStep);
    if (Number.isInteger(selectedStep) && setVisibleStepPanel(selectedStep)) {
      const selectedPanel = document.getElementById(`cut-lab-step-panel-${selectedStep}`) as HTMLElement;
      ensureStepHasOpenSection(selectedStep, selectedPanel);
      renderSectionNavigation(selectedTab);
      const landing = selectedPanel.hasAttribute('data-scroll-on-load')
        ? selectedPanel
        : selectedPanel.querySelector<HTMLElement>('[data-scroll-on-load]');
      if (landing) {
        // Wait for the selected panel to be laid out after the full-page POST.
        afterLayout(() => {
          if (getSelectedStepTab() === selectedTab) {
            focusJumpTarget(landing);
            landing.scrollIntoView({ behavior: 'instant', block: 'start' });
          }
        });
      }
    }
    tablist.addEventListener('click', event => {
      const target = event.target;
      const button = target instanceof HTMLElement
        ? target.closest<HTMLButtonElement>('button[data-cut-lab-step]')
        : null;
      if (!button || !tablist.contains(button)) {
        return;
      }

      if (button.type === 'submit') {
        return;
      }

      event.preventDefault();
      activateStepTab(button, true);
    });
    tablist.addEventListener('keydown', event => {
      const arrows = tablist.getAttribute('aria-orientation') === 'vertical'
        ? ['ArrowLeft', 'ArrowRight', 'ArrowUp', 'ArrowDown']
        : ['ArrowLeft', 'ArrowRight'];
      if (![...arrows, 'Home', 'End'].includes(event.key)) {
        return;
      }

      const enabledTabs = getStepTabs();
      const currentTab = event.target instanceof HTMLButtonElement ? event.target : null;
      const currentIndex = currentTab ? enabledTabs.indexOf(currentTab) : -1;
      if (currentIndex < 0 || enabledTabs.length === 0) {
        return;
      }

      event.preventDefault();
      const nextIndex = event.key === 'Home'
        ? 0
        : event.key === 'End'
          ? enabledTabs.length - 1
          : (currentIndex + (event.key === 'ArrowRight' || event.key === 'ArrowDown' ? 1 : -1) + enabledTabs.length) % enabledTabs.length;
      const nextTab = enabledTabs[nextIndex];
      nextTab.focus();
      activateStepTab(nextTab, false);
    });
  };

  const referenceRestoreKey = 'cut-lab-reference-restore';
  let activeReference: { section: HTMLElement; parent: Node; next: ChildNode | null; opener: HTMLElement; heading: HTMLElement | null; headingId: string | null; placeholder: HTMLElement; disclosures: { element: HTMLDetailsElement; open: boolean }[] } | null = null;

  const openReference = (section: HTMLElement, opener: HTMLElement): void => {
    const dialog = document.getElementById('cut-lab-reference');
    const body = dialog?.querySelector('[data-cut-lab-reference-body]');
    if (!(dialog instanceof HTMLDialogElement) || !body || !section.parentNode) return;
    if (activeReference) {
      // Why: Links inside a reference may open another section; keep the original visible opener.
      opener = activeReference.opener;
      returnReferenceSection();
    }
    // Apply the Plan accordion while the section can still reach its disclosure ancestors.
    if (section.closest(`#${planProfileId}, #${lockPoolId}`)) {
      openDisclosurePath(section, true);
    }
    const heading = section.querySelector<HTMLElement>('h2') ?? section.querySelector<HTMLElement>('summary');
    // Why: Keep the visible reference's footprint so browser scroll anchoring cannot move the page.
    const placeholder = document.createElement('div');
    placeholder.setAttribute('aria-hidden', 'true');
    placeholder.inert = true;
    placeholder.style.height = `${section.getBoundingClientRect().height}px`;
    placeholder.style.margin = window.getComputedStyle(section).margin;
    placeholder.style.boxSizing = 'border-box';
    section.before(placeholder);
    const disclosures = [section, ...section.querySelectorAll('details')]
      .filter((element): element is HTMLDetailsElement => element instanceof HTMLDetailsElement)
      .map(element => ({ element, open: element.open }));
    activeReference = { section, parent: section.parentNode, next: section.nextSibling, opener, heading, headingId: heading?.getAttribute('id') ?? null, placeholder, disclosures };
    if (heading) {
      heading.id ||= 'cut-lab-reference-heading';
      dialog.setAttribute('aria-labelledby', heading.id);
    }
    body.appendChild(section);
    if (section instanceof HTMLDetailsElement) section.open = true;
    section.querySelectorAll('details').forEach(details => { details.open = true; });
    if (!dialog.open) dialog.showModal();
  };

  const returnReferenceSection = (): HTMLElement | null => {
    if (!activeReference) return null;
    const { section, parent, next, opener, heading, headingId, placeholder, disclosures } = activeReference;
    disclosures.forEach(({ element, open }) => { element.open = open; });
    parent.insertBefore(section, next);
    placeholder.remove();
    if (heading) {
      if (headingId === null) heading.removeAttribute('id');
      else heading.id = headingId;
    }
    activeReference = null;
    return opener;
  };

  const attachReferenceHandler = (): void => {
    const dialog = document.getElementById('cut-lab-reference');
    if (!(dialog instanceof HTMLDialogElement)) return;
    activeReference = null;
    document.querySelectorAll<HTMLButtonElement>('[data-cut-lab-reference-open]').forEach(button => {
      button.addEventListener('click', () => {
        const section = document.getElementById(button.dataset.cutLabReferenceOpen ?? '');
        if (section) openReference(section, button);
      });
    });
    dialog.querySelectorAll<HTMLButtonElement>('[data-cut-lab-reference-close]').forEach(button => {
      button.addEventListener('click', () => dialog.close());
    });
    dialog.addEventListener('click', event => {
      if (event.target !== dialog) return;
      const rect = dialog.getBoundingClientRect();
      if (event.clientX < rect.left || event.clientX > rect.right || event.clientY < rect.top || event.clientY > rect.bottom) dialog.close();
    });
    dialog.addEventListener('close', () => {
      returnReferenceSection()?.focus({ preventScroll: true });
    });
  };

  const saveReferencePosition = (): void => {
    // Why: Storage can be denied; recalculation must still submit successfully.
    try {
      sessionStorage.setItem(referenceRestoreKey, JSON.stringify({ reference: activeReference?.section.id ?? null, scrollY: window.scrollY, savedAt: Date.now() }));
    } catch { /* Storage is optional. */ }
  };

  const restoreReferencePosition = (): void => {
    let saved: { reference: string | null; scrollY: number; savedAt: number };
    try {
      const value = sessionStorage.getItem(referenceRestoreKey);
      if (!value) return;
      saved = JSON.parse(value);
      if (!saved || !Number.isFinite(saved.scrollY)) return;
      if (!Number.isFinite(saved.savedAt) || Date.now() - saved.savedAt > 30_000) {
        sessionStorage.removeItem(referenceRestoreKey);
        return;
      }
    } catch { return; }
    // Why: deck-sync scrolls after two frames; two further frames make our restoration last.
    afterLayout(() => afterLayout(() => {
      window.scrollTo({ top: saved.scrollY, behavior: 'instant' });
      const section = saved.reference ? document.getElementById(saved.reference) : null;
      const opener = Array.from(document.querySelectorAll<HTMLElement>('[data-cut-lab-reference-open]'))
        .find(button => button.dataset.cutLabReferenceOpen === saved.reference)
        ?? Array.from(document.querySelectorAll<HTMLAnchorElement>('[data-cut-lab-jump-link]'))
          .find(link => link.getAttribute('href') === `#${saved.reference}`);
      if (section && opener) openReference(section, opener);
      try { sessionStorage.removeItem(referenceRestoreKey); } catch { /* Storage is optional. */ }
    }));
  };

  const updateStepOrientation = (): void => {
    const tablist = document.querySelector<HTMLElement>('.cutlab-step-rail [role="tablist"]');
    tablist?.setAttribute('aria-orientation', window.matchMedia('(min-width: 1024px)').matches ? 'vertical' : 'horizontal');
  };

  const handleAnchorJump = (link: HTMLAnchorElement, event: Event): void => {
    const hash = link.getAttribute('href');
    if (!hash || hash === '#') {
      return;
    }

    const target = document.getElementById(hash.slice(1));
    if (!(target instanceof HTMLElement)) {
      return;
    }

    event.preventDefault();
    const targetPanel = target.closest<HTMLElement>('[role="tabpanel"]');
    const currentPanel = link.closest('[role="tabpanel"]');
    const isReference = ['cut-lab-section-role-floors', 'cut-lab-section-structural', 'cut-lab-section-constraints'].includes(target.id);
    if (isReference || (targetPanel && targetPanel !== currentPanel)) {
      // Why: Even the competes hint opens a reference, preserving the current mode and scroll.
      openReference(target, link);
      return;
    }
    openDisclosurePath(target, true);
    scrollJumpTargetIntoView(target);
    focusJumpTarget(target);
    if (window.location.hash !== hash) {
      history.pushState(null, '', hash);
    }
  };

  const switchTabAndOpen = (targetId: string, beforeJump?: () => void): void => {
    const target = document.getElementById(targetId);
    if (!(target instanceof HTMLElement)) {
      return;
    }
    const panel = target.closest<HTMLElement>('[role="tabpanel"]');
    const tab = getStepTabForPanel(panel);
    if (tab?.getAttribute('aria-disabled') === 'true') {
      return;
    }
    beforeJump?.();
    if (tab && tab.getAttribute('aria-selected') !== 'true') {
      activateStepTab(tab, false);
    }
    openDisclosurePath(target, true);
    updateStickyOffsets();
    focusJumpTarget(target);
    scrollJumpTargetIntoView(target, true);
  };

  const attachAnchorNavHandler = (): void => {
    document.addEventListener('click', event => {
      const link = event.target instanceof Element
        ? event.target.closest<HTMLElement>('[data-cut-lab-tab-link]')
        : null;
      if (link) {
        event.preventDefault();
        const hash = link.getAttribute('href');
        if (hash?.startsWith('#') && hash !== '#') {
          switchTabAndOpen(hash.slice(1));
        }
      }
    });
    document.querySelectorAll<HTMLAnchorElement>('[data-cut-lab-jump-link][href^="#"]').forEach(link => {
      link.addEventListener('click', event => handleAnchorJump(link, event));
    });
  };

  const readScenarioIndex = (): ScenarioIndexEntry[] => {
    try {
      const storage = getLocalStorage();
      if (!storage) {
        return [];
      }

      const raw = storage.getItem(SCENARIO_INDEX_KEY);
      if (!raw) {
        return [];
      }

      const parsed = JSON.parse(raw) as unknown;
      if (!Array.isArray(parsed)) {
        return [];
      }

      return parsed
        .filter((entry): entry is Partial<ScenarioIndexEntry> => !!entry && typeof entry === 'object')
        .filter((entry): entry is ScenarioIndexEntry =>
          typeof entry.id === 'string'
          && typeof entry.name === 'string'
          && typeof entry.savedAt === 'string')
        .map(entry => ({
          id: entry.id,
          name: entry.name,
          savedAt: entry.savedAt,
        }));
    } catch {
      return [];
    }
  };

  const newScenarioId = (): string =>
    typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function'
      ? crypto.randomUUID()
      : `s-${Date.now()}-${Math.random().toString(36).slice(2)}`;

  const api: CutLabApi = {
    lockControlSelector,
    toDisplayCardName,
    computePackageCheckboxState(memberLocked: boolean[]): PackageCheckboxState {
      if (memberLocked.length === 0) {
        return 'unchecked';
      }

      const allLocked = memberLocked.every(value => value);
      if (allLocked) {
        return 'checked';
      }

      const allUnlocked = memberLocked.every(value => !value);
      return allUnlocked ? 'unchecked' : 'indeterminate';
    },

    hasRoleToken(roleList: string | null | undefined, role: string): boolean {
      const normalizedRole = role.trim().toLowerCase();
      if (normalizedRole === '') {
        return false;
      }

      return (roleList ?? '')
        .split(/\s+/)
        .map(token => token.trim().toLowerCase())
        .filter(token => token !== '')
        .includes(normalizedRole);
    },

    isLandRole(roleList: string | null | undefined): boolean {
      return api.hasRoleToken(roleList, 'lands');
    },

    filterPoolBySubtype(entries: CutLabSubtypeEntry[], query: string): CutLabSubtypeEntry[] {
      const normalizedQuery = normalizeAsciiCase(query.trim());
      if (normalizedQuery === '') {
        return [];
      }

      return entries.filter(entry =>
        normalizeAsciiCase(frontFaceTypeLine(entry.typeLine)).includes(normalizedQuery));
    },

    buildCutLabStateJson(snapshot: CutLabStateSnapshot): string {
      const normalizedSnapshot: CutLabStateSnapshot = {
        commander: snapshot.commander,
        pool: snapshot.pool.map(card => ({
          name: card.name,
          quantity: card.quantity,
          typeLine: card.typeLine,
          isCommander: card.isCommander,
          isLocked: card.isCommander ? true : card.isLocked,
          packageId: card.packageId,
        })),
        packages: snapshot.packages.map(pkg => ({
          id: pkg.id,
          name: pkg.name,
          locked: pkg.locked,
        })),
        decisions: snapshot.decisions ?? [],
        bracketScale: snapshot.bracketScale,
        baselineSnapshot: snapshot.baselineSnapshot,
        baselineRoleSource: snapshot.baselineRoleSource,
        intent: {
          primaryPlan: snapshot.intent.primaryPlan,
          secondaryPlan: snapshot.intent.secondaryPlan,
          planProfile: snapshot.intent.planProfile ?? null,
          bracket: snapshot.intent.bracket,
          playExperience: snapshot.intent.playExperience,
          includeSideboard: snapshot.intent.includeSideboard,
          includeMaybeboard: snapshot.intent.includeMaybeboard,
        },
        roleFloors: snapshot.roleFloors
          .filter(row => row.isUserSet)
          .map(row => ({
            role: row.role,
            floor: Math.trunc(row.floor),
            isUserSet: row.isUserSet,
          })),
        goalsCustomized: snapshot.goalsCustomized,
        goals: {
          commanderByTurn: Math.trunc(snapshot.goals.commanderByTurn),
          engineByTurn: Math.trunc(snapshot.goals.engineByTurn),
          representativeLineByTurn: Math.trunc(snapshot.goals.representativeLineByTurn),
        },
      };

      if ((snapshot.quantityAdjustments ?? []).length > 0) {
        normalizedSnapshot.quantityAdjustments = snapshot.quantityAdjustments ?? [];
      }

      if ((snapshot.roleOverrides ?? []).length > 0) {
        normalizedSnapshot.roleOverrides = snapshot.roleOverrides;
      }

      // Why: state-only POSTs need the original boards, printings and categories.
      if ((snapshot.originalEntries ?? []).length > 0) {
        normalizedSnapshot.originalEntries = snapshot.originalEntries;
      }

      return JSON.stringify(normalizedSnapshot);
    },

    saveScenario(name: string, stateJson: string): SaveScenarioResult {
      const trimmedName = name.trim();
      if (trimmedName === '') {
        return 'invalid';
      }

      const storage = getLocalStorage();
      if (!storage) {
        return 'disabled';
      }

      const index = readScenarioIndex();
      if (index.length >= MAX_SCENARIO_SLOTS) {
        return 'cap-reached';
      }

      const entry: ScenarioIndexEntry = {
        id: newScenarioId(),
        name: trimmedName,
        savedAt: new Date().toISOString(),
      };

      try {
        storage.setItem(getScenarioSlotKey(entry.id), markSavedBracketScale(stateJson));
        storage.setItem(SCENARIO_INDEX_KEY, JSON.stringify([...index, entry]));
        return 'ok';
      } catch (error) {
        try {
          storage.removeItem(getScenarioSlotKey(entry.id));
        } catch {
          // localStorage may be disabled or quota-limited; skip persistence silently.
        }

        return isQuotaExceededError(error) ? 'quota-exceeded' : 'disabled';
      }
    },

    listScenarios(): ScenarioIndexEntry[] {
      return readScenarioIndex();
    },

    loadScenario(id: string): string | null {
      try {
        const storage = getLocalStorage();
        if (!storage) {
          return null;
        }

        return storage.getItem(getScenarioSlotKey(id));
      } catch {
        return null;
      }
    },

    deleteScenario(id: string): boolean {
      try {
        const storage = getLocalStorage();
        if (!storage) {
          return false;
        }

        const index = readScenarioIndex();
        const nextIndex = index.filter(entry => entry.id !== id);
        if (nextIndex.length === index.length) {
          return false;
        }

        storage.removeItem(getScenarioSlotKey(id));
        storage.setItem(SCENARIO_INDEX_KEY, JSON.stringify(nextIndex));
        return true;
      } catch {
        return false;
      }
    },
  };

  root.DeckFlowCutLab = api;

  let pendingNewPackageTarget: PendingNewPackageTarget | null = null;
  let generatedPackageCounter = 0;
  let packageHandlersAttached = false;
  let decisionHandlersAttached = false;
  let restartRoundsHandlersAttached = false;
  let scenarioHandlersAttached = false;
  let whatifHandlersAttached = false;
  let planPanelHandlersAttached = false;
  let decisionSubmitInFlight = false;
  let serverPatchRevision = 0;
  let activeLockRefresh = false;
  let adjustSubmitInFlight = false;
  let whatifSubmitInFlight = false;
  let whatifPreviewGeneration = 0;
  let restoreInvalidatedPreview: (() => void) | null = null;
  let planApplySubmitInFlight = false;
  let roleOverrideSubmitInFlight = false;
  let activeMutationCount = 0;
  let restoreMutationLockControls: (() => void) | null = null;
  const isAnyCutLabMutationInFlight = (): boolean => activeMutationCount > 0;
  const isExclusiveMutationInFlight = (): boolean => roleOverrideSubmitInFlight || activeLockRefresh;
  let planApplyPendingChange = false;
  let hasPickedArchetype = false;
  let appliedArchetype: string | null = null;
  let planApplyChainStart: {
    archetype: string | null;
    goals: NonNullable<CutLabPatchResponse['appliedGoals']>;
    goalsCustomized: boolean | null;
  } | null = null;
  type CutLabArchetypeNotice = {
    appliedArchetype: string | null;
    priorArchetype: string | null;
    appliedGoals: CutLabPatchResponse['appliedGoals'];
    archetypeDefaultGoals: CutLabPatchResponse['archetypeDefaultGoals'];
    goalOutcome: CutLabPatchResponse['goalOutcome'];
    shouldSyncGoals: boolean;
    displayName: string;
  };
  let deferredArchetypeNotice: CutLabArchetypeNotice | null = null;
  let copyHandlersAttached = false;
  let cardModalHandlersAttached = false;
  let cardTextByCardNameCache: Record<string, CutLabCardTextEntry> | null = null;
  let activeModalCardName: string | null = null;
  let activeModalViewOnly = false;

  const getForm = (): HTMLFormElement | null =>
    document.querySelector<HTMLFormElement>('form[data-cache-key="cut-lab"]');

  const getCutLabDecideAction = (): string =>
    getForm()?.dataset.cutLabDecideAction?.trim() || '/cut-lab/decide';

  const getCutLabDecideApi = (): string =>
    getForm()?.dataset.cutLabDecideApi?.trim() || '/api/cut-lab/decide';

  const getRestartRoundsForm = (): HTMLFormElement | null =>
    document.querySelector<HTMLFormElement>('form[data-cut-lab-restart-rounds-form]');

  const getPlanApplySubmitButton = (): HTMLButtonElement | null =>
    document.querySelector<HTMLButtonElement>('[data-cut-lab-plan-apply-submit]');

  const getCutLabRefreshApi = (): string =>
    getForm()?.dataset.cutLabRefreshApi?.trim() || '/api/cut-lab/refresh';

  const getCutLabRestartRoundsApi = (): string =>
    getRestartRoundsForm()?.dataset.cutLabRestartRoundsApi?.trim() || cutLabRestartRoundsApiEndpoint;

  const getStateInput = (form: HTMLFormElement): HTMLInputElement | null =>
    form.querySelector<HTMLInputElement>('input[name="CutLabStateJson"]');

  const getPlanPanelRoot = (): HTMLElement | null =>
    document.querySelector<HTMLElement>('[data-cut-lab-plan-panel]');

  const getPlanPanelCheckboxes = (name: 'PlanStrategies' | 'PlanThemes'): HTMLInputElement[] =>
    Array.from(document.querySelectorAll<HTMLInputElement>(`[data-cut-lab-plan-panel] input[name="${name}"]`));

  const getDecisionStateInputs = (): HTMLInputElement[] =>
    Array.from(document.querySelectorAll<HTMLInputElement>('input[name="CutLabStateJson"]'));

  // Why: display order must never leak into snapshots, package members, or other state-derived UI.
  const getPoolRows = (): HTMLTableRowElement[] =>
    Array.from(document.querySelectorAll<HTMLTableRowElement>('tr[data-cut-lab-card]'))
      .sort((left, right) => Number(left.dataset.cutLabPoolIndex ?? 0) - Number(right.dataset.cutLabPoolIndex ?? 0));

  const getAlphabeticalPoolRows = (): HTMLTableRowElement[] =>
    getPoolRows().sort((left, right) => Number(left.dataset.cutLabSortOrder ?? 0) - Number(right.dataset.cutLabSortOrder ?? 0));

  const getSubtypeSearchInput = (): HTMLInputElement | null =>
    document.querySelector<HTMLInputElement>('input[data-cut-lab-subtype-search]');

  const getSubtypeResults = (): HTMLDivElement | null =>
    document.querySelector<HTMLDivElement>('[data-cut-lab-subtype-results]');

  const getCutRoundsSection = (): HTMLElement | null =>
    document.getElementById('cut-lab-section-cut-rounds');

  const getStickyRound = (): HTMLElement | null =>
    document.querySelector<HTMLElement>('[data-cut-lab-sticky-round]');

  const getStickyLocked = (): HTMLElement | null =>
    document.querySelector<HTMLElement>('[data-cut-lab-sticky-locked]');

  const getStickyCurrent = (): HTMLElement | null =>
    document.querySelector<HTMLElement>('[data-cut-lab-sticky-current]');

  const getStickyRemaining = (): HTMLElement | null =>
    document.querySelector<HTMLElement>('[data-cut-lab-sticky-remaining]');

  const getStickyAccepted = (): HTMLElement | null =>
    document.querySelector<HTMLElement>('[data-cut-lab-sticky-accepted]');

  const getStickyTargetDeckSize = (): number => {
    const rawValue = document.querySelector<HTMLElement>('[data-cut-lab-sticky-target]')?.dataset.cutLabStickyTarget;
    const parsedValue = rawValue ? Number.parseInt(rawValue, 10) : Number.NaN;
    return Number.isFinite(parsedValue) ? parsedValue : 100;
  };

  const updateProgressFill = (currentCount: number, targetDeckSize: number): void => {
    const fill = document.querySelector<HTMLElement>('[data-cut-lab-progress-fill]');
    const progressBar = fill?.parentElement;
    const percentage = targetDeckSize <= 0 ? 0 : Math.max(0, Math.min(100, (currentCount * 100) / targetDeckSize));

    if (fill) {
      fill.style.width = `${percentage}%`;
    }

    if (progressBar instanceof HTMLElement) {
      progressBar.setAttribute('aria-valuenow', `${currentCount}`);
    }
  };

  const getExportStepTab = (): HTMLButtonElement | null =>
    getStepTabById(5);

  const getBuildExportSubmit = (): HTMLButtonElement | null =>
    document.querySelector<HTMLButtonElement>('#cut-lab-export-form button[type="submit"]');

  const getExportCountStatus = (): HTMLElement | null =>
    document.querySelector<HTMLElement>('[data-cut-lab-export-count]');

  const getRoundBanner = (): HTMLElement | null =>
    document.querySelector<HTMLElement>('.cutlab-round-banner');

  const getProposalCard = (): HTMLDivElement | null =>
    document.querySelector<HTMLDivElement>('.cutlab-proposal');

  let lastRailOffset: number | undefined;
  let lastPinnedOffset: number | undefined;

  const updateStickyOffsets = (): void => {
    const rail = document.querySelector<HTMLElement>('.cutlab-workspace .cutlab-step-rail');
    const railStyle = rail ? window.getComputedStyle(rail) : null;
    // Why: The desktop rail is also sticky, but sits beside the content with a top inset.
    const railSticksAboveContent = railStyle?.position === 'sticky' && railStyle.top === '0px';
    const railOffset = rail && railSticksAboveContent ? Math.ceil(rail.getBoundingClientRect().height) : 0;
    const root = document.documentElement;
    const cutBar = document.querySelector<HTMLElement>('.cutlab-sticky-bar[data-cut-lab-sticky-target]');
    const pinnedOffset = railOffset + Math.floor(getStickyBarHeight(cutBar));

    if (railOffset !== lastRailOffset) {
      root.style.setProperty('--cutlab-rail-offset', `${railOffset}px`);
      lastRailOffset = railOffset;
    }
    if (pinnedOffset !== lastPinnedOffset) {
      root.style.setProperty('--cutlab-pinned-offset', `${pinnedOffset}px`);
      lastPinnedOffset = pinnedOffset;
    }
  };

  const getLockedOvershootAdvisory = (): HTMLDivElement | null =>
    document.querySelector<HTMLDivElement>('[data-cut-lab-locked-overshoot-advisory]');

  const getCutsMadeDetails = (): HTMLDetailsElement | null =>
    document.querySelector<HTMLDetailsElement>('details.cutlab-cuts-made');

  const getCutsMadeSection = (): HTMLElement | null => {
    const markedSection = document.querySelector<HTMLElement>('[data-cut-lab-cuts-made-section]');
    if (markedSection) {
      return markedSection;
    }

    const section = getCutsMadeDetails()?.closest<HTMLElement>('section.result-panel') ?? null;
    section?.setAttribute('data-cut-lab-cuts-made-section', 'true');
    return section;
  };

  const getStructuralFindingsSection = (): HTMLElement | null =>
    document.querySelector<HTMLElement>('[data-cut-lab-structural-findings]');

  const getStructuralFindingsBody = (): HTMLDivElement | null =>
    document.querySelector<HTMLDivElement>('[data-cut-lab-structural-findings-body]');

  const getErrorBanner = (): HTMLElement | null =>
    document.querySelector<HTMLElement>('.error-banner');

  const getPackageContainers = (): HTMLDivElement[] =>
    Array.from(document.querySelectorAll<HTMLDivElement>('[data-cut-lab-package-id]'));

  const getRoleLockButtons = (): HTMLButtonElement[] =>
    Array.from(document.querySelectorAll<HTMLButtonElement>('[data-cut-lab-lock-role]'));

  const getFloorLockButtons = (): HTMLButtonElement[] =>
    Array.from(document.querySelectorAll<HTMLButtonElement>('[data-cut-lab-floor-lock-role]'));

  const roleKeyOf = (button: HTMLElement): string =>
    button.dataset.cutLabFloorLockRole ?? button.dataset.cutLabLockRole ?? '';

  const getTypeGroupLockedCounts = (): HTMLElement[] =>
    Array.from(document.querySelectorAll<HTMLElement>('[data-cut-lab-type-locked]'));

  const getRoleGroupChips = (cardName: string): HTMLElement[] =>
    Array.from(document.querySelectorAll<HTMLElement>(`[data-cut-lab-chip-card="${cssEscape(cardName)}"]`));

  const getCardModal = (): HTMLDialogElement | null =>
    document.getElementById('cutlab-card-modal') as HTMLDialogElement | null;

  const getCardModalTitle = (): HTMLElement | null =>
    document.getElementById('cutlab-card-modal-title');

  const getCardModalMeta = (): HTMLElement | null =>
    document.querySelector<HTMLElement>('[data-cutlab-modal-meta]');

  const getCardModalOracle = (): HTMLElement | null =>
    document.querySelector<HTMLElement>('[data-cutlab-modal-oracle]');

  const getCardModalCombo = (): HTMLElement | null =>
    document.querySelector<HTMLElement>('[data-cutlab-modal-combo]');

  const getCardModalCastability = (): HTMLElement | null =>
    document.querySelector<HTMLElement>('[data-cutlab-modal-castability]');

  const getCardModalActions = (): HTMLElement | null =>
    document.querySelector<HTMLElement>('.cutlab-card-modal__actions');

  const getCardModalLockButton = (): HTMLButtonElement | null =>
    document.querySelector<HTMLButtonElement>('[data-cutlab-modal-lock]');

  const getLandDisclosure = (): HTMLDetailsElement | null =>
    document.querySelector<HTMLDetailsElement>('[data-cut-lab-lands-disclosure]');

  const getLandDisclosureText = (): HTMLElement | null =>
    document.querySelector<HTMLElement>('[data-cut-lab-lands-text]');

  const getFloorRows = (): CutLabFloorDomRow[] =>
    Array.from(document.querySelectorAll<HTMLTableRowElement>('tr[data-cut-lab-floor-row]'))
      .map(row => {
        const input = row.querySelector<HTMLInputElement>('input[data-cut-lab-floor]');
        return input ? { row, input } : null;
      })
      .filter((entry): entry is CutLabFloorDomRow => entry !== null);

  const getGoalInput = (goalKey: string): HTMLInputElement | null =>
    document.querySelector<HTMLInputElement>(`input[data-cut-lab-goal="${cssEscape(goalKey)}"]`);

  const syncGoalRow = (input: HTMLInputElement): void => {
    const row = input.closest('.cutlab-goal-row');
    const label = row?.querySelector<HTMLElement>('[data-cut-lab-goal-turn]');
    if (!row || !label) return;

    const turn = input.value;
    label.textContent = label.textContent?.replace(/\S+$/u, turn || '—') ?? '';
    const turnChanged = label.dataset.cutLabGoalTurn !== turn;
    row.querySelectorAll<HTMLElement>('[data-cut-lab-goal-metric]').forEach(metric => {
      metric.hidden = turnChanged;
    });
  };

  const getScenarioNameInput = (): HTMLInputElement | null =>
    document.querySelector<HTMLInputElement>('input[data-cut-lab-scenario-name]');

  const getScenarioList = (): HTMLElement | null =>
    document.querySelector<HTMLElement>('[data-cut-lab-scenario-list]');

  const getScenarioStatus = (): HTMLElement | null =>
    document.querySelector<HTMLElement>('[data-cut-lab-scenario-status]');

  const getSessionFileInput = (): HTMLInputElement | null =>
    document.querySelector<HTMLInputElement>('input[data-cut-lab-session-file]');

  const getWhatifForm = (): HTMLFormElement | null =>
    document.querySelector<HTMLFormElement>('form[data-cut-lab-whatif-form]');

  const getWhatifCardOutSelect = (): HTMLSelectElement | null =>
    document.querySelector<HTMLSelectElement>('select[data-cut-lab-whatif-card-out]');

  const getWhatifCardInSelect = (): HTMLSelectElement | null =>
    document.querySelector<HTMLSelectElement>('select[data-cut-lab-whatif-card-in]');

  const getWhatifPreviewContainer = (): HTMLElement | null =>
    document.querySelector<HTMLElement>('[data-cut-lab-whatif-preview]');

  const getWhatifSelection = (): HTMLElement | null =>
    document.querySelector<HTMLElement>('[data-cut-lab-whatif-selection]');

  const getWhatifDeltaBody = (): HTMLTableSectionElement | null =>
    document.querySelector<HTMLTableSectionElement>('[data-cut-lab-whatif-delta-body]');

  const getQuantityTunerSection = (): HTMLElement | null =>
    document.querySelector<HTMLElement>('section.cutlab-tuner');

  const getQuantityTunerBody = (): HTMLTableSectionElement | null =>
    getQuantityTunerSection()?.querySelector<HTMLTableSectionElement>('tbody') ?? null;

  const getAddBasicForm = (): HTMLFormElement | null =>
    getQuantityTunerSection()?.querySelector<HTMLFormElement>('form.cutlab-tuner__add-basic[data-cut-lab-adjust-form]') ?? null;

  const getAddBasicSelect = (): HTMLSelectElement | null =>
    document.querySelector<HTMLSelectElement>('[data-cut-lab-add-basic-select]');

  const getWhatifPreviewButton = (): HTMLButtonElement | null =>
    document.querySelector<HTMLButtonElement>('[data-cut-lab-whatif-preview-submit]');

  const getWhatifKeepButton = (): HTMLButtonElement | null =>
    document.querySelector<HTMLButtonElement>('[data-cut-lab-whatif-keep-submit]');

  const getWhatifDiscardButton = (): HTMLButtonElement | null =>
    document.querySelector<HTMLButtonElement>('[data-cut-lab-whatif-discard]');

  const getDeckInputSourceSelect = (): HTMLSelectElement | null =>
    document.querySelector<HTMLSelectElement>('#cut-lab-input-source');

  const getDeckUrlInput = (): HTMLInputElement | null =>
    document.querySelector<HTMLInputElement>('#cut-lab-deck-url');

  const getDeckTextInput = (): HTMLTextAreaElement | null =>
    document.querySelector<HTMLTextAreaElement>('#cut-lab-deck-text');

  const getLockCheckbox = (row: HTMLTableRowElement): HTMLInputElement | null =>
    row.querySelector<HTMLInputElement>('input[data-cut-lab-lock-card]');

  const getPackageSelect = (row: HTMLTableRowElement): HTMLSelectElement | null =>
    row.querySelector<HTMLSelectElement>('select[data-cut-lab-package-card]');

  const getPoolFilterContainer = (): HTMLDivElement | null =>
    document.querySelector<HTMLDivElement>('#cut-lab-section-lock-pool .cutlab-pool-filter');

  const getPoolSearchInput = (): HTMLInputElement | null =>
    getPoolFilterContainer()?.querySelector<HTMLInputElement>('input.cutlab-pool-search') ?? null;

  const getPoolMatchCount = (): HTMLElement | null =>
    getPoolFilterContainer()?.querySelector<HTMLElement>('.cutlab-pool-match-count') ?? null;

  const getPoolEmptyRow = (): HTMLTableRowElement | null =>
    document.querySelector<HTMLTableRowElement>('#cut-lab-section-lock-pool tr.cutlab-pool-empty-row');

  const getPoolFilterRows = (): HTMLTableRowElement[] =>
    Array.from(document.querySelectorAll<HTMLTableRowElement>('#cut-lab-section-lock-pool tr[data-cut-lab-card]'));

  const getPackageToggle = (container: Element): HTMLInputElement | null =>
    container.querySelector<HTMLInputElement>('input[data-cut-lab-package-toggle]');

  const findPackageContainer = (packageId: string): HTMLDivElement | null =>
    document.querySelector<HTMLDivElement>(`[data-cut-lab-package-id="${cssEscape(packageId)}"]`);

  const getPackageName = (packageId: string): string => {
    const container = findPackageContainer(packageId);
    return container?.dataset.cutLabPackageName ?? packageId;
  };

  const cssEscape = (value: string): string => {
    if (typeof CSS !== 'undefined' && typeof CSS.escape === 'function') {
      return CSS.escape(value);
    }

    return value.replace(/["\\]/g, '\\$&');
  };

  const parseRowQuantity = (row: HTMLTableRowElement): number => {
    const datasetQuantity = row.dataset.cutLabQuantity?.trim() ?? '';
    if (datasetQuantity !== '') {
      const parsedQuantity = Number.parseInt(datasetQuantity, 10);
      if (!Number.isNaN(parsedQuantity)) {
        return parsedQuantity;
      }
    }

    const cardCell = row.querySelector<HTMLTableCellElement>('td[data-label="Card"] strong');
    const text = cardCell?.textContent?.trim() ?? '';
    const match = /^(\d+)\s×/.exec(text);
    if (!match) {
      return 1;
    }

    const parsed = Number.parseInt(match[1], 10);
    return Number.isNaN(parsed) ? 1 : parsed;
  };

  const buildPoolIndex = () => {
    const rows = getPoolRows();
    const entries = new Map(rows.map(row => {
      const checkbox = getLockCheckbox(row);
      return [row, {
        name: row.dataset.cutLabCard ?? '',
        checkbox,
        isLocked: checkbox?.checked ?? false,
        quantity: parseRowQuantity(row),
        packageId: getPackageSelect(row)?.value,
      }] as const;
    }));
    const chipsByCardName = new Map<string, HTMLElement[]>();
    document.querySelectorAll<HTMLElement>('[data-cut-lab-chip-card]').forEach(chip => {
      const name = chip.dataset.cutLabChipCard ?? '';
      const chips = chipsByCardName.get(name) ?? [];
      chips.push(chip);
      chipsByCardName.set(name, chips);
    });
    const lockedQuantityByCard = new Map<string, number>();
    const lockedQuantityByRole = new Map<string, number>();
    entries.forEach((entry, row) => {
      if (!entry.isLocked) return;
      lockedQuantityByCard.set(entry.name, (lockedQuantityByCard.get(entry.name) ?? 0) + entry.quantity);
      (row.dataset.cutLabRole ?? '').split(/\s+/).map(token => token.trim()).filter(token => token !== '').forEach(role => {
        lockedQuantityByRole.set(role, (lockedQuantityByRole.get(role) ?? 0) + entry.quantity);
      });
    });
    return { rows, entries, chipsByCardName, lockedQuantityByCard, lockedQuantityByRole };
  };

  const updateLockedCountChip = (index = buildPoolIndex()): void => {
    getFloorRows().forEach(({ row }) => {
      const label = row.querySelector<HTMLElement>('[data-cut-lab-floor-locked-label]');
      if (label) {
        label.textContent = `${index.lockedQuantityByRole.get(row.dataset.cutLabFloorRow ?? '') ?? 0} locked`;
      }
    });
    const rows = index.rows;
    const poolCount = rows.reduce((total, row) => total + index.entries.get(row)!.quantity, 0);
    let hasNonCommanderLock = false;
    const lockedCount = rows.reduce((total, row) => {
      const checkbox = index.entries.get(row)!.checkbox;
      if (checkbox?.checked && row.dataset.cutLabCommander !== 'true') {
        hasNonCommanderLock = true;
      }
      return checkbox?.checked ? total + index.entries.get(row)!.quantity : total;
    }, 0);
    getStepTabById(2)
      ?.classList.toggle('is-complete', appliedArchetype !== null || hasNonCommanderLock);
    const lockCallout = document.querySelector<HTMLElement>('[data-cut-lab-lock-callout]');
    if (lockCallout) {
      lockCallout.hidden = hasNonCommanderLock;
    }
    const summaryText = `${poolCount} cards in pool · ${lockedCount} locked`;
    const summary = document.querySelector<HTMLElement>('[data-cut-lab-lock-count]');
    const poolStickySummary = document.querySelector<HTMLElement>('[data-cut-lab-pool-sticky-count]');
    const stickyLocked = getStickyLocked();

    // Why: this chip mirrors the imported protected pool (commander-inclusive) and does not
    // re-sum after adjust-path quantity tuning; the sticky bar owns that live working-list total.
    if (summary) {
      summary.textContent = summaryText;
    }

    if (poolStickySummary) {
      poolStickySummary.textContent = summaryText;
    }

    if (stickyLocked) {
      stickyLocked.textContent = `${lockedCount} locked`;
    }

    const constraintsLockedCount = document.querySelector<HTMLElement>('[data-cut-lab-constraints-locked-count]');
    if (constraintsLockedCount) {
      constraintsLockedCount.textContent = `${lockedCount}`;
    }
  };

  const getSelectedPoolFilter = (): 'all' | 'locked' | 'unlocked' => {
    const selected = getPoolFilterContainer()
      ?.querySelector<HTMLInputElement>('input[name="CutLabPoolFilter"]:checked')
      ?.value;
    return selected === 'locked' || selected === 'unlocked' ? selected : 'all';
  };

  const updatePoolFilterState = (index = buildPoolIndex()): void => {
    const filterContainer = getPoolFilterContainer();
    if (!filterContainer) {
      return;
    }

    const rows = index.rows.filter(row => row.closest('#cut-lab-section-lock-pool'));
    const selectedFilter = getSelectedPoolFilter();
    const searchTerm = normalizeAsciiCase(getPoolSearchInput()?.value.trim() ?? '');
    let visibleCount = 0;

    rows.forEach(row => {
      const checkbox = index.entries.get(row)!.checkbox;
      const cardName = normalizeAsciiCase(row.dataset.cutLabCard ?? '');
      const matchesLockedState = selectedFilter === 'all'
        || (selectedFilter === 'locked' && (checkbox?.checked ?? false))
        || (selectedFilter === 'unlocked' && !(checkbox?.checked ?? false));
      const matchesSearch = searchTerm === '' || cardName.includes(searchTerm)
        || toDisplayCardName(cardName).includes(searchTerm);
      const isVisible = matchesLockedState && matchesSearch;
      row.hidden = !isVisible;
      if (isVisible) {
        visibleCount++;
      }
    });

    const totalCount = rows.length;
    const matchCount = getPoolMatchCount();
    if (matchCount) {
      matchCount.textContent = `Showing ${visibleCount} of ${totalCount} cards`;
    }

    const emptyRow = getPoolEmptyRow();
    if (emptyRow) {
      emptyRow.hidden = visibleCount !== 0;
    }
  };

  const parseIntegerAttribute = (element: HTMLElement, name: string, fallback: number): number => {
    const rawValue = element.dataset[name] ?? '';
    const parsed = Number.parseInt(rawValue, 10);
    return Number.isNaN(parsed) ? fallback : parsed;
  };

  const clampFloorValue = (input: HTMLInputElement): number => {
    const min = input.min === '' ? 0 : Number.parseInt(input.min, 10);
    const max = input.max === '' ? Number.MAX_SAFE_INTEGER : Number.parseInt(input.max, 10);
    const parsed = Number.parseInt(input.value, 10);
    const fallback = Number.isNaN(parsed) ? min : parsed;
    const clamped = Math.min(Math.max(fallback, min), max);
    input.value = `${clamped}`;
    return clamped;
  };

  const clampGoalValue = (input: HTMLInputElement, fallback: number): number => {
    const min = input.min === '' ? 1 : Number.parseInt(input.min, 10);
    const max = input.max === '' ? Number.MAX_SAFE_INTEGER : Number.parseInt(input.max, 10);
    const parsed = Number.parseInt(input.value, 10);
    const attributeValue = input.getAttribute('value')?.trim() ?? '';
    const attributeParsed = Number.parseInt(attributeValue, 10);
    const resolvedFallback = Number.isNaN(attributeParsed) ? fallback : attributeParsed;
    const normalized = Number.isNaN(parsed) ? resolvedFallback : parsed;
    const clamped = Math.min(Math.max(normalized, min), max);
    input.value = `${clamped}`;
    return clamped;
  };

  const tryReadSerializedState = (cache?: {
    raw?: string;
    state: Partial<CutLabStateSnapshot> | null;
  }): Partial<CutLabStateSnapshot> | null => {
    const form = getForm();
    const stateInput = form ? getStateInput(form) : null;
    const raw = stateInput?.value.trim() ?? '';
    if (cache && cache.raw === raw) {
      return cache.state;
    }
    let state: Partial<CutLabStateSnapshot> | null = null;
    if (raw !== '') {
      try {
        const parsed = JSON.parse(raw) as unknown;
        state = parsed && typeof parsed === 'object' ? parsed as Partial<CutLabStateSnapshot> : null;
      } catch {
        // Invalid hidden state is treated as absent.
      }
    }
    if (cache) {
      cache.raw = raw;
      cache.state = state;
    }
    return state;
  };

  const setFloorUserSetState = (row: HTMLTableRowElement, isUserSet: boolean): void => {
    row.dataset.cutLabFloorUserSet = isUserSet ? 'true' : 'false';

    const defaultLabel = row.querySelector<HTMLElement>('[data-cut-lab-floor-source-default]');
    const adjustedBadge = row.querySelector<HTMLElement>('[data-cut-lab-floor-adjusted-badge]');
    const resetButton = row.querySelector<HTMLElement>('[data-cut-lab-floor-reset]');

    defaultLabel?.classList.toggle('hidden', isUserSet);
    adjustedBadge?.classList.toggle('hidden', !isUserSet);
    resetButton?.classList.toggle('hidden', !isUserSet);
  };

  const updateFloorRowMarker = (row: HTMLTableRowElement, floor: number): void => {
    const inPoolCount = parseIntegerAttribute(row, 'cutLabFloorCount', 0);
    const marker = row.querySelector<HTMLElement>('[data-cut-lab-floor-at-marker]');
    if (!marker) {
      return;
    }

    const atFloor = inPoolCount <= floor + 1;
    marker.classList.toggle('hidden', !atFloor);
    marker.textContent = '· at floor';
  };

  const refreshResolvedFloors = (resolvedFloors: CutLabFloorRow[]): void => {
    const rowsByRole = new Map(getFloorRows().map(({ row }) => [row.dataset.cutLabFloorRow, row]));

    resolvedFloors.forEach(floor => {
      const row = rowsByRole.get(floor.roleKey);
      if (!row) {
        return;
      }

      const lockedLabel = row.querySelector<HTMLElement>('[data-cut-lab-floor-locked-label]');
      if (lockedLabel) {
        lockedLabel.textContent = `${floor.lockedCount ?? 0} locked`;
      }
      row.dataset.cutLabFloorCount = `${floor.inPoolCount}`;
      row.dataset.cutLabFloorDefault = `${floor.defaultValue}`;
      const countLabel = row.querySelector<HTMLElement>('[data-cut-lab-floor-count-label]');
      const bracketCell = row.querySelector<HTMLElement>('td[data-label="Bracket"]');
      const commanderCell = row.querySelector<HTMLElement>('td[data-label="Commander"]');
      const defaultLabel = row.querySelector<HTMLElement>('[data-cut-lab-floor-source-default]');
      const resetButton = row.querySelector<HTMLButtonElement>('[data-cut-lab-floor-reset]');
      const input = row.querySelector<HTMLInputElement>('input[data-cut-lab-floor]');

      if (countLabel) {
        countLabel.textContent = `${floor.inPoolCount} in pool`;
      }
      if (bracketCell) {
        bracketCell.textContent = `${floor.bracketValue}`;
      }
      if (commanderCell) {
        commanderCell.textContent = floor.commanderDisplay;
      }
      if (defaultLabel) {
        defaultLabel.textContent = floor.sourceLabel;
        defaultLabel.title = floor.sourceDetail;
      }
      if (resetButton) {
        resetButton.dataset.cutLabFloorDefault = `${floor.defaultValue}`;
      }
      if (input) {
        input.value = `${floor.floor}`;
      }

      setFloorUserSetState(row, floor.isUserSet);
      updateFloorRowMarker(row, floor.floor);

      const planDeltaBadge = row.querySelector<HTMLElement>('[data-cut-lab-floor-plan-delta-badge]');
      if (floor.planDelta > 0) {
        if (planDeltaBadge) {
          planDeltaBadge.textContent = `+${floor.planDelta} from plan`;
        } else {
          const badge = document.createElement('span');
          badge.className = 'kb-chip cutlab-floor-badge--plan-delta';
          badge.dataset.cutLabFloorPlanDeltaBadge = '';
          badge.textContent = `+${floor.planDelta} from plan`;
          resetButton?.before(badge);
        }
      } else {
        planDeltaBadge?.remove();
      }
    });
  };

  const setRoleLockButtonState = (button: HTMLButtonElement, isPressed: boolean): void => {
    button.classList.toggle('is-selected', isPressed);
    button.setAttribute('aria-pressed', isPressed ? 'true' : 'false');
    if (button.hasAttribute('data-cut-lab-floor-lock-role')) {
      const action = isPressed ? 'Unlock all' : 'Lock all';
      button.textContent = action;
      button.setAttribute('aria-label', `${action} ${button.dataset.cutLabFloorLockLabel ?? ''} from Role floors`);
    }
  };

  const getLockableRoleCheckboxes = (roleKey: string, rows = getPoolRows()): HTMLInputElement[] =>
    rows.filter(row => api.hasRoleToken(row.dataset.cutLabRole, roleKey))
      .map(row => getLockCheckbox(row))
      .filter((checkbox): checkbox is HTMLInputElement => checkbox !== null && !checkbox.disabled);

  const areAllLocked = (checkboxes: HTMLInputElement[]): boolean =>
    checkboxes.length > 0 && checkboxes.every(checkbox => checkbox.checked);

  const syncRoleLockButtons = (index = buildPoolIndex()): void => {
    const allLockedByRole = new Map<string, boolean>();
    [...getRoleLockButtons(), ...getFloorLockButtons()].forEach(button => {
      const roleKey = roleKeyOf(button);
      if (roleKey === '') {
        return;
      }

      let allLocked = allLockedByRole.get(roleKey);
      if (allLocked === undefined) {
        const lockableMembers = index.rows.filter(row => api.hasRoleToken(row.dataset.cutLabRole, roleKey))
          .map(row => index.entries.get(row)!.checkbox)
          .filter((checkbox): checkbox is HTMLInputElement => checkbox !== null && !checkbox.disabled);
        allLocked = areAllLocked(lockableMembers);
        allLockedByRole.set(roleKey, allLocked);
      }
      setRoleLockButtonState(button, allLocked);
    });
  };

  const syncRoleGroupLockState = (index = buildPoolIndex()): void => {
    const lockedQuantityByRole = index.lockedQuantityByRole;

    index.rows.forEach(row => {
      const cardName = row.dataset.cutLabCard ?? '';
      const checkbox = index.entries.get(row)!.checkbox;
      const isLocked = checkbox?.checked ?? false;

      (index.chipsByCardName.get(cardName) ?? []).forEach(chip => {
        chip.classList.toggle('cutlab-role-chip--locked', isLocked);
        if (chip instanceof HTMLButtonElement) {
          chip.setAttribute('aria-pressed', isLocked ? 'true' : 'false');
        }
      });


    });

    document.querySelectorAll<HTMLElement>('[data-cut-lab-group-locked]').forEach(count => {
      const roleKey = count.dataset.cutLabGroupLocked ?? '';
      if (roleKey === '') {
        return;
      }

      count.textContent = `${lockedQuantityByRole.get(roleKey) ?? 0}`;
    });

    getTypeGroupLockedCounts().forEach(count => {
      const group = count.closest('details.cutlab-role-group');
      if (!group) {
        return;
      }

      const cardNames = new Set(
        Array.from(group.querySelectorAll<HTMLElement>('[data-cut-lab-chip-card]'))
          .map(chip => chip.dataset.cutLabChipCard ?? '')
          .filter(cardName => cardName !== ''),
      );
      const lockedQuantity = Array.from(cardNames)
        .reduce((total, name) => total + (index.lockedQuantityByCard.get(name) ?? 0), 0);
      count.textContent = `${lockedQuantity}`;
    });
  };

  const buildSnapshotFromDom = (index = buildPoolIndex(), readState = tryReadSerializedState): CutLabStateSnapshot => {
    const rows = index.rows;
    const persistedState = readState();
    const persistedGoals = persistedState?.goals;
    // Why: Goal edits count as customization whenever a snapshot differs from persisted goals.
    const goals = {
      commanderByTurn: clampGoalValue(getGoalInput('commander') ?? document.createElement('input'), 3),
      engineByTurn: clampGoalValue(getGoalInput('engine') ?? document.createElement('input'), 2),
      representativeLineByTurn: clampGoalValue(getGoalInput('representative-line') ?? document.createElement('input'), 4),
    };
    const goalsChanged = persistedGoals != null && !goalsEqual(goals, persistedGoals);
    const selectedCommander = document.querySelector<HTMLSelectElement>('select[name="SelectedCommander"]');
    const commanderFromRow = rows.find(row => row.dataset.cutLabCommander === 'true')?.dataset.cutLabCard ?? '';
    const bracketInput = document.querySelector<HTMLInputElement>('input[name="Bracket"]:checked');
    const bracketValue = bracketInput?.value.trim() ?? '';
    // Why: Phase 8 removed the PrimaryPlan/SecondaryPlan textareas from the intake form, but an
    // in-flight legacy session may still carry non-empty values for them in persisted state.
    // readNamedFieldValue would return '' for an absent control, silently wiping those legacy
    // values on the next round trip. Preserve the persisted value whenever the control itself is
    // absent from the DOM, and only read live from the DOM when the control still exists (PLPR-01).
    const primaryPlanField = document.querySelector<HTMLInputElement | HTMLTextAreaElement>('[name="PrimaryPlan"]');
    const secondaryPlanField = document.querySelector<HTMLInputElement | HTMLTextAreaElement>('[name="SecondaryPlan"]');
    const primaryPlan = primaryPlanField ? primaryPlanField.value : (persistedState?.intent?.primaryPlan ?? '');
    const secondaryPlanRaw: string | null = secondaryPlanField
      ? secondaryPlanField.value
      : (persistedState?.intent?.secondaryPlan ?? null);

    return {
      commander: commanderFromRow || selectedCommander?.value.trim() || '',
      pool: rows.map(row => {
        const checkbox = index.entries.get(row)!.checkbox;
        const select = getPackageSelect(row);

        return {
          name: row.dataset.cutLabCard ?? '',
          quantity: index.entries.get(row)!.quantity,
          typeLine: row.dataset.cutLabTypeLine ?? '',
          isCommander: row.dataset.cutLabCommander === 'true',
          isLocked: checkbox?.checked ?? false,
          packageId: normalizePackageId(select?.value ?? ''),
        };
      }),
      packages: getPackageContainers().map(container => {
        const toggle = getPackageToggle(container);
        return {
          id: container.dataset.cutLabPackageId ?? '',
          name: container.dataset.cutLabPackageName ?? '',
          locked: toggle?.checked ?? false,
        };
      }),
      decisions: Array.isArray(persistedState?.decisions) ? persistedState.decisions : [],
      quantityAdjustments: Array.isArray(persistedState?.quantityAdjustments) ? persistedState.quantityAdjustments : [],
      originalEntries: Array.isArray(persistedState?.originalEntries) ? persistedState.originalEntries : [],
      roleOverrides: Array.isArray(persistedState?.roleOverrides) ? persistedState.roleOverrides : [],
      bracketScale: persistedState === null ? DECEMBER_2026_BRACKET_SCALE : persistedState.bracketScale,
      baselineSnapshot: persistedState?.baselineSnapshot,
      baselineRoleSource: persistedState?.baselineRoleSource,
      intent: {
        primaryPlan,
        secondaryPlan: secondaryPlanRaw === '' ? null : secondaryPlanRaw,
        // Why: the plan panel lives outside this form (D-1's explicit-apply design), so there is
        // no DOM control to read the checked profile from here. Carry the last-applied profile
        // forward from persisted state so a reprocess submission (new deck text, changed
        // bracket/experience) does not silently wipe or reset it.
        planProfile: persistedState?.intent?.planProfile ?? null,
        bracket: bracketValue === '' ? null : Number.parseInt(bracketValue, 10),
        playExperience: readCheckedValue('PlayExperience'),
        includeSideboard: readCheckedBoolean('IncludeSideboard'),
        includeMaybeboard: readCheckedBoolean('IncludeMaybeboard'),
      },
      roleFloors: getFloorRows()
        .filter(({ row }) => row.dataset.cutLabFloorUserSet === 'true')
        .map(({ row, input }) => ({
          role: input.dataset.cutLabFloor ?? '',
          floor: clampFloorValue(input),
          isUserSet: true,
        })),
      goals,
      goalsCustomized: goalsChanged || persistedState?.goalsCustomized,
    };
  };

  const readCheckedValue = (name: string): string => {
    const element = document.querySelector<HTMLInputElement>(`input[name="${name}"]:checked`);
    return element?.value ?? '';
  };

  const readCheckedBoolean = (name: string): boolean =>
    document.querySelector<HTMLInputElement>(`input[name="${name}"]`)?.checked ?? false;

  const normalizePackageId = (packageId: string): string | null => {
    const trimmed = packageId.trim();
    if (trimmed === '' || trimmed === newPackageOptionValue) {
      return null;
    }

    return trimmed;
  };

  const writeStateToHiddenInput = (serializedState?: string): void => {
    const form = getForm();
    if (!form) {
      return;
    }
    if (form.dataset.cutLabPreserveSubmittedState === 'true') {
      return;
    }

    const stateInput = getStateInput(form);
    if (!stateInput) {
      return;
    }

    stateInput.value = serializedState ?? api.buildCutLabStateJson(buildSnapshotFromDom());
  };

  const writeDecisionStateToHiddenInputs = (serializedState: string): void => {
    const form = getForm();
    const mainStateInput = form ? getStateInput(form) : null;
    if (mainStateInput) {
      mainStateInput.value = serializedState;
    }

    getDecisionStateInputs().forEach(input => {
      input.value = serializedState;
    });
  };

  const getDecisionInput = (form: HTMLFormElement): HTMLInputElement | null =>
    form.querySelector<HTMLInputElement>('input[name="Decision"]');

  const getCardNameInput = (form: HTMLFormElement): HTMLInputElement | null =>
    form.querySelector<HTMLInputElement>('input[name="CardName"]');

  const getRoundKeyInput = (form: HTMLFormElement): HTMLInputElement | null =>
    form.querySelector<HTMLInputElement>('input[name="RoundKey"]');

  const getDeltaInput = (form: HTMLFormElement): HTMLInputElement | null =>
    form.querySelector<HTMLInputElement>('input[name="Delta"]');

  const getIsAddedBasicInput = (form: HTMLFormElement): HTMLInputElement | null =>
    form.querySelector<HTMLInputElement>('input[name="IsAddedBasic"]');

  const getAntiForgeryToken = (form: HTMLFormElement): string =>
    form.querySelector<HTMLInputElement>(`input[name="${cutLabAntiForgeryFieldName}"]`)?.value ?? '';

  const isDecisionForm = (form: HTMLFormElement): boolean => {
    const decision = getDecisionInput(form)?.value.trim().toLowerCase();
    return isCutLabDecisionAction(decision);
  };

  const isAdjustForm = (form: HTMLFormElement): boolean =>
    form.hasAttribute('data-cut-lab-adjust-form');

  const isRestartRoundsForm = (form: HTMLFormElement): boolean =>
    form.hasAttribute('data-cut-lab-restart-rounds-form');

  const deltaClassFor = (direction: CutLabMetricDirection): string => {
    switch (direction) {
      case 'Up':
        return 'cutlab-delta__value--up';
      case 'Down':
        return 'cutlab-delta__value--down';
      default:
        return 'cutlab-delta__value--none';
    }
  };

  const glyphFor = (direction: CutLabMetricDirection): string => {
    switch (direction) {
      case 'Up':
        return '▲';
      case 'Down':
        return '▼';
      default:
        return '';
    }
  };

  const formatCardValue = (value: number): string => {
    const rounded = Math.round(Math.abs(value));
    return `${rounded} card${rounded === 1 ? '' : 's'}`;
  };

  const formatMetricValue = (value: number, unit: CutLabMetricUnit): string =>
    unit === 'Cards' ? formatCardValue(value) : `${value.toFixed(1)}%`;

  const formatDeltaToken = (delta: number, unit: CutLabMetricUnit): string =>
    formatMetricValue(Math.abs(delta), unit);

  const directionVerbFor = (direction: CutLabMetricDirection): string =>
    direction === 'Down' ? 'lowers' : 'raises';

  const createTextElement = <T extends keyof HTMLElementTagNameMap>(
    tagName: T,
    className: string,
    text: string,
  ): HTMLElementTagNameMap[T] => {
    const element = document.createElement(tagName);
    if (className !== '') {
      element.className = className;
    }

    element.textContent = text;
    return element;
  };

  const isAsciiDigit = (character: string): boolean =>
    character >= '0' && character <= '9';

  const isValidManaValueSuffix = (value: string): boolean => {
    let index = 0;
    while (index < value.length && isAsciiDigit(value[index])) {
      index++;
    }

    if (index === 0) {
      return false;
    }

    if (index === value.length) {
      return true;
    }

    if (value[index] !== '.') {
      return false;
    }

    const fractionalStart = ++index;
    while (index < value.length && isAsciiDigit(value[index])) {
      index++;
    }

    const fractionalDigits = index - fractionalStart;
    return index === value.length && fractionalDigits >= 1 && fractionalDigits <= 2;
  };

  const getEvidenceCandidates = () =>
    getPoolRows()
      .map(row => {
        const cardName = row.dataset.cutLabCard?.trim() ?? '';
        const checkbox = getLockCheckbox(row);
        return cardName !== '' && checkbox && !checkbox.disabled ? { cardName, normalizedName: normalizeAsciiCase(cardName), checkbox } : null;
      })
      .filter((match): match is { cardName: string; normalizedName: string; checkbox: HTMLInputElement } => match !== null)
      .sort((left, right) => right.cardName.length - left.cardName.length);

  const findLockablePoolCardForEvidence = (
    evidence: string,
    matches: ReturnType<typeof getEvidenceCandidates>,
  ): { cardName: string; checkbox: HTMLInputElement } | null => {
    const normalizedEvidence = normalizeAsciiCase(evidence);
    return matches.find(({ normalizedName: normalizedCardName }) => {
      if (normalizedEvidence === normalizedCardName) {
        return true;
      }

      const manaValuePrefix = `${normalizedCardName} · mv `;
      return normalizedEvidence.startsWith(manaValuePrefix)
        && isValidManaValueSuffix(normalizedEvidence.slice(manaValuePrefix.length));
    }) ?? null;
  };

  const getComboBadgeText = (comboBadge: { badgeState: 'CompletePiece' | 'NeedsPartner'; context: string }): string =>
    comboBadge.badgeState === 'CompletePiece' ? 'Combo piece' : toDisplayCardName(comboBadge.context);

  const getComboBadgeClassName = (comboBadge: { badgeState: 'CompletePiece' | 'NeedsPartner'; context: string }): string =>
    comboBadge.badgeState === 'CompletePiece'
      ? 'cutlab-combo-badge cutlab-combo-badge--complete'
      : 'cutlab-combo-badge cutlab-combo-badge--near';

  const appendComboBadge = (
    button: HTMLButtonElement,
    comboBadgeByCardName: Record<string, { badgeState: 'CompletePiece' | 'NeedsPartner'; context: string }>,
    cardName: string,
  ): void => {
    const comboBadge = comboBadgeByCardName[cardName];
    if (!comboBadge) {
      return;
    }

    button.appendChild(createTextElement('span', getComboBadgeClassName(comboBadge), getComboBadgeText(comboBadge)));
  };

  const createLockableCardChip = (label: string, cardName: string, isLocked: boolean): HTMLButtonElement => {
    const className = `kb-chip cutlab-role-chip${isLocked ? ' cutlab-role-chip--locked' : ''}`;
    const chip = createTextElement('button', className, toDisplayCardName(label));
    chip.type = 'button';
    chip.dataset.cutlabCardOpen = cardName;
    chip.dataset.cutLabChipCard = cardName;
    chip.setAttribute('aria-pressed', isLocked ? 'true' : 'false');
    return chip;
  };

  const createStructuralEvidenceChip = (
    evidence: string,
    matches: ReturnType<typeof getEvidenceCandidates>,
    comboBadgeByCardName: Record<string, { badgeState: 'CompletePiece' | 'NeedsPartner'; context: string }>,
  ): HTMLElement => {
    const match = findLockablePoolCardForEvidence(evidence, matches);
    if (!match) return createTextElement('span', 'kb-chip', toDisplayCardName(evidence));

    const button = createLockableCardChip(evidence, match.cardName, match.checkbox.checked);
    appendComboBadge(button, comboBadgeByCardName, match.cardName);
    return button;
  };

  const toLookup = <T>(source: Record<string, T> | null | undefined): Record<string, T> =>
    Object.assign(Object.create(null), source);

  const getCardTextData = (): Record<string, CutLabCardTextEntry> => {
    if (cardTextByCardNameCache) {
      return cardTextByCardNameCache;
    }

    const dataElement = document.getElementById('cutlab-card-text-data');
    if (!dataElement) {
      cardTextByCardNameCache = toLookup<CutLabCardTextEntry>(null);
      return cardTextByCardNameCache;
    }

    try {
      const parsed = JSON.parse(dataElement.textContent ?? '') as unknown;
      cardTextByCardNameCache = toLookup(parsed && typeof parsed === 'object' ? parsed as Record<string, CutLabCardTextEntry> : null);
    } catch {
      cardTextByCardNameCache = toLookup<CutLabCardTextEntry>(null);
    }

    return cardTextByCardNameCache;
  };

  const syncCardTextComboContexts = (
    comboBadgeByCardName: Record<string, { badgeState: 'CompletePiece' | 'NeedsPartner'; context: string }>,
  ): void => {
    const cardTextData = getCardTextData();
    Object.keys(comboBadgeByCardName).forEach(cardName => {
      const existing = cardTextData[cardName] ?? {};
      existing.comboContext = comboBadgeByCardName[cardName].context;
      cardTextData[cardName] = existing;
    });
  };

  const syncCardTextData = (cardTextByCardName: Record<string, CutLabCardTextEntry> | undefined): void => {
    if (!cardTextByCardName) {
      return;
    }

    const cardTextData = getCardTextData();
    Object.entries(cardTextByCardName).forEach(([cardName, entry]) => {
      // Provenance is reconciled only from the patch's authoritative map.
      const { tagRoleKeys: _tagRoleKeys, ...cardText } = entry;
      cardTextData[cardName] = {
        ...(cardTextData[cardName] ?? {}),
        ...cardText,
      };
    });
  };

  const getCardRowByName = (cardName: string): HTMLTableRowElement | null =>
    document.querySelector<HTMLTableRowElement>(`tr[data-cut-lab-card="${cssEscape(cardName)}"]`);

  const getCardMetaLine = (entry: CutLabCardTextEntry | null): string => {
    if (!entry) {
      return '';
    }

    const metaParts: string[] = [];
    if (entry.typeLine?.trim()) {
      metaParts.push(entry.typeLine.trim());
    }

    if (entry.manaCost?.trim()) {
      metaParts.push(entry.manaCost.trim());
    }

    const power = entry.power?.trim();
    const toughness = entry.toughness?.trim();
    if (power && toughness) {
      metaParts.push(`${power}/${toughness}`);
    }

    const printingParts: string[] = [];
    if (entry.setCode?.trim()) {
      printingParts.push(entry.setCode.trim());
    }

    if (entry.collectorNumber?.trim()) {
      printingParts.push(`#${entry.collectorNumber.trim()}`);
    }

    if (printingParts.length > 0) {
      metaParts.push(printingParts.join(' '));
    }

    return metaParts.join(' · ');
  };

  const ensureCardModalLockButton = (): HTMLButtonElement | null => {
    const existing = getCardModalLockButton();
    if (existing) {
      return existing;
    }

    const actions = getCardModalActions();
    if (!actions) {
      return null;
    }

    const closeButton = actions.querySelector<HTMLElement>('[data-cutlab-modal-close]');
    const lockButton = document.createElement('button');
    lockButton.type = 'button';
    lockButton.className = 'cutlab-card-modal__button cutlab-card-modal__button--lock';
    lockButton.dataset.cutlabModalLock = '';
    lockButton.dataset.cutLabLockControl = '';
    lockButton.textContent = 'Lock';
    actions.insertBefore(lockButton, closeButton);
    return lockButton;
  };

  const syncCardModalLockButton = (cardName: string, viewOnly: boolean): void => {
    if (viewOnly) {
      getCardModalLockButton()?.remove();
      return;
    }

    const lockButton = ensureCardModalLockButton();
    if (!lockButton) {
      return;
    }

    const row = getCardRowByName(cardName);
    const checkbox = row ? getLockCheckbox(row) : null;
    if (!checkbox) {
      lockButton.disabled = true;
      lockButton.textContent = 'Unavailable';
      return;
    }

    if (checkbox.disabled) {
      lockButton.disabled = true;
      lockButton.textContent = 'Locked';
      return;
    }

    lockButton.disabled = false;
    lockButton.textContent = checkbox.checked ? 'Unlock' : 'Lock';
  };

  const getCardCastabilityLine = (entry: CutLabCardTextEntry | null): string => {
    if (!entry || typeof entry.cmc !== 'number' || typeof entry.castPercent !== 'number') {
      return '';
    }

    return `CMC ${entry.cmc} · Cast by turn ${entry.cmc}: ${Math.round(entry.castPercent)}% at your current pool size`;
  };

  type RoleOption = { value: string; text: string };
  let roleOptionsCache: RoleOption[] | null = null;
  // Why: "+ More…" expands the suggestion row in place; the state is per modal open, not per card render.
  let roleSuggestionsExpanded = false;

  const getRoleOptions = (): RoleOption[] => {
    if (roleOptionsCache) return roleOptionsCache;
    try {
      const pairs = JSON.parse(document.querySelector('[data-cut-lab-role-options]')?.textContent ?? '[]') as string[][];
      roleOptionsCache = pairs.map(([value, text]) => ({ value, text }));
    } catch {
      roleOptionsCache = [];
    }
    return roleOptionsCache;
  };
  let roleLabelsCache: Record<string, string> | null = null;

  const getRoleLabels = (): Record<string, string> => {
    if (roleLabelsCache) return roleLabelsCache;
    try {
      roleLabelsCache = JSON.parse(document.querySelector('[data-cut-lab-role-labels]')?.textContent ?? '{}') as Record<string, string>;
    } catch {
      roleLabelsCache = {};
    }
    return roleLabelsCache;
  };

  const getTagRoleKeys = (entry?: CutLabCardTextEntry): string[] =>
    entry?.tagRoleKeys?.split(',').filter(Boolean) ?? [];

  const renderModalRoleBlock = (cardName: string, viewOnly: boolean): void => {
    const entry = getCardTextData()[cardName];
    const block = getCardModal()?.querySelector<HTMLElement>('[data-cut-lab-role-block]');
    if (!block) return;
    const keys = (entry?.roleKeys ?? '').split(/\s+/).filter(Boolean);
    const editable = !viewOnly && entry?.roleEditable === 'true';
    block.hidden = keys.length === 0;
    const form = block.querySelector<HTMLFormElement>('form');
    if (form) form.hidden = !editable || block.hidden;
    const roleOptions = getRoleOptions();
    const availableOptions = roleOptions.filter(option => !keys.includes(option.value) && !(entry?.roleLand === 'true' && option.value === 'ramp'));
    const labels = getRoleLabels();
    const tagRoleKeys = getTagRoleKeys(entry);
    const chips = block.querySelector<HTMLElement>('[data-cut-lab-role-chips]');
    const tagHelp = block.querySelector('[data-cut-lab-role-tag-help]');
    tagHelp?.remove();
    const explanations = document.createElement('div');
    explanations.dataset.cutLabRoleTagHelp = '';
    chips?.replaceChildren();
    keys.forEach(key => {
      const label = labels[key] ?? key;
      const chip = createTextElement('li', 'kb-chip', label);
      if (tagRoleKeys.includes(key)) {
        chip.classList.add('cutlab-role-chip--tag');
        chip.append(' · tags');
        const explanation = `"${label}" comes from Scryfall oracle tags, not DeckFlow's rules. Remove it if it's wrong.`;
        explanations.append(createTextElement('p', 'cutlab-role-tag-help', explanation));
      }
      if (key === 'lands') {
        chip.append(createTextElement('span', 'sr-only', ' (fixed)'));
      }
      if (editable && roleOptions.some(option => option.value === key)) {
        const remove = document.createElement('button');
        remove.type = 'button'; remove.dataset.cutLabRoleRemove = key;
        remove.setAttribute('aria-label', `Remove ${label} role`); remove.textContent = '×';
        remove.addEventListener('click', () => { void submitRoleEdit({ cardName, role: key, operation: 'Remove' }, remove); });
        chip.append(remove);
      }
      chips?.append(chip);
    });
    if (explanations.childElementCount > 0) {
      (chips?.closest('.cutlab-role-editor') ?? chips)?.after(explanations);
    }
    const suggestions = block.querySelector<HTMLElement>('[data-cut-lab-role-suggestions]');
    suggestions?.replaceChildren();
    if (editable && suggestions) {
      const hasMore = availableOptions.length > MaxSuggestedRoles;
      const visibleOptions = hasMore && !roleSuggestionsExpanded ? availableOptions.slice(0, MaxSuggestedRoles) : availableOptions;
      visibleOptions.forEach(option => {
        const button = createTextElement('button', 'kb-chip cutlab-role-suggestion', `+ ${option.text}`);
        button.setAttribute('type', 'button');
        button.dataset.cutLabRoleSuggest = option.value;
        button.setAttribute('aria-label', `Add ${option.text} role`);
        button.addEventListener('click', () => { void submitRoleEdit({ cardName, role: option.value, operation: 'Add' }, button); });
        suggestions.append(button);
      });
      if (hasMore) {
        const more = createTextElement('button', 'kb-chip cutlab-role-suggestion', roleSuggestionsExpanded ? 'Show fewer' : '+ More…');
        more.setAttribute('type', 'button');
        more.dataset.cutLabRoleMore = '';
        more.setAttribute('aria-expanded', String(roleSuggestionsExpanded));
        more.addEventListener('click', () => {
          roleSuggestionsExpanded = !roleSuggestionsExpanded;
          renderModalRoleBlock(cardName, viewOnly);
          block.querySelector<HTMLButtonElement>('[data-cut-lab-role-more]')?.focus();
        });
        suggestions.append(more);
      }
    }
    const cardInput = block.querySelector<HTMLInputElement>('[data-cut-lab-role-override-card]');
    if (cardInput) cardInput.value = cardName;
    const reset = block.querySelector<HTMLButtonElement>('[data-cut-lab-role-reset]');
    if (reset) reset.hidden = !editable || entry?.roleEdited !== 'true';
  };

  const openCardModal = (cardName: string, viewOnly: boolean = false): void => {
    const dialog = getCardModal();
    const title = getCardModalTitle();
    const oracle = getCardModalOracle();
    if (!dialog || !title || !oracle) {
      return;
    }

    const originInput = dialog.querySelector<HTMLInputElement>('[data-cut-lab-role-origin-step]');
    if (originInput) {
      const selectedTab = getSelectedStepTab();
      originInput.value = roleOriginByStep.get(Number(selectedTab?.dataset.cutLabStep)) ?? 'Plan';
    }
    const roleBlock = dialog.querySelector<HTMLElement>('[data-cut-lab-role-block]');
    roleSuggestionsExpanded = false;
    if (activeModalCardName !== cardName) {
      const status = roleBlock?.querySelector<HTMLElement>('[data-cut-lab-role-status]');
      if (status) status.textContent = '';
    }
    activeModalCardName = cardName;
    activeModalViewOnly = viewOnly;
    const entry = getCardTextData()[cardName] ?? null;
    const metaLine = getCardMetaLine(entry);
    const oracleText = entry?.oracleText?.trim() ?? '';
    const comboText = entry?.comboContext?.trim() ?? '';
    const castabilityText = getCardCastabilityLine(entry);
    const meta = getCardModalMeta();
    const combo = getCardModalCombo();
    const castability = getCardModalCastability();

    title.textContent = toDisplayCardName(cardName);
    if (meta) {
      meta.textContent = metaLine;
      meta.hidden = metaLine === '';
    }

    if (castability) {
      castability.textContent = castabilityText;
      castability.hidden = castabilityText === '';
    }

    oracle.textContent = oracleText !== '' ? oracleText : 'No card text available.';

    if (combo) {
      combo.textContent = toDisplayCardName(comboText);
      combo.hidden = comboText === '';
    }

    renderModalRoleBlock(cardName, viewOnly);

    syncCardModalLockButton(cardName, viewOnly);

    if (!dialog.hasAttribute('open')) {
      try {
        dialog.showModal();
      } catch {
        return;
      }
    }
  };

  const createCardOpenButton = (cardName: string, className: string): HTMLButtonElement => {
    const button = document.createElement('button');
    button.type = 'button';
    button.className = className;
    button.dataset.cutlabCardOpen = cardName;
    button.textContent = toDisplayCardName(cardName);
    return button;
  };

  const createPoolCardChip = (entry: CutLabSubtypeEntry): HTMLElement => {
    if (entry.isCommander) {
      const chip = createTextElement('span', 'kb-chip cutlab-lock-badge--commander', toDisplayCardName(entry.name));
      chip.dataset.cutlabCardOpen = entry.name;
      chip.dataset.cutLabChipCard = entry.name;
      return chip;
    }

    return createLockableCardChip(entry.name, entry.name, entry.isLocked);
  };

  const getPoolSubtypeEntries = (): CutLabSubtypeEntry[] =>
    getAlphabeticalPoolRows()
      .filter(row => row.hasAttribute('data-cut-lab-type-line'))
      .map(row => {
        const name = row.dataset.cutLabCard?.trim() ?? '';
        const typeLine = row.dataset.cutLabTypeLine?.trim() ?? '';
        if (name === '' || typeLine === '') {
          return null;
        }

        const checkbox = getLockCheckbox(row);
        return {
          name,
          typeLine,
          isLocked: checkbox?.checked ?? false,
          isCommander: row.dataset.cutLabCommander === 'true',
        } satisfies CutLabSubtypeEntry;
      })
      .filter((entry): entry is CutLabSubtypeEntry => entry !== null);

  const renderSubtypeSearchResults = (): void => {
    const results = getSubtypeResults();
    const searchInput = getSubtypeSearchInput();
    if (!results || !searchInput) {
      return;
    }

    const query = searchInput.value.trim();
    if (query === '') {
      results.replaceChildren();
      return;
    }

    const matches = api.filterPoolBySubtype(getPoolSubtypeEntries(), query);
    if (matches.length === 0) {
      results.replaceChildren(...[
        createTextElement('p', 'cutlab-subtype-results__empty', `No cards match '${query}'.`),
      ]);
      return;
    }

    const summary = createTextElement('p', 'cutlab-subtype-results__summary', `${query} · ${formatCountLabel(matches.length, 'card', 'cards')}`);
    const chips = document.createElement('div');
    chips.className = 'kb-chip-area__chips';
    matches.forEach(entry => {
      chips.appendChild(createPoolCardChip(entry));
    });

    results.replaceChildren(...[summary, chips]);
  };

  const formatScenarioSavedAt = (savedAt: string): string => {
    const parsed = new Date(savedAt);
    return Number.isNaN(parsed.getTime()) ? savedAt : parsed.toLocaleString();
  };

  const renderScenarioStatus = (message: string): void => {
    const status = getScenarioStatus();
    if (!status) {
      return;
    }

    status.textContent = message;
  };

  const renderScenarioList = (): void => {
    const list = getScenarioList();
    if (!list) {
      return;
    }

    const scenarios = api.listScenarios();
    if (scenarios.length === 0) {
      list.replaceChildren(...[
        createTextElement('p', 'cutlab-scenarios__empty prompt-size-note', 'No saved scenarios yet.'),
      ]);
      return;
    }

    list.replaceChildren(...scenarios.map(scenario => {
      const row = document.createElement('div');
      row.className = 'cutlab-scenarios__item';

      const copy = document.createElement('div');
      copy.className = 'cutlab-scenarios__copy';
      copy.appendChild(createTextElement('strong', 'cutlab-scenarios__name', scenario.name));

      const timestamp = document.createElement('time');
      timestamp.className = 'prompt-size-note cutlab-scenarios__saved-at';
      timestamp.dateTime = scenario.savedAt;
      timestamp.textContent = formatScenarioSavedAt(scenario.savedAt);
      copy.appendChild(timestamp);

      const actions = document.createElement('div');
      actions.className = 'cutlab-scenarios__actions';

      const loadButton = document.createElement('button');
      loadButton.type = 'button';
      loadButton.className = 'run-button';
      loadButton.dataset.cutLabScenarioLoad = scenario.id;
      loadButton.textContent = 'Load';

      const deleteButton = document.createElement('button');
      deleteButton.type = 'button';
      deleteButton.className = 'clear-cache-button';
      deleteButton.dataset.cutLabScenarioDelete = scenario.id;
      deleteButton.textContent = 'Delete';

      actions.append(loadButton, deleteButton);
      row.append(copy, actions);
      return row;
    }));
  };

  const isPortableSessionState = (value: unknown): value is { pool?: unknown; version?: unknown } => {
    if (!value || typeof value !== 'object' || Array.isArray(value)) {
      return false;
    }

    const state = value as { pool?: unknown; version?: unknown };
    return Array.isArray(state.pool) || typeof state.version === 'number' || typeof state.version === 'string';
  };

  const restoreSessionFromStateJson = (stateJson: string): void => {
    const form = getForm();
    const stateInput = form ? getStateInput(form) : null;
    if (!form || !stateInput) {
      return;
    }

    stateInput.value = stateJson;
    form.dataset.cutLabPreserveSubmittedState = 'true';
    const deckInputSource = getDeckInputSourceSelect();
    if (deckInputSource) {
      deckInputSource.value = 'PasteText';
    }

    const deckUrlInput = getDeckUrlInput();
    if (deckUrlInput) {
      deckUrlInput.value = '';
    }

    const deckTextInput = getDeckTextInput();
    if (deckTextInput) {
      deckTextInput.value = '';
    }

    try {
      // Why: the main Cut Lab form always renders data-cache-key; this literal only guards
      // unexpected markup drift so scenario-load cleanup still targets the default storage slot.
      const formCacheKey = form.dataset.cacheKey?.trim() || 'cut-lab';
      form.dataset.skipPersistence = 'true';
      window.sessionStorage.removeItem(`decksync-form-state-${formCacheKey}`);
      window.sessionStorage.removeItem(`decksync-form-state-${formCacheKey}:savedAt`);
    } catch {
      // Why: deck-sync persists intake form-state in sessionStorage; clear it (and skip re-persist)
      // so the scenario-load page reflects only the server-restored session.
    }

    try {
      if (typeof root.DeckFlow?.clearLastDeck === 'function') {
        root.DeckFlow.clearLastDeck();
      }
    } catch {
      // Why: scenario load should not rehydrate stale pasted deck input from client cache.
    }

    renderScenarioStatus('Scenario loaded. Rebuilding Cut Lab…');
    form.requestSubmit();
  };

  const markWorkingSessionSaved = (stateJson: string): void => {
    writeDecisionStateToHiddenInputs(stateJson);
    document.querySelectorAll('[data-cut-lab-legacy-bracket-scale="true"]').forEach(notice => {
      const banner = notice.closest('.warning-banner');
      notice.remove();
      if (banner && !banner.querySelector('li')) {
        banner.remove();
      }
    });
  };

  const downloadPortableSession = (): void => {
    if (typeof Blob !== 'function' || typeof URL.createObjectURL !== 'function' || typeof URL.revokeObjectURL !== 'function') {
      renderScenarioStatus('This browser cannot download session files here.');
      return;
    }

    const snapshot = buildSnapshotFromDom();
    if (snapshot.pool.length === 0) {
      renderScenarioStatus('Build or load a Cut Lab session first.');
      return;
    }

    const slug = toSlug(getForm()?.dataset.cutLabDeckName ?? '') || toSlug(snapshot.pool
      .filter(card => card.isCommander)
      .map(card => card.name)
      .join(' '));
    const stateJson = api.buildCutLabStateJson({ ...snapshot, bracketScale: DECEMBER_2026_BRACKET_SCALE });
    const stamp = new Date();
    const timestamp = [
      stamp.getFullYear().toString(),
      String(stamp.getMonth() + 1).padStart(2, '0'),
      String(stamp.getDate()).padStart(2, '0'),
    ].join('') + '-'
      + [
        String(stamp.getHours()).padStart(2, '0'),
        String(stamp.getMinutes()).padStart(2, '0'),
        String(stamp.getSeconds()).padStart(2, '0'),
      ].join('');

    const blob = new Blob([stateJson], { type: 'application/json' });
    const objectUrl = URL.createObjectURL(blob);
    const anchor = document.createElement('a');
    anchor.href = objectUrl;
    anchor.download = `cutlab-${slug || 'session'}-${timestamp}.json`;
    anchor.style.display = 'none';
    document.body.appendChild(anchor);
    anchor.click();
    markWorkingSessionSaved(stateJson);
    anchor.remove();
    URL.revokeObjectURL(objectUrl);
    renderScenarioStatus('Session file downloaded.');
  };

  const readPortableSessionFileText = (file: File): Promise<string> => {
    if (typeof file.text === 'function') {
      return file.text();
    }

    if (typeof FileReader !== 'function') {
      return Promise.reject(new Error('file-reader-unavailable'));
    }

    return new Promise((resolve, reject) => {
      const reader = new FileReader();
      reader.onerror = () => {
        reject(new Error('file-read-failed'));
      };
      reader.onload = () => {
        resolve(typeof reader.result === 'string' ? reader.result : '');
      };
      reader.readAsText(file);
    });
  };

  const loadPortableSessionFile = async (input: HTMLInputElement): Promise<void> => {
    const file = input.files?.[0];
    if (!file) {
      renderScenarioStatus('Choose a session file first.');
      return;
    }

    if (typeof file.text !== 'function' && typeof FileReader !== 'function') {
      renderScenarioStatus('This browser cannot read session files here.');
      input.value = '';
      return;
    }

    let text = '';
    try {
      text = await readPortableSessionFileText(file);
    } catch {
      renderScenarioStatus('Unable to read that session file.');
      input.value = '';
      return;
    }

    let parsed: unknown;
    try {
      parsed = JSON.parse(text);
    } catch {
      renderScenarioStatus('That file isn\'t a Cut Lab session.');
      input.value = '';
      return;
    }

    if (!isPortableSessionState(parsed)) {
      renderScenarioStatus('That file isn\'t a Cut Lab session.');
      input.value = '';
      return;
    }

    input.value = '';
    restoreSessionFromStateJson(text);
  };

  const saveCurrentScenario = (): void => {
    const nameInput = getScenarioNameInput();
    const form = getForm();
    const stateInput = form ? getStateInput(form) : null;
    if (!nameInput || !form || !stateInput) {
      return;
    }

    writeStateToHiddenInput();
    const result = api.saveScenario(nameInput.value, stateInput.value);
    switch (result) {
      case 'ok':
        nameInput.value = '';
        renderScenarioList();
        markWorkingSessionSaved(markSavedBracketScale(stateInput.value));
        renderScenarioStatus('Scenario saved.');
        break;
      case 'cap-reached':
      case 'quota-exceeded':
        renderScenarioStatus('Delete a scenario first (max 20).');
        break;
      case 'disabled':
        renderScenarioStatus('Your browser blocked local storage.');
        break;
      case 'invalid':
        renderScenarioStatus('Name required.');
        break;
    }
  };

  const loadSavedScenario = (scenarioId: string): void => {
    const stateJson = api.loadScenario(scenarioId);
    if (!stateJson) {
      renderScenarioStatus('Scenario unavailable in this browser.');
      renderScenarioList();
      return;
    }
    restoreSessionFromStateJson(stateJson);
  };

  const deleteSavedScenario = (scenarioId: string): void => {
    const deleted = api.deleteScenario(scenarioId);
    renderScenarioList();
    renderScenarioStatus(deleted ? 'Scenario deleted.' : 'Scenario unavailable in this browser.');
  };

  const renderRoundBanner = (nextProposal: CutLabDecisionNextProposal): void => {
    const banner = getRoundBanner();
    if (!banner) {
      return;
    }

    if (nextProposal.isTerminal) {
      banner.remove();
      return;
    }

    banner.replaceChildren(...[createTextElement('p', '', nextProposal.roundBannerBody)]);
  };

  const createDeltaValue = (
    delta: CutLabDecisionMetricDelta,
    tokenText: string,
    tokenClassName?: string,
  ): HTMLSpanElement => {
    const value = document.createElement('span');
    value.className = `cutlab-delta__value ${deltaClassFor(delta.direction)}`;
    if (delta.direction !== 'None') {
      const glyph = document.createElement('span');
      glyph.setAttribute('aria-hidden', 'true');
      glyph.textContent = glyphFor(delta.direction);
      value.appendChild(glyph);
    }

    const token = document.createElement('span');
    if (tokenClassName !== undefined) {
      token.className = tokenClassName;
    }
    token.textContent = tokenText;
    value.appendChild(token);

    return value;
  };

  const appendDeltaLine = (
    container: HTMLElement,
    cardName: string,
    delta: CutLabDecisionMetricDelta,
  ): void => {
    const line = document.createElement('div');
    line.className = 'cutlab-delta__line';

    const sentence = document.createElement('span');
    sentence.className = 'cutlab-delta__sentence';
    sentence.textContent = delta.isMeaningful
      ? `cutting ${toDisplayCardName(cardName)} ${directionVerbFor(delta.direction)} ${delta.label.toLowerCase()} by ${formatDeltaToken(delta.delta, delta.unit)}.`
      : `${delta.label}: no meaningful change`;

    const value = createDeltaValue(
      delta,
      delta.isMeaningful ? formatDeltaToken(delta.delta, delta.unit) : formatDeltaToken(0, delta.unit),
      deltaClassFor(delta.direction),
    );

    line.appendChild(sentence);
    line.appendChild(value);
    container.appendChild(line);
  };

  const createHiddenInput = (name: string, value: string): HTMLInputElement => {
    const input = document.createElement('input');
    input.type = 'hidden';
    input.name = name;
    input.value = value;
    return input;
  };

  const createStatefulPostForm = (
    action: string,
    antiForgeryToken: string,
    serializedState: string,
  ): HTMLFormElement => {
    const form = document.createElement('form');
    form.method = 'post';
    form.action = action;
    if (antiForgeryToken !== '') {
      form.appendChild(createHiddenInput(cutLabAntiForgeryFieldName, antiForgeryToken));
    }
    form.appendChild(createHiddenInput('CutLabStateJson', serializedState));
    return form;
  };

  const buildDecisionFormBase = (
    cardName: string,
    roundKey: string,
    decisionValue: CutLabDecisionAction,
    serializedState: string,
    antiForgeryToken: string,
  ): HTMLFormElement => {
    const form = createStatefulPostForm(getCutLabDecideAction(), antiForgeryToken, serializedState);
    form.dataset.cutLabDecideForm = 'true';

    form.appendChild(createHiddenInput('CardName', cardName));
    form.appendChild(createHiddenInput('RoundKey', roundKey));
    form.appendChild(createHiddenInput('Decision', decisionValue));

    return form;
  };

  const createDecisionForm = (
    action: CutLabDecisionAction,
    buttonText: string,
    buttonClassName: string,
    cardName: string,
    roundKey: string,
    serializedState: string,
    antiForgeryToken: string,
    ariaLabel: string = `${buttonText} for ${cardName}`,
  ): HTMLFormElement => {
    const form = buildDecisionFormBase(cardName, roundKey, action, serializedState, antiForgeryToken);
    const button = document.createElement('button');
    button.type = 'submit';
    button.className = `cutlab-decision-btn ${buttonClassName}`;
    button.setAttribute('aria-label', ariaLabel);
    button.dataset.cutLabDecision = action;
    button.dataset.cutLabCard = cardName;
    button.textContent = buttonText;
    form.appendChild(button);

    return form;
  };

  const createRestoreForm = (
    cut: CutLabDecisionCutRecord,
    serializedState: string,
    antiForgeryToken: string,
  ): HTMLFormElement => {
    const form = buildDecisionFormBase(cut.cardName, cut.roundKey, 'restore', serializedState, antiForgeryToken);
    const button = document.createElement('button');
    button.type = 'submit';
    button.className = 'cutlab-restore-btn';
    button.setAttribute('aria-label', `Restore ${cut.cardName}`);
    button.dataset.cutLabRestore = '';
    button.dataset.cutLabCard = cut.cardName;
    button.textContent = 'Restore';
    form.appendChild(button);

    return form;
  };

  const ensureCutsMadeSection = (): HTMLDetailsElement | null => {
    const existing = getCutsMadeDetails();
    if (existing) {
      existing.closest('section.result-panel')?.setAttribute('data-cut-lab-cuts-made-section', 'true');
      return existing;
    }

    const cutRoundsSection = getCutRoundsSection();
    if (!cutRoundsSection || !cutRoundsSection.parentElement) {
      return null;
    }

    const section = document.createElement('section');
    section.className = 'result-panel';
    section.setAttribute('data-cut-lab-cuts-made-section', 'true');

    const panelHeading = document.createElement('div');
    panelHeading.className = 'panel-heading';
    const headingCopy = document.createElement('div');
    headingCopy.appendChild(createTextElement('h2', '', 'Cuts made'));
    headingCopy.appendChild(createTextElement('p', '', 'Every accepted cut, restorable any time — order doesn\'t matter.'));
    panelHeading.appendChild(headingCopy);

    const details = document.createElement('details');
    details.className = 'cutlab-cuts-made';

    const summary = document.createElement('summary');
    details.appendChild(summary);

    section.appendChild(panelHeading);
    section.appendChild(details);
    cutRoundsSection.insertAdjacentElement('afterend', section);
    return details;
  };

  const renderCutsMadeStatus = (
    attributeName: 'data-cut-lab-decision-error' | 'data-cut-lab-restore-confirmation',
    message: string,
  ): void => {
    const section = getCutsMadeSection();
    if (!section) {
      return;
    }

    const details = section.querySelector<HTMLDetailsElement>('details.cutlab-cuts-made');
    const statusContainer: HTMLElement = details ?? section;
    let messageLine = statusContainer.querySelector<HTMLElement>(`[${attributeName}]`);
    if (!messageLine) {
      messageLine = document.createElement('p');
      messageLine.className = 'cutlab-degradation-note';
      messageLine.setAttribute(attributeName, 'true');
      if (details) {
        details.insertBefore(messageLine, details.querySelector('.cutlab-cuts-made__row'));
      } else {
        section.appendChild(messageLine);
      }
    }

    messageLine.textContent = message;
  };

  const clearRestoreConfirmation = (): void => {
    document.querySelectorAll<HTMLElement>('[data-cut-lab-restore-confirmation]').forEach(element => {
      element.remove();
    });
  };

  const createLockButton = (): HTMLButtonElement => {
    const lock = createTextElement('button', 'cutlab-decision-btn', 'Lock') as HTMLButtonElement;
    lock.type = 'button';
    return lock;
  };

  const createCutsMadeRow = (cardName: string, noteText: string, ...actions: HTMLElement[]): HTMLDivElement => {
    const row = document.createElement('div');
    row.className = 'cutlab-cuts-made__row';
    const trigger = createCardOpenButton(cardName, 'cutlab-card-link');
    trigger.dataset.cutlabCardViewOnly = 'true';
    row.append(trigger, createTextElement('span', 'prompt-size-note', noteText), ...actions);
    return row;
  };

  const renderCutsMade = (
    cutsMade: CutLabDecisionCutRecord[],
    serializedState: string,
    antiForgeryToken: string,
    preserveSection: boolean = false,
  ): void => {
    const existing = getCutsMadeDetails();
    const section = getCutsMadeSection();
    section?.setAttribute('data-cut-lab-cuts-made-section', 'true');
    if (cutsMade.length === 0) {
      existing?.remove();
      if (!preserveSection && section && !section.querySelector('[data-cut-lab-restore-confirmation]')) {
        section.remove();
      }
      return;
    }

    const details = ensureCutsMadeSection();
    if (!details) {
      return;
    }

    details.open = cutsMade.length <= 5;

    const summary = details.querySelector('summary') ?? document.createElement('summary');
    summary.textContent = formatCutsMadeCount(cutsMade.length);
    if (!summary.parentElement) {
      details.appendChild(summary);
    }

    Array.from(details.querySelectorAll('.cutlab-cuts-made__row')).forEach(row => {
      row.remove();
    });

    cutsMade.forEach(cut => {
      const swap = createTextElement('button', 'cutlab-swap-btn', 'What if I swap this?') as HTMLButtonElement;
      swap.type = 'button';
      swap.dataset.cutLabSwapCard = cut.cardName;
      const restore = createRestoreForm(cut, serializedState, antiForgeryToken);
      const row = createCutsMadeRow(cut.cardName, `cut in ${cut.roundLabel}`, swap, restore);
      details.appendChild(row);
    });
  };

  const softKeepSections = {
    kept: { title: 'Kept', undoAction: 'keep', neighborId: 'cut-lab-section-deferred', insertBeforeNeighbor: true },
    deferred: { title: 'Deferred', undoAction: 'defer', neighborId: 'cut-lab-section-kept', insertBeforeNeighbor: false },
  } as const;

  const renderSoftKeepSection = (
    kind: keyof typeof softKeepSections,
    rows: CutLabDecisionCutRecord[],
    serializedState: string,
    antiForgeryToken: string,
  ): void => {
    const { title, undoAction, neighborId, insertBeforeNeighbor } = softKeepSections[kind];
    const id = `cut-lab-section-${kind}`;
    const existing = document.getElementById(id);
    if (rows.length === 0) {
      existing?.closest('section.result-panel')?.remove();
      return;
    }

    const details = existing ?? document.createElement('details');
    if (!existing) {
      details.id = id;
      details.className = 'cutlab-collapsible';
      details.setAttribute('data-cutlab-mobile-collapse', '');
      details.appendChild(createTextElement('summary', 'cutlab-collapsible__summary', title));
      const section = document.createElement('section');
      section.className = 'result-panel';
      section.appendChild(details);

      const neighbor = document.getElementById(neighborId)?.closest('section.result-panel');
      if (insertBeforeNeighbor && neighbor) {
        neighbor.before(section);
      } else {
        const anchor = neighbor ?? getCutsMadeSection() ?? getCutRoundsSection();
        anchor?.after(section);
      }
    }

    details.querySelectorAll('.cutlab-cuts-made__row, [data-cut-lab-row-lock-error]').forEach(row => row.remove());
    rows.forEach(card => {
      const undo = createDecisionForm('undo', 'Undo', 'cutlab-decision-btn--undo', card.cardName, card.roundKey,
        serializedState, antiForgeryToken, `Undo ${undoAction} for ${card.cardName}`);
      const lock = createLockButton();
      lock.dataset.cutLabRowLock = card.cardName;
      lock.dataset.cutLabLockControl = '';
      const row = createCutsMadeRow(card.cardName, `${kind} in ${card.roundLabel}`, undo, lock);
      details.appendChild(row);
    });
  };

  const removeRestoredCutRow = (cardName: string): void => {
    const details = getCutsMadeDetails();
    if (!details) {
      return;
    }

    details.closest<HTMLElement>('section.result-panel')?.setAttribute('data-cut-lab-cuts-made-section', 'true');

    const row = Array.from(details.querySelectorAll<HTMLDivElement>('.cutlab-cuts-made__row'))
      .find(candidate => {
        const trigger = candidate.querySelector<HTMLElement>('[data-cutlab-card-open]');
        const triggerText = trigger?.textContent?.trim();
        const displayName = toDisplayCardName(cardName);
        if (trigger?.dataset.cutlabCardOpen === cardName || triggerText === cardName || triggerText === displayName) {
          return true;
        }

        const legacyLabel = candidate.querySelector<HTMLSpanElement>('span')?.textContent?.trim();
        return legacyLabel === cardName || legacyLabel === displayName;
      });
    if (!row) {
      return;
    }

    row.remove();
    const remainingCount = details.querySelectorAll('.cutlab-cuts-made__row').length;
    if (remainingCount === 0) {
      details.remove();
      return;
    }

    const summary = details.querySelector('summary');
    if (summary) {
      summary.textContent = formatCutsMadeCount(remainingCount);
    }
  };

  const renderStructuralFindings = (patch: CutLabUiPatch): void => {
    const section = getStructuralFindingsSection();
    const body = getStructuralFindingsBody();
    if (!section || !body) {
      return;
    }

    // A patch may omit the combo map (older/cached responses, light adjust path); treat a
    // missing map as "no badges" so a stale fixture cannot abort the whole findings re-render.
    const comboBadgeByCardName = toLookup(patch.comboBadgeByCardName);
    syncCardTextComboContexts(comboBadgeByCardName);

    const evidenceCandidates = getEvidenceCandidates();
    const totalFindings = patch.structuralFindings.reduce((count, group) => count + group.items.length, 0);
    const countBadge = section.querySelector<HTMLElement>('[data-cut-lab-findings-count-slot] .cutlab-findings-count');
    if (countBadge) {
      countBadge.textContent = totalFindings > 0 ? formatStructuralFindingsCount(totalFindings) : '';
      countBadge.classList.toggle('hidden', totalFindings === 0);
    }

    if (totalFindings === 0) {
      body.replaceChildren(...[
        createTextElement('p', '', "No structural issues found. Your pool's curve, themes, finishers, and role coverage all look self-supporting at the current floors."),
      ]);
    } else {
      body.replaceChildren(...patch.structuralFindings.map(group => {
        const groupElement = document.createElement('div');
        groupElement.className = 'cutlab-finding';
        groupElement.appendChild(createTextElement('p', 'cutlab-finding__heading', group.heading));
        if (group.kind === 'FunctionalTwins') {
          // Copy must stay character-identical to the Razor twins help note in CutLab.cshtml.
          groupElement.appendChild(createTextElement(
            'p',
            'manabase-help',
            'Slot Congestion means these cards share the same role, card type, and exact mana value. Treat them as review candidates, not automatic cuts — a card here may also be combo-protected.',
          ));
        } else if (group.kind === 'EnablerStarved') {
          // Copy must stay character-identical to the Razor enabler-starved help note in CutLab.cshtml.
          groupElement.appendChild(createTextElement(
            'p',
            'manabase-help',
            'A card here is only missing a partner for THIS combo line — it may still be fully live in another combo, and can also appear under Combo-protected.',
          ));
        }

        group.items.forEach(item => {
          const itemElement = document.createElement('div');
          itemElement.className = 'cutlab-finding__item';
          itemElement.appendChild(createTextElement('p', 'cutlab-finding__lead', toDisplayCardName(item.lead)));

          if (item.roles && item.roles.length > 0) {
            itemElement.appendChild(createTextElement('p', 'cutlab-finding__roles', `Role: ${item.roles.join(', ')}`));
          }

          if (item.evidence.length > 0) {
            const chips = document.createElement('div');
            chips.className = 'kb-chip-area__chips';
            item.evidence.forEach(evidence => {
              chips.appendChild(createStructuralEvidenceChip(evidence, evidenceCandidates, comboBadgeByCardName));
            });
            itemElement.appendChild(chips);
          }

          groupElement.appendChild(itemElement);
        });

        return groupElement;
      }));
    }

    section.querySelector<HTMLElement>('[data-cut-lab-degradation="combo"]')
      ?.classList.toggle('hidden', patch.comboDataAvailable);
    section.querySelector<HTMLElement>('[data-cut-lab-degradation="category"]')
      ?.classList.toggle('hidden', patch.categoryDataAvailable);
  };

  const renderFloorWarnings = (proposal: HTMLDivElement, warnings: CutLabDecisionFloorWarning[]): void => {
    proposal.querySelectorAll('.cutlab-proposal__floor-warning').forEach(node => {
      node.remove();
    });

    warnings.forEach(warning => {
      const warningPanel = document.createElement('div');
      warningPanel.className = 'cutlab-finding cutlab-proposal__floor-warning';
      warningPanel.appendChild(createTextElement('p', 'cutlab-finding__lead', toDisplayCardName(warning.message)));
      proposal.appendChild(warningPanel);
    });
  };

  const ensureLockedOvershootAdvisory = (): HTMLDivElement | null => {
    const existing = getLockedOvershootAdvisory();
    if (existing) {
      return existing;
    }

    const reference = getRoundBanner() ?? getProposalCard();
    if (!reference || !reference.parentElement) {
      return null;
    }

    const advisory = document.createElement('div');
    advisory.className = 'warning-banner cutlab-locked-overshoot-advisory';
    advisory.dataset.cutLabLockedOvershootAdvisory = 'true';
    reference.insertAdjacentElement('beforebegin', advisory);
    return advisory;
  };

  const renderLockedOvershootAdvisory = (advisoryPatch: CutLabUiPatch['lockedOvershootAdvisory'] = null): void => {
    if (!advisoryPatch) {
      getLockedOvershootAdvisory()?.remove();
      return;
    }

    const advisory = ensureLockedOvershootAdvisory();
    if (!advisory) {
      return;
    }

    const children: Node[] = [
      createTextElement('p', '', `Locked cards alone already put you ${advisoryPatch.cardsOverTarget} cards over the 100-card target. If you need to unlock something, start with these:`),
    ];

    advisoryPatch.groups.forEach(group => {
      const panel = document.createElement('div');
      panel.className = 'cutlab-finding cutlab-proposal__floor-warning';
      panel.appendChild(createTextElement('p', 'cutlab-finding__heading', group.roleLabel));
      panel.appendChild(createTextElement('p', 'cutlab-finding__lead', group.cardNames.map(toDisplayCardName).join(', ')));
      children.push(panel);
    });

    if (advisoryPatch.hiddenCount > 0) {
      children.push(createTextElement('p', 'prompt-size-note', `+${advisoryPatch.hiddenCount} more locked cards ranked below these.`));
    }

    advisory.replaceChildren(...children);
  };

  const renderProposalTerminalState = (
    proposal: HTMLDivElement,
    heading: string,
    body: string,
  ): void => {
    proposal.removeAttribute('data-cut-lab-card');
    proposal.removeAttribute('data-cut-lab-round');
    proposal.replaceChildren(...[
      createTextElement('p', 'cutlab-proposal__heading', heading),
      createTextElement('p', '', body),
    ]);
  };

  const renderProposalCard = (
    patch: CutLabUiPatch,
    antiForgeryToken: string,
  ): void => {
    const proposal = getProposalCard();
    if (!proposal) {
      return;
    }

    const nextProposal = patch.nextProposal;
    // Why: adjust patches with no proposal are already filtered before rendering.
    if (nextProposal === null) {
      renderProposalTerminalState(
        proposal,
        'Nothing to cut',
        cutLabNothingToCutCopy,
      );
      renderFloorWarnings(proposal, []);
      return;
    }
    if (nextProposal.isTerminal) {
      renderProposalTerminalState(
        proposal,
        nextProposal.isAtTarget ? "You're at 100 cards" : 'Nothing to cut',
        nextProposal.isAtTarget
          ? 'Review the cuts you made below, or reopen a card from the Cuts made list if you want to reconsider.'
          : cutLabNothingToCutCopy,
      );
      renderFloorWarnings(proposal, []);
      return;
    }

    proposal.dataset.cutLabCard = nextProposal.cardName;
    proposal.dataset.cutLabRound = nextProposal.roundKey;
    proposal.textContent = '';

    const pinnedHeader = document.createElement('div');
    pinnedHeader.className = 'cutlab-proposal--pinned';
    const pinnedRow = document.createElement('div');
    pinnedRow.className = 'cutlab-proposal__pinned-row';
    const heading = document.createElement('p');
    heading.className = 'cutlab-proposal__heading';
    heading.appendChild(document.createTextNode('Proposed cut: '));
    heading.appendChild(createCardOpenButton(nextProposal.cardName, 'cutlab-card-link'));
    pinnedRow.appendChild(heading);
    const glanceLine = nextProposal.glanceLine?.trim() || cutLabDecisionErrorCopy;
    pinnedRow.appendChild(createTextElement('p', 'cutlab-proposal__glance', glanceLine));
    pinnedHeader.appendChild(pinnedRow);

    const actions = document.createElement('div');
    actions.className = 'cutlab-proposal__pinned-actions';
    const decisionStrip = document.createElement('div');
    decisionStrip.className = 'cutlab-proposal__decision-strip';
    decisionStrip.appendChild(createTextElement('span', 'cutlab-proposal__decision-card', toDisplayCardName(nextProposal.cardName)));
    decisionStrip.appendChild(createDecisionForm('accept', 'Accept cut', 'cutlab-decision-btn--accept', nextProposal.cardName, nextProposal.roundKey, patch.cutLabStateJson, antiForgeryToken));
    decisionStrip.appendChild(createDecisionForm('reject', 'Reject cut', 'cutlab-decision-btn--reject', nextProposal.cardName, nextProposal.roundKey, patch.cutLabStateJson, antiForgeryToken));
    actions.appendChild(decisionStrip);
    actions.appendChild(createDecisionForm('defer', 'Defer decision', 'cutlab-decision-btn--defer', nextProposal.cardName, nextProposal.roundKey, patch.cutLabStateJson, antiForgeryToken));
    const lock = createLockButton();
    lock.dataset.cutLabProposalLock = '';
    lock.dataset.cutLabLockControl = '';
    actions.appendChild(lock);
    pinnedHeader.appendChild(actions);
    proposal.appendChild(pinnedHeader);

    const body = document.createElement('div');
    body.className = 'cutlab-proposal__body';

    const evidence = document.createElement('div');
    evidence.className = 'cutlab-proposal__evidence';
    evidence.appendChild(createTextElement(
      'p',
      '',
      nextProposal.findingSummary,
    ));

    if (nextProposal.findingChips.length > 0) {
      const chips = document.createElement('div');
      chips.className = 'kb-chip-area__chips';
      nextProposal.findingChips.forEach(chipText => {
        chips.appendChild(createTextElement('span', 'kb-chip', chipText));
      });
      evidence.appendChild(chips);
    }

    body.appendChild(evidence);

    if (patch.proposalDeltas) {
      const changedLines = patch.proposalDeltas.deltas.filter(delta => delta.isMeaningful);
      const deltaSummary = document.createElement('div');
      deltaSummary.className = 'cutlab-delta';
      deltaSummary.appendChild(createTextElement('p', '', `${patch.proposalDeltas.changedFamilyCount} of 7 deck numbers moved.`));
      changedLines.forEach(delta => {
        appendDeltaLine(deltaSummary, nextProposal.cardName, delta);
      });
      body.appendChild(deltaSummary);

      const details = document.createElement('details');
      details.dataset.cutLabDeltaExpander = '';
      details.appendChild(createTextElement('summary', '', 'Show full metric breakdown'));
      const fullDelta = document.createElement('div');
      fullDelta.className = 'cutlab-delta';
      patch.proposalDeltas.deltas.forEach(delta => {
        appendDeltaLine(fullDelta, nextProposal.cardName, delta);
      });
      details.appendChild(fullDelta);
      body.appendChild(details);
    } else {
      const unavailable = document.createElement('div');
      unavailable.className = 'cutlab-finding cutlab-proposal__floor-warning';
      unavailable.appendChild(createTextElement('p', 'cutlab-finding__lead', cutLabDecisionErrorCopy));
      body.appendChild(unavailable);
    }

    renderFloorWarnings(body, patch.floorWarnings);
    proposal.appendChild(body);
    updateStickyOffsets();
  };

  const renderLandDisclosure = (patch: CutLabUiPatch): void => {
    const disclosure = getLandDisclosure();
    const text = getLandDisclosureText();
    if (disclosure && text && typeof patch.landsSummary === 'string') {
      text.textContent = patch.landsSummary;
    }
  };

  const renderDecisionError = (form: HTMLFormElement, message: string): void => {
    const proposal = form.closest<HTMLDivElement>('.cutlab-proposal');
    if (!proposal) {
      if (form.closest('.cutlab-cuts-made__row') || form.closest('details.cutlab-cuts-made')) {
        renderCutsMadeStatus('data-cut-lab-decision-error', message);
        return;
      }

      const errorBanner = getErrorBanner();
      if (errorBanner) {
        errorBanner.textContent = message;
        errorBanner.classList.remove('hidden');
      }
      return;
    }

    let errorLine = proposal.querySelector<HTMLElement>('[data-cut-lab-decision-error]');
    if (!errorLine) {
      errorLine = document.createElement('p');
      errorLine.dataset.cutLabDecisionError = 'true';
      errorLine.className = 'cutlab-degradation-note';
    }

    errorLine.setAttribute('role', 'alert');
    const decisionContainer = proposal.querySelector<HTMLElement>('.cutlab-proposal--pinned');
    if (decisionContainer) {
      decisionContainer.insertAdjacentElement('afterend', errorLine);
    } else {
      proposal.appendChild(errorLine);
    }
    errorLine.textContent = message;
  };

  const clearDecisionError = (): void => {
    document.querySelectorAll<HTMLElement>('[data-cut-lab-decision-error]').forEach(element => {
      element.remove();
    });

    const errorBanner = getErrorBanner();
    if (errorBanner) {
      errorBanner.textContent = '';
      errorBanner.classList.add('hidden');
    }
  };

  const isWhatifForm = (form: HTMLFormElement): boolean =>
    form.hasAttribute('data-cut-lab-whatif-form');

  const syncStateInputFromMainForm = (form: HTMLFormElement): string => {
    writeStateToHiddenInput();

    const mainForm = getForm();
    const mainStateInput = mainForm ? getStateInput(mainForm) : null;
    const serializedState = mainStateInput?.value ?? '';
    const stateInput = getStateInput(form);
    if (stateInput) {
      stateInput.value = serializedState;
      return stateInput.value;
    }

    return serializedState;
  };

  const extractWhatifPayload = (form: HTMLFormElement): { cutLabStateJson: string; cardOut: string; cardIn: string } | null => {
    const cardOut = getWhatifCardOutSelect()?.value.trim() ?? '';
    const cardIn = getWhatifCardInSelect()?.value.trim() ?? '';
    const cutLabStateJson = syncStateInputFromMainForm(form);
    if (cutLabStateJson === '' || cardOut === '' || cardIn === '') {
      return null;
    }

    return {
      cutLabStateJson,
      cardOut,
      cardIn,
    };
  };

  const setWhatifControlsVisible = (hasPreview: boolean): void => {
    getWhatifPreviewContainer()?.classList.toggle('hidden', !hasPreview);
    getWhatifKeepButton()?.classList.toggle('hidden', !hasPreview);
    getWhatifDiscardButton()?.classList.toggle('hidden', !hasPreview);
  };

  const renderWhatifError = (message: string): void => {
    const container = getWhatifPreviewContainer();
    if (!container) {
      return;
    }

    let errorLine = container.querySelector<HTMLElement>('[data-cut-lab-whatif-error]');
    if (!errorLine) {
      errorLine = document.createElement('p');
      errorLine.className = 'cutlab-degradation-note';
      errorLine.dataset.cutLabWhatifError = 'true';
      container.appendChild(errorLine);
    }

    errorLine.textContent = message;
  };

  const clearWhatifError = (): void => {
    document.querySelectorAll<HTMLElement>('[data-cut-lab-whatif-error]').forEach(element => {
      element.remove();
    });
  };

  const createWhatifDeltaRow = (delta: CutLabDecisionMetricDelta): HTMLTableRowElement => {
    const row = document.createElement('tr');

    const metricCell = document.createElement('td');
    metricCell.setAttribute('data-label', 'Metric');
    const metricStrong = document.createElement('strong');
    metricStrong.textContent = delta.label;
    metricCell.appendChild(metricStrong);

    const beforeCell = document.createElement('td');
    beforeCell.setAttribute('data-label', 'Before');
    beforeCell.textContent = formatMetricValue(delta.before, delta.unit);

    const afterCell = document.createElement('td');
    afterCell.setAttribute('data-label', 'After');
    afterCell.textContent = formatMetricValue(delta.after, delta.unit);

    const deltaCell = document.createElement('td');
    deltaCell.setAttribute('data-label', 'Delta');
    const value = createDeltaValue(delta, formatDeltaToken(delta.delta, delta.unit));
    deltaCell.appendChild(value);

    row.append(metricCell, beforeCell, afterCell, deltaCell);
    return row;
  };

  const renderWhatifPreview = (response: CutLabWhatifResponse): void => {
    const container = getWhatifPreviewContainer();
    const selection = getWhatifSelection();
    const deltaBody = getWhatifDeltaBody();
    if (!container || !selection || !deltaBody) {
      return;
    }

    clearWhatifError();
    selection.classList.remove('hidden');
    selection.replaceChildren(
      document.createTextNode('Previewing: cut '),
      createTextElement('strong', '', toDisplayCardName(response.cardOut)),
      document.createTextNode(', restore '),
      createTextElement('strong', '', toDisplayCardName(response.cardIn)),
      document.createTextNode(`. ${response.changedFamilyCount} ${cutLabWhatifPreviewSummaryCopy}`),
    );

    deltaBody.replaceChildren(...response.deltas.map(createWhatifDeltaRow));
    setWhatifControlsVisible(true);
  };

  const clearWhatifPreview = (): void => {
    clearWhatifError();
    const selection = getWhatifSelection();
    const deltaBody = getWhatifDeltaBody();
    if (selection) {
      selection.textContent = '';
      selection.classList.add('hidden');
    }

    if (deltaBody) {
      deltaBody.replaceChildren();
    }

    setWhatifControlsVisible(false);
  };

  const disableUntilRestored = (controls: Array<HTMLButtonElement | HTMLSelectElement | HTMLInputElement>): (() => void) => {
    const states = controls.map(control => ({ control, wasDisabled: control.disabled }));
    states.forEach(({ control }) => { control.disabled = true; });
    return () => {
      states.forEach(({ control, wasDisabled }) => { control.disabled = wasDisabled; });
    };
  };

  const setWhatifBusyState = (form: HTMLFormElement, submitter: HTMLButtonElement | null): (() => void) => {
    const buttons = [
      getWhatifPreviewButton(),
      getWhatifKeepButton(),
      getWhatifDiscardButton(),
    ].filter((button): button is HTMLButtonElement => button !== null);
    const selects = [
      getWhatifCardOutSelect(),
      getWhatifCardInSelect(),
    ].filter((select): select is HTMLSelectElement => select !== null);

    const restoreControls = disableUntilRestored([...buttons, ...selects]);
    form.setAttribute('aria-busy', 'true');

    const restoreSubmitter = submitter ? setSubmitterBusyState(submitter) : () => undefined;
    return () => {
      restoreControls();
      form.removeAttribute('aria-busy');
      restoreSubmitter();
    };
  };

  const sortCardNames = (cardNames: Iterable<string>): string[] =>
    Array.from(cardNames).sort((left, right) => left.localeCompare(right, undefined, { sensitivity: 'accent' }));

  const replaceWhatifSelectOptions = (select: HTMLSelectElement, cardNames: string[]): void => {
    const emptyOptionLabel = Array.from(select.options).find(option => option.value === '')?.text ?? '';
    select.replaceChildren(...[
      new Option(emptyOptionLabel, ''),
      ...cardNames.map(cardName => new Option(toDisplayCardName(cardName), cardName)),
    ]);
    select.value = '';
  };

  const renderWhatifSelectOptions = (cardOutOptions: string[], cardInOptions: string[]): void => {
    const cardOutSelect = getWhatifCardOutSelect();
    const cardInSelect = getWhatifCardInSelect();
    if (!cardOutSelect || !cardInSelect) {
      return;
    }

    replaceWhatifSelectOptions(cardOutSelect, cardOutOptions);
    replaceWhatifSelectOptions(cardInSelect, cardInOptions);
  };

  const setExportEnabled = (atTarget: boolean): void => {
    const exportTab = getExportStepTab();
    if (exportTab) {
      exportTab.setAttribute('aria-disabled', atTarget ? 'false' : 'true');
      document.querySelectorAll<HTMLButtonElement>(
        `[data-cut-lab-section-step="${exportTab.dataset.cutLabStep}"]`
      ).forEach(entry => { entry.disabled = !atTarget; });
    }

    const buildExportSubmit = getBuildExportSubmit();
    if (buildExportSubmit) {
      buildExportSubmit.disabled = !atTarget;
    }
  };

  const patchExportCountStatus = (currentCount: number): void => {
    const exportCountStatus = getExportCountStatus();
    if (!exportCountStatus) {
      return;
    }

    const countText = document.createElement('strong');
    countText.dataset.cutLabExportCountText = 'true';
    countText.textContent = formatCutLabExportCount(currentCount);

    const children: HTMLElement[] = [countText];
    if (currentCount !== 100) {
      const helper = document.createElement('span');
      helper.dataset.cutLabExportCountHelper = 'true';
      helper.textContent = cutLabExportCountLockedHelperCopy;
      children.push(helper);
    }

    exportCountStatus.replaceChildren(...children);
  };

  const createAdjustSubmitButton = (
    cardName: string,
    delta: number,
    isAddedBasic: boolean,
    text: string,
    ariaLabel: string,
    disabled: boolean,
    title: string | null = null,
  ): HTMLButtonElement => {
    const button = document.createElement('button');
    button.type = 'submit';
    button.className = 'cutlab-stepper-btn';
    button.setAttribute('aria-label', ariaLabel);
    if (title) {
      button.title = title;
    }
    button.dataset.cutLabAdjust = '';
    button.dataset.cutLabCard = cardName;
    button.dataset.cutLabDelta = `${delta}`;
    button.dataset.cutLabAddedBasic = isAddedBasic ? 'true' : 'false';
    button.disabled = disabled;
    button.setAttribute('aria-disabled', disabled ? 'true' : 'false');
    button.textContent = text;
    return button;
  };

  const createAdjustForm = (
    row: CutLabQuantityTunerRow,
    delta: number,
    antiForgeryToken: string,
    serializedState: string,
    disabled: boolean,
  ): HTMLFormElement => {
    const form = createStatefulPostForm(cutLabAdjustAction, antiForgeryToken, serializedState);
    form.dataset.cutLabAdjustForm = '';

    form.appendChild(createHiddenInput('CardName', row.cardName));
    form.appendChild(createHiddenInput('Delta', `${delta}`));
    form.appendChild(createHiddenInput('IsAddedBasic', row.isAddedBasic ? 'true' : 'false'));
    const adjustGuidance = row.isLockedOrCommander
      ? `${row.cardName} is locked - unlock it to adjust quantity`
      : null;
    form.appendChild(createAdjustSubmitButton(
      row.cardName,
      delta,
      row.isAddedBasic,
      delta < 0 ? '−' : '+',
      adjustGuidance ?? `${delta < 0 ? 'Remove' : 'Add'} one ${row.cardName}`,
      disabled,
      adjustGuidance,
    ));
    return form;
  };

  const createQuantityTunerRow = (
    row: CutLabQuantityTunerRow,
    antiForgeryToken: string,
    serializedState: string,
  ): HTMLTableRowElement => {
    const tunerRow = document.createElement('tr');
    tunerRow.dataset.cutLabTunerRow = row.cardName;
    tunerRow.dataset.cutLabQuantity = `${row.currentQuantity}`;
    tunerRow.dataset.cutLabLegalMax = `${row.legalMax}`;

    const cardCell = document.createElement('td');
    cardCell.setAttribute('data-label', 'Card');
    cardCell.appendChild(createTextElement('strong', '', toDisplayCardName(row.cardName)));
    if (row.isAddedBasic) {
      cardCell.appendChild(createTextElement('span', 'kb-chip cutlab-tuner-badge--added', 'Added'));
    }

    const roleCell = document.createElement('td');
    roleCell.setAttribute('data-label', 'Role');
    roleCell.textContent = row.roleLabel;

    const quantityCell = document.createElement('td');
    quantityCell.setAttribute('data-label', 'Quantity');
    const stepper = document.createElement('div');
    stepper.className = 'cutlab-stepper';
    stepper.appendChild(createAdjustForm(row, -1, antiForgeryToken, serializedState, row.removeDisabled));
    stepper.appendChild(createTextElement('span', 'cutlab-stepper__count tabular', `${row.currentQuantity}`));
    stepper.lastElementChild?.setAttribute('data-cut-lab-quantity-value', '');
    stepper.appendChild(createAdjustForm(row, 1, antiForgeryToken, serializedState, row.addDisabled));
    quantityCell.appendChild(stepper);

    tunerRow.append(cardCell, roleCell, quantityCell);
    return tunerRow;
  };

  const ensureAddBasicFallbackNote = (): HTMLElement | null => {
    const section = getQuantityTunerSection();
    if (!section) {
      return null;
    }

    const existing = section.querySelector<HTMLElement>('p.cutlab-floor-source-default');
    if (existing) {
      return existing;
    }

    const note = createTextElement(
      'p',
      'cutlab-floor-source-default',
      'All basic land types are already in your working list. Use the steppers above to add more copies.',
    );
    section.appendChild(note);
    return note;
  };

  const createAddBasicForm = (antiForgeryToken: string, serializedState: string): HTMLFormElement | null => {
    const section = getQuantityTunerSection();
    if (!section) {
      return null;
    }

    const form = createStatefulPostForm(cutLabAdjustAction, antiForgeryToken, serializedState);
    form.dataset.cutLabAdjustForm = '';
    form.className = 'toolbar cutlab-tuner__add-basic';

    form.appendChild(createHiddenInput('Delta', '1'));
    form.appendChild(createHiddenInput('IsAddedBasic', 'true'));

    const label = document.createElement('label');
    label.htmlFor = 'cut-lab-add-basic-select';
    label.textContent = 'Add a basic land';
    form.appendChild(label);

    const select = document.createElement('select');
    select.id = 'cut-lab-add-basic-select';
    select.name = 'CardName';
    select.dataset.dfSelect = '';
    select.dataset.cutLabAddBasicSelect = '';
    select.required = true;
    form.appendChild(select);

    const button = document.createElement('button');
    button.type = 'submit';
    button.className = 'run-button';
    button.dataset.cutLabAdjust = '';
    button.dataset.cutLabAddBasic = '';
    button.dataset.cutLabDelta = '1';
    button.dataset.cutLabAddedBasic = 'true';
    button.textContent = 'Add basic land';
    form.appendChild(button);

    const fallbackNote = section.querySelector<HTMLElement>('p.cutlab-floor-source-default');
    if (fallbackNote) {
      section.insertBefore(form, fallbackNote);
    } else {
      section.appendChild(form);
    }

    return form;
  };

  const reconcileQuantityTuners = (
    quantityTuners: CutLabQuantityTunerRow[],
    antiForgeryToken: string,
    serializedState: string,
    carryRoleLabels: boolean,
  ): void => {
    const tunerBody = getQuantityTunerBody();
    if (!tunerBody) {
      return;
    }

    const carriedLabels = new Map<string, string>();
    if (carryRoleLabels) {
      tunerBody.querySelectorAll<HTMLElement>('[data-cut-lab-tuner-row]').forEach(row => {
        carriedLabels.set(normalizeAsciiCase(row.dataset.cutLabTunerRow ?? ''), row.querySelector('td[data-label="Role"]')?.textContent?.trim() ?? '');
      });
    }
    const visibleRows = quantityTuners
      .filter(row => row.isVisible && row.isLegalMultiple)
      .map(row => createQuantityTunerRow({
        ...row,
        roleLabel: row.roleLabel.trim() === '' ? carriedLabels.get(normalizeAsciiCase(row.cardName)) ?? row.roleLabel : row.roleLabel,
      }, antiForgeryToken, serializedState));
    tunerBody.replaceChildren(...visibleRows);
  };

  const reconcileAddableBasics = (
    addableBasics: string[],
    antiForgeryToken: string,
    serializedState: string,
  ): void => {
    const section = getQuantityTunerSection();
    if (!section) {
      return;
    }

    const fallbackNote = ensureAddBasicFallbackNote();
    let form = getAddBasicForm();
    if (addableBasics.length === 0) {
      form?.classList.add('hidden');
      if (fallbackNote) {
        fallbackNote.classList.remove('hidden');
      }
      return;
    }

    if (!form) {
      form = createAddBasicForm(antiForgeryToken, serializedState);
    }

    if (!form) {
      return;
    }

    Array.from(form.querySelectorAll<HTMLInputElement>('input[name="CutLabStateJson"]'))
      .forEach(input => {
        input.value = serializedState;
      });

    const select = getAddBasicSelect();
    if (!select) {
      return;
    }

    select.replaceChildren(...[
      new Option('Choose a basic…', ''),
      ...addableBasics.map(cardName => new Option(cardName, cardName)),
    ]);
    select.options[0].disabled = true;
    select.value = '';
    window.DeckFlow?.refreshDfSelect?.(select);
    form.classList.remove('hidden');
    fallbackNote?.classList.add('hidden');
  };

  const patchStickyBar = (patch: CutLabUiPatch, proposal: CutLabDecisionNextProposal | null): void => {
    const setStickyField = (element: HTMLElement | null, text: string | null): void => {
      if (!element) {
        return;
      }

      element.textContent = text ?? '';
      element.hidden = text === null;
    };

    setExportEnabled(patch.canBuildExport);

    const stickyRound = getStickyRound();
    const stickyRemaining = getStickyRemaining();
    const stickyAccepted = getStickyAccepted();
    const stickyCurrent = getStickyCurrent();
    const stickyTargetDeckSize = getStickyTargetDeckSize();
    const shouldHideRoundFields = proposal
      ? proposal.isTerminal || proposal.roundLabel.trim() === ''
      : stickyRound?.hidden === true;

    if (stickyCurrent) {
      stickyCurrent.textContent = `${patch.currentCount}/${stickyTargetDeckSize} cards`;
      updateProgressFill(patch.currentCount, stickyTargetDeckSize);
    }

    // Why: The remaining count tracks deck size, so it stays visible when the round label and accepted-cut summary are hidden.
    setStickyField(stickyRemaining, `${patch.cardsRemaining} to cut`);

    if (shouldHideRoundFields) {
      setStickyField(stickyRound, null);
      setStickyField(stickyAccepted, null);
      return;
    }

    if (proposal) {
      setStickyField(stickyRound, proposal.roundLabel);
    }

    setStickyField(stickyAccepted, formatCutsAcceptedSoFar(patch.cutsMade.length));
  };

  const applyServerPatch = (
    patch: CutLabUiPatch,
    antiForgeryToken: string,
    options: {
      preserveCutsSection?: boolean;
      preserveProposal?: boolean;
      preserveFindings?: boolean;
      adjustedCardName?: string;
      roleEdit?: Pick<CutLabRoleOverrideResponse, 'cardName' | 'roleKeys' | 'roleLabel' | 'roleEdited'>;
    } = {},
  ): void => {
    ++serverPatchRevision;
    syncCardTextData(patch.cardTextByCardName);
    const shouldRenderProposal = patch.nextProposal !== null && (!options.preserveProposal || patch.nextProposal.isTerminal);
    writeDecisionStateToHiddenInputs(patch.cutLabStateJson);
    setExportEnabled(patch.canBuildExport);
    patchExportCountStatus(patch.currentCount);
    renderWhatifSelectOptions(patch.whatifCardOutOptions, patch.whatifCardInOptions);
    patchStickyBar(patch, shouldRenderProposal ? patch.nextProposal : null);
    const cutTab = getStepTabById(3);
    cutTab?.classList.toggle('is-complete', patch.cardsRemaining === 0);
    const cutDescription = cutTab?.querySelector<HTMLElement>('.prompt-step-tab__description');
    if (cutDescription) {
      cutDescription.hidden = patch.cardsRemaining <= 0;
      cutDescription.textContent = patch.cardsRemaining > 0 ? `${patch.cardsRemaining} left` : '';
    }
    renderLandDisclosure(patch);
    const nextProposal = patch.nextProposal;
    if (shouldRenderProposal && nextProposal !== null) {
      renderLockedOvershootAdvisory(patch.lockedOvershootAdvisory ?? null);
      renderRoundBanner(nextProposal);
      renderProposalCard(patch, antiForgeryToken);
    }
    if (!(options.preserveCutsSection && patch.cutsMade.length === 0)) {
      renderCutsMade(patch.cutsMade, patch.cutLabStateJson, antiForgeryToken, options.preserveCutsSection ?? false);
    }
    renderSoftKeepSection('kept', patch.kept ?? [], patch.cutLabStateJson, antiForgeryToken);
    renderSoftKeepSection('deferred', patch.deferred ?? [], patch.cutLabStateJson, antiForgeryToken);
    if (!options.preserveFindings) {
      renderStructuralFindings(patch);
    }
    reconcileQuantityTuners(patch.quantityTuners, antiForgeryToken, patch.cutLabStateJson, options.adjustedCardName !== undefined);
    reconcileAddableBasics(patch.addableBasics, antiForgeryToken, patch.cutLabStateJson);
    const provenance = patch.tagRoleKeysByCardName;
    const modalCardName = activeModalCardName;
    const previousModalTagKeys = modalCardName ? getCardTextData()[modalCardName]?.tagRoleKeys : undefined;
    if (provenance != null) {
      syncTagRoleProvenance(provenance);
    }
    const roleEdit = options.roleEdit;
    if (roleEdit) {
      applyRoleEditToPage(roleEdit.cardName, roleEdit.roleKeys, roleEdit.roleLabel, roleEdit.roleEdited);
    }
    if (provenance != null || roleEdit) {
      reconcileTagRoleMarkers(provenance != null, roleEdit?.cardName);
    }
    if (modalCardName && (roleEdit?.cardName === modalCardName ||
        previousModalTagKeys !== getCardTextData()[modalCardName]?.tagRoleKeys)) {
      renderModalRoleBlock(modalCardName, activeModalViewOnly);
    }
    refreshDerivedLockUi(buildPoolIndex());
    // Why: The server-supplied lockedCount must overwrite the client recount.
    refreshResolvedFloors(patch.resolvedFloors ?? []);
  };

  const handleWhatifPreview = async (form: HTMLFormElement, submitter: HTMLButtonElement | null): Promise<void> => {
    if (whatifSubmitInFlight || isExclusiveMutationInFlight()) {
      return;
    }

    const payload = extractWhatifPayload(form);
    if (!payload) {
      renderWhatifError(cutLabWhatifPreviewErrorCopy);
      return;
    }

    const generation = ++whatifPreviewGeneration;
    const isStale = (): boolean => generation !== whatifPreviewGeneration;
    const release = beginMutation(v => { whatifSubmitInFlight = v; });
    clearWhatifError();
    const antiForgeryToken = getAntiForgeryToken(form);
    const restoreBusyState = setWhatifBusyState(form, submitter);
    restoreInvalidatedPreview = () => {
      release();
      restoreBusyState();
    };
    const controller = new AbortController();
    const timeoutId = window.setTimeout(() => controller.abort(), cutLabDecisionTimeoutMs);

    try {
      const headers: Record<string, string> = {
        'Content-Type': 'application/json',
      };
      if (antiForgeryToken !== '') {
        headers.RequestVerificationToken = antiForgeryToken;
      }

      const response = await fetch(cutLabWhatifApiEndpoint, {
        method: 'POST',
        headers,
        body: JSON.stringify(payload),
        signal: controller.signal,
      });

      if (!response.ok) {
        const message = await readErrorMessage(response);
        if (isStale()) {
          return;
        }
        renderWhatifError(message);
        return;
      }

      const data = await response.json() as CutLabWhatifResponse;
      if (isStale()) {
        return;
      }
      renderWhatifPreview(data);
    } catch (error) {
      if (isStale()) {
        return;
      }
      renderWhatifError(error instanceof DOMException && error.name === 'AbortError'
        ? cutLabDecisionTimeoutCopy
        : cutLabWhatifPreviewErrorCopy);
    } finally {
      window.clearTimeout(timeoutId);
      if (!isStale()) {
        release();
        restoreBusyState();
        restoreInvalidatedPreview = null;
      }
    }
  };

  const handleWhatifKeep = async (form: HTMLFormElement, submitter: HTMLButtonElement | null): Promise<void> => {
    if (whatifSubmitInFlight || isExclusiveMutationInFlight()) {
      return;
    }

    const payload = extractWhatifPayload(form);
    if (!payload) {
      renderWhatifError(cutLabWhatifKeepErrorCopy);
      return;
    }

    const release = beginMutation(v => { whatifSubmitInFlight = v; });
    clearWhatifError();
    const antiForgeryToken = getAntiForgeryToken(form);
    const restoreBusyState = setWhatifBusyState(form, submitter);
    const controller = new AbortController();
    const timeoutId = window.setTimeout(() => controller.abort(), cutLabDecisionTimeoutMs);

    try {
      const headers: Record<string, string> = {
        'Content-Type': 'application/json',
      };
      if (antiForgeryToken !== '') {
        headers.RequestVerificationToken = antiForgeryToken;
      }

      const response = await fetch(cutLabWhatifCommitApiEndpoint, {
        method: 'POST',
        headers,
        body: JSON.stringify(payload),
        signal: controller.signal,
      });

      if (!response.ok) {
        renderWhatifError(await readErrorMessage(response));
        return;
      }

      const data = await response.json() as CutLabWhatifResponse;
      if (!data.patch?.cutLabStateJson) {
        renderWhatifError(cutLabWhatifKeepErrorCopy);
        return;
      }

      applyServerPatch(data.patch, antiForgeryToken, { preserveCutsSection: false });
      clearWhatifPreview();
    } catch (error) {
      renderWhatifError(error instanceof DOMException && error.name === 'AbortError'
        ? cutLabDecisionTimeoutCopy
        : cutLabWhatifKeepErrorCopy);
    } finally {
      window.clearTimeout(timeoutId);
      release();
      restoreBusyState();
    }
  };

  const extractDecisionPayload = (form: HTMLFormElement, submitter: HTMLButtonElement | null): { cutLabStateJson: string; cardName: string; decision: CutLabDecisionAction } | null => {
    const stateInput = getStateInput(form);
    const cardName = submitter?.name === 'CardName' ? submitter.value : getCardNameInput(form)?.value;
    const decisionInput = getDecisionInput(form);
    const decision = decisionInput?.value.trim().toLowerCase();

    if (!stateInput || !cardName || !decisionInput) {
      return null;
    }

    if (!isCutLabDecisionAction(decision)) {
      return null;
    }

    return {
      cutLabStateJson: stateInput.value,
      cardName,
      decision,
    };
  };

  const setSubmitterBusyState = (button: HTMLButtonElement): (() => void) => {
    const originalText = button.textContent ?? '';
    button.disabled = true;
    button.textContent = '';

    const spinner = document.createElement('span');
    spinner.className = 'cutlab-busy-spinner';
    spinner.setAttribute('aria-hidden', 'true');
    const label = document.createElement('span');
    label.textContent = cutLabDecisionBusyCopy;
    button.appendChild(spinner);
    button.appendChild(label);

    return () => {
      button.disabled = false;
      button.textContent = originalText;
    };
  };

  const setDecisionButtonsBusy = (form: HTMLFormElement, submitter: HTMLButtonElement | null): (() => void) => {
    const proposal = form.closest<HTMLDivElement>('.cutlab-proposal');
    Array.from(document.querySelectorAll<HTMLFormElement>('form'))
      .filter(candidate => isDecisionForm(candidate))
      .forEach(candidate => {
        candidate.dataset.cutLabDecideForm = 'true';
      });
    const buttons = Array.from(document.querySelectorAll<HTMLButtonElement>('form[data-cut-lab-decide-form] button[type="submit"], button[form="cut-lab-restore-form"]'));
    const restoreControls = disableUntilRestored(buttons);

    if (proposal) {
      proposal.setAttribute('aria-busy', 'true');
    }

    const restoreSubmitter = submitter ? setSubmitterBusyState(submitter) : () => undefined;
    return () => {
      restoreControls();

      restoreSubmitter();
      proposal?.removeAttribute('aria-busy');
    };
  };

  const readErrorMessage = async (response: Response): Promise<string> => {
    try {
      const payload = await response.json() as { message?: string; Message?: string };
      return payload.message ?? payload.Message ?? cutLabDecisionErrorCopy;
    } catch {
      return cutLabDecisionErrorCopy;
    }
  };

  // Why: decision and Re-run responses replace the hidden state, so a lock changed while one is pending
  // would be missing from the next request. Locks wait until the response arrives.
  const disableLockControlsUntilRestored = (): (() => void) => {
    const restoreLockControls = disableUntilRestored(Array.from(document.querySelectorAll<HTMLInputElement | HTMLButtonElement>(
      `${lockControlSelector}, [data-cut-lab-package-delete]`,
    )));
    return (): void => {
      restoreLockControls();
      if (activeModalCardName && getCardModalLockButton()) {
        syncCardModalLockButton(activeModalCardName, false);
      }
    };
  };

  const beginMutation = (setInFlight: (inFlight: boolean) => void): (() => void) => {
    setInFlight(true);
    if (++activeMutationCount === 1) {
      restoreMutationLockControls = disableLockControlsUntilRestored();
    }
    let released = false;
    return (): void => {
      if (released) return;
      released = true;
      setInFlight(false);
      if (--activeMutationCount === 0) {
        restoreMutationLockControls?.();
        restoreMutationLockControls = null;
      }
    };
  };

  const handleDecisionSubmit = async (form: HTMLFormElement, submitter: HTMLButtonElement | null): Promise<void> => {
    if (decisionSubmitInFlight || isExclusiveMutationInFlight()) {
      return;
    }

    const payload = extractDecisionPayload(form, submitter);
    if (!payload) {
      return;
    }

    const release = beginMutation(v => { decisionSubmitInFlight = v; });
    clearDecisionError();

    const antiForgeryToken = getAntiForgeryToken(form);
    const restoreBusyState = setDecisionButtonsBusy(form, submitter);
    const controller = new AbortController();
    const timeoutId = window.setTimeout(() => controller.abort(), cutLabDecisionTimeoutMs);

    try {
      const headers: Record<string, string> = {
        'Content-Type': 'application/json',
      };
      if (antiForgeryToken !== '') {
        headers.RequestVerificationToken = antiForgeryToken;
      }

      const response = await fetch(getCutLabDecideApi(), {
        method: 'POST',
        headers,
        body: JSON.stringify(payload),
        signal: controller.signal,
      });

      if (!response.ok) {
        renderDecisionError(form, await readErrorMessage(response));
        return;
      }

      const data = await response.json() as CutLabPatchResponse;
      if (!data.patch?.cutLabStateJson) {
        renderDecisionError(form, cutLabDecisionErrorCopy);
        return;
      }

      clearRestoreConfirmation();
      release();
      applyServerPatch(data.patch, antiForgeryToken, { preserveCutsSection: payload.decision === 'restore' });
      if (payload.decision === 'restore') {
        removeRestoredCutRow(payload.cardName);
        renderCutsMadeStatus('data-cut-lab-restore-confirmation', `${toDisplayCardName(payload.cardName)} restored — metrics recalculating…`);
      }
    } catch (error) {
      renderDecisionError(form, error instanceof DOMException && error.name === 'AbortError'
        ? cutLabDecisionTimeoutCopy
        : cutLabDecisionErrorCopy);
    } finally {
      window.clearTimeout(timeoutId);
      release();
      restoreBusyState();
    }
  };

  const handleRestartRoundsSubmit = async (form: HTMLFormElement, submitter: HTMLButtonElement | null): Promise<void> => {
    if (decisionSubmitInFlight || isExclusiveMutationInFlight()) {
      return;
    }

    const stateInput = getStateInput(form);
    if (!stateInput) {
      return;
    }

    const confirmed = window.confirm(
      'Re-run all rounds? Your accepted cuts are kept. Rejected and deferred cards from every round are re-scored, along with second-pass rejections. Second-pass deferrals are kept.',
    );
    if (!confirmed) {
      return;
    }

    const release = beginMutation(v => { decisionSubmitInFlight = v; });
    clearDecisionError();

    const antiForgeryToken = getAntiForgeryToken(form);
    const restoreBusyState = submitter ? setSubmitterBusyState(submitter) : () => undefined;
    const controller = new AbortController();
    const timeoutId = window.setTimeout(() => controller.abort(), cutLabDecisionTimeoutMs);

    try {
      const headers: Record<string, string> = {
        'Content-Type': 'application/json',
      };
      if (antiForgeryToken !== '') {
        headers.RequestVerificationToken = antiForgeryToken;
      }

      const response = await fetch(getCutLabRestartRoundsApi(), {
        method: 'POST',
        headers,
        body: JSON.stringify({
          cutLabStateJson: stateInput.value,
        }),
        signal: controller.signal,
      });

      if (!response.ok) {
        renderDecisionError(form, await readErrorMessage(response));
        return;
      }

      const data = await response.json() as CutLabPatchResponse;
      if (!data.patch?.cutLabStateJson) {
        renderDecisionError(form, cutLabDecisionErrorCopy);
        return;
      }

      release();
      applyServerPatch(data.patch, antiForgeryToken);
    } catch (error) {
      renderDecisionError(form, error instanceof DOMException && error.name === 'AbortError'
        ? cutLabDecisionTimeoutCopy
        : cutLabDecisionErrorCopy);
    } finally {
      window.clearTimeout(timeoutId);
      release();
      restoreBusyState();
    }
  };

  const buildCheckedPlanProfileSnapshot = (
    persistedProfile?: CutLabPlanProfileSnapshot | null,
    themeCheckboxes: HTMLInputElement[] = getPlanPanelCheckboxes('PlanThemes'),
    strategyCheckboxes: HTMLInputElement[] = getPlanPanelCheckboxes('PlanStrategies'),
  ): CutLabPlanProfileSnapshot => ({
    archetype: document.querySelector<HTMLInputElement>('input[name="PlanArchetype"]:checked')?.value || null,
    genericStrategies: strategyCheckboxes
      .filter(checkbox => checkbox.checked)
      .map(checkbox => checkbox.value),
    commanderThemes: themeCheckboxes.length === 0
      ? persistedProfile?.commanderThemes ?? []
      : themeCheckboxes.filter(checkbox => checkbox.checked).map(checkbox => ({ slug: checkbox.value })),
    commanderThemesUnavailable: themeCheckboxes.length === 0 ? persistedProfile?.commanderThemesUnavailable : undefined,
  });

  const findArchetypeInput = (slug: string | null): HTMLInputElement | null =>
    document.querySelector<HTMLInputElement>(`input[name="PlanArchetype"][value="${cssEscape(slug ?? '')}"]`);

  const getArchetypeDisplayName = (archetype: HTMLInputElement | null, fallback: string): string =>
    archetype?.closest('label')?.querySelector<HTMLElement>('.cut-lab-plan-panel__row-name')?.childNodes[0]?.textContent?.trim() ?? fallback;

  const syncPlanPanel = (appliedStrategies: string[], appliedThemes: string[], appliedArchetype: string | null = null): void => {
    const strategySlugs = new Set(appliedStrategies.map(slug => slug.toLowerCase()));
    const themeSlugs = new Set(appliedThemes.map(slug => slug.toLowerCase()));
    const strategyCheckboxes = getPlanPanelCheckboxes('PlanStrategies');
    const themeCheckboxes = getPlanPanelCheckboxes('PlanThemes');
    strategyCheckboxes.forEach(checkbox => {
      checkbox.checked = strategySlugs.has(checkbox.value.toLowerCase());
    });
    themeCheckboxes.forEach(checkbox => {
      checkbox.checked = themeSlugs.has(checkbox.value.toLowerCase());
    });
    const archetype = findArchetypeInput(appliedArchetype);
    if (archetype) {
      archetype.checked = true;
      document.querySelectorAll<HTMLElement>('[data-cut-lab-archetype-badge="choice"]').forEach(badge => badge.classList.add('hidden'));
      archetype.closest('label')?.querySelector<HTMLElement>('[data-cut-lab-archetype-badge="choice"]')?.classList.remove('hidden');
      document.querySelectorAll<HTMLElement>('[data-cut-lab-archetype-badge="suggested"]').forEach(badge => badge.classList.remove('hidden'));
      archetype.closest('label')?.querySelector<HTMLElement>('[data-cut-lab-archetype-badge="suggested"]')?.classList.add('hidden');
      document.querySelectorAll<HTMLElement>('[data-cut-lab-archetype-reason]').forEach(reason => {
        if (hasPickedArchetype) reason.classList.add('hidden');
      });
    }
    const presetStrategies = new Set((archetype?.dataset.cutLabArchetypePresets ?? '').split(' ').filter(Boolean).map(slug => slug.toLowerCase()));
    const archetypeName = getArchetypeDisplayName(archetype, '');
    strategyCheckboxes.forEach(checkbox => {
      const row = checkbox.closest<HTMLElement>('label');
      const isImplied = !checkbox.checked && presetStrategies.has(checkbox.value.toLowerCase());
      row?.classList.toggle('cut-lab-plan-panel__row--implied', isImplied);
      row?.querySelector('.cut-lab-plan-panel__badge--implied')?.remove();
      if (isImplied) {
        const badge = document.createElement('span');
        badge.className = 'cut-lab-plan-panel__badge cut-lab-plan-panel__badge--implied';
        badge.textContent = `Included by ${archetypeName}`;
        row?.querySelector('.cut-lab-plan-panel__row-name')?.after(badge);
      }
    });
    const notice = document.querySelector<HTMLElement>('[data-cut-lab-plan-zero-notice]');
    if (notice) {
      const anyChecked = [...strategyCheckboxes, ...themeCheckboxes]
        .some(checkbox => checkbox.checked);
      notice.classList.toggle('hidden', anyChecked || appliedArchetype !== null);
    }
  };

  const syncArchetypePanel = (
    { appliedArchetype, priorArchetype, appliedGoals, archetypeDefaultGoals, goalOutcome, shouldSyncGoals, displayName }: CutLabArchetypeNotice,
    suppressNotice = false,
  ): void => {
    const notice = document.querySelector<HTMLElement>('[data-cut-lab-archetype-notice]');
    if (shouldSyncGoals && appliedGoals) {
      const turnsByGoal = {
        commander: appliedGoals.commanderByTurn,
        engine: appliedGoals.engineByTurn,
        'representative-line': appliedGoals.representativeLineByTurn,
      };
      for (const [goal, turn] of Object.entries(turnsByGoal)) {
        const input = getGoalInput(goal);
        if (!input) continue;
        input.value = String(turn ?? '');
        syncGoalRow(input);
      }
    }
    if (suppressNotice) return;
    if (!notice) return;

    notice.classList.remove('hidden', 'cut-lab-plan-panel__archetype-notice--ok', 'cut-lab-plan-panel__archetype-notice--kept');
    if (goalOutcome === 'Replaced' && appliedGoals) {
      notice.classList.add('cut-lab-plan-panel__archetype-notice--ok');
      notice.textContent = `Goals set to ${displayName} defaults: commander by T${appliedGoals.commanderByTurn}, engine by T${appliedGoals.engineByTurn}, line by T${appliedGoals.representativeLineByTurn}. Change them in Step 4.`;
    } else if (goalOutcome === 'Kept') {
      notice.classList.add('cut-lab-plan-panel__archetype-notice--kept');
      notice.textContent = archetypeDefaultGoals
        ? `Your custom goals were kept. ${displayName} defaults would be T${archetypeDefaultGoals.commanderByTurn} / T${archetypeDefaultGoals.engineByTurn} / T${archetypeDefaultGoals.representativeLineByTurn} — change them in Step 4.`
        : 'Your custom goals were kept. Change them in Step 4.';
    } else if (priorArchetype !== null && appliedArchetype === null) {
      notice.textContent = 'Archetype cleared. Manual strategies and goals are unchanged.';
    } else {
      notice.classList.add('hidden');
    }
  };

  const renderPlanPanelError = (root: HTMLElement, message: string): void => {
    const error = document.createElement('p');
    error.className = 'form-validation-error';
    error.setAttribute('role', 'alert');
    error.setAttribute('data-cut-lab-decision-error', '');
    error.textContent = message;
    root.prepend(error);
  };

  const setPlanPanelBusyState = (root: HTMLElement, archetype: HTMLInputElement | null): (() => void) => {
    root.setAttribute('aria-busy', 'true');
    const checkboxes = [...getPlanPanelCheckboxes('PlanStrategies'), ...getPlanPanelCheckboxes('PlanThemes')];
    const active = document.activeElement;
    const focusedCheckbox = checkboxes.find(checkbox => checkbox === active);
    const restoreCheckboxes = disableUntilRestored(checkboxes);
    const restoreArchetype = disableUntilRestored(archetype ? [archetype] : []);
    const applying = archetype ? document.createElement('span') : null;
    if (archetype && applying) {
      applying.className = 'cut-lab-plan-panel__applying';
      applying.textContent = 'Applying…';
      const rowName = archetype.closest('label')?.querySelector<HTMLElement>('.cut-lab-plan-panel__row-name');
      if (rowName) {
        rowName.append(' · ', applying);
      }
    }

    return () => {
      root.removeAttribute('aria-busy');
      restoreCheckboxes();
      restoreArchetype();
      // Disabling a focused checkbox can blur it; do not override a user's new focus target.
      if (focusedCheckbox && (!document.activeElement || document.activeElement === document.body)) {
        const target = focusedCheckbox.isConnected
          ? focusedCheckbox
          : getPlanPanelCheckboxes(focusedCheckbox.name as 'PlanStrategies' | 'PlanThemes')
            .find(checkbox => checkbox.value === focusedCheckbox.value);
        target?.focus({ preventScroll: true });
      }
      applying?.previousSibling?.remove();
      applying?.remove();
    };
  };

  // Why: the plan panel sits outside the intake form (D-1's explicit-apply design) — checking or
  // unchecking a box performs its own round trip to /api/cut-lab/plan-apply immediately, rather
  // than waiting for a form submission the panel isn't part of. This reuses the decide/restart
  // transport shape: JSON POST, RequestVerificationToken, same-origin endpoint, busy/error
  // handling and applyServerPatch (T-08-07-03).
  const handlePlanPanelChange = async (isArchetypePick = false): Promise<void> => {
    if (isArchetypePick) {
      hasPickedArchetype = true;
      document.querySelectorAll<HTMLElement>('[data-cut-lab-archetype-reason]').forEach(reason => reason.classList.add('hidden'));
    }
    if (planApplySubmitInFlight || roleOverrideSubmitInFlight) {
      planApplyPendingChange = true;
      return;
    }

    const root = getPlanPanelRoot();
    const form = getForm();
    const persistedState = tryReadSerializedState();
    if (!root || !form || !persistedState) {
      return;
    }

    if (!getStateInput(form)) {
      return;
    }

    const persistedPlanProfile = persistedState.intent?.planProfile;
    const persistedStrategySlugs = persistedPlanProfile?.genericStrategies ?? [];
    const persistedThemeSlugs = (persistedPlanProfile?.commanderThemes ?? []).map(theme => theme.slug);
    const persistedArchetype = persistedPlanProfile?.archetype ?? null;
    const requestedArchetypeInput = document.querySelector<HTMLInputElement>('input[name="PlanArchetype"]:checked');
    const requestedArchetype = requestedArchetypeInput?.value || null;
    if (planApplyChainStart === null) {
      if (persistedState.goals != null) {
        planApplyChainStart = {
          archetype: persistedArchetype,
          goals: persistedState.goals,
          goalsCustomized: persistedState.goalsCustomized ?? null,
        };
      }
      deferredArchetypeNotice = null;
    }
    const isArchetypeChange = requestedArchetype !== persistedArchetype ||
      (planApplyChainStart !== null && requestedArchetype !== planApplyChainStart.archetype);
    // Why: a failed request must still announce the net change from an earlier, superseded success in the same chain.
    const restorePersistedPlanPanel = (): void => {
      if (planApplyPendingChange) return;
      if (deferredArchetypeNotice) {
        syncArchetypePanel(deferredArchetypeNotice);
        deferredArchetypeNotice = null;
      }
      syncPlanPanel(persistedStrategySlugs, persistedThemeSlugs, persistedArchetype);
    };
    if (activeLockRefresh) {
      restorePersistedPlanPanel();
      return;
    }
    const nextState: Partial<CutLabStateSnapshot> = {
      ...persistedState,
      intent: {
        ...(persistedState.intent as CutLabIntentSnapshot),
        planProfile: buildCheckedPlanProfileSnapshot(persistedState.intent?.planProfile),
      },
    };

    const release = beginMutation(v => { planApplySubmitInFlight = v; });
    clearDecisionError();

    const antiForgeryToken = getAntiForgeryToken(form);
    const restoreBusyState = setPlanPanelBusyState(root, isArchetypeChange ? requestedArchetypeInput : null);
    const controller = new AbortController();
    const timeoutId = window.setTimeout(() => controller.abort(), cutLabDecisionTimeoutMs);

    try {
      const headers: Record<string, string> = {
        'Content-Type': 'application/json',
      };
      if (antiForgeryToken !== '') {
        headers.RequestVerificationToken = antiForgeryToken;
      }

      const response = await fetch(cutLabPlanApplyApiEndpoint, {
        method: 'POST',
        headers,
        body: JSON.stringify({
          cutLabStateJson: JSON.stringify(nextState),
          priorArchetype: persistedArchetype,
          chainStartArchetype: planApplyChainStart?.archetype ?? null,
          chainStartGoals: planApplyChainStart?.goals ?? null,
          chainStartGoalsCustomized: planApplyChainStart?.goalsCustomized ?? null,
        }),
        signal: controller.signal,
      });

      if (!response.ok) {
        renderPlanPanelError(root, isArchetypeChange ? cutLabArchetypeApplyErrorCopy : await readErrorMessage(response));
        restorePersistedPlanPanel();
        return;
      }

      const data = await response.json() as CutLabPatchResponse;
      if (!data.patch?.cutLabStateJson) {
        renderPlanPanelError(root, cutLabDecisionErrorCopy);
        if (!planApplyPendingChange) syncPlanPanel(persistedStrategySlugs, persistedThemeSlugs, persistedArchetype);
        return;
      }

      const archetypeNotice: CutLabArchetypeNotice = {
        appliedArchetype: data.appliedArchetype ?? null,
        priorArchetype: persistedArchetype,
        appliedGoals: data.appliedGoals,
        archetypeDefaultGoals: data.archetypeDefaultGoals,
        goalOutcome: data.goalOutcome,
        shouldSyncGoals: data.goalOutcome === 'Replaced' || (data.appliedGoals != null && !goalsEqual(data.appliedGoals, persistedState.goals)),
        displayName: getArchetypeDisplayName(findArchetypeInput(data.appliedArchetype ?? null), 'this archetype'),
      };
      // Why: the patch's state JSON already carries the applied archetype (the server rebuilds the profile before serializing).
      appliedArchetype = archetypeNotice.appliedArchetype;
      applyServerPatch(data.patch, antiForgeryToken);
      // Why: the note follows the committed patch, even when a newer selection is queued.
      const thinThemeNote = document.querySelector<HTMLElement>('[data-cut-lab-thin-theme-note]');
      if (thinThemeNote) {
        thinThemeNote.textContent = data.thinThemeDataNote ?? '';
        thinThemeNote.hidden = !data.thinThemeDataNote;
      }
      syncArchetypePanel(archetypeNotice, planApplyPendingChange);
      if (planApplyPendingChange) {
        deferredArchetypeNotice = archetypeNotice;
      }
      if (!planApplyPendingChange) syncPlanPanel(data.appliedStrategies ?? [], data.appliedThemes ?? [], data.appliedArchetype ?? null);
    } catch (error) {
      renderPlanPanelError(root, isArchetypeChange
        ? cutLabArchetypeApplyErrorCopy
        : (error instanceof DOMException && error.name === 'AbortError' ? cutLabDecisionTimeoutCopy : cutLabDecisionErrorCopy));
      restorePersistedPlanPanel();
    } finally {
      window.clearTimeout(timeoutId);
      release();
      restoreBusyState();
      if (planApplyPendingChange) {
        planApplyPendingChange = false;
        void handlePlanPanelChange();
      } else {
        planApplyChainStart = null;
        deferredArchetypeNotice = null;
      }
    }
  };

  const extractAdjustPayload = (form: HTMLFormElement): { cutLabStateJson: string; cardName: string; delta: number; isAddedBasic: boolean } | null => {
    const stateInput = getStateInput(form);
    const cardNameField = form.querySelector<HTMLInputElement | HTMLSelectElement>('[name="CardName"]');
    const deltaInput = getDeltaInput(form);
    const isAddedBasicInput = getIsAddedBasicInput(form);
    const delta = Number.parseInt(deltaInput?.value ?? '', 10);
    const cardName = cardNameField?.value ?? '';

    if (!stateInput || cardName.trim() === '' || Number.isNaN(delta)) {
      return null;
    }

    return {
      cutLabStateJson: stateInput.value,
      cardName,
      delta,
      isAddedBasic: isAddedBasicInput?.value.trim().toLowerCase() === 'true',
    };
  };

  const setAdjustBusyState = (form: HTMLFormElement, submitter: HTMLButtonElement | null): (() => void) => {
    const row = form.closest<HTMLElement>('tr[data-cut-lab-tuner-row]');
    const buttons = row
      ? Array.from(row.querySelectorAll<HTMLButtonElement>('button[type="submit"]'))
      : Array.from(form.querySelectorAll<HTMLButtonElement>('button[type="submit"]'));
    const restoreControls = disableUntilRestored(buttons);

    const restoreSubmitter = submitter ? setSubmitterBusyState(submitter) : () => undefined;
    row?.setAttribute('aria-busy', 'true');
    return () => {
      restoreControls();

      restoreSubmitter();
      row?.removeAttribute('aria-busy');
    };
  };

  const handleAdjustSubmit = async (form: HTMLFormElement, submitter: HTMLButtonElement | null): Promise<void> => {
    if (adjustSubmitInFlight || isExclusiveMutationInFlight()) {
      return;
    }

    const payload = extractAdjustPayload(form);
    if (!payload) {
      return;
    }

    const release = beginMutation(v => { adjustSubmitInFlight = v; });
    clearDecisionError();

    const antiForgeryToken = getAntiForgeryToken(form);
    const restoreFocus = submitter !== null && submitter === document.activeElement;
    const tunerRow = submitter?.closest<HTMLElement>('[data-cut-lab-tuner-row]');
    const restoreBusyState = setAdjustBusyState(form, submitter);
    const controller = new AbortController();
    const timeoutId = window.setTimeout(() => controller.abort(), cutLabDecisionTimeoutMs);

    try {
      const headers: Record<string, string> = {
        'Content-Type': 'application/json',
      };
      if (antiForgeryToken !== '') {
        headers.RequestVerificationToken = antiForgeryToken;
      }

      const response = await fetch(cutLabAdjustApiEndpoint, {
        method: 'POST',
        headers,
        body: JSON.stringify(payload),
        signal: controller.signal,
      });

      if (!response.ok) {
        renderDecisionError(form, await readErrorMessage(response));
        return;
      }

      const data = await response.json() as CutLabPatchResponse;
      if (!data.patch?.cutLabStateJson) {
        renderDecisionError(form, cutLabDecisionErrorCopy);
        return;
      }

      applyServerPatch(data.patch, antiForgeryToken, {
        adjustedCardName: payload.cardName,
        preserveProposal: true,
        preserveFindings: true,
      });
    } catch (error) {
      renderDecisionError(form, error instanceof DOMException && error.name === 'AbortError'
        ? cutLabDecisionTimeoutCopy
        : cutLabDecisionErrorCopy);
    } finally {
      window.clearTimeout(timeoutId);
      release();
      restoreBusyState();
      if (restoreFocus && document.activeElement === document.body) {
        if (submitter?.isConnected && !submitter.disabled && !submitter.closest('.hidden')) {
          submitter.focus({ preventScroll: true });
        } else {
          const replacement = Array.from(getQuantityTunerBody()?.rows ?? []).find(
            row => row.dataset.cutLabTunerRow === (tunerRow?.dataset.cutLabTunerRow ?? payload.cardName),
          );
          const controls = Array.from(replacement?.querySelectorAll<HTMLButtonElement>('[data-cut-lab-adjust]:enabled') ?? []);
          const control = controls.find(button => button.dataset.cutLabDelta === submitter?.dataset.cutLabDelta) ?? controls[0];
          if (control) {
            control.focus({ preventScroll: true });
          } else {
            const section = getQuantityTunerSection();
            if (section) {
              focusJumpTarget(section);
            }
          }
        }
      }
    }
  };

  const updatePackageContainerVisualState = (container: HTMLDivElement, state: PackageCheckboxState): void => {
    const toggle = getPackageToggle(container);
    if (!toggle) {
      return;
    }

    toggle.indeterminate = state === 'indeterminate';
    toggle.checked = state === 'checked';

    if (state === 'checked') {
      container.classList.add('cutlab-package--locked');
    } else {
      container.classList.remove('cutlab-package--locked');
    }
  };

  const getPackageMemberRows = (packageId: string): HTMLTableRowElement[] =>
    getPoolRows().filter(row => getPackageSelect(row)?.value === packageId);

  const syncPackageState = (packageId: string, index = buildPoolIndex()): void => {
    const container = findPackageContainer(packageId);
    if (!container) {
      return;
    }

    const memberRows = index.rows.filter(row => index.entries.get(row)!.packageId === packageId);
    const memberLocked = memberRows
      .map(row => getLockCheckbox(row))
      .filter((checkbox): checkbox is HTMLInputElement => checkbox !== null)
      .map(checkbox => checkbox.checked);

    const state = api.computePackageCheckboxState(memberLocked);
    updatePackageContainerVisualState(container, state);
    updatePackageMemberCount(container, memberRows.length);
    renderPackageMembers(container, memberRows);
  };

  const syncAllPackageStates = (index = buildPoolIndex()): void => {
    getPackageContainers().forEach(container => {
      const packageId = container.dataset.cutLabPackageId;
      if (packageId) {
        syncPackageState(packageId, index);
      }
    });
  };

  const setKbChips = (container: HTMLElement, labels: string[]): void => {
    container.replaceChildren(...labels.map(label => createTextElement('span', 'kb-chip', label)));
  };

  const renderPackageMembers = (container: HTMLDivElement, rows: HTMLTableRowElement[]): void => {
    const chipArea = container.querySelector<HTMLElement>('.kb-chip-area__chips');
    const emptyHint = container.querySelector<HTMLElement>('.kb-chip-area__empty-hint');

    if (rows.length === 0) {
      if (chipArea) {
        chipArea.replaceChildren();
      }

      if (emptyHint) {
        emptyHint.textContent = 'No cards assigned yet.';
        emptyHint.hidden = false;
      }

      return;
    }

    if (chipArea) {
      setKbChips(chipArea, rows.map(row => toDisplayCardName(row.dataset.cutLabCard ?? '')));
    }

    if (emptyHint) {
      emptyHint.hidden = true;
    }
  };

  const updatePackageMemberCount = (container: HTMLDivElement, memberCount: number): void => {
    const countParagraph = Array.from(container.querySelectorAll<HTMLParagraphElement>('p'))
      .find(element => /member/.test(element.textContent ?? ''));
    if (!countParagraph) {
      return;
    }

    countParagraph.textContent = `${memberCount} member${memberCount === 1 ? '' : 's'}`;
  };

  const escapeHtml = (value: string): string =>
    value
      .replace(/&/g, '&amp;')
      .replace(/</g, '&lt;')
      .replace(/>/g, '&gt;')
      .replace(/"/g, '&quot;')
      .replace(/'/g, '&#39;');

  const setGroupLocks = (checkboxes: Array<HTMLInputElement | null>, locked: boolean): boolean => {
    const changed = checkboxes.filter((checkbox): checkbox is HTMLInputElement =>
      checkbox !== null && !checkbox.disabled && checkbox.checked !== locked);
    changed.forEach(checkbox => { checkbox.checked = locked; });
    return changed.length > 0;
  };

  const applyPackageToggle = (packageId: string, locked: boolean, trigger: HTMLElement): void => {
    if (isAnyCutLabMutationInFlight() || setGroupLocks(getPackageMemberRows(packageId).map(getLockCheckbox), locked)) {
      handleLockChange(locked, undefined, trigger);
    }
  };

  const toggleRoleLock = (roleKey: string, trigger: HTMLElement): void => {
    const lockableMembers = getLockableRoleCheckboxes(roleKey);
    const nextLockedState = !areAllLocked(lockableMembers);
    if (setGroupLocks(lockableMembers, nextLockedState)) {
      handleLockChange(nextLockedState, undefined, trigger);
    }
  };

  const updateFloorRow = (row: HTMLTableRowElement, input: HTMLInputElement, isUserSet: boolean): void => {
    const floor = clampFloorValue(input);
    setFloorUserSetState(row, isUserSet);
    updateFloorRowMarker(row, floor);
  };

  const clearPendingNewPackageUi = (): void => {
    pendingNewPackageTarget = null;
    const row = document.querySelector<HTMLElement>('[data-cut-lab-new-package-row]');
    const input = document.querySelector<HTMLInputElement>('[data-cut-lab-new-package-input]');
    if (row) {
      row.classList.add('hidden');
    }

    if (input) {
      input.value = '';
    }

    document.querySelectorAll<HTMLSelectElement>('select[data-cut-lab-package-card]').forEach(select => {
      if (select.value === newPackageOptionValue) {
        select.value = unlockedPoolOptionValue;
        window.DeckFlow?.refreshDfSelect?.(select);
      }
    });
  };

  const showNewPackageUi = (select: HTMLSelectElement): void => {
    pendingNewPackageTarget = { select };
    const row = document.querySelector<HTMLElement>('[data-cut-lab-new-package-row]');
    const input = document.querySelector<HTMLInputElement>('[data-cut-lab-new-package-input]');
    if (!row || !input) {
      return;
    }

    row.classList.remove('hidden');
    input.value = '';
    for (let ancestor = row.parentElement; ancestor; ancestor = ancestor.parentElement) {
      if (ancestor instanceof HTMLDetailsElement) ancestor.open = true;
    }
    input.focus();
    input.scrollIntoView?.({ block: 'center' });
  };

  const buildPackageId = (name: string): string => {
    generatedPackageCounter += 1;
    const slug = name
      .trim()
      .toLowerCase()
      .replace(/[^a-z0-9]+/g, '-')
      .replace(/^-+|-+$/g, '');
    return `pkg-${slug || 'package'}-${generatedPackageCounter}`;
  };

  const createPackageContainer = (packageId: string, packageName: string): HTMLDivElement | null => {
    const insertionPoint = document.querySelector<HTMLElement>('[data-cut-lab-new-package-row]')?.closest<HTMLElement>('.card-picker__rows');
    const packageContainerParent = insertionPoint?.parentElement;
    if (!insertionPoint || !packageContainerParent) {
      return null;
    }

    const container = document.createElement('div');
    container.className = 'result-panel nested-panel';
    container.dataset.cutLabPackageId = packageId;
    container.dataset.cutLabPackageName = packageName;
    container.innerHTML =
      `<div class="panel-heading">` +
      `<div><h2>${escapeHtml(packageName)}</h2><p>0 members</p></div>` +
      `<div class="panel-heading__actions">` +
      `<label class="kb-chip" for="cut-lab-package-lock-${escapeHtml(packageId)}">` +
      `<input id="cut-lab-package-lock-${escapeHtml(packageId)}" type="checkbox" data-cut-lab-lock-control data-cut-lab-package-toggle="${escapeHtml(packageId)}" />` +
      `<span>Lock package</span>` +
      `</label>` +
      `<button type="button" class="clear-cache-button" data-cut-lab-package-delete="${escapeHtml(packageId)}">Delete package</button>` +
      `</div></div>` +
      `<div class="kb-chip-area__chips"></div>` +
      `<p class="kb-chip-area__empty-hint">No cards assigned yet.</p>`;

    packageContainerParent.insertBefore(container, insertionPoint);
    return container;
  };

  const addPackageOptionToSelects = (packageId: string, packageName: string): void => {
    document.querySelectorAll<HTMLSelectElement>('select[data-cut-lab-package-card]').forEach(select => {
      const hasExistingOption = Array.from(select.options).some(option => option.value === packageId);
      if (hasExistingOption) {
        return;
      }

      const newOption = new Option(packageName, packageId);
      const newPackageOption = Array.from(select.options).find(option => option.value === newPackageOptionValue);
      if (newPackageOption) {
        select.add(newOption, newPackageOption);
      } else {
        select.add(newOption);
      }

      window.DeckFlow?.refreshDfSelect?.(select);
    });
  };

  const savePendingNewPackage = (): void => {
    if (!pendingNewPackageTarget) {
      return;
    }

    const input = document.querySelector<HTMLInputElement>('[data-cut-lab-new-package-input]');
    const packageName = input?.value.trim() ?? '';
    if (packageName === '') {
      input?.focus();
      return;
    }

    const packageId = buildPackageId(packageName);
    addPackageOptionToSelects(packageId, packageName);
    pendingNewPackageTarget.select.value = packageId;
    window.DeckFlow?.refreshDfSelect?.(pendingNewPackageTarget.select);
    createPackageContainer(packageId, packageName);
    clearPendingNewPackageUi();

    refreshAndSerialize();
  };

  const removePackageOptionFromSelects = (packageId: string): void => {
    document.querySelectorAll<HTMLSelectElement>('select[data-cut-lab-package-card]').forEach(select => {
      if (select.value === packageId) {
        select.value = unlockedPoolOptionValue;
      }

      Array.from(select.options)
        .filter(option => option.value === packageId)
        .forEach(option => option.remove());

      window.DeckFlow?.refreshDfSelect?.(select);
    });
  };

  const deletePackage = (packageId: string): void => {
    if (isAnyCutLabMutationInFlight()) {
      return;
    }

    const packageName = getPackageName(packageId);
    const confirmed = window.confirm(
      `Delete package '${packageName}'? Cards return to the unlocked pool — this doesn't discard them.`,
    );
    if (!confirmed) {
      return;
    }

    const unlocked = setGroupLocks(getPackageMemberRows(packageId).map(getLockCheckbox), false);
    removePackageOptionFromSelects(packageId);
    findPackageContainer(packageId)?.remove();
    if (unlocked) {
      handleLockChange(false);
    } else {
      refreshAndSerialize();
    }
  };

  const handlePackageSelectChange = (select: HTMLSelectElement): void => {
    const row = select.closest<HTMLTableRowElement>('tr[data-cut-lab-card]');
    if (!row) {
      return;
    }

    if (select.value === newPackageOptionValue) {
      showNewPackageUi(select);
      return;
    }

    clearPendingNewPackageUi();
    refreshAndSerialize();
  };

  const updateConstraintsSummary = (index = buildPoolIndex()): void => {
    const lockedChips = document.querySelector<HTMLElement>('[data-cut-lab-constraints-locked-chips]');
    const lockedMore = document.querySelector<HTMLElement>('[data-cut-lab-constraints-locked-more]');
    const packageCount = document.querySelector<HTMLElement>('[data-cut-lab-constraints-package-count]');
    const packageChips = document.querySelector<HTMLElement>('[data-cut-lab-constraints-package-chips]');
    const roleCount = document.querySelector<HTMLElement>('[data-cut-lab-constraints-role-count]');
    const roleChips = document.querySelector<HTMLElement>('[data-cut-lab-constraints-role-chips]');
    const roleCaption = document.querySelector<HTMLElement>('[data-cut-lab-constraints-role-caption]');
    const roleMore = document.querySelector<HTMLElement>('[data-cut-lab-constraints-role-more]');
    const roleHint = document.querySelector<HTMLElement>('[data-cut-lab-constraints-role-hint]');
    const packages = getPackageContainers();
    const roleButtons = getRoleLockButtons();
    const lockedRows = index.rows.filter(row => index.entries.get(row)!.checkbox?.checked);
    const unprotectedRoles = roleButtons
      .filter(button => button.getAttribute('aria-pressed') !== 'true');
    const unprotectedRoleChips = unprotectedRoles
      .slice(0, 3);

    if (lockedChips) {
      setKbChips(lockedChips, lockedRows.slice(0, 3).map(row => toDisplayCardName(row.dataset.cutLabCard ?? '')));
    }

    if (lockedMore) {
      const lockedCardCount = lockedRows.reduce((total, row) => total + index.entries.get(row)!.quantity, 0);
      const shownLockedCardCount = lockedRows
        .slice(0, 3)
        .reduce((total, row) => total + index.entries.get(row)!.quantity, 0);
      const remainingLockedCards = Math.max(0, lockedCardCount - shownLockedCardCount);
      lockedMore.textContent = `+${remainingLockedCards} more`;
      lockedMore.hidden = remainingLockedCards === 0;
    }

    const lockedPackages = packages.filter(container => container.classList.contains('cutlab-package--locked'));

    if (packageCount) {
      packageCount.textContent = `${lockedPackages.length}/${packages.length}`;
    }

    if (packageChips) {
      setKbChips(packageChips, lockedPackages.slice(0, 3).map(container => container.dataset.cutLabPackageName ?? ''));
    }

    if (roleCount) {
      roleCount.textContent = `${roleButtons.length - unprotectedRoles.length}/${roleButtons.length}`;
    }

    if (roleCaption) {
      roleCaption.hidden = unprotectedRoles.length === 0;
    }

    if (roleHint) {
      roleHint.hidden = unprotectedRoles.length === 0;
    }

    if (roleMore) {
      const remainingRoleCount = Math.max(0, unprotectedRoles.length - 3);
      roleMore.textContent = `+${remainingRoleCount} more`;
      roleMore.hidden = remainingRoleCount === 0;
    }

    if (roleChips) {
      setKbChips(roleChips, unprotectedRoleChips
        .map(button => button.closest<HTMLElement>('.cutlab-role-group')?.querySelector('summary')?.textContent?.split('·')[0]?.trim() ?? ''));
    }
  };

  const refreshDerivedLockUi = (index: ReturnType<typeof buildPoolIndex>): void => {
    updateLockedCountChip(index);
    updatePoolFilterState(index);
    syncAllPackageStates(index);
    syncRoleGroupLockState(index);
    syncRoleLockButtons(index);
    updateConstraintsSummary(index);
  };

  const refreshAndSerialize = (syncDecisionForms = true, readState = tryReadSerializedState): void => {
    const index = buildPoolIndex();
    refreshDerivedLockUi(index);
    const serializedState = api.buildCutLabStateJson(buildSnapshotFromDom(index, readState));
    writeStateToHiddenInput(serializedState);
    if (syncDecisionForms) {
      writeDecisionStateToHiddenInputs(serializedState);
    }
  };

  const createLockRefreshErrorAlert = (): HTMLElement => {
    const alert = createTextElement('p', 'cutlab-degradation-note', cutLabLockRefreshErrorCopy);
    alert.setAttribute('role', 'alert');
    return alert;
  };

  const renderRowLockRefreshError = (section: Element): void => {
    section.querySelector('[data-cut-lab-row-lock-error]')?.remove();
    const alert = createLockRefreshErrorAlert();
    alert.dataset.cutLabRowLockError = '';
    const dismiss = createTextElement('button', 'cutlab-decision-btn', 'Dismiss');
    dismiss.setAttribute('type', 'button');
    dismiss.addEventListener('click', () => alert.remove());
    alert.appendChild(dismiss);
    section.querySelector('summary')?.after(alert);
  };

  const getLatestDecisions = (state: Partial<CutLabStateSnapshot> | null): Map<string, CutLabStateDecision> => {
    const latestDecisions = new Map<string, CutLabStateDecision>();
    for (const decision of state?.decisions ?? []) {
      const name = normalizeAsciiCase(decision.cardName);
      const latest = latestDecisions.get(name);
      if (!latest || decision.ordinal >= latest.ordinal) {
        latestDecisions.set(name, decision);
      }
    }
    return latestDecisions;
  };

  const softKeepKindOf = (kind: CutLabStateDecision['kind'] | undefined): 'kept' | 'deferred' | null => {
    if (kind === 'Rejected' || kind === 1) {
      return 'kept';
    }
    if (kind === 'Deferred' || kind === 2) {
      return 'deferred';
    }
    return null;
  };

  const postLockRefresh = async (
    proposal: HTMLElement | null,
    previousStateJson: string,
    trigger?: HTMLElement,
  ): Promise<void> => {
    const rowLock = trigger instanceof HTMLButtonElement && trigger.dataset.cutLabRowLock !== undefined ? trigger : undefined;
    const form = getForm();
    const stateInput = form ? getStateInput(form) : null;
    if (!form || !stateInput) {
      return;
    }

    const antiForgeryToken = getAntiForgeryToken(form);
    const headers: Record<string, string> = { 'Content-Type': 'application/json' };
    if (antiForgeryToken !== '') {
      headers.RequestVerificationToken = antiForgeryToken;
    }

    const controller = new AbortController();
    const patchRevision = serverPatchRevision;
    const decisionForm = proposal?.querySelector<HTMLFormElement>('form[data-cut-lab-decide-form]');
    const restoreButtons = setDecisionButtonsBusy(decisionForm ?? form, null);
    trigger?.setAttribute('aria-busy', 'true');
    const release = beginMutation(inFlight => {
      activeLockRefresh = inFlight;
    });
    const timeout = window.setTimeout(() => controller.abort(), cutLabDecisionTimeoutMs);
    let patch: CutLabUiPatch | undefined;
    try {
      const response = await fetch(getCutLabRefreshApi(), {
        method: 'POST',
        headers,
        body: JSON.stringify({ cutLabStateJson: stateInput.value }),
        signal: controller.signal,
      });
      if (response.ok) {
        const data = await response.json() as CutLabPatchResponse;
        patch = data.patch ?? undefined;
      }
    } catch {
      // Restore the pre-click state below unless superseded.
    } finally {
      window.clearTimeout(timeout);
      restoreButtons();
      trigger?.removeAttribute('aria-busy');
      release();
    }

    // A refresh must not replace a mutation already applied or still awaiting its response.
    if (patchRevision !== serverPatchRevision || isAnyCutLabMutationInFlight()) {
      return;
    }

    if (patch?.cutLabStateJson && !controller.signal.aborted) {
      applyServerPatch(patch, antiForgeryToken);
      return;
    }

    writeDecisionStateToHiddenInputs(previousStateJson);
    restoreLockCheckboxesFromState();

    const section = rowLock?.closest('#cut-lab-section-kept, #cut-lab-section-deferred');
    if (section) {
      renderRowLockRefreshError(section);
    } else if (trigger?.isConnected) {
      const alert = createLockRefreshErrorAlert();
      alert.dataset.cutLabLockRefreshError = '';
      (trigger.closest('label') ?? trigger).after(alert);
    } else {
      renderDecisionError(decisionForm ?? form, cutLabLockRefreshErrorCopy);
    }
  };

  const readLockMap = (state: Partial<CutLabStateSnapshot> | null): Map<string, boolean> =>
    new Map(state?.pool?.map(card => [normalizeAsciiCase(card.name), card.isLocked]));

  const restoreLockCheckboxesFromState = (): void => {
    const locks = readLockMap(tryReadSerializedState());
    getPoolRows().forEach(row => {
      const checkbox = getLockCheckbox(row);
      if (checkbox) {
        checkbox.checked = locks.get(normalizeAsciiCase(row.dataset.cutLabCard ?? '')) ?? false;
      }
    });
    refreshDerivedLockUi(buildPoolIndex());
  };

  const handleLockChange = (locked: boolean, rowLock?: HTMLButtonElement, trigger?: HTMLElement): void => {
    document.querySelector('[data-cut-lab-lock-refresh-error]')?.remove();
    if (isAnyCutLabMutationInFlight()) {
      restoreLockCheckboxesFromState();
      return;
    }

    // Only reuse a parsed snapshot while the hidden input still has the same value.
    const stateCache: NonNullable<Parameters<typeof tryReadSerializedState>[0]> = { state: null };
    const readState = () => tryReadSerializedState(stateCache);
    const form = getForm();
    const previousStateJson = form ? getStateInput(form)?.value ?? '' : '';
    const previousState = readState();
    refreshAndSerialize(true, readState);

    const latestDecisions = getLatestDecisions(previousState);
    const previousLocks = readLockMap(previousState);
    const softKeepChanged = readState()?.pool?.some(card => {
      const name = normalizeAsciiCase(card.name);
      const kind = latestDecisions.get(name)?.kind;
      return softKeepKindOf(kind) !== null
        && previousLocks.get(name) !== card.isLocked;
    });

    const proposal = getProposalCard();
    const cardName = proposal?.dataset.cutLabCard ?? '';
    const proposedRow = cardName ? getCardRowByName(cardName) : null;
    const lockedProposalName = proposedRow && getLockCheckbox(proposedRow)?.checked ? cardName : '';
    const proposalNowLocked = locked && Boolean(lockedProposalName);
    const terminalProposalUnlocked = !locked && proposal !== null && !cardName;
    const shouldRefresh = Boolean(softKeepChanged) || Boolean(rowLock) || proposalNowLocked || terminalProposalUnlocked;
    if (shouldRefresh) {
      void postLockRefresh(proposal, previousStateJson, trigger);
    }
  };

  const attachRowHandlers = (): void => {
    getPoolRows().forEach(row => {
      const checkbox = getLockCheckbox(row);
      if (checkbox) {
        checkbox.addEventListener('change', () => {
          handleLockChange(checkbox.checked, undefined, checkbox);
        });
      }

      const select = getPackageSelect(row);
      if (select) {
        select.addEventListener('change', () => {
          if (roleOverrideSubmitInFlight) return;
          handlePackageSelectChange(select);
        });
      }
    });

    getFloorRows().forEach(({ row, input }) => {
      const handleFloorChange = (): void => {
        if (roleOverrideSubmitInFlight) return;
        updateFloorRow(row, input, true);
        refreshAndSerialize();
      };

      input.addEventListener('input', handleFloorChange);
      input.addEventListener('change', handleFloorChange);
    });
  };

  const syncTagRoleProvenance = (provenance: Record<string, string[]>): void => {
    const cardText = getCardTextData();
    for (const entry of Object.values(cardText)) {
      delete entry.tagRoleKeys;
    }
    for (const [cardName, keys] of Object.entries(provenance)) {
      if (keys.length === 0) continue;
      const entry = cardText[cardName] ??= {};
      entry.tagRoleKeys = keys.join(',');
    }
  };

  const renderPoolRoleList = (
    cell: HTMLElement, roleKeys: string[], roleLabel: string, tagRoleKeys: string[],
  ): void => {
    const existingList = cell.querySelector<HTMLElement>('.cutlab-role-list');
    let badge = cell.querySelector<HTMLElement>('.cutlab-role-tag-chip');
    const edited = cell.querySelector('.cutlab-role-edited-chip');
    if (!roleLabel && tagRoleKeys.length === 0) {
      existingList?.remove();
      badge?.remove();
      return;
    }
    const list = existingList ?? createTextElement('div', 'cutlab-role-list', '');
    if (!existingList) {
      cell.insertBefore(list, edited ?? badge);
    }
    if (tagRoleKeys.length === 0) {
      list.textContent = roleLabel;
      badge?.remove();
      return;
    }
    const labels = getRoleLabels();
    list.replaceChildren();
    roleKeys.forEach((key, index) => {
      list.append(`${index === 0 ? '' : ' · '}${labels[key] ?? key}`);
      if (tagRoleKeys.includes(key)) {
        const marker = createTextElement('span', 'cutlab-role-list__tag', '◆');
        marker.setAttribute('aria-label', 'role from oracle tags');
        list.append(marker);
      }
    });
    if (!badge) {
      badge = createTextElement('span', 'cutlab-role-tag-chip', 'Tag role');
    }
    badge.title = `Role from Scryfall oracle tags: ${tagRoleKeys.map(key => labels[key] ?? key).join(', ')}`;
    (edited ?? list).after(badge);
  };

  const reconcileTagRoleMarkers = (allCards: boolean, editedCard?: string): void => {
    const cardText = getCardTextData();
    if (allCards) {
      const labels = getRoleLabels();
      document.querySelectorAll<HTMLTableRowElement>('tr[data-cut-lab-card]').forEach(row => {
        const cardName = row.dataset.cutLabCard ?? '';
        if (cardName === editedCard) return;
        const cell = row.querySelector<HTMLElement>('[data-label="Type / role"]');
        if (!cell) return;
        const tagRoleKeys = getTagRoleKeys(cardText[cardName]);
        if (tagRoleKeys.length === 0 && !cell.querySelector('.cutlab-role-tag-chip, .cutlab-role-list__tag')) return;
        const roleKeys = (row.dataset.cutLabRole ?? '').split(/\s+/).filter(Boolean);
        const roleLabel = roleKeys.map(key => labels[key] ?? key).join(' · ');
        renderPoolRoleList(cell, roleKeys, roleLabel, tagRoleKeys);
      });
    }

    const legendText = '◆ = role from Scryfall oracle tags.';
    document.querySelectorAll<HTMLElement>('details[data-cut-lab-group-role]').forEach(group => {
      const container = group.querySelector('.kb-chip-area__chips');
      if (!container) return;
      const key = group.dataset.cutLabGroupRole ?? '';
      let hasTagMember = false;
      container.querySelectorAll<HTMLElement>('[data-cut-lab-chip-card]').forEach(chip => {
        const cardName = chip.dataset.cutLabChipCard ?? '';
        const tagLabel = `${toDisplayCardName(cardName)}, role from oracle tags`;
        const wasTagged = chip.getAttribute('aria-label') === tagLabel;
        const isTagged = allCards || cardName === editedCard
          ? chip.matches('button') && getTagRoleKeys(cardText[cardName]).includes(key)
          : wasTagged;
        if (isTagged && !wasTagged) {
          chip.append(' ◆');
          chip.setAttribute('aria-label', tagLabel);
        } else if (!isTagged && wasTagged) {
          chip.textContent = (chip.textContent ?? '').replace(/ ◆$/, '');
          chip.removeAttribute('aria-label');
        }
        hasTagMember ||= isTagged;
      });
      const legend = [...group.querySelectorAll('.cutlab-role-group__help')]
        .find(help => help.textContent === legendText);
      if (hasTagMember && !legend) {
        container.after(createTextElement('p', 'cutlab-role-group__help', legendText));
      } else if (!hasTagMember) {
        legend?.remove();
      }
    });
  };

  const applyRoleEditToPage = (cardName: string, roleKeys: string[], roleLabel: string, roleEdited: boolean): void => {
    const rows = Array.from(document.querySelectorAll<HTMLTableRowElement>('tr[data-cut-lab-card]'));
    const entry = getCardTextData()[cardName] ?? {};
    const tagRoleKeys = getTagRoleKeys(entry);
    rows.filter(row => row.dataset.cutLabCard === cardName).forEach(row => {
      row.dataset.cutLabRole = roleKeys.join(' ');
      const cell = row.querySelector<HTMLElement>('[data-label="Type / role"]');
      if (!cell) return;
      const edited = cell.querySelector<HTMLElement>('.cutlab-role-edited-chip');
      if (roleEdited && !edited) cell.append(createTextElement('span', 'cutlab-role-edited-chip', 'Edited'));
      if (!roleEdited) edited?.remove();
      renderPoolRoleList(cell, roleKeys, roleLabel, tagRoleKeys);
    });
    const groups = Array.from(document.querySelectorAll<HTMLElement>('details[data-cut-lab-group-role]'));
    const template = Array.from(document.querySelectorAll<HTMLElement>('details[data-cut-lab-group-role] [data-cut-lab-chip-card]')).find(chip => chip.dataset.cutLabChipCard === cardName)?.cloneNode(true) as HTMLElement | undefined;
    // Why: role groups use the server comparer rank, independent of commander pinning in the pool.
    const order = getAlphabeticalPoolRows().map(row => row.dataset.cutLabCard);
    const cardPosition = order.indexOf(cardName);
    groups.forEach(group => {
      const key = group.dataset.cutLabGroupRole ?? '';
      const container = group.querySelector<HTMLElement>('.kb-chip-area__chips');
      const chips = Array.from(group.querySelectorAll<HTMLElement>('[data-cut-lab-chip-card]'));
      const own = chips.filter(chip => chip.dataset.cutLabChipCard === cardName);
      if (roleKeys.includes(key) && own.length === 0 && template && container) {
        const next = chips.find(chip => order.indexOf(chip.dataset.cutLabChipCard) > cardPosition);
        container.insertBefore(template.cloneNode(true), next ?? null);
      }
      if (!roleKeys.includes(key)) own.forEach(chip => chip.remove());
      const count = rows.filter(row => (row.dataset.cutLabRole ?? '').split(' ').includes(key)).reduce((sum, row) => sum + (Number(row.dataset.cutLabQuantity) || 1), 0);
      const countSpan = group.querySelector<HTMLElement>('[data-cut-lab-group-count]');
      if (countSpan) countSpan.textContent = String(count);
      const hasChips = !!container?.querySelector('[data-cut-lab-chip-card]');
      if (container) container.hidden = !hasChips;
      const hint = group.querySelector<HTMLElement>('.kb-chip-area__empty-hint');
      if (hint) hint.hidden = hasChips;
    });
    entry.roles = roleLabel; entry.roleKeys = roleKeys.join(' ');
    if (roleEdited) entry.roleEdited = 'true'; else delete entry.roleEdited;
    getCardTextData()[cardName] = entry;
  };

  type RoleEdit = { cardName: string; role: string; operation: string };
  const submitRoleFormNatively = (edit: RoleEdit, stateJson: string): void => {
    const source = document.querySelector<HTMLFormElement>('[data-cut-lab-role-override-form]');
    const main = getForm();
    if (!source || !main) return;
    const form = document.createElement('form'); form.method = 'post'; form.action = source.action;
    const token = main.querySelector<HTMLInputElement>(`input[name="${cutLabAntiForgeryFieldName}"]`);
    const fields: Record<string, string> = { CutLabStateJson: stateJson, CardName: edit.cardName, Operation: edit.operation };
    // Preserve the wire origin captured when the dialog opened.
    const originStep = source.querySelector<HTMLInputElement>('[data-cut-lab-role-origin-step]')?.value;
    if (originStep !== undefined) fields.originStep = originStep;
    if (edit.role) fields.Role = edit.role;
    if (token) fields[token.name] = token.value;
    Object.entries(fields).forEach(([name, value]) => { const input = document.createElement('input'); input.type = 'hidden'; input.name = name; input.value = value; form.append(input); });
    document.body.append(form); form.submit();
  };

  const submitRoleEdit = async (edit: RoleEdit, submitter: HTMLButtonElement | null): Promise<void> => {
    if (isAnyCutLabMutationInFlight()) return;
    const form = getForm();
    const block = document.querySelector<HTMLElement>('[data-cut-lab-role-block]');
    if (!form || !block) return;
    const stateJson = getStateInput(form)?.value ?? '';
    const token = getAntiForgeryToken(form);
    const status = block.querySelector<HTMLElement>('[data-cut-lab-role-status]');
    const controls = Array.from(block.querySelectorAll<HTMLInputElement | HTMLButtonElement>('input, button'));
    controls.push(...Array.from(document.querySelectorAll<HTMLButtonElement>('[data-cutlab-modal-lock], [data-cutlab-modal-close]')));
    const disabled = controls.map(control => control.disabled);
    const release = beginMutation(v => { roleOverrideSubmitInFlight = v; }); block.setAttribute('aria-busy', 'true');
    controls.forEach(control => { control.disabled = true; });
    const restoreBusy = submitter ? setSubmitterBusyState(submitter) : () => {};
    const dialog = getCardModal();
    const blockCancel = (event: Event): void => { event.preventDefault(); };
    dialog?.addEventListener('cancel', blockCancel);
    const controller = new AbortController();
    const timeout = window.setTimeout(() => controller.abort(), cutLabDecisionTimeoutMs);
    let fallback = false;
    let updated = false;
    try {
      const response = await fetch(cutLabRoleOverrideApiEndpoint, { method: 'POST', headers: { 'Content-Type': 'application/json', RequestVerificationToken: token }, body: JSON.stringify({ cutLabStateJson: stateJson, ...edit }), signal: controller.signal });
      const data = await response.json() as CutLabRoleOverrideResponse;
      if (!response.ok) {
        if (data.formFallback) { fallback = true; submitRoleFormNatively(edit, stateJson); return; }
        if (status) { status.textContent = data.message || 'Unable to update roles.'; status.focus(); }
        return;
      }
      if (data.unchanged) { if (status) status.textContent = 'No change to roles.'; return; }
      if (!data.patch) throw new Error('Missing role edit patch.');
      applyServerPatch(data.patch, token, { roleEdit: data });
      if (status) status.textContent = 'Roles updated.';
      updated = true;
    } catch (error) {
      if (status) { status.textContent = error instanceof Error ? error.message : 'Unable to update roles.'; status.focus(); }
    } finally {
      window.clearTimeout(timeout);
      if (!fallback) {
        restoreBusy();
        controls.forEach((control, i) => { control.disabled = disabled[i]; });
        release();
        block.removeAttribute('aria-busy'); dialog?.removeEventListener('cancel', blockCancel);
        if (updated) {
          if (submitter?.isConnected) submitter.focus(); else status?.focus();
        }
      }
    }
  };

  const blockRoleStateWriter = (event: Event): void => {
    if (roleOverrideSubmitInFlight && (!(event.target instanceof Element) || !event.target.closest('[data-cut-lab-role-block]'))) {
      event.preventDefault(); event.stopImmediatePropagation();
    }
  };
  document.addEventListener('click', blockRoleStateWriter, true);
  document.addEventListener('submit', blockRoleStateWriter, true);
  document.addEventListener('submit', event => {
    if (!(event.target instanceof HTMLFormElement) || !event.target.matches('[data-cut-lab-role-override-form]')) return;
    event.preventDefault();
    const form = event.target;
    const submitter = (event as SubmitEvent).submitter as HTMLButtonElement | null;
    const operation = submitter?.value ?? '';
    void submitRoleEdit({ cardName: form.querySelector<HTMLInputElement>('[name="CardName"]')?.value ?? '', role: '', operation }, submitter);
  });

  const attachPoolFilterHandlers = (): void => {
    const filterContainer = getPoolFilterContainer();
    if (!filterContainer) {
      return;
    }

    filterContainer.hidden = false;

    Array.from(filterContainer.querySelectorAll<HTMLInputElement>('input[name="CutLabPoolFilter"]'))
      .forEach(input => {
        input.addEventListener('change', () => {
          updatePoolFilterState();
        });
      });

    const searchInput = getPoolSearchInput();
    if (searchInput) {
      searchInput.addEventListener('input', () => {
        updatePoolFilterState();
      });
    }
  };

  const attachSubtypeSearchHandlers = (): void => {
    const searchInput = getSubtypeSearchInput();
    if (!searchInput) {
      return;
    }

    // Debounce so the pool scan + chip rebuild fires once per typing pause, not per keystroke.
    let debounceId = 0;
    searchInput.addEventListener('input', () => {
      window.clearTimeout(debounceId);
      debounceId = window.setTimeout(renderSubtypeSearchResults, 120);
    });
  };

  const attachPackageHandlers = (): void => {
    if (packageHandlersAttached) {
      return;
    }

    packageHandlersAttached = true;

    document.addEventListener('change', event => {
      const target = event.target;
      if (!(target instanceof HTMLInputElement)) {
        return;
      }

      const packageId = target.dataset.cutLabPackageToggle;
      if (!packageId) {
        return;
      }

      applyPackageToggle(packageId, target.checked, target);
    });

    document.addEventListener('click', event => {
      const target = event.target;
      if (!(target instanceof HTMLElement)) {
        return;
      }

      const lockButton = target.closest<HTMLButtonElement>('[data-cut-lab-proposal-lock], [data-cut-lab-row-lock]');
      if (lockButton && !lockButton.hidden) {
        const rowCardName = lockButton.dataset.cutLabRowLock;
        const cardName = rowCardName ?? lockButton.closest<HTMLElement>('.cutlab-proposal')?.dataset.cutLabCard;
        const row = cardName ? getCardRowByName(cardName) : null;
        const checkbox = row ? getLockCheckbox(row) : null;
        if (checkbox && !checkbox.disabled && !checkbox.checked) {
          checkbox.checked = true;
          handleLockChange(true, rowCardName === undefined ? undefined : lockButton, lockButton);
        }
        return;
      }

      const lockRoleButton = target.closest<HTMLElement>('[data-cut-lab-lock-role], [data-cut-lab-floor-lock-role]');
      const lockRoleKey = lockRoleButton ? roleKeyOf(lockRoleButton) : '';
      if (lockRoleKey) {
        toggleRoleLock(lockRoleKey, lockRoleButton!);
        return;
      }

      const roleChipButton = target.closest<HTMLButtonElement>('button[data-cut-lab-chip-card]');
      if (roleChipButton?.dataset.cutLabChipCard) {
        openCardModal(roleChipButton.dataset.cutLabChipCard);
        return;
      }

      const floorResetButton = target.closest<HTMLElement>('[data-cut-lab-floor-reset]');
      if (floorResetButton?.dataset.cutLabFloorReset) {
        const row = floorResetButton.closest<HTMLTableRowElement>('tr[data-cut-lab-floor-row]');
        const input = row?.querySelector<HTMLInputElement>('input[data-cut-lab-floor]');
        const defaultValue = floorResetButton.dataset.cutLabFloorDefault ?? '';
        if (row && input) {
          input.value = defaultValue;
          updateFloorRow(row, input, false);
          refreshAndSerialize();
        }
        return;
      }

      const deleteButton = target.closest<HTMLElement>('[data-cut-lab-package-delete]');
      if (deleteButton?.dataset.cutLabPackageDelete) {
        deletePackage(deleteButton.dataset.cutLabPackageDelete);
        return;
      }

      if (target.closest('[data-cut-lab-new-package-save]')) {
        savePendingNewPackage();
        return;
      }

      if (target.closest('[data-cut-lab-new-package-cancel]')) {
        clearPendingNewPackageUi();
        return;
      }

      if (target.closest('[data-cut-lab-recalculate]')) {
        saveReferencePosition();
        getForm()?.requestSubmit();
      }
    });

    const input = document.querySelector<HTMLInputElement>('[data-cut-lab-new-package-input]');
    if (input) {
      input.addEventListener('keydown', event => {
        if (event.key === 'Enter') {
          event.preventDefault();
          savePendingNewPackage();
        }

        if (event.key === 'Escape') {
          clearPendingNewPackageUi();
        }
      });
    }
  };

  const attachDecisionSubmitHandler = (): void => {
    if (decisionHandlersAttached) {
      return;
    }

    decisionHandlersAttached = true;

    document.addEventListener('submit', event => {
      const target = event.target;
      if (!(target instanceof HTMLFormElement) || !isDecisionForm(target)) {
        return;
      }

      event.preventDefault();
      void handleDecisionSubmit(
        target,
        event instanceof SubmitEvent && event.submitter instanceof HTMLButtonElement ? event.submitter : null,
      );
    });
  };

  const attachAdjustSubmitHandler = (): void => {
    document.addEventListener('submit', event => {
      const target = event.target;
      if (!(target instanceof HTMLFormElement) || !isAdjustForm(target)) {
        return;
      }

      event.preventDefault();
      void handleAdjustSubmit(
        target,
        event instanceof SubmitEvent && event.submitter instanceof HTMLButtonElement ? event.submitter : null,
      );
    });
  };

  const attachRestartRoundsSubmitHandler = (): void => {
    if (restartRoundsHandlersAttached) {
      return;
    }

    restartRoundsHandlersAttached = true;

    document.addEventListener('submit', event => {
      const target = event.target;
      if (!(target instanceof HTMLFormElement) || !isRestartRoundsForm(target)) {
        return;
      }

      event.preventDefault();
      void handleRestartRoundsSubmit(
        target,
        event instanceof SubmitEvent && event.submitter instanceof HTMLButtonElement ? event.submitter : null,
      );
    });
  };

  const attachPlanPanelChangeHandler = (): void => {
    if (planPanelHandlersAttached) {
      return;
    }

    planPanelHandlersAttached = true;

    document.addEventListener('change', event => {
      const target = event.target;
      if (!(target instanceof HTMLElement) || !target.closest('[data-cut-lab-plan-panel]')) {
        return;
      }

      if (!(target instanceof HTMLInputElement) || (target.type !== 'checkbox' && target.type !== 'radio')) {
        return;
      }

      if (target.name !== 'PlanStrategies' && target.name !== 'PlanThemes' && target.name !== 'PlanArchetype') {
        return;
      }

      void handlePlanPanelChange(target.name === 'PlanArchetype');
    });
  };

  const attachScenarioHandlers = (): void => {
    if (scenarioHandlersAttached) {
      return;
    }

    scenarioHandlersAttached = true;

    document.addEventListener('click', event => {
      const target = event.target;
      if (!(target instanceof HTMLElement)) {
        return;
      }

      if (target.closest('[data-cut-lab-scenario-save]')) {
        saveCurrentScenario();
        return;
      }

      if (target.closest('[data-cut-lab-session-download]')) {
        downloadPortableSession();
        return;
      }

      const loadButton = target.closest<HTMLElement>('[data-cut-lab-scenario-load]');
      if (loadButton?.dataset.cutLabScenarioLoad) {
        loadSavedScenario(loadButton.dataset.cutLabScenarioLoad);
        return;
      }

      const deleteButton = target.closest<HTMLElement>('[data-cut-lab-scenario-delete]');
      if (deleteButton?.dataset.cutLabScenarioDelete) {
        deleteSavedScenario(deleteButton.dataset.cutLabScenarioDelete);
      }
    });

    document.addEventListener('keydown', event => {
      const target = event.target;
      if (!(target instanceof HTMLInputElement) || !target.hasAttribute('data-cut-lab-scenario-name')) {
        return;
      }

      if (event.key === 'Enter') {
        event.preventDefault();
        saveCurrentScenario();
      }
    });

    document.addEventListener('change', event => {
      const target = event.target;
      if (!(target instanceof HTMLInputElement) || target !== getSessionFileInput()) {
        return;
      }

      void loadPortableSessionFile(target);
    });
  };

  const attachCardModalHandlers = (): void => {
    if (!cardModalHandlersAttached) {
      cardModalHandlersAttached = true;

      document.addEventListener('click', event => {
        const target = event.target;
        if (!(target instanceof HTMLElement)) {
          return;
        }

        const openTrigger = target.closest<HTMLElement>('[data-cutlab-card-open]');
        if (openTrigger?.dataset.cutlabCardOpen) {
          openCardModal(openTrigger.dataset.cutlabCardOpen, openTrigger.dataset.cutlabCardViewOnly === 'true');
          return;
        }

        if (target.closest('[data-cutlab-modal-close]')) {
          getCardModal()?.close();
          activeModalCardName = null;
          return;
        }

        if (!target.closest('[data-cutlab-modal-lock]')) {
          return;
        }

        const cardName = activeModalCardName?.trim() ?? '';
        if (cardName === '') {
          return;
        }

        const row = getCardRowByName(cardName);
        const checkbox = row ? getLockCheckbox(row) : null;
        if (!row || !checkbox || checkbox.disabled) {
          syncCardModalLockButton(cardName, false);
          return;
        }

        checkbox.checked = !checkbox.checked;
        handleLockChange(checkbox.checked, undefined, target.closest<HTMLElement>('[data-cutlab-modal-lock]') ?? checkbox);
        syncCardModalLockButton(cardName, false);
      });
    }

    const dialog = getCardModal();
    if (!dialog || dialog.dataset.cutlabModalWired === 'true') {
      return;
    }

    dialog.dataset.cutlabModalWired = 'true';
    dialog.addEventListener('click', event => {
      if (event.target === dialog) {
        dialog.close();
      }
    });

    dialog.addEventListener('close', () => {
      activeModalCardName = null;
    });
  };

  const attachWhatifSubmitHandler = (): void => {
    if (whatifHandlersAttached) {
      return;
    }

    whatifHandlersAttached = true;

    document.addEventListener('submit', event => {
      const target = event.target;
      if (!(target instanceof HTMLFormElement) || !isWhatifForm(target)) {
        return;
      }

      const submitter = event instanceof SubmitEvent && event.submitter instanceof HTMLButtonElement
        ? event.submitter
        : null;
      const intent = submitter?.value.trim().toLowerCase() ?? '';
      if (intent !== 'preview' && intent !== 'keep') {
        return;
      }

      event.preventDefault();
      if (intent === 'preview') {
        void handleWhatifPreview(target, submitter);
        return;
      }

      void handleWhatifKeep(target, submitter);
    });

    document.addEventListener('click', event => {
      const target = event.target;
      if (!(target instanceof HTMLElement) || !target.closest('[data-cut-lab-whatif-discard]')) {
        return;
      }

      clearWhatifPreview();
    });
  };

  document.addEventListener('click', event => {
    const button = event.target instanceof Element
      ? event.target.closest<HTMLElement>('[data-cut-lab-swap-card]')
      : null;
    if (!button) {
      return;
    }
    // A committed swap is a mutation; only a preview can be invalidated by navigation.
    if (whatifSubmitInFlight && !restoreInvalidatedPreview) {
      return;
    }
    ++whatifPreviewGeneration;
    restoreInvalidatedPreview?.();
    restoreInvalidatedPreview = null;
    clearWhatifPreview();
    switchTabAndOpen('cut-lab-section-whatif');
    const cardIn = getWhatifCardInSelect();
    const cardOut = getWhatifCardOutSelect();
    if (cardIn) {
      cardIn.value = button.dataset.cutLabSwapCard ?? '';
      window.DeckFlow?.refreshDfSelect?.(cardIn);
    }
    const visibleControl = cardOut?.closest('.df-select')?.querySelector<HTMLElement>('.df-select__trigger') ?? cardOut;
    visibleControl?.focus();
  });

  const attachGoalHandlers = (): void => {
    document.addEventListener('input', event => {
      const target = event.target;
      if (target instanceof HTMLInputElement && target.hasAttribute('data-cut-lab-goal')) {
        syncGoalRow(target);
      }
    });

    document.addEventListener('submit', event => {
      const target = event.target;
      if (!(target instanceof HTMLFormElement) || !target.hasAttribute('data-cut-lab-goals-form')) {
        return;
      }

      syncStateInputFromMainForm(target);
    });
  };

  const copyExportText = async (button: HTMLButtonElement): Promise<void> => {
    const targetId = button.dataset.copyTarget?.trim();
    if (!targetId) {
      return;
    }

    const target = document.getElementById(targetId);
    if (!(target instanceof HTMLTextAreaElement || target instanceof HTMLInputElement || target instanceof HTMLElement)) {
      return;
    }

    const text = target instanceof HTMLTextAreaElement || target instanceof HTMLInputElement
      ? target.value
      : target.textContent ?? '';
    if (text.trim().length === 0) {
      return;
    }

    const originalLabel = button.textContent ?? 'Copy';

    try {
      await navigator.clipboard.writeText(text);
      button.textContent = 'Copied';
      button.classList.add('is-copied');
    } catch {
      button.textContent = 'Copy failed';
      button.classList.add('is-copy-failed');
    }

    window.setTimeout(() => {
      button.textContent = originalLabel;
      button.classList.remove('is-copied', 'is-copy-failed');
    }, 1500);
  };

  const attachCopyHandlers = (): void => {
    if (copyHandlersAttached) {
      return;
    }

    copyHandlersAttached = true;

    document.addEventListener('click', event => {
      const target = event.target;
      const button = target instanceof HTMLElement
        ? target.closest<HTMLButtonElement>('button[data-copy-target]')
        : null;
      if (!(button instanceof HTMLButtonElement) || button.disabled) {
        return;
      }

      event.preventDefault();
      void copyExportText(button);
    });
  };

  const attachSubmitHandler = (): void => {
    const form = getForm();
    if (!form) {
      return;
    }

    form.addEventListener('submit', () => {
      writeStateToHiddenInput();
    });
  };

  const initializeThemeFold = (): void => {
    const fieldset = document.querySelector<HTMLElement>('[data-cut-lab-theme-fold]');
    const button = fieldset?.querySelector<HTMLButtonElement>('[data-cut-lab-theme-toggle]');
    if (!fieldset || !button || !button.hidden) return;

    const extras = [...fieldset.querySelectorAll<HTMLElement>('[data-cut-lab-theme-extra="true"]')];
    const count = fieldset.querySelectorAll('input[type="checkbox"]').length;
    const update = (expanded: boolean): void => {
      extras.forEach(row => {
        row.hidden = !expanded && !row.querySelector<HTMLInputElement>('input')?.checked;
      });
      button.setAttribute('aria-expanded', String(expanded));
      button.textContent = expanded ? 'Show fewer themes' : `Show all ${count} themes`;
    };
    button.hidden = false;
    update(false);
    button.addEventListener('click', () => update(button.getAttribute('aria-expanded') !== 'true'));
  };

  const initializeCutLab = (): void => {
    initializeThemeFold();
    initializeSectionCollapseState();
    relocateScenarioSection();
    indexSections();
    attachStepTabHandler();
    attachSectionsSheet();
    attachReferenceHandler();
    attachAnchorNavHandler();
    updateStepOrientation();
    window.addEventListener('resize', updateStepOrientation);
    restoreReferencePosition();
    updateStickyOffsets();
    window.addEventListener('resize', updateStickyOffsets);
    window.addEventListener('orientationchange', updateStickyOffsets);

    if (typeof ResizeObserver !== 'undefined') {
      const stickyObserver = new ResizeObserver(updateStickyOffsets);
      document.querySelectorAll('.cutlab-workspace .cutlab-step-rail, .cutlab-sticky-bar')
        .forEach(element => stickyObserver.observe(element, { box: 'border-box' }));
    }
    cardTextByCardNameCache = null;
    activeModalCardName = null;

    const form = getForm();
    if (!form) {
      return;
    }

    hasPickedArchetype = false;
    appliedArchetype = buildCheckedPlanProfileSnapshot().archetype ?? null;
    const planApplySubmitButton = getPlanApplySubmitButton();
    if (planApplySubmitButton) {
      planApplySubmitButton.hidden = true;
      planApplySubmitButton.disabled = true;
    }

    attachRowHandlers();
    attachPoolFilterHandlers();
    attachSubtypeSearchHandlers();
    attachPackageHandlers();
    document.querySelectorAll<HTMLButtonElement>('[data-cut-lab-proposal-lock], [data-cut-lab-row-lock]').forEach(button => {
      button.hidden = false;
    });
    attachDecisionSubmitHandler();
    attachAdjustSubmitHandler();
    attachRestartRoundsSubmitHandler();
    attachGoalHandlers();
    attachScenarioHandlers();
    attachWhatifSubmitHandler();
    attachPlanPanelChangeHandler();
    attachCopyHandlers();
    attachCardModalHandlers();
    attachSubmitHandler();
    refreshAndSerialize(false);
    renderSubtypeSearchResults();
    renderScenarioList();
    setWhatifControlsVisible((getWhatifDeltaBody()?.children.length ?? 0) > 0);
  };

  document.addEventListener('DOMContentLoaded', initializeCutLab);
})(globalThis as CutLabRoot);
