import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { afterEach, describe, expect, it } from 'vitest';
import { AuthService } from '../../core/auth/auth.service';
import { AccountsComponent } from './accounts.component';

const settle = () => new Promise<void>(resolve => setTimeout(resolve, 20));

describe('AccountsComponent (P25)', () => {
  afterEach(() => TestBed.inject(HttpTestingController).verify());

  it('switches off another administrator but never the account in use', async () => {
    const auth = { currentUser: () => ({ userId: 'me' }) } as unknown as AuthService;
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), { provide: AuthService, useValue: auth }] });
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(AccountsComponent);
    fixture.autoDetectChanges();
    const other = { id: 'other', email: 'o@x.test', userName: 'o', displayName: 'Other', isActive: true };
    http.expectOne('/api/v1/accounts').flush([{ ...other, id: 'me', displayName: 'Me' }, other]);
    await settle();

    const buttons = [...(fixture.nativeElement as HTMLElement).querySelectorAll<HTMLButtonElement>('tbody button')];
    expect(buttons).toHaveLength(1);
    buttons[0].click();
    const request = http.expectOne('/api/v1/accounts/other');
    expect(request.request.body).toEqual({ displayName: 'Other', isActive: false });
    request.flush({ ...other, isActive: false });
    http.expectOne('/api/v1/accounts').flush([]);
  });
});
