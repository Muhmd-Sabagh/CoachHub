import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { RouteReuseStrategy, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { ActivatedRoute } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { I18nService } from '../../core/i18n/i18n.service';
import { RecordRouteReuse } from '../../core/navigation/record-route-reuse';
import { AutomationEditorComponent } from './automation-editor.component';
import { AutomationsComponent } from './automations.component';
import { Automation, AutomationRun } from './automations.service';
import { ClientAutomationsComponent } from './client-automations.component';

const none = { text: null, planId: null, formDefinitionId: null, intervalWeeks: null, dueWeekday: null, target: null };
const list: Automation = {
  id: 'a1', name: 'Onboarding', isActive: true, startsForNewClients: true, runsAt: '09:00:00', clientCount: 2,
  steps: [
    { ...none, id: 's1', day: 1, kind: 'SendMessage', text: 'Hi {name}' },
    { ...none, id: 's2', day: 2, kind: 'GiveDietPlan', planId: 'gone' },
    { ...none, id: 's3', day: 7, kind: 'StartCheckIns', formDefinitionId: 'f1', intervalWeeks: 2, dueWeekday: 'Friday', target: { id: 'f1', nameEn: 'Weekly', nameAr: null } },
  ],
};
const run: AutomationRun = {
  id: 'r1', automationId: 'a1', name: 'Onboarding', status: 'Running', startedOn: '2027-01-01', createdAt: '2027-01-01T08:00:00Z', endedAt: null,
  steps: [
    { ...none, id: 'x1', day: 1, dueOn: '2027-01-01', kind: 'AskForm', status: 'Failed', problem: 'FormUnavailable', closedAt: '2027-01-01T09:00:00Z' },
    { ...none, id: 'x2', day: 3, dueOn: '2027-01-03', kind: 'SendMessage', text: 'Hello', status: 'Pending', problem: null, closedAt: null },
  ],
};
type Fixture = { nativeElement: HTMLElement };
const text = (fixture: Fixture) => fixture.nativeElement.textContent!;
const click = (fixture: Fixture, label: string) => [...fixture.nativeElement.querySelectorAll('button')].find(x => x.textContent!.trim() === label)!.click();
const page = (items: object[]) => ({ items, pageNumber: 1, pageSize: 100, totalCount: items.length, totalPages: 1 });

describe('Automatic steps (P31)', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    TestBed.inject(I18nService).setLanguage('en');
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http.verify(); vi.restoreAllMocks(); });

  it('lists what happens on each day, and says when a plan is gone', async () => {
    const fixture = TestBed.createComponent(AutomationsComponent);
    fixture.detectChanges();
    http.expectOne('/api/v1/automations').flush([list]);
    await fixture.whenStable();
    for (const part of ['At 09:00', '2 clients on it', 'Day 7', 'Weekly · Every 2 weeks on Friday', 'This plan template is gone']) expect(text(fixture)).toContain(part);
  });

  it('saves the steps with the fields the coach filled in', async () => {
    const fixture = TestBed.createComponent(AutomationEditorComponent);
    const saved = vi.fn();
    fixture.componentInstance.saved.subscribe(saved);
    fixture.detectChanges();
    http.expectOne(x => x.url === '/api/v1/saved-plans' && x.params.get('isAssigned') === 'false')
      .flush(page([{ id: 'd1', planType: 'Diet', nameEn: 'Starter' }, { id: 'w1', planType: 'Workout', nameEn: 'Gym' }]));
    http.expectOne(x => x.url === '/api/v1/assessment-forms').flush(page([
      { id: 'f1', name: 'Weekly', formType: 'CheckIn', isArchived: false }, { id: 'f2', name: 'Intake', formType: 'InitialAssessment', isArchived: false },
      { id: 'f3', name: 'Old', formType: 'InitialAssessment', isArchived: true }]));
    const editor = fixture.componentInstance;
    expect([editor.diets(), editor.workouts(), editor.forms(), editor.checkInForms()].map(x => x.map(y => y.id))).toEqual([['d1'], ['w1'], ['f2'], ['f1']]);
    editor.name = ' New '; editor.runsAt = '08:30';
    editor.add();
    editor.setKind(editor.steps()[1], 'StartCheckIns');
    editor.steps()[1].formDefinitionId = 'f1';
    editor.steps()[1].day = 7;
    editor.save();
    const request = http.expectOne({ method: 'POST', url: '/api/v1/automations' });
    const { target: _, ...empty } = none;
    expect(request.request.body).toEqual({
      name: 'New', isActive: true, startsForNewClients: true, runsAt: '08:30:00',
      steps: [
        { ...empty, day: 1, kind: 'SendMessage', text: 'Welcome, {name}! I’m glad you’re here.' },
        { ...empty, day: 7, kind: 'StartCheckIns', formDefinitionId: 'f1', intervalWeeks: 1, dueWeekday: 'Friday' },
      ],
    });
    request.flush({ detail: 'x', errors: { steps: ['Day 7: choose one of your published forms.'] } }, { status: 400, statusText: 'Bad Request' });
    await fixture.whenStable();
    expect(text(fixture)).toContain('Day 7: choose one of your published forms.');
    expect(saved).not.toHaveBeenCalled();
  });

  it('shows where a client is, tries a failed step again and offers only lists they are not on', async () => {
    const fixture = TestBed.createComponent(ClientAutomationsComponent);
    fixture.componentRef.setInput('clientId', 'c1');
    fixture.detectChanges();
    http.expectOne('/api/v1/automations').flush([list, { ...list, id: 'a2', name: 'Second month' }, { ...list, id: 'a3', name: 'Off', isActive: false }]);
    http.expectOne('/api/v1/clients/c1/automations').flush([run]);
    await fixture.whenStable();
    expect(text(fixture)).toContain('Did not run: the form is archived or gone');
    expect(fixture.componentInstance.available().map(x => x.id)).toEqual(['a2']);

    click(fixture, 'Try again');
    http.expectOne({ method: 'POST', url: '/api/v1/clients/c1/automations/r1/steps/x1/retry' }).flush({ detail: 'Moved on.' }, { status: 409, statusText: 'Conflict' });
    http.expectOne('/api/v1/clients/c1/automations').flush([{ ...run, status: 'Stopped', endedAt: '2027-01-02T00:00:00Z' }]);
    await fixture.whenStable();
    expect(text(fixture)).toContain('Moved on.');
    expect(text(fixture)).not.toContain('Try again');
    expect(text(fixture)).not.toContain('Stop these steps');
  });
});

describe('Opening another record from a notification', () => {
  it('builds the screen again for another id, but not for another tab', async () => {
    let opened = 0;
    @Component({ template: '' })
    class RecordScreen { readonly id: string | null; constructor(route: ActivatedRoute) { opened++; this.id = route.snapshot.paramMap.get('id'); } }
    TestBed.configureTestingModule({ providers: [provideRouter([{ path: 'clients/:id', component: RecordScreen }]), { provide: RouteReuseStrategy, useClass: RecordRouteReuse }] });
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/clients/a');
    await harness.navigateByUrl('/clients/a?tab=automations');
    expect(opened).toBe(1);
    expect((await harness.navigateByUrl('/clients/b', RecordScreen)).id).toBe('b');
  });
});
