import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { NO_ERRORS_SCHEMA } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { AuthService } from '../../core/auth/auth.service';
import { I18N_PIPES } from '../../shared/pipes/translate.pipe';
import { CatalogComponent } from './catalog.component';
import { CatalogItem } from './catalog.models';

const rice: CatalogItem = {
  id: 'rice', nameEn: 'Rice', isCustom: false, isChanged: true, isActive: true, foodCategoryId: 'c', baseUnit: 'Gram', servingSize: 100,
  caloriesPer100: 130, proteinPer100: 3, carbohydratesPer100: 28, fatPer100: 0,
  units: [{ id: 'cup', nameEn: 'cup', baseQuantity: 80, isDefault: true }, { id: 'bowl', nameEn: 'bowl', baseQuantity: 250, isDefault: false }],
};
const own: CatalogItem = { ...rice, id: 'own', nameEn: 'Granola', isCustom: true, isChanged: false };

function open(isAdmin: boolean) {
  TestBed.configureTestingModule({
    declarations: [CatalogComponent],
    imports: [FormsModule, ...I18N_PIPES],
    providers: [
      provideHttpClient(), provideHttpClientTesting(),
      { provide: ActivatedRoute, useValue: { snapshot: { data: { kind: 'foods' } } } },
      { provide: AuthService, useValue: { isAdmin: () => isAdmin } },
    ],
    schemas: [NO_ERRORS_SCHEMA],
  });
  const fixture = TestBed.createComponent(CatalogComponent);
  fixture.detectChanges();
  const http = TestBed.inject(HttpTestingController);
  http.match((r) => r.url.includes('reference-data')).forEach((r) => r.flush({ items: [{ id: 'c', nameEn: 'Grains' }] }));
  http.expectOne((r) => r.url === '/api/v1/nutrition/foods').flush({ items: [rice, own], pageNumber: 1, totalPages: 1, totalCount: 2 });
  fixture.detectChanges();
  const root = fixture.nativeElement as HTMLElement;
  const buttons = (within: Element) => [...within.querySelectorAll('button')].map((b) => b.textContent!.trim());
  const press = (within: Element, name: string) => {
    [...within.querySelectorAll('button')].find((b) => b.textContent!.trim() === name)!.click();
    fixture.detectChanges();
  };
  return { fixture, http, root, buttons, press, rows: [...root.querySelectorAll('tbody tr')] };
}

describe('CatalogComponent: default entries in a coach\'s workspace (P28)', () => {
  afterEach(() => vi.restoreAllMocks());

  it('lets a coach hide a default food or go back to it, and delete only their own', () => {
    vi.spyOn(window, 'confirm').mockReturnValue(true);
    const { http, buttons, press, rows } = open(false);
    expect(buttons(rows[0])).toEqual(['Edit', 'Hide', 'Back to default']);
    expect(rows[0].textContent).toContain('Changed by you');
    expect(buttons(rows[1])).toEqual(['Edit', 'Delete']);

    press(rows[0], 'Hide');
    const hide = http.expectOne('/api/v1/nutrition/foods/rice');
    expect(hide.request.body).toMatchObject({ nameEn: 'Rice', caloriesPer100: 130, isActive: false, units: [{ id: 'cup' }, { id: 'bowl' }] });
    press(rows[0], 'Back to default');
    expect(http.expectOne('/api/v1/nutrition/foods/rice/changes').request.method).toBe('DELETE');
  });

  it('keeps the default units while a coach edits', () => {
    const { root, press, rows } = open(false);
    press(rows[0], 'Edit');
    expect(root.querySelector('.modal-card')!.textContent).toContain('This is a default food.');
    const units = [...root.querySelectorAll('.nested-row')];
    expect(units.map((u) => !!u.querySelector('button'))).toEqual([false, true]);
  });

  it('leaves administrators with edit and delete', () => {
    const { buttons, press, root, rows } = open(true);
    expect(buttons(rows[0])).toEqual(['Edit', 'Delete']);
    press(rows[0], 'Edit');
    expect(root.querySelector('.modal-card')!.textContent).not.toContain('This is a default food.');
    expect([...root.querySelectorAll('.nested-row')].every((u) => !!u.querySelector('button'))).toBe(true);
  });
});
