import { Component, OnInit, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { finalize } from 'rxjs';
import { I18nService } from '../../core/i18n/i18n.service';
import { DialogDirective } from '../../shared/directives/dialog.directive';
import { I18N_PIPES } from '../../shared/pipes/translate.pipe';
import { apiErrorMessage } from '../../shared/services/api-error';
import { Client } from '../clients/clients.service';
import { PlansService, SavedPlan } from './plans.service';

/** Copies a plan for a client and dates chosen here; nothing but the content comes from the original. The copy is a draft. */
@Component({
  selector: 'app-plan-copy',
  standalone: true,
  imports: [FormsModule, DialogDirective, ...I18N_PIPES],
  template: `
    <div class="modal-backdrop">
      <section class="modal-card" role="dialog" aria-modal="true" [attr.aria-label]="'plans.copyTitle' | translate">
        <header>
          <div><h2>{{ 'plans.copyTitle' | translate }}</h2><p class="muted" translate="no"><bdi>{{ plan() | localName }}</bdi></p></div>
          <button class="icon-button" type="button" [attr.aria-label]="'common.close' | translate" (click)="closed.emit()">×</button>
        </header>
        <p class="muted">{{ 'plans.copyHint' | translate }}</p>
        @if (error()) { <p class="form-error" role="alert">{{ error() }}</p> }
        <form class="form-grid" (ngSubmit)="copy()">
          <label><span>{{ 'plans.nameEn' | translate }}</span><input name="copyName" [(ngModel)]="nameEn" required maxlength="255" /></label>
          <label><span>{{ 'plans.nameAr' | translate }}</span><input name="copyNameAr" [(ngModel)]="nameAr" dir="rtl" maxlength="255" /></label>
          <label class="span-2"><span>{{ 'plans.client' | translate }}</span><select name="copyClient" [(ngModel)]="clientId">
            <option value="">{{ 'plans.unassigned' | translate }}</option>
            @for (c of clients(); track c.id) { <option [value]="c.id" translate="no">{{ c.name }}{{ c.email ? ' · ' + c.email : '' }}</option> }
          </select></label>
          <label><span>{{ 'plans.startDate' | translate }}</span><input type="date" name="copyStart" [(ngModel)]="startDate" /></label>
          <label><span>{{ 'plans.endDate' | translate }}</span><input type="date" name="copyEnd" [min]="startDate()" [(ngModel)]="endDate" /></label>
          <footer class="modal-actions span-2">
            <button class="button button-secondary" type="button" (click)="closed.emit()">{{ 'common.cancel' | translate }}</button>
            <button class="button button-primary" [disabled]="saving() || !nameEn().trim()">{{ 'plans.copy' | translate }}</button>
          </footer>
        </form>
      </section>
    </div>
  `,
})
export class PlanCopyComponent implements OnInit {
  readonly plan = input.required<SavedPlan>();
  readonly clients = input.required<Client[]>();
  readonly closed = output<void>();
  readonly copied = output<void>();
  readonly nameEn = signal('');
  readonly nameAr = signal('');
  readonly clientId = signal('');
  readonly startDate = signal('');
  readonly endDate = signal('');
  readonly saving = signal(false);
  readonly error = signal('');

  constructor(private readonly data: PlansService, private readonly i18n: I18nService) {}

  ngOnInit(): void {
    this.nameEn.set(this.i18n.translate('plans.copySuffix', { name: this.plan().nameEn }));
    this.nameAr.set(this.plan().nameAr ?? '');
  }

  copy(): void {
    const { planType, id } = this.plan();
    this.error.set('');
    this.saving.set(true);
    this.data.copy(planType, id, {
      nameEn: this.nameEn().trim(), nameAr: this.nameAr().trim() || null, clientId: this.clientId() || null,
      startDate: this.startDate() || null, endDate: this.endDate() || null,
    }).pipe(finalize(() => this.saving.set(false))).subscribe({
      next: () => this.copied.emit(),
      error: e => this.error.set(apiErrorMessage(e)),
    });
  }
}
