import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { I18nService } from '../../core/i18n/i18n.service';
import { CoachPlanDialogComponent } from './coach-plan-dialog.component';
import { CoachPlan, CoachPlanStatus, PlatformPlan, limitOf } from './coach-plans.service';
import { planNotice } from './plan-banner.component';

function plan(status: CoachPlanStatus, endsOn = '2027-01-10'): CoachPlan {
  return {
    status, usage: { activeClients: 3, storageBytes: 1048576 }, payments: [],
    subscription: {
      planId: 'p1', planNameEn: 'Basic', planNameAr: null, price: 450, currencyId: 'egp', currencyCode: 'EGP', billingMonths: 1, maxActiveClients: 30,
      storageGigabytes: null, isTrial: status === 'Trial', startsOn: '2026-12-01', endsOn, readOnlyFrom: '2027-01-17',
    },
  };
}

describe('Coach plans (P26)', () => {
  it('tells the coach a week before the end, when payment is due and when the workspace is read-only', () => {
    expect(planNotice(plan('Active'), '2027-01-02')).toBeNull();
    expect(planNotice(plan('Active'), '2027-01-03')).toBe('ending');
    expect(planNotice(plan('Trial'), '2027-01-09')).toBe('ending');
    expect(planNotice(plan('PastDue'), '2027-01-10')).toBe('due');
    expect(planNotice(plan('Ended'), '2027-01-17')).toBe('readOnly');
    expect(planNotice({ ...plan('None'), subscription: null }, '2027-01-17')).toBeNull();
  });

  it('sends an empty limit as no limit', () => {
    expect([limitOf(''), limitOf(null), limitOf(30)]).toEqual([null, null, 30]);
  });

  describe('the administrator’s dialog', () => {
    let http: HttpTestingController;
    beforeEach(() => {
      TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
      TestBed.inject(I18nService).setLanguage('en');
      http = TestBed.inject(HttpTestingController);
    });
    afterEach(() => http.verify());

    async function open(current: CoachPlan) {
      const fixture = TestBed.createComponent(CoachPlanDialogComponent);
      fixture.componentRef.setInput('coachId', 'c1');
      fixture.componentRef.setInput('name', 'Sam');
      fixture.componentRef.setInput('plans', [{ id: 'p2', nameEn: 'Pro', nameAr: null, price: 900, currencyId: 'usd', currencyCode: 'USD', billingMonths: 3, maxActiveClients: null, storageGigabytes: 5, isActive: true, coachCount: 0 } satisfies PlatformPlan]);
      fixture.detectChanges();
      http.expectOne('/api/v1/admin/coaches/c1/plan').flush(current);
      http.expectOne(x => x.url === '/api/v1/reference-data/currencies').flush({ items: [], pageNumber: 1, pageSize: 100, totalCount: 0, totalPages: 1 });
      await fixture.whenStable();
      return fixture;
    }

    it('records a payment for the coach’s own price and period', async () => {
      const fixture = await open(plan('PastDue'));
      const dialog = fixture.componentInstance;
      expect(fixture.nativeElement.textContent).toContain('Payment due');
      dialog.startPayment(dialog.plan()!);
      expect([dialog.payment.amount, dialog.payment.months]).toEqual([450, 1]);
      dialog.savePayment();
      const request = http.expectOne('/api/v1/admin/coaches/c1/plan/payments');
      expect(request.request.body).toEqual({ amount: 450, paidOn: dialog.today, months: 1, reference: null });
      request.flush(plan('Active', '2027-02-10'));
      expect([dialog.view(), dialog.plan()!.status]).toEqual(['overview', 'Active']);
    });

    it('fills in the terms of the chosen plan and keeps the end date', async () => {
      const dialog = (await open(plan('Active'))).componentInstance;
      dialog.startTerms(dialog.plan()!);
      dialog.choosePlan('p2');
      expect(dialog.terms).toMatchObject({ planId: 'p2', price: 900, currencyId: 'usd', billingMonths: 3, maxActiveClients: null, storageGigabytes: 5, endsOn: '2027-01-10' });
      dialog.saveTerms();
      const request = http.expectOne('/api/v1/admin/coaches/c1/plan');
      expect(request.request.method).toBe('PUT');
      request.flush({ detail: 'Choose an active plan.' }, { status: 400, statusText: 'Bad Request' });
      expect([dialog.view(), dialog.error()]).toEqual(['terms', 'Choose an active plan.']);
    });
  });
});
