import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { timeZoneInterceptor } from './time-zone.interceptor';

describe('timeZoneInterceptor', () => {
  beforeEach(() => TestBed.configureTestingModule({
    providers: [provideHttpClient(withInterceptors([timeZoneInterceptor])), provideHttpClientTesting()],
  }));
  afterEach(() => { TestBed.inject(HttpTestingController).verify(); vi.restoreAllMocks(); });

  it('sends the minutes ahead of UTC: 120 in Cairo in winter', () => {
    vi.spyOn(Date.prototype, 'getTimezoneOffset').mockReturnValue(-120);
    TestBed.inject(HttpClient).get('/api/v1/me/home').subscribe();
    const request = TestBed.inject(HttpTestingController).expectOne('/api/v1/me/home');
    expect(request.request.headers.get('X-Utc-Offset')).toBe('120');
    request.flush({});
  });

  it('leaves other hosts alone', () => {
    TestBed.inject(HttpClient).get('https://example.test/file').subscribe();
    const request = TestBed.inject(HttpTestingController).expectOne('https://example.test/file');
    expect(request.request.headers.has('X-Utc-Offset')).toBe(false);
    request.flush({});
  });
});
