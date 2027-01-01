import { Component, OnDestroy, OnInit, computed, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { finalize } from 'rxjs';
import { I18nService } from '../../core/i18n/i18n.service';
import { I18N_PIPES } from '../../shared/pipes/translate.pipe';
import { apiErrorMessage } from '../../shared/services/api-error';
import { allPages } from '../../shared/utilities/all-pages';
import { searchText } from '../../shared/utilities/search-text';
import { Client, ClientsService } from '../clients/clients.service';
import { GroupMessage, GroupMessageRecipient, GroupMessagesService } from './group-messages.service';

const groups = ['All', 'OnTrack', 'NeedsReview', 'CheckInOverdue', 'SubscriptionExpired', 'EndsSoon', 'Quiet'] as const;
type Group = (typeof groups)[number];
const maximumClients = 500;
const historyStep = 10;

/**
 * One message to many clients (P33): the coach writes it, ticks the clients and sends it into each client's own chat.
 * Below it is what was sent before, with who has read it.
 */
@Component({
  selector: 'app-group-messages',
  standalone: true,
  imports: [FormsModule, RouterLink, ...I18N_PIPES],
  template: `
    <section class="dashboard-hero"><div>
      <p class="eyebrow">{{ 'messages.title' | translate }}</p>
      <h1>{{ 'groupMessages.title' | translate }}</h1>
      <p>{{ 'groupMessages.intro' | translate }}</p>
    </div><a class="button button-secondary" routerLink="/messages">{{ 'groupMessages.back' | translate }}</a></section>

    <form class="card workbench" (ngSubmit)="send()">
      <label><span>{{ 'groupMessages.text' | translate }}</span>
        <textarea name="text" rows="5" maxlength="2000" dir="auto" [ngModel]="text()" (ngModelChange)="text.set($event)"></textarea>
        <small class="muted" translate="no">{{ 'groupMessages.textHint' | translate }}</small></label>
      <fieldset>
        <legend>{{ 'groupMessages.clients' | translate }}</legend>
        <div class="filters">
          <label><span>{{ 'groupMessages.show' | translate }}</span>
            <select name="group" [ngModel]="group()" (ngModelChange)="group.set($event)">
              @for (item of groups; track item) { <option [value]="item">{{ groupLabel(item) }}</option> }
            </select></label>
          <label><span>{{ 'messages.clientName' | translate }}</span><input name="search" type="search" [ngModel]="search()" (ngModelChange)="search.set($event)" (keydown.enter)="$event.preventDefault()" /></label>
        </div>
        @if (loading()) { <p class="muted">{{ 'common.loading' | translate }}</p> }
        @else if (!clients().length) { <p class="muted">{{ 'groupMessages.noClients' | translate }}</p> }
        @else {
          <label class="checkbox-row all"><input type="checkbox" name="all" [checked]="allShown()" [disabled]="!shown().length" (change)="toggleShown()" />
            <strong>{{ 'groupMessages.allShown' | translate: { count: shown().length } }}</strong></label>
          <ul class="clients">
            @for (client of shown(); track client.id) {
              <li><label class="checkbox-row"><input type="checkbox" [name]="'client' + client.id" [checked]="chosen().has(client.id)" (change)="toggle(client.id)" />
                <span class="name" translate="no" dir="auto">{{ client.name }}</span>
                <small class="muted">{{ client.status | enumLabel: 'clientStatus' }}</small></label></li>
            } @empty { <li class="muted">{{ 'groupMessages.noneShown' | translate }}</li> }
          </ul>
        }
      </fieldset>
      @if (chosen().size > maximum) { <p class="form-error" role="alert">{{ 'groupMessages.tooMany' | translate: { count: maximum } }}</p> }
      @if (error()) { <p class="form-error" role="alert">{{ error() }}</p> }
      @if (message()) { <p class="success-message" role="status">{{ message() }}</p> }
      <div class="form-actions">
        <button class="button button-primary" [disabled]="busy() || !text().trim() || !chosen().size || chosen().size > maximum">{{ chosen().size ? ('groupMessages.send' | translate: { count: chosen().size }) : ('chat.send' | translate) }}</button>
        @if (chosen().size) { <button type="button" class="link-button" (click)="clear()">{{ 'groupMessages.clear' | translate }}</button> }
      </div>
    </form>

    <section class="card workbench history">
      <h2>{{ 'groupMessages.history' | translate }}</h2>
      @if (historyError()) { <p class="form-error" role="alert">{{ historyError() }}</p> }
      @for (item of history(); track item.id) {
        <article>
          <p class="text" translate="no" dir="auto">{{ item.text }}</p>
          <p class="muted">{{ item.createdAt | localDate: 'd MMM y, HH:mm' }}
            · {{ 'groupMessages.sentTo' | translate: { count: item.sentCount } }}
            · {{ 'groupMessages.readBy' | translate: { count: item.readCount } }}
            @if (waiting(item); as count) { · {{ 'groupMessages.waiting' | translate: { count } }} }
            @if (item.notSentCount) { · <span class="problem">{{ 'groupMessages.notSent' | translate: { count: item.notSentCount } }}</span> }</p>
          <button type="button" class="link-button" [attr.aria-expanded]="opened() === item.id" (click)="open(item)">{{ (opened() === item.id ? 'groupMessages.hideClients' : 'groupMessages.showClients') | translate }}</button>
          @if (opened() === item.id) {
            <ul class="recipients">
              @for (client of recipients(); track client.clientId) {
                <li><a [routerLink]="['/messages']" [queryParams]="{ client: client.clientId }" translate="no" dir="auto">{{ client.name }}</a>
                  <small class="muted">@if (client.readAt) { {{ 'groupMessages.readOn' | translate: { date: (client.readAt | localDate: 'd MMM, HH:mm') } }} }
                    @else { {{ client.status === 'Sent' ? ('groupMessages.notRead' | translate) : (client.status | enumLabel: 'groupMessageStatus') }} }</small></li>
              } @empty { <li class="muted">{{ 'groupMessages.clientsGone' | translate }}</li> }
            </ul>
          }
        </article>
      } @empty { <p class="muted">{{ 'groupMessages.none' | translate }}</p> }
      @if (history().length < total() && history().length < 100) { <button type="button" class="button button-secondary" (click)="older()">{{ 'groupMessages.older' | translate }}</button> }
    </section>
  `,
  styles: [`
    form { display: grid; gap: 16px; }
    fieldset { min-width: 0; margin: 0; padding: 0; border: 0; }
    legend { padding: 0; margin-bottom: 8px; font-weight: 600; }
    .filters { display: grid; grid-template-columns: repeat(auto-fit, minmax(200px, 1fr)); gap: 12px; margin-bottom: 12px; }
    .filters label { margin: 0; }
    .checkbox-row { min-height: 44px; margin: 0; padding: 0 12px; cursor: pointer; }
    .clients { max-height: 340px; overflow-y: auto; margin: 0; padding: 0; list-style: none; border: 1px solid var(--gray-200); border-radius: 10px; }
    .clients li + li { border-top: 1px solid var(--gray-200); }
    .clients > .muted { padding: 12px; }
    .checkbox-row .name { flex: 1; margin: 0; min-width: 0; overflow-wrap: anywhere; }
    .form-actions { display: flex; flex-wrap: wrap; align-items: center; gap: 12px; }
    .history { margin-top: 16px; }
    .history h2 { margin-top: 0; }
    article { padding: 14px 0; border-top: 1px solid var(--gray-200); }
    article p { margin: 0 0 6px; }
    .text { white-space: pre-line; overflow-wrap: anywhere; }
    .problem { color: var(--error); }
    .recipients { margin: 8px 0 0; padding: 0; list-style: none; }
    .recipients li { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 4px 12px; padding: 8px 0; }
    .recipients a { overflow-wrap: anywhere; }
  `],
})
export class GroupMessagesComponent implements OnInit, OnDestroy {
  readonly groups = groups;
  readonly maximum = maximumClients;
  readonly clients = signal<Client[]>([]);
  readonly loading = signal(true);
  readonly text = signal('');
  readonly group = signal<Group>('All');
  readonly search = signal('');
  readonly chosen = signal<ReadonlySet<string>>(new Set());
  readonly busy = signal(false);
  readonly error = signal('');
  readonly message = signal('');
  readonly history = signal<GroupMessage[]>([]);
  readonly historyError = signal('');
  readonly total = signal(0);
  readonly opened = signal<string | null>(null);
  readonly recipients = signal<GroupMessageRecipient[]>([]);
  readonly shown = computed(() => {
    const words = searchText(this.search()).split(' ').filter(Boolean);
    return this.clients().filter(x => this.inGroup(x) && words.every(word => searchText(x.name).includes(word)));
  });
  readonly allShown = computed(() => this.shown().length > 0 && this.shown().every(x => this.chosen().has(x.id)));
  private pageSize = historyStep;
  private timer?: ReturnType<typeof setTimeout>;
  private delay = 0;

  constructor(private readonly api: GroupMessagesService, private readonly clientsApi: ClientsService, private readonly i18n: I18nService) {}

  ngOnInit(): void { this.loadClients(); this.loadHistory(); }
  ngOnDestroy(): void { clearTimeout(this.timer); }

  groupLabel(group: Group): string {
    switch (group) {
      case 'All': return this.i18n.translate('groupMessages.everyone');
      case 'EndsSoon': return this.i18n.translate('groupMessages.endsSoon');
      case 'Quiet': return this.i18n.translate('groupMessages.quiet');
      default: return this.i18n.translate(`enum.clientStatus.${group}`);
    }
  }

  toggle(id: string): void { this.choose(next => (next.has(id) ? next.delete(id) : next.add(id))); }
  toggleShown(): void {
    const all = this.allShown();
    this.choose(next => this.shown().forEach(x => (all ? next.delete(x.id) : next.add(x.id))));
  }
  clear(): void { this.choose(next => next.clear()); }

  send(): void {
    const ids = [...this.chosen()];
    const text = this.text().trim();
    if (this.busy() || !text || !ids.length || ids.length > maximumClients) return;
    if (!confirm(this.i18n.translate('groupMessages.confirm', { count: ids.length }))) return;
    this.busy.set(true); this.error.set(''); this.message.set('');
    this.api.send(text, ids).pipe(finalize(() => this.busy.set(false))).subscribe({
      next: () => {
        this.text.set(''); this.clear();
        this.message.set(this.i18n.translate('groupMessages.accepted'));
        this.delay = 0;
        this.loadHistory();
      },
      // A client may have been deactivated meanwhile, so the list is read again.
      error: e => { this.error.set(apiErrorMessage(e)); this.loadClients(); },
    });
  }

  waiting(item: GroupMessage): number { return item.clientCount - item.sentCount - item.notSentCount; }

  open(item: GroupMessage): void {
    this.recipients.set([]);
    this.opened.update(id => (id === item.id ? null : item.id));
    this.loadRecipients();
  }

  older(): void { this.pageSize += historyStep; this.loadHistory(); }

  private choose(change: (next: Set<string>) => void): void {
    const next = new Set(this.chosen());
    change(next);
    this.chosen.set(next);
    this.message.set('');
  }

  private inGroup(client: Client): boolean {
    const group = this.group();
    return group === 'All' || (group === 'EndsSoon' ? client.endsSoon : group === 'Quiet' ? !!client.isQuiet : client.status === group);
  }

  private loadClients(): void {
    allPages(pageNumber => this.clientsApi.list({ isActive: true, sortBy: 'name', pageSize: 100, pageNumber })).pipe(finalize(() => this.loading.set(false))).subscribe({
      next: clients => {
        this.clients.set(clients);
        const ids = new Set(clients.map(x => x.id));
        this.chosen.update(chosen => new Set([...chosen].filter(id => ids.has(id))));
      },
      error: e => this.error.set(apiErrorMessage(e)),
    });
  }

  private loadHistory(): void {
    clearTimeout(this.timer);
    this.api.list(this.pageSize).subscribe({
      next: page => {
        this.history.set(page.items); this.total.set(page.totalCount); this.historyError.set('');
        this.loadRecipients();
        // While messages are going out the counts are read again, less and less often.
        if (page.items.some(x => this.waiting(x) > 0)) {
          this.delay = Math.min(60_000, this.delay * 2 || 1000);
          clearTimeout(this.timer);
          this.timer = setTimeout(() => this.loadHistory(), this.delay);
        }
      },
      error: e => this.historyError.set(apiErrorMessage(e)),
    });
  }

  private loadRecipients(): void {
    const id = this.opened();
    if (!id) return;
    this.api.recipients(id).subscribe({
      next: items => { if (this.opened() === id) this.recipients.set(items); }, error: e => this.historyError.set(apiErrorMessage(e)),
    });
  }
}
