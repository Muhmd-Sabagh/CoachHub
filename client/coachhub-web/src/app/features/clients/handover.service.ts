import { HttpClient } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { environment } from '../../../environments/environment';

export type OpenHandoverStatus = 'AwaitingClient' | 'AwaitingCoach';
export interface OfferedHandover {
  id: string; clientId: string; clientName: string; toCoachName: string; message: string | null; status: OpenHandoverStatus; offeredAt: string; expiresAt: string;
}
/** A client another coach offers me: a name and a note, nothing else until they move. */
export interface IncomingHandover { id: string; clientName: string; fromCoachName: string; message: string | null; offeredAt: string; expiresAt: string; }
export interface Handovers { offered: OfferedHandover[]; incoming: IncomingHandover[]; }
export interface MyHandover { id: string; fromCoachName: string; toCoachName: string; message: string | null; status: OpenHandoverStatus; expiresAt: string; }

/** Handing a client over to another coach (P29, D7): the client agrees first, then the new coach accepts. */
@Injectable({ providedIn: 'root' })
export class HandoverService {
  private readonly url = environment.apiBaseUrl;
  constructor(private readonly http: HttpClient) {}

  list() { return this.http.get<Handovers>(`${this.url}/handovers`); }
  offer(clientId: string, coachEmail: string, message: string | null) {
    return this.http.post<OfferedHandover>(`${this.url}/clients/${clientId}/handover`, { coachEmail, message });
  }
  cancel(clientId: string) { return this.http.delete<void>(`${this.url}/clients/${clientId}/handover`); }
  accept(id: string) { return this.http.post<{ clientId: string }>(`${this.url}/handovers/${id}/accept`, null); }
  decline(id: string) { return this.http.post<void>(`${this.url}/handovers/${id}/decline`, null); }

  /** The signed-in client's side. */
  mine() { return this.http.get<MyHandover[]>(`${this.url}/me/handovers`); }
  answerMine(id: string, agree: boolean) { return this.http.post<void>(`${this.url}/me/handovers/${id}/${agree ? 'accept' : 'decline'}`, null); }
}
