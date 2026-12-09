const E2E_PORT_MIN = 20000;
const E2E_PORT_RANGE = 10000;

/**
 * Resolves the E2E server port for a checkout.
 *
 * Unconfigured checkouts map deterministically into ports 20000 through 29999,
 * avoiding common development-server ports while allowing concurrent worktrees.
 */
export function resolveE2EPort(rootPath: string = process.cwd()): number {
  const configuredPort = process.env.DECKFLOW_E2E_PORT;
  if (configuredPort !== undefined) {
    return Number.parseInt(configuredPort, 10);
  }

  let hash = 0;
  for (const char of rootPath) {
    hash = (hash * 31 + char.charCodeAt(0)) % E2E_PORT_RANGE;
  }

  return E2E_PORT_MIN + hash;
}

/**
 * Resolves the separate lookup-on Scryfall stub server port.
 */
export function resolveE2EStubPort(rootPath: string = process.cwd()): number {
  const configuredPort = process.env.DECKFLOW_E2E_STUB_PORT;
  const primaryPort = resolveE2EPort(rootPath);
  const stubPort = configuredPort !== undefined ? Number(configuredPort) : primaryPort + 10000;
  if (!Number.isInteger(stubPort) || stubPort < 1 || stubPort > 65535) {
    throw new Error(`Invalid Scryfall stub port ${stubPort} (DECKFLOW_E2E_STUB_PORT=${configuredPort ?? 'unset'}): expected an integer from 1 to 65535.`);
  }
  if (stubPort === primaryPort) {
    throw new Error(`Scryfall stub port ${stubPort} must differ from the primary E2E port ${primaryPort}.`);
  }
  return stubPort;
}
