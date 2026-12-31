import { FoodBaseUnit, FoodUnit } from '../plans/nutrition-math';

export interface CatalogItem {
  id: string;
  nameEn: string;
  nameAr?: string | null;
  foodCategoryId?: string;
  exerciseCategoryId?: string;
  /** Foods (§5): null for platform foods, the owning coach for custom foods. */
  coachId?: string | null;
  isCustom?: boolean;
  /** A default entry the coach changed for their own workspace (P28). */
  isChanged?: boolean;
  baseUnit?: FoodBaseUnit;
  baseUnitLabel?: string;
  pieceNameEn?: string | null;
  pieceNameAr?: string | null;
  servingSize?: number;
  caloriesPer100?: number;
  proteinPer100?: number;
  carbohydratesPer100?: number;
  fatPer100?: number;
  fiberPer100?: number | null;
  sugarPer100?: number | null;
  sodiumMgPer100?: number | null;
  units?: FoodUnit[];
  mediaId?: string | null;
  youTubeUrl?: string | null;
  /** Exercises: an uploaded video (P20), played through /media/{id}. */
  videoMediaId?: string | null;
  isActive: boolean;
  /** Exercises (§17). */
  difficulty?: ExerciseDifficulty | null;
  primaryMuscleGroupId?: string | null;
  secondaryMuscleGroupIds?: string[];
  equipmentIds?: string[];
  instructionsEn?: string | null;
  instructionsAr?: string | null;
  coachingCuesEn?: string | null;
  coachingCuesAr?: string | null;
  commonMistakesEn?: string | null;
  commonMistakesAr?: string | null;
}

export type ExerciseDifficulty = 'Beginner' | 'Intermediate' | 'Advanced';
export const exerciseDifficulties: ExerciseDifficulty[] = ['Beginner', 'Intermediate', 'Advanced'];
