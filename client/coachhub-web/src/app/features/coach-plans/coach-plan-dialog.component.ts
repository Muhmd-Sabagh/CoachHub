import { Component, OnInit, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Observable, finalize } from 'rxjs';
import { DialogDirective } from '../../shared/directives/dialog.directive';
import { MoneyInputDirective } from '../../shared/directives/money-input.directive';
import { I18N_PIPES } from '../../shared/pipes/translate.pipe';
import { apiErrorMessage } from '../../shared/services/api-error';
import { allPages } from '../../shared/utilities/all-pages';
import { isoDate } from '../nutrition-tracking/nutrition-tracking.service';
import { ReferenceDataService, ReferenceRecord } from '../settings/reference-data.service';
import { CoachPayment, CoachPlan, CoachPlansService, PlatformPlan, limitOf } from './coach-plans.service';
import { PlanOverviewComponent } from './plan-overview.component';
import { PlanTermsFieldsComponent, TermsDraft } from './plan-terms-fields.component';

interface TermsForm extends TermsDraft { planId: string; isTrial: boolean; endsOn: string; }
interface PaymentForm { amount: number | null; paidOn: string; months: number | null; reference: string; }

/** One coach's plan for the administrator (P26): status and use, their terms, and payments recorded by hand. */
@Component({
  selector: 'app-coach-plan-dialog',
  standalone: true,
  imports: [DialogDirective, FormsModule, MoneyInputDirective, PlanOverviewComponent, PlanTermsFieldsComponent, ...I18N_PIPES],
  template: `
    <div class="modal-backdrop"><section class="modal-card wide" role="dialog" aria-modal="true" aria-labelledby="coach-plan-title" (dismiss)="closed.emit()">
      <header><h2 id="coach-plan-title">{{ 'coachPlan.of' | translate: { name: name() } }}</h2>
        <button class="icon-button" type="button" [attr.aria-label]="'common.close' | translate" (click)="closed.emit()">×</button></header>
      @if (error()) { <p class="form-error" role="alert">{{ error() }}</p> }
      @if (plan(); as current) {
        @switch (view()) {
          @case ('overview') {
            <app-plan-overview [plan]="current" [canVoid]="true" (voidPayment)="startVoid($event)" />
            <footer class="modal-actions">
              <button class="button button-secondary" type="button" (click)="startTerms(current)">{{ (current.subscription ? 'coachPlan.changeTerms' : 'coachPlan.givePlan') | translate }}</button>
              @if (current.subscription) { <button class="button button-primary" type="button" (click)="startPayment(current)">{{ 'coachPlan.recordPayment' | translate }}</button> }
            </footer>
          }
          @case ('terms') {
            <form class="form-grid" #form="ngForm" (ngSubmit)="saveTerms()">
              <label class="span-2"><span>{{ 'coachPlan.plan' | translate }} *</span><select name="planId" [ngModel]="terms.planId" (ngModelChange)="choosePlan($event)" required>
                <option value="">{{ 'common.select' | translate }}</option>
                @for (p of plans(); track p.id) { @if (p.isActive || p.id === current.subscription?.planId) { <option [value]="p.id" translate="no">{{ p | localName }}</option> } }
              </select></label>
              <app-plan-terms-fields [terms]="terms" [currencies]="currencies()" />
              <label><span>{{ 'coachPlan.endsOn' | translate }} *</span><input type="date" name="endsOn" [min]="current.subscription?.startsOn ?? today" [(ngModel)]="terms.endsOn" required />
                <small>{{ 'coachPlan.endsHint' | translate }}</small></label>
              <label class="checkbox-row"><input type="checkbox" name="isTrial" [(ngModel)]="terms.isTrial" />{{ 'coachPlan.isTrial' | translate }}</label>
              <footer class="modal-actions span-2">
                <button class="button button-secondary" type="button" (click)="show('overview')">{{ 'common.cancel' | translate }}</button>
                <button class="button button-primary" [disabled]="busy() || form.invalid">{{ 'common.save' | translate }}</button>
              </footer>
            </form>
          }
          @case ('payment') {
            <form class="form-grid" #form="ngForm" (ngSubmit)="savePayment()">
              <label><span>{{ 'coachPlan.amountIn' | translate: { currency: current.subscription!.currencyCode } }} *</span><input type="number" min="0.01" max="1000000" step="0.01" name="amount" #amount="ngModel" appMoney [(ngModel)]="payment.amount" required />
                @if (amount.hasError('decimals')) { <small class="field-error" role="alert">{{ 'common.twoDecimals' | translate }}</small> }</label>
              <label><span>{{ 'coachPlan.paidOn' | translate }} *</span><input type="date" name="paidOn" [max]="today" [(ngModel)]="payment.paidOn" required /></label>
              <label><span>{{ 'coachPlan.monthsPaid' | translate }} *</span><input type="number" min="0" max="36" name="months" [(ngModel)]="payment.months" required />
                <small>{{ 'coachPlan.monthsHint' | translate }}</small></label>
              <label><span>{{ 'coachPlan.reference' | translate }}</span><input name="reference" maxlength="200" [(ngModel)]="payment.reference" /></label>
              <footer class="modal-actions span-2">
                <button class="button button-secondary" type="button" (click)="show('overview')">{{ 'common.cancel' | translate }}</button>
                <button class="button button-primary" [disabled]="busy() || form.invalid">{{ 'coachPlan.recordPayment' | translate }}</button>
              </footer>
            </form>
          }
          @case ('void') {
            <p>{{ 'coachPlan.voidHint' | translate }}</p>
            <form class="form-grid" #form="ngForm" (ngSubmit)="saveVoid()">
              <label class="span-2"><span>{{ 'coachPlan.voidReason' | translate }} *</span><textarea name="reason" rows="2" maxlength="500" [(ngModel)]="reason" required></textarea></label>
              <footer class="modal-actions span-2">
                <button class="button button-secondary" type="button" (click)="show('overview')">{{ 'common.cancel' | translate }}</button>
                <button class="button button-primary" [disabled]="busy() || !reason.trim()">{{ 'coachPlan.void' | translate }}</button>
              </footer>
            </form>
          }
        }
      } @else if (!error()) { <p class="table-message">{{ 'common.loading' | translate }}</p> }
    </section></div>
  `,
})
export class CoachPlanDialogComponent implements OnInit {
  readonly coachId = input.required<string>();
  readonly name = input.required<string>();
  readonly plans = input.required<PlatformPlan[]>();
  readonly closed = output<void>();
  /** The list behind the dialog shows the status and end date. */
  readonly changed = output<void>();

