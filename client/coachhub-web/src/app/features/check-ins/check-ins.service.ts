import { HttpClient } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { enumLabelKey } from '../../core/i18n/enum-labels';
import { I18nService } from '../../core/i18n/i18n.service';
import { environment } from '../../../environments/environment';
import { PagedResult } from '../../shared/models/paged-result';

export type CheckInStatus = 'AwaitingReview' | 'Approved' | 'ChangesRequested';
export type CheckInDueState = 'Upcoming' | 'Pending' | 'Overdue';
export type Weekday = 'Sunday' | 'Monday' | 'Tuesday' | 'Wednesday' | 'Thursday' | 'Friday' | 'Saturday';
export type AdherenceArea = 'Nutrition' | 'Workout' | 'CheckIn' | 'Steps' | 'Water' | 'Sleep';

export const weekdays: Weekday[] = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday'];

export interface CheckInSchedule {
  clientId: string;
  formDefinitionId: string;
  formName: string;
  intervalWeeks: number;
  dueWeekday: Weekday;
  startsOn: string;
  nextDueOn: string | null;
  opensOn: string | null;
  state: CheckInDueState | null;
}
export interface CheckInScheduleInput { formDefinitionId: string; intervalWeeks: number; dueWeekday: Weekday; startsOn?: string | null; }
export interface CheckInSummary {
  id: string;
  clientId: string;
  clientName: string;
  formDefinitionId: string;
  formName: string;
  dueOn: string;
  submittedAt: string;
  isLate: boolean;
  status: CheckInStatus;
  submissionCount: number;
  replyCount: number;
}
export interface CheckInDue { clientId: string; clientName: string; dueOn: string; state: CheckInDueState; daysOverdue: number; }
export interface CheckInReply { id: string; text: string; authorName: string | null; createdAt: string; }
export interface CheckInSubmission { formSubmissionId: string; submittedAt: string; isLate: boolean; }
export interface CheckInAnswer { id: string; questionStableKey: string; questionText: string; questionType: string; valueJson: string; mediaId?: string | null; choiceLabels?: string[] | null; }
export interface CheckInDetail {
  checkIn: CheckInSummary;
  answers: CheckInAnswer[];
  submissions: CheckInSubmission[];
  replies: CheckInReply[];
  privateNotes: string | null;
  reviewedAt: string | null;
}
/** What the coach compares a check-in with (P24). Answers are matched by the question's stable key, across form versions. */
export interface CheckInContext {
  previousCheckInId: string | null;
  previousCheckInOn: string | null;
  weight: { changeSincePrevious: number | null; points: { date: string; value: number }[] };
  adherence: Adherence | null;
  previousAnswers: { questionStableKey: string; valueJson: string; mediaId: string | null; externalMediaUrl: string | null; choiceLabels?: string[] | null }[];
}
export interface MyCheckIn {
  id: string;
  formDefinitionId: string;
  formName: string;
  dueOn: string;
  submittedAt: string;
  isLate: boolean;
  status: CheckInStatus;
  submissions: CheckInSubmission[];
  replies: CheckInReply[];
  answers: CheckInAnswer[];
}
export interface MyCheckIns { schedule: CheckInSchedule | null; resubmitCheckInId: string | null; history: MyCheckIn[]; }
export interface CheckInAdherence { due: number; completed: number; late: number; percent: number | null; }
export interface Adherence {
  from: string;
  to: string;
  areas: { area: AdherenceArea; percent: number | null; weight: number }[];
  overallPercent: number | null;
}

/**
 * The check-in workflow (§28–§30): coaches schedule, review and reply under /check-ins and
 * /clients/{id}/check-in-schedule; the client reads their own under /me/check-ins (they submit through /me/forms).
 */
@Injectable({ providedIn: 'root' })
export class CheckInsService {
  private readonly base = `${environment.apiBaseUrl}/check-ins`;
  constructor(private readonly http: HttpClient) {}

