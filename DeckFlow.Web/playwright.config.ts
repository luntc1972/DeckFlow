import { existsSync } from 'node:fs';
import { defineConfig, devices } from '@playwright/test';
import { resolveE2EPort, resolveE2EStubPort } from './e2e/support/e2e-port';
import { effectiveLegalityLookupValue } from './e2e/support/legality-lookup-guard';
import { createContentKbE2eFixture, getContentKbE2eFixtureSkipReason } from './e2e/support/content-kb-e2e-fixture';

const windowsDotnetPath = '/mnt/c/Program Files/dotnet/dotnet.exe';
const dotnetCommand = existsSync(windowsDotnetPath) ? `"${windowsDotnetPath}"` : 'dotnet';
const reuseExistingServer = !process.env.CI || Boolean(process.env.WSL_DISTRO_NAME);
const e2ePort = resolveE2EPort();
const stubSpec = /deck-modules-legality-stub\.spec\.ts/;
const args = process.argv.slice(2);
const stubProject = 'chromium-legality-stub';
const projectFilters = args.flatMap((arg, index) => {
  if (arg.startsWith('--project=')) return [arg.slice('--project='.length)];
  if (arg !== '--project') return [];
  const values = args.slice(index + 1);
  const nextOption = values.findIndex(value => value.startsWith('-'));
  return nextOption === -1 ? values : values.slice(0, nextOption);
});
const specFilters = args.filter(arg => /\.spec\.[jt]s(?::\d+)*$/.test(arg));
// Why: unrelated specs must not depend on a second web server starting successfully.
const wantsStub = process.env.DECKFLOW_E2E_STUB === '1'
  || projectFilters.some(filter => filter.toLowerCase() === stubProject
    || (filter.includes('*') && new RegExp('^' + filter.split('*')
      .map(part => part.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')).join('.*') + '$', 'i').test(stubProject)))
  || specFilters.some(arg => stubSpec.test(arg))
  || (projectFilters.length === 0 && specFilters.length === 0);
// Why: unrelated runs must not fail validation of an unused stub port.
const stubPort = wantsStub ? resolveE2EStubPort() : undefined;
const contentKbIgnore = /content-kb-(notice|public|pending-hidden)\.spec\.ts/;
// Why: Playwright re-evaluates this config in every worker; reuse the main process's temp copy
// so specs and the web server share one fixture and teardown removes the only copy.
const contentKbE2eFixtureSkipReason = process.env.DECKFLOW_E2E_CONTENT_KB_SKIP ?? getContentKbE2eFixtureSkipReason();
if (contentKbE2eFixtureSkipReason) {
  console.warn(contentKbE2eFixtureSkipReason);
  process.env.DECKFLOW_E2E_CONTENT_KB_SKIP = contentKbE2eFixtureSkipReason;
  process.env.DECKFLOW_E2E_CONTENT_BASE = createContentKbE2eFixture(false);
} else {
  process.env.DECKFLOW_E2E_CONTENT_BASE ??= createContentKbE2eFixture();
}
const contentKbE2eContentBase = process.env.DECKFLOW_E2E_CONTENT_BASE;
const webServerWslEnv = existsSync(windowsDotnetPath)
  ? `${process.env.WSLENV ? `${process.env.WSLENV}:` : ''}ContentKb__ContentBase/p:DECKFLOW_DECK_MODULES_LEGALITY_LOOKUP:DECKFLOW_E2E_SCRYFALL_STUB`
  : process.env.WSLENV;
const baseIgnore = contentKbE2eFixtureSkipReason ? [contentKbIgnore] : [];
const sharedServerEnv = {
  ASPNETCORE_ENVIRONMENT: 'Development',
  DECKFLOW_DISABLE_AUTO_BROWSER: 'true',
  FEEDBACK_ADMIN_USER: 'admin',
  FEEDBACK_ADMIN_PASSWORD: 'changeme-local',
  ContentKb__ContentBase: contentKbE2eContentBase,
  DECKFLOW_E2E_CONTENT_BASE: contentKbE2eContentBase,
  WSLENV: webServerWslEnv,
};

export default defineConfig({
  testDir: './e2e',
  testIgnore: contentKbE2eFixtureSkipReason
    ? contentKbIgnore
    : undefined,
  fullyParallel: true,
  retries: process.env.CI ? 1 : 0,
  // Single-worker on CI: the cut-lab decide/tuning specs each drive a
  // simulation-heavy /api/cut-lab/decide loop, and on the 2-core CI runner
  // parallel workers starve each other's decide computation past the per-accept
  // timeout. One worker gives each sim-heavy request the full 2 cores. Local dev
  // (fast, many cores) keeps Playwright's core-count default.
  workers: process.env.CI ? 1 : undefined,
  reporter: process.env.CI ? [['github'], ['html', { open: 'never' }]] : 'list',
  globalTeardown: './e2e/support/content-kb-e2e-fixture-cleanup.ts',
  use: {
    // Force headless so a local WSL run never surfaces a browser window on the Windows host via WSLg.
    headless: true,
    baseURL: `http://localhost:${e2ePort}`,
    httpCredentials: {
      username: process.env.FEEDBACK_ADMIN_USER ?? 'admin',
      password: process.env.FEEDBACK_ADMIN_PASSWORD ?? 'changeme-local',
      // Send Basic auth proactively (not only after a 401 challenge) so the
      // admin pages don't race the challenge round-trip under parallel workers.
      send: 'always',
    },
  },
  projects: [
    {
      name: 'chromium-desktop',
      testIgnore: [...baseIgnore, stubSpec],
      use: {
        ...devices['Desktop Chrome'],
        viewport: { width: 1280, height: 900 },
      },
    },
    {
      name: 'chromium-mobile',
      testIgnore: [...baseIgnore, stubSpec],
      use: {
        ...devices['Desktop Chrome'],
        viewport: { width: 390, height: 844 },
      },
    },
    {
      name: 'webkit-mobile',
      use: {
        ...devices['iPhone 13'],
      },
      // Why: WebKit is the engine every iOS browser uses, and the project had no
      // WebKit coverage at all — which is how the readonly-textarea clamp shipped.
      // Scoped to the mobile/responsive specs only: the full suite includes
      // simulation-heavy cut-lab specs that already run single-worker on the
      // 2-core CI runner, and duplicating those on a second engine would blow the
      // CI budget for no added signal.
      testMatch: /(ui-responsive|sibling-pages-mobile|deck-analysis-mobile|home-desktop-directory|content-kb-notice|content-kb-public|content-kb-pending-hidden)\.spec\.ts/,
    },
    ...(wantsStub ? [{
      name: stubProject,
      testMatch: stubSpec,
      retries: 0,
      use: {
        ...devices['Desktop Chrome'],
        viewport: { width: 1280, height: 900 },
        baseURL: `http://localhost:${stubPort}`,
      },
    }] : []),
  ],
  // NOTE: WSL verification runs start the app first via scripts/run-web-test.sh and
  // then execute Playwright with CI=1 to mirror CI retries/parallelism. Detect
  // WSL so those local CI-mode runs still reuse the already-running headless
  // server, while real CI keeps owning server startup itself.
  // Why: lookup-on specs need a dedicated fixture server; the primary builds first,
  // allowing the stub to reuse its binaries with --no-build instead of racing locked files.
  webServer: [{
    name: 'primary',
    // Use the http-no-browser launch profile, NOT http. The app's Development
    // auto-open-browser is gated on DECKFLOW_DISABLE_AUTO_BROWSER, but a var set
    // in this `env` block does NOT cross the WSL→Windows boundary into the
    // Windows dotnet.exe this command spawns (verified: cmd.exe sees it unset),
    // so a plain `--launch-profile http` run pops a Windows Chrome. The
    // http-no-browser profile bakes DECKFLOW_DISABLE_AUTO_BROWSER=true into the
    // profile's environmentVariables, which `dotnet run` applies in-process
    // Windows-side — the only reliable suppression across WSL interop. The env
    // block below is kept as belt-and-suspenders for native-Linux/CI runs.
    //
    // CI runs the server in Release (reusing the Release build the workflow
    // already produced via --no-build). `dotnet run` otherwise defaults to a
    // Debug build, whose un-optimized, cold-JIT simulation code makes the first
    // /api/cut-lab/decide take >15s on the 2-core runner and deterministically
    // times out the cut-lab decide/tuning specs. Local dev keeps the default
    // Debug build (fast enough on dev hardware, no Release build required).
    // Why: a local CI=1 must not silently serve stale Release binaries.
    command: `${dotnetCommand} run${process.env.GITHUB_ACTIONS ? ' -c Release --no-build' : ''} --launch-profile http-no-browser --urls http://localhost:${e2ePort}`,
    url: `http://localhost:${e2ePort}`,
    reuseExistingServer,
    timeout: 120_000,
    env: {
      ...sharedServerEnv,
      DECKFLOW_DECK_MODULES_LEGALITY_LOOKUP: effectiveLegalityLookupValue(process.env.DECKFLOW_DECK_MODULES_LEGALITY_LOOKUP),
      'DECKFLOW_E2E_SCRYFALL_STUB': '',
    },
  }, ...(wantsStub ? [{
    name: 'scryfall-stub',
    command: `${dotnetCommand} run${process.env.GITHUB_ACTIONS ? ' -c Release' : ''} --no-build --launch-profile http-no-browser --urls http://localhost:${stubPort}`,
    url: `http://localhost:${stubPort}`,
    reuseExistingServer,
    timeout: 120_000,
    env: {
      ...sharedServerEnv,
      DECKFLOW_DECK_MODULES_LEGALITY_LOOKUP: 'true',
      'DECKFLOW_E2E_SCRYFALL_STUB': '1',
    },
  }] : [])],
});
