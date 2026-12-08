import { expect, test } from '@playwright/test';

test('removed KB routes return 404', async ({ request }) => {
  for (const path of [
    '/content-kb',
    '/content-kb/1',
    '/Admin/ContentKb',
    '/Admin/api/contentkb/deployed-body-hash?naturalKeyType=Youtube&naturalKeyValue=kb-removal-test',
  ]) {
    const response = await request.get(path, { maxRedirects: 0 });
    expect.soft(response.status(), path).toBe(404);
  }
});

test('removed creator route /Admin/CreatorStyle returns 404', async ({ request }) => {
  const response = await request.get('/Admin/CreatorStyle', { maxRedirects: 0 });
  expect(response.status()).toBe(404);
});

test('removed creator route /Admin/CreatorProfile returns 404', async ({ request }) => {
  const response = await request.get('/Admin/CreatorProfile', { maxRedirects: 0 });
  expect(response.status()).toBe(404);
});

test('removed creator route /Admin/YoutubeExport returns 404', async ({ request }) => {
  const response = await request.get('/Admin/YoutubeExport', { maxRedirects: 0 });
  expect(response.status()).toBe(404);
});

test('sitemap has no knowledge base', async ({ request }) => {
  const response = await request.get('/sitemap.xml');
  expect(response.ok()).toBeTruthy();
  expect(await response.text()).not.toContain('content-kb');
});

test('public pages have no knowledge base links', async ({ page }) => {
  for (const path of ['/', '/deck-analysis', '/about', '/help/ai-methodology']) {
    const response = await page.goto(path);
    expect(response?.ok(), path).toBeTruthy();
    await expect.soft(page.locator('a[href*="content-kb"]'), path).toHaveCount(0);
    for (const text of await page.getByText('Knowledge Base', { exact: false }).all()) {
      await expect.soft(text, path).not.toBeVisible();
    }
  }
});
