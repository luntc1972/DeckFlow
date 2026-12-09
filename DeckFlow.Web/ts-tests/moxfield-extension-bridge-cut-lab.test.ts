import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest';

declare global {
  interface Window {
    DeckInputSource?: {
      PasteText: string;
      PublicUrl: string;
    };
  }
}

const importedDeckText = '#Commander\n1 Tymna the Weaver\n#Sideboard\n1 Mana Crypt';

document.body.innerHTML = `
  <div id="busy-indicator" class="busy-indicator"></div>
  <form data-cache-key="cut-lab">
    <select id="cut-lab-input-source" name="DeckInputSource">
      <option value="PasteText">PasteText</option>
      <option value="PublicUrl" selected>PublicUrl</option>
    </select>
    <input id="cut-lab-deck-url" name="DeckUrl" value="https://www.moxfield.com/decks/abc123" />
    <textarea id="cut-lab-deck-text" name="DeckText"></textarea>
    <input type="checkbox" name="IncludeSideboard" value="true" />
  </form>
`;

window.DeckInputSource = {
  PasteText: 'PasteText',
  PublicUrl: 'PublicUrl',
};

await import('../wwwroot/ts/busy-indicator');
await import('../wwwroot/ts/moxfield-extension-bridge');
await import('../wwwroot/ts/deck-sync');

beforeAll(() => {
  document.dispatchEvent(new Event('DOMContentLoaded'));
});

beforeEach(() => {
  Object.defineProperty(window.navigator, 'userAgentData', {
    configurable: true,
    value: undefined,
  });
  document.querySelector<HTMLSelectElement>('#cut-lab-input-source')!.value = 'PublicUrl';
  document.querySelector<HTMLInputElement>('#cut-lab-deck-url')!.value = 'https://www.moxfield.com/decks/abc123';
  document.querySelector<HTMLTextAreaElement>('#cut-lab-deck-text')!.value = '';
  document.querySelector<HTMLInputElement>('input[name="IncludeSideboard"]')!.checked = false;
  delete document.querySelector<HTMLFormElement>('form[data-cache-key="cut-lab"]')!.dataset.extensionBridgeBypass;
});

afterEach(() => {
  vi.restoreAllMocks();
});

describe('moxfield extension bridge inline failures', () => {
  it.each([
    ['not installed', 'Moxfield URLs require the DeckFlow Bridge extension.', '/deckflow-bridge'],
    ['origin blocked', 'is not on its allow list.', null],
    ['origin changed', 'is not on its allow list.', null],
    ['import failed', 'Moxfield returned 403.', null],
  ])('reports %s beside the Cut Lab URL and clears busy', async (failure, guidance, link) => {
    const form = document.querySelector<HTMLFormElement>('form[data-cache-key="cut-lab"]')!;
    const urlInput = form.querySelector<HTMLInputElement>('input[name="DeckUrl"]')!;
    const alert = vi.spyOn(window, 'alert').mockImplementation(() => {});
    vi.spyOn(window, 'open').mockReturnValue(null);
    const abortBusy = vi.spyOn(window, 'abortBridgeBusy');
    const optionsUrl = 'chrome-extension://bridge/options.html';

    const postMessage = vi.spyOn(window, 'postMessage').mockImplementation(message => {
      if (failure === 'not installed' || message.type === 'deckflow-extension-open-options') {
        return;
      }

      const isPing = message.type === 'deckflow-extension-ping';
      window.dispatchEvent(new MessageEvent('message', {
        source: window,
        data: {
          source: 'deckflow-extension',
          requestId: message.requestId,
          ...(isPing
            ? { type: 'deckflow-extension-ping-response', allowed: failure !== 'origin blocked', optionsUrl }
            : {
                type: 'deckflow-moxfield-import-response',
                ok: false,
                error: failure === 'origin changed' ? 'This origin is not allowed.' : 'Moxfield returned 403.',
                optionsUrl: failure === 'origin changed' ? optionsUrl : undefined,
              }),
        },
      }));
    });

    form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));

    await vi.waitFor(() => expect(abortBusy).toHaveBeenCalledTimes(1), { timeout: 1800 });
    const error = form.querySelector('[role="alert"]');
    expect(error).not.toBeNull();
    expect(urlInput.nextElementSibling).toBe(error);
    expect(error!.textContent?.replace(/\s+/g, ' ')).toContain(guidance);
    if (failure === 'origin blocked' || failure === 'origin changed') {
      expect.soft(error!.textContent).toContain('In your browser toolbar, open the extension menu, select DeckFlow Bridge, then choose Options.');
      const button = error!.querySelector('button');
      expect(button?.textContent).toBe('Open extension Options');
      expect(button?.type).toBe('button');
      button!.click();
      expect(postMessage).toHaveBeenLastCalledWith(
        { source: 'deckflow-web', type: 'deckflow-extension-open-options' },
        window.location.origin,
      );
    }
    if (failure === 'import failed') {
      expect(Array.from(error!.querySelectorAll('p'), paragraph => paragraph.textContent)).toEqual([
        'DeckFlow could not import this Moxfield URL through the browser extension:',
        'Moxfield returned 403.',
        'Retry, or switch to Paste text and use Moxfield Bulk Edit.',
      ]);
    }
    expect(error!.querySelector('a')?.getAttribute('href') ?? null).toBe(link);
    expect(alert).not.toHaveBeenCalled();
  });
});

