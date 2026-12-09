import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { NgTemplateOutlet } from '@angular/common';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { AuthService, errorCode, isRecord } from '../auth/auth.service';
import { texts } from '../texts';

interface AgentItem {
  id: string;
  client: { name: string; verified_host: string | null };
  org_name: string;
  permissions: string[];
  created_at: string;
  last_used_at: string | null;
  expires_at: string;
  member: { email: string } | null;
}

function agentsOf(body: unknown): AgentItem[] | null {
  if (!isRecord(body) || !Array.isArray(body['agents'])) {
    return null;
  }
  return body['agents'].flatMap((item: unknown): AgentItem[] => {
    if (
      !isRecord(item) || typeof item['id'] !== 'string' || !isRecord(item['client']) || typeof item['client']['name'] !== 'string' ||
      typeof item['org_name'] !== 'string' || !Array.isArray(item['permissions']) || typeof item['created_at'] !== 'string' ||
      typeof item['expires_at'] !== 'string'
    ) {
      return [];
    }
    const verified = item['client']['verified_host'];
    const member = isRecord(item['member']) && typeof item['member']['email'] === 'string' ? { email: item['member']['email'] } : null;
    return [{
      id: item['id'],
      client: { name: item['client']['name'], verified_host: typeof verified === 'string' ? verified : null },
      org_name: item['org_name'],
      permissions: item['permissions'].filter((p: unknown): p is string => typeof p === 'string'),
      created_at: item['created_at'],
      last_used_at: typeof item['last_used_at'] === 'string' ? item['last_used_at'] : null,
      expires_at: item['expires_at'],
      member,
    }];
  });
}

/**
 * Spec 0023: "Connected agents". The person's own agents in every company; for a member who manages members, the agents of the company.
 * "Disconnect" is behind an inline confirmation, as "Revoke" on the keys screen (plan 0023, M13): taking access away needs no window.
 */
@Component({
  selector: 'app-agents',
  imports: [RouterLink, NgTemplateOutlet],
  template: `
    <main class="wide">
      <h1 tabindex="-1" data-testid="agents-title">{{ t.title }}</h1>
      @if (error(); as text) {
        <p class="error" role="alert" data-testid="agents-error">{{ text }}</p>
      }
      <h2>{{ t.yours }}</h2>
      <ng-container *ngTemplateOutlet="list; context: { items: mine(), scope: 'account' }" />
      @if (canManage()) {
        <h2>{{ t.company }}</h2>
        <ng-container *ngTemplateOutlet="list; context: { items: company(), scope: 'org' }" />
      }
      <ng-template #list let-items="items" let-scope="scope">
        @if (items === null) {
          <p class="status" role="status">{{ t.loading }}</p>
        } @else if (items === 'failed') {
          <!-- the error above says so; "none" would say the list was read and is empty -->
        } @else if (items.length === 0) {
          <p data-testid="agents-none">{{ t.none }}</p>
        } @else {
          <ul class="plain" [attr.data-testid]="'agents-list-' + scope">
            @for (agent of items; track agent.id) {
              <li data-testid="agent" [attr.data-id]="agent.id">
                <strong>{{ agent.client.name }}</strong>
                @if (agent.client.verified_host; as host) {
                  <span>{{ host }}</span>
                } @else {
                  <span>{{ t.unverified }}</span>
                }
                <span>{{ agent.org_name }}</span>
                <span>{{ agent.permissions.join(', ') }}</span>
                @if (agent.member; as member) {
                  <span>{{ t.member(member.email) }}</span>
                }
                <span>{{ t.since(agent.created_at.slice(0, 10)) }}</span>
                <span>{{ agent.last_used_at === null ? t.neverUsed : t.lastUsed(agent.last_used_at.slice(0, 10)) }}</span>
                <span>{{ t.ends(agent.expires_at.slice(0, 10)) }}</span>
                @if (confirming() === scope + ':' + agent.id) {
                  <span class="error" role="alert" data-testid="disconnect-confirmation">{{ t.disconnectConfirm }}</span>
                  <button type="button" data-testid="disconnect-confirm" [disabled]="busy()" (click)="disconnect(scope, agent.id)">{{ t.disconnect }}</button>
                  <button type="button" data-testid="disconnect-cancel" [disabled]="busy()" (click)="confirming.set(null)">{{ common.cancel }}</button>
                } @else {
                  <button type="button" data-testid="disconnect" [attr.aria-label]="t.disconnect + ' ' + agent.client.name" (click)="confirming.set(scope + ':' + agent.id)">{{ t.disconnect }}</button>
                }
              </li>
            }
          </ul>
        }
      </ng-template>
      <p><a routerLink="/notes">{{ t.back }}</a></p>
    </main>
  `,
})
export class AgentsPage implements OnInit {
  protected readonly t = texts.agents;
  protected readonly common = texts.common;
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  protected readonly canManage = computed(
    () => this.auth.me()?.org_kind === 'organization' && (this.auth.me()?.permissions.includes('members:manage') ?? false),
  );
  protected readonly mine = signal<AgentItem[] | 'failed' | null>(null);
  protected readonly company = signal<AgentItem[] | 'failed' | null>(null);
  protected readonly confirming = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  async ngOnInit(): Promise<void> {
    if (this.auth.me() === null) {
      await this.auth.loadMe();
    }
    await this.load();
  }

  protected async disconnect(scope: 'account' | 'org', id: string): Promise<void> {
    if (this.busy()) {
      return;
    }
    this.busy.set(true);
    this.error.set(null);
    try {
      await firstValueFrom(this.http.delete(`/auth/${scope}/agents/${encodeURIComponent(id)}`));
    } catch (error) {
      const code = error instanceof HttpErrorResponse ? errorCode(error) : undefined;
      if (code !== 'not_found' && code !== 'session_required' && code !== 'too_many_requests') {
        this.error.set(this.common.somethingWrong); // not_found: gone meanwhile; the list shows how it is now
      }
    } finally {
      this.confirming.set(null);
      this.busy.set(false);
    }
    await this.load();
  }

  private async load(): Promise<void> {
    // Both lists are asked at once: neither answer waits for the other.
    const [mine, company] = await Promise.all([
      this.read('/auth/account/agents'),
      this.canManage() ? this.read('/auth/org/agents') : Promise.resolve(null),
    ]);
    this.mine.set(mine);
    if (company !== null) {
      this.company.set(company);
    }
  }

  private async read(path: string): Promise<AgentItem[] | 'failed'> {
    try {
      const items = agentsOf(await firstValueFrom(this.http.get<unknown>(path)));
      if (items === null) {
        throw new Error('not an agent list');
      }
      return items;
    } catch {
      this.error.set(this.common.somethingWrong);
      return 'failed';
    }
  }
}
