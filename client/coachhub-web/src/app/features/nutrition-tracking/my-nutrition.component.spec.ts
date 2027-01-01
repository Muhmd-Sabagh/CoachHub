import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { MyNutritionComponent } from './my-nutrition.component';
import { isoDate } from './nutrition-tracking.service';

const settle = () => new Promise<void>(resolve => setTimeout(resolve, 20));
const macros = { calories: 100, protein: 1, carbohydrates: 1, fat: 1, fiber: 0 };
const food = (id: string, nameEn: string) => ({
  id, foodItemId: `f-${id}`, nameEn, nameAr: null, quantity: 100, foodUnitId: null, unitLabel: 'g', unitLabelAr: 'جم', totals: macros, alternativeCount: 1, notes: null,
});
const entry = (id: string, nameEn: string, source: string, rowId: string | null) => ({
  id, date: '', slot: 'Lunch', source, nameEn, nameAr: null, isCustom: false, foodItemId: 'x', quantity: 1, foodUnitId: null, unitLabel: 'g', unitLabelAr: null,
  nutrients: macros, plannedMealId: rowId && 'lunch', plannedMealFoodItemId: rowId, replacementOptionId: null, loggedAt: '',
});

describe('MyNutritionComponent', () => {
  let http: HttpTestingController;
  let root: HTMLElement;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  async function show(entries: unknown[], isLogged = false, access = 'Full'): Promise<void> {
    const fixture = TestBed.createComponent(MyNutritionComponent);
    fixture.autoDetectChanges();
    root = fixture.nativeElement;
    http.expectOne(`/api/v1/me/nutrition/days/${isoDate(new Date())}`).flush({
      date: isoDate(new Date()), entries,
      plan: { planId: 'p', nameEn: 'Cut', nameAr: null, versionNumber: 1, variantId: 'v', variants: [{ id: 'v', nameEn: 'Main', nameAr: null }],
        meals: [{ id: 'lunch', nameEn: 'Lunch', nameAr: null, type: 'Lunch', notes: null, chosenOptionId: 'b', totals: macros, isLogged,
          options: [{ id: 'a', nameEn: 'A', nameAr: null, totals: macros }, { id: 'b', nameEn: 'B', nameAr: null, totals: macros }],
          foods: [food('rice', 'Rice'), food('chicken', 'Chicken')] }] },
      summary: { target: null, planned: null, consumed: macros, remaining: null, plannedMeals: 1, completedMeals: 0, mealCompletionPercent: 0,
        adherencePercent: null, entryCount: entries.length, isCompleted: false },
    });
    http.expectOne('/api/v1/me/access').flush({ subscriptionStatus: 'Active', startsOn: null, endsOn: null, features: [{ feature: 'Nutrition', access }] });
    await settle();
  }
  const meal = () => root.querySelector('.meal-card')!;

  it('shows what was eaten instead of a food, and offers the rest of the meal', async () => {
    await show([entry('1', 'Potatoes', 'Swap', 'rice')]);
    expect(meal().querySelectorAll('.eaten')).toHaveLength(1);
    expect(meal().textContent).toContain('Ate instead: Potatoes');
    const button = meal().querySelector('.meal-top button') as HTMLButtonElement;
    expect(button.textContent?.trim()).toBe('Log the rest');
    button.click();
    http.expectOne(x => x.method === 'POST' && x.url.endsWith('/meals/lunch/log')).flush({});
    http.match(() => true).forEach(x => x.flush({}));
  });

  it('says when the diary still holds another option of the meal', async () => {
    await show([entry('1', 'Yogurt', 'Planned', 'other-option-row')]);
    expect(meal().textContent).toContain('another option');
    expect(meal().querySelector('.meal-top button')?.textContent?.trim()).toBe('Log meal');
  });

  it('offers no logging when the subscription is read-only', async () => {
    await show([], false, 'ReadOnly');
    expect(meal().querySelector('.meal-top button')).toBeNull();
    expect(root.querySelector('.add-food')).toBeNull();
  });

  it('says when a search finds no food', async () => {
    await show([]);
    const input = root.querySelector('.search-row input') as HTMLInputElement;
    input.value = 'oil';
    input.dispatchEvent(new Event('input'));
    await settle();
    (root.querySelector('.search-row button') as HTMLButtonElement).click();
    http.expectOne(x => x.url.endsWith('/foods')).flush({ items: [], pageNumber: 1, pageSize: 20, totalCount: 0 });
    await settle();
    expect(root.querySelector('.add-food [role=status]')?.textContent).toContain('No food found for “oil”');
  });
});