describe('moxfield extension bridge cut-lab submit flow', () => {
  it('imports via the extension submit path, switches to paste mode, and enables sideboard', async () => {
    const form = document.querySelector<HTMLFormElement>('form[data-cache-key="cut-lab"]')!;
    const requestSubmitSpy = vi
      .spyOn(HTMLFormElement.prototype, 'requestSubmit')
      .mockImplementation(() => {});
    const postMessageSpy = vi.spyOn(window, 'postMessage');
    const sideboardCheckbox = form.querySelector<HTMLInputElement>('input[name="IncludeSideboard"]')!;

    window.addEventListener('message', (event: MessageEvent) => {
      const message = event.data as { type?: string; requestId?: string };
      if (!message?.requestId) {
        return;
      }

      if (message.type === 'deckflow-extension-ping') {
        window.dispatchEvent(new MessageEvent('message', {
          source: window,
          data: {
            source: 'deckflow-extension',
            type: 'deckflow-extension-ping-response',
            requestId: message.requestId,
            allowed: true,
          },
        }));
      }

      if (message.type === 'deckflow-moxfield-import') {
        window.dispatchEvent(new MessageEvent('message', {
          source: window,
          data: {
            source: 'deckflow-extension',
            type: 'deckflow-moxfield-import-response',
            requestId: message.requestId,
            ok: true,
            deckText: importedDeckText,
          },
        }));
      }
    }, { once: false });

    form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));

    await vi.waitFor(() => {
      expect(requestSubmitSpy).toHaveBeenCalledTimes(1);
      expect(document.querySelector<HTMLTextAreaElement>('#cut-lab-deck-text')!.value).toBe(importedDeckText);
      expect(document.querySelector<HTMLSelectElement>('#cut-lab-input-source')!.value).toBe('PasteText');
      expect(document.querySelector<HTMLInputElement>('#cut-lab-deck-url')!.value).toBe('');
      expect(sideboardCheckbox.checked).toBe(true);
    });

    expect(postMessageSpy).toHaveBeenCalledWith(
      expect.objectContaining({ type: 'deckflow-extension-ping' }),
      window.location.origin,
    );
    expect(postMessageSpy).toHaveBeenCalledWith(
      expect.objectContaining({ type: 'deckflow-moxfield-import' }),
      window.location.origin,
    );
  });

  it('skips the extension handshake when cut lab is already in paste mode', () => {
    const form = document.querySelector<HTMLFormElement>('form[data-cache-key="cut-lab"]')!;
    const postMessageSpy = vi.spyOn(window, 'postMessage');
    document.querySelector<HTMLSelectElement>('#cut-lab-input-source')!.value = 'PasteText';
    document.querySelector<HTMLTextAreaElement>('#cut-lab-deck-text')!.value = 'existing deck text';
    document.querySelector<HTMLInputElement>('#cut-lab-deck-url')!.value = 'https://www.moxfield.com/decks/abc123';

    const dispatchResult = form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));

    expect(dispatchResult).toBe(true);
    expect(postMessageSpy).not.toHaveBeenCalled();
    expect(document.querySelector<HTMLTextAreaElement>('#cut-lab-deck-text')!.value).toBe('existing deck text');
    expect(document.querySelector<HTMLInputElement>('#cut-lab-deck-url')!.value).toBe('https://www.moxfield.com/decks/abc123');
  });
});

