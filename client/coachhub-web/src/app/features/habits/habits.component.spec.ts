import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { I18nService } from '../../core/i18n/i18n.service';
import { weekdays } from '../check-ins/check-ins.service';
import { ClientHabitsComponent } from './client-habits.component';
import { HabitEditorComponent } from './habit-editor.component';
import { Habit, HabitDayState } from './habits.service';
import { MyHabitsComponent } from './my-habits.component';

const day = (date: string, state: HabitDayState, value: number | null = null, target = 1) => ({ date, state, value, target });
const walk: Habit = {
  id: 'h1', kind: 'CheckOff', name: 'Walk', notes: null, unit: null, target: 1, weekdays, startsOn: '2027-01-02', endsOn: null, hasEnded: false, isTracked: false,
  progress: { currentStreak: 2, bestStreak: 2, doneDays: 2, recentPercent: 100, badges: [], recentDays: [day('2027-01-02', 'Done', 1), day('2027-01-03', 'Done', 1), day('2027-01-04', 'Open')] },
};
const read: Habit = {
  ...walk, id: 'h2', kind: 'Amount', name: 'Read', unit: 'pages', target: 10, weekdays: ['Monday', 'Friday'],
  progress: { ...walk.progress, recentDays: [day('2027-01-03', 'Missed', 4, 10), day('2027-01-04', 'Off', null, 10)] },
};
const steps: Habit = { ...walk, id: 'h3', kind: 'Steps', name: 'Move', target: 8000, isTracked: true, progress: { ...walk.progress, recentDays: [day('2027-01-04', 'Open', 6200, 8000)] } };
type Fixture = { nativeElement: HTMLElement };
const text = (fixture: Fixture) => fixture.nativeElement.textContent!.replace(/\s+/g, ' ');

describe('Habits (P32)', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    TestBed.inject(I18nService).setLanguage('en');
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http.verify(); vi.restoreAllMocks(); });

  async function mine(compact: boolean, habits: Habit[], access = 'Full') {
    const fixture = TestBed.createComponent(MyHabitsComponent);
    fixture.componentRef.setInput('compact', compact);
    fixture.detectChanges();
    if (!compact) http.expectOne('/api/v1/me/access').flush({ subscriptionStatus: 'Active', startsOn: null, endsOn: null, features: [{ feature: 'Progress', access }] });
    http.expectOne('/api/v1/me/habits').flush(habits);
    await fixture.whenStable();
    return fixture;
  }

  it('shows today’s habits on Home, marks one done and tells about a new badge', async () => {
    const fixture = await mine(true, [walk, read, steps]);
    expect(text(fixture)).toContain('Habits · 0/2');
    expect(text(fixture)).not.toContain('Read');
    expect(text(fixture)).toContain('6,200 of 8,000 steps');
    expect(fixture.nativeElement.querySelector('a[href="/app/progress?section=lifestyle"]')).not.toBeNull();

    const check = fixture.nativeElement.querySelector('button.check') as HTMLButtonElement;
    expect(check.getAttribute('aria-label')).toBe('Done: Walk');
    check.click();
    const request = http.expectOne({ method: 'PUT', url: '/api/v1/me/habits/h1/days/2027-01-04' });
    expect(request.request.body).toEqual({ value: 1 });
    request.flush({ ...walk, progress: { ...walk.progress, currentStreak: 3, badges: [{ days: 3, earnedOn: '2027-01-04' }], recentDays: [day('2027-01-04', 'Done', 1)] } });
    await fixture.whenStable();
    expect(text(fixture)).toContain('New badge: 3 days in a row!');
    expect(text(fixture)).toContain('Habits · 1/2');
  });

  it('shows nothing on Home without habits, and no buttons when progress is read-only', async () => {
    expect(text(await mine(true, [])).trim()).toBe('');
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({ providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
    expect((await mine(false, [walk, read], 'ReadOnly')).nativeElement.querySelector('button')).toBeNull();
  });

  it('records a forgotten day with its amount', async () => {
    const fixture = await mine(false, [read]);
    expect(fixture.nativeElement.querySelector('form')).toBeNull();
    (fixture.nativeElement.querySelector('button.day.Missed') as HTMLButtonElement).click();
    await fixture.whenStable();
    expect(text(fixture)).toContain('Sun 3 Jan · 4 of 10 pages');
    const input = fixture.nativeElement.querySelector('form input') as HTMLInputElement;
    input.value = '12';
    (fixture.nativeElement.querySelector('form button') as HTMLButtonElement).click();
    const request = http.expectOne('/api/v1/me/habits/h2/days/2027-01-03');
    expect(request.request.body).toEqual({ value: 12 });
    request.flush({ detail: 'The day is too far back to change.' }, { status: 400, statusText: 'Bad Request' });
    await fixture.whenStable();
    expect(text(fixture)).toContain('The day is too far back to change.');
  });

  it('lets the coach see, and give, habits', async () => {
    const list = TestBed.createComponent(ClientHabitsComponent);
    list.componentRef.setInput('clientId', 'c1');
    list.detectChanges();
    http.expectOne('/api/v1/clients/c1/habits').flush([read]);
    await list.whenStable();
    for (const part of ['An amount · 10 pages · Mon, Fri', 'Since 2 Jan 2027', '2 days in a row', 'Last 4 weeks: 100%']) expect(text(list)).toContain(part);
    // Used, so it is ended by its last day and not deleted.
    expect(list.nativeElement.querySelector('.danger')).toBeNull();

    const fixture = TestBed.createComponent(HabitEditorComponent);
    fixture.componentRef.setInput('clientId', 'c1');
    fixture.detectChanges();
    http.expectOne('/api/v1/clients/c1/progress/targets').flush({ effective: { steps: 9000, waterMl: null, sleepHours: null } });
    const editor = fixture.componentInstance;
    editor.name = ' Move '; editor.setKind('Steps'); editor.toggle('Sunday');
    expect(editor.target()).toBe(9000);
    editor.save();
    const request = http.expectOne({ method: 'POST', url: '/api/v1/clients/c1/habits' });
    expect(request.request.body).toEqual({
      kind: 'Steps', name: 'Move', notes: null, unit: null, target: 9000, weekdays: weekdays.slice(0, 6), startsOn: editor.today, endsOn: null,
    });
    request.flush({ errors: { target: ['A steps target is 100–100,000.'] } }, { status: 400, statusText: 'Bad Request' });
    await fixture.whenStable();
    expect(text(fixture)).toContain('A steps target is 100–100,000.');
  });
});
