import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';
import { vi } from 'vitest';
import { AuthService, Me } from '../auth/auth.service';
import { authInterceptor } from '../auth/auth.interceptor';
import { adminMe, clickOn, has, pageText, settle, signedInAs, withWindow } from '../../testing/helpers';
import { texts } from '../texts';
import { ASSIGN_LOCATION, takeReauth } from './provider-buttons';
import { AUTH_ISSUER, ConnectAgentPage, takeAgentRequest } from './connect-agent';

const HANDLE = 'a'.repeat(43);
const ISSUER = 'http://localhost:8088/auth';
const REDIRECT = `${ISSUER}/oauth/authorize?client_id=c1&approval=t1`;
const status = (code: number) => ({ status: code, statusText: String(code) });
const open5: Me = withWindow(adminMe, new Date(Date.now() + 5 * 60 * 1000));
const PERSONAL = '44444444-4444-4444-4444-444444444444';

const view = (over: Record<string, unknown> = {}) => ({
  client: { id: 'c1', name: 'Test agent', method: 'dynamic', verified_host: null, redirect_host: '127.0.0.1', local: true },
  resource: 'http://localhost:8088/mcp',
  requested_permissions: ['notes:read', 'notes:write'],
  companies: [
    { org_id: PERSONAL, name: 'Personal', kind: 'personal', current: false, holds: ['notes:read'] },
    { org_id: adminMe.org_id, name: 'Acme', kind: 'organization', current: true, holds: ['notes:read', 'notes:write'] },
  ],
  expires_at: '2026-12-06T10:10:00Z',
  ...over,
});

async function open(query: Record<string, string>, me: Me | null = open5, answer: object | null = view()) {
  const assign = vi.fn();
  TestBed.configureTestingModule({
    providers: [
      provideRouter([]),
      provideHttpClient(withInterceptors([authInterceptor])),
      provideHttpClientTesting(),
      { provide: ActivatedRoute, useValue: { snapshot: { queryParamMap: convertToParamMap(query) } } },
      { provide: ASSIGN_LOCATION, useValue: assign },
      { provide: AUTH_ISSUER, useValue: ISSUER },
    ],
  });
  const ctrl = TestBed.inject(HttpTestingController);
  if (me !== null) {
    await signedInAs(TestBed.inject(AuthService), ctrl, me);
  }
  const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
  const fixture = TestBed.createComponent(ConnectAgentPage);
  fixture.detectChanges();
  if (answer !== null && me !== null && 'request' in query) {
    ctrl.expectOne(`/auth/oauth/requests/${HANDLE}`).flush(answer);
  }
  await settle(fixture);
  fixture.detectChanges();
  return { fixture, ctrl, assign, navigate, root: fixture.nativeElement as HTMLElement };
}

type Opened = Awaited<ReturnType<typeof open>>;

function checked(opened: Opened): string[] {
  return Array.from(opened.root.querySelectorAll<HTMLInputElement>('[data-testid="agent-permission"]'))
    .filter((box) => box.checked)
    .map((box) => box.value);
}

async function approveAnswer(opened: Opened, body: object, code = 200): Promise<{ body: unknown }> {
  const request = opened.ctrl.expectOne((r) => r.url === `/auth/oauth/requests/${HANDLE}/approve` && r.method === 'POST');
  const sent = { body: request.request.body };
  request.flush(body, status(code));
  await settle(opened.fixture);
  opened.fixture.detectChanges();
  return sent;
}