  readonly plan = signal<CoachPlan | null>(null);
  readonly currencies = signal<ReferenceRecord[]>([]);
  readonly view = signal<'overview' | 'terms' | 'payment' | 'void'>('overview');
  readonly busy = signal(false);
  readonly error = signal('');
  readonly today = isoDate(new Date());
  terms: TermsForm = this.emptyTerms();
  payment: PaymentForm = { amount: null, paidOn: this.today, months: 1, reference: '' };
  reason = '';
  private voiding: CoachPayment | null = null;

  constructor(private readonly api: CoachPlansService, private readonly reference: ReferenceDataService) {}

  ngOnInit(): void {
    const failed = (e: unknown) => this.error.set(apiErrorMessage(e));
    this.api.of(this.coachId()).subscribe({ next: x => this.plan.set(x), error: failed });
    allPages(pageNumber => this.reference.list('currencies', { pageNumber, pageSize: 100 })).subscribe({ next: x => this.currencies.set(x), error: failed });
  }

  show(view: 'overview' | 'terms' | 'payment' | 'void'): void { this.error.set(''); this.view.set(view); }

  startTerms(current: CoachPlan): void {
    this.terms = current.subscription ? { ...current.subscription } : this.emptyTerms();
    this.show('terms');
  }

  /** The plan fills in its own terms, which stay editable for this coach. */
  choosePlan(id: string): void {
    const plan = this.plans().find(x => x.id === id);
    this.terms = { ...this.terms, planId: id, ...(plan && {
      price: plan.price, currencyId: plan.currencyId, billingMonths: plan.billingMonths,
      maxActiveClients: plan.maxActiveClients, storageGigabytes: plan.storageGigabytes,
    }) };
  }

  saveTerms(): void {
    const t = this.terms;
    this.send(this.api.set(this.coachId(), {
      planId: t.planId, price: Number(t.price), currencyId: t.currencyId, billingMonths: Number(t.billingMonths),
      maxActiveClients: limitOf(t.maxActiveClients), storageGigabytes: limitOf(t.storageGigabytes), isTrial: t.isTrial, endsOn: t.endsOn,
    }));
  }

  startPayment(current: CoachPlan): void {
    this.payment = { amount: current.subscription!.price || null, paidOn: this.today, months: current.subscription!.billingMonths, reference: '' };
    this.show('payment');
  }

  savePayment(): void {
    const p = this.payment;
    this.send(this.api.pay(this.coachId(), { amount: Number(p.amount), paidOn: p.paidOn, months: Number(p.months), reference: p.reference.trim() || null }));
  }

  startVoid(payment: CoachPayment): void { this.voiding = payment; this.reason = ''; this.show('void'); }
  saveVoid(): void { if (this.voiding) this.send(this.api.voidPayment(this.coachId(), this.voiding.id, this.reason.trim())); }

  private send(request: Observable<CoachPlan>): void {
    if (this.busy()) return;
    this.busy.set(true); this.error.set('');
    request.pipe(finalize(() => this.busy.set(false))).subscribe({
      next: x => { this.plan.set(x); this.show('overview'); this.changed.emit(); },
      error: e => this.error.set(apiErrorMessage(e)),
    });
  }

  private emptyTerms(): TermsForm {
    return { planId: '', price: null, currencyId: '', billingMonths: 1, maxActiveClients: null, storageGigabytes: null, isTrial: false, endsOn: this.today };
  }
}
