import { HttpClient } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { environment } from '../../../environments/environment';
import { queryParams } from '../../shared/services/query-params';

export interface Refund { id: string; amount: number; reason: string; recordedAt: string; }
export interface Payment { id: string; paymentAccountId: string | null; amount: number; reference: string | null; recordedAt: string; refunds: Refund[]; }
export type InvoiceStatus = 'Draft' | 'Issued' | 'PartiallyPaid' | 'Paid' | 'Voided' | 'Refunded';
export interface Invoice {
  id: string; clientId: string; subscriptionId: string | null; number: string; currencyId: string;
  total: number; paid: number; balance: number; status: InvoiceStatus; issuedAt: string; dueAt: string | null; payments: Payment[];
}
export interface InvoiceInput { clientId: string; subscriptionId: string | null; currencyId: string; total: number; dueAt: string | null; }
export interface PaymentInput { paymentAccountId: string | null; amount: number; reference: string | null; }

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
  /** The latest 200 invoices, of one client when given. */
  invoices(clientId: string) { return this.http.get<Invoice[]>(this.url, { params: queryParams({ clientId }) }); }
  issue(input: InvoiceInput) { return this.http.post<Invoice>(this.url, input); }
  pay(invoiceId: string, input: PaymentInput) { return this.http.post<Invoice>(`${this.url}/${invoiceId}/payments`, input); }
  refund(paymentId: string, input: { amount: number; reason: string }) { return this.http.post<Invoice>(`${this.url}/payments/${paymentId}/refunds`, input); }
  void(invoiceId: string) { return this.http.post<void>(`${this.url}/${invoiceId}/void`, null); }
}
