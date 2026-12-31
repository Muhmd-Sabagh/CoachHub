import { HttpClient } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { environment } from '../../../environments/environment';

export interface AdministratorAccount { id: string; email: string; userName: string; displayName: string; isActive: boolean; }
export interface AccountInput { email: string; userName: string | null; displayName: string; password: string | null; }

/** The administrators' own logins (P25). Coaches get theirs on the Coaches page, clients through their coach's invitation. */
@Injectable({ providedIn: 'root' })
export class AccountsService {
  private readonly url = `${environment.apiBaseUrl}/accounts`;
  constructor(private readonly http: HttpClient) {}
  list() { return this.http.get<AdministratorAccount[]>(this.url); }
  create(input: AccountInput) { return this.http.post<AdministratorAccount>(this.url, input); }
  update(id: string, input: { displayName: string; isActive: boolean }) { return this.http.put<AdministratorAccount>(`${this.url}/${id}`, input); }
}
