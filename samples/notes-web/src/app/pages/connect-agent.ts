import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, InjectionToken, OnInit, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, Router } from '@angular/router';
import { Observable, firstValueFrom } from 'rxjs';
import { AccountApi, ProviderName } from '../account-api';
import { AuthService, errorCode, isRecord } from '../auth/auth.service';
import { texts } from '../texts';
import { ConfirmDialog } from './confirm-dialog';
import { ASSIGN_LOCATION } from './provider-buttons';

/** Auth-Core's issuer: `redirect_to` is loaded only when it starts with `<issuer>/oauth/authorize?` (spec 0023). */
export const AUTH_ISSUER = new InjectionToken<string>('AUTH_ISSUER', { providedIn: 'root', factory: () => 'http://localhost:8088/auth' });

const HANDLE = /^[A-Za-z0-9_-]{43}$/;
const AGENT_REQUEST_KEY = 'notes-web.agent-request';
const AGENT_REQUEST = /^([A-Za-z0-9_-]{43}):(\d{1,15})$/;
const AGENT_REQUEST_LIFETIME_MS = 10 * 60 * 1000;

/** Plan 0023, M16: the request a provider confirmation comes back to. The handle and the time only, for 10 minutes, once. */
export function rememberAgentRequest(handle: string): void {
  try {
    sessionStorage.setItem(AGENT_REQUEST_KEY, `${handle}:${Date.now()}`);
  } catch {
    // the confirmation then ends at the notes; the agent starts again
  }
}

export function takeAgentRequest(): string | null {
  try {
    const value = sessionStorage.getItem(AGENT_REQUEST_KEY);
    sessionStorage.removeItem(AGENT_REQUEST_KEY);
    const match = value === null ? null : AGENT_REQUEST.exec(value);
    if (match === null) {
      return null;
    }
    const age = Date.now() - Number(match[2]);
    return age >= 0 && age <= AGENT_REQUEST_LIFETIME_MS ? match[1] : null;
  } catch {
    return null;
  }
}

interface ConsentCompany {
  org_id: string;
  name: string;
  kind: 'organization' | 'personal';
  current: boolean;
  holds: string[];
}

interface ConsentView {
  client: { id: string; name: string; method: string; verified_host: string | null; redirect_host: string; local: boolean };
  resource: string;
  requested_permissions: string[];
  companies: ConsentCompany[];
}

const strings = (value: unknown): value is string[] => Array.isArray(value) && value.every((item) => typeof item === 'string');

function viewOf(body: unknown): ConsentView | null {
  if (!isRecord(body) || !isRecord(body['client']) || typeof body['resource'] !== 'string' || !strings(body['requested_permissions'])) {
    return null;
  }
  const client = body['client'];
  if (
    typeof client['id'] !== 'string' || typeof client['name'] !== 'string' || typeof client['method'] !== 'string' ||
    !(client['verified_host'] === null || typeof client['verified_host'] === 'string') ||
    typeof client['redirect_host'] !== 'string' || typeof client['local'] !== 'boolean' || !Array.isArray(body['companies'])
  ) {
    return null;
  }
  const companies = body['companies'].filter(
    (c): c is ConsentCompany =>
      isRecord(c) && typeof c['org_id'] === 'string' && typeof c['name'] === 'string' &&
      (c['kind'] === 'organization' || c['kind'] === 'personal') && typeof c['current'] === 'boolean' && strings(c['holds']),
  );
  // The current company first; the server's order for the rest.
  const ordered = [...companies.filter((c) => c.current), ...companies.filter((c) => !c.current)];
  return {
    client: {
      id: client['id'], name: client['name'], method: client['method'], verified_host: client['verified_host'] as string | null,
      redirect_host: client['redirect_host'], local: client['local'],
    },
    resource: body['resource'],
    requested_permissions: body['requested_permissions'],
    companies: ordered,
  };
}

/**
 * Spec 0023: the consent screen of an agent. With `?error=` a fixed sentence and nothing else; with `?request=` the request, a company, its
 * permissions, "Approve" behind the confirmation window of spec 0012, and "Deny". The handle is never logged, stored only for a provider
 * confirmation (M16), and sent only to Auth-Core's approval API.
 */
