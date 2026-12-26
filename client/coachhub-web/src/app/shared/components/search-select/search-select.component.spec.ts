import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { FormsModule } from '@angular/forms';
import { beforeEach, describe, expect, it } from 'vitest';
import { SearchSelectComponent } from './search-select.component';

const settle = () => new Promise<void>(resolve => setTimeout(resolve, 20));

@Component({
  selector: 'app-search-select-host', standalone: true, imports: [FormsModule, SearchSelectComponent],
  template: `<app-search-select name="pick" [items]="items" [ngModel]="value()" (ngModelChange)="value.set($event)" label="Exercise" />`,
})
class HostComponent {
  readonly items = [
    { id: 'legacy', nameEn: 'Leg Press', nameAr: 'ضغط الأرجل' }, { id: 'triceps', nameEn: 'Triceps Pushdown', nameAr: null },
    ...Array.from({ length: 60 }, (_, i) => ({ id: `x${i}`, nameEn: `Exercise ${i}`, nameAr: null })),
  ];
  readonly value = signal<string | null>('legacy');
}

describe('SearchSelectComponent', () => {
  let host: HostComponent;
  let input: HTMLInputElement;
  let root: HTMLElement;
  const options = () => [...root.querySelectorAll('[role=option]')].map(x => x.textContent?.trim());
  const press = async (key: string) => { input.dispatchEvent(new KeyboardEvent('keydown', { key, cancelable: true })); await settle(); };
  const type = async (text: string) => { input.value = text; input.dispatchEvent(new Event('input')); await settle(); };

  beforeEach(async () => {
    const fixture = TestBed.createComponent(HostComponent);
    host = fixture.componentInstance;
    root = fixture.nativeElement;
    fixture.autoDetectChanges();
    await settle();
    input = root.querySelector('input')!;
  });

  it('shows the chosen name and lists everything when opened, a page at a time', async () => {
    expect(input.value).toBe('Leg Press');
    input.click();
    await settle();
    expect(options()).toHaveLength(50);
    expect(root.textContent).toContain('More matches: 12');
  });
  it('finds by words in any order and chooses with Enter', async () => {
    await type('push tri');
    expect(options()).toEqual(['Triceps Pushdown']);
    await press('Enter');
    expect(host.value()).toBe('triceps');
    expect(input.value).toBe('Triceps Pushdown');
  });
  it('finds by the Arabic name', async () => {
    for (const text of ['الأرجل', 'الارجل']) {
      await type(text);
      expect(options()).toEqual(['Leg Press']);
    }
  });
  it('keeps the choice on Escape or an unfinished search, and clears it with the text', async () => {
    await type('zzz');
    expect(root.textContent).toContain('No matches');
    await press('Escape');
    await type('zzz');
    input.dispatchEvent(new Event('blur'));
    await settle();
    expect(host.value()).toBe('legacy');
    expect(input.value).toBe('Leg Press');
    await type('');
    input.dispatchEvent(new Event('blur'));
    await settle();
    expect(host.value()).toBe('');
  });
});
