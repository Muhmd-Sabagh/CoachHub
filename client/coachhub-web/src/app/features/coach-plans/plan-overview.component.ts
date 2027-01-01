import { Component, input, output } from '@angular/core';
import { I18nService } from '../../core/i18n/i18n.service';
import { StatusBadgeComponent } from '../../shared/components/status-badge/status-badge.component';
import { I18N_PIPES } from '../../shared/pipes/translate.pipe';
import { fileSize } from '../../shared/utilities/file-size';
import { CoachPayment, CoachPlan } from './coach-plans.service';

/** A coach's plan, what they use of it and what they paid: the same view for the administrator and the coach (P26). */
@Component({
  selector: 'app-plan-overview',
  standalone: true,
  imports: [StatusBadgeComponent, ...I18N_PIPES],
  template: `
    @let s = plan().subscription;
    <div class="report-metrics">
      <article><span>{{ 'coachPlan.plan' | translate }}</span>
        <strong translate="no">{{ s ? ({ nameEn: s.planNameEn, nameAr: s.planNameAr } | localName) : '—' }}</strong>
        <span><app-status-badge [value]="plan().status" enumName="coachPlanStatus" /></span></article>
      @if (s) {
        <article><span>{{ 'coachPlan.price' | translate }}</span>
          <strong translate="no">{{ s.price | localNumber: '1.2-2' }} {{ s.currencyCode }}</strong>
          <small>{{ 'coachPlan.everyMonths' | translate: { count: s.billingMonths } }}</small></article>
        <article><span>{{ 'coachPlan.endsOn' | translate }}</span>
          <strong>{{ s.endsOn | localDate: 'd MMM y' }}</strong>
          <small>{{ 'coachPlan.readOnlyFrom' | translate: { date: (s.readOnlyFrom | localDate: 'd MMM y') } }}</small></article>
      }
      <article><span>{{ 'coachPlan.activeClients' | translate }}</span>
        <strong>{{ plan().usage.activeClients }}</strong>
        <small>{{ s?.maxActiveClients ? ('coachPlan.ofLimit' | translate: { limit: s!.maxActiveClients! }) : ('coachPlan.noLimit' | translate) }}</small></article>
      <article><span>{{ 'coachPlan.storage' | translate }}</span>
        <strong>{{ size(plan().usage.storageBytes) }}</strong>
        <small>{{ s?.storageGigabytes ? ('coachPlan.ofGigabytes' | translate: { limit: (s!.storageGigabytes! | localNumber: '1.0-2') }) : ('coachPlan.noLimit' | translate) }}</small></article>
    </div>
    <h3>{{ 'coachPlan.payments' | translate }}</h3>
    <div class="table-scroll"><table class="list-table">
      <thead><tr><th>{{ 'coachPlan.paidOn' | translate }}</th><th>{{ 'coachPlan.amount' | translate }}</th><th>{{ 'coachPlan.period' | translate }}</th><th>{{ 'coachPlan.reference' | translate }}</th>@if (canVoid()) { <th></th> }</tr></thead>
      <tbody>
        @for (p of plan().payments; track p.id) {
          <tr>
            <td>{{ p.paidOn | localDate: 'd MMM y' }}</td>
            <td [attr.data-label]="'coachPlan.amount' | translate" translate="no">{{ p.amount | localNumber: '1.2-2' }} {{ p.currencyCode }}</td>
            <td [attr.data-label]="'coachPlan.period' | translate">@if (p.periodEnd) { {{ 'common.range' | translate: { from: (p.periodStart | localDate: 'd MMM y'), to: (p.periodEnd | localDate: 'd MMM y') } }} } @else { — }</td>
            <td [attr.data-label]="'coachPlan.reference' | translate"><span translate="no">{{ p.reference || '—' }}</span>
              @if (p.voidedAt) { <small class="block muted">{{ 'coachPlan.voided' | translate: { date: (p.voidedAt | localDate: 'd MMM y') } }} · <span translate="no"><bdi>{{ p.voidReason }}</bdi></span></small> }</td>
            @if (canVoid()) { <td class="actions">@if (!p.voidedAt) { <button type="button" class="link-button danger" (click)="voidPayment.emit(p)">{{ 'coachPlan.void' | translate }}</button> }</td> }
          </tr>
        } @empty { <tr><td [attr.colspan]="canVoid() ? 5 : 4" class="table-message">{{ 'coachPlan.noPayments' | translate }}</td></tr> }
      </tbody>
    </table></div>
  `,
  styles: [`
    h3 { margin: 24px 0 8px; }
    .report-metrics strong { font-size: 20px; }
  `],
})
export class PlanOverviewComponent {
  readonly plan = input.required<CoachPlan>();
  /** The administrator can take back a payment recorded by mistake. */
  readonly canVoid = input(false);
  readonly voidPayment = output<CoachPayment>();
  constructor(private readonly i18n: I18nService) {}
  size(bytes: number): string { return fileSize(bytes, this.i18n); }
}
