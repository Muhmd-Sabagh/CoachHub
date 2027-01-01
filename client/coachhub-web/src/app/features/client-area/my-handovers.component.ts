import { Component, OnInit, signal } from '@angular/core';
import { I18nService } from '../../core/i18n/i18n.service';
import { I18N_PIPES } from '../../shared/pipes/translate.pipe';
import { apiErrorMessage } from '../../shared/services/api-error';
import { HandoverService, MyHandover } from '../clients/handover.service';

/** My coach suggests another coach (P29, D7): what would change, and my answer. Nothing moves without it. */
@Component({
  selector: 'app-my-handovers',
  standalone: true,
  imports: [...I18N_PIPES],
  template: `
    @if (error()) { <p class="form-error" role="alert">{{ error() }}</p> }
    @for (item of handovers(); track item.id) {
      <section class="card workbench handover">
        <h2>{{ 'client.handover.title' | translate }} <span translate="no">{{ item.toCoachName }}</span></h2>
        @if (item.message) { <blockquote><p translate="no"><bdi>{{ item.message }}</bdi></p><footer class="muted" translate="no">{{ item.fromCoachName }}</footer></blockquote> }
        @if (item.status === 'AwaitingClient') {
          <ul>
            <li>{{ 'client.handover.sees' | translate }}</li>
            <li>{{ 'client.handover.chat' | translate }}</li>
            <li>{{ 'client.handover.subscription' | translate }}</li>
          </ul>
          <p class="muted">{{ 'client.handover.answerBy' | translate: { date: (item.expiresAt | localDate: 'd MMMM y') } }}</p>
          <div class="form-actions">
            <button type="button" class="button button-primary" [disabled]="busy()" (click)="answer(item, true)">{{ 'client.handover.agree' | translate }}</button>
            <button type="button" class="button button-secondary" [disabled]="busy()" (click)="answer(item, false)">{{ 'client.handover.decline' | translate }}</button>
          </div>
        } @else {
          <p role="status">{{ 'client.handover.waiting' | translate }}</p>
        }
      </section>
    }
  `,
  styles: [`
    .handover { display: grid; gap: 12px; margin-bottom: 16px; border-inline-start: 4px solid var(--brand); }
    h2, ul, p, blockquote { margin: 0; } ul { padding-inline-start: 20px; display: grid; gap: 6px; }
    blockquote { padding-inline-start: 12px; border-inline-start: 2px solid var(--gray-200); overflow-wrap: anywhere; }
    blockquote p { white-space: pre-line; }
  `],
})
export class MyHandoversComponent implements OnInit {
  readonly handovers = signal<MyHandover[]>([]);
  readonly busy = signal(false);
  readonly error = signal('');

  constructor(private readonly api: HandoverService, private readonly i18n: I18nService) {}

  ngOnInit(): void { this.load(); }

  answer(item: MyHandover, agree: boolean): void {
    if (agree && !confirm(this.i18n.translate('client.handover.confirm', { coach: item.toCoachName }))) return;
    this.error.set('');
    this.busy.set(true);
    this.api.answerMine(item.id, agree).subscribe({ next: () => this.load(), error: e => { this.error.set(apiErrorMessage(e)); this.load(); } });
  }

  private load(): void {
    this.api.mine().subscribe({
      next: x => { this.handovers.set(x); this.busy.set(false); },
      error: e => { this.busy.set(false); this.error.set(apiErrorMessage(e)); },
    });
  }
}
