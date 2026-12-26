import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

const key = 'deckflow-home-headline';
const keys = ['deck-analysis', 'cut-lab', 'manabase'];
const motion = Object.assign(new EventTarget(), { matches: false });
const current = () => document.querySelector<HTMLElement>('.is-active')?.dataset.headlineSlide;
const pause = () => document.querySelector<HTMLButtonElement>('[data-headline-pause]')!;
const rotator = () => document.querySelector('[data-headline-rotator]')!;
const tick = (ms = 8000) => vi.advanceTimersByTime(ms);
let hidden = false;
let cleanup: () => void;

async function mount(slides = keys) {
  document.body.innerHTML = `<div data-headline-rotator>
    ${slides.map((slide, index) => `<a href="#" data-headline-slide="${slide}" class="${index === 0 ? 'is-active' : ''}"></a>`).join('')}
    <div class="hub-headline__controls" hidden>
      ${slides.map(slide => `<button data-headline-select="${slide}"></button>`).join('')}
      <button data-headline-pause aria-label="Pause rotation" hidden><span>Ⅱ</span></button>
    </div>
  </div>`;
  await import('../wwwroot/ts/home-headline');
}

function pointer(type: string, pointerType: string) {
  const event = Object.assign(new Event(type), { pointerType });
  rotator().dispatchEvent(event);
}

beforeEach(() => {
  vi.resetModules();
  vi.useFakeTimers();
  localStorage.clear();
  motion.matches = false;
  hidden = false;
  vi.stubGlobal('matchMedia', () => motion);
  vi.spyOn(document, 'hidden', 'get').mockImplementation(() => hidden);
  const pageListeners = vi.spyOn(window, 'addEventListener');
  const documentListeners = vi.spyOn(document, 'addEventListener');
  const motionListeners = vi.spyOn(motion, 'addEventListener');
  cleanup = () => {
    for (const [type, listener] of pageListeners.mock.calls) window.removeEventListener(type, listener);
    for (const [type, listener] of documentListeners.mock.calls) document.removeEventListener(type, listener);
    for (const [type, listener] of motionListeners.mock.calls) motion.removeEventListener(type, listener);
  };
});

afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
  vi.useRealTimers();
  document.body.replaceChildren();
});

describe('home headline', () => {
  it.each([
    [null, 'deck-analysis'],
    ['deck-analysis', 'cut-lab'],
    ['manabase', 'deck-analysis'],
    ['unknown', 'deck-analysis'],
  ])('starts after the stored key %s when available', async (last, expected) => {
    if (last) localStorage.setItem(key, last);
    await mount();
    expect(current()).toBe(expected);
    expect(localStorage.getItem(key)).toBe(expected);
    expect(document.querySelector('[aria-current="true"]')?.getAttribute('data-headline-select')).toBe(expected);
    expect(document.querySelectorAll('[aria-current]')).toHaveLength(1);
  });

  it('works when storage reads and writes throw', async () => {
    vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => { throw new Error(); });
    vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => { throw new Error(); });
    await mount();
    expect(current()).toBe('deck-analysis');
    tick();
    expect(current()).toBe('cut-lab');
  });

  it('rotates every eight seconds and stores each key', async () => {
    await mount();
    for (const expected of ['cut-lab', 'manabase', 'deck-analysis']) {
      tick();
      expect(current()).toBe(expected);
      expect(localStorage.getItem(key)).toBe(expected);
    }
  });

  it.each(['hover', 'focus', 'hidden'])('holds during %s and restarts the full interval', async hold => {
    await mount();
    tick(4000);
    if (hold === 'hover') pointer('pointerenter', 'mouse');
    if (hold === 'focus') pause().focus();
    if (hold === 'hidden') {
      hidden = true;
      document.dispatchEvent(new Event('visibilitychange'));
    }
    tick(16000);
    expect(current()).toBe('deck-analysis');
    if (hold === 'hover') pointer('pointerleave', 'mouse');
    if (hold === 'focus') pause().blur();
    if (hold === 'hidden') {
      hidden = false;
      document.dispatchEvent(new Event('visibilitychange'));
    }
    tick(7999);
    expect(current()).toBe('deck-analysis');
    tick(1);
    expect(current()).toBe('cut-lab');
  });

  it('ignores touch hover', async () => {
    await mount();
    pointer('pointerenter', 'touch');
    tick();
    expect(current()).toBe('cut-lab');
  });

  it('resumes immediately while focused and hovered, then respects both holds', async () => {
    await mount();
    pause().click();
    expect(pause().getAttribute('aria-label')).toBe('Resume rotation');
    expect(pause().textContent).toBe('\u25B6\uFE0E');
    tick();
    expect(current()).toBe('deck-analysis');
    pause().focus();
    pointer('pointerenter', 'mouse');
    pause().click();
    expect(pause().getAttribute('aria-label')).toBe('Pause rotation');
    expect(pause().textContent).toBe('Ⅱ');
    expect(current()).toBe('cut-lab');
    tick();
    pause().blur();
    tick();
    expect(current()).toBe('cut-lab');
    pointer('pointerleave', 'mouse');
    tick();
    expect(current()).toBe('manabase');
  });

  it('shows and stores a chosen slide and pauses', async () => {
    await mount();
    document.querySelector<HTMLButtonElement>('[data-headline-select="manabase"]')!.click();
    expect(current()).toBe('manabase');
    expect(localStorage.getItem(key)).toBe('manabase');
    expect(pause().getAttribute('aria-label')).toBe('Resume rotation');
    tick();
    expect(current()).toBe('manabase');
  });

  it('honors reduced motion on load and when the preference changes', async () => {
    motion.matches = true;
    localStorage.setItem(key, 'deck-analysis');
    await mount();
    tick();
    expect(current()).toBe('cut-lab');
    expect(pause().hidden).toBe(true);
    motion.matches = false;
    motion.dispatchEvent(new Event('change'));
    expect(pause().hidden).toBe(false);
    tick();
    expect(current()).toBe('manabase');
    motion.matches = true;
    motion.dispatchEvent(new Event('change'));
    expect(pause().hidden).toBe(true);
    tick();
    expect(current()).toBe('manabase');
    document.querySelector<HTMLButtonElement>('[data-headline-select="cut-lab"]')!.click();
    expect(current()).toBe('cut-lab');
  });

  it('advances only on a persisted pageshow', async () => {
    await mount();
    window.dispatchEvent(new PageTransitionEvent('pageshow'));
    expect(current()).toBe('deck-analysis');
    window.dispatchEvent(new PageTransitionEvent('pageshow', { persisted: true }));
    expect(current()).toBe('cut-lab');
    expect(localStorage.getItem(key)).toBe('cut-lab');
  });

  it('clears stale hover and focus holds on a persisted pageshow', async () => {
    await mount();
    pointer('pointerenter', 'mouse');
    const link = document.querySelector<HTMLAnchorElement>('a.is-active')!;
    link.focus();
    expect(document.activeElement).toBe(link);

    window.dispatchEvent(new PageTransitionEvent('pageshow', { persisted: true }));
    expect(current()).toBe('cut-lab');
    tick();
    expect(current()).toBe('manabase');
  });

  it('leaves a single slide alone', async () => {
    await mount(['deck-analysis']);
    tick();
    expect(current()).toBe('deck-analysis');
    expect(localStorage.getItem(key)).toBeNull();
    expect(document.querySelector('.hub-headline__controls')?.hasAttribute('hidden')).toBe(true);
  });
});
