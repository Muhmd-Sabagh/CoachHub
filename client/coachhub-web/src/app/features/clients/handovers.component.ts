import { Component, OnInit, signal } from '@angular/core';
import { Router } from '@angular/router';
import { I18nService } from '../../core/i18n/i18n.service';
import { I18N_PIPES } from '../../shared/pipes/translate.pipe';
import { apiErrorMessage } from '../../shared/services/api-error';
import { HandoverService, Handovers, IncomingHandover, OfferedHandover } from './handover.service';

/** Open handovers above the client list (P29): clients offered to me, and clients I offered. Empty when there are none. */
@Component({
  selector: 'app-handovers',
  standalone: true,
  imports: [...I18N_PIPES],
  template: `
    @if (error()) { <p class="form-error" role="alert">{{ error() }}</p> }
    @if (handovers().incoming.length) {
      <section class="card workbench handovers">
        <div class="section-heading"><h2>{{ 'handover.incoming' | translate }}</h2></div>
        <p class="muted">{{ 'handover.incomingHint' | translate }}</p>
        @for (item of handovers().incoming; track item.id) {
          <article>
            <div>
              <strong translate="no">{{ item.clientName }}</strong>
              <span>{{ 'handover.from' | translate }} <span translate="no">{{ item.fromCoachName }}</span></span>
              @if (item.message) { <p translate="no"><bdi>{{ item.message }}</bdi></p> }
              <small class="muted">{{ 'handover.answerBy' | translate: { date: (item.expiresAt | localDate: 'd MMM y') } }}</small>
            </div>
            <div class="form-actions">
              <button type="button" class="button button-primary" [disabled]="busy()" (click)="accept(item)">{{ 'handover.accept' | translate }}</button>
              <button type="button" class="button button-secondary" [disabled]="busy()" (click)="decline(item)">{{ 'handover.decline' | translate }}</button>
            </div>
          </article>
        }
      </section>
    }
    @if (handovers().offered.length) {
      <section class="card workbench handovers">
        <div class="section-heading"><h2>{{ 'handover.offered' | translate }}</h2></div>
        @for (item of handovers().offered; track item.id) {
          <article>
            <div>
              <strong translate="no">{{ item.clientName }}</strong>
              <span>{{ 'handover.to' | translate }} <span translate="no">{{ item.toCoachName }}</span></span>
              <small class="muted">{{ (item.status === 'AwaitingClient' ? 'handover.awaitingClient' : 'handover.awaitingCoach') | translate }}
                {{ 'handover.answerBy' | translate: { date: (item.expiresAt | localDate: 'd MMM y') } }}</small>
            </div>
            <button type="button" class="button button-secondary" [disabled]="busy()" (click)="cancel(item)">{{ 'handover.cancel' | translate }}</button>
          </article>
        }
      </section>
    }
  `,
  styles: [`
    .handovers { margin-bottom: 16px; }
    article { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 12px; padding: 12px 0; border-top: 1px solid var(--gray-200); }
    article > div:first-child { display: grid; gap: 2px; min-width: 0; }
    article p { margin: 4px 0; overflow-wrap: anywhere; white-space: pre-line; }
  `],
})
export class HandoversComponent implements OnInit {
  readonly handovers = signal<Handovers>({ offered: [], incoming: [] });
  readonly busy = signal(false);
  readonly error = signal('');

  constructor(private readonly api: HandoverService, private readonly router: Router, private readonly i18n: I18nService) {}

  ngOnInit(): void { this.load(); }

  load(): void { this.api.list().subscribe({ next: x => this.handovers.set(x), error: e => this.error.set(apiErrorMessage(e)) }); }

  /** The client moves at once, so the coach lands on their new client's page. */
  accept(item: IncomingHandover): void {
    this.start();
    this.api.accept(item.id).subscribe({ next: x => void this.router.navigate(['/clients', x.clientId]), error: e => this.fail(e) });
  }

  decline(item: IncomingHandover): void {
    if (!confirm(this.i18n.translate('handover.confirmDecline', { name: item.clientName }))) return;
    this.start();
    this.api.decline(item.id).subscribe({ next: () => this.done(), error: e => this.fail(e) });
  }

  cancel(item: OfferedHandover): void {
    this.start();
    this.api.cancel(item.clientId).subscribe({ next: () => this.done(), error: e => this.fail(e) });
  }

  private start(): void { this.error.set(''); this.busy.set(true); }
  private done(): void { this.busy.set(false); this.load(); }
  /** The other side may have answered meanwhile, so the list is read again beside the message. */
  private fail(error: unknown): void { this.error.set(apiErrorMessage(error)); this.done(); }
}