describe('ConnectAgentPage (spec 0023)', () => {
  afterEach(() => {
    sessionStorage.clear();
    TestBed.resetTestingModule();
  });

  it('shows the fixed text of an error code and calls nothing, without a person', async () => {
    const opened = await open({ error: 'invalid_redirect_uri' }, null);

    expect(pageText(opened.fixture)).toContain(texts.connectAgent.errors['invalid_redirect_uri']);
    opened.ctrl.verify();
  });

  it('with an error code and a request together it shows the sentence and reads nothing, signed in or not', async () => {
    const opened = await open({ error: 'invalid_client', request: HANDLE }, open5, null);

    expect(pageText(opened.fixture)).toContain(texts.connectAgent.errors['invalid_client']);
    opened.ctrl.verify();
  });

  it.each(['constructor', '__proto__', 'nonsense'])('shows the general text for the unknown code %s', async (code) => {
    const opened = await open({ error: code }, null);

    expect(pageText(opened.fixture)).toContain(texts.connectAgent.errors['unknown']);
  });

  it('sends a person who is not signed in to the sign-in page with the whole address', async () => {
    const opened = await open({ request: HANDLE }, null, null);

    expect(opened.navigate).toHaveBeenCalledWith(['/login'], { queryParams: { returnUrl: `/connect-agent?request=${HANDLE}` } });
    opened.ctrl.verify();
  });

  it('shows the client, the unverified mark, the redirect host, the local warning and the server', async () => {
    const opened = await open({ request: HANDLE });
    const text = pageText(opened.fixture);

    expect(text).toContain('Test agent');
    expect(text).toContain(texts.connectAgent.unverified);
    expect(text).toContain(texts.connectAgent.answersTo('127.0.0.1'));
    expect(text).toContain(texts.connectAgent.local);
    expect(text).toContain(texts.connectAgent.server('http://localhost:8088/mcp'));
  });

  it('shows a verified host instead of the unverified mark', async () => {
    const client = { id: 'https://agent.example/c.json', name: 'Doc agent', method: 'metadata_document', verified_host: 'agent.example', redirect_host: 'agent.example', local: false };
    const opened = await open({ request: HANDLE }, open5, view({ client }));

    expect(pageText(opened.fixture)).toContain(texts.connectAgent.verifiedAt('agent.example'));
    expect(pageText(opened.fixture)).not.toContain(texts.connectAgent.unverified);
    expect(pageText(opened.fixture)).not.toContain(texts.connectAgent.local);
  });

  it('puts the current company first and checks the held permissions, disabling the others', async () => {
    const opened = await open({ request: HANDLE });
    const companies = Array.from(opened.root.querySelectorAll<HTMLInputElement>('[data-testid="agent-company"]'));

    expect(companies.map((radio) => radio.value)).toEqual([adminMe.org_id, PERSONAL]);
    expect(companies[0].checked).toBe(true);
    expect(checked(opened)).toEqual(['notes:read', 'notes:write']);
    clickOn(opened.fixture, `[data-testid="agent-company"][value="${PERSONAL}"]`);
    opened.fixture.detectChanges();
    const write = opened.root.querySelector<HTMLInputElement>('[data-testid="agent-permission"][value="notes:write"]')!;
    expect(write.disabled).toBe(true);
    expect(checked(opened)).toEqual(['notes:read']);
    expect(pageText(opened.fixture)).toContain(texts.connectAgent.notHeld);
  });

  it('approves the chosen company and permissions and loads redirect_to', async () => {
    const opened = await open({ request: HANDLE });
    clickOn(opened.fixture, '[data-testid="agent-permission"][value="notes:write"]');
    opened.fixture.detectChanges();

    clickOn(opened.fixture, '[data-testid="agent-approve"]');
    const sent = await approveAnswer(opened, { redirect_to: REDIRECT });

    expect(sent.body).toEqual({ org_id: adminMe.org_id, permissions: ['notes:read'] });
    expect(opened.assign).toHaveBeenCalledWith(REDIRECT);
  });

  it.each([
    'https://evil.example/auth/oauth/authorize?x=1',
    'http://localhost:8088/auth/oauth/authorizex?x=1',
    'http://localhost:8088/auth/oauth/authorize',
    '//evil.example/auth/oauth/authorize?x=1',
  ])('never loads a redirect_to outside the issuer: %s', async (target) => {
    const opened = await open({ request: HANDLE });

    clickOn(opened.fixture, '[data-testid="agent-approve"]');
    await approveAnswer(opened, { redirect_to: target });

    expect(opened.assign).not.toHaveBeenCalled();
    expect(pageText(opened.fixture)).toContain(texts.common.somethingWrong);
  });

  it('opens the dialog on confirmation_required, keeps the handle, and approves again after the password', async () => {
    const opened = await open({ request: HANDLE }, adminMe);

    clickOn(opened.fixture, '[data-testid="agent-approve"]');
    await approveAnswer(opened, { error: 'confirmation_required' }, 403);
    opened.ctrl.match('/auth/options').forEach((r) => r.flush({ providers: [], orgCreation: false }));
    await settle(opened.fixture);

    expect(has(opened.fixture, '[data-testid="confirm-dialog"]')).toBe(true);
    expect(sessionStorage.getItem('notes-web.agent-request')).toMatch(new RegExp(`^${HANDLE}:\\d+$`));
    const page = opened.fixture.componentInstance as unknown as { confirmed(): Promise<void> };
    const again = page.confirmed();
    await settle(opened.fixture);
    await approveAnswer(opened, { redirect_to: REDIRECT });
    await again;
    expect(opened.assign).toHaveBeenCalledWith(REDIRECT);
    expect(takeAgentRequest()).toBeNull();
  });

  it('sends nothing when no permission is chosen', async () => {
    const opened = await open({ request: HANDLE });
    for (const box of Array.from(opened.root.querySelectorAll<HTMLInputElement>('[data-testid="agent-permission"]:checked'))) {
      box.click();
    }
    opened.fixture.detectChanges();

    clickOn(opened.fixture, '[data-testid="agent-approve"]');
    await settle(opened.fixture);

    expect(pageText(opened.fixture)).toContain(texts.connectAgent.chooseOne);
    opened.ctrl.expectNone(`/auth/oauth/requests/${HANDLE}/approve`);
  });

  it.each([
    [403, 'no_membership', texts.connectAgent.noMembership],
    [403, 'permission_not_held', texts.connectAgent.permissionNotHeld],
    [400, 'invalid_permissions', texts.connectAgent.chooseOne],
  ])('answers %i %s with its sentence and reads the request again', async (code, error, sentence) => {
    const opened = await open({ request: HANDLE });

    clickOn(opened.fixture, '[data-testid="agent-approve"]');
    await approveAnswer(opened, { error }, code);
    opened.ctrl.match(`/auth/oauth/requests/${HANDLE}`).forEach((r) => r.flush(view()));
    await settle(opened.fixture);
    opened.fixture.detectChanges();

    expect(pageText(opened.fixture)).toContain(sentence);
    expect(opened.assign).not.toHaveBeenCalled();
  });

  it.each([
    [404, 'not_found'],
    [403, 'request_not_yours'],
  ])('shows the expired text for %i %s on the first read', async (code, error) => {
    const opened = await open({ request: HANDLE }, open5, null);
    opened.ctrl.expectOne(`/auth/oauth/requests/${HANDLE}`).flush({ error }, status(code));
    await settle(opened.fixture);
    opened.fixture.detectChanges();

    expect(pageText(opened.fixture)).toContain(texts.connectAgent.expired);
    expect(has(opened.fixture, '[data-testid="agent-approve"]')).toBe(false);
  });

  it('shows the expired text for a handle of the wrong shape and calls nothing', async () => {
    const opened = await open({ request: 'short' }, open5, null);

    expect(pageText(opened.fixture)).toContain(texts.connectAgent.expired);
    opened.ctrl.verify();
  });

  it('denies without a window and loads redirect_to', async () => {
    const opened = await open({ request: HANDLE }, adminMe);

    clickOn(opened.fixture, '[data-testid="agent-deny"]');
    const request = opened.ctrl.expectOne((r) => r.url === `/auth/oauth/requests/${HANDLE}/deny` && r.method === 'POST');
    request.flush({ redirect_to: REDIRECT });
    await settle(opened.fixture);

    expect(opened.assign).toHaveBeenCalledWith(REDIRECT);
  });

  it('arms the provider confirmation for this screen', async () => {
    const opened = await open({ request: HANDLE }, { ...adminMe, has_password: false, linked_providers: ['google'] });

    clickOn(opened.fixture, '[data-testid="agent-approve"]');
    await approveAnswer(opened, { error: 'confirmation_required' }, 403);
    opened.ctrl.match('/auth/options').forEach((r) => r.flush({ providers: ['google'], orgCreation: false }));
    await settle(opened.fixture);
    opened.fixture.detectChanges();
    clickOn(opened.fixture, '[data-testid="provider-google"]');

    expect(takeReauth()).toBe('confirm_agent');
  });
});
