import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { describe, expect, it } from 'vitest';
import { MessagesComponent } from './messages.component';

describe('MessagesComponent', () => {
  it('keeps the preview in the direction of its own language, apart from "You:"', async () => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
    const fixture = TestBed.createComponent(MessagesComponent);
    fixture.detectChanges();
    TestBed.inject(HttpTestingController).expectOne(x => x.url.endsWith('/conversations')).flush({
      items: [{ conversationId: 'v', clientId: 'c', clientName: 'Sam', lastMessageAt: null, lastMessagePreview: 'أهلاً، شكراً.', lastSender: 'Coach', unreadCount: 0 }],
      pageNumber: 1, pageSize: 20, totalCount: 1,
    });
    await fixture.whenStable();
    fixture.detectChanges();
    const preview = fixture.nativeElement.querySelector('.preview') as HTMLElement;
    expect(preview.querySelector('bdi')?.textContent).toBe('أهلاً، شكراً.');
    expect(preview.textContent).toContain('You:');
  });
});
