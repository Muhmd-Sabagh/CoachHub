import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { I18nService } from '../../core/i18n/i18n.service';
import { GroupMessagesComponent } from './group-messages.component';
import { GroupMessage } from './group-messages.service';

const client = (id: string, name: string, status = 'OnTrack', extra = {}) => ({ id, name, status, endsSoon: false, isQuiet: false, ...extra });
const clients = [client('c1', 'Mona'), client('c2', 'أحمد', 'CheckInOverdue'), client('c3', 'Omar', 'OnTrack', { isQuiet: true })];
const page = <T>(items: T[]) => ({ items, pageNumber: 1, pageSize: 100, totalCount: items.length, totalPages: 1 });
const sent: GroupMessage = { id: 'g1', text: 'Closed on Friday', createdAt: '2027-01-01T10:00:00Z', clientCount: 2, sentCount: 2, notSentCount: 0, readCount: 1 };

describe('One message to many clients (P33)', () => {
  let http: HttpTestingController;
  let fixture: ComponentFixture<GroupMessagesComponent>;
  beforeEach(async () => {
    TestBed.configureTestingModule({ providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    TestBed.inject(I18nService).setLanguage('en');
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(GroupMessagesComponent);
    fixture.detectChanges();
    http.expectOne(x => x.url === '/api/v1/clients' && x.params.get('isActive') === 'true').flush(page(clients));
    history([sent]);
    await fixture.whenStable();
  });
  afterEach(() => { fixture.destroy(); http.verify(); vi.useRealTimers(); vi.restoreAllMocks(); });

  const history = (items: GroupMessage[]) => http.expectOne(x => x.url === '/api/v1/group-messages' && x.method === 'GET').flush(page(items));
  const element = () => fixture.nativeElement as HTMLElement;
  const names = () => [...element().querySelectorAll('.clients .name')].map(x => x.textContent);
  const button = (label: string) => [...element().querySelectorAll('button')].find(x => x.textContent!.trim() === label)!;

  it('keeps the chosen clients while the list is filtered, and sends after a confirmation', async () => {
    const component = fixture.componentInstance;
    component.group.set('CheckInOverdue');
    component.toggleShown();
    component.group.set('All');
    component.search.set('احمد');
    await fixture.whenStable();
    expect(names()).toEqual(['أحمد']);
    component.search.set('mon');
    component.toggle('c1');
    component.text.set(' Hi {name} ');
    await fixture.whenStable();
    expect(names()).toEqual(['Mona']);

    const confirm = vi.spyOn(window, 'confirm').mockReturnValueOnce(false).mockReturnValue(true);
    button('Send to 2 clients').click();
    expect(confirm).toHaveBeenCalledWith('Send this message to 2 clients? It can’t be taken back.');
    http.expectNone(x => x.method === 'POST');
    button('Send to 2 clients').click();
    const request = http.expectOne(x => x.method === 'POST');
    expect(request.request.body).toEqual({ text: 'Hi {name}', clientIds: ['c2', 'c1'] });
    request.flush({ ...sent, id: 'g2' });
    history([sent]);
    await fixture.whenStable();
    expect(element().textContent).toContain('The message is on its way.');
    expect(button('Send').disabled).toBe(true);
  });

  it('shows groups of clients and everyone in them with one tick', async () => {
    fixture.componentInstance.group.set('Quiet');
    await fixture.whenStable();
    expect(names()).toEqual(['Omar']);
    expect(element().textContent).toContain('Everyone in this list (1)');
    fixture.componentInstance.toggleShown();
    expect([...fixture.componentInstance.chosen()]).toEqual(['c3']);
    fixture.componentInstance.toggleShown();
    expect(fixture.componentInstance.chosen().size).toBe(0);
  });

  it('tells who has read a message and reads the counts again while it is going out', async () => {
    button('Show clients').click();
    http.expectOne('/api/v1/group-messages/g1/recipients').flush([
      { clientId: 'c1', name: 'Mona', status: 'Sent', readAt: '2027-01-01T11:00:00Z' }, { clientId: 'c2', name: 'أحمد', status: 'Sent', readAt: null },
      { clientId: 'c3', name: 'Omar', status: 'NotSent', readAt: null }]);
    await fixture.whenStable();
    expect([...element().querySelectorAll('.recipients small')].map(x => x.textContent!.trim().replace(/Read .+/, 'Read'))).toEqual(['Read', 'Not read yet', 'Not sent']);
    button('Hide clients').click();

    vi.useFakeTimers();
    fixture.componentInstance.older();
    history([{ ...sent, sentCount: 0 }]);
    vi.advanceTimersByTime(1000);
    history([sent]);
    vi.advanceTimersByTime(120_000);
  });
});
