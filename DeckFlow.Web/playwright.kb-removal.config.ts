import { execFileSync } from 'node:child_process';
import { existsSync, mkdtempSync, rmSync } from 'node:fs';
import { createRequire } from 'node:module';
import { join } from 'node:path';
import { defineConfig, devices } from '@playwright/test';
import { tmpdir } from 'node:os';

const windowsDotnetPath = '/mnt/c/Program Files/dotnet/dotnet.exe';
const dotnetCommand = existsSync(windowsDotnetPath) ? `"${windowsDotnetPath}"` : 'dotnet';
const port = 20517;
const username = process.env.FEEDBACK_ADMIN_USER ?? 'admin';
const password = process.env.FEEDBACK_ADMIN_PASSWORD ?? 'changeme-local';

function resolveTemporaryDirectory(): string {
  if (!existsSync(windowsDotnetPath)) return tmpdir();
  const override = process.env.DECKFLOW_E2E_TEMP_DIR?.trim();
  if (override) return override;
  let lastError: unknown = new Error('no attempts made');
  for (let attempt = 0; attempt < 3; attempt += 1) {
    try {
      const windowsTemporaryDirectory = execFileSync('cmd.exe', ['/d', '/s', '/c', 'echo %TEMP%'], { encoding: 'utf8' }).trim();
      if (!windowsTemporaryDirectory || windowsTemporaryDirectory.includes('%TEMP%')) {
        throw new Error('cmd.exe returned an empty or unexpanded TEMP path');
      }
      const temporaryDirectory = execFileSync('wslpath', ['-u', windowsTemporaryDirectory], { encoding: 'utf8' }).trim();
      if (temporaryDirectory) {
        return temporaryDirectory;
      }
      throw new Error('wslpath returned an empty temporary path');
    } catch (error) {
      lastError = error;
      if (attempt < 2) {
        Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, 250 * (attempt + 1));
      }
    }
  }
  throw new Error(`Unable to resolve the Windows temp directory; set DECKFLOW_E2E_TEMP_DIR to override it: ${lastError instanceof Error ? lastError.message : String(lastError)}`);
}

function seedFlagDatabase(): string {
  let DatabaseSync: typeof import('node:sqlite').DatabaseSync;
  try {
    ({ DatabaseSync } = createRequire(join(process.cwd(), 'package.json'))('node:sqlite'));
    if (!DatabaseSync) throw new Error('DatabaseSync is missing');
  } catch {
    throw new Error('KB removal tests require node:sqlite DatabaseSync (Node >= 22.13).');
  }

  const directory = mkdtempSync(join(resolveTemporaryDirectory(), 'deckflow-kb-removal-'));
  process.on('exit', () => rmSync(directory, { recursive: true, force: true }));
  const database = new DatabaseSync(join(directory, 'feedback.db'));
  try {
    database.exec(`
      CREATE TABLE IF NOT EXISTS feature_flags (
        key        TEXT PRIMARY KEY,
        enabled    INTEGER NOT NULL DEFAULT 1,
        updated_at TEXT NOT NULL DEFAULT (datetime('now'))
      );
      INSERT INTO feature_flags (key, enabled) VALUES ('tool.knowledge-base.enabled', 1), ('sync.directpush-gitbody', 1);
    `);
  } finally {
    database.close();
  }
  return directory;
}

// Workers reload the config; only the runner creates and owns the database.
process.env.DECKFLOW_E2E_KB_REMOVAL_DIR ??= seedFlagDatabase();
const dataDirectory = process.env.DECKFLOW_E2E_KB_REMOVAL_DIR;
const webServerWslEnv = existsSync(windowsDotnetPath)
  ? [process.env.WSLENV, 'MTG_DATA_DIR/p:DECKFLOW_DATABASE_PROVIDER:DECKFLOW_DISABLE_AUTO_BROWSER:FEEDBACK_ADMIN_USER:FEEDBACK_ADMIN_PASSWORD'].filter(Boolean).join(':')
  : process.env.WSLENV;

export default defineConfig({
  testDir: './e2e',
  testMatch: 'kb-removal.spec.ts',
  reporter: 'list',
  use: {
    baseURL: `http://localhost:${port}`,
    headless: true,
    httpCredentials: { username, password, send: 'always' },
  },
  projects: [
    { name: 'chromium-desktop', use: { ...devices['Desktop Chrome'] } },
  ],
  webServer: {
    command: `${dotnetCommand} run --launch-profile http-no-browser --urls http://localhost:${port}`,
    url: `http://localhost:${port}`,
    reuseExistingServer: false,
    timeout: 120_000,
    env: {
      ASPNETCORE_ENVIRONMENT: 'Development',
      MTG_DATA_DIR: dataDirectory,
      DECKFLOW_DATABASE_PROVIDER: 'Sqlite',
      DECKFLOW_DISABLE_AUTO_BROWSER: 'true',
      FEEDBACK_ADMIN_USER: username,
      FEEDBACK_ADMIN_PASSWORD: password,
      WSLENV: webServerWslEnv,
    },
  },
});
