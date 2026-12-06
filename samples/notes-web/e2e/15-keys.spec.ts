import { Page, expect, test } from '@playwright/test';
import { inviteByApi, signUpPrivatelyByApi } from './support/accounts';
import { acceptInviteByApi } from './support/api';
import { apiUrl, setting } from './support/env';
import { waitForLink } from './support/mail';
import { signIn, signOut } from './support/session';
import { endConfirmationWindow } from './support/settings';

// Spec 0021, criterion 18: the company's API keys on the stack of scripts/e2e-web.sh (keys on; the development admin holds keys:manage
// through admin: ["*"]). A key is never printed: a failing check names what it looked at, not the key.
const MAIL_WAIT_MS = 100_000;
const KEY_PATTERN = /^authcore_([a-z0-9]{16})_[A-Za-z0-9]{43}$/;

// The new-key panel shows the whole key: nothing that records the page (screenshot, video, trace) may run in this file.
test.use({ screenshot: 'off', video: 'off', trace: 'off' });

// The labels of the keys the tests make: afterEach revokes what is still active under them, whether the test passed or not.
const madeLabels: string[] = [];

/** A fresh unique label, remembered for the cleanup. */
function newLabel(prefix: string): string {
  const label = unique(prefix);
  madeLabels.push(label);
  return label;
}

/**
 * Best-effort cleanup by the API, apart from the browser: the development admin signs in, lists the keys, and revokes every active key
 * whose label this test made (204 or 404 are both fine). It never throws, so it cannot hide the test's own failure, and it prints nothing.
 */
test.afterEach(async () => {
  const labels = madeLabels.splice(0);
  if (labels.length === 0) {
    return;
  }
  const warn = (what: string): void => console.warn(`key cleanup for [${labels.join(', ')}]: ${what}`);
  const timeout = (): AbortSignal => AbortSignal.timeout(10_000);
  try {
    const login = await fetch(`${apiUrl()}/auth/login`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ email: setting('E2E_SEED_EMAIL'), password: setting('E2E_SEED_PASSWORD') }),
      signal: timeout(),
    });
    if (login.status !== 200) {
      warn(`the sign-in answered ${login.status}`);
      return;
    }
    const token = ((await login.json()) as { access_token?: unknown }).access_token;
    if (typeof token !== 'string') {
      warn('the sign-in gave no token');
      return;
    }
    const headers = { Authorization: `Bearer ${token}` };
    const listed = await fetch(`${apiUrl()}/auth/org/keys`, { headers, signal: timeout() });
    if (listed.status !== 200) {
      warn(`the list answered ${listed.status}`);
      return;
    }
    const body = (await listed.json()) as { keys?: { id: string; label: string; state: string }[] };
    for (const key of body.keys ?? []) {
      if (key.state === 'active' && labels.includes(key.label)) {
        const revoked = await fetch(`${apiUrl()}/auth/org/keys/${encodeURIComponent(key.id)}`, { method: 'DELETE', headers, signal: timeout() });
        if (revoked.status !== 204 && revoked.status !== 404) {
          warn(`a revoke answered ${revoked.status}`);
        }
      }
    }
  } catch (error) {
    warn(`failed with ${error instanceof Error ? error.name : 'an unknown error'}`);
  }
});

function unique(prefix: string): string {
  return `${prefix}-${Date.now()}-${Math.floor(Math.random() * 1_000_000)}`;
}

/** Opens the keys screen by the header's link, as a person does. */
async function openKeys(page: Page): Promise<void> {
  await page.getByTestId('keys-link').click();
  await expect(page).toHaveURL(/\/keys$/);
  await expect(page.getByRole('heading', { name: 'API keys', level: 1 })).toBeVisible();
}

/** Fills the form: the label, notes:read only, and the days. */
async function fillForm(page: Page, label: string, days: string): Promise<void> {
  await page.getByTestId('key-label-input').fill(label);
  const box = page.locator('[data-testid="key-permission"][value="notes:read"]');
  await expect(box, 'the form offers notes:read (the product permissions of /auth/me)').toHaveCount(1);
  await box.check();
  await page.getByTestId('key-days').fill(days);
}

/** The row of the key with this label. */
function rowOf(page: Page, label: string) {
  return page.getByTestId('key').filter({ has: page.getByTestId('key-label').getByText(label, { exact: true }) });
}

/** The status the notes service answers to GET /api/notes with the key, as a program would call it. */
async function notesStatus(key: string): Promise<number> {
  const response = await fetch(`${apiUrl()}/api/notes`, { headers: { Authorization: `Bearer ${key}` } });
  return response.status;
}

/** Reads the key of the panel and checks that it is in no storage, cookie, address or history entry of the page. */
async function readKeyOnce(page: Page): Promise<string> {
  await expect(page.getByTestId('key-panel')).toContainText('Copy this key now. You will not see it again.');
  const key = await page.getByTestId('new-key').inputValue();
  expect(KEY_PATTERN.test(key), 'the panel shows a key of the documented pattern').toBe(true);
  const kept = await page.evaluate(() =>
    JSON.stringify([Object.entries(sessionStorage), Object.entries(localStorage), history.state, document.cookie, location.href, window.name, document.title]),
  );
  expect(kept.includes(key), 'the key is in sessionStorage, localStorage, the history entry, a cookie or the address').toBe(false);
  const cookies = await page.context().cookies();
  expect(cookies.some((cookie) => cookie.value.includes(key)), 'a cookie of the browser holds the key').toBe(false);
  return key;
}

