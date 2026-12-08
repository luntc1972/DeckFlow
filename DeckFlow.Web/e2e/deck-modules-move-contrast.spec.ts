import { expect, test } from './support/admin-fixtures';
import { addAlternative, pasteImport } from './support/deck-modules-import';
import { deckModulesThemes as themes } from './support/deck-modules-themes';
import { resolveContrast } from './support/contrast';
import { resolveE2EPort } from './support/e2e-port';

const baseUrl = `http://localhost:${resolveE2EPort()}`;

test.use({ enabledTools: ['Deck Modules'] });

test('keeps Deck Modules Move and Return labels readable in every theme', async ({ page }, testInfo) => {
  test.skip(testInfo.project.name !== 'chromium-desktop', 'Measures desktop Move and Return controls');
  test.setTimeout(300_000);

  await page.setViewportSize({ width: 1280, height: 900 });
  await page.emulateMedia({ reducedMotion: 'reduce' });
  await page.goto('/deck-modules');
  await pasteImport(page, [
    'Commander\n1 Tracer Commander',
    'Deck\n1 Tracer Main One\n1 Tracer Main Two\n1 Tracer Main Three',
  ].join('\n\n'), { waitForResponse: false, exact: true });

  const buttons = [
    { label: 'Move', selector: '[data-deck-modules-move="unassigned:core"]', card: 'Tracer Main Two' },
    { label: 'Return', selector: '[data-deck-modules-move="core:unassigned"]', card: 'Tracer Main One' },
    { label: 'Edit details', selector: '[data-deck-modules-edit]' },
    { label: 'Remove alternative', selector: '[data-deck-modules-remove]' },
  ];
  const move = page.locator('[data-deck-modules-move="unassigned:core"]');
  await page.getByRole('checkbox', { name: 'Select Tracer Main One', exact: true }).check();
  await move.click();
  await addAlternative(page, 'Plan A', 'Cedh', 'Test the selected alternative toolbar.');

  const failures: string[] = [];
  const loadedThemes = new Set<string>();
  for (const theme of themes) {
    await page.context().addCookies([{ name: 'deckflow-theme', value: theme.cookie, url: baseUrl }]);
    await page.reload();
    await expect(move).toBeVisible();

    const stylesheetPath = await page.evaluate(() => {
      const stylesheet = document.querySelector<HTMLLinkElement>('#theme-stylesheet');
      return stylesheet?.sheet ? new URL(stylesheet.href).pathname : null;
    });
    expect(stylesheetPath?.endsWith(`/css/${theme.cookie}`), `${theme.name} loaded stylesheet: ${stylesheetPath}`).toBe(true);
    loadedThemes.add(stylesheetPath!.split('/').pop()!);

    for (const { label, selector, card } of buttons) {
      const button = page.locator(selector);
      if (card) {
        await page.getByRole('checkbox', { name: `Select ${card}`, exact: true }).check();
      }
      await expect(button).toBeVisible();
      await expect(button).toBeEnabled();

      for (const state of ['resting', 'hovered'] as const) {
        if (state === 'resting') {
          await page.mouse.move(0, 0);
        } else {
          await button.hover();
        }
        await button.evaluate(async (element) => {
          await Promise.allSettled(element.getAnimations().map((animation) => animation.finished));
        });

        const { foreground, background, ratio } = await resolveContrast(button);
        const { color, backgroundColor, backgroundImage } = await button.evaluate((element) => {
          const style = getComputedStyle(element);
          return { color: style.color, backgroundColor: style.backgroundColor, backgroundImage: style.backgroundImage };
        });
        if (ratio < 4.5 || backgroundImage !== 'none') {
          failures.push(
            `${theme.name} (${theme.cookie}) ${label} ${state}: ratio ${ratio.toFixed(2)}, ` +
            `foreground rgb(${foreground.r}, ${foreground.g}, ${foreground.b}), ` +
            `background rgb(${background.r}, ${background.g}, ${background.b}), ` +
            `color ${color}, background-color ${backgroundColor}, background-image ${backgroundImage}`,
          );
        }
      }
    }
  }

  expect(loadedThemes.size).toBe(24);
  expect(failures, failures.join('\n')).toEqual([]);
});
