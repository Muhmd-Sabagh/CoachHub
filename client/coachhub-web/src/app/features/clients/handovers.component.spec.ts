import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { MyHandoversComponent } from '../client-area/my-handovers.component';
import { HandoverDialogComponent } from './handover-dialog.component';
import { HandoversComponent } from './handovers.component';

const incoming = { id: 'h1', clientName: 'Mona', fromCoachName: 'Sara', message: 'Wants powerlifting', offeredAt: '2027-01-01T10:00:00Z', expiresAt: '2027-01-15T10:00:00Z' };
const offered = { id: 'h2', clientId: 'c2', clientName: 'Omar', toCoachName: 'Karim', message: null, status: 'AwaitingClient', offeredAt: '2027-01-01T10:00:00Z', expiresAt: '2027-01-15T10:00:00Z' };
const text = (fixture: { nativeElement: HTMLElement }) => fixture.nativeElement.textContent!;
const click = (fixture: { nativeElement: HTMLElement }, label: string) =>
  [...fixture.nativeElement.querySelectorAll('button')].find(x => x.textContent!.trim() === label)!.click();

describe('Handing a client over (P29)', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http.verify(); vi.restoreAllMocks(); });

  it('shows the coach both kinds of offers, cancels one and opens an accepted client', async () => {
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    const fixture = TestBed.createComponent(HandoversComponent);
    fixture.detectChanges();
    http.expectOne('/api/v1/handovers').flush({ offered: [offered], incoming: [incoming] });
    await fixture.whenStable();
    expect(text(fixture)).toContain('Wants powerlifting');
    expect(text(fixture)).toContain("Waiting for the client's answer.");

    click(fixture, 'Cancel the offer');
    http.expectOne({ method: 'DELETE', url: '/api/v1/clients/c2/handover' }).flush(null);
    http.expectOne('/api/v1/handovers').flush({ offered: [], incoming: [incoming] });
    await fixture.whenStable();
    expect(text(fixture)).not.toContain('Omar');

    click(fixture, 'Accept');
    http.expectOne({ method: 'POST', url: '/api/v1/handovers/h1/accept' }).flush({ clientId: 'c1' });
    expect(navigate).toHaveBeenCalledWith(['/clients', 'c1']);
  });

  it('keeps the message and reads the offers again when an answer is refused', async () => {
    const fixture = TestBed.createComponent(HandoversComponent);
    fixture.detectChanges();
    http.expectOne('/api/v1/handovers').flush({ offered: [], incoming: [incoming] });
    await fixture.whenStable();
    click(fixture, 'Accept');
    http.expectOne('/api/v1/handovers/h1/accept').flush({ detail: 'This handover is no longer open.' }, { status: 409, statusText: 'Conflict' });
    http.expectOne('/api/v1/handovers').flush({ offered: [], incoming: [] });
    await fixture.whenStable();
    expect(text(fixture)).toContain('This handover is no longer open.');
    expect(text(fixture)).not.toContain('Mona');
  });

  it('offers a client by the other coach\'s email', () => {
    const fixture = TestBed.createComponent(HandoverDialogComponent);
    fixture.componentRef.setInput('clientId', 'c2');
    fixture.componentRef.setInput('clientName', 'Omar');
    const done = vi.fn();
    fixture.componentInstance.offered.subscribe(done);
    fixture.componentInstance.coachEmail = ' karim@example.com ';
    fixture.componentInstance.save();
    const request = http.expectOne('/api/v1/clients/c2/handover');
    expect(request.request.body).toEqual({ coachEmail: 'karim@example.com', message: null });
    request.flush(offered);
    expect(done).toHaveBeenCalled();
  });

  it('asks the client before they agree, then waits for the new coach', async () => {
    const ask = vi.spyOn(window, 'confirm').mockReturnValueOnce(false).mockReturnValue(true);
    const mine = { id: 'h2', fromCoachName: 'Sara', toCoachName: 'Karim', message: null, status: 'AwaitingClient', expiresAt: offered.expiresAt };
    const fixture = TestBed.createComponent(MyHandoversComponent);
    fixture.detectChanges();
    http.expectOne('/api/v1/me/handovers').flush([mine]);
    await fixture.whenStable();
    click(fixture, 'Agree to move');
    http.expectNone('/api/v1/me/handovers/h2/accept');
    click(fixture, 'Agree to move');
    expect(ask).toHaveBeenCalledTimes(2);
    http.expectOne('/api/v1/me/handovers/h2/accept').flush(null);
    http.expectOne('/api/v1/me/handovers').flush([{ ...mine, status: 'AwaitingCoach' }]);
    await fixture.whenStable();
    expect(text(fixture)).toContain('You agreed.');
    expect(fixture.nativeElement.querySelector('button')).toBeNull();
  });
});
