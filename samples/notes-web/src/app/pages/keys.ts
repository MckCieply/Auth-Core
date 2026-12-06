import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { AccountApi, ProviderName } from '../account-api';
import { AuthService, errorCode, isRecord } from '../auth/auth.service';
import { texts } from '../texts';
import { ConfirmDialog } from './confirm-dialog';

/** The five built-in permissions (spec 0005, spec 0021): a key never carries one, so the form does not offer them. */
const BUILT_IN: readonly string[] = ['keys:manage', 'members:manage', 'org:delete', 'org:manage', 'roles:manage'];

interface KeyItem {
  id: string;
  label: string;
  permissions: string[];
  state: 'active' | 'expired' | 'revoked';
  created_at: string;
  expires_at: string;
  created_via: 'cli' | 'api';
  created_by: { user_id: string; email: string } | null;
}

interface KeyList {
  keys: KeyItem[];
  max_lifetime_days: number;
  active_limit: number;
}

function isKeyItem(value: unknown): value is KeyItem {
  return (
    isRecord(value) &&
    typeof value['id'] === 'string' &&
    typeof value['label'] === 'string' &&
    Array.isArray(value['permissions']) &&
    (value['state'] === 'active' || value['state'] === 'expired' || value['state'] === 'revoked') &&
    typeof value['created_at'] === 'string' &&
    typeof value['expires_at'] === 'string' &&
    (value['created_via'] === 'cli' || value['created_via'] === 'api') &&
    (value['created_by'] === null || (isRecord(value['created_by']) && typeof value['created_by']['user_id'] === 'string' && typeof value['created_by']['email'] === 'string'))
  );
}

function keyListOf(body: unknown): KeyList | null {
  if (!isRecord(body) || !Array.isArray(body['keys']) || typeof body['max_lifetime_days'] !== 'number' || typeof body['active_limit'] !== 'number') {
    return null;
  }
  const keys = body['keys'].filter(isKeyItem);
  // Active keys first; within each group the server's order (newest first) is kept.
  const ordered = [...keys.filter((k) => k.state === 'active'), ...keys.filter((k) => k.state !== 'active')];
  return { keys: ordered, max_lifetime_days: body['max_lifetime_days'], active_limit: body['active_limit'] };
}

/** What the navigation state from /provider-return carries for this screen (spec 0021): a sentence, nothing else. */
function noticeOf(router: Router): string | null {
  const notice: unknown = router.currentNavigation()?.extras.state?.['notice'];
  return typeof notice === 'string' ? notice : null;
}

/**
 * Spec 0021: the company's API keys, for a company member who holds keys:manage. The list with "Revoke" behind an inline confirmation;
 * "Create a key" behind the confirmation window of spec 0012 (Decision 16). The new key lives in this component's memory only: never in
 * storage, a cookie, the URL, the navigation state or the history entry. "Done", leaving the screen or a reload drops it.
 */
