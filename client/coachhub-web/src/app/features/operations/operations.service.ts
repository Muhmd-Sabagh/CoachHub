import { HttpClient } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { environment } from '../../../environments/environment';
import { queryParams } from '../../shared/services/query-params';

/** Every account has exactly one role. Coach accounts are created on the Coaches page. */
export interface Account { id: string; email: string; userName: string; displayName: string; isActive: boolean; role: string; coachId?: string | null; clientId?: string | null; }
export type MessageChannel = 'Email' | 'WhatsApp';
export type DeliveryChannel = 'Download' | MessageChannel;
/** What a client was sent, kept as it was then (D4). */
export interface DeliveredPlan {
  id: string; planType: 'Diet' | 'Workout'; planName: string; versionNumber: number | null; channel: DeliveryChannel; deliveredAt: string;
}

/** Where a client is reached on a channel; empty when it is not on file. */
export const contactFor = (client: { email?: string | null; phone?: string | null }, channel: MessageChannel): string =>
  (channel === 'Email' ? client.email : client.phone) ?? '';

@Injectable({ providedIn: 'root' })
export class OperationsService {
  constructor(private readonly http: HttpClient) {}
  accounts() { return this.http.get<Account[]>(`${environment.apiBaseUrl}/accounts`); }
  createAccount(input: object) { return this.http.post<Account>(`${environment.apiBaseUrl}/accounts`, input); }
  schedule(input: object) { return this.http.post(`${environment.apiBaseUrl}/notifications`, input); }
  dispatch() { return this.http.post<{ sent: number }>(`${environment.apiBaseUrl}/notifications/dispatch`, {}); }
  deliveries(clientId: string) { return this.http.get<DeliveredPlan[]>(`${environment.apiBaseUrl}/plan-deliveries`, { params: queryParams({ clientId }) }); }
  deliver(input: object) { return this.http.post(`${environment.apiBaseUrl}/plan-deliveries`, input); }
}
