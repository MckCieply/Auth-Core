import { createHash, randomBytes } from 'node:crypto';
import { Server, createServer } from 'node:http';
import { expect, test } from '@playwright/test';
import { apiUrl, setting } from './support/env';
import { signIn } from './support/session';
import { endConfirmationWindow } from './support/settings';

// Spec 0023, criterion 31: consent, the code at a loopback page that the test intercepts, the agents screen, disconnect. Every page of
// this file is on the issuer's origin (the consent screen must be: ADR 0004), so the file sets its own baseURL.
test.use({ baseURL: apiUrl(), screenshot: 'off', video: 'off', trace: 'off' });

// Chromium only. WebKit drops Secure cookies on plain http://localhost, and auth_rt is always Secure (RefreshCookie.cs), so a WebKit
// page that reloads (the authorize redirect) loses its session. The consent screen must share the issuer's origin, which the test stack
// serves over plain http; production runs https.
test.skip(({ browserName }) => browserName === 'webkit', 'WebKit drops the Secure auth_rt cookie on plain http://localhost');

const CALLBACK = 'http://127.0.0.1:33418/callback';
const RESOURCE = `${apiUrl()}/mcp`;
const base64url = (bytes: Buffer): string => bytes.toString('base64url');

/**
 * The agent's loopback listener, as a real agent runs it: a server on 127.0.0.1 that records the address the browser arrives at. (A route
 * of the page does not see this request: the redirect leaves the issuer's origin for a loopback address.)
 */
let server: Server;
let arrived: URL | null = null;

test.beforeEach(async () => {
  arrived = null;
  server = createServer((request, response) => {
    arrived = new URL(request.url ?? '/', 'http://127.0.0.1:33418');
    response.writeHead(200, { 'Content-Type': 'text/html' });
    response.end('<p>The agent got its answer.</p>');
  });
  await new Promise<void>((resolve) => server.listen(33418, '127.0.0.1', resolve));
});

test.afterEach(async () => {
  await new Promise<void>((resolve) => server.close(() => resolve()));
});

async function register(): Promise<{ clientId: string; name: string }> {
  const name = `e2e agent ${Date.now()}-${randomBytes(4).toString('hex')}`;
  const answer = await fetch(`${apiUrl()}/auth/oauth/register`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({
      client_name: name,
      redirect_uris: [CALLBACK],
      grant_types: ['authorization_code', 'refresh_token'],
      response_types: ['code'],
      token_endpoint_auth_method: 'none',
      application_type: 'native',
    }),
  });
  expect(answer.status).toBe(201);
  const body = (await answer.json()) as { client_id: string };
  return { clientId: body.client_id, name };
}

test('a person connects an agent, the agent calls /mcp, and the person disconnects it', async ({ page }) => {
  const { clientId, name: agentName } = await register();
  const verifier = base64url(randomBytes(32));
  const challenge = base64url(createHash('sha256').update(verifier).digest());
  const state = base64url(randomBytes(16));

  await signIn(page, setting('E2E_SEED_EMAIL'), setting('E2E_SEED_PASSWORD'));
  await endConfirmationWindow(page);
  const authorize = new URL(`${apiUrl()}/auth/oauth/authorize`);
  for (const [name, value] of Object.entries({
    response_type: 'code', client_id: clientId, redirect_uri: CALLBACK, code_challenge: challenge, code_challenge_method: 'S256',
    resource: RESOURCE, scope: 'notes:read', state,
  })) {
    authorize.searchParams.set(name, value);
  }
  await page.goto(authorize.toString());

  await expect(page).toHaveURL(/\/connect-agent\?request=[A-Za-z0-9_-]{43}$/);
  await expect(page.getByTestId('agent-local')).toBeVisible();
  await expect(page.getByTestId('agent-resource')).toContainText(RESOURCE);
  await page.getByTestId('agent-approve').click();
  await expect(page.getByTestId('confirm-dialog')).toBeVisible();
  await page.locator('#confirm-password').fill(setting('E2E_SEED_PASSWORD'));
  await page.getByTestId('confirm-submit').click();
  await expect(page.getByText('The agent got its answer.')).toBeVisible();
  const back = arrived as URL | null;
  expect(back?.searchParams.get('state')).toBe(state);
  const code = back?.searchParams.get('code') ?? null;
  expect(code).not.toBeNull();

  const token = await fetch(`${apiUrl()}/auth/oauth/token`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/x-www-form-urlencoded' },
    body: new URLSearchParams({ grant_type: 'authorization_code', code: code ?? '', redirect_uri: CALLBACK, client_id: clientId, code_verifier: verifier, resource: RESOURCE }),
  });
  expect(token.status).toBe(200);
  const { access_token: accessToken } = (await token.json()) as { access_token: string };
  const listed = await fetch(RESOURCE, {
    method: 'POST',
    headers: {
      Authorization: `Bearer ${accessToken}`, 'Content-Type': 'application/json', 'MCP-Protocol-Version': '2026-07-28',
      'Mcp-Method': 'tools/call', 'Mcp-Name': 'list_notes',
    },
    body: JSON.stringify({ jsonrpc: '2.0', id: 1, method: 'tools/call', params: { name: 'list_notes', arguments: {}, _meta: { 'io.modelcontextprotocol/protocolVersion': '2026-07-28' } } }),
  });
  expect(listed.status).toBe(200);
  const answer = (await listed.json()) as { result: { isError: boolean; structuredContent: { notes: unknown } } };
  expect(answer.result.isError).toBe(false);
  expect(Array.isArray(answer.result.structuredContent.notes)).toBe(true);

  await page.goto('/agents');
  // The admin's own grant is in both lists ("yours" and the company's); the test disconnects it from the person's own.
  const row = page.getByTestId('agents-list-account').getByTestId('agent').filter({ has: page.getByText(agentName, { exact: true }) });
  await expect(row).toBeVisible();
  await row.getByTestId('disconnect').click();
  await row.getByTestId('disconnect-confirm').click();
  await expect(row).toHaveCount(0);
});

test('a person denies an agent, and the agent gets access_denied and no code', async ({ page }) => {
  const { clientId } = await register();
  const state = base64url(randomBytes(16));

  await signIn(page, setting('E2E_SEED_EMAIL'), setting('E2E_SEED_PASSWORD'));
  const authorize = new URL(`${apiUrl()}/auth/oauth/authorize`);
  for (const [name, value] of Object.entries({
    response_type: 'code', client_id: clientId, redirect_uri: CALLBACK,
    code_challenge: base64url(createHash('sha256').update(base64url(randomBytes(32))).digest()), code_challenge_method: 'S256',
    resource: RESOURCE, scope: 'notes:read', state,
  })) {
    authorize.searchParams.set(name, value);
  }
  await page.goto(authorize.toString());

  await expect(page).toHaveURL(/\/connect-agent\?request=[A-Za-z0-9_-]{43}$/);
  await page.getByTestId('agent-deny').click();
  await expect(page.getByText('The agent got its answer.')).toBeVisible();
  const answered = arrived as URL | null;
  expect(answered?.searchParams.get('error')).toBe('access_denied');
  expect(answered?.searchParams.get('state')).toBe(state);
  expect(answered?.searchParams.has('code')).toBe(false);
});