  /** Submitted check-ins; empty filters are left out (§50). */
  list(params: CheckInFilters & { clientId?: string; status?: CheckInStatus | ''; pageNumber?: number }) {
    const query: Record<string, string | number> = { pageNumber: params.pageNumber ?? 1 };
    for (const [key, value] of Object.entries(params)) {
      if (key !== 'pageNumber' && typeof value === 'string' && value.trim()) query[key] = value.trim();
    }
    return this.http.get<PagedResult<CheckInSummary>>(this.base, { params: query });
  }
  due(state: 'Pending' | 'Overdue', pageNumber = 1, searchTerm = '') {
    const query: Record<string, string | number> = { state, pageNumber };
    if (searchTerm.trim()) query['searchTerm'] = searchTerm.trim();
    return this.http.get<PagedResult<CheckInDue>>(`${this.base}/due`, { params: query });
  }
  get(id: string) {
    return this.http.get<CheckInDetail>(`${this.base}/${id}`);
  }
  context(id: string) {
    return this.http.get<CheckInContext>(`${this.base}/${id}/context`);
  }
  reply(id: string, text: string) {
    return this.http.post<CheckInDetail>(`${this.base}/${id}/replies`, { text });
  }
  notes(id: string, notes: string | null) {
    return this.http.put<CheckInDetail>(`${this.base}/${id}/notes`, { notes });
  }
  approve(id: string, message: string | null) {
    return this.http.post<CheckInDetail>(`${this.base}/${id}/approve`, { message });
  }
  requestChanges(id: string, message: string) {
    return this.http.post<CheckInDetail>(`${this.base}/${id}/request-changes`, { message });
  }

  /** 204 (no schedule) comes back as null. */
  schedule(clientId: string) {
    return this.http.get<CheckInSchedule | null>(`${environment.apiBaseUrl}/clients/${clientId}/check-in-schedule`);
  }
  setSchedule(clientId: string, input: CheckInScheduleInput) {
    return this.http.put<CheckInSchedule>(`${environment.apiBaseUrl}/clients/${clientId}/check-in-schedule`, input);
  }
  deleteSchedule(clientId: string) {
    return this.http.delete<void>(`${environment.apiBaseUrl}/clients/${clientId}/check-in-schedule`);
  }
  adherence(from: string, to: string, clientId?: string) {
    const url = clientId ? `${environment.apiBaseUrl}/clients/${clientId}/progress/adherence` : `${environment.apiBaseUrl}/me/progress/adherence`;
    return this.http.get<Adherence>(url, { params: { from, to } });
  }

  mine() {
    return this.http.get<MyCheckIns>(`${environment.apiBaseUrl}/me/check-ins`);
  }
  myCheckIn(id: string) {
    return this.http.get<MyCheckIn>(`${environment.apiBaseUrl}/me/check-ins/${id}`);
  }
}

/** The coach's search over submitted check-ins (§50): client name, form, due and sent dates (yyyy-MM-dd). */
export interface CheckInFilters {
  searchTerm?: string;
  formDefinitionId?: string;
  dueFrom?: string;
  dueTo?: string;
  submittedFrom?: string;
  submittedTo?: string;
}

/** "Every week on Sunday" / "Every 2 weeks on Friday", in the interface language. */
export function cadenceText(schedule: Pick<CheckInSchedule, 'intervalWeeks' | 'dueWeekday'>, i18n: I18nService): string {
  const key = enumLabelKey('weekday', schedule.dueWeekday);
  return i18n.translate('checkIn.cadence', { count: schedule.intervalWeeks, day: key ? i18n.translate(key) : schedule.dueWeekday });
}

/** An answer's value for reading: text, numbers and choices as written; yes/no and a photo in the interface language. */
export function answerText(answer: Pick<CheckInAnswer, 'valueJson' | 'mediaId' | 'choiceLabels'>, i18n: I18nService): string {
  if (answer.mediaId) return i18n.translate('checkIns.photo');
  try {
    // A choice reads as the client saw it, not as its stored value.
    const value = answer.choiceLabels ?? (JSON.parse(answer.valueJson) as unknown);
    if (Array.isArray(value)) return value.join(i18n.language() === 'ar' ? '، ' : ', ');
    if (typeof value === 'boolean') return i18n.translate(value ? 'form.yes' : 'form.no');
    return value === null || value === undefined ? '–' : String(value);
  } catch {
    return answer.valueJson;
  }
}
