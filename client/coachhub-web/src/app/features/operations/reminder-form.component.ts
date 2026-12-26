import { Component, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Observable, finalize } from 'rxjs';
import { I18nService } from '../../core/i18n/i18n.service';
import { TranslationKey } from '../../core/i18n/translations';
import { I18N_PIPES } from '../../shared/pipes/translate.pipe';
import { apiErrorMessage } from '../../shared/services/api-error';
import { localDateTimeToIso } from '../../shared/utilities/local-date-time';
import { Client } from '../clients/clients.service';
import { MessageChannel, OperationsService, contactFor } from './operations.service';

const emptyDraft = () => ({ clientId: '', channel: 'Email' as MessageChannel, recipient: '', subject: '', body: '', scheduledAt: '' });

/** Schedules an email or WhatsApp message, to a client or any other recipient. */
@Component({
  selector: 'app-reminder-form', standalone: true, imports: [FormsModule, ...I18N_PIPES],
  template: `
    <article class="card workbench">
      <div class="section-heading"><h2>{{ 'ops.reminder' | translate }}</h2><button type="button" class="button button-secondary" [disabled]="busy()" (click)="dispatch()">{{ 'ops.processDue' | translate }}</button></div>
      @if (error()) { <p class="form-error" role="alert">{{ error() }}</p> }
      @if (message()) { <p class="success-message" role="status">{{ message() }}</p> }
      <form class="form-grid" #form="ngForm" (ngSubmit)="schedule()">
        <label><span>{{ 'ops.clientOptional' | translate }}</span><select name="client" [ngModel]="draft().clientId" (ngModelChange)="address({ clientId: $event })">
          <option value="">{{ 'common.none' | translate }}</option>
          @for (c of clients(); track c.id) { <option [value]="c.id" translate="no">{{ c.name }}{{ c.email ? ' · ' + c.email : '' }}</option> }
        </select></label>
        <label><span>{{ 'ops.channel' | translate }}</span><select name="channel" [ngModel]="draft().channel" (ngModelChange)="address({ channel: $event })">
          <option value="Email">{{ 'ops.channel.Email' | translate }}</option><option value="WhatsApp">{{ 'ops.channel.WhatsApp' | translate }}</option>
        </select></label>
        <label><span>{{ (draft().channel === 'Email' ? 'ops.email' : 'ops.phone') | translate }}</span><input name="recipient" [type]="draft().channel === 'Email' ? 'email' : 'tel'" [(ngModel)]="draft().recipient" required /></label>
        <label><span>{{ 'ops.sendAt' | translate }}</span><input type="datetime-local" name="scheduledAt" [(ngModel)]="draft().scheduledAt" /></label>
        <label class="span-2"><span>{{ 'ops.subject' | translate }}</span><input name="subject" [(ngModel)]="draft().subject" required /></label>
        <label class="span-2"><span>{{ 'ops.message' | translate }}</span><textarea name="body" rows="3" [(ngModel)]="draft().body" required></textarea></label>
        <button class="button button-primary span-2" [disabled]="busy() || form.invalid">{{ 'ops.schedule' | translate }}</button>
      </form>
    </article>`,
})
export class ReminderFormComponent {
  readonly clients = input.required<Client[]>();
  readonly draft = signal(emptyDraft());
  readonly busy = signal(false);
  readonly error = signal('');
  readonly message = signal('');

  constructor(private readonly data: OperationsService, private readonly i18n: I18nService) {}

  /** A new client or channel brings that client's own address; without a client the typed one stays. */
  address(change: { clientId?: string; channel?: MessageChannel }): void {
    this.draft.update(draft => {
      const next = { ...draft, ...change };
      const client = this.clients().find(x => x.id === next.clientId);
      return client ? { ...next, recipient: contactFor(client, next.channel) } : next;
    });
  }

  schedule(): void {
    const draft = this.draft();
    this.run(this.data.schedule({ ...draft, clientId: draft.clientId || null, scheduledAt: localDateTimeToIso(draft.scheduledAt) }),
      'ops.scheduled', () => this.draft.set(emptyDraft()));
  }
  dispatch(): void { this.run(this.data.dispatch(), 'ops.processed'); }

  private run(request: Observable<unknown>, done: TranslationKey, then?: () => void): void {
    if (this.busy()) return;
    this.busy.set(true); this.error.set(''); this.message.set('');
    request.pipe(finalize(() => this.busy.set(false))).subscribe({
      next: () => { this.message.set(this.i18n.translate(done)); then?.(); },
      error: e => this.error.set(apiErrorMessage(e)),
    });
  }
}
