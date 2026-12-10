// Moxfield browser-extension bridge (Phase 82 SRP split — concern #1 of deck-sync.ts's 6-concern
// violation per 82-REVIEW.md). Extracted verbatim from deck-sync.ts (lines 100-431).
//
// Depends on `DeckInputSource` (deck-sync.ts) and `abortBridgeBusy` (busy-indicator.ts), read via
// `window.DeckInputSource` / `window.abortBridgeBusy?.()` rather than a bare cross-file identifier
// — see busy-indicator.ts's header comment for why (Vitest's per-file ESM import graph does not
// share bare top-level identifiers the way tsc's unified program + the browser's shared <script>
// scope do). The `prompt-packets` / `deck-history` / `prompt-deck-comparison` / `prompt-cedh-meta-gap`
// cache-key string literals in collectMoxfieldImportTasks below were renamed in lockstep with
// deck-sync.ts by the Phase 85 naming cleanup; they are read-only string comparisons that pick
// which form inputs to wire, never the prompt-packets persistence/reset logic (which stays in
// deck-sync.ts, see REFACTOR-TRIAGE.md row 1b).
type MoxfieldImportTask = {
  field: HTMLInputElement | HTMLTextAreaElement;
  url: string;
  applyImportedText: (deckText: string) => void;
};

const selectBackedCacheKeys = new Set([
  'prompt-packets',
  'deck-history',
  'prompt-cedh-meta-gap',
  'bracket',
  'manabase',
  'deck-primer',
]);

type ExtensionBridgeSuccessResponse = {
  source: 'deckflow-extension';
  type: 'deckflow-moxfield-import-response';
  requestId: string;
  ok: true;
  deckText: string;
  deckName?: string | null;
  cardCount?: number;
  sourceUrl?: string | null;
};

type ExtensionBridgeErrorResponse = {
  source: 'deckflow-extension';
  type: 'deckflow-moxfield-import-response';
  requestId: string;
  ok: false;
  error: string;
  optionsUrl?: string;
};

type ExtensionBridgePingResponse = {
  source: 'deckflow-extension';
  type: 'deckflow-extension-ping-response';
  requestId: string;
  allowed?: boolean;
};

type ExtensionBridgeResponse = ExtensionBridgeSuccessResponse | ExtensionBridgeErrorResponse | ExtensionBridgePingResponse;

