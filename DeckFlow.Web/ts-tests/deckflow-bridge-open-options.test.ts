import { readFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import { runInNewContext } from 'node:vm';
import { expect, it, vi } from 'vitest';

const require = createRequire(import.meta.url);
const extensionPath = '../../browser-extensions/deckflow-bridge/';
const readScript = (name: string): string => readFileSync(require.resolve(extensionPath + name), 'utf8');
const manifest = require(extensionPath + 'manifest.json');

it.each(['Chromium', 'Firefox'])('opens extension Options through the %s background for a blocked origin', async browserName => {
  const openOptionsPage = vi.fn().mockResolvedValue(undefined);
  const addRuntimeListener = vi.fn();
  const runtime = { onMessage: { addListener: addRuntimeListener }, openOptionsPage };
  const background = {
    importScripts: browserName === 'Chromium' ? vi.fn() : undefined,
    chrome: { runtime },
    browser: browserName === 'Firefox' ? { runtime } : undefined,
  };
  const scripts: string[] = browserName === 'Chromium'
    ? [manifest.background.service_worker]
    : manifest.background.scripts ?? [];
  for (const script of scripts) {
    runInNewContext(readScript(script), background);
  }
  expect(addRuntimeListener).toHaveBeenCalledTimes(1);
  const [receiveRuntimeMessage] = addRuntimeListener.mock.calls[0];
  const sendMessage = vi.fn((message: unknown) => new Promise(resolve => {
    if (!receiveRuntimeMessage(message, {}, resolve)) {
      resolve(undefined);
    }
  }));

  const addPageListener = vi.fn();
  const pageWindow = { addEventListener: addPageListener };
  runInNewContext(readScript('deckflow-bridge.js'), {
    chrome: { runtime: { sendMessage } },
    DeckFlowOriginAllowList: { isOriginAllowed: () => false },
    document: { body: { dataset: { deckflowExtensionBridge: 'enabled' } } },
    window: pageWindow,
  });
  const [, receivePageMessage] = addPageListener.mock.calls[0];
  await receivePageMessage({
    source: pageWindow,
    data: { source: 'deckflow-web', type: 'deckflow-extension-open-options' },
  });

  expect(sendMessage).toHaveBeenCalledExactlyOnceWith({ type: 'deckflow-extension-open-options' });
  expect(openOptionsPage).toHaveBeenCalledTimes(1);
});
