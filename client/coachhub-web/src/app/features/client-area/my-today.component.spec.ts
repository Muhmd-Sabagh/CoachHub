import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { MyTodayComponent } from './my-today.component';

const settle = () => new Promise<void>(resolve => setTimeout(resolve, 20));
const training = {
  inProgress: null, sessions: [], week: { plannedSessions: 2, completedSessions: 1 },
  plan: { planId: 'p', nameEn: 'UL', nameAr: null, versionNumber: 1, suggestedDayId: 'lower', days: [
    { id: 'upper', nameEn: 'Upper', nameAr: null, exerciseCount: 5, setCount: 15 }, { id: 'lower', nameEn: 'Lower', nameAr: null, exerciseCount: 4, setCount: 12 }] },
};
const checkIns = { schedule: { formDefinitionId: 'f', formName: 'Weekly', nextDueOn: '2026-12-25', state: 'Overdue' }, history: [], resubmitCheckInId: null };

describe('MyTodayComponent (P24)', () => {
  let http: HttpTestingController;
  let root: HTMLElement;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  function show(features: { feature: string; access: string }[]): void {
    const fixture = TestBed.createComponent(MyTodayComponent);
    fixture.autoDetectChanges();
    root = fixture.nativeElement;
    http.expectOne('/api/v1/me/access').flush({ subscriptionStatus: 'Active', startsOn: null, endsOn: null, features });
  }
  const day = (part: string) => http.expectOne(x => x.url.startsWith(`/api/v1/me/${part}/days/`));

  it('leads to the overdue check-in and the next workout, and says when there is no diet plan', async () => {
    show([]);
    day('training').flush(training);
    day('nutrition').flush({ plan: null, entries: [], summary: { completedMeals: 0, plannedMeals: 0, isCompleted: false } });
    http.expectOne('/api/v1/me/check-ins').flush(checkIns);
    await settle();
    http.expectOne('/api/v1/me/habits').flush([]);
    await settle();
    const rows = [...root.querySelectorAll('a')];
    expect(rows.map(x => x.getAttribute('href'))).toEqual(['/app/forms/f', '/app/training', '/app/nutrition']);
    expect(rows[1].textContent).toContain('Lower');
    expect(rows[2].textContent).toContain('No diet plan for this day.');
  });

  it('leaves out a blocked feature and offers no action on a read-only one', async () => {
    show([{ feature: 'Nutrition', access: 'Blocked' }, { feature: 'Training', access: 'ReadOnly' }, { feature: 'Progress', access: 'Blocked' }]);
    http.expectNone(x => x.url.includes('/me/nutrition/'));
    day('training').flush(training);
    http.expectOne('/api/v1/me/check-ins').flush({ schedule: null, history: [], resubmitCheckInId: null });
    await settle();
    expect(root.querySelectorAll('a')).toHaveLength(1);
    expect(root.querySelector('.button')).toBeNull();
  });
});
