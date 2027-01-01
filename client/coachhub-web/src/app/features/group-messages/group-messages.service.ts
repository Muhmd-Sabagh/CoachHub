import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { environment } from '../../../environments/environment';
import { PagedResult } from '../../shared/models/paged-result';

export type GroupMessageStatus = 'Pending' | 'Sent' | 'NotSent';
export interface GroupMessage { id: string; text: string; createdAt: string; clientCount: number; sentCount: number; notSentCount: number; readCount: number; }
export interface GroupMessageRecipient { clientId: string; name: string; status: GroupMessageStatus; readAt: string | null; }

/** One message to many clients (P33): each gets it in their own chat. */
@Injectable({ providedIn: 'root' })
export class GroupMessagesService {
  private readonly url = `${environment.apiBaseUrl}/group-messages`;
  constructor(private readonly http: HttpClient) {}

  list(pageSize: number) { return this.http.get<PagedResult<GroupMessage>>(this.url, { params: new HttpParams().set('pageSize', pageSize) }); }
  recipients(id: string) { return this.http.get<GroupMessageRecipient[]>(`${this.url}/${id}/recipients`); }
  send(text: string, clientIds: string[]) { return this.http.post<GroupMessage>(this.url, { text, clientIds }); }
}
