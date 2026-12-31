import { Component, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DialogDirective } from '../../shared/directives/dialog.directive';
import { I18N_PIPES } from '../../shared/pipes/translate.pipe';
import { apiErrorMessage } from '../../shared/services/api-error';
import { HandoverService } from './handover.service';

/** Offers a client to another coach (P29). The coach is named by their sign-in email: coaches never see a list of each other. */
@Component({
  selector: 'app-handover-dialog',
  standalone: true,
  imports: [FormsModule, DialogDirective, ...I18N_PIPES],
  template: `
    <div class="modal-backdrop top-layer">
      <section class="modal-card" role="dialog" aria-modal="true" [attr.aria-label]="'handover.title' | translate">
        <header>
          <div><p class="eyebrow" translate="no">{{ clientName() }}</p><h2>{{ 'handover.title' | translate }}</h2></div>
          <button class="icon-button" type="button" [attr.aria-label]="'common.close' | translate" (click)="closed.emit()">×</button>
        </header>
        <ul class="muted">
          <li>{{ 'handover.steps' | translate }}</li>
          <li>{{ 'handover.moves' | translate }}</li>
          <li>{{ 'handover.stays' | translate }}</li>
        </ul>
        @if (error()) { <p class="form-error" role="alert">{{ error() }}</p> }
        <form class="form-grid" #form="ngForm" (ngSubmit)="form.valid && save()">
          <label class="span-2"><span>{{ 'handover.coachEmail' | translate }}</span>
            <input type="email" name="coachEmail" [(ngModel)]="coachEmail" required maxlength="256" autocomplete="off" dir="ltr" /></label>
          <label class="span-2"><span>{{ 'handover.message' | translate }}</span>
            <textarea name="message" rows="3" maxlength="500" [(ngModel)]="message"></textarea>
            <small class="muted">{{ 'handover.messageHint' | translate }}</small></label>
          <footer class="modal-actions span-2">
            <button class="button button-secondary" type="button" (click)="closed.emit()">{{ 'common.cancel' | translate }}</button>
            <button class="button button-primary" [disabled]="busy() || form.invalid">{{ 'handover.send' | translate }}</button>
          </footer>
        </form>
      </section>
    </div>
  `,
  styles: [`ul { margin: 0 0 16px; padding-inline-start: 20px; display: grid; gap: 6px; }`],
})
export class HandoverDialogComponent {
  readonly clientId = input.required<string>();
  readonly clientName = input.required<string>();
  readonly closed = output<void>();
  readonly offered = output<void>();
  readonly busy = signal(false);
  readonly error = signal('');
  coachEmail = '';
  message = '';

  constructor(private readonly api: HandoverService) {}

  save(): void {
    this.error.set('');
    this.busy.set(true);
    this.api.offer(this.clientId(), this.coachEmail.trim(), this.message.trim() || null).subscribe({
      next: () => this.offered.emit(),
      error: e => { this.busy.set(false); this.error.set(apiErrorMessage(e)); },
    });
  }
}
