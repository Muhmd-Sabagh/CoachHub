import { HttpClient } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { environment } from '../../../environments/environment';
import { queryParams } from '../../shared/services/query-params';

/** Revenue (D6): payments settled in the period minus refunds recorded in it, per currency. */
interface RevenueLine {
  key: string;
  id?: string | null;
  label: string;
  currencyCode: string;
  payments: number;
  refunds: number;
  settled: number;
  refunded: number;
  net: number;
}

export interface CoachDashboard {
  from: string;
  to: string;
  asOf: string;
  clients: { total: number; active: number; inactive: number };
  statuses: Array<{ status: string; count: number }>;
  checkIns: { awaitingReview: number; due: number; overdue: number };
  expiredProgramCount: number;
  /** P24: subscriptions ending within the coach's days, and clients who recorded nothing for the coach's days. */
  endingSoonCount: number;
  quietCount: number;
  /** P24: what clients wrote that the coach has not read, and invoices past their due date, per currency. */
  unreadMessageCount: number;
  overdueInvoiceCount: number;
  overdueInvoices: Array<{ currencyId: string; currencyCode: string; count: number; balance: number }>;
  expiredPrograms: Array<{ clientId: string; clientName: string; kind: 'Diet' | 'Workout'; planId: string; planName: string; endedOn: string }>;
  /** One person's changes of the same kind to one client on one day are one item: `count` of them, the last one `at`. */
  recentActivity: Array<{ at: string; count: number; actor: string; actorKind: string; entityType: string; operation: string; clientId: string | null; clientName: string | null }>;
  revenue: RevenueLine[];
}

/** Counts only (P25): no client names and no money clients pay their coaches. Revenue is what coaches paid the platform (P26). */
export interface AdminDashboard {
  from: string;
  to: string;
  asOf: string;
  clients: number;
  coaches: number;
  activeCoaches: number;
  activeUsers: number;
  newUsers: { coaches: number; clients: number };
  storageBytes: number;
  plans: Array<{ status: string; count: number }>;
  plansEndingSoon: number;
  revenue: Array<{ currencyCode: string; payments: number; amount: number }>;
  userActivity: Array<{ date: string; activeUsers: number; changes: number }>;
  usage: { workoutsLogged: number; foodEntries: number; progressEntries: number; checkInsSent: number; chatMessages: number; filesShared: number; plansDelivered: number; formSubmissions: number };
}

@Injectable({ providedIn: 'root' })
export class DashboardService {
  constructor(private readonly http: HttpClient) {}

  /** The coach dashboard (§38). */
  coach(from: string, to: string) {
    return this.http.get<CoachDashboard>(`${environment.apiBaseUrl}/dashboard/coach`, { params: queryParams({ from, to }) });
  }

  /** The administrator dashboard (§48). */
  admin(from: string, to: string) {
    return this.http.get<AdminDashboard>(`${environment.apiBaseUrl}/dashboard/admin`, { params: queryParams({ from, to }) });
  }
}