import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { AccessBannerComponent, MyAccessService, restrictionText } from '../client-area/access-banner.component';
import { I18nService } from '../../core/i18n/i18n.service';
import { ClientsService } from '../clients/clients.service';
import { SubscriptionSettingsService, parsePresets } from './subscription-access.component';

describe('Subscriptions and access control (§47, §57)', () => {
  let settings: SubscriptionSettingsService;
  let access: MyAccessService;
  let clients: ClientsService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    settings = TestBed.inject(SubscriptionSettingsService);
    access = TestBed.inject(MyAccessService);
    clients = TestBed.inject(ClientsService);
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  it('reads and saves the access rules', () => {
    settings.get().subscribe();
    http.expectOne('/api/v1/settings/subscriptions').flush({ durationPresets: [1], rules: [] });
    settings.save({ durationPresets: [1, 6], rules: [{ status: 'Expired', feature: 'Chat', access: 'Blocked' }] }).subscribe();
    const put = http.expectOne('/api/v1/settings/subscriptions');
    expect(put.request.method).toBe('PUT');
    expect(put.request.body.rules[0]).toEqual({ status: 'Expired', feature: 'Chat', access: 'Blocked' });
  });

  it('suspends and resumes a subscription', () => {
    clients.suspendSubscription('c', 's', 'Payment late').subscribe();
    expect(http.expectOne('/api/v1/clients/c/subscriptions/s/suspend').request.body).toEqual({ reason: 'Payment late', resumesOn: null });
    // P22: an optional resume date.
    clients.suspendSubscription('c', 's', 'Travel', '2026-12-01').subscribe();
    expect(http.expectOne('/api/v1/clients/c/subscriptions/s/suspend').request.body).toEqual({ reason: 'Travel', resumesOn: '2026-12-01' });
    clients.resumeSubscription('c', 's').subscribe();
    expect(http.expectOne('/api/v1/clients/c/subscriptions/s/resume').request.method).toBe('POST');
    access.get().subscribe();
    http.expectOne('/api/v1/me/access').flush({ subscriptionStatus: 'Active', features: [] });
  });

  it('describes the restrictions and reads presets', () => {
    const i18n = TestBed.inject(I18nService);
    i18n.setLanguage('en');
    const expired = { subscriptionStatus: 'Expired' as const, startsOn: null, endsOn: null, features: [
      { feature: 'Nutrition' as const, access: 'ReadOnly' as const }, { feature: 'Chat' as const, access: 'Blocked' as const },
      { feature: 'Training' as const, access: 'ReadOnly' as const }, { feature: 'Files' as const, access: 'Full' as const },
    ] };
    expect(restrictionText(expired, i18n)).toBe('Read-only: Nutrition, Training. Not available: Chat.');
    i18n.setLanguage('ar');
    expect(restrictionText(expired, i18n)).toBe('للقراءة فقط: التغذية، التمارين. غير متاح: المحادثة.');
    i18n.setLanguage('en');
    expect(restrictionText({ subscriptionStatus: 'Active', startsOn: null, endsOn: null, features: [{ feature: 'Chat', access: 'Full' }] }, i18n)).toBeNull();
    // P26: the coach's own plan ended, whatever the client's subscription says.
    const banner = TestBed.createComponent(AccessBannerComponent).componentInstance;
    banner.access.set({ subscriptionStatus: 'Active', startsOn: null, endsOn: null, coachReadOnly: true, features: [{ feature: 'Chat', access: 'ReadOnly' }] });
    expect([banner.headline(), banner.message()]).toEqual(['Your coach’s workspace is read-only for now.', 'Read-only: Chat.']);
    expect(parsePresets(' 1, 3,6 ,12 ')).toEqual([1, 3, 6, 12]);
  });
});
