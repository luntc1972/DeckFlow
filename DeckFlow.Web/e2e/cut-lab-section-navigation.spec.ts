import { cutLabPool } from './fixtures/cut-lab-pool';
import { expect, test } from './support/admin-fixtures';
import { importPool } from './support/cut-lab-import';

test.use({ enabledTools: ['Cut Lab'] });

test('shows the initialized section rail only at desktop widths', async ({ page }, testInfo) => {
  await importPool(page, cutLabPool, { commander: 'Zur the Enchanter' });
  const rail = page.getByRole('navigation', { name: 'Sections', includeHidden: true });
  await expect(rail).toHaveCount(1);

  if (testInfo.project.name === 'chromium-mobile') {
    await expect(rail).toBeHidden();
    return;
  }

  await page.setViewportSize({ width: 1023, height: 600 });
  await expect(rail).toBeHidden();
  await page.setViewportSize({ width: 1024, height: 600 });
  await expect(rail).toBeVisible();

  const alwaysAvailable = rail.getByRole('list', { name: 'Always available' });
  await expect(alwaysAvailable.getByRole('button', { name: 'Scenarios' })).toHaveCount(1);
  await expect(alwaysAvailable.getByRole('button', { name: 'Constraints' })).toHaveCount(1);
  const checkGoals = page.getByRole('tab', { name: 'Check goals' });
  await checkGoals.click();
  await expect(rail.getByRole('button', { name: 'Scenarios' })).toHaveCount(1);
  await expect(rail.getByRole('list', { name: 'Check goals' }).getByRole('button', { name: 'Scenarios' })).toHaveCount(0);

  await page.getByRole('tab', { name: 'Cut', exact: true }).click();
  const tuneId = 'cut-lab-section-tune';
  await rail.getByRole('button', { name: 'Tune quantities' }).click();
  await expect(page.locator('#' + tuneId)).toBeFocused();
  await expect(page.locator('#' + tuneId + ' > summary')).toBeInViewport();
  await expect(page.locator('#cut-lab-reference')).toBeHidden();
});
