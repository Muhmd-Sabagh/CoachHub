import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { PlanCopyComponent } from './plan-copy.component';

const settle = () => new Promise<void>(resolve => setTimeout(resolve, 20));

describe('PlanCopyComponent', () => {
  beforeEach(() => TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] }));

  it('asks for the client and dates instead of taking them from the original', async () => {
    const fixture = TestBed.createComponent(PlanCopyComponent);
    fixture.componentRef.setInput('plan', { id: 'p', planType: 'Workout', nameEn: 'Upper lower', clientId: 'c1', createdAt: '' });
    fixture.componentRef.setInput('clients', [{ id: 'c1', name: 'Mona', email: null }, { id: 'c2', name: 'Omar', email: null }]);
    const copied = vi.fn();
    fixture.componentInstance.copied.subscribe(copied);
    fixture.autoDetectChanges();
    await settle();
    const root: HTMLElement = fixture.nativeElement;
    const field = (name: string) => root.querySelector(`[name=${name}]`) as HTMLInputElement;
    expect(field('copyName').value).toBe('Upper lower Copy');
    expect(field('copyClient').value).toBe('');

    fixture.componentInstance.clientId.set('c2');
    fixture.componentInstance.startDate.set('2027-01-04');
    await settle();
    (root.querySelector('.button-primary') as HTMLButtonElement).click();
    const request = TestBed.inject(HttpTestingController).expectOne('/api/v1/workout-plans/p/copies');
    expect(request.request.body).toEqual({ nameEn: 'Upper lower Copy', nameAr: null, clientId: 'c2', startDate: '2027-01-04', endDate: null });
    request.flush({});
    expect(copied).toHaveBeenCalled();
  });
});
