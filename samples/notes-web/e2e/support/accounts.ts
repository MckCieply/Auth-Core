import { Page, expect } from '@playwright/test';
import { apiUrl, setting } from './env';
import { waitForLink } from './mail';

async function postJson(path: string, body: unknown, token?: string): Promise<Response> {
  return fetch(`${apiUrl()}${path}`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', ...(token === undefined ? {} : { Authorization: `Bearer ${token}` }) },
    body: JSON.stringify(body),
  });
}

/** The development admin's access token, by the API (the address and the password come from scripts/e2e-web.sh). */
async function adminToken(): Promise<string> {
  const response = await postJson('/auth/login', { email: setting('E2E_SEED_EMAIL'), password: setting('E2E_SEED_PASSWORD') });
  if (response.status !== 200) {
    throw new Error(`the development admin could not sign in by the API: ${response.status}: ${await response.text()}`);
  }
  const body = (await response.json()) as { access_token?: unknown };
  if (typeof body.access_token !== 'string') {
    throw new Error('the sign-in of the development admin gave no token');
  }
  return body.access_token;
}

/** The development admin invites the address into the development company with the role named, through the company API (the mail goes out at once). */
export async function inviteByApi(email: string, roleName: string): Promise<void> {
  const token = await adminToken();
  const roles = await fetch(`${apiUrl()}/auth/org/roles`, { headers: { Authorization: `Bearer ${token}` } });
  if (roles.status !== 200) {
    throw new Error(`the list of roles answered ${roles.status}, not 200: ${await roles.text()}`);
  }
  const list = (await roles.json()) as { roles: { id: string; name: string }[] };
  const role = list.roles.find((candidate) => candidate.name === roleName);
  if (role === undefined) {
    throw new Error(`the development company has no role ${roleName}`);
  }
  const response = await postJson('/auth/org/invites', { email, role_id: role.id }, token);
  if (response.status !== 202) {
    throw new Error(`the invitation answered ${response.status}, not 202: ${await response.text()}`);
  }
}

/** A private account (spec 0010) made by the API through the mail: the request, the link of the mail, the completion with the password. */
export async function signUpPrivatelyByApi(email: string, password: string, waitMs = 100_000): Promise<void> {
  const requested = await postJson('/auth/signup', { email, kind: 'private' });
  if (requested.status !== 202) {
    throw new Error(`the private sign-up answered ${requested.status}, not 202: ${await requested.text()}`);
  }
  const link = await waitForLink(email, 'complete-signup', waitMs);
  const token = new URL(link, 'http://placeholder.invalid').searchParams.get('token');
  if (token === null) {
    throw new Error('the sign-up link holds no token');
  }
  const completed = await postJson('/auth/signup/complete', { token, password });
  if (completed.status !== 200) {
    throw new Error(`the completion answered ${completed.status}, not 200: ${await completed.text()}`);
  }
}

/**
 * Spec 0017: the development admin makes a company of its own with a unique name (POST /auth/orgs, spec 0016), goes into it by the API
 * (POST /auth/switch with the refresh cookie of a sign-in made here, so no browser session of the admin moves) and invites the address
 * with the role named (POST /auth/org/invites, 202; the mail goes out at once). `remove()` deletes the company with its name and the
 * admin's password; it may be called twice. When the invitation fails, the company is deleted before the error is thrown.
 */
