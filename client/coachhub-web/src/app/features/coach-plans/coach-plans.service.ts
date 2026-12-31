import { HttpClient } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { environment } from '../../../environments/environment';

export type CoachPlanStatus = 'None' | 'Trial' | 'Active' | 'PastDue' | 'Ended' | 'Suspended';
export const coachPlanStatuses: CoachPlanStatus[] = ['Trial', 'Active', 'PastDue', 'Ended', 'Suspended', 'None'];

/** What a plan costs and allows; an empty limit is no limit. */
export interface PlanTerms {
  price: number;
  currencyId: string;
  billingMonths: number;
  maxActiveClients: number | null;
  storageGigabytes: number | null;
}
export interface PlatformPlanInput extends PlanTerms { nameEn: string; nameAr: string | null; isActive: boolean; }
export interface PlatformPlan extends PlatformPlanInput { id: string; currencyCode: string; coachCount: number; }

export interface CoachSubscription extends PlanTerms {
  planId: string;
  planNameEn: string;
  planNameAr: string | null;
  currencyCode: string;
  isTrial: boolean;
  startsOn: string;
  /** The first day without the plan; full use goes on until `readOnlyFrom`. */
  endsOn: string;
  readOnlyFrom: string;
}
export interface CoachPayment {
  id: string;
  planNameEn: string;
  planNameAr: string | null;
  amount: number;
  currencyCode: string;
  paidOn: string;
  periodStart: string | null;
  periodEnd: string | null;
  reference: string | null;
  recordedAt: string;
  voidedAt: string | null;
  voidReason: string | null;
}
export interface CoachPlan {
  status: CoachPlanStatus;
  subscription: CoachSubscription | null;
  usage: { activeClients: number; storageBytes: number };
  payments: CoachPayment[];
}
export interface CoachSubscriptionInput extends PlanTerms { planId: string; isTrial: boolean; endsOn: string; }
export interface CoachPaymentInput { amount: number; paidOn: string; months: number; reference: string | null; }

/** What coaches pay the platform for (P26): the administrator's plans and records, and a coach's own plan. */
@Injectable({ providedIn: 'root' })
export class CoachPlansService {
  private readonly api = environment.apiBaseUrl;
  constructor(private readonly http: HttpClient) {}

  plans() { return this.http.get<PlatformPlan[]>(`${this.api}/admin/plans`); }
  createPlan(input: PlatformPlanInput) { return this.http.post<PlatformPlan>(`${this.api}/admin/plans`, input); }
  updatePlan(id: string, input: PlatformPlanInput) { return this.http.put<PlatformPlan>(`${this.api}/admin/plans/${id}`, input); }

  mine() { return this.http.get<CoachPlan>(`${this.api}/me/plan`); }

  of(coachId: string) { return this.http.get<CoachPlan>(this.coach(coachId)); }
  set(coachId: string, input: CoachSubscriptionInput) { return this.http.put<CoachPlan>(this.coach(coachId), input); }
  pay(coachId: string, input: CoachPaymentInput) { return this.http.post<CoachPlan>(`${this.coach(coachId)}/payments`, input); }
  voidPayment(coachId: string, paymentId: string, reason: string) {
    return this.http.post<CoachPlan>(`${this.coach(coachId)}/payments/${paymentId}/void`, { reason });
  }
  private coach(coachId: string) { return `${this.api}/admin/coaches/${coachId}/plan`; }
}

/** An empty number field is no limit. */
export function limitOf(value: number | null | ''): number | null {
  return value === null || value === '' ? null : Number(value);
}
