import { Component, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { finalize } from 'rxjs';
import { I18nService } from '../../core/i18n/i18n.service';
import { StatusBadgeComponent } from '../../shared/components/status-badge/status-badge.component';
import { DialogDirective } from '../../shared/directives/dialog.directive';
import { I18N_PIPES } from '../../shared/pipes/translate.pipe';
import { apiErrorMessage } from '../../shared/services/api-error';
import { allPages } from '../../shared/utilities/all-pages';
import { ReferenceDataService, ReferenceRecord } from '../settings/reference-data.service';
import { CoachPlansService, PlatformPlan, limitOf } from './coach-plans.service';
import { PlanTermsFieldsComponent, TermsDraft } from './plan-terms-fields.component';

interface PlanDraft extends TermsDraft { id: string | null; nameEn: string; nameAr: string; isActive: boolean; }

/** The plans the platform sells to coaches (P26). A plan that isn't sold any more is switched off, never deleted. */
@Component({
  selector: 'app-platform-plans',
  standalone: true,
  imports: [DialogDirective, FormsModule, PlanTermsFieldsComponent, StatusBadgeComponent, ...I18N_PIPES],
  template: `
    <section class="dashboard-hero"><div>
      <p class="eyebrow">{{ 'coaches.eyebrow' | translate }}</p>
      <h1>{{ 'coachPlan.plansTitle' | translate }}</h1>
      <p>{{ 'coachPlan.plansIntro' | translate }}</p>
    </div></section>
    @if (error()) { <p class="form-error" role="alert">{{ error() }}</p> }
    @if (message()) { <p class="success-message" role="status">{{ message() }}</p> }
    <section class="card workbench">
      <div class="section-heading toolbar"><h2>{{ 'coachPlan.plansTitle' | translate }}</h2>
        <button type="button" class="button button-primary" (click)="edit(null)">{{ 'coachPlan.addPlan' | translate }}</button></div>
      <div class="table-scroll"><table class="list-table">
        <thead><tr><th>{{ 'coachPlan.plan' | translate }}</th><th>{{ 'coachPlan.price' | translate }}</th><th>{{ 'coachPlan.activeClients' | translate }}</th><th>{{ 'coachPlan.storage' | translate }}</th><th>{{ 'coaches.title' | translate }}</th><th>{{ 'common.status' | translate }}</th><th></th></tr></thead>
        <tbody>
          @for (p of plans(); track p.id) {
            <tr>
              <td><strong translate="no">{{ p | localName }}</strong></td>
              <td [attr.data-label]="'coachPlan.price' | translate"><span><span translate="no">{{ p.price | localNumber: '1.2-2' }} {{ p.currencyCode }}</span> · {{ 'coachPlan.everyMonths' | translate: { count: p.billingMonths } }}</span></td>
              <td [attr.data-label]="'coachPlan.activeClients' | translate">{{ p.maxActiveClients ?? ('coachPlan.noLimit' | translate) }}</td>
              <td [attr.data-label]="'coachPlan.storage' | translate">{{ p.storageGigabytes ? ('coachPlan.gigabytes' | translate: { size: (p.storageGigabytes | localNumber: '1.0-2') }) : ('coachPlan.noLimit' | translate) }}</td>
              <td [attr.data-label]="'coaches.title' | translate">{{ p.coachCount }}</td>
              <td [attr.data-label]="'common.status' | translate"><app-status-badge [value]="p.isActive ? 'Active' : 'Inactive'" [label]="p.isActive ? 'coachPlan.sold' : 'coachPlan.notSold'" /></td>
              <td class="actions"><button type="button" class="link-button" (click)="edit(p)">{{ 'common.edit' | translate }}</button></td>
            </tr>
          } @empty { <tr><td colspan="7" class="table-message">{{ (loading() ? 'common.loading' : 'coachPlan.noPlans') | translate }}</td></tr> }
        </tbody>
      </table></div>
    </section>
    @if (draft(); as d) {
      <div class="modal-backdrop"><section class="modal-card" role="dialog" aria-modal="true" aria-labelledby="plan-title" (dismiss)="draft.set(null)">
        <header><h2 id="plan-title">{{ (d.id ? 'coachPlan.editPlan' : 'coachPlan.addPlan') | translate }}</h2>
          <button class="icon-button" type="button" [attr.aria-label]="'common.close' | translate" (click)="draft.set(null)">×</button></header>
        @if (d.id) { <p class="muted">{{ 'coachPlan.editHint' | translate }}</p> }
        @if (formError()) { <p class="form-error" role="alert">{{ formError() }}</p> }
        <form class="form-grid" #form="ngForm" (ngSubmit)="save(d)">
          <label><span>{{ 'coachPlan.nameEn' | translate }} *</span><input name="nameEn" maxlength="100" [(ngModel)]="d.nameEn" required /></label>
          <label><span>{{ 'coachPlan.nameAr' | translate }}</span><input name="nameAr" maxlength="100" dir="rtl" [(ngModel)]="d.nameAr" /></label>
          <app-plan-terms-fields [terms]="d" [currencies]="currencies()" />
          <label class="checkbox-row"><input type="checkbox" name="isActive" [(ngModel)]="d.isActive" />{{ 'coachPlan.sold' | translate }}</label>
          <footer class="modal-actions span-2">
            <button class="button button-secondary" type="button" (click)="draft.set(null)">{{ 'common.cancel' | translate }}</button>
            <button class="button button-primary" [disabled]="busy() || form.invalid">{{ 'common.save' | translate }}</button>
          </footer>
        </form>
      </section></div>
    }
  `,
})
export class PlatformPlansComponent implements OnInit {
  readonly plans = signal<PlatformPlan[]>([]);
  readonly currencies = signal<ReferenceRecord[]>([]);
  readonly draft = signal<PlanDraft | null>(null);
  readonly loading = signal(true);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly formError = signal('');
  readonly message = signal('');

  constructor(private readonly api: CoachPlansService, private readonly reference: ReferenceDataService, private readonly i18n: I18nService) {}

  ngOnInit(): void {
    this.load();
    allPages(pageNumber => this.reference.list('currencies', { pageNumber, pageSize: 100 })).subscribe({ next: x => this.currencies.set(x), error: e => this.error.set(apiErrorMessage(e)) });
  }

  edit(plan: PlatformPlan | null): void {
    this.formError.set(''); this.message.set('');
    this.draft.set(plan
      ? { ...plan, nameAr: plan.nameAr ?? '' }
      : { id: null, nameEn: '', nameAr: '', price: null, currencyId: '', billingMonths: 1, maxActiveClients: null, storageGigabytes: null, isActive: true });
  }

  save(d: PlanDraft): void {
    if (this.busy()) return;
    const input = {
      nameEn: d.nameEn.trim(), nameAr: d.nameAr.trim() || null, price: Number(d.price), currencyId: d.currencyId, billingMonths: Number(d.billingMonths),
      maxActiveClients: limitOf(d.maxActiveClients), storageGigabytes: limitOf(d.storageGigabytes), isActive: d.isActive,
    };
    this.busy.set(true); this.formError.set('');
    (d.id ? this.api.updatePlan(d.id, input) : this.api.createPlan(input)).pipe(finalize(() => this.busy.set(false))).subscribe({
      next: () => { this.draft.set(null); this.message.set(this.i18n.translate('coachPlan.planSaved')); this.load(); },
      error: e => this.formError.set(apiErrorMessage(e)),
    });
  }

  private load(): void {
    this.api.plans().pipe(finalize(() => this.loading.set(false))).subscribe({ next: x => this.plans.set(x), error: e => this.error.set(apiErrorMessage(e)) });
  }
}
