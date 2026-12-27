import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ApplicationRef } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap } from '@angular/router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { BillingComponent } from './billing.component';
import { Invoice, canPay, canVoid, refundable } from './billing.service';

/** Lets the zoneless scheduler and template forms catch up. */
const settle = () => new Promise<void>(resolve => setTimeout(resolve, 20));
const invoicesUrl = '/api/v1/billing/invoices';
const page = (items: unknown[]) => ({ items, pageNumber: 1, pageSize: 100, totalCount: items.length, totalPages: 1 });

const unpaid: Invoice = {
  id: 'i1', clientId: 'c1', subscriptionId: null, number: 'INV-2026-000001', currencyId: 'usd', total: 100, paid: 0, balance: 100,
  status: 'Issued', issuedAt: '2026-12-01T10:00:00Z', dueAt: null, payments: [], billedPeriod: null,
};
const partlyPaid: Invoice = {
  ...unpaid, id: 'i2', clientId: 'gone', number: 'INV-2026-000002', paid: 30, balance: 70, status: 'PartiallyPaid',
  payments: [{ id: 'p1', paymentAccountId: 'bank', amount: 40, reference: 'TX-9', recordedAt: '2026-12-02T10:00:00Z',
    refunds: [{ id: 'r1', amount: 10, reason: 'Paid twice', recordedAt: '2026-12-03T10:00:00Z' }] }],
};

describe('billing rules', () => {
  it('offers payment and voiding only where the API allows them', () => {
    expect([canPay(unpaid), canVoid(unpaid)]).toEqual([true, true]);
    expect([canPay(partlyPaid), canVoid(partlyPaid)]).toEqual([true, false]);
    for (const status of ['Voided', 'Refunded'] as const)
      expect([canPay({ ...unpaid, status }), canVoid({ ...unpaid, status })]).toEqual([false, false]);
  });
  it('keeps what is left of a payment to the cent', () => {
    const refund = partlyPaid.payments[0].refunds[0];
    expect(refundable(partlyPaid.payments[0])).toBe(30);
    expect(refundable({ ...partlyPaid.payments[0], amount: 0.3, refunds: [{ ...refund, amount: 0.1 }] })).toBe(0.2);
  });
});

