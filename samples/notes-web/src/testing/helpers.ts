import { APP_BASE_HREF, BrowserPlatformLocation, PlatformLocation } from '@angular/common';
import { ComponentFixture } from '@angular/core/testing';
import { HttpTestingController } from '@angular/common/http/testing';
import { AuthService, Me } from '../app/auth/auth.service';

/** Lets pending promises and timers run, then draws the component again. */
export async function settle(fixture?: ComponentFixture<unknown>): Promise<void> {
  await new Promise<void>((resolve) => setTimeout(resolve));
  fixture?.detectChanges();
}

export const adminMe: Me = {
  sub: '11111111-1111-1111-1111-111111111111',
  email: 'admin@example.test',
  org_id: '22222222-2222-2222-2222-222222222222',
  org_name: 'Acme',
  org_kind: 'organization',
  roles: ['admin'],
  permissions: ['notes:read', 'notes:write'],
  has_password: true,
  linked_providers: [],
  confirmed_until: null,
};

/** A private account (spec 0010): its space is named "private", its role is "private". */
export const privateMe: Me = {
  sub: '33333333-3333-3333-3333-333333333333',
  email: 'ola@poczta.example',
  org_id: '44444444-4444-4444-4444-444444444444',
  org_name: 'private',
  org_kind: 'personal',
  roles: ['private'],
  permissions: ['notes:read', 'notes:write'],
  has_password: true,
  linked_providers: [],
  confirmed_until: null,
};

/** A private account made through Google (spec 0011): no password, Google signs it in. */
export const providerMe: Me = {
  ...privateMe,
  sub: '55555555-5555-5555-5555-555555555555',
  email: 'ola@gmail.example',
  has_password: false,
  linked_providers: ['google'],
};

export const viewerMe: Me = {
  ...adminMe,
  email: 'viewer@example.test',
  roles: ['viewer'],
  permissions: ['notes:read'],
};

/** The person with a confirmation window that ends at `until` (spec 0012: GET /auth/me says it; null means closed). */
export function withWindow(me: Me, until: Date | null): Me {
  return { ...me, confirmed_until: until === null ? null : until.toISOString().replace(/\.\d{3}Z$/, 'Z') };
}

/** Gives the service a token the way the app does: by a refresh that the test answers. */
export async function holdToken(auth: AuthService, ctrl: HttpTestingController, token: string): Promise<void> {
  const done = auth.refresh();
  ctrl.expectOne('/auth/refresh').flush({ access_token: token });
  await done;
}

/**
 * A sign-in, and the start of a session that is resumed, also ask GET /auth/orgs for the picker (spec 0015). A spec about something else
 * answers that call with no spaces before it checks that nothing else is open.
 */
export function answerOrgs(ctrl: HttpTestingController): void {
  for (const request of ctrl.match('/auth/orgs')) {
    request.flush({ orgs: [] });
  }
}

/**
 * Spec 0023: the notes screen asks GET /auth/account/agents to decide whether it shows the link to the agents screen. A spec about
 * something else answers that call (404 is the answer while the feature is off) before it checks that nothing else is open.
 */
export function answerAgents(ctrl: HttpTestingController, status = 404): void {
  for (const request of ctrl.match('/auth/account/agents')) {
    if (status === 200) {
      request.flush({ agents: [] });
    } else {
      request.flush({ error: 'not_found' }, { status, statusText: String(status) });
    }
  }
}

/** A signed-in person: a token and the answer of /auth/me. */
export async function signedInAs(
  auth: AuthService,
  ctrl: HttpTestingController,
  me: Me = adminMe,
  token = 'tok',
): Promise<void> {
  await holdToken(auth, ctrl, token);
  const loaded = auth.loadMe();
  ctrl.expectOne('/auth/me').flush(me);
  await loaded;
}

function root(fixture: ComponentFixture<unknown>): HTMLElement {
  return fixture.nativeElement as HTMLElement;
}

function find<T extends Element>(fixture: ComponentFixture<unknown>, selector: string): T {
  const element = root(fixture).querySelector<T>(selector);
  if (element === null) {
    throw new Error(`nothing matches ${selector} in: ${pageText(fixture)}`);
  }
  return element;
}

/** All the text on the page, white space collapsed. */
export function pageText(fixture: ComponentFixture<unknown>): string {
  return (root(fixture).textContent ?? '').replace(/\s+/g, ' ').trim();
}

/**
 * The text of a node with every piece of text apart from the next by one space, as a person sees separate lines and buttons: Angular drops
 * the white space between tags, so `textContent` would run "Sign up with Google" and "Sign up with Microsoft" together.
 */
export function spacedText(from: Node | ComponentFixture<unknown>): string {
  const node = from instanceof Node ? from : (from.nativeElement as Node);
  const pieces: string[] = [];
  const walker = document.createTreeWalker(node, NodeFilter.SHOW_TEXT);
  for (let text = walker.nextNode(); text !== null; text = walker.nextNode()) {
    pieces.push(text.textContent ?? '');
  }
  return pieces.join(' ').replace(/\s+/g, ' ').trim();
}

/** Types into an input or a text area the way a person does: the value, then the event the form listens for. */
export function typeInto(fixture: ComponentFixture<unknown>, selector: string, value: string): void {
  const field = find<HTMLInputElement | HTMLTextAreaElement>(fixture, selector);
  field.value = value;
  field.dispatchEvent(new Event('input'));
}

/**
 * Like typeInto, but the value arrives exactly as given. A browser (and jsdom) strips the white space around the value of an
 * input of type email, so a test of what the page does with spaces around an address must make the field a plain text field
 * first.
 */
export function typeRaw(fixture: ComponentFixture<unknown>, selector: string, value: string): void {
  const field = find<HTMLInputElement | HTMLTextAreaElement>(fixture, selector);
  if (field instanceof HTMLInputElement) {
    field.type = 'text';
  }
  field.value = value;
  field.dispatchEvent(new Event('input'));
}

export function submitForm(fixture: ComponentFixture<unknown>, selector = 'form'): void {
  find<HTMLFormElement>(fixture, selector).dispatchEvent(new Event('submit'));
}

export function clickOn(fixture: ComponentFixture<unknown>, selector: string): void {
  find<HTMLElement>(fixture, selector).click();
}

export function has(fixture: ComponentFixture<unknown>, selector: string): boolean {
  return root(fixture).querySelector(selector) !== null;
}

export function valueOf(fixture: ComponentFixture<unknown>, selector: string): string {
  return find<HTMLInputElement>(fixture, selector).value;
}

/**
 * The browser's own address bar for the router. TestBed gives the router a mock one by default, which would hide whether the
 * token of a mail link is really gone from `window.location`.
 */
export const realLocation = [
  { provide: PlatformLocation, useClass: BrowserPlatformLocation },
  { provide: APP_BASE_HREF, useValue: '/' },
];