export async function inviteFromNewCompanyByApi(
  email: string,
  roleName: string,
): Promise<{ companyName: string; remove: () => Promise<void> }> {
  const seedEmail = setting('E2E_SEED_EMAIL');
  const seedPassword = setting('E2E_SEED_PASSWORD');
  const companyName = `Invitor ${Date.now()}-${Math.floor(Math.random() * 1_000_000)}`;
  const remove = async (): Promise<void> => {
    await deleteCompanyByApi(seedEmail, seedPassword, companyName);
  };

  const login = await postJson('/auth/login', { email: seedEmail, password: seedPassword });
  if (login.status !== 200) {
    throw new Error(`the development admin could not sign in by the API: ${login.status}: ${await login.text()}`);
  }
  const loginBody = (await login.json()) as { access_token?: unknown };
  const cookie = login.headers
    .getSetCookie()
    .map((line) => line.split(';')[0])
    .join('; ');
  if (typeof loginBody.access_token !== 'string' || cookie === '') {
    throw new Error('the sign-in gave no token or no refresh cookie');
  }
  const created = await postJson('/auth/orgs', { name: companyName }, loginBody.access_token);
  if (created.status !== 201) {
    throw new Error(`creating the company answered ${created.status}, not 201: ${await created.text()}`);
  }
  const entry = (await created.json()) as { id?: unknown };
  if (typeof entry.id !== 'string') {
    throw new Error('the new company has no id');
  }
  try {
    const switched = await fetch(`${apiUrl()}/auth/switch`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', Cookie: cookie },
      body: JSON.stringify({ org_id: entry.id }),
    });
    const switchedText = await switched.text();
    const switchedBody = (switched.status === 200 ? JSON.parse(switchedText) : {}) as { access_token?: unknown };
    if (switched.status !== 200 || typeof switchedBody.access_token !== 'string') {
      throw new Error(`the switch into the new company answered ${switched.status}, not 200: ${switchedText}`);
    }
    const token = switchedBody.access_token;
    const roles = await fetch(`${apiUrl()}/auth/org/roles`, { headers: { Authorization: `Bearer ${token}` } });
    if (roles.status !== 200) {
      throw new Error(`the list of roles answered ${roles.status}, not 200: ${await roles.text()}`);
    }
    const role = ((await roles.json()) as { roles: { id: string; name: string }[] }).roles.find((candidate) => candidate.name === roleName);
    if (role === undefined) {
      throw new Error(`the new company has no role ${roleName}`);
    }
    const invited = await postJson('/auth/org/invites', { email, role_id: role.id }, token);
    if (invited.status !== 202) {
      throw new Error(`the invitation answered ${invited.status}, not 202: ${await invited.text()}`);
    }
  } catch (error) {
    await remove();
    throw error;
  }
  return { companyName, remove };
}

/** Whether the address and the password still sign in, by the API: the status of POST /auth/login. */
export async function loginStatus(email: string, password: string): Promise<number> {
  return (await postJson('/auth/login', { email, password })).status;
}

/**
 * Deletes a company of the account by the API (the sample has no screen for DELETE /auth/org): signs in, lists the account's spaces, switches
 * into the company named (POST /auth/switch needs the refresh cookie of the sign-in) and deletes it with its name and the password.
 * Returns false when the account has no company of that name (already gone), so a clean-up can run twice.
 */
export async function deleteCompanyByApi(email: string, password: string, companyName: string): Promise<boolean> {
  const login = await postJson('/auth/login', { email, password });
  if (login.status !== 200) {
    throw new Error(`the account could not sign in by the API: ${login.status}: ${await login.text()}`);
  }
  const loginBody = (await login.json()) as { access_token?: unknown };
  const cookie = login.headers
    .getSetCookie()
    .map((line) => line.split(';')[0])
    .join('; ');
  if (typeof loginBody.access_token !== 'string' || cookie === '') {
    throw new Error('the sign-in gave no token or no refresh cookie');
  }
  const listed = await fetch(`${apiUrl()}/auth/orgs`, { headers: { Authorization: `Bearer ${loginBody.access_token}` } });
  if (listed.status !== 200) {
    throw new Error(`the list of companies answered ${listed.status}, not 200: ${await listed.text()}`);
  }
  const spaces = ((await listed.json()) as { orgs: { id: string; name: string; kind: string }[] }).orgs;
  const target = spaces.find((entry) => entry.kind === 'organization' && entry.name === companyName);
  if (target === undefined) {
    return false;
  }
  const switched = await fetch(`${apiUrl()}/auth/switch`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Cookie: cookie },
    body: JSON.stringify({ org_id: target.id }),
  });
  const switchedText = await switched.text();
  const switchedBody = (switched.status === 200 ? JSON.parse(switchedText) : {}) as { access_token?: unknown };
  if (switched.status !== 200 || typeof switchedBody.access_token !== 'string') {
    throw new Error(`the switch into the company answered ${switched.status}, not 200: ${switchedText}`);
  }
  const deleted = await fetch(`${apiUrl()}/auth/org`, {
    method: 'DELETE',
    headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${switchedBody.access_token}` },
    body: JSON.stringify({ name: companyName, password }),
  });
  if (deleted.status !== 204) {
    throw new Error(`deleting the company answered ${deleted.status}, not 204: ${await deleted.text()}`);
  }
  return true;
}

export const NEW_COMPANY = 'New company...';

/** The company picker of the notes screen. */
export const picker = (page: Page) => page.getByTestId('org-picker');

/** Chooses "New company...", types the name, submits, and waits until the account bar names the new company. */
export async function createCompany(page: Page, name: string): Promise<void> {
  await picker(page).selectOption({ label: NEW_COMPANY });
  await expect(page.getByTestId('new-company-form')).toBeVisible();
  await page.getByTestId('new-company-name').fill(name);
  await page.getByTestId('new-company-submit').click();
  await expect(page.getByTestId('me-company')).toHaveText(name);
  await expect(page.getByTestId('new-company-form')).toHaveCount(0);
  await expect(picker(page)).toBeEnabled();
}
