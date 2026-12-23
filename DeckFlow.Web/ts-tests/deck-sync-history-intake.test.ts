import { afterAll, beforeAll, describe, expect, it, vi } from 'vitest';

describe('Deck History intake', () => {
  beforeAll(async () => {
    document.body.innerHTML = `
      <details>
        <form>
          <button type="submit" data-extension-bridge-bypass="true">Load history</button>
          <select id="source" data-df-select><option value="PublicUrl">URL</option></select>
          <input type="url" id="deck-url" value="https://www.moxfield.com/decks/example">
          <input type="text" id="deck-name">
          <input type="text" id="label">
          <button type="submit" data-default-action>Update history</button>
        </form>
      </details>
      <a href="#source" data-open-intake>Add a new version</a>
      <a href="#deck-name" data-open-intake>Edit name</a>`;
    await import('../wwwroot/ts/df-select');
    await import('../wwwroot/ts/deck-sync');
  });

  afterAll(() => {
    document.body.innerHTML = '';
  });

  it.each(['deck-url', 'deck-name', 'label'])('submits Update history on Enter in %s', id => {
    const form = document.querySelector('form')!;
    const updateButton = form.querySelector('[data-default-action]');
    const onSubmit = vi.fn((event: SubmitEvent) => event.preventDefault());
    form.addEventListener('submit', onSubmit, { once: true });

    const enter = new KeyboardEvent('keydown', { key: 'Enter', bubbles: true, cancelable: true });
    document.getElementById(id)!.dispatchEvent(enter);

    expect(enter.defaultPrevented).toBe(true);
    expect(onSubmit).toHaveBeenCalledOnce();
    expect(onSubmit.mock.calls[0][0].submitter).toBe(updateButton);
    expect(form.dataset.extensionBridgeBypass).toBeUndefined();
  });

  it.each([
    ['#source', '.df-select__trigger'],
    ['#deck-name', '#deck-name'],
  ])('opens intake and focuses the visible control for %s', (hash, selector) => {
    const intake = document.querySelector('details')!;
    const link = document.querySelector<HTMLAnchorElement>(`a[href="${hash}"]`)!;
    const control = document.querySelector<HTMLElement>(selector)!;
    const scrollIntoView = vi.fn();
    Object.defineProperty(control, 'scrollIntoView', { value: scrollIntoView });
    intake.open = false;
    link.focus();

    link.click();

    expect(intake.open).toBe(true);
    expect(document.activeElement).toBe(control);
    expect(scrollIntoView).toHaveBeenCalledExactlyOnceWith({ block: 'center' });
  });
});
