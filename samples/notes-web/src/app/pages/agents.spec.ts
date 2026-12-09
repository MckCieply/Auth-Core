import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthService, Me } from '../auth/auth.service';
import { adminMe, clickOn, has, pageText, privateMe, settle, signedInAs } from '../../testing/helpers';
import { texts } from '../texts';
import { AgentsPage } from './agents';

const manager: Me = { ...adminMe, permissions: [...adminMe.permissions, 'members:manage'] };
const status = (code: number) => ({ status: code, statusText: String(code) });

const agent = (over: Record<string, unknown> = {}) => ({
  id: 'g1',
  client: { id: 'c1', name: 'Test agent', method: 'dynamic', verified_host: null },
  org_id: adminMe.org_id,
  org_name: 'Acme',
  resource: 'http://localhost:8088/mcp',
  permissions: ['notes:read'],
  created_at: '2026-12-06T10:00:00Z',
  last_used_at: null,
  expires_at: '2027-03-06T10:00:00Z',
  ...over,
});

async function open(me: Me = manager, mine: object[] = [agent()], company: object[] | null = []) {
  TestBed.configureTestingModule({
    providers: [provideRouter([{ path: 'agents', component: AgentsPage }]), provideHttpClient(), provideHttpClientTesting()],
  });
  const ctrl = TestBed.inject(HttpTestingController);
  await signedInAs(TestBed.inject(AuthService), ctrl, me);
  const fixture = TestBed.createComponent(AgentsPage);
  fixture.detectChanges();
  ctrl.expectOne('/auth/account/agents').flush({ agents: mine });
  if (company !== null) {
    ctrl.expectOne('/auth/org/agents').flush({ agents: company });
  }
  await settle(fixture);
  fixture.detectChanges();
  return { fixture, ctrl, root: fixture.nativeElement as HTMLElement };
}

describe('AgentsPage (spec 0023)', () => {
  afterEach(() => TestBed.resetTestingModule());

  it('lists the person\'s agents with the client, the company and the permissions', async () => {
    const opened = await open();
    const text = pageText(opened.fixture);

    expect(text).toContain('Test agent');
    expect(text).toContain(texts.agents.unverified);
    expect(text).toContain('Acme');
    expect(text).toContain('notes:read');
  });

  it('shows the company list with each member\'s address to a member who manages members', async () => {
    const opened = await open(manager, [], [agent({ id: 'g2', member: { user_id: 'u2', email: 'ola@example.test' } })]);

    expect(pageText(opened.fixture)).toContain(texts.agents.company);
    expect(pageText(opened.fixture)).toContain(texts.agents.member('ola@example.test'));
  });

  it('asks for no company list without members:manage, nor in a personal space', async () => {
    await open(adminMe, [], null);
    TestBed.resetTestingModule();
    const personal = await open({ ...privateMe, permissions: [...privateMe.permissions, 'members:manage'] }, [], null);

    personal.ctrl.verify();
  });

  it('disconnects after the inline confirmation and reads the list again', async () => {
    const opened = await open(adminMe, [agent()], null);

    clickOn(opened.fixture, '[data-testid="disconnect"]');
    opened.fixture.detectChanges();
    expect(pageText(opened.fixture)).toContain(texts.agents.disconnectConfirm);
    opened.ctrl.expectNone((r) => r.method === 'DELETE');
    clickOn(opened.fixture, '[data-testid="disconnect-confirm"]');
    opened.ctrl.expectOne((r) => r.url === '/auth/account/agents/g1' && r.method === 'DELETE').flush(null, status(204));
    await settle(opened.fixture);
    opened.ctrl.expectOne('/auth/account/agents').flush({ agents: [] });
    await settle(opened.fixture);
    opened.fixture.detectChanges();

    expect(pageText(opened.fixture)).toContain(texts.agents.none);
  });

  it('cancels the confirmation without a call', async () => {
    const opened = await open(adminMe, [agent()], null);

    clickOn(opened.fixture, '[data-testid="disconnect"]');
    opened.fixture.detectChanges();
    clickOn(opened.fixture, '[data-testid="disconnect-cancel"]');
    opened.fixture.detectChanges();

    expect(has(opened.fixture, '[data-testid="disconnect-confirmation"]')).toBe(false);
    opened.ctrl.verify();
  });

  it('reads the list again when the agent was already gone (404)', async () => {
    const opened = await open(manager, [], [agent({ id: 'g2', member: { user_id: 'u2', email: 'ola@example.test' } })]);

    clickOn(opened.fixture, '[data-testid="disconnect"]');
    opened.fixture.detectChanges();
    clickOn(opened.fixture, '[data-testid="disconnect-confirm"]');
    opened.ctrl.expectOne((r) => r.url === '/auth/org/agents/g2' && r.method === 'DELETE').flush({ error: 'not_found' }, status(404));
    await settle(opened.fixture);
    opened.ctrl.expectOne('/auth/account/agents').flush({ agents: [] });
    opened.ctrl.expectOne('/auth/org/agents').flush({ agents: [] });
    await settle(opened.fixture);
    opened.fixture.detectChanges();

    expect(pageText(opened.fixture)).not.toContain('ola@example.test');
  });

  it('says the list could not be read, and not that no agent is connected, when a read fails', async () => {
    TestBed.configureTestingModule({
      providers: [provideRouter([{ path: 'agents', component: AgentsPage }]), provideHttpClient(), provideHttpClientTesting()],
    });
    const ctrl = TestBed.inject(HttpTestingController);
    await signedInAs(TestBed.inject(AuthService), ctrl, manager);
    const fixture = TestBed.createComponent(AgentsPage);
    fixture.detectChanges();
    ctrl.expectOne('/auth/account/agents').flush({ error: 'boom' }, status(500));
    ctrl.expectOne('/auth/org/agents').flush({ agents: [] });
    await settle(fixture);
    fixture.detectChanges();

    expect(has(fixture, '[data-testid="agents-error"]')).toBe(true);
    // the company list was read and is empty: one "none"; the person's own list failed and says nothing of the kind
    expect(fixture.nativeElement.querySelectorAll('[data-testid="agents-none"]').length).toBe(1);
  });
});
