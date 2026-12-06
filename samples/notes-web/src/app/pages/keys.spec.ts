import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { vi } from 'vitest';
import { AuthService, Me } from '../auth/auth.service';
import { adminMe, clickOn, has, holdToken, pageText, privateMe, settle, signedInAs, typeInto, withWindow } from '../../testing/helpers';
import { KeysPage } from './keys';

const status = (code: number) => ({ status: code, statusText: String(code) });
// A made-up key of the right shape, joined at run time: no file holds a whole key (the secret scan's rule, spec 0020).
const SECRET = '0123456789abcdefghijklmnopqrstuvwxyzABCDEFG';
const KEY = ['authcore', 'abcdefghijklmnop', SECRET].join('_');
const keeper: Me = { ...adminMe, permissions: [...adminMe.permissions, 'keys:manage', 'members:manage'] };
const open5: Me = withWindow(keeper, new Date(Date.now() + 5 * 60 * 1000));
const former = '66666666-6666-6666-6666-666666666666';

const key = (over: Record<string, unknown>) => ({
  id: 'aaaaaaaaaaaaaaaa',
  label: 'eval bot',
  permissions: ['notes:read'],
  state: 'active',
  created_at: '2026-12-01T10:00:00Z',
  expires_at: '2026-12-31T10:00:00Z',
  revoked_at: null,
  created_via: 'api',
  created_by: { user_id: adminMe.sub, email: adminMe.email },
  ...over,
});

const list = (keys: object[] = [], max = 90, limit = 100) => ({ keys, max_lifetime_days: max, active_limit: limit });

const listOfFour = list([
  key({ id: 'rrrrrrrrrrrrrrrr', label: 'old bot', state: 'revoked', revoked_at: '2026-12-02T10:00:00Z', created_at: '2026-12-03T10:00:00Z' }),
  key({ id: 'aaaaaaaaaaaaaaaa', label: 'mine' }),
  key({ id: 'bbbbbbbbbbbbbbbb', label: 'theirs', created_by: { user_id: former, email: 'ola@example.test' } }),
  key({ id: 'cccccccccccccccc', label: 'gone', created_by: null }),
  key({ id: 'dddddddddddddddd', label: 'cli', created_via: 'cli', created_by: null, state: 'expired' }),
]);

async function open(me: Me = keeper, keys: object = list()) {
  TestBed.configureTestingModule({
    providers: [provideRouter([{ path: 'keys', component: KeysPage }]), provideHttpClient(), provideHttpClientTesting()],
  });
  const ctrl = TestBed.inject(HttpTestingController);
  await signedInAs(TestBed.inject(AuthService), ctrl, me);
  const fixture = TestBed.createComponent(KeysPage);
  fixture.detectChanges();
  if (me.permissions.includes('keys:manage') && me.org_kind === 'organization') {
    ctrl.expectOne('/auth/org/keys').flush(keys);
  }
  await settle(fixture);
  fixture.detectChanges();
  return { fixture, ctrl, root: fixture.nativeElement as HTMLElement };
}

type Opened = Awaited<ReturnType<typeof open>>;

function rows(opened: Opened): string[] {
  return Array.from(opened.root.querySelectorAll<HTMLElement>('[data-testid="key"]')).map((row) => row.dataset['id'] ?? '');
}

function fill(opened: Opened, label = 'eval bot', days = '7'): void {
  typeInto(opened.fixture, '[data-testid="key-label-input"]', label);
  typeInto(opened.fixture, '[data-testid="key-days"]', days);
  const box = opened.root.querySelector<HTMLInputElement>('[data-testid="key-permission"][value="notes:read"]')!;
  box.click();
  opened.fixture.detectChanges();
}

/** "Create": the screen reads GET /auth/me first (Decision 16). */
async function create(opened: Opened, me: Me = open5): Promise<void> {
  clickOn(opened.fixture, '[data-testid="key-create"]');
  await settle(opened.fixture);
  opened.ctrl.expectOne('/auth/me').flush(me);
  await settle(opened.fixture);
  opened.fixture.detectChanges();
}

