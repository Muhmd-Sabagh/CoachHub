import { describe, expect, it } from 'vitest';
import { CheckedPlan, emptyParts, missingChoice } from './plan-checks';

const name = (x: { nameEn: string }) => x.nameEn;
const rice = { foodItemId: 'rice' };
const diet = (meals: object[], replacementGroups: object[] = []) =>
  ({ variants: [{ nameEn: 'Rest day', meals, replacementGroups }] }) as unknown as CheckedPlan;

describe('plan checks', () => {
  it('names the row that has no food, alternative or exercise', () => {
    expect(missingChoice(diet([{ nameEn: 'Lunch', foodItems: [rice, { foodItemId: '' }] }]), name)).toEqual({ key: 'plans.missingFood', place: 'Rest day · Lunch', row: 2 });
    expect(missingChoice(diet([{ nameEn: 'Lunch', foodItems: [rice] }], [{ title: 'Swap', options: [{ replacementFoodItemId: null, replacementMealId: null }] }]), name))
      .toEqual({ key: 'plans.missingAlternative', place: 'Rest day · Swap', row: 1 });
    expect(missingChoice({ days: [{ nameEn: 'Push', exercises: [{ exerciseId: '' }] }] }, name)).toEqual({ key: 'plans.missingExercise', place: 'Push', row: 1 });
    expect(missingChoice(diet([{ nameEn: 'Lunch', foodItems: [rice] }]), name)).toBeNull();
  });

  it('lists what the client would see empty', () => {
    expect(emptyParts(diet([{ nameEn: 'Lunch', foodItems: [] }]), name)).toEqual(['Rest day']);
    const options = [{ id: 'a', nameEn: 'A' }, { id: 'b', nameEn: 'B' }];
    expect(emptyParts(diet([{ nameEn: 'Lunch', foodItems: [{ foodItemId: 'rice', mealOptionId: 'a' }], options }, { nameEn: 'Snack', foodItems: [] }]), name))
      .toEqual(['Rest day · Lunch · B', 'Rest day · Snack']);
    expect(emptyParts({ days: [{ nameEn: 'Push', exercises: [] }, { nameEn: 'Cardio', notes: 'Walk 30 minutes', exercises: [] }] }, name)).toEqual(['Push']);
  });
});