describe('moxfield extension bridge shared select-backed forms', () => {
  it.each(['bracket', 'manabase', 'deck-primer'])('imports a %s-shaped form and switches it to pasted text', async cacheKey => {
    const form = document.createElement('form');
    form.dataset.cacheKey = cacheKey;
    form.innerHTML = `
      <select name="DeckInputSource"><option value="PasteText">PasteText</option><option value="PublicUrl" selected>PublicUrl</option></select>
      <input name="DeckUrl" value="https://www.moxfield.com/decks/${cacheKey}" />
      <textarea name="DeckText"></textarea>`;
    document.body.append(form);
    const requestSubmitSpy = vi.spyOn(HTMLFormElement.prototype, 'requestSubmit').mockImplementation(() => {});
    const respond = (event: MessageEvent) => {
      const message = event.data as { type?: string; requestId?: string };
      if (!message.requestId) return;
      if (message.type === 'deckflow-extension-ping') {
        window.dispatchEvent(new MessageEvent('message', { source: window, data: { source: 'deckflow-extension', type: 'deckflow-extension-ping-response', requestId: message.requestId, allowed: true } }));
      } else if (message.type === 'deckflow-moxfield-import') {
        window.dispatchEvent(new MessageEvent('message', { source: window, data: { source: 'deckflow-extension', type: 'deckflow-moxfield-import-response', requestId: message.requestId, ok: true, deckText: importedDeckText } }));
      }
    };
    window.addEventListener('message', respond);

    form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));

    await vi.waitFor(() => {
      expect(requestSubmitSpy).toHaveBeenCalledTimes(1);
      expect(form.querySelector<HTMLTextAreaElement>('textarea[name="DeckText"]')!.value).toBe(importedDeckText);
      expect(form.querySelector<HTMLInputElement>('input[name="DeckUrl"]')!.value).toBe('');
      expect(form.querySelector<HTMLSelectElement>('select[name="DeckInputSource"]')!.value).toBe('PasteText');
    });
    window.removeEventListener('message', respond);
    form.remove();
  });

  it('imports deck modules without a cache key', async () => {
    const form = document.createElement('form');
    form.dataset.deckModulesImportForm = '';
    form.innerHTML = '<select name="DeckInputSource"><option value="PasteText">PasteText</option><option value="PublicUrl" selected>PublicUrl</option></select><input name="DeckUrl" value="https://www.moxfield.com/decks/modules" /><textarea name="DeckText"></textarea>';
    document.body.append(form);
    const requestSubmitSpy = vi.spyOn(HTMLFormElement.prototype, 'requestSubmit').mockImplementation(() => {});
    const respond = (event: MessageEvent) => {
      const message = event.data as { type?: string; requestId?: string };
      if (!message.requestId) return;
      if (message.type === 'deckflow-extension-ping') {
        window.dispatchEvent(new MessageEvent('message', { source: window, data: { source: 'deckflow-extension', type: 'deckflow-extension-ping-response', requestId: message.requestId, allowed: true } }));
      } else if (message.type === 'deckflow-moxfield-import') {
        window.dispatchEvent(new MessageEvent('message', { source: window, data: { source: 'deckflow-extension', type: 'deckflow-moxfield-import-response', requestId: message.requestId, ok: true, deckText: importedDeckText } }));
      }
    };
    window.addEventListener('message', respond);

    form.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));

    await vi.waitFor(() => {
      expect(requestSubmitSpy).toHaveBeenCalledTimes(1);
      expect(form.querySelector<HTMLTextAreaElement>('textarea[name="DeckText"]')!.value).toBe(importedDeckText);
    });
    window.removeEventListener('message', respond);
    form.remove();
  });
});
