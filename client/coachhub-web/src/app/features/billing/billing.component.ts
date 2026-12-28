import { Component, OnInit, computed, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import { Observable, Subscription as RxSubscription, finalize, forkJoin, of } from 'rxjs';
import { AuthService } from '../../core/auth/auth.service';
import { I18nService } from '../../core/i18n/i18n.service';
import { TranslationKey } from '../../core/i18n/translations';
import { DialogDirective } from '../../shared/directives/dialog.directive';
import { MoneyInputDirective } from '../../shared/directives/money-input.directive';
import { StatusBadgeComponent } from '../../shared/components/status-badge/status-badge.component';
import { I18N_PIPES } from '../../shared/pipes/translate.pipe';
import { apiErrorMessage } from '../../shared/services/api-error';
import { allPages } from '../../shared/utilities/all-pages';
import { Client, ClientsService, Subscription } from '../clients/clients.service';
import { Coach, CoachesService } from '../coaches/coaches.service';
import { ReferenceDataService, ReferenceKey, ReferenceRecord } from '../settings/reference-data.service';
import { BillingService, Invoice, Payment, canPay, canVoid, isOpen, refundable, SubscriptionPeriod, billablePeriods } from './billing.service';

interface InvoiceDraft { clientId: string; subscriptionId: string; currencyId: string; total: number | null; dueOn: string; billedPeriod: number | null; }
interface PaymentDraft { invoice: Invoice; paymentAccountId: string; amount: number | null; reference: string; }
interface RefundDraft { invoice: Invoice; payment: Payment; max: number; amount: number | null; reason: string; }

/** Invoices with their payments and refunds: issue, record a payment, record a refund, void (§47). */
@Component({
  selector: 'app-billing', standalone: true, imports: [DialogDirective, FormsModule, MoneyInputDirective, StatusBadgeComponent, ...I18N_PIPES], templateUrl: './billing.component.html',
  styles: `
    .workbench { padding: 0; }
    .heading { padding: 20px 20px 0; margin: 0; }
    td .actions { justify-content: flex-start; }
    .amount { white-space: nowrap; }
  `,
})
export class BillingComponent implements OnInit {
  readonly invoices = signal<Invoice[]>([]);
  readonly clients = signal<Client[]>([]);
  readonly currencies = signal<ReferenceRecord[]>([]);
  readonly accounts = signal<ReferenceRecord[]>([]);
  readonly packages = signal<ReferenceRecord[]>([]);
  readonly coaches = signal<Coach[]>([]);
  /** The chosen client's subscriptions, for the invoice form. */
  readonly subscriptions = signal<Subscription[]>([]);
  /** The chosen subscription's periods that can be invoiced. */
  readonly periods = signal<SubscriptionPeriod[]>([]);
  readonly loading = signal(true);
  readonly busy = signal(false);
  readonly error = signal('');
  /** Shown inside the open dialog, which covers the page. */
  readonly formError = signal('');
  readonly message = signal('');
  readonly expandedId = signal<string | null>(null);
  readonly invoiceDraft = signal<InvoiceDraft | null>(null);
  readonly paymentDraft = signal<PaymentDraft | null>(null);
  readonly refundDraft = signal<RefundDraft | null>(null);
  filterClientId = '';
  /** The dashboard's count of overdue invoices opens this list already filtered (P24). */
  filterOverdue = false;

  readonly isOpen = isOpen;
  readonly canPay = canPay;
  readonly canVoid = canVoid;
  readonly refundable = refundable;
  readonly today = localDay(new Date());

  private readonly clientNames = computed(() => new Map(this.clients().map(client => [client.id, client.name])));
  private readonly coachNames = computed(() => new Map(this.coaches().map(coach => [coach.id, coach.displayName])));
  private listing?: RxSubscription;

  constructor(
    private readonly billing: BillingService, private readonly clientsApi: ClientsService, private readonly references: ReferenceDataService,
    private readonly coachDirectory: CoachesService, private readonly auth: AuthService, private readonly i18n: I18nService,
    route: ActivatedRoute,
  ) {
    this.filterOverdue = route.snapshot.queryParamMap.get('overdue') === 'true';
  }

  ngOnInit(): void {
    this.load();
    // Inactive records are loaded too: older invoices still show their names. The forms offer active ones only.
    const all = (key: ReferenceKey) => allPages(pageNumber => this.references.list(key, { pageNumber, pageSize: 100 }));
    forkJoin({
      clients: allPages(pageNumber => this.clientsApi.list({ pageNumber, pageSize: 100, sortBy: 'name' })),
      currencies: all('currencies'),
      accounts: all('payment-accounts'),
      packages: all('packages'),
      coaches: this.auth.isAdmin() ? allPages(pageNumber => this.coachDirectory.list({ pageNumber, pageSize: 100 })) : of([] as Coach[]),
    }).subscribe({
      next: lists => {
        this.clients.set(lists.clients); this.currencies.set(lists.currencies); this.accounts.set(lists.accounts);
        this.packages.set(lists.packages); this.coaches.set(lists.coaches);
      },
      error: e => this.error.set(apiErrorMessage(e)),
    });
  }

  load(): void {
    this.listing?.unsubscribe();
    this.loading.set(true);
    this.listing = this.billing.invoices(this.filterClientId, this.filterOverdue).pipe(finalize(() => this.loading.set(false))).subscribe({
      next: invoices => this.invoices.set(invoices),
      error: e => this.error.set(apiErrorMessage(e)),
    });
  }

  /** Null for a client this coach no longer has: the invoice stays with the coach who sold it (D7). */
  clientName(id: string): string | null { return this.clientNames().get(id) ?? null; }
  /** An Administrator sees every coach's records, so theirs carry the coach's name. */
  withCoach(name: string | undefined, coachId: string | undefined): string {
    const coach = coachId && this.coachNames().get(coachId);
    return coach ? `${name} · ${coach}` : name ?? '';
  }
  currencyCode(id: string): string { return this.currencies().find(x => x.id === id)?.code ?? ''; }
  accountName(id: string | null): string { return this.accounts().find(x => x.id === id)?.name ?? ''; }
  packageName(id: string): string {
    const item = this.packages().find(x => x.id === id);
    return item?.nameEn ? this.i18n.name({ nameEn: item.nameEn, nameAr: item.nameAr }) : '';
  }
  /** Active records, plus the one already chosen (a subscription may use a currency that was retired since). */
  choices(items: ReferenceRecord[], selectedId: string): ReferenceRecord[] { return items.filter(x => x.isActive || x.id === selectedId); }

  toggle(invoice: Invoice): void { this.expandedId.update(id => (id === invoice.id ? null : invoice.id)); }

  startInvoice(): void {
    this.formError.set('');
    this.subscriptions.set([]); this.periods.set([]);
    this.invoiceDraft.set({ clientId: '', subscriptionId: '', currencyId: '', total: null, dueOn: '', billedPeriod: null });
    if (this.filterClientId && this.clientName(this.filterClientId)) this.chooseClient(this.filterClientId);
  }
  chooseClient(clientId: string): void {
    this.invoiceDraft.update(draft => draft && { ...draft, clientId, subscriptionId: '', billedPeriod: null });
    this.subscriptions.set([]); this.periods.set([]);
    if (!clientId) return;
    this.clientsApi.get(clientId).subscribe({
      next: detail => { if (this.invoiceDraft()?.clientId === clientId) this.subscriptions.set(detail.subscriptions); },
      error: e => this.formError.set(apiErrorMessage(e)),
    });
  }
  /** Offers the periods to invoice and starts with the first, which is what the API bills by default. */
  chooseSubscription(subscriptionId: string): void {
    const subscription = this.subscriptions().find(x => x.id === subscriptionId);
    this.periods.set(subscription ? billablePeriods(subscription) : []);
    this.invoiceDraft.update(draft => draft && { ...draft, subscriptionId, billedPeriod: null });
    if (this.periods().length) this.choosePeriod(this.periods()[0].number);
  }
  /** Fills in the price and currency agreed for that period. */
  choosePeriod(number: number): void {
    const period = this.periods().find(x => x.number === number);
    if (period) this.invoiceDraft.update(draft => draft && { ...draft, billedPeriod: number, currencyId: period.currencyId, total: period.price });
  }
  periodName(number: number): string {
    return number === 0 ? this.i18n.translate('billing.originalSale') : this.i18n.translate('billing.renewal', { number });
  }
  issue(draft: InvoiceDraft): void {
    if (draft.total === null) return;
    this.run(this.billing.issue({
      clientId: draft.clientId, subscriptionId: draft.subscriptionId || null, currencyId: draft.currencyId, total: draft.total,
      dueAt: draft.dueOn ? endOfDay(draft.dueOn) : null, billedPeriod: draft.billedPeriod,
    }), 'billing.issued');
  }

  startPayment(invoice: Invoice): void {
    this.formError.set('');
    this.paymentDraft.set({ invoice, paymentAccountId: '', amount: invoice.balance, reference: '' });
  }
  pay(draft: PaymentDraft): void {
    if (draft.amount === null) return;
    this.run(this.billing.pay(draft.invoice.id, {
      paymentAccountId: draft.paymentAccountId || null, amount: draft.amount, reference: draft.reference.trim() || null,
    }), 'billing.paymentRecorded');
  }

  startRefund(invoice: Invoice, payment: Payment): void {
    this.formError.set('');
    const max = refundable(payment);
    this.refundDraft.set({ invoice, payment, max, amount: max, reason: '' });
  }
  refund(draft: RefundDraft): void {
    if (draft.amount === null || !draft.reason.trim()) return;
    this.run(this.billing.refund(draft.payment.id, { amount: draft.amount, reason: draft.reason.trim() }), 'billing.refundRecorded');
  }

  voidInvoice(invoice: Invoice): void {
    if (this.busy() || !confirm(this.i18n.translate('billing.confirmVoid', { number: invoice.number }))) return;
    this.run(this.billing.void(invoice.id), 'billing.voided');
  }

  close(): void { this.invoiceDraft.set(null); this.paymentDraft.set(null); this.refundDraft.set(null); }

  private run(request: Observable<unknown>, done: TranslationKey): void {
    if (this.busy()) return;
    this.busy.set(true); this.error.set(''); this.formError.set(''); this.message.set('');
    const inDialog = !!(this.invoiceDraft() || this.paymentDraft() || this.refundDraft());
    request.pipe(finalize(() => this.busy.set(false))).subscribe({
      next: () => { this.close(); this.message.set(this.i18n.translate(done)); this.load(); },
      error: e => (inDialog ? this.formError : this.error).set(apiErrorMessage(e)),
    });
  }
}

/** The local calendar day as yyyy-MM-dd. */
function localDay(date: Date): string {
  const two = (value: number) => String(value).padStart(2, '0');
  return `${date.getFullYear()}-${two(date.getMonth() + 1)}-${two(date.getDate())}`;
}

/** An invoice is due until the end of the chosen day where the user is, so "today" is never already past. */
function endOfDay(day: string): string {
  const [year, month, date] = day.split('-').map(Number);
  return new Date(year, month - 1, date, 23, 59, 59).toISOString();
}
