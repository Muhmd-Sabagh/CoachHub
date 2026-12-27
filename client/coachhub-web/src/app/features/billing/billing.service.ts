import { HttpClient } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { environment } from '../../../environments/environment';
import { Subscription } from '../clients/clients.service';
import { queryParams } from '../../shared/services/query-params';

export interface Refund { id: string; amount: number; reason: string; recordedAt: string; }
export interface Payment { id: string; paymentAccountId: string | null; amount: number; reference: string | null; recordedAt: string; refunds: Refund[]; }
export type InvoiceStatus = 'Draft' | 'Issued' | 'PartiallyPaid' | 'Paid' | 'Voided' | 'Refunded';
export interface Invoice {
  id: string; clientId: string; subscriptionId: string | null; number: string; currencyId: string;
  total: number; paid: number; balance: number; status: InvoiceStatus; issuedAt: string; dueAt: string | null; payments: Payment[];
  /** The subscription period it bills: 0 is the original sale, otherwise the renewal's number. */
  billedPeriod: number | null;
}
export interface InvoiceInput { clientId: string; subscriptionId: string | null; currencyId: string; total: number; dueAt: string | null; billedPeriod: number | null; }
export interface PaymentInput { paymentAccountId: string | null; amount: number; reference: string | null; }

export interface SubscriptionPeriod { number: number; from: string; to: string; price: number; currencyId: string; refunded: boolean; }

/**
 * The subscription's periods that can be invoiced, with what was agreed for each: those nobody invoiced yet, then
 * those whose invoice was refunded in full. Oldest first in each group.
 */
export function billablePeriods(subscription: Subscription): SubscriptionPeriod[] {
  const renewals = [...subscription.renewals].sort((a, b) => a.sequenceNumber - b.sequenceNumber);
  const { startDate: from, price, currencyId } = subscription;
  const periods = [
    { number: 0, from, to: renewals[0]?.previousEndDate ?? subscription.endDate, price, currencyId },
    ...renewals.map(x => ({ number: x.sequenceNumber, from: x.previousEndDate, to: x.newEndDate, price: x.price, currencyId: x.currencyId })),
  ];
  const pick = (numbers: number[], refunded: boolean) => periods.filter(x => numbers.includes(x.number)).map(x => ({ ...x, refunded }));
  return [...pick(subscription.unbilledPeriods, false), ...pick(subscription.refundedPeriods, true)];
}

/** A voided or refunded invoice is closed: nothing is owed on it, whatever its balance says. */
export const isOpen = (invoice: Pick<Invoice, 'status'>): boolean => invoice.status !== 'Voided' && invoice.status !== 'Refunded';

/** Mirrors `Invoice.ApplyPayment`: a voided or refunded invoice takes no payments. */
export const canPay = (invoice: Invoice): boolean => invoice.balance > 0 && (invoice.status === 'Issued' || invoice.status === 'PartiallyPaid');

/** Only an unpaid invoice is voided. A refunded one keeps its status, so its history stays readable. */
export const canVoid = (invoice: Invoice): boolean => invoice.status === 'Issued' && invoice.paid === 0;

/** What is left of a payment after its refunds, to the cent. */
export const refundable = (payment: Payment): number =>
  Math.round((payment.amount - payment.refunds.reduce((sum, refund) => sum + refund.amount, 0)) * 100) / 100;

/** Invoices, their payments and refunds (§47). */
@Injectable({ providedIn: 'root' })
export class BillingService {
  private readonly url = `${environment.apiBaseUrl}/billing/invoices`;
  constructor(private readonly http: HttpClient) {}
  /** The latest 200 invoices, of one client when given; with `overdue` only those past their due date and not paid in full. */
  invoices(clientId: string, overdue: boolean) { return this.http.get<Invoice[]>(this.url, { params: queryParams({ clientId, overdue: overdue || null }) }); }
  issue(input: InvoiceInput) { return this.http.post<Invoice>(this.url, input); }
  pay(invoiceId: string, input: PaymentInput) { return this.http.post<Invoice>(`${this.url}/${invoiceId}/payments`, input); }
  refund(paymentId: string, input: { amount: number; reason: string }) { return this.http.post<Invoice>(`${this.url}/payments/${paymentId}/refunds`, input); }
  void(invoiceId: string) { return this.http.post<void>(`${this.url}/${invoiceId}/void`, null); }
}