/** Revokes the key of the row through the inline confirmation and waits for "Revoked". */
async function revokeRow(page: Page, label: string): Promise<void> {
  const row = rowOf(page, label);
  await row.getByTestId('revoke').click();
  await expect(row.getByTestId('revoke-confirmation')).toHaveText('Programs that use this key stop working within 30 seconds.');
  await row.getByTestId('revoke-confirm').click();
  await expect(row.getByTestId('key-state')).toHaveText('Revoked');
}

test('a company admin creates a key, sees it once, the key reads the notes, and after "Revoke" the notes service refuses it within 40 seconds', async ({ page }) => {
  test.setTimeout(150_000);
  const label = newLabel('e2e bot');
  await signIn(page, setting('E2E_SEED_EMAIL'), setting('E2E_SEED_PASSWORD'));
  await openKeys(page);

  // The sign-in opened the window: "Create" makes the key at once, without "Confirm it's you".
  await fillForm(page, label, '7');
  await page.getByTestId('key-create').click();
  const key = await readKeyOnce(page);
  await expect(page.getByTestId('confirm-dialog')).toHaveCount(0);
  expect(await notesStatus(key), 'the new key at GET /api/notes').toBe(200);

  // "Done" drops the key; the list shows the row, active, made by the person; a reload shows no key.
  await page.getByTestId('key-done').click();
  await expect(page.getByTestId('key-panel')).toHaveCount(0);
  const row = rowOf(page, label);
  await expect(row.getByTestId('key-state')).toHaveText('Active');
  await expect(row.getByTestId('key-maker')).toHaveText('Made by You');
  await expect(row.getByTestId('key-permissions')).toHaveText('notes:read');
  await expect(row.getByTestId('key-id')).toHaveText(KEY_PATTERN.exec(key)![1]);
  await page.reload();
  await expect(rowOf(page, label).getByTestId('key-state')).toHaveText('Active');
  await expect(page.getByTestId('key-panel')).toHaveCount(0);
  expect((await page.content()).includes(key), 'the page holds the key after a reload').toBe(false);

  // "Revoke": the row says "Revoked" at once; the notes service may reuse its answer for 30 seconds, then refuses the key.
  await revokeRow(page, label);
  await expect
    .poll(() => notesStatus(key), { message: 'the revoked key at GET /api/notes', timeout: 40_000, intervals: [1_000] })
    .toBe(401);
});

test('with the confirmation window ended, "Create" asks "Confirm it\'s you", and after the password the key is made at once', async ({ page }) => {
  test.setTimeout(120_000);
  const label = newLabel('e2e confirmed');
  await signIn(page, setting('E2E_SEED_EMAIL'), setting('E2E_SEED_PASSWORD'));
  await openKeys(page);
  await endConfirmationWindow(page);

  await fillForm(page, label, '1');
  await page.getByTestId('key-create').click();
  const dialog = page.getByTestId('confirm-dialog');
  await expect(dialog.getByRole('heading', { name: "Confirm it's you" })).toBeVisible();
  await expect(page.getByTestId('key-panel')).toHaveCount(0);
  await expect(rowOf(page, label)).toHaveCount(0);

  await dialog.getByLabel('Password').fill(setting('E2E_SEED_PASSWORD'));
  await dialog.getByRole('button', { name: 'Confirm' }).click();
  const key = await readKeyOnce(page);
  await expect(page.getByTestId('confirm-dialog')).toHaveCount(0);
  expect(await notesStatus(key), 'the key made after the confirmation at GET /api/notes').toBe(200);

  await page.getByTestId('key-done').click();
  await revokeRow(page, label);
});

test('a member without keys:manage and a private person see no "API keys", and /keys says they cannot manage keys', async ({ page }) => {
  test.setTimeout(300_000);
  const password = setting('E2E_USER_PASSWORD');

  // A viewer of the development company (viewer: [notes:read]).
  const viewer = `${unique('keys-viewer')}@e2e.test`;
  await inviteByApi(viewer, 'viewer');
  await acceptInviteByApi(await waitForLink(viewer, 'invite', MAIL_WAIT_MS), password);
  await signIn(page, viewer, password);
  await expect(page.getByTestId('keys-link')).toHaveCount(0);
  await page.goto('/keys');
  await expect(page.getByTestId('keys-forbidden')).toHaveText("You cannot manage this company's API keys.");
  await expect(page.getByTestId('key-form')).toHaveCount(0);
  await page.goto('/notes');
  await signOut(page);

  // A private person: a personal space is not a company.
  const person = `${unique('keys-private')}@e2e.test`;
  await signUpPrivatelyByApi(person, password, MAIL_WAIT_MS);
  await signIn(page, person, password);
  await expect(page.getByTestId('keys-link')).toHaveCount(0);
  await page.goto('/keys');
  await expect(page.getByTestId('keys-forbidden')).toHaveText("You cannot manage this company's API keys.");
  await expect(page.getByTestId('key-form')).toHaveCount(0);
});
