import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentRef, Type } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { Client } from '../clients/clients.service';
import { AccountFormComponent } from './account-form.component';
import { PlanDeliveryComponent } from './plan-delivery.component';
import { ReminderFormComponent } from './reminder-form.component';

const settle = () => new Promise<void>(resolve => setTimeout(resolve, 20));
const page = (items: unknown[]) => ({ items, pageNumber: 1, pageSize: 100, totalCount: items.length, totalPages: 1 });
const clients = [
  { id: 'c1', name: 'Mona', email: 'mona@x.test', phone: '+201' }, { id: 'c2', name: 'Omar', email: null, phone: null },
] as Client[];

describe('Operations forms', () => {
  let http: HttpTestingController;
  let root: HTMLElement;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  async function show<T>(type: Type<T>, inputs: Record<string, unknown>): Promise<void> {
    const fixture: ComponentFixture<T> = TestBed.createComponent(type);
    const ref: ComponentRef<T> = fixture.componentRef;
    for (const [name, value] of Object.entries(inputs)) ref.setInput(name, value);
    fixture.autoDetectChanges();
    root = fixture.nativeElement;
    await settle();
  }
  const field = (name: string) => root.querySelector(`[name=${name}]`) as HTMLInputElement;
  const texts = (name: string) => [...field(name).querySelectorAll('option')].map(x => x.textContent?.trim());
  async function set(name: string, value: string): Promise<void> {
    const element = field(name);
    if (element.tagName === 'SELECT') {
      const select = element as unknown as HTMLSelectElement;
      select.selectedIndex = [...select.options].findIndex(x => x.value === value || x.textContent?.trim() === value);
      select.dispatchEvent(new Event('change'));
    } else { element.value = value; element.dispatchEvent(new Event('input')); }
    await settle();
  }
  const submit = () => (root.querySelector('form button.button-primary') as HTMLButtonElement);

  it('offers only clients without a login, and fills in their name and email', async () => {
    await show(AccountFormComponent, { clients, accounts: [{ id: 'a', clientId: 'c2' }] });
    expect(texts('client')).toEqual(['Select', 'Mona · mona@x.test']);
    expect(submit().disabled).toBe(true);
    await set('client', 'c1');
    submit().click();
    const request = http.expectOne('/api/v1/accounts');
    expect(request.request.body).toEqual({ email: 'mona@x.test', displayName: 'Mona', role: 'Client', userName: null, password: null, clientId: 'c1' });
    request.flush({}); await settle();
    expect(root.textContent).toContain('Account created.');
  });

  it('addresses a reminder to the chosen client on the chosen channel, at the local time', async () => {
    await show(ReminderFormComponent, { clients });
    await set('client', 'c1');
    expect(field('recipient').value).toBe('mona@x.test');
    await set('channel', 'WhatsApp');
    expect(field('recipient').value).toBe('+201');
    await set('subject', 'Hi'); await set('body', 'Text'); await set('scheduledAt', '2027-01-05T10:00');
    submit().click();
    const request = http.expectOne('/api/v1/notifications');
    expect(request.request.body).toEqual({ clientId: 'c1', channel: 'WhatsApp', recipient: '+201', subject: 'Hi', body: 'Text',
      scheduledAt: new Date(2027, 0, 5, 10).toISOString() });
    request.flush({}); await settle();
  });

  it('delivers a diet plan by name, version and variant', async () => {
    await show(PlanDeliveryComponent, { clients });
    await set('client', 'c1');
    http.expectOne(x => x.url === '/api/v1/saved-plans' && x.params.get('clientId') === 'c1')
      .flush(page([{ id: 'd1', planType: 'Diet', nameEn: 'Cut' }]));
    http.expectOne(x => x.url === '/api/v1/plan-deliveries' && x.method === 'GET').flush([]);
    await settle();
    await set('plan', 'd1');
    http.expectOne('/api/v1/diet-plans/d1/revisions').flush([
      { id: 'r2', versionNumber: 2, status: 'Active', isCurrent: true }, { id: 'r1', versionNumber: 1, status: 'Archived', isCurrent: false }]);
    // The current version is chosen; another one brings its own variants.
    http.expectOne('/api/v1/diet-plans/d1/revisions/2').flush({ variants: [{ id: 'v2', nameEn: 'Only' }] });
    await settle();
    expect(field('variant').value).toBe('v2');
    await set('version', '1 · Archived');
    http.expectOne('/api/v1/diet-plans/d1/revisions/1').flush({ variants: [{ id: 'v1a', nameEn: 'Training day' }, { id: 'v1b', nameEn: 'Rest day' }] });
    await settle();
    expect(submit().disabled).toBe(true);
    await set('variant', 'v1b');
    submit().click();
    const request = http.expectOne(x => x.method === 'POST');
    expect(request.request.body).toEqual({ clientId: 'c1', planType: 'Diet', planId: 'd1', versionNumber: 1, variantId: 'v1b', language: 'en',
      channel: 'Download', recipient: null });
    request.flush({});
    http.expectOne(x => x.method === 'GET').flush([{ id: 'x', planName: 'Cut', planType: 'Diet', versionNumber: 1, channel: 'Download', deliveredAt: '2026-12-26T10:00:00Z' }]);
    await settle();
    expect(root.querySelector('tbody')?.textContent).toContain('Cut');
  });

  it('says so when the client has no plans', async () => {
    await show(PlanDeliveryComponent, { clients });
    await set('client', 'c2');
    http.expectOne(x => x.url === '/api/v1/saved-plans').flush(page([]));
    http.expectOne(x => x.url === '/api/v1/plan-deliveries').flush([]);
    await settle();
    expect(root.textContent).toContain('This client has no plans.');
  });
});