async function answer(opened: Opened, body: object, code: number): Promise<void> {
  const request = opened.ctrl.expectOne((r) => r.url === '/auth/org/keys' && r.method === 'POST');
  request.flush(body, status(code));
  await settle(opened.fixture);
  opened.fixture.detectChanges();
}

/** The values of the inputs on the screen: the key is bound to a property, so it is never in the markup. */
function inputValues(opened: Opened): string[] {
  return Array.from(opened.root.querySelectorAll<HTMLInputElement>('input')).map((i) => i.value);
}

function everywhereButThePage(): string {
  return [
    JSON.stringify({ ...sessionStorage }),
    JSON.stringify({ ...localStorage }),
    document.cookie,
    window.location.href,
    JSON.stringify(history.state ?? null),
    JSON.stringify(TestBed.inject(Router).currentNavigation()?.extras.state ?? null),
    TestBed.inject(Router).url,
  ].join(' ');
}

describe('KeysPage (spec 0021)', () => {
  // Global state this file touches: the clipboard of the navigator, the history state, the storages, the fake timers (none now), the testing module.
  let clipboardBefore: PropertyDescriptor | undefined;
  let historyBefore: unknown;

  beforeEach(() => {
    clipboardBefore = Object.getOwnPropertyDescriptor(navigator, 'clipboard');
    historyBefore = history.state;
  });

  afterEach(() => {
    if (clipboardBefore === undefined) {
      Reflect.deleteProperty(navigator, 'clipboard');
    } else {
      Object.defineProperty(navigator, 'clipboard', clipboardBefore);
    }
    history.replaceState(historyBefore, '');
    vi.useRealTimers();
    TestBed.resetTestingModule();
    sessionStorage.clear();
    localStorage.clear();
  });

  it('a member without keys:manage sees one sentence and nothing else, and nothing is read', async () => {
    const { fixture, ctrl } = await open({ ...adminMe });
    expect(pageText(fixture)).toContain("You cannot manage this company's API keys.");
    expect(has(fixture, '[data-testid="key-form"]')).toBe(false);
    expect(has(fixture, '[data-testid="keys"]')).toBe(false);
    ctrl.expectNone('/auth/org/keys');
  });

  it('a personal space is not a company: the same sentence, even with the permission listed', async () => {
    const { fixture, ctrl } = await open({ ...privateMe, permissions: [...privateMe.permissions, 'keys:manage'] });
    expect(has(fixture, '[data-testid="keys-forbidden"]')).toBe(true);
    ctrl.expectNone('/auth/org/keys');
  });

  it('lists active keys first, each with its label, id, permissions, state, dates and who made it', async () => {
    const opened = await open(keeper, listOfFour);
    expect(rows(opened)).toEqual(['aaaaaaaaaaaaaaaa', 'bbbbbbbbbbbbbbbb', 'cccccccccccccccc', 'rrrrrrrrrrrrrrrr', 'dddddddddddddddd']);
    const text = (id: string) => opened.root.querySelector<HTMLElement>(`[data-testid="key"][data-id="${id}"]`)!.textContent ?? '';
    expect(text('aaaaaaaaaaaaaaaa')).toContain('mine');
    expect(text('aaaaaaaaaaaaaaaa')).toContain('notes:read');
    expect(text('aaaaaaaaaaaaaaaa')).toContain('Active');
    expect(text('aaaaaaaaaaaaaaaa')).toContain('Expires 2026-12-31');
    expect(text('aaaaaaaaaaaaaaaa')).toContain('Created 2026-12-01');
    expect(text('aaaaaaaaaaaaaaaa')).toContain('Made by You');
    expect(text('bbbbbbbbbbbbbbbb')).toContain('Made by ola@example.test');
    expect(text('cccccccccccccccc')).toContain('Made by A former member');
    expect(text('dddddddddddddddd')).toContain('Made by The operator');
    expect(text('dddddddddddddddd')).toContain('Expired');
    expect(text('rrrrrrrrrrrrrrrr')).toContain('Revoked');
  });

  it('only an active key has "Revoke"', async () => {
    const opened = await open(keeper, listOfFour);
    const revocable = Array.from(opened.root.querySelectorAll<HTMLElement>('[data-testid="revoke"]')).map((b) => b.dataset['id']);
    expect(revocable).toEqual(['aaaaaaaaaaaaaaaa', 'bbbbbbbbbbbbbbbb', 'cccccccccccccccc']);
  });

  it('"Revoke" asks inline first; "Cancel" sends nothing', async () => {
    const opened = await open(keeper, list([key({})]));
    clickOn(opened.fixture, '[data-testid="revoke"]');
    opened.fixture.detectChanges();
    expect(pageText(opened.fixture)).toContain('Programs that use this key stop working within 30 seconds.');
    clickOn(opened.fixture, '[data-testid="revoke-cancel"]');
    opened.fixture.detectChanges();
    expect(pageText(opened.fixture)).not.toContain('stop working within 30 seconds');
    opened.ctrl.expectNone((r) => r.method === 'DELETE');
  });

  it.each([204, 404])('a revocation answered %s reads the list again', async (code) => {
    const opened = await open(keeper, list([key({})]));
    clickOn(opened.fixture, '[data-testid="revoke"]');
    opened.fixture.detectChanges();
    clickOn(opened.fixture, '[data-testid="revoke-confirm"]');
    opened.fixture.detectChanges();
    expect(has(opened.fixture, '[data-testid="revoke-confirm"][disabled]')).toBe(true);
    const request = opened.ctrl.expectOne('/auth/org/keys/aaaaaaaaaaaaaaaa');
    expect(request.request.method).toBe('DELETE');
    request.flush(code === 204 ? null : { error: 'not_found' }, status(code));
    await settle(opened.fixture);
    opened.ctrl.expectOne('/auth/org/keys').flush(list([key({ state: 'revoked', revoked_at: '2026-12-06T10:00:00Z' })]));
    await settle(opened.fixture);
    opened.fixture.detectChanges();
    expect(pageText(opened.fixture)).toContain('Revoked');
    expect(has(opened.fixture, '[data-testid="key-error"]')).toBe(false);
  });

  it('the form offers the product permissions the member holds, and 30 days, or the maximum when it is lower', async () => {
    const opened = await open({ ...keeper, permissions: [...keeper.permissions, 'roles:manage', 'org:delete', 'org:manage'] }, list([], 14));
    const boxes = Array.from(opened.root.querySelectorAll<HTMLInputElement>('[data-testid="key-permission"]')).map((b) => b.value);
    expect(boxes).toEqual(['notes:read', 'notes:write']);
    expect(opened.root.querySelector<HTMLInputElement>('[data-testid="key-days"]')!.value).toBe('14');
    expect(pageText(opened.fixture)).toContain('A key can do only what you can do.');
    expect(pageText(opened.fixture)).toContain('Create a key');
  });

  it('a company at its bound sees the sentence instead of the form', async () => {
    const opened = await open(keeper, list([key({}), key({ id: 'bbbbbbbbbbbbbbbb' })], 90, 2));
    expect(has(opened.fixture, '[data-testid="key-form"]')).toBe(false);
    expect(pageText(opened.fixture)).toContain('This company has the most active keys it may have. Revoke one first.');
    expect(pageText(opened.fixture)).not.toContain('Create a key');
  });

  it('with the window open, "Create" sends the label, the permissions and the days, and shows the key once', async () => {
    const opened = await open();
    fill(opened);
    await create(opened);
    const request = opened.ctrl.expectOne((r) => r.url === '/auth/org/keys' && r.method === 'POST');
    expect(request.request.body).toEqual({ label: 'eval bot', permissions: ['notes:read'], days: 7 });
    expect(has(opened.fixture, '[data-testid="key-create"][disabled]')).toBe(true);
    request.flush({ id: 'aaaaaaaaaaaaaaaa', key: KEY, label: 'eval bot', permissions: ['notes:read'] }, status(201));
    await settle(opened.fixture);
    opened.fixture.detectChanges();
    expect(pageText(opened.fixture)).toContain('Copy this key now. You will not see it again.');
    const field = opened.root.querySelector<HTMLInputElement>('[data-testid="new-key"]')!;
    expect(field.value).toBe(KEY);
    expect(field.readOnly).toBe(true);
    expect(everywhereButThePage()).not.toContain(KEY);
    expect(everywhereButThePage()).not.toContain(SECRET);
  });

  it('"Done" drops the key and reads the list again', async () => {
    const opened = await open();
    fill(opened);
    await create(opened);
    await answer(opened, { id: 'aaaaaaaaaaaaaaaa', key: KEY, label: 'eval bot', permissions: ['notes:read'] }, 201);
    expect(inputValues(opened)).toContain(KEY);
    clickOn(opened.fixture, '[data-testid="key-done"]');
    await settle(opened.fixture);
    opened.ctrl.expectOne('/auth/org/keys').flush(list([key({})]));
    await settle(opened.fixture);
    opened.fixture.detectChanges();
    expect(has(opened.fixture, '[data-testid="key-panel"]')).toBe(false);
    expect(inputValues(opened)).not.toContain(KEY);
    expect(opened.root.textContent).not.toContain(KEY);
  });

  it('"Copy" writes the key to the clipboard only', async () => {
    const writeText = vi.fn().mockResolvedValue(undefined);
    Object.defineProperty(navigator, 'clipboard', { value: { writeText }, configurable: true });
    const opened = await open();
    fill(opened);
    await create(opened);
    await answer(opened, { id: 'aaaaaaaaaaaaaaaa', key: KEY, label: 'eval bot', permissions: ['notes:read'] }, 201);
    clickOn(opened.fixture, '[data-testid="key-copy"]');
    await settle(opened.fixture);
    expect(writeText).toHaveBeenCalledWith(KEY);
    expect(everywhereButThePage()).not.toContain(KEY);
  });

  it.each([
    ['confirmed_until is null', withWindow(keeper, null)],
    ['confirmed_until is past', withWindow(keeper, new Date(Date.now() - 1000))],
  ])('%s: the dialog opens and nothing is sent; a password confirmation sends the creation at once', async (_, me) => {
    const opened = await open();
    fill(opened);
    await create(opened, me);
    expect(has(opened.fixture, '[data-testid="confirm-dialog"]')).toBe(true);
    opened.ctrl.expectNone((r) => r.url === '/auth/org/keys' && r.method === 'POST');
    opened.ctrl.match('/auth/options').forEach((r) => r.flush({ signup: 'invite-only', private_signup: 'off', providers: [], org_creation: 'off' }));
    typeInto(opened.fixture, '#confirm-password', 'Correct-horse-1');
    clickOn(opened.fixture, '[data-testid="confirm-submit"]');
    await settle(opened.fixture);
    opened.ctrl.expectOne('/auth/account/confirm').flush(null, status(204));
    await settle(opened.fixture);
    opened.ctrl.match('/auth/me').forEach((r) => r.flush(open5));
    await settle(opened.fixture);
    const request = opened.ctrl.expectOne((r) => r.url === '/auth/org/keys' && r.method === 'POST');
    expect(request.request.body).toEqual({ label: 'eval bot', permissions: ['notes:read'], days: 7 });
  });

  it('403 confirmation_required opens the dialog too', async () => {
    const opened = await open();
    fill(opened);
    await create(opened);
    await answer(opened, { error: 'confirmation_required' }, 403);
    opened.ctrl.match('/auth/options').forEach((r) => r.flush({ signup: 'invite-only', private_signup: 'off', providers: [], org_creation: 'off' }));
    opened.fixture.detectChanges();
    expect(has(opened.fixture, '[data-testid="confirm-dialog"]')).toBe(true);
  });

  it('the dialog of this screen arms the target confirm_keys for a provider confirmation', async () => {
    const providerKeeper: Me = { ...keeper, has_password: false, linked_providers: ['github'] };
    const opened = await open(providerKeeper);
    fill(opened);
    await create(opened, withWindow(providerKeeper, null));
    opened.ctrl.expectOne('/auth/options').flush({ signup: 'invite-only', private_signup: 'off', providers: ['github'], org_creation: 'off' });
    await settle(opened.fixture);
    opened.fixture.detectChanges();
    const link = opened.root.querySelector<HTMLAnchorElement>('[data-testid="provider-github"]')!;
    link.addEventListener('click', (event) => event.preventDefault());
    link.click();
    expect(sessionStorage.getItem('notes-web.reauth')).toMatch(/^confirm_keys:\d+$/);
    expect(everywhereButThePage()).not.toContain('eval bot');
  });

  it.each([
    ['invalid_label', 400, 'Give the key a name of 1 to 100 characters, with no space at the start or the end.'],
    ['invalid_permissions', 400, 'Choose at least one permission.'],
    ['invalid_lifetime', 400, 'Choose a lifetime from 1 to 90 days.'],
    ['key_limit_reached', 409, 'This company has the most active keys it may have. Revoke one first.'],
  ] as const)('%s: its sentence', async (code, httpStatus, sentence) => {
    const opened = await open();
    fill(opened);
    await create(opened);
    await answer(opened, { error: code }, httpStatus);
    opened.ctrl.match('/auth/org/keys').forEach((r) => r.flush(list()));
    await settle(opened.fixture);
    opened.fixture.detectChanges();
    expect(pageText(opened.fixture)).toContain(sentence);
    expect(has(opened.fixture, '[data-testid="key-create"][disabled]')).toBe(false);
  });

  it('permission_not_held: its sentence, and the person is read again', async () => {
    const opened = await open();
    fill(opened);
    await create(opened);
    await answer(opened, { error: 'permission_not_held' }, 403);
    opened.ctrl.expectOne('/auth/me').flush(open5);
    await settle(opened.fixture);
    opened.fixture.detectChanges();
    expect(pageText(opened.fixture)).toContain('You can only give a key permissions you have yourself.');
  });

  it.each(['permissions_changed', 'forbidden', 'not_found'])('%s: the person is read again; without keys:manage the screen says so', async (code) => {
    const opened = await open();
    fill(opened);
    await create(opened);
    await answer(opened, { error: code }, code === 'not_found' ? 404 : 403);
    opened.ctrl.expectOne('/auth/me').flush({ ...adminMe });
    await settle(opened.fixture);
    opened.fixture.detectChanges();
    expect(has(opened.fixture, '[data-testid="keys-forbidden"]')).toBe(true);
  });

  it.each([
    ['session_required', 401],
    ['too_many_requests', 429],
  ] as const)('%s adds no sentence of the screen (the interceptor handles it)', async (code, httpStatus) => {
    const opened = await open();
    fill(opened);
    await create(opened);
    await answer(opened, { error: code }, httpStatus);
    expect(has(opened.fixture, '[data-testid="key-error"]')).toBe(false);
    expect(has(opened.fixture, '[data-testid="key-create"][disabled]')).toBe(false);
  });

  it.each(['', '7.5'])('a lifetime that is not a whole number (%j) is refused here, and nothing is sent', async (days) => {
    const opened = await open();
    fill(opened, 'eval bot', days);
    clickOn(opened.fixture, '[data-testid="key-create"]');
    await settle(opened.fixture);
    opened.fixture.detectChanges();
    expect(pageText(opened.fixture)).toContain('Choose a lifetime from 1 to 90 days.');
    opened.ctrl.expectNone('/auth/me');
    opened.ctrl.expectNone((r) => r.method === 'POST');
  });

  // Fix round 1
  it('a failed copy says so, and the key stays on the screen', async () => {
    const writeText = vi.fn().mockRejectedValue(new Error('refused'));
    Object.defineProperty(navigator, 'clipboard', { value: { writeText }, configurable: true });
    const opened = await open();
    fill(opened);
    await create(opened);
    await answer(opened, { id: 'aaaaaaaaaaaaaaaa', key: KEY, label: 'eval bot', permissions: ['notes:read'] }, 201);
    clickOn(opened.fixture, '[data-testid="key-copy"]');
    await settle(opened.fixture);
    expect(pageText(opened.fixture)).toContain('Select the key and copy it by hand.');
    expect(pageText(opened.fixture)).not.toContain('Copied.');
    expect(opened.root.querySelector<HTMLInputElement>('[data-testid="new-key"]')!.value).toBe(KEY);
  });

  it('while the new key is shown the form is gone, so a second creation cannot drop the first key', async () => {
    const opened = await open();
    fill(opened);
    await create(opened);
    await answer(opened, { id: 'aaaaaaaaaaaaaaaa', key: KEY, label: 'eval bot', permissions: ['notes:read'] }, 201);
    expect(has(opened.fixture, '[data-testid="key-panel"]')).toBe(true);
    expect(has(opened.fixture, '[data-testid="key-form"]')).toBe(false);
    clickOn(opened.fixture, '[data-testid="key-done"]');
    await settle(opened.fixture);
    opened.ctrl.expectOne('/auth/org/keys').flush(list());
    await settle(opened.fixture);
    opened.fixture.detectChanges();
    expect(has(opened.fixture, '[data-testid="key-form"]')).toBe(true);
  });

  it('a lost permission drops the key from memory too', async () => {
    const opened = await open(keeper, list([key({ id: 'bbbbbbbbbbbbbbbb' })]));
    fill(opened);
    await create(opened);
    await answer(opened, { id: 'aaaaaaaaaaaaaaaa', key: KEY, label: 'eval bot', permissions: ['notes:read'] }, 201);
    clickOn(opened.fixture, '[data-testid="revoke"]');
    opened.fixture.detectChanges();
    clickOn(opened.fixture, '[data-testid="revoke-confirm"]');
    await settle(opened.fixture);
    opened.ctrl.expectOne('/auth/org/keys/bbbbbbbbbbbbbbbb').flush({ error: 'permissions_changed' }, status(403));
    await settle(opened.fixture);
    opened.ctrl.expectOne('/auth/me').flush({ ...adminMe });
    await settle(opened.fixture);
    opened.fixture.detectChanges();
    expect(has(opened.fixture, '[data-testid="keys-forbidden"]')).toBe(true);
    const held = (opened.fixture.componentInstance as unknown as { created: () => unknown }).created();
    expect(held).toBeNull();
  });

  it.each([
    ['at its bound', list([key({}), key({ id: 'bbbbbbbbbbbbbbbb' })], 90, 2)],
    ['with the form open', list([key({})])],
  ])('a revocation that fails shows its sentence above the list, %s', async (_, keys) => {
    const opened = await open(keeper, keys);
    clickOn(opened.fixture, '[data-testid="revoke"]');
    opened.fixture.detectChanges();
    clickOn(opened.fixture, '[data-testid="revoke-confirm"]');
    await settle(opened.fixture);
    opened.ctrl.expectOne('/auth/org/keys/aaaaaaaaaaaaaaaa').flush({ error: 'boom' }, status(500));
    await settle(opened.fixture);
    opened.fixture.detectChanges();
    expect(has(opened.fixture, '[data-testid="key-error"]')).toBe(true);
    expect(pageText(opened.fixture)).toContain('Something went wrong');
    const errorAt = opened.root.querySelector('[data-testid="key-error"]')!;
    const listAt = opened.root.querySelector('[data-testid="keys"]')!;
    expect(errorAt.compareDocumentPosition(listAt) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  });

  it('a list that cannot be read: its sentence and "Try again", and no form with a lifetime of "1 to 1 days"', async () => {
    const opened = await open(keeper, { nothing: true });
    expect(has(opened.fixture, '[data-testid="key-form"]')).toBe(false);
    expect(has(opened.fixture, '[data-testid="try-again"]')).toBe(true);
    clickOn(opened.fixture, '[data-testid="try-again"]');
    await settle(opened.fixture);
    opened.ctrl.expectOne('/auth/org/keys').flush(list([key({})]));
    await settle(opened.fixture);
    opened.fixture.detectChanges();
    expect(rows(opened)).toEqual(['aaaaaaaaaaaaaaaa']);
    expect(has(opened.fixture, '[data-testid="try-again"]')).toBe(false);
    expect(has(opened.fixture, '[data-testid="key-form"]')).toBe(true);
  });

  it('a list that cannot be read again after a revocation keeps the earlier list, and "Try again" reads it', async () => {
    const opened = await open(keeper, list([key({})]));
    clickOn(opened.fixture, '[data-testid="revoke"]');
    opened.fixture.detectChanges();
    clickOn(opened.fixture, '[data-testid="revoke-confirm"]');
    await settle(opened.fixture);
    opened.ctrl.expectOne('/auth/org/keys/aaaaaaaaaaaaaaaa').flush(null, status(204));
    await settle(opened.fixture);
    opened.ctrl.expectOne('/auth/org/keys').flush({ error: 'boom' }, status(500));
    await settle(opened.fixture);
    opened.fixture.detectChanges();
    expect(rows(opened)).toEqual(['aaaaaaaaaaaaaaaa']);
    expect(has(opened.fixture, '[data-testid="try-again"]')).toBe(true);
    expect(opened.root.querySelector<HTMLInputElement>('[data-testid="key-days"]')!.max).toBe('90');
    clickOn(opened.fixture, '[data-testid="try-again"]');
    await settle(opened.fixture);
    opened.ctrl.expectOne('/auth/org/keys').flush(list([key({ state: 'revoked', revoked_at: '2026-12-06T10:00:00Z' })]));
    await settle(opened.fixture);
    opened.fixture.detectChanges();
    expect(has(opened.fixture, '[data-testid="try-again"]')).toBe(false);
    expect(pageText(opened.fixture)).toContain('Revoked');
  });

  it('a person who cannot be read: its sentence and "Try again", which reads the person again', async () => {
    TestBed.configureTestingModule({
      providers: [provideRouter([{ path: 'keys', component: KeysPage }]), provideHttpClient(), provideHttpClientTesting()],
    });
    const ctrl = TestBed.inject(HttpTestingController);
    await holdToken(TestBed.inject(AuthService), ctrl, 'tok');
    const fixture = TestBed.createComponent(KeysPage);
    fixture.detectChanges();
    ctrl.expectOne('/auth/me').flush({ error: 'boom' }, status(500));
    await settle(fixture);
    fixture.detectChanges();
    expect(has(fixture, '[data-testid="keys-error"]')).toBe(true);
    clickOn(fixture, '[data-testid="try-again"]');
    await settle(fixture);
    ctrl.expectOne('/auth/me').flush(keeper);
    await settle(fixture);
    ctrl.expectOne('/auth/org/keys').flush(list());
    await settle(fixture);
    fixture.detectChanges();
    expect(has(fixture, '[data-testid="keys-error"]')).toBe(false);
    expect(has(fixture, '[data-testid="key-form"]')).toBe(true);
  });

  it('a row the screen cannot read is left out, and so is a maker without an id', async () => {
    const opened = await open(
      keeper,
      list([key({}), key({ id: 'bbbbbbbbbbbbbbbb', label: 7 }), key({ id: 'cccccccccccccccc', created_by: { email: 'x@example.test' } })]),
    );
    expect(rows(opened)).toEqual(['aaaaaaaaaaaaaaaa']);
  });

  it('the sentence that /provider-return hands to /keys is shown', async () => {
    TestBed.configureTestingModule({
      providers: [provideRouter([{ path: 'keys', component: KeysPage }]), provideHttpClient(), provideHttpClientTesting()],
    });
    const ctrl = TestBed.inject(HttpTestingController);
    await signedInAs(TestBed.inject(AuthService), ctrl, keeper);
    const harness = await RouterTestingHarness.create();
    await TestBed.inject(Router).navigateByUrl('/keys', { state: { notice: 'Sign-in was cancelled.' } });
    await settle(harness.fixture);
    ctrl.expectOne('/auth/org/keys').flush(list());
    await settle(harness.fixture);
    harness.fixture.detectChanges();
    expect(pageText(harness.fixture)).toContain('Sign-in was cancelled.');
    expect(has(harness.fixture, '[data-testid="keys-notice"]')).toBe(true);
  });
});
