import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { beforeEach, describe, expect, it } from 'vitest';
import { MyHomeComponent } from './my-home.component';

describe('MyHomeComponent', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });

  const plan = (id: string, planType: string) => ({ id, planType, planName: planType, language: 'en', channel: 'Email', deliveredAt: '2027-01-02T00:00:00Z' });

  it('links each delivered plan to its screen unless the subscription blocks it, and says when an ended one ended', async () => {
    const fixture = TestBed.createComponent(MyHomeComponent);
    fixture.detectChanges();
    http.expectOne('/api/v1/me/access').flush({
      subscriptionStatus: 'Expired', startsOn: null, endsOn: '2027-01-08',
      features: [{ feature: 'Nutrition', access: 'ReadOnly' }, { feature: 'Training', access: 'Blocked' }],
    });
    http.expectOne('/api/v1/me/home').flush({
      client: { client: { name: 'Sam', subscriptionStatus: 'Expired', subscriptionEndsOn: '2027-01-08', endsSoon: false }, subscriptions: [] },
      invoices: [], deliveredPlans: [plan('1', 'Diet'), plan('2', 'Workout')],
    });
    await fixture.whenStable();

    const links = [...fixture.nativeElement.querySelectorAll('.plan a')].map((a: HTMLAnchorElement) => a.getAttribute('href'));
    expect(links).toEqual(['/app/nutrition']);
    expect(fixture.nativeElement.textContent).toContain('Ended on 8 Jan 2027');
  });
});