@Component({
  selector: 'app-connect-agent',
  imports: [ConfirmDialog],
  template: `
    <main>
      <h1 tabindex="-1" data-testid="connect-agent-title">{{ t.title }}</h1>
      @if (notice(); as text) {
        <p class="status" role="status" data-testid="agent-notice">{{ text }}</p>
      }
      @if (fixedError(); as text) {
        <p class="error" role="alert" data-testid="agent-error-code">{{ text }}</p>
      } @else if (expired()) {
        <p class="error" role="alert" data-testid="agent-expired">{{ t.expired }}</p>
      } @else if (request(); as found) {
        <p data-testid="agent-client">{{ t.asks(found.client.name) }}</p>
        @if (found.client.verified_host; as host) {
          <p data-testid="agent-verified">{{ t.verifiedAt(host) }}</p>
        } @else {
          <p data-testid="agent-unverified"><strong>{{ t.unverified }}</strong> {{ t.answersTo(found.client.redirect_host) }}</p>
        }
        @if (found.client.local) {
          <p class="error" role="alert" data-testid="agent-local">{{ t.local }}</p>
        }
        <p data-testid="agent-resource">{{ t.server(found.resource) }}</p>
        <fieldset>
          <legend>{{ t.company }}</legend>
          @for (company of found.companies; track company.org_id) {
            <label>
              <input type="radio" name="agent-company" data-testid="agent-company" [value]="company.org_id"
                [checked]="company.org_id === companyId()" (change)="choose(company)" />
              {{ company.kind === 'personal' ? t.personal : company.name }}
            </label>
          }
        </fieldset>
        <fieldset>
          <legend>{{ t.permissions }}</legend>
          @for (permission of found.requested_permissions; track permission) {
            <label>
              <input type="checkbox" data-testid="agent-permission" [value]="permission" [disabled]="!held().includes(permission)"
                [checked]="chosen().includes(permission)" (change)="toggle(permission)" />
              {{ permission }}
              @if (!held().includes(permission)) {
                <span>{{ t.notHeld }}</span>
              }
            </label>
          }
        </fieldset>
        @if (error(); as text) {
          <p class="error" role="alert" data-testid="agent-error">{{ text }}</p>
        }
        <button type="button" data-testid="agent-approve" [disabled]="busy()" (click)="approve()">{{ t.approve }}</button>
        <button type="button" data-testid="agent-deny" [disabled]="busy()" (click)="deny()">{{ t.deny }}</button>
      } @else if (failed()) {
        <p class="error" role="alert">{{ common.somethingWrong }}</p>
      } @else {
        <p class="status" role="status">{{ t.loading }}</p>
      }
      @if (dialog()) {
        <app-confirm-dialog [providers]="providers()" target="confirm_agent" (confirmed)="confirmed()" (cancelled)="dialog.set(false)" (sendLink)="sendLink()" />
      }
    </main>
  `,
})
export class ConnectAgentPage implements OnInit {
  protected readonly t = texts.connectAgent;
  protected readonly common = texts.common;
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly account = inject(AccountApi);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly assign = inject(ASSIGN_LOCATION);
  private readonly issuer = inject(AUTH_ISSUER);
  private handle = '';

  protected readonly fixedError = signal<string | null>(null);
  protected readonly expired = signal(false);
  protected readonly failed = signal(false);
  protected readonly request = signal<ConsentView | null>(null);
  protected readonly companyId = signal<string | null>(null);
  protected readonly chosen = signal<string[]>([]);
  protected readonly held = computed(() => this.request()?.companies.find((c) => c.org_id === this.companyId())?.holds ?? []);
  protected readonly error = signal<string | null>(null);
  protected readonly notice = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly dialog = signal(false);
  protected readonly providers = signal<ProviderName[]>([]);

