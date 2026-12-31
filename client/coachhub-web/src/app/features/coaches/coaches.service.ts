import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { environment } from '../../../environments/environment';
import { PagedResult } from '../../shared/models/paged-result';
import { queryParams } from '../../shared/services/query-params';
import { CoachPlanStatus } from '../coach-plans/coach-plans.service';
import { ReportsService } from '../reports/reports.service';

export interface Coach {
  id: string;
  displayName: string;
  isActive: boolean;
  createdAt: string;
  userId?: string | null;
  email?: string | null;
  userName?: string | null;
  /** Totals only (P25): an administrator never sees who the clients are. */
  clientCount: number;
  storageBytes: number;
  lastLoginAt: string | null;
  /** The coach has not chosen a password yet (P26). */
  invitationPending: boolean;
  planStatus: CoachPlanStatus;
  planNameEn: string | null;
  planNameAr: string | null;
  planEndsOn: string | null;
}

export interface CoachCreateInput { displayName: string; email: string; userName: string | null; planId: string | null; trialDays: number; }

/** Administrator management of coaches, the platform's tenants. */
@Injectable({ providedIn: 'root' })
export class CoachesService {
  private readonly url = `${environment.apiBaseUrl}/admin/coaches`;
  constructor(private readonly http: HttpClient, private readonly reports: ReportsService) {}
  list(query: { pageNumber?: number; pageSize?: number; searchTerm?: string; isActive?: boolean | ''; planStatus?: string }) {
    return this.http.get<PagedResult<Coach>>(this.url, { params: queryParams(query) });
  }
  /** Every coach with their totals, as CSV (§51). */
  export() { return this.reports.download(`${this.url}/export`, new HttpParams(), 'coaches.csv'); }
  create(input: CoachCreateInput) { return this.http.post<Coach>(this.url, input); }
  invite(id: string) { return this.http.post<Coach>(`${this.url}/${id}/invite`, null); }
  update(id: string, input: { displayName: string; isActive: boolean }) { return this.http.put<Coach>(`${this.url}/${id}`, input); }
}
