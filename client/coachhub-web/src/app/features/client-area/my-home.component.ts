import { Component, OnInit, computed, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { BrandingService } from '../../core/branding/branding.service';
import { I18N_PIPES } from '../../shared/pipes/translate.pipe';
import { apiErrorMessage } from '../../shared/services/api-error';
import { isOpen } from '../billing/billing.service';
import { MyAccess, canRead } from './access-banner.component';
import { MyHome, MyHomeService } from './my-home.service';
import { MyHandoversComponent } from './my-handovers.component';
import { MyTodayComponent } from './my-today.component';

/** The client area's home page: today, subscription, delivered plans and invoices. */
@Component({
  selector: 'app-my-home',
  standalone: true,
  imports: [RouterLink, MyHandoversComponent, MyTodayComponent, ...I18N_PIPES],
  template: `
    <section class="dashboard-hero">
      <div>
        <p class="eyebrow" translate="no">{{ branding.brand().brandName }}</p>
        <h1>{{ 'client.home.welcome' | translate }} <span translate="no">{{ home()?.client?.client?.name || auth.currentUser()?.displayName }}</span></h1>
        @if (branding.brand().dashboardWelcome; as welcome) { <p translate="no">{{ welcome }}</p> } @else { <p>{{ 'client.home.intro' | translate }}</p> }
      </div>
    </section>
    <app-my-handovers />
    <app-my-today (accessLoaded)="access.set($event)" />
    @if (loading()) { <p class="table-message">{{ 'client.home.loading' | translate }}</p> }
    @if (error()) { <p class="form-error">{{ error() }}</p> }
    @if (home(); as h) {
      <div class="hero-actions shortcuts"><a class="button button-secondary" routerLink="/app/forms">{{ 'client.home.myForms' | translate }}</a> <a class="button button-secondary" routerLink="/app/calendar">{{ 'client.home.myCalendar' | translate }}</a></div>
      <section class="report-metrics">
        <article><span>{{ 'client.home.subscription' | translate }}</span><strong>{{ h.client.client.subscriptionStatus | enumLabel: 'subscriptionStatus' }}</strong>
          @if (h.client.client.subscriptionEndsOn; as end) { <small [class.near]="h.client.client.endsSoon">{{ (h.client.client.subscriptionStatus === 'Expired' ? 'client.home.endedOn' : h.client.client.endsSoon ? 'client.home.endsSoon' : 'client.home.endsOn') | translate: { date: (end | localDate: 'd MMM y') } }}</small> }</article>
        <article><span>{{ 'client.home.deliveredPlans' | translate }}</span><strong>{{ h.deliveredPlans.length | localNumber }}</strong></article>
        <article><span>{{ 'client.home.openInvoices' | translate }}</span><strong>{{ openInvoices() | localNumber }}</strong></article>
      </section>
      <section class="report-columns">
        <article class="card workbench">
          <div class="section-heading"><h2>{{ 'client.home.deliveredPlans' | translate }}</h2></div>
          <div class="table-scroll"><table class="compact-table stacked-table"><thead><tr><th>{{ 'client.home.plan' | translate }}</th><th>{{ 'client.home.type' | translate }}</th><th>{{ 'client.home.language' | translate }}</th><th>{{ 'client.home.delivered' | translate }}</th></tr></thead><tbody>
            @for (item of h.deliveredPlans; track item.id) { <tr><td><div class="plan"><strong translate="no"><bdi>{{ item.planName }}</bdi></strong>@if (planRoute(item.planType); as route) { <a class="link-button" [routerLink]="route">{{ 'client.home.openPlan' | translate }}</a> }</div></td><td [attr.data-label]="'client.home.type' | translate">{{ item.planType | enumLabel: 'planType' }}</td><td [attr.data-label]="'client.home.language' | translate">{{ (item.language === 'ar' ? 'Arabic' : 'English') | enumLabel: 'planLanguage' }}</td><td [attr.data-label]="'client.home.delivered' | translate">{{ item.deliveredAt | localDate: 'd MMM y' }}</td></tr> }
            @empty { <tr><td colspan="4" class="table-message">{{ 'client.home.noPlans' | translate }}</td></tr> }
          </tbody></table></div>
        </article>
        <article class="card workbench">
          <div class="section-heading"><h2>{{ 'client.home.invoices' | translate }}</h2></div>
          <div class="table-scroll"><table class="compact-table stacked-table"><thead><tr><th>{{ 'client.home.invoice' | translate }}</th><th>{{ 'client.home.status' | translate }}</th><th>{{ 'client.home.total' | translate }}</th><th>{{ 'client.home.balance' | translate }}</th></tr></thead><tbody>
            @for (item of h.invoices; track item.id) { <tr><td><strong translate="no">{{ item.number }}</strong></td><td [attr.data-label]="'client.home.status' | translate"><strong>{{ item.status | enumLabel: 'invoiceStatus' }}</strong></td><td [attr.data-label]="'client.home.total' | translate"><span>{{ item.total | localNumber: '1.2-2' }} <span translate="no">{{ item.currencyCode }}</span></span></td><td [attr.data-label]="'client.home.balance' | translate">{{ isOpen(item) ? (item.balance | localNumber: '1.2-2') : '—' }}</td></tr> }
            @empty { <tr><td colspan="4" class="table-message">{{ 'client.home.noInvoices' | translate }}</td></tr> }
          </tbody></table></div>
        </article>
      </section>
    }
  `,
  styles: [`.shortcuts { margin: 16px 0; }
    .shortcuts .button { flex: 1; }
    .plan { display: grid; gap: 4px; justify-items: start; }
    .near { color: var(--error); font-weight: 600; }`],
})
export class MyHomeComponent implements OnInit {
  readonly home = signal<MyHome | null>(null);
  /** Undefined until the rules are known. */
  readonly access = signal<MyAccess | null | undefined>(undefined);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly isOpen = isOpen;
  /** What the client still owes: a voided or refunded invoice asks for nothing. */
  readonly openInvoices = computed(() => this.home()?.invoices.filter(x => x.balance > 0 && isOpen(x)).length ?? 0);

  constructor(private readonly data: MyHomeService, readonly auth: AuthService, readonly branding: BrandingService) {}

  /** The screen with the client's current plan of this type, or null when the subscription blocks it. */
  planRoute(planType: string): string | null {
    const access = this.access();
    const diet = planType === 'Diet';
    if (access === undefined || !canRead(access, diet ? 'Nutrition' : 'Training')) return null;
    return diet ? '/app/nutrition' : '/app/training';
  }

  ngOnInit(): void {
    this.loading.set(true);
    this.data.get().subscribe({
      next: x => { this.home.set(x); this.loading.set(false); },
      error: e => { this.error.set(apiErrorMessage(e)); this.loading.set(false); },
    });
  }
}