describe('BillingComponent', () => {
  let host: HTMLElement;
  let http: HttpTestingController;
  afterEach(() => { http.verify(); vi.restoreAllMocks(); host.remove(); });

  async function bootstrap(query: Record<string, string> = {}): Promise<void> {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(),
      { provide: ActivatedRoute, useValue: { snapshot: { queryParamMap: convertToParamMap(query) } } }] });
    http = TestBed.inject(HttpTestingController);
    host = document.createElement('app-billing');
    document.body.appendChild(host);
    TestBed.inject(ApplicationRef).bootstrap(BillingComponent, host);
    await settle();
    http.expectOne(query['overdue'] ? `${invoicesUrl}?overdue=true` : invoicesUrl).flush([unpaid, partlyPaid]);
    http.expectOne(x => x.url === '/api/v1/clients').flush(page([{ id: 'c1', coachId: 'k1', name: 'Mona' }]));
    http.expectOne(x => x.url.endsWith('/currencies')).flush(page([
      { id: 'usd', code: 'USD', name: 'Dollar', isActive: true }, { id: 'old', code: 'OLD', name: 'Retired', isActive: false }]));
    http.expectOne(x => x.url.endsWith('/payment-accounts')).flush(page([{ id: 'bank', name: 'Main bank', isActive: true }]));
    http.expectOne(x => x.url.endsWith('/packages')).flush(page([{ id: 'pk', nameEn: 'Gold', isActive: true }]));
    await settle();
  }
  const button = (label: string, within: ParentNode = host) =>
    [...within.querySelectorAll('button')].find(x => x.textContent?.trim() === label) as HTMLButtonElement;
  const dialog = () => host.querySelector('[role=dialog]') as HTMLElement;
  async function set(name: string, value: string): Promise<void> {
    const field = dialog().querySelector(`[name=${name}]`) as HTMLInputElement;
    field.value = value;
    field.dispatchEvent(new Event(field.tagName === 'SELECT' ? 'change' : 'input'));
    await settle();
  }

  it('shows names instead of IDs, and says so when the client has moved on', async () => {
    await bootstrap();
    const rows = [...host.querySelectorAll('tbody tr')].map(x => x.textContent ?? '');
    expect(rows[0]).toContain('Mona');
    expect(rows[0]).toContain('100.00 USD');
    expect(rows[1]).toContain('Former client');
  });

  it('opens on the overdue invoices from the dashboard, and shows all when unticked', async () => {
    await bootstrap({ overdue: 'true' });
    const box = host.querySelector('[name=filterOverdue]') as HTMLInputElement;
    expect(box.checked).toBe(true);
    box.click();
    await settle();
    http.expectOne(invoicesUrl).flush([]);
    await settle();
    expect(host.textContent).toContain('No invoices yet.');
  });

  it('issues an invoice from pickers, for the oldest period without an invoice, with refunded ones last', async () => {
    await bootstrap();
    button('Issue invoice').click();
    await settle();
    expect(dialog().textContent).not.toContain('Retired');
    await set('client', 'c1');
    http.expectOne('/api/v1/clients/c1').flush({ subscriptions: [{ id: 's1', packageId: 'pk', startDate: '2026-01-01', endDate: '2026-12-31',
      price: 50, currencyId: 'old', unbilledPeriods: [1, 2], refundedPeriods: [0], renewals: [
        { sequenceNumber: 2, price: 80, currencyId: 'old', previousEndDate: '2026-08-31', newEndDate: '2026-12-31' },
        { sequenceNumber: 1, price: 60, currencyId: 'usd', previousEndDate: '2026-04-30', newEndDate: '2026-08-31' }] }] });
    await settle();
    await set('subscription', 's1');
    expect([...dialog().querySelectorAll('[name=period] option')].map(x => x.textContent?.trim().split(' · ').filter((_, i) => i !== 1).join())).toEqual(['Renewal 1', 'Renewal 2', 'Original sale,refunded']);
    button('Issue invoice', dialog()).click();
    const request = http.expectOne(invoicesUrl);
    expect(request.request.body).toEqual({ clientId: 'c1', subscriptionId: 's1', currencyId: 'usd', total: 60, dueAt: null, billedPeriod: 1 });
    request.flush(unpaid);
    http.expectOne(invoicesUrl).flush([unpaid]);
    await settle();
    expect(dialog()).toBeNull();
    expect(host.textContent).toContain('Invoice issued.');
  });

  it('records a refund of at most what is left, with a reason', async () => {
    await bootstrap();
    button('Payments: 1').click();
    await settle();
    expect(host.textContent).toContain('Paid twice');
    button('Refund').click();
    await settle();
    const submit = () => button('Record refund', dialog());
    expect(submit().disabled).toBe(true);
    await set('reason', 'Cancelled');
    await set('amount', '31');
    expect(submit().disabled).toBe(true);
    await set('amount', '30');
    submit().click();
    const request = http.expectOne(`${invoicesUrl}/payments/p1/refunds`);
    expect(request.request.body).toEqual({ amount: 30, reason: 'Cancelled' });
    request.flush({ detail: 'Try again.' }, { status: 409, statusText: 'Conflict' });
    await settle();
    // The refusal shows inside the dialog, which stays open with what was typed.
    expect(dialog().querySelector('.form-error')?.textContent).toBe('Try again.');
  });

  it('records a payment for the balance', async () => {
    await bootstrap();
    button('Record payment').click();
    await settle();
    await set('account', 'bank');
    button('Record payment', dialog()).click();
    const request = http.expectOne(`${invoicesUrl}/i1/payments`);
    expect(request.request.body).toEqual({ paymentAccountId: 'bank', amount: 100, reference: null });
    request.flush(unpaid);
    http.expectOne(invoicesUrl).flush([]);
  });

  it('voids an invoice only after confirmation', async () => {
    await bootstrap();
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false);
    button('Void').click();
    http.expectNone(`${invoicesUrl}/i1/void`);
    confirm.mockReturnValue(true);
    button('Void').click();
    http.expectOne(`${invoicesUrl}/i1/void`).flush(null);
    http.expectOne(invoicesUrl).flush([]);
  });
});