  ngOnInit(): Promise<void> {
    const notice: unknown = this.router.currentNavigation()?.extras.state?.['notice'];
    this.notice.set(typeof notice === 'string' ? notice : null);
    const query = this.route.snapshot.queryParamMap;
    const code = query.get('error');
    if (code !== null) {
      // An own member only: the query is the visitor's text.
      this.fixedError.set(Object.hasOwn(this.t.errors, code) ? this.t.errors[code] : this.t.errors['unknown']);
      return Promise.resolve();
    }
    const handle = query.get('request') ?? '';
    if (!HANDLE.test(handle)) {
      this.expired.set(true);
      return Promise.resolve();
    }
    this.handle = handle;
    if (this.auth.token() === null) {
      // As authGuard does: the sign-in comes back to this whole address.
      void this.router.navigate(['/login'], { queryParams: { returnUrl: `/connect-agent?request=${handle}` } });
      return Promise.resolve();
    }
    return this.load();
  }

  protected choose(company: ConsentCompany): void {
    this.companyId.set(company.org_id);
    this.chosen.set(this.request()?.requested_permissions.filter((p) => company.holds.includes(p)) ?? []);
  }

  protected toggle(permission: string): void {
    this.chosen.update((list) => (list.includes(permission) ? list.filter((p) => p !== permission) : [...list, permission]));
  }

  protected async approve(): Promise<void> {
    if (this.busy()) {
      return;
    }
    this.error.set(null);
    if (this.chosen().length === 0) {
      this.error.set(this.t.chooseOne);
      return;
    }
    this.busy.set(true);
    try {
      const body = { org_id: this.companyId(), permissions: this.chosen() };
      await this.follow(this.http.post<unknown>(`/auth/oauth/requests/${this.handle}/approve`, body));
    } finally {
      this.busy.set(false);
    }
  }

  protected async deny(): Promise<void> {
    if (this.busy()) {
      return;
    }
    this.busy.set(true);
    try {
      await this.follow(this.http.post<unknown>(`/auth/oauth/requests/${this.handle}/deny`, null));
    } finally {
      this.busy.set(false);
    }
  }

  /** The dialog's password confirmation worked: approve is sent again at once, with the same choice. */
  protected async confirmed(): Promise<void> {
    this.dialog.set(false);
    takeAgentRequest(); // the password path does not leave the page: the kept handle is not needed
    await this.approve();
  }

  protected async sendLink(): Promise<void> {
    const person = this.auth.me();
    if (person !== null) {
      await this.account.forgotPassword(person.email);
    }
  }

  private async follow(call: Observable<unknown>): Promise<void> {
    try {
      const answer: unknown = await firstValueFrom(call);
      const target = isRecord(answer) ? answer['redirect_to'] : undefined;
      if (typeof target !== 'string' || !target.startsWith(`${this.issuer}/oauth/authorize?`)) {
        this.error.set(this.common.somethingWrong);
        return;
      }
      this.assign(target);
    } catch (error) {
      await this.refused(error instanceof HttpErrorResponse ? errorCode(error) : undefined);
    }
  }

  private async refused(code: string | undefined): Promise<void> {
    switch (code) {
      case 'confirmation_required':
        rememberAgentRequest(this.handle);
        this.dialog.set(true);
        void this.account.options().then((options) => this.providers.set(options.providers));
        return;
      case 'not_found':
      case 'request_not_yours':
        this.expired.set(true);
        return;
      case 'no_membership':
        this.error.set(this.t.noMembership);
        await this.load(false);
        return;
      case 'permission_not_held':
        this.error.set(this.t.permissionNotHeld);
        await this.load(false);
        return;
      case 'invalid_permissions':
        this.error.set(this.t.chooseOne);
        await this.load(false);
        return;
      case 'session_required':
      case 'too_many_requests':
        return; // the interceptor signs the person out, or shows the bar
      default:
        this.error.set(this.common.somethingWrong);
    }
  }

  private async load(fresh = true): Promise<void> {
    try {
      const found = viewOf(await firstValueFrom(this.http.get<unknown>(`/auth/oauth/requests/${this.handle}`)));
      if (found === null) {
        this.failed.set(true);
        return;
      }
      this.request.set(found);
      const keep = fresh ? null : found.companies.find((c) => c.org_id === this.companyId());
      const company = keep ?? found.companies[0];
      if (company !== undefined) {
        this.choose(company);
      }
    } catch (error) {
      const code = error instanceof HttpErrorResponse ? errorCode(error) : undefined;
      if (code === 'not_found' || code === 'request_not_yours') {
        this.expired.set(true);
      } else if (code !== 'session_required') {
        this.failed.set(true);
      }
    }
  }
}
