import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { SubscriptionAccessComponent } from './subscription-access.component';

const url = '/api/v1/settings/subscriptions';
const rule = (feature: string, access: string, isDefault: boolean) => ({ status: 'Expired', feature, access, isDefault });

describe('Rules for clients without an active subscription (P29)', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });

  it("marks a coach's own choices and goes back to the platform's", async () => {
    vi.spyOn(window, 'confirm').mockReturnValue(true);
    const fixture = TestBed.createComponent(SubscriptionAccessComponent);
    fixture.componentRef.setInput('coach', true);
    fixture.detectChanges();
    http.expectOne(url).flush({ durationPresets: [1, 2], overdueSuspensionDays: 5, hasOwnRules: true, rules: [rule('Chat', 'Blocked', false), rule('Files', 'ReadOnly', true)] });
    await fixture.whenStable();
    const page = fixture.nativeElement as HTMLElement;
    expect(page.querySelectorAll('.own')).toHaveLength(1);
    expect(page.textContent).not.toContain('Restore defaults');

    [...page.querySelectorAll('button')].find(x => x.textContent!.includes('Use the platform defaults'))!.click();
    http.expectOne({ method: 'DELETE', url }).flush({ durationPresets: [1, 3], overdueSuspensionDays: null, hasOwnRules: false, rules: [rule('Chat', 'Full', true)] });
    await fixture.whenStable();
    expect(page.querySelectorAll('.own')).toHaveLength(0);
    expect(page.textContent).not.toContain('Use the platform defaults');
    expect(fixture.componentInstance.presets).toBe('1, 3');
  });

  it('gives the administrator the starting values without a coach\'s marks', async () => {
    const fixture = TestBed.createComponent(SubscriptionAccessComponent);
    fixture.detectChanges();
    http.expectOne(url).flush({ durationPresets: [1], rules: [rule('Chat', 'Blocked', false)] });
    await fixture.whenStable();
    expect(fixture.nativeElement.querySelector('.own')).toBeNull();
    expect(fixture.nativeElement.textContent).toContain('Every coach starts from these values');
  });
});