@Component({
  selector: 'app-keys',
  imports: [ReactiveFormsModule, RouterLink, ConfirmDialog],
  template: `
    <main class="wide">
      <h1 tabindex="-1" data-testid="keys-title">{{ t.title }}</h1>
      @if (notice(); as text) {
        <p class="status" role="status" data-testid="keys-notice">{{ text }}</p>
      }
      @if (!ready()) {
        <p class="status" role="status" data-testid="keys-loading">{{ t.loading }}</p>
      } @else if (me() === null) {
        <p class="error" role="alert" data-testid="keys-error">{{ somethingWrong }}</p>
        <button type="button" data-testid="try-again" (click)="start()">{{ common.tryAgain }}</button>
      } @else if (!canManage()) {
        <p class="error" role="alert" data-testid="keys-forbidden">{{ t.notAllowed }}</p>
      } @else {
        @if (created(); as fresh) {
          <section data-testid="key-panel">
            <p class="status" role="status">{{ t.copyNow }}</p>
            <label for="new-key">{{ t.newKey }}</label>
            <input id="new-key" type="text" readonly data-testid="new-key" [value]="fresh.key" autocomplete="off" spellcheck="false" />
            <button type="button" data-testid="key-copy" (click)="copy(fresh.key)">{{ t.copy }}</button>
            @if (copied()) {
              <span class="status" role="status">{{ t.copied }}</span>
            }
            @if (copyFailed()) {
              <span class="error" role="alert" data-testid="key-copy-failed">{{ t.copyFailed }}</span>
            }
            <button type="button" data-testid="key-done" (click)="done()">{{ t.done }}</button>
          </section>
        }
        @if (loadFailed()) {
          <p class="error" role="alert">{{ somethingWrong }}</p>
          <button type="button" data-testid="try-again" (click)="load()">{{ common.tryAgain }}</button>
        }
        @if (error(); as text) {
          <p class="error" role="alert" data-testid="key-error">{{ text }}</p>
        }
        <ul class="plain" data-testid="keys">
          @for (key of keys(); track key.id) {
            <li data-testid="key" [attr.data-id]="key.id">
              <strong data-testid="key-label">{{ key.label }}</strong>
              <code data-testid="key-id">{{ key.id }}</code>
              <span data-testid="key-permissions">{{ key.permissions.join(', ') }}</span>
              <span data-testid="key-state">{{ stateOf(key) }}</span>
              <span>{{ t.expires(key.expires_at.slice(0, 10)) }}</span>
              <span>{{ t.created(key.created_at.slice(0, 10)) }}</span>
              <span data-testid="key-maker">{{ t.madeBy(makerOf(key)) }}</span>
              @if (key.state === 'active') {
                @if (confirming() === key.id) {
                  <span class="error" role="alert" data-testid="revoke-confirmation">{{ t.revokeConfirm }}</span>
                  <button type="button" data-testid="revoke-confirm" [attr.aria-label]="t.revoke + ' ' + key.label" [disabled]="revoking()" (click)="revoke(key)">
                    {{ t.revoke }}
                  </button>
                  <button type="button" data-testid="revoke-cancel" [disabled]="revoking()" (click)="confirming.set(null)">{{ common.cancel }}</button>
                } @else {
                  <button type="button" data-testid="revoke" [attr.data-id]="key.id" [attr.aria-label]="t.revoke + ' ' + key.label" (click)="ask(key)">
                    {{ t.revoke }}
                  </button>
                }
              }
            </li>
          }
        </ul>
        <!-- no form while the list is unknown, or while the new key is on show: a second creation would drop it -->
        @if (list() !== null && !created() && !full()) {
          <h2>{{ t.createTitle }}</h2>
        }
        @if (list() !== null && !created() && full()) {
          <p class="error" role="alert" data-testid="key-limit">{{ t.limitReached }}</p>
        } @else if (list() !== null && !created()) {
          <form [formGroup]="form" (ngSubmit)="create()" novalidate data-testid="key-form">
            <p>{{ t.onlyYours }}</p>
            <label for="key-label">{{ t.label }}</label>
            <input id="key-label" type="text" formControlName="label" maxlength="100" data-testid="key-label-input" autocomplete="off" />
            <fieldset>
              <legend>{{ t.permissions }}</legend>
              @for (permission of offered(); track permission) {
                <label>
                  <input type="checkbox" data-testid="key-permission" [value]="permission" [checked]="chosen().includes(permission)" (change)="toggle(permission)" />
                  {{ permission }}
                </label>
              }
            </fieldset>
            <label for="key-days">{{ t.days }}</label>
            <input id="key-days" type="number" min="1" [attr.max]="maxDays()" step="1" formControlName="days" data-testid="key-days" />
            <button type="submit" data-testid="key-create" [disabled]="creating()">{{ t.create }}</button>
          </form>
        }
      }
      @if (dialog()) {
        <app-confirm-dialog [providers]="providers()" target="confirm_keys" (confirmed)="confirmed()" (cancelled)="dialog.set(false)" (sendLink)="sendLink()" />
        @if (linkSent()) {
          <p class="status" role="status" data-testid="link-sent">{{ texts.settings.linkSent }}</p>
        }
      }
      <p><a routerLink="/notes">{{ t.back }}</a></p>
    </main>
  `,
})
export class KeysPage implements OnInit {
  protected readonly texts = texts;
  protected readonly t = texts.keys;
  protected readonly common = texts.common;
  protected readonly somethingWrong = texts.common.somethingWrong;
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly account = inject(AccountApi);
  private readonly router = inject(Router);

