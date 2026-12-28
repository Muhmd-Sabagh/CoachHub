import { TestBed } from '@angular/core/testing';
import { describe, expect, it } from 'vitest';
import { StatusBadgeComponent } from './status-badge.component';

describe('StatusBadgeComponent', () => {
  function tone(value: string, success?: boolean): string {
    const fixture = TestBed.createComponent(StatusBadgeComponent);
    fixture.componentRef.setInput('value', value);
    if (success !== undefined) fixture.componentRef.setInput('success', success);
    fixture.detectChanges();
    return fixture.nativeElement.querySelector('.status-badge').className;
  }

  it('sets good, attention and problem statuses apart, and leaves the rest neutral', () => {
    expect(tone('OnTrack')).toContain('success');
    expect(tone('PartiallyPaid')).toContain('warning');
    expect(tone('CheckInOverdue')).toContain('danger');
    expect(tone('Inactive')).toContain('neutral');
  });

  it('follows an explicit success flag', () => {
    expect(tone('Anything', true)).toContain('success');
    expect(tone('Active', false)).toContain('neutral');
  });
});
