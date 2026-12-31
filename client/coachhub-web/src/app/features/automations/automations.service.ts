import { HttpClient } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { environment } from '../../../environments/environment';
import { I18nService } from '../../core/i18n/i18n.service';
import { Weekday, cadenceText } from '../check-ins/check-ins.service';

export type AutomationStepKind = 'SendMessage' | 'AskForm' | 'GiveDietPlan' | 'GiveWorkoutPlan' | 'StartCheckIns';
export type AutomationRunStatus = 'Waiting' | 'Running' | 'Finished' | 'Stopped';
export type AutomationStepStatus = 'Pending' | 'Done' | 'Skipped' | 'Failed';
export type AutomationProblem = 'PlanMissing' | 'FormUnavailable' | 'AlreadyAnswered' | 'TooLate' | 'Unexpected';

export const stepKinds: AutomationStepKind[] = ['SendMessage', 'AskForm', 'GiveDietPlan', 'GiveWorkoutPlan', 'StartCheckIns'];

export interface AutomationStepInput {
  day: number; kind: AutomationStepKind; text: string | null; planId: string | null; formDefinitionId: string | null;
  intervalWeeks: number | null; dueWeekday: Weekday | null;
}
/** The plan or form of a step; null when it no longer exists or can't be used. */
export interface AutomationTarget { id: string; nameEn: string; nameAr: string | null; }
export interface AutomationStep extends AutomationStepInput { id: string; target: AutomationTarget | null; }
/** `runsAt` is "HH:mm:ss". */
export interface AutomationInput { name: string; isActive: boolean; startsForNewClients: boolean; runsAt: string; steps: AutomationStepInput[]; }
export interface Automation extends AutomationInput { id: string; clientCount: number; steps: AutomationStep[]; }
export interface AutomationRunStep {
  id: string; day: number; dueOn: string | null; kind: AutomationStepKind; text: string | null; intervalWeeks: number | null; dueWeekday: Weekday | null;
  target: AutomationTarget | null; status: AutomationStepStatus; problem: AutomationProblem | null; closedAt: string | null;
}
export interface AutomationRun {
  id: string; automationId: string; name: string; status: AutomationRunStatus; startedOn: string | null; createdAt: string; endedAt: string | null;
  steps: AutomationRunStep[];
}

/** What the step uses, in the coach's words: a message, a plan, a form or the check-in rhythm; '' when it is gone. */
export function stepDetail(step: Pick<AutomationStep, 'kind' | 'text' | 'target' | 'intervalWeeks' | 'dueWeekday'>, i18n: I18nService): string {
  if (step.kind === 'SendMessage') return step.text ?? '';
  if (!step.target) return '';
  const name = i18n.name(step.target);
  return step.kind === 'StartCheckIns' && step.intervalWeeks && step.dueWeekday
    ? `${name} · ${cadenceText({ intervalWeeks: step.intervalWeeks, dueWeekday: step.dueWeekday }, i18n)}` : name;
}

/** Automatic steps (P31): the coach's lists, and the clients who are on them. */
@Injectable({ providedIn: 'root' })
export class AutomationsService {
  private readonly url = `${environment.apiBaseUrl}/automations`;
  constructor(private readonly http: HttpClient) {}

  list() { return this.http.get<Automation[]>(this.url); }
  save(id: string | null, input: AutomationInput) {
    return id ? this.http.put<Automation>(`${this.url}/${id}`, input) : this.http.post<Automation>(this.url, input);
  }
  delete(id: string) { return this.http.delete<void>(`${this.url}/${id}`); }

  runs(clientId: string) { return this.http.get<AutomationRun[]>(this.client(clientId)); }
  start(clientId: string, automationId: string) { return this.http.post<void>(this.client(clientId), { automationId }); }
  stop(clientId: string, runId: string) { return this.http.post<void>(`${this.client(clientId)}/${runId}/stop`, null); }
  step(clientId: string, runId: string, stepId: string, action: 'skip' | 'retry') {
    return this.http.post<void>(`${this.client(clientId)}/${runId}/steps/${stepId}/${action}`, null);
  }
  private client(id: string) { return `${environment.apiBaseUrl}/clients/${id}/automations`; }
}