  protected readonly me = this.auth.me;
  protected readonly canManage = computed(
    () => this.me()?.org_kind === 'organization' && (this.me()?.permissions.includes('keys:manage') ?? false),
  );
  /** The product permissions the member holds: what a key of theirs may carry. */
  protected readonly offered = computed(() => (this.me()?.permissions ?? []).filter((p) => !BUILT_IN.includes(p)).sort());
  protected readonly list = signal<KeyList | null>(null);
  protected readonly keys = computed(() => this.list()?.keys ?? []);
  protected readonly maxDays = computed(() => this.list()?.max_lifetime_days ?? 1);
  protected readonly full = computed(() => {
    const list = this.list();
    return list !== null && list.keys.filter((k) => k.state === 'active').length >= list.active_limit;
  });
  protected readonly ready = signal(false);
  protected readonly loadFailed = signal(false);
  protected readonly notice = signal<string | null>(noticeOf(this.router));
  protected readonly confirming = signal<string | null>(null);
  protected readonly revoking = signal(false);
  protected readonly creating = signal(false);
  protected readonly chosen = signal<string[]>([]);
  protected readonly error = signal<string | null>(null);
  /** The answer of the creation: the whole key, this once, in memory only. */
  protected readonly created = signal<{ id: string; key: string } | null>(null);
  protected readonly copied = signal(false);
  protected readonly copyFailed = signal(false);
  protected readonly dialog = signal(false);
  protected readonly providers = signal<ProviderName[]>([]);
  protected readonly linkSent = signal(false);
  protected readonly form = inject(NonNullableFormBuilder).group({ label: [''], days: [30 as number | null] });

  ngOnInit(): Promise<void> {
    return this.start();
  }

  protected async start(): Promise<void> {
    this.ready.set(false);
    if (this.me() === null) {
      await this.auth.loadMe();
    }
    if (this.canManage()) {
      await this.load();
    }
    this.ready.set(true);
  }

  protected stateOf(key: KeyItem): string {
    return key.state === 'active' ? this.t.active : key.state === 'expired' ? this.t.expired : this.t.revoked;
  }

  protected makerOf(key: KeyItem): string {
    if (key.created_via === 'cli') {
      return this.t.operator;
    }
    if (key.created_by === null) {
      return this.t.formerMember;
    }
    return key.created_by.user_id === this.me()?.sub ? this.t.you : key.created_by.email;
  }

  protected toggle(permission: string): void {
    this.chosen.update((list) => (list.includes(permission) ? list.filter((p) => p !== permission) : [...list, permission]));
  }

  protected ask(key: KeyItem): void {
    this.error.set(null);
    this.confirming.set(key.id);
  }

  protected async revoke(key: KeyItem): Promise<void> {
    if (this.revoking()) {
      return;
    }
    this.revoking.set(true);
    this.error.set(null);
    try {
      await firstValueFrom(this.http.delete(`/auth/org/keys/${encodeURIComponent(key.id)}`));
      await this.load();
    } catch (error) {
      const code = error instanceof HttpErrorResponse ? errorCode(error) : undefined;
      if (code === 'not_found') {
        await this.load(); // revoked meanwhile, or no longer listed: the list shows how it is now
      } else {
        await this.refused(code);
      }
    } finally {
      this.confirming.set(null);
      this.revoking.set(false);
    }
  }

  /** "Create": the window of this device's session is read first (Decision 16); a closed one opens the dialog. */
  protected async create(): Promise<void> {
    if (this.creating()) {
      return;
    }
    this.error.set(null);
    this.notice.set(null);
    const days = this.form.controls.days.value;
    if (typeof days !== 'number' || !Number.isInteger(days)) {
      this.error.set(this.t.invalidLifetime(this.maxDays()));
      return;
    }
    this.creating.set(true);
    try {
      await this.auth.loadMe();
      if (!this.canManage()) {
        return;
      }
      if (!this.windowOpen()) {
        this.openDialog();
        return;
      }
      await this.send(days);
    } finally {
      this.creating.set(false);
    }
  }

