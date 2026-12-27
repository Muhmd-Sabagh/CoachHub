import { Named } from '../../core/i18n/i18n.service';

/** What the checks read of a plan in the editor. Workout plans have days, diet plans have variants. */
interface Food { foodItemId: string; mealOptionId?: string | null; }
interface Meal extends Named { foodItems: Food[]; options?: (Named & { id: string })[]; }
interface Alternative { title: string; options: { replacementFoodItemId: string | null; replacementMealId: string | null }[]; }
interface Variant extends Named { meals: Meal[]; replacementGroups: Alternative[]; }
interface Day extends Named { notes?: string | null; exercises: { exerciseId: string }[]; }
export interface CheckedPlan { variants?: Variant[]; days?: Day[]; }

export type MissingKey = 'plans.missingFood' | 'plans.missingAlternative' | 'plans.missingExercise';

/** The first row without a food or an exercise, and where it is, so the coach doesn't have to look for it. */
export function missingChoice(plan: CheckedPlan, name: (item: Named) => string): { key: MissingKey; place: string; row: number } | null {
  for (const variant of plan.variants ?? []) {
    for (const meal of variant.meals) {
      const row = meal.foodItems.findIndex(x => !x.foodItemId);
      if (row >= 0) return { key: 'plans.missingFood', place: `${name(variant)} · ${name(meal)}`, row: row + 1 };
    }
    for (const group of variant.replacementGroups) {
      const row = group.options.findIndex(x => !x.replacementFoodItemId && !x.replacementMealId);
      if (row >= 0) return { key: 'plans.missingAlternative', place: `${name(variant)} · ${group.title}`, row: row + 1 };
    }
  }
  for (const day of plan.days ?? []) {
    const row = day.exercises.findIndex(x => !x.exerciseId);
    if (row >= 0) return { key: 'plans.missingExercise', place: name(day), row: row + 1 };
  }
  return null;
}

/** Variants, meals, meal options and days with nothing in them. A day with a note may be meant that way. */
export function emptyParts(plan: CheckedPlan, name: (item: Named) => string): string[] {
  const variants = (plan.variants ?? []).flatMap(variant => {
    if (!variant.meals.some(x => x.foodItems.length)) return [name(variant)];
    return variant.meals.flatMap(meal => {
      const place = `${name(variant)} · ${name(meal)}`;
      if (!meal.foodItems.length) return [place];
      return (meal.options ?? []).filter(option => !meal.foodItems.some(x => x.mealOptionId === option.id)).map(option => `${place} · ${name(option)}`);
    });
  });
  return [...variants, ...(plan.days ?? []).filter(x => !x.exercises.length && !x.notes?.trim()).map(name)];
}
