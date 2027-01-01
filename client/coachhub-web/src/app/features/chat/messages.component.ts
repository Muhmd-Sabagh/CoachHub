import { Component, OnDestroy, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Subscription } from 'rxjs';
import { RealtimeService } from '../../core/realtime/realtime.service';
import { I18N_PIPES } from '../../shared/pipes/translate.pipe';
import { apiErrorMessage } from '../../shared/services/api-error';
import { ChatService, ConversationSummary } from './chat.service';
import { ChatThreadComponent } from './chat-thread.component';

/**
 * The coach's messages (§41): conversations with clients, most recent first, unread first to spot, and the selected
 * conversation (<c>?client=</c>). On a phone the list and the conversation take turns.
 */
@Component({
  selector: 'app-messages',
  standalone: true,
  imports: [FormsModule, RouterLink, ChatThreadComponent, ...I18N_PIPES],
  template: `
    <section class="dashboard-hero"><div><p class="eyebrow">{{ 'messages.eyebrow' | translate }}</p><h1>{{ 'messages.title' | translate }}</h1>
      <p>{{ 'messages.intro' | translate }}</p></div>
      <a class="button button-secondary" routerLink="/messages/many">{{ 'groupMessages.title' | translate }}</a></section>
    @if (error()) { <p class="form-error" role="alert">{{ error() }}</p> }
    <div class="layout" [class.has-selection]="!!selected()">
      <section class="card workbench list">
        <form class="filters" (ngSubmit)="load()">
          <input [(ngModel)]="searchTerm" name="search" [placeholder]="'messages.clientName' | translate" [attr.aria-label]="'messages.searchClients' | translate" />
          <button type="submit" class="button button-secondary">{{ 'common.search' | translate }}</button>
          <label class="check"><input type="checkbox" [(ngModel)]="unreadOnly" name="unread" (change)="load()" /> {{ 'messages.unread' | translate }}</label>
        </form>
        <ul>
          @for (c of conversations(); track c.conversationId) {
            <li>
              <button type="button" class="row" [class.active]="selected() === c.clientId" (click)="select(c.clientId)">
                <span class="line"><strong translate="no">{{ c.clientName }}</strong>
                  @if (c.unreadCount) { <span class="badge">{{ c.unreadCount }}</span> }</span>
                <span class="muted preview">@if (c.lastSender === 'Coach') { <span>{{ 'messages.you' | translate }}</span> }<bdi translate="no">{{ c.lastMessagePreview }}</bdi></span>
                <small class="muted">{{ c.lastMessageAt | localDate: 'd MMM, HH:mm' }}</small>
              </button>
            </li>
          } @empty { <li class="muted empty">{{ 'messages.none' | translate }}</li> }
        </ul>
      </section>
      <div class="conversation">
        @if (selected(); as clientId) {
          <div class="line"><button type="button" class="link-button back" (click)="select(null)">{{ 'messages.all' | translate }}</button>
            <a class="link-button" [routerLink]="['/clients', clientId]">{{ 'messages.openProfile' | translate }}</a></div>
          <app-chat-thread [clientId]="clientId" />
        } @else { <p class="muted placeholder">{{ 'messages.choose' | translate }}</p> }
      </div>
    </div>
  `,
  styles: [`
    .layout { display: grid; grid-template-columns: minmax(240px, 320px) 1fr; gap: 16px; align-items: start; }
    .list { padding: 12px; }
    .filters { display: flex; flex-wrap: wrap; gap: 8px; align-items: center; margin-bottom: 8px; }
    .filters input:not([type]) { flex: 1; min-width: 120px; }
    .check { display: flex; flex-basis: 100%; gap: 8px; align-items: center; margin: 0; }
    ul { list-style: none; margin: 0; padding: 0; display: grid; gap: 4px; }
    .row { display: grid; gap: 2px; width: 100%; padding: 10px; border: 0; border-radius: 8px; background: transparent; color: inherit; text-align: start; cursor: pointer; }
    .row.active, .row:hover { background: var(--gray-100); }
    .line { display: flex; justify-content: space-between; align-items: center; gap: 8px; }
    .preview { display: flex; gap: 4px; min-width: 0; white-space: nowrap; }
    /* The message itself is cut, at the end of its own language. */
    .preview bdi { min-width: 0; overflow: hidden; text-overflow: ellipsis; }
    .badge { min-width: 20px; padding: 0 6px; border-radius: 999px; background: var(--brand); color: var(--on-brand); font-size: 0.75rem; text-align: center; }
    .empty, .placeholder { padding: 12px; }
    .back { display: none; }
    @media (max-width: 760px) {
      .layout { grid-template-columns: 1fr; }
      .layout.has-selection .list { display: none; }
      .layout:not(.has-selection) .conversation { display: none; }
      .back { display: inline; }
    }
  `],
})
export class MessagesComponent implements OnInit, OnDestroy {
  readonly conversations = signal<ConversationSummary[]>([]);
  readonly selected = signal<string | null>(null);
  readonly error = signal('');
  searchTerm = '';
  unreadOnly = false;
  private subscriptions: Subscription[] = [];

  constructor(
    private readonly chat: ChatService,
    private readonly realtime: RealtimeService,
    private readonly route: ActivatedRoute,
    private readonly router: Router,
  ) {}

  ngOnInit(): void {
    this.subscriptions = [
      this.route.queryParamMap.subscribe(params => this.selected.set(params.get('client'))),
      // A new message moves its conversation to the top.
      this.realtime.chatMessages.subscribe(() => this.load()),
    ];
    this.load();
  }

  ngOnDestroy(): void { this.subscriptions.forEach(x => x.unsubscribe()); }

  load(): void {
    this.chat.conversations(this.unreadOnly, this.searchTerm.trim()).subscribe({
      next: page => this.conversations.set(page.items),
      error: e => this.error.set(apiErrorMessage(e)),
    });
  }

  select(clientId: string | null): void {
    void this.router.navigate([], { relativeTo: this.route, queryParams: { client: clientId }, replaceUrl: true });
    if (clientId) this.conversations.update(items => items.map(x => (x.clientId === clientId ? { ...x, unreadCount: 0 } : x)));
  }
}
