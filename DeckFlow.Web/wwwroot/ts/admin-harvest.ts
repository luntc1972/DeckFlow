((): void => {
  'use strict';

  const ACTIVE_POLL_INTERVAL_MS = 3000;
  const MAINTENANCE_POLL_INTERVAL_MS = 5000;
  const IDLE_POLL_INTERVAL_MS = 10000;
  const FETCH_TIMEOUT_MS = 10000;
  const ACTIVE_STATES = new Set<string>(['Queued', 'Running', 'Stopping']);
  const TERMINAL_STATES = new Set<string>(['Succeeded', 'Failed', 'Cancelled']);
  const COMMANDERS_LOADING_HTML = '<p class="admin-empty">Loading commanders…</p>';
  const COMMANDERS_ERROR_HTML = '<div class="admin-banner admin-banner--danger" role="alert">Could not load commanders. <a href="#" id="commanders-retry">Retry</a></div>';

  type HarvestStatusPayload = {
    state: string;
    jobId: string | null;
    kind: string | null;
    decksProcessed: number;
    startedUtc: string | null;
    completedUtc: string | null;
    errorMessage: string | null;
    recentRunsRevision: string;
  };

  const setText = (root: HTMLElement, selector: string, value: string): boolean => {
    const element = root.querySelector<HTMLElement>(selector);
    if (!element) {
      return false;
    }

    element.textContent = value;
    return true;
  };

  const formatUtc = (value: string | null): string => {
    if (!value) {
      return '—';
    }

    const date = new Date(value);
    if (Number.isNaN(date.getTime())) {
      return value;
    }

    return date.toISOString().replace('T', ' ').replace('.000Z', ' UTC');
  };

  const formatElapsed = (startedUtc: string | null, completedUtc: string | null): string => {
    if (!startedUtc) {
      return '—';
    }

    const started = new Date(startedUtc);
    if (Number.isNaN(started.getTime())) {
      return '—';
    }

    const ended = completedUtc ? new Date(completedUtc) : new Date();
    if (Number.isNaN(ended.getTime())) {
      return '—';
    }

    const totalSeconds = Math.max(0, Math.floor((ended.getTime() - started.getTime()) / 1000));
    const hours = Math.floor(totalSeconds / 3600);
    const minutes = Math.floor((totalSeconds % 3600) / 60);
    const seconds = totalSeconds % 60;

    if (hours > 0) {
      return `${hours}h ${minutes}m ${seconds}s`;
    }

    if (minutes > 0) {
      return `${minutes}m ${seconds}s`;
    }

    return `${seconds}s`;
  };

  const renderFallback = (root: HTMLElement, payload: HarvestStatusPayload): void => {
    root.textContent = `Status: ${payload.state} | Decks: ${payload.decksProcessed} | Started: ${formatUtc(payload.startedUtc)} | Elapsed: ${formatElapsed(payload.startedUtc, payload.completedUtc)}`;
  };

  const render = (root: HTMLElement, payload: HarvestStatusPayload): void => {
    root.dataset.state = payload.state;

    const stateSet = setText(root, '.admin-harvest__state', payload.state);
    const decksSet = setText(root, '.admin-harvest__decks', payload.decksProcessed.toString());
    const startedSet = setText(root, '.admin-harvest__started', formatUtc(payload.startedUtc));
    const elapsedSet = setText(root, '.admin-harvest__elapsed', formatElapsed(payload.startedUtc, payload.completedUtc));

    if (!stateSet || !decksSet || !startedSet || !elapsedSet) {
      renderFallback(root, payload);
    }
  };

  const fetchWithTimeout = async <T>(input: RequestInfo | URL, init: RequestInit, read: (response: Response) => Promise<T>, abortController = new AbortController()): Promise<T> => {
    const timeoutId = window.setTimeout(() => abortController.abort(), FETCH_TIMEOUT_MS);
    try {
      const response = await fetch(input, { ...init, signal: abortController.signal });
      return await read(response);
    } finally {
      window.clearTimeout(timeoutId);
    }
  };

  const fetchStatus = async (): Promise<HarvestStatusPayload | null> => {
    return await fetchWithTimeout('/Admin/Harvest/status', {
      credentials: 'same-origin',
      headers: { Accept: 'application/json' }
    }, async response => {
      if (!response.ok) {
        return null;
      }

      return await response.json() as HarvestStatusPayload;
    });
  };

  const commandersGridState = { search: '', sortBy: 'deck_count', sortDir: 'desc' };
  let commandersRequestId = 0;
  let commandersAbortController: AbortController | null = null;

  const fetchCommandersGrid = async (page: number, abortController: AbortController): Promise<string | null> => {
    const parameters = new URLSearchParams({ page: page.toString() });
    if (commandersGridState.search !== '') {
      parameters.set('search', commandersGridState.search);
    }
    if (commandersGridState.sortBy !== 'deck_count') {
      parameters.set('sortBy', commandersGridState.sortBy);
    }
    if (commandersGridState.sortBy !== 'deck_count' || commandersGridState.sortDir !== 'desc') {
      parameters.set('sortDir', commandersGridState.sortDir);
    }

    return await fetchWithTimeout(`/Admin/Harvest/commanders?${parameters.toString()}`, {
      credentials: 'same-origin',
      headers: { Accept: 'text/html' }
    }, async response => response.ok ? await response.text() : null, abortController);
  };

  const bindCommandersRetry = (container: HTMLElement, page: number): void => {
    const retryLink = container.querySelector<HTMLAnchorElement>('#commanders-retry');
    if (!retryLink) {
      return;
    }

    retryLink.addEventListener('click', (event) => {
      event.preventDefault();
      void loadCommandersGrid(container, page, { scrollIntoView: true });
    });
  };

  const loadCommandersGrid = async (
    container: HTMLElement,
    page: number,
    options?: { scrollIntoView?: boolean; sortColumn?: string }
  ): Promise<void> => {
    commandersAbortController?.abort();
    const requestId = ++commandersRequestId;
    const abortController = new AbortController();
    commandersAbortController = abortController;
    const shouldScroll = options?.scrollIntoView ?? false;
    const exportSearch = document.querySelector<HTMLInputElement>('[data-export-search]');
    const exportSortBy = document.querySelector<HTMLInputElement>('[data-export-sort-by]');
    const exportSortDir = document.querySelector<HTMLInputElement>('[data-export-sort-dir]');
    if (exportSearch) {
      exportSearch.value = commandersGridState.search;
    }
    if (exportSortBy) {
      exportSortBy.value = commandersGridState.sortBy;
    }
    if (exportSortDir) {
      exportSortDir.value = commandersGridState.sortDir;
    }
    container.setAttribute('aria-busy', 'true');
    container.innerHTML = COMMANDERS_LOADING_HTML;

    try {
      const html = await fetchCommandersGrid(page, abortController);
      if (requestId !== commandersRequestId) {
        return;
      }
      if (html === null) {
        container.innerHTML = COMMANDERS_ERROR_HTML;
        container.setAttribute('aria-busy', 'false');
        bindCommandersRetry(container, page);
        return;
      }

      container.innerHTML = html;
      container.setAttribute('aria-busy', 'false');

      if (options?.sortColumn) {
        container.querySelector<HTMLElement>(`[data-sort-column="${options.sortColumn}"]`)?.focus();
      }

      if (shouldScroll) {
        const section = document.getElementById('harvested-commanders');
        if (section) {
          const prefersReduced = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
          section.scrollIntoView({ behavior: prefersReduced ? 'auto' : 'smooth', block: 'start' });
        }
      }
    } catch {
      if (requestId !== commandersRequestId) {
        return;
      }
      container.innerHTML = COMMANDERS_ERROR_HTML;
      container.setAttribute('aria-busy', 'false');
      bindCommandersRetry(container, page);
    } finally {
      if (requestId === commandersRequestId) {
        commandersAbortController = null;
      }
    }
  };

  document.addEventListener('DOMContentLoaded', () => {
    document.querySelectorAll<HTMLFormElement>('form[data-maintenance-operation]').forEach(form => {
      form.addEventListener('submit', () => {
        const operation = form.dataset.maintenanceOperation;
        if (operation !== 'stop' && operation !== 'preview' && !form.querySelector<HTMLInputElement>('input[name="confirmed"]')?.checked) return;
        const button = form.querySelector<HTMLButtonElement>('button[type="submit"]');
        if (!button) return;
        button.disabled = true;
        button.textContent = operation === 'stop' ? 'Stopping…' : operation === 'preview' ? 'Counting…' : `Starting ${form.dataset.maintenanceLabel}…`;
      });
    });
    const maintenance = document.querySelector<HTMLElement>('#harvest-maintenance-status');
    if (maintenance) {
      type MaintenancePayload = { state: string; tone: string; headline: string; details: string[]; isActive: boolean };
      let wasActive = maintenance.dataset.maintenanceActive === 'true';
      let neededAttention = wasActive || maintenance.dataset.maintenanceState === 'failed';
      const pollMaintenance = async (): Promise<void> => {
        if (!maintenance.isConnected || maintenance.hasAttribute('data-maintenance-reloading')) return;
        try {
          const payload = await fetchWithTimeout<MaintenancePayload>('/Admin/Harvest/maintenance/status', {
            credentials: 'same-origin', cache: 'no-store', headers: { Accept: 'application/json' }
          }, async response => {
            if (!response.ok) throw new Error('Maintenance status unavailable');
            return await response.json() as MaintenancePayload;
          });
          if (!maintenance.isConnected) return;
          const needsAttention = payload.isActive || payload.state === 'failed';
          if (needsAttention && !neededAttention) {
            const disclosure = document.querySelector<HTMLDetailsElement>('#harvest-maintenance');
            if (disclosure) disclosure.open = true;
          }
          neededAttention = needsAttention;
          const summary = document.querySelector<HTMLElement>('[data-maintenance-summary]');
          if (summary) summary.textContent = payload.state.charAt(0).toUpperCase() + payload.state.slice(1).replace(/[-_]/g, ' ');
          const tone = ['success', 'info', 'warning', 'danger'].includes(payload.tone) ? payload.tone : 'info';
          maintenance.className = `admin-banner admin-banner--${tone}`;
          maintenance.dataset.maintenanceState = payload.state;
          maintenance.dataset.maintenanceActive = String(payload.isActive);
          setText(maintenance, '[data-maintenance-headline]', payload.headline);
          const details = maintenance.querySelector<HTMLElement>('[data-maintenance-details]');
          if (details) {
            details.replaceChildren(...payload.details.map(text => {
              const item = document.createElement('li');
              item.textContent = text;
              return item;
            }));
          }
          if (wasActive && !payload.isActive) {
            maintenance.setAttribute('data-maintenance-reloading', 'true');
            window.location.reload();
            return;
          }
          wasActive = payload.isActive;
        } catch {
          // Preserve the last progress report and retry transient failures.
        }
        if (wasActive && maintenance.isConnected) window.setTimeout(() => { void pollMaintenance(); }, MAINTENANCE_POLL_INTERVAL_MS);
      };
      void pollMaintenance();
    }

    const runKind = document.querySelector<HTMLSelectElement>('#runKind');
    const duration = document.querySelector<HTMLSelectElement>('#durationSeconds');
    const syncRunDuration = (): void => {
      if (runKind !== null && duration !== null) {
        duration.disabled = runKind.value === 'update';
      }
    };
    runKind?.addEventListener('change', syncRunDuration);
    syncRunDuration();
    const root = document.querySelector<HTMLElement>('#harvest-status-live')
      ?? document.querySelector<HTMLElement>('[data-harvest-status]');
    if (root) {
      let stopped = false;
      let reloaded = false;
      let timerId: number | null = null;
      let lastRevision: string | null = null;

      const stopPolling = (): void => {
        stopped = true;
        if (timerId !== null) {
          window.clearTimeout(timerId);
          timerId = null;
        }
      };

      const schedulePoll = (intervalMs: number): void => {
        if (stopped) {
          return;
        }

        timerId = window.setTimeout(() => {
          void poll();
        }, intervalMs);
      };

      const poll = async (): Promise<void> => {
        try {
          const payload = await fetchStatus();
          if (payload === null) {
            schedulePoll(IDLE_POLL_INTERVAL_MS);
            return;
          }

          render(root, payload);

          if (lastRevision === null) {
            lastRevision = payload.recentRunsRevision;
          } else if (payload.recentRunsRevision !== lastRevision) {
            stopPolling();
            if (!reloaded) {
              reloaded = true;
              window.location.reload();
            }

            return;
          }

          if (TERMINAL_STATES.has(payload.state)) {
            stopPolling();
            if (!reloaded) {
              reloaded = true;
              window.location.reload();
            }

            return;
          }

          schedulePoll(ACTIVE_STATES.has(payload.state) ? ACTIVE_POLL_INTERVAL_MS : IDLE_POLL_INTERVAL_MS);
        } catch {
          stopPolling();
        }
      };

      schedulePoll(ACTIVE_STATES.has(root.dataset.state ?? '') ? ACTIVE_POLL_INTERVAL_MS : IDLE_POLL_INTERVAL_MS);
    }

    const commandersGridContainer = document.getElementById('commanders-grid-container');
    if (commandersGridContainer) {
      const loadCommanderBreakdown = async (details: HTMLDetailsElement): Promise<void> => {
        if (details.hasAttribute('data-commander-loaded') || details.hasAttribute('data-commander-loading')) {
          return;
        }

        const panel = details.querySelector<HTMLElement>('[data-commander-panel]');
        const commanderName = details.dataset.commanderDetails;
        if (!panel || !commanderName) {
          return;
        }

        details.removeAttribute('data-commander-failed');

        details.setAttribute('data-commander-loading', 'true');
        panel.setAttribute('aria-busy', 'true');
        const abortController = new AbortController();
        try {
          const parameters = new URLSearchParams({ name: commanderName });
          const html = await fetchWithTimeout(`/Admin/Harvest/commander-categories?${parameters.toString()}`, {
            credentials: 'same-origin',
            headers: { Accept: 'text/html' }
          }, async response => {
            if (!response.ok) {
              throw new Error('Could not load commander categories.');
            }

            return await response.text();
          }, abortController);
          panel.innerHTML = html;
          details.setAttribute('data-commander-loaded', 'true');
        } catch {
          details.setAttribute('data-commander-failed', 'true');
          panel.innerHTML = '<div class="admin-banner admin-banner--danger" role="alert">Could not load category breakdown. <a href="#" data-commander-retry>Retry</a></div>';
          panel.querySelector<HTMLAnchorElement>('[data-commander-retry]')?.addEventListener('click', (event) => {
            event.preventDefault();
            void loadCommanderBreakdown(details);
          });
        } finally {
          details.removeAttribute('data-commander-loading');
          panel.removeAttribute('aria-busy');
        }
      };

      commandersGridContainer.addEventListener('toggle', (event) => {
        const details = event.target;
        if (!(details instanceof HTMLDetailsElement) || !details.hasAttribute('data-commander-details')) {
          return;
        }

        if (!details.open) {
          return;
        }

        void loadCommanderBreakdown(details);
      }, true);

      commandersGridContainer.addEventListener('click', (event) => {
        const target = event.target;
        if (!(target instanceof Element)) {
          return;
        }

        const sortHeader = target.closest<HTMLElement>('[data-sort-column]');
        if (sortHeader) {
          event.preventDefault();
          const sortColumn = sortHeader.dataset.sortColumn;
          const sortDirection = sortHeader.dataset.sortNextDir;
          if (!sortColumn || !sortDirection) {
            return;
          }

          commandersGridState.sortBy = sortColumn;
          commandersGridState.sortDir = sortDirection;
          void loadCommandersGrid(commandersGridContainer, 1, { scrollIntoView: true, sortColumn });
          return;
        }

        const pageLink = target.closest<HTMLElement>('[data-page]');
        if (!pageLink) {
          return;
        }

        event.preventDefault();

        const page = Number.parseInt(pageLink.dataset.page ?? '', 10);
        if (Number.isNaN(page) || page < 1) {
          return;
        }

        commandersGridState.search = pageLink.dataset.search ?? '';
        commandersGridState.sortBy = pageLink.dataset.sortBy ?? 'deck_count';
        commandersGridState.sortDir = pageLink.dataset.sortDir ?? 'desc';
        void loadCommandersGrid(commandersGridContainer, page, { scrollIntoView: true });
      });
    }

    const runNowForm = document.querySelector<HTMLFormElement>('form[action$="RunNow"]');
    if (runNowForm) {
      runNowForm.addEventListener('submit', () => {
        const submitButton = runNowForm.querySelector<HTMLButtonElement>('button[type="submit"]');
        if (submitButton) {
          submitButton.disabled = true;
        }
      });
    }

    const commandersSearchForm = document.getElementById('commanders-search-form');
    const commandersSearchInput = document.getElementById('commanders-search') as HTMLInputElement | null;
    const commandersSearchClear = document.getElementById('commanders-search-clear');
    if (commandersGridContainer && commandersSearchForm && commandersSearchInput) {
      commandersSearchForm.addEventListener('submit', (event) => {
        event.preventDefault();
        commandersGridState.search = commandersSearchInput.value;
        void loadCommandersGrid(commandersGridContainer, 1, { scrollIntoView: true });
      });

      commandersSearchClear?.addEventListener('click', () => {
        commandersSearchInput.value = '';
        commandersGridState.search = '';
        void loadCommandersGrid(commandersGridContainer, 1, { scrollIntoView: true });
      });
    }

    const tabs = Array.from(document.querySelectorAll<HTMLButtonElement>('[data-harvest-tab]'));
    const panels = Array.from(document.querySelectorAll<HTMLElement>('[data-harvest-panel]'));
    if (tabs.length === 0) {
      return;
    }

    const activateTab = (name: string, focusTab: boolean): void => {
      for (const tab of tabs) {
        const isSelected = tab.dataset.harvestTab === name;
        tab.setAttribute('aria-selected', String(isSelected));
        tab.setAttribute('tabindex', isSelected ? '0' : '-1');
        if (isSelected && focusTab) {
          tab.focus();
        }
      }

      for (const panel of panels) {
        panel.toggleAttribute('hidden', panel.dataset.harvestPanel !== name);
      }

      if (name === 'commanders' && commandersGridContainer && !commandersGridContainer.hasAttribute('data-loaded')) {
        commandersGridContainer.dataset.loaded = 'true';
        void loadCommandersGrid(commandersGridContainer, 1, { scrollIntoView: false });
      }
    };

    for (const tab of tabs) {
      tab.addEventListener('click', () => {
        activateTab(tab.dataset.harvestTab ?? 'overview', false);
      });

      tab.addEventListener('keydown', (event) => {
        const currentIndex = tabs.indexOf(tab);
        let nextIndex: number;
        switch (event.key) {
          case 'ArrowLeft':
            nextIndex = (currentIndex - 1 + tabs.length) % tabs.length;
            break;
          case 'ArrowRight':
            nextIndex = (currentIndex + 1) % tabs.length;
            break;
          case 'Home':
            nextIndex = 0;
            break;
          case 'End':
            nextIndex = tabs.length - 1;
            break;
          default:
            return;
        }

        event.preventDefault();
        const next = tabs[nextIndex];
        activateTab(next.dataset.harvestTab ?? 'overview', true);
      });
    }
  });
})();
