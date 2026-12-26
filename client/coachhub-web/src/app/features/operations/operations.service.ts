import { HttpClient } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { environment } from '../../../environments/environment';

/** Every account has exactly one role. Coach accounts are created on the Coaches page. */
export interface Account { id: string; email: string; userName: string; displayName: string; isActive: boolean; role: string; coachId?: string | null; clientId?: string | null; }
export interface Notification { id: string; channel: string; recipient: string; subject: string; scheduledAt: string; status: string; attemptCount: number; lastError?: string; }

@Injectable({ providedIn: 'root' })
export class OperationsService {
  constructor(private readonly http: HttpClient) {}
  accounts() { return this.http.get<Account[]>(`${environment.apiBaseUrl}/accounts`); }
  createAccount(input: object) { return this.http.post<Account>(`${environment.apiBaseUrl}/accounts`, input); }
  notifications() { return this.http.get<Notification[]>(`${environment.apiBaseUrl}/notifications`); }
  schedule(input: object) { return this.http.post<Notification>(`${environment.apiBaseUrl}/notifications`, input); }
  dispatch() { return this.http.post<{ sent: number }>(`${environment.apiBaseUrl}/notifications/dispatch`, {}); }
  deliver(input: object) { return this.http.post(`${environment.apiBaseUrl}/plan-deliveries`, input); }
}