const moxfieldUrlPattern = /^https?:\/\/(?:www\.)?moxfield\.com\/decks\/[^/?#\s]+\/?$/i;
let extensionRequestCounter = 0;

const isSingleMoxfieldDeckUrl = (value: string): boolean => moxfieldUrlPattern.test(value.trim());

const createExtensionRequestId = (): string => {
  extensionRequestCounter += 1;
  return `deckflow-extension-${extensionRequestCounter}`;
};

const getExtensionInstallUrl = (): string => document.body.dataset.deckflowExtensionInstallUrl ?? '/deckflow-bridge';

const isMobileBrowser = (): boolean => {
  const userAgentData = (navigator as any).userAgentData as { mobile?: boolean } | undefined;
  if (typeof userAgentData?.mobile === 'boolean') {
    return userAgentData.mobile;
  }

  return /Android|iPhone|iPad|iPod|Mobile/i.test(navigator.userAgent);
};

const postExtensionBridgeRequest = async (type: 'deckflow-extension-ping' | 'deckflow-moxfield-import', payload: Record<string, unknown>, timeoutMs = 2500): Promise<ExtensionBridgeResponse> => {
  const requestId = createExtensionRequestId();

  return await new Promise<ExtensionBridgeResponse>((resolve, reject) => {
    const timeoutId = window.setTimeout(() => {
      window.removeEventListener('message', handleMessage);
      reject(new Error('Timed out waiting for the DeckFlow browser extension.'));
    }, timeoutMs);

    const handleMessage = (event: MessageEvent<ExtensionBridgeResponse>): void => {
      if (event.source !== window) {
        return;
      }

      const message = event.data;
      if (!message || message.source !== 'deckflow-extension' || message.requestId !== requestId) {
        return;
      }

      window.clearTimeout(timeoutId);
      window.removeEventListener('message', handleMessage);
      resolve(message);
    };

    window.addEventListener('message', handleMessage);
    window.postMessage({ source: 'deckflow-web', type, requestId, ...payload }, window.location.origin);
  });
};

type DeckFlowExtensionStatus = {
  installed: boolean;
  allowed: boolean;
};

const getDeckFlowExtensionStatus = async (): Promise<DeckFlowExtensionStatus> => {
  try {
    const response = await postExtensionBridgeRequest('deckflow-extension-ping', {}, 1200);
    if (response.type !== 'deckflow-extension-ping-response') {
      return { installed: true, allowed: false };
    }

    return {
      installed: true,
      allowed: response.allowed !== false
    };
  } catch {
    return { installed: false, allowed: false };
  }
};

class MoxfieldImportError extends Error {
  constructor(message: string, readonly hasOptionsUrl: boolean) {
    super(message);
  }
}

const importMoxfieldDeckTextViaExtension = async (url: string): Promise<string> => {
  const response = await postExtensionBridgeRequest('deckflow-moxfield-import', { deckUrl: url }, 6000);
  if (response.type !== 'deckflow-moxfield-import-response') {
    throw new Error('The browser extension returned an unexpected response.');
  }

  if (!response.ok) {
    throw new MoxfieldImportError(
      response.error || 'The browser extension could not import this Moxfield deck.',
      Boolean(String(response.optionsUrl ?? ''))
    );
  }

  return response.deckText;
};

const resubmitFormBypassingExtension = (form: HTMLFormElement, submitter: HTMLElement | null): void => {
  form.dataset.extensionBridgeBypass = 'true';
  if (submitter instanceof HTMLButtonElement || submitter instanceof HTMLInputElement) {
    form.requestSubmit(submitter);
    return;
  }

  form.requestSubmit();
};

const createSelectBackedImportTask = (
  urlInput: HTMLInputElement,
  textInput: HTMLTextAreaElement,
  sourceSelect: HTMLSelectElement
): MoxfieldImportTask | null => {
  if (sourceSelect.value !== window.DeckInputSource!.PublicUrl || !isSingleMoxfieldDeckUrl(urlInput.value)) {
    return null;
  }

  return {
    field: urlInput,
    url: urlInput.value.trim(),
    applyImportedText: (deckText: string) => {
      textInput.value = deckText;
      urlInput.value = '';
      sourceSelect.value = window.DeckInputSource!.PasteText;
      sourceSelect.dispatchEvent(new Event('change', { bubbles: true }));
    }
  };
};

const createTextareaImportTask = (sourceInput: HTMLTextAreaElement): MoxfieldImportTask | null => {
  if (!isSingleMoxfieldDeckUrl(sourceInput.value)) {
    return null;
  }

  return {
    field: sourceInput,
    url: sourceInput.value.trim(),
    applyImportedText: (deckText: string) => {
      sourceInput.value = deckText;
    }
  };
};

const collectMoxfieldImportTasks = (form: HTMLFormElement): MoxfieldImportTask[] => {
  if (form.matches('[data-deck-modules-import-form]')) {
    const task = createSelectBackedImportTask(
      form.querySelector<HTMLInputElement>('input[name="DeckUrl"]')!,
      form.querySelector<HTMLTextAreaElement>('textarea[name="DeckText"]')!,
      form.querySelector<HTMLSelectElement>('select[name="DeckInputSource"]')!
    );
    return task ? [task] : [];
  }

  const cacheKey = form.dataset.cacheKey;
  if (!cacheKey) {
    return [];
  }

  if (cacheKey === 'deck-sync') {
    const tasks: MoxfieldImportTask[] = [];
    const direction = form.querySelector<HTMLSelectElement>('select[name="Direction"]')?.value ?? 'MoxfieldToArchidekt';
    const leftUsesMoxfield = direction !== 'ArchidektToArchidekt';
    const rightUsesMoxfield = direction === 'MoxfieldToMoxfield';

    if (leftUsesMoxfield) {
      const leftTask = createSelectBackedImportTask(
        form.querySelector<HTMLInputElement>('input[name="MoxfieldUrl"]')!,
        form.querySelector<HTMLTextAreaElement>('textarea[name="MoxfieldText"]')!,
        form.querySelector<HTMLSelectElement>('select[name="MoxfieldInputSource"]')!
      );
      if (leftTask) {
        tasks.push(leftTask);
      }
    }

    if (rightUsesMoxfield) {
      const rightTask = createSelectBackedImportTask(
        form.querySelector<HTMLInputElement>('input[name="ArchidektUrl"]')!,
        form.querySelector<HTMLTextAreaElement>('textarea[name="ArchidektText"]')!,
        form.querySelector<HTMLSelectElement>('select[name="ArchidektInputSource"]')!
      );
      if (rightTask) {
        tasks.push(rightTask);
      }
    }

    return tasks;
  }

  if (cacheKey === 'deck-convert') {
    const sourceFormat = form.querySelector<HTMLSelectElement>('select[name="SourceFormat"]')?.value;
    if (sourceFormat !== 'Moxfield') {
      return [];
    }

    const task = createSelectBackedImportTask(
      form.querySelector<HTMLInputElement>('input[name="DeckUrl"]')!,
      form.querySelector<HTMLTextAreaElement>('textarea[name="DeckText"]')!,
      form.querySelector<HTMLSelectElement>('select[name="InputSource"]')!
    );
    return task ? [task] : [];
  }

  if (selectBackedCacheKeys.has(cacheKey)) {
    const task = createSelectBackedImportTask(
      form.querySelector<HTMLInputElement>('input[name="DeckUrl"]')!,
      form.querySelector<HTMLTextAreaElement>('textarea[name="DeckText"]')!,
      form.querySelector<HTMLSelectElement>('select[name="DeckInputSource"]')!
    );
    return task ? [task] : [];
  }

  if (cacheKey === 'prompt-deck-comparison') {
    return [
      createSelectBackedImportTask(
        form.querySelector<HTMLInputElement>('input[name="DeckAUrl"]')!,
        form.querySelector<HTMLTextAreaElement>('textarea[name="DeckAText"]')!,
        form.querySelector<HTMLSelectElement>('select[name="DeckAInputSource"]')!
      ),
      createSelectBackedImportTask(
        form.querySelector<HTMLInputElement>('input[name="DeckBUrl"]')!,
        form.querySelector<HTMLTextAreaElement>('textarea[name="DeckBText"]')!,
        form.querySelector<HTMLSelectElement>('select[name="DeckBInputSource"]')!
      )
    ].filter((task): task is MoxfieldImportTask => task !== null);
  }

  if (cacheKey === 'cut-lab') {
    const task = createSelectBackedImportTask(
      form.querySelector<HTMLInputElement>('input[name="DeckUrl"]')!,
      form.querySelector<HTMLTextAreaElement>('textarea[name="DeckText"]')!,
      form.querySelector<HTMLSelectElement>('select[name="DeckInputSource"]')!
    );
    if (!task) {
      return [];
    }

    return [{
      ...task,
      applyImportedText: (deckText: string) => {
        task.applyImportedText(deckText);

        const includeSideboard = form.querySelector<HTMLInputElement>('input[name="IncludeSideboard"]');
        // Why: a Cut Lab import is an oversized pool, and Moxfield's sideboard is the overflow,
        // so importing via the bridge opts that sideboard into the pool by default. The user can
        // still uncheck it before analyzing.
        if (includeSideboard && !includeSideboard.checked) {
          includeSideboard.checked = true;
          includeSideboard.dispatchEvent(new Event('change', { bubbles: true }));
        }
      }
    }];
  }

  return [];
};

const bridgeErrorSelector = '[data-moxfield-bridge-error]';

const showBridgeFailure = (
  tasks: readonly MoxfieldImportTask[],
  message: string,
  createControl?: () => HTMLElement
): void => {
  for (const { field } of tasks) {
    const error = document.createElement('div');
    error.className = 'error-banner';
    error.setAttribute('role', 'alert');
    error.setAttribute('data-moxfield-bridge-error', '');
    for (const text of message.split('\n\n')) {
      const paragraph = document.createElement('p');
      paragraph.textContent = text;
      error.append(paragraph);
    }
    if (createControl) {
      error.append(createControl());
    }

    const previousError = field.nextElementSibling;
    if (previousError?.matches(bridgeErrorSelector)) {
      previousError.replaceWith(error);
    } else {
      field.after(error);
    }
  }

  window.abortBridgeBusy?.();
};

const showOriginFailure = (tasks: readonly MoxfieldImportTask[]): void => {
  showBridgeFailure(
    tasks,
    `The DeckFlow Bridge extension is installed but ${window.location.origin} is not on its allow list. `
    + 'Add this origin in extension Options, then retry.\n\n'
    + 'In your browser toolbar, open the extension menu, select DeckFlow Bridge, then choose Options.',
    () => {
      const button = document.createElement('button');
      button.type = 'button';
      button.textContent = 'Open extension Options';
      button.addEventListener('click', () => {
        window.postMessage({ source: 'deckflow-web', type: 'deckflow-extension-open-options' }, window.location.origin);
      });
      return button;
    }
  );
};

const attachMoxfieldExtensionImport = (): void => {
  document.addEventListener('submit', async event => {
    const form = event.target;
    if (!(form instanceof HTMLFormElement)) {
      return;
    }

    form.querySelectorAll(bridgeErrorSelector).forEach(error => error.remove());

    if (form.dataset.extensionBridgeBypass === 'true') {
      delete form.dataset.extensionBridgeBypass;
      return;
    }

    const tasks = collectMoxfieldImportTasks(form);
    if (tasks.length === 0) {
      return;
    }

    event.preventDefault();
    const submitter = (event as SubmitEvent).submitter as HTMLElement | null;

    if (isMobileBrowser()) {
      showBridgeFailure(
        tasks,
        'Moxfield URLs require the desktop DeckFlow Bridge extension, which is not available on mobile browsers. '
        + 'Open your deck in Moxfield, tap Bulk Edit, copy the Main Deck contents, and paste them into the text field here. '
        + 'Tags are preserved.'
      );
      return;
    }

    const extensionStatus = await getDeckFlowExtensionStatus();

    if (!extensionStatus.installed) {
      showBridgeFailure(
        tasks,
        'Moxfield URLs require the DeckFlow Bridge extension. '
        + 'Come back and retry after installing. '
        + 'If you cannot install the extension, switch this field to Paste text and use Moxfield Bulk Edit instead.',
        () => {
          const anchor = document.createElement('a');
          anchor.href = getExtensionInstallUrl();
          anchor.textContent = 'Open the install page';
          anchor.target = '_blank';
          anchor.rel = 'noopener';
          return anchor;
        }
      );
      return;
    }

    if (!extensionStatus.allowed) {
      showOriginFailure(tasks);
      return;
    }

    for (const task of tasks) {
      try {
        const deckText = await importMoxfieldDeckTextViaExtension(task.url);
        task.applyImportedText(deckText);
      } catch (error) {
        const message = error instanceof Error ? error.message : String(error);
        if (error instanceof MoxfieldImportError && error.hasOptionsUrl && /not allowed/i.test(message)) {
          showOriginFailure([task]);
        } else {
          showBridgeFailure(
            [task],
            `DeckFlow could not import this Moxfield URL through the browser extension:\n\n${message}\n\nRetry, or switch to Paste text and use Moxfield Bulk Edit.`
          );
        }
        return;
      }
    }

    resubmitFormBypassingExtension(form, submitter);
  }, true);
};

// Why: cross-file bridge (Phase 82 SRP split) — see deck-sync.ts's `interface Window` comment.
// deck-sync.ts's bootstrap calls this by its `window.*` name, and this file reads
// `window.DeckInputSource` (set by deck-sync.ts) rather than the bare identifier.
interface Window {
  attachMoxfieldExtensionImport?: () => void;
  DeckInputSource?: typeof DeckInputSource;
}

window.attachMoxfieldExtensionImport = attachMoxfieldExtensionImport;
