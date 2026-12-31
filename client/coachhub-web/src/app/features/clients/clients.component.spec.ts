import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap } from '@angular/router';
import { describe, expect, it } from 'vitest';
import { AppModule } from '../../app-module';
import { ClientsComponent } from './clients.component';
import { Subscription } from './clients.service';

const settle = () => new Promise<void>(resolve => setTimeout(resolve, 20));
const mona = {
  id: 'c1', coachId: 'k', name: 'Mona', joinDate: '2026-01-01', subscriptionStatus: 'Active', isActive: true, subscriptionCount: 1, status: 'OnTrack',
  subscriptionEndsOn: '2027-01-02', endsSoon: true, lastActivityOn: '2026-12-10', isQuiet: true,
};

describe('Clients screen (P24)', () => {
  it('opens filtered from a dashboard link, flags the clients, and resets', async () => {
    TestBed.configureTestingModule({
      imports: [AppModule],
      providers: [provideHttpClient(), provideHttpClientTesting(),
        { provide: ActivatedRoute, useValue: { snapshot: { data: {}, queryParamMap: convertToParamMap({ endsSoon: 'true' }) } } }],
    });
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(ClientsComponent);
    fixture.autoDetectChanges();
    const list = http.expectOne(x => x.url === '/api/v1/clients');
    expect(list.request.params.get('endsSoon')).toBe('true');
    expect(list.request.params.has('quiet')).toBe(false);
    list.flush({ items: [mona], pageNumber: 1, pageSize: 10, totalCount: 1, totalPages: 1 });
    await settle();
    const row = (fixture.nativeElement as HTMLElement).querySelector('tbody tr')!.textContent!;
    expect(row).toContain('Ends 2 Jan 2027');
    expect(row).toContain('Ends soon');
    expect(row).toContain('Quiet');

    fixture.componentInstance.reset();
    expect(http.expectOne(x => x.url === '/api/v1/clients').request.params.has('endsSoon')).toBe(false);
  });

  it("opens the new client form from the dashboard's quick action", () => {
    TestBed.configureTestingModule({
      imports: [AppModule],
      providers: [provideHttpClient(), provideHttpClientTesting(), { provide: ActivatedRoute, useValue: { snapshot: { data: {}, queryParamMap: convertToParamMap({ action: 'new' }) } } }],
    });
    expect(TestBed.createComponent(ClientsComponent).componentInstance.editorOpen()).toBe(true);
  });

  it('fills a new sale and a renewal from the package, but never an existing sale', () => {
    TestBed.configureTestingModule({
      imports: [AppModule],
      providers: [provideHttpClient(), provideHttpClientTesting(), { provide: ActivatedRoute, useValue: { snapshot: { data: {}, queryParamMap: convertToParamMap({}) } } }],
    });
    const screen = TestBed.createComponent(ClientsComponent).componentInstance;
    screen.packages.set([{ id: 'gold', nameEn: 'Gold', isActive: true, defaultPrice: 900, defaultCurrencyId: 'egp', defaultDurationMonths: 3 }, { id: 'plain', nameEn: 'Plain', isActive: true }]);
    screen.addSubscription();
    screen.choosePackage('gold');
    expect(screen.subscription()).toMatchObject({ packageId: 'gold', price: 900, currencyId: 'egp', durationMonths: 3 });
    screen.choosePackage('plain');
    expect(screen.subscription()).toMatchObject({ packageId: 'plain', price: 900 });

    const sold = { id: 's', packageId: 'plain', startDate: '2026-01-01', durationMonths: 1, price: 50, currencyId: 'usd', renewalCount: 0 } as Subscription;
    screen.editSubscription(sold);
    screen.choosePackage('gold');
    expect(screen.subscription()).toMatchObject({ packageId: 'gold', price: 50, currencyId: 'usd', durationMonths: 1 });
    screen.openRenewal({ ...sold, packageId: 'gold' });
    expect(screen.renewal()).toMatchObject({ price: 900, currencyId: 'egp', durationMonths: 3 });
  });
});
