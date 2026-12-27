import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { CheckInsComponent } from './check-ins.component';

const summary = (id: string) => ({ id, clientId: 'c', clientName: 'Mona', formDefinitionId: 'f', formName: 'Weekly', dueOn: '2026-12-20',
  submittedAt: '2026-12-20T10:00:00Z', isLate: false, status: 'AwaitingReview', submissionCount: 1, replyCount: 0 });
const detail = (id: string) => ({ checkIn: summary(id), submissions: [], replies: [], privateNotes: null, reviewedAt: null, answers: [
  { id: 'a1', questionStableKey: 'sleep', questionText: 'How did you sleep?', questionType: 'ShortText', valueJson: '"Well"', mediaId: null },
  { id: 'a2', questionStableKey: 'new', questionText: 'Any pain?', questionType: 'ShortText', valueJson: '"No"', mediaId: null }] });

describe('CheckInsComponent review (P24)', () => {
  let fixture: ComponentFixture<CheckInsComponent>;
  let http: HttpTestingController;
  const text = () => (fixture.nativeElement as HTMLElement).textContent ?? '';

  beforeEach(async () => {
    TestBed.configureTestingModule({ imports: [CheckInsComponent], providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(CheckInsComponent);
    fixture.detectChanges();
    http.expectOne(x => x.url === '/api/v1/check-ins').flush({ items: [summary('k'), summary('n')], pageNumber: 1, pageSize: 20, totalCount: 2, totalPages: 1 });
    http.expectOne(x => x.url === '/api/v1/assessment-forms').flush({ items: [] });
    await fixture.whenStable();
  });
  afterEach(() => http.verify());

  async function review(index: number, id: string): Promise<void> {
    (fixture.nativeElement as HTMLElement).querySelectorAll<HTMLButtonElement>('tbody .link-button')[index].click();
    http.expectOne(`/api/v1/check-ins/${id}`).flush(detail(id));
    await fixture.whenStable();
  }

  it('shows the previous answer beside the question it belongs to, with weight and adherence since then', async () => {
    await review(0, 'k');
    http.expectOne('/api/v1/check-ins/k/context').flush({
      previousCheckInId: 'p', previousCheckInOn: '2026-12-13',
      weight: { changeSincePrevious: -0.8, points: [{ date: '2026-12-20', value: 81.2 }] },
      adherence: { from: '2026-12-14', to: '2026-12-20', overallPercent: 85, areas: [{ area: 'Workout', percent: 100, weight: 50 }, { area: 'Water', percent: null, weight: 50 }] },
      previousAnswers: [{ questionStableKey: 'sleep', valueJson: '"Badly"', mediaId: null, externalMediaUrl: null }],
    });
    await fixture.whenStable();
    const rows = [...(fixture.nativeElement as HTMLElement).querySelectorAll('.review tbody tr')].map(x => [...x.querySelectorAll('td')].map(y => y.textContent?.trim()));
    expect(rows).toEqual([['How did you sleep?', 'Well', 'Badly'], ['Any pain?', 'No', '–']]);
    expect(text()).toContain('−0.8');
    expect(text()).toContain('85%');
    expect(text()).not.toContain('Water');
  });

  it('leaves the previous column out on a first check-in, and never shows another check-in\'s context', async () => {
    await review(0, 'k');
    const late = http.expectOne('/api/v1/check-ins/k/context');
    await review(1, 'n');
    expect(late.cancelled).toBe(true);
    http.expectOne('/api/v1/check-ins/n/context').flush({ previousCheckInId: null, previousCheckInOn: null, weight: { changeSincePrevious: null, points: [] }, adherence: null, previousAnswers: [] });
    await fixture.whenStable();
    expect(text()).toContain('first check-in');
    expect((fixture.nativeElement as HTMLElement).querySelectorAll('.review thead th').length).toBe(2);
  });
});
