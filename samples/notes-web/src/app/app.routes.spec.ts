import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { adminMe, settle, signedInAs } from '../testing/helpers';
import { routes } from './app.routes';
import { AuthService } from './auth/auth.service';
import { AgentsPage } from './pages/agents';
import { ConnectAgentPage } from './pages/connect-agent';
import { LoginPage } from './pages/login';
import { NotesPage } from './pages/notes';
import { ProviderFinishPage } from './pages/provider-finish';
import { ProviderLinkPage } from './pages/provider-link';
import { ProviderReturnPage } from './pages/provider-return';

describe('routes', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideRouter(routes), provideHttpClient(), provideHttpClientTesting()] });
  });

  it.each(['/', '/notes', '/nowhere', '/notes/deeper/than/that'])(
    'an anonymous person who asks for %s lands on /login?returnUrl=%%2Fnotes',
    async (url) => {
      const harness = await RouterTestingHarness.create();
      await harness.navigateByUrl(url);
      expect(TestBed.inject(Router).url).toBe('/login?returnUrl=%2Fnotes');
      expect(harness.routeDebugElement?.componentInstance).toBeInstanceOf(LoginPage);
    },
  );

  it.each(['/', '/nowhere'])('a signed-in person who asks for %s lands on /notes', async (url) => {
    const ctrl = TestBed.inject(HttpTestingController);
    await signedInAs(TestBed.inject(AuthService), ctrl, adminMe);
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl(url);
    ctrl.expectOne('/api/notes').flush([]);
    await settle(harness.fixture);
    expect(TestBed.inject(Router).url).toBe('/notes');
    expect(harness.routeDebugElement?.componentInstance).toBeInstanceOf(NotesPage);
  });

  it.each([
    ['/nowhere?token=abc', '/notes'],
    ['/nowhere?a=1&token=abc&b=2', '/notes?a=1&b=2'],
    ['/?token=abc', '/notes'],
  ])('a signed-in person who asks for %s lands on %s: a mail token is not carried on', async (url, expected) => {
    const ctrl = TestBed.inject(HttpTestingController);
    await signedInAs(TestBed.inject(AuthService), ctrl, adminMe);
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl(url);
    ctrl.expectOne('/api/notes').flush([]);
    await settle(harness.fixture);
    expect(TestBed.inject(Router).url).toBe(expected);
  });

  it.each([
    ['/nowhere?token=abc', '/login?returnUrl=%2Fnotes'],
    ['/nowhere?a=1&token=abc', '/login?returnUrl=%2Fnotes%3Fa%3D1'],
    ['/notes?token=abc', '/login?returnUrl=%2Fnotes'],
    ['/?token=abc', '/login?returnUrl=%2Fnotes'],
  ])('an anonymous person who asks for %s lands on %s: no token in the address', async (url, expected) => {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl(url);
    expect(TestBed.inject(Router).url).toBe(expected);
  });

  it.each(['/login', '/forgot', '/reset', '/verify', '/invite', '/signup', '/complete-signup'])('%s needs no token', async (url) => {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl(url);
    expect(TestBed.inject(Router).url).toBe(url);
  });

  it.each(['/provider-return', '/provider-link', '/provider-finish'])(
    '%s needs no token, and without a fragment or a navigation state it opens /login (spec 0011)',
    async (url) => {
      const harness = await RouterTestingHarness.create();
      await harness.navigateByUrl(url);
      await settle(harness.fixture);
      await settle(harness.fixture);
      expect(TestBed.inject(Router).url).toBe('/login');
    },
  );

  it.each([
    ['provider-return', ProviderReturnPage, 'Signing in'],
    ['provider-link', ProviderLinkPage, 'Connect your account'],
    ['provider-finish', ProviderFinishPage, 'Finish creating your account'],
  ])('the route %s is open to anyone, shows its screen and has its title (spec 0011)', (path, page, title) => {
    const route = routes.find((candidate) => candidate.path === path);
    expect(route?.component).toBe(page);
    expect(route?.title).toBe(title);
    expect(route?.canActivate).toBeUndefined();
    expect(route?.redirectTo).toBeUndefined();
  });

  it('an anonymous person who follows a provider round trip to /provider-return#error=... sees the message, not /login', async () => {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/provider-return#error=cancelled&purpose=sign_in');
    await settle(harness.fixture);
    await settle(harness.fixture);
    expect(TestBed.inject(Router).url).toBe('/provider-return');
    expect(harness.routeDebugElement?.componentInstance).toBeInstanceOf(ProviderReturnPage);
    expect((harness.fixture.nativeElement as HTMLElement).textContent).toContain('Sign-in was cancelled.');
  });

  it('an anonymous person who asks for /team lands on /login?returnUrl=%2Fteam', async () => {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/team');
    expect(TestBed.inject(Router).url).toBe('/login?returnUrl=%2Fteam');
  });

  it('an anonymous person who asks for /keys lands on /login?returnUrl=%2Fkeys', async () => {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/keys');
    expect(TestBed.inject(Router).url).toBe('/login?returnUrl=%2Fkeys');
  });

  it('connect-agent has no guard', () => {
    const route = routes.find((candidate) => candidate.path === 'connect-agent');
    expect(route?.component).toBe(ConnectAgentPage);
    expect(route?.canActivate).toBeUndefined();
    expect(route?.redirectTo).toBeUndefined();
  });

  it('agents is guarded', async () => {
    const route = routes.find((candidate) => candidate.path === 'agents');
    expect(route?.component).toBe(AgentsPage);
    expect(route?.canActivate).toBeDefined();
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/agents');
    expect(TestBed.inject(Router).url).toBe('/login?returnUrl=%2Fagents');
  });
});
