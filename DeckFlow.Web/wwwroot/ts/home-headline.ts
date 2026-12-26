(() => {
  const rotator = document.querySelector<HTMLElement>('[data-headline-rotator]');
  if (!rotator) return;

  const slides = [...rotator.querySelectorAll<HTMLElement>('[data-headline-slide]')];
  const controls = rotator.querySelector<HTMLElement>('.hub-headline__controls');
  const buttons = [...rotator.querySelectorAll<HTMLButtonElement>('[data-headline-select]')];
  const pause = rotator.querySelector<HTMLButtonElement>('[data-headline-pause]');
  const pauseIcon = pause?.querySelector('span');
  if (slides.length < 2 || !controls || !pause || !pauseIcon) return;

  const storageKey = 'deckflow-home-headline';
  const motion = window.matchMedia('(prefers-reduced-motion: reduce)');
  let current = -1;
  let paused = false;
  let hovered = false;
  let focused = rotator.contains(document.activeElement);
  let timer: number | undefined;

  function show(index: number) {
    current = index;
    slides.forEach((slide, position) => slide.classList.toggle('is-active', position === index));
    buttons.forEach((button, position) => {
      if (position === index) button.setAttribute('aria-current', 'true');
      else button.removeAttribute('aria-current');
    });
    try {
      localStorage.setItem(storageKey, slides[index].dataset.headlineSlide!);
    } catch {
      // Rotation still works when storage is unavailable.
    }
  }

  function advance() {
    show((current + 1) % slides.length);
  }

  function schedule() {
    window.clearTimeout(timer);
    if (paused || motion.matches || hovered || focused || document.hidden) return;
    timer = window.setTimeout(() => {
      advance();
      schedule();
    }, 8000);
  }

  function updatePause() {
    pause!.setAttribute('aria-label', paused ? 'Resume rotation' : 'Pause rotation');
    // Request text presentation so phones do not render the icon as a color emoji.
    pauseIcon!.textContent = paused ? '\u25B6\uFE0E' : 'Ⅱ';
  }

  try {
    const last = localStorage.getItem(storageKey);
    current = slides.findIndex(slide => slide.dataset.headlineSlide === last);
  } catch {
    // The first visit fallback also covers unavailable storage.
  }
  advance();
  controls.hidden = false;
  pause.hidden = motion.matches;
  schedule();

  buttons.forEach((button, index) => button.addEventListener('click', () => {
    show(index);
    paused = true;
    updatePause();
    schedule();
  }));
  pause.addEventListener('click', () => {
    paused = !paused;
    updatePause();
    // Give immediate feedback even if the pause control still has focus or hover.
    if (!paused && !motion.matches && !document.hidden) advance();
    schedule();
  });
  rotator.addEventListener('pointerenter', event => {
    if (event.pointerType !== 'mouse') return;
    hovered = true;
    schedule();
  });
  rotator.addEventListener('pointerleave', event => {
    if (event.pointerType !== 'mouse') return;
    hovered = false;
    schedule();
  });
  rotator.addEventListener('focusin', () => {
    focused = true;
    schedule();
  });
  rotator.addEventListener('focusout', event => {
    focused = event.relatedTarget instanceof Node && rotator.contains(event.relatedTarget);
    schedule();
  });
  document.addEventListener('visibilitychange', schedule);
  motion.addEventListener('change', () => {
    pause.hidden = motion.matches;
    schedule();
  });
  window.addEventListener('pageshow', event => {
    if (!event.persisted) return;
    // The page can freeze over the outgoing link without receiving pointerleave or focusout.
    hovered = false;
    focused = false;
    advance();
    schedule();
  });
})();
