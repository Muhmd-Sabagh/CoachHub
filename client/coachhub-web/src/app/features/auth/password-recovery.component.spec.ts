import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { afterEach, describe, expect, it } from 'vitest';
import { PasswordRecoveryComponent } from './password-recovery.component';

const settle = () => new Promise<void>(resolve => setTimeout(resolve, 20));
const refusal = { status: 400, statusText: 'Bad Request' };

describe('PasswordRecoveryComponent', () => {
  let http: HttpTestingController;
  let fixture: ComponentFixture<PasswordRecoveryComponent>;
  afterEach(() => http.verify());

  async function open(query: Record<string, string>): Promise<HTMLElement> {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([]),
      { provide: ActivatedRoute, useValue: { snapshot: { queryParamMap: convertToParamMap(query) } } }] });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(PasswordRecoveryComponent);
    fixture.autoDetectChanges();
    await settle();
    http.match(x => x.url.startsWith('/api/v1/branding/public')).forEach(x => x.flush({ brandName: 'CoachHub', logoUrl: null }));
    return fixture.nativeElement;
  }
  async function send(password: string): Promise<void> {
    fixture.componentInstance.password = password;
    fixture.componentInstance.submit();
    await settle();
  }

  it('lists every reason a password was refused', async () => {
    const page = await open({ email: 'mona@x.test', token: 't' });
    expect(page.textContent).toContain('At least 12 characters');
    expect((page.querySelector('[name=email]') as HTMLInputElement).readOnly).toBe(true);
    await send('weak');
    http.expectOne('/api/v1/auth/password-reset/complete').flush({ errors: { password: ['Too short.', 'No symbol.'] } }, refusal);
    await settle();
    expect([...page.querySelectorAll('.form-error li')].map(x => x.textContent)).toEqual(['Too short.', 'No symbol.']);
  });
  it('says a used link no longer works and offers a new one', async () => {
    const page = await open({ email: 'mona@x.test', token: 't' });
    await send('Strong-Passw0rd!');
    http.expectOne('/api/v1/auth/password-reset/complete').flush({ errors: { account: ['Invalid token.'] } }, refusal);
    await settle();
    expect(page.textContent).toContain('This link no longer works.');
    expect(page.querySelector('a[href="/forgot-password"]')).not.toBeNull();
  });
  it('welcomes an invited client and signs them in', async () => {
    const page = await open({ email: 'mona@x.test', token: 't', invite: '1' });
    expect(page.textContent).toContain('Welcome!');
    await send('Strong-Passw0rd!');
    http.expectOne('/api/v1/auth/password-reset/complete').flush(null);
    expect(http.expectOne('/api/v1/auth/login').request.body).toEqual({ login: 'mona@x.test', password: 'Strong-Passw0rd!' });
  });
  it('welcomes a coach the platform invited in their own words (P26)', async () => {
    const page = await open({ email: 'sam@x.test', token: 't', invite: 'coach' });
    expect(page.textContent).toContain('Your coaching workspace is ready');
    expect(page.textContent).not.toContain('Your coach invited you');
  });
});