  /** The dialog's password confirmation worked: the creation goes on at once. */
  protected async confirmed(): Promise<void> {
    this.dialog.set(false);
    const days = this.form.controls.days.value;
    if (typeof days !== 'number' || this.creating()) {
      return;
    }
    this.creating.set(true);
    try {
      await this.send(days);
    } finally {
      this.creating.set(false);
    }
  }

  protected async sendLink(): Promise<void> {
    const person = this.me();
    if (person === null) {
      return;
    }
    const outcome = await this.account.forgotPassword(person.email);
    this.linkSent.set(outcome.ok);
  }

  protected async copy(key: string): Promise<void> {
    try {
      await navigator.clipboard.writeText(key);
      this.copyFailed.set(false);
      this.copied.set(true);
    } catch {
      // the field is selectable: the sentence tells the person to copy it by hand
      this.copied.set(false);
      this.copyFailed.set(true);
    }
  }

  protected async done(): Promise<void> {
    this.created.set(null);
    this.copied.set(false);
    this.copyFailed.set(false);
    await this.load();
  }

  private windowOpen(): boolean {
    const until = this.me()?.confirmed_until;
    return typeof until === 'string' && Date.parse(until) > Date.now();
  }

  private openDialog(): void {
    this.linkSent.set(false);
    this.dialog.set(true);
    void this.account.options().then((options) => this.providers.set(options.providers));
  }

  private async send(days: number): Promise<void> {
    const body = { label: this.form.controls.label.value, permissions: this.chosen(), days };
    try {
      const answer = await firstValueFrom(this.http.post<unknown>('/auth/org/keys', body));
      if (!isRecord(answer) || typeof answer['key'] !== 'string' || typeof answer['id'] !== 'string') {
        throw new Error('not a created key');
      }
      this.created.set({ id: answer['id'], key: answer['key'] });
      this.form.controls.label.setValue('');
      this.chosen.set([]);
    } catch (error) {
      const code = error instanceof HttpErrorResponse ? errorCode(error) : undefined;
      switch (code) {
        case 'invalid_label':
          this.error.set(this.t.invalidLabel);
          break;
        case 'invalid_permissions':
          this.error.set(this.t.invalidPermissions);
          break;
        case 'invalid_lifetime':
          this.error.set(this.t.invalidLifetime(this.maxDays()));
          break;
        case 'key_limit_reached':
          this.error.set(this.t.limitReached);
          await this.load();
          break;
        case 'permission_not_held':
          this.error.set(this.t.permissionNotHeld);
          await this.auth.loadMe();
          break;
        case 'confirmation_required':
          this.openDialog();
          break;
        default:
          await this.refused(code);
      }
    }
  }

  /**
   * What is left after the interceptor: 401 session_required has signed the person out, 429 is in the bar; for permissions_changed,
   * forbidden and not_found (the company is gone) the person is read again, as on the team screen.
   */
  private async refused(code: string | undefined): Promise<void> {
    if (code === 'session_required' || code === 'too_many_requests') {
      return;
    }
    if (code === 'permissions_changed' || code === 'forbidden' || code === 'not_found') {
      await this.auth.loadMe();
      if (this.canManage()) {
        this.error.set(texts.team.notAllowed);
        await this.load();
      } else {
        this.created.set(null); // the key is not kept in memory for a screen that is closed to this person
      }
      return;
    }
    this.error.set(this.somethingWrong);
  }

  protected async load(): Promise<void> {
    try {
      const list = keyListOf(await firstValueFrom(this.http.get<unknown>('/auth/org/keys')));
      if (list === null) {
        throw new Error('not a key list');
      }
      this.list.set(list);
      this.loadFailed.set(false);
      if (!this.form.controls.days.dirty) {
        this.form.controls.days.setValue(Math.min(30, list.max_lifetime_days));
      }
    } catch {
      this.loadFailed.set(true); // the earlier list, if there is one, stays on show
    }
  }
}
