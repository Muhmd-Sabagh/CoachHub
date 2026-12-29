import { Component, OnDestroy, OnInit, signal } from '@angular/core';
import { DomSanitizer, SafeResourceUrl } from '@angular/platform-browser';
import { finalize, forkJoin } from 'rxjs';
import { I18nService, Named } from '../../core/i18n/i18n.service';
import { emptyParts, missingChoice } from './plan-checks';
import { TranslationKey } from '../../core/i18n/translations';
import { emptyPage, PagedResult } from '../../shared/models/paged-result';
import { apiErrorMessage } from '../../shared/services/api-error';
import { allPages } from '../../shared/utilities/all-pages';
import { openFile, saveFile, showsPdf } from '../../shared/utilities/open-file';
import { CatalogItem } from '../catalog/catalog.models';
import {
  PrescribedSet,
  SetGroupType,
  formatTempo,
  groupLabels,
  nextSet,
  parseTempo,
  setTypes,
  summarizeSets,
  workoutBlocks,
} from './workout-math';
import { CatalogService } from '../catalog/catalog.service';
import { Client, ClientsService } from '../clients/clients.service';
import {
  NutritionFood,
  NutritionTotals,
  countedRows,
  difference,
  macroCalories,
  mealTypes,
  rowTotals,
  sumTotals,
} from './nutrition-math';
import {
  ActivityLevel,
  CalculatorStore,
  PlanType,
  PlanVersion,
  PlansService,
  SavedPlan,
  toEditorInput,
} from './plans.service';
const id = () => crypto.randomUUID();
@Component({
  selector: 'app-plans', templateUrl: './plans.component.html', standalone: false })
export class PlansComponent implements OnInit, OnDestroy {
  readonly page = signal<PagedResult<SavedPlan>>(emptyPage());
  readonly search = signal('');
  readonly clientSearch = signal('');
  readonly type = signal('');
  readonly loading = signal(false);
  readonly saving = signal(false);
  readonly error = signal('');
  readonly editorOpen = signal(false);
  readonly editorType = signal<PlanType>('Diet');
  readonly editingId = signal<string | null>(null);
  readonly editor = signal<any>(null);
  /** The version shown in the editor; archived versions open read-only (D4). */
  readonly version = signal<PlanVersion | null>(null);
  readonly currentVersionNumber = signal<number | null>(null);
  readonly history = signal<PlanVersion[]>([]);
  readonly historyOpen = signal(false);
  readonly clients = signal<Client[]>([]);
  readonly foods = signal<CatalogItem[]>([]);
  readonly exercises = signal<CatalogItem[]>([]);
  readonly copying = signal<SavedPlan | null>(null);
  /** The plan whose client is being chosen, and the choice. */
  readonly assigning = signal<SavedPlan | null>(null);
  readonly assigneeId = signal('');
  readonly pdfUrl = signal<SafeResourceUrl | null>(null);
  /** Phones often have no PDF viewer: the preview then offers the file instead of an empty frame. */
  readonly showsPdf = showsPdf();
  private pdfObjectUrl: string | null = null;
  private pdfFile: { blob: Blob; name: string } | null = null;
  readonly mealTypes = mealTypes;
  readonly activityLevels: ActivityLevel[] = ['Sedentary', 'LightlyActive', 'ModeratelyActive', 'VeryActive', 'ExtraActive'];
  readonly calculatorGoals = ['LoseWeight', 'Maintain', 'GainWeight'];
  /** Uses the coach's activity factors, deficit/surplus and g/kg defaults (§14, §49). */
  readonly calculator = signal({
    age: 30,
    sex: 'Male',
    weightKg: 75,
    heightCm: 175,
    activityLevel: 'ModeratelyActive' as ActivityLevel,
    goal: 'Maintain',
  });
  readonly targetsMessage = signal('');
  constructor(
    private data: PlansService,
    private clientData: ClientsService,
    private catalogs: CatalogService,
    readonly calc: CalculatorStore,
    private sanitizer: DomSanitizer,
    readonly i18n: I18nService,
  ) {}
  /** The editor's title: new or edit, diet or workout. */
  editorKey(): TranslationKey {
    return `plans.${this.editingId() ? 'editPlan' : 'newPlan'}.${this.editorType()}`;
  }
  /** A food's base unit in the interface language: g / ml, or the piece's name. */
  baseUnit(foodId: string | null): string {
    const food = foodId ? this.foods().find((x) => x.id === foodId) : undefined;
    if (!food) return this.i18n.translate('plans.unit');
    if (food.baseUnit === 'Piece') return this.i18n.name({ nameEn: food.pieceNameEn ?? food.baseUnitLabel ?? '', nameAr: food.pieceNameAr });
    return this.i18n.translate(food.baseUnit === 'Milliliter' ? 'unit.ml' : 'unit.g');
  }
  ngOnInit() {
    forkJoin({
      clients: allPages((pageNumber) => this.clientData.list({ pageNumber, pageSize: 100, isActive: true, sortBy: 'name' })),
      foods: allPages((pageNumber) => this.catalogs.list('foods', { pageNumber, pageSize: 100, isActive: true })),
      exercises: allPages((pageNumber) => this.catalogs.list('exercises', { pageNumber, pageSize: 100, isActive: true })),
    }).subscribe({
      next: (x) => {
        this.clients.set(x.clients);
        this.foods.set(x.foods);
        this.exercises.set(x.exercises);
      },
      error: (e) => this.error.set(apiErrorMessage(e)),
    });
    this.load();
  }
  ngOnDestroy() {
    if (this.pdfObjectUrl) URL.revokeObjectURL(this.pdfObjectUrl);
  }
  load(pageNumber = 1) {
    this.loading.set(true);
    this.data
      .list({
        pageNumber,
        pageSize: 10,
        planName: this.search().trim(),
        clientName: this.clientSearch().trim(),
        planType: this.type(),
      })
      .pipe(finalize(() => (this.loading.set(false))))
      .subscribe({ next: (x) => (this.page.set(x)), error: (e) => (this.error.set(apiErrorMessage(e))) });
  }
  reset() {
    this.search.set('');
    this.clientSearch.set('');
    this.type.set('');
    this.load();
  }
  get readOnly() {
    return !!this.version()?.isReadOnly;
  }
  create(type: PlanType) {
    this.error.set('');
    this.editorType.set(type);
    this.editingId.set(null);
    this.version.set(null);
    this.currentVersionNumber.set(null);
    this.historyOpen.set(false);
    this.editor.set(type === 'Diet' ? this.newDiet() : this.newWorkout());
    this.editorOpen.set(true);
  }
  edit(p: SavedPlan) {
    this.error.set('');
    this.editorType.set(p.planType);
    this.historyOpen.set(false);
    this.data.get(p.planType, p.id).subscribe({
      next: (x) => {
        this.editingId.set(p.id);
        this.show(x);
        this.editorOpen.set(true);
      },
      error: (e) => (this.error.set(apiErrorMessage(e))),
    });
  }
  /**
   * D4: the coach chooses how to save. "inPlace" updates the current version; "newVersion" archives
   * it (read-only from then on) and creates the next one. New plans start at version 1.
   */
  save(mode: 'inPlace' | 'newVersion' = 'inPlace') {
    const editingId = this.editingId();
    if (this.readOnly) return;
    if (this.hasInvalidTempo()) {
      this.error.set(this.i18n.translate('plans.tempoError'));
      return;
    }
    const name = (item: Named) => this.i18n.name(item);
    const missing = missingChoice(this.editor(), name);
    if (missing) {
      this.error.set(this.i18n.translate(missing.key, { place: missing.place, row: missing.row }));
      return;
    }
    const empty = this.editor().status === 'Active' ? emptyParts(this.editor(), name) : [];
    if (empty.length && !confirm(this.i18n.translate('plans.confirmEmpty', { parts: empty.map((x) => `• ${x}`).join('\n') }))) return;
    this.saving.set(true);
    this.error.set('');
    this.normalizeOrders();
    const request = !editingId
      ? this.data.create(this.editorType(), this.editor())
      : mode === 'newVersion'
        ? this.data.saveAsNewVersion(this.editorType(), editingId, this.editor())
        : this.data.saveInPlace(this.editorType(), editingId, this.editor());
    request.pipe(finalize(() => (this.saving.set(false)))).subscribe({
      next: () => {
        this.editorOpen.set(false);
        this.load();
      },
      error: (e) => (this.error.set(apiErrorMessage(e))),
    });
  }
  openHistory() {
    const editingId = this.editingId();
    if (!editingId) return;
    this.data.versions(this.editorType(), editingId).subscribe({
      next: (x) => {
        this.history.set(x);
        this.historyOpen.set(true);
      },
      error: (e) => (this.error.set(apiErrorMessage(e))),
    });
  }
  viewVersion(v: PlanVersion) {
    const editingId = this.editingId();
    if (!editingId) return;
    const request = v.isCurrent
      ? this.data.get(this.editorType(), editingId)
      : this.data.version(this.editorType(), editingId, v.versionNumber);
    request.subscribe({
      next: (x) => {
        this.show(x);
        this.historyOpen.set(false);
      },
      error: (e) => (this.error.set(apiErrorMessage(e))),
    });
  }
  backToCurrent() {
    const editingId = this.editingId();
    if (!editingId) return;
    this.data.get(this.editorType(), editingId).subscribe({
      next: (x) => this.show(x),
      error: (e) => (this.error.set(apiErrorMessage(e))),
    });
  }
  /** Brings an archived version back as the next version; the archive itself stays untouched. */
  restoreAsNewVersion() {
    const editingId = this.editingId();
    if (!editingId || !this.version()?.isReadOnly) return;
    this.saving.set(true);
    this.data
      .saveAsNewVersion(this.editorType(), editingId, { ...this.editor(), status: 'Active' })
      .pipe(finalize(() => (this.saving.set(false))))
      .subscribe({
        next: (x) => {
          this.show(x);
          this.load();
        },
        error: (e) => (this.error.set(apiErrorMessage(e))),
      });
  }
  previewVersion(v: PlanVersion, language = 'English') {
    const editingId = this.editingId();
    if (editingId) this.openPdf(this.editorType(), editingId, language, this.editor().nameEn, v.versionNumber);
  }
  private show(plan: any) {
    this.editor.set(toEditorInput(plan));
    this.version.set(plan.revision ?? null);
    this.currentVersionNumber.set(plan.currentVersionNumber ?? null);
  }
  startAssign(p: SavedPlan) {
    this.error.set('');
    this.assigneeId.set(p.clientId ?? '');
    this.assigning.set(p);
  }
  assign(p: SavedPlan) {
    this.saving.set(true);
    this.error.set('');
    this.data
      .assign(p.planType, p.id, this.assigneeId() || null)
      .pipe(finalize(() => this.saving.set(false)))
      .subscribe({
        next: () => {
          this.assigning.set(null);
          this.load();
        },
        error: (e) => this.error.set(apiErrorMessage(e)),
      });
  }
  remove(p: SavedPlan) {
    if (confirm(this.i18n.translate('common.confirmDelete', { name: p.nameEn })))
      this.data
        .delete(p.planType, p.id)
        .subscribe({ next: () => this.load(), error: (e) => (this.error.set(apiErrorMessage(e))) });
  }
  preview(p: SavedPlan, language = 'English') {
    this.openPdf(p.planType, p.id, language, p.nameEn);
  }
  private openPdf(type: PlanType, planId: string, language: string, name: string, version?: number) {
    this.data.pdf(type, planId, 'preview', language, version).subscribe({
      next: (blob) => {
        if (this.pdfObjectUrl) URL.revokeObjectURL(this.pdfObjectUrl);
        this.pdfObjectUrl = URL.createObjectURL(blob);
        this.pdfFile = { blob, name: `${name}.pdf` };
        this.pdfUrl.set(this.sanitizer.bypassSecurityTrustResourceUrl(this.pdfObjectUrl));
      },
      error: (e) => this.error.set(apiErrorMessage(e)),
    });
  }
  download(p: SavedPlan, language = 'English') {
    this.data.pdf(p.planType, p.id, 'download', language).subscribe({
      next: (blob) => saveFile(blob, `${p.nameEn}.pdf`),
      error: (e) => this.error.set(apiErrorMessage(e)),
    });
  }
  openPdfFile() {
    if (this.pdfFile) openFile(this.pdfFile.blob, this.pdfFile.name);
  }
  closePdf() {
    this.pdfUrl.set(null);
    this.pdfFile = null;
    if (this.pdfObjectUrl) {
      URL.revokeObjectURL(this.pdfObjectUrl);
      this.pdfObjectUrl = null;
    }
  }
  calculate() {
    this.data.calculate(this.calculator()).subscribe({
      next: (x) => this.calc.result.set(x),
      error: (e) => (this.error.set(apiErrorMessage(e))),
    });
  }
  addNote() {
    this.editor().notes.push({ id: id(), text: '', order: this.editor().notes.length, isActive: true });
  }
  addVariant() {
    this.editor().variants.push({
      id: id(),
      nameEn: this.i18n.translate('plans.default.variant'),
      nameAr: null,
      order: this.editor().variants.length,
      isActiveForPdf: true,
      notes: null,
      meals: [this.newMeal()],
      replacementGroups: [],
    });
  }
  addMeal(v: any) {
    v.meals.push(this.newMeal('Snack'));
  }
  addFood(m: any) {
    m.foodItems.push({
      id: id(),
      foodItemId: '',
      foodUnitId: null,
      mealOptionId: m.options?.length ? m.options[m.options.length - 1].id : null,
      quantity: 100,
      order: m.foodItems.length,
      notes: null,
    });
  }
  /** A newly chosen food starts at one serving in its base unit (§5). */
  foodChanged(row: any) {
    const food = this.food(row.foodItemId);
    row.foodUnitId = null;
    if (food) row.quantity = food.servingSize;
  }
  food(foodId: string | null | undefined): NutritionFood | undefined {
    return this.foods().find((x) => x.id === foodId) as NutritionFood | undefined;
  }
  // Live totals (§6): recomputed as quantities change; the server's totals win on save.
  rowTotals(row: any): NutritionTotals {
    return rowTotals(this.food(row.foodItemId), row.quantity, row.foodUnitId);
  }
  /** With options (§13) a meal counts its first option, as the server does. */
  mealTotals(meal: any, optionId?: string): NutritionTotals {
    const rows = countedRows(meal.foodItems, meal.options, optionId);
    return sumTotals(rows.map((row: any) => this.rowTotals(row)));
  }
  /** Adds an option to a flexible meal; the first option takes the meal's existing foods. */
  addMealOption(meal: any) {
    meal.options ??= [];
    if (meal.options.length >= 10) return;
    const option = {
      id: id(),
      nameEn: this.i18n.translate('plans.default.option', { letter: String.fromCharCode(65 + meal.options.length) }),
      nameAr: null,
      order: meal.options.length,
    };
    meal.options.push(option);
    if (meal.options.length === 1) meal.foodItems.forEach((row: any) => (row.mealOptionId = option.id));
  }
  /** Removes an option with its foods; without options left, the meal's foods are plain again. */
  removeMealOption(meal: any, index: number) {
    const [option] = meal.options.splice(index, 1);
    meal.foodItems = meal.foodItems.filter((row: any) => row.mealOptionId !== option.id);
    if (!meal.options.length) meal.foodItems.forEach((row: any) => (row.mealOptionId = null));
  }
  /** Food rows a group can target: those of its target meal. */
  targetRows(variant: any, group: any): any[] {
    return variant.meals.find((m: any) => m.id === group.targetMealId)?.foodItems ?? [];
  }
  foodName(foodId: string): string {
    const food = this.foods().find((x) => x.id === foodId);
    return food ? this.i18n.name(food) : this.i18n.translate('plans.food');
  }
  variantTotals(variant: any): NutritionTotals {
    return sumTotals(variant.meals.map((meal: any) => this.mealTotals(meal)));
  }
  mealCount(variant: any, snacks: boolean): number {
    return variant.meals.filter((meal: any) => (meal.type === 'Snack') === snacks).length;
  }
  difference(planned: number, target?: number | null) {
    return difference(planned, target);
  }
  targetMacroCalories(): number {
    const t = this.editor()?.targets ?? {};
    return macroCalories(t.protein ?? 0, t.carbohydrates ?? 0, t.fat ?? 0);
  }
  /** Fills the version's targets from the assigned client's profile and macro mode (§4, §14, §15). */
  useClientTargets() {
    if (!this.editor()?.clientId) return;
    this.targetsMessage.set('');
    this.data.clientTargets(this.editor().clientId).subscribe({
      next: (x) => {
        this.editor().targets = {
          ...(this.editor().targets ?? {}),
          // Whole numbers, as a coach would write them; the calculated ones carry decimals.
          calories: Math.round(x.goalCalories),
          protein: Math.round(x.protein),
          carbohydrates: Math.round(x.carbohydrates),
          fat: Math.round(x.fat),
        };
        this.targetsMessage.set(this.i18n.translate('plans.fromProfile', { tdee: x.maintenanceCalories, percent: x.adjustmentPercent }));
      },
      error: (e) => (this.targetsMessage.set(apiErrorMessage(e))),
    });
  }
  addReplacement(v: any) {
    const meal = v.meals[0];
    if (!meal) return;
    // §7: alternatives usually target one food; flexible ones get their quantity calculated on save.
    v.replacementGroups.push({
      id: id(),
      targetMealId: meal.id,
      targetMealFoodItemId: meal.foodItems[0]?.id ?? null,
      title: this.i18n.translate('plans.default.alternative'),
      order: v.replacementGroups.length,
      mode: 'Flexible',
      options: [],
    });
    this.addReplacementOption(v.replacementGroups[v.replacementGroups.length - 1]);
  }
  addReplacementOption(g: any) {
    g.options.push({
      id: id(),
      replacementFoodItemId: null,
      replacementMealId: null,
      foodUnitId: null,
      quantity: g.mode === 'Flexible' ? null : 100,
      order: g.options.length,
      notes: null,
    });
  }
  addDay() {
    this.editor().days.push({
      id: id(),
      nameEn: this.i18n.translate('plans.default.day', { number: this.editor().days.length + 1 }),
      nameAr: null,
      subtitle: null,
      notes: null,
      order: this.editor().days.length,
      exercises: [],
      setGroups: [],
    });
  }
  readonly workoutBlocks = workoutBlocks;
  readonly setTypes = setTypes;
  /** A new exercise starts in the block of the day's last exercise, with three working sets (§16). */
  addExercise(d: any) {
    const last = d.exercises[d.exercises.length - 1];
    const first = nextSet(id());
    const sets = [first, nextSet(id(), first), nextSet(id(), nextSet(id(), first))];
    d.exercises.push({
      id: id(),
      exerciseId: '',
      order: d.exercises.length,
      block: last?.block ?? 'Main',
      setGroupId: null,
      notes: null,
      sets: sets.map((s, order) => ({ ...s, order })),
    });
  }
  addSet(e: any) {
    e.sets.push(nextSet(id(), e.sets[e.sets.length - 1]));
  }
  /** Supersets take two exercises, giant sets three or more (§16); exercises join them in the editor. */
  addSetGroup(d: any, type: SetGroupType) {
    d.setGroups ??= [];
    d.setGroups.push({ id: id(), type, restSeconds: type === 'Superset' ? 90 : 120, notes: null });
  }
  removeSetGroup(d: any, index: number) {
    const [group] = d.setGroups.splice(index, 1);
    d.exercises.forEach((e: any) => {
      if (e.setGroupId === group.id) e.setGroupId = null;
    });
  }
  groupLabel(d: any, exerciseRowId: string): string {
    return groupLabels(d.exercises).get(exerciseRowId) ?? '';
  }
  groupName(d: any, group: any): string {
    const first = d.exercises.find((e: any) => e.setGroupId === group.id);
    const type = this.i18n.translate(group.type === 'Superset' ? 'enum.setGroupType.Superset' : 'enum.setGroupType.GiantSet');
    const letter = first ? (groupLabels(d.exercises).get(first.id) ?? '').charAt(0) : '';
    return letter ? this.i18n.translate('plans.group', { letter, type }) : type;
  }
  setSummary(e: any): string {
    return summarizeSets(e.sets ?? [], this.i18n);
  }
  tempoText(s: any): string {
    return s.tempoText ?? formatTempo(s.tempo);
  }
  /** Tempo is typed as "3-1-1-0"; unreadable text is kept so the coach can fix it, and blocks saving. */
  setTempo(s: any, text: string) {
    s.tempoText = text;
    const tempo = parseTempo(text);
    s.tempoInvalid = tempo === undefined;
    if (tempo !== undefined) s.tempo = tempo;
  }
  hasInvalidTempo(): boolean {
    return this.editorType() === 'Workout' && (this.editor()?.days ?? []).some((d: any) =>
      d.exercises.some((e: any) => (e.sets ?? []).some((s: PrescribedSet & { tempoInvalid?: boolean }) => s.tempoInvalid)));
  }
  /** A variant or day with content is confirmed first; a plan keeps at least one. */
  removeVariant(index: number) {
    const variants = this.editor().variants;
    if (variants.length > 1 && this.confirmRemoval(variants[index].nameEn, variants[index].meals.some((m: any) => m.foodItems.length))) this.removeFrom(variants, index);
  }
  removeDay(index: number) {
    const days = this.editor().days;
    if (days.length > 1 && this.confirmRemoval(days[index].nameEn, days[index].exercises.length > 0)) this.removeFrom(days, index);
  }
  private confirmRemoval(name: string, hasContent: boolean): boolean {
    return !hasContent || confirm(this.i18n.translate('plans.confirmRemove', { name }));
  }
  removeFrom(items: any[], index: number) {
    items.splice(index, 1);
  }
  move(items: any[], index: number, delta: number) {
    const j = index + delta;
    if (j < 0 || j >= items.length) return;
    [items[index], items[j]] = [items[j], items[index]];
    this.normalizeOrders();
  }
  private normalizeOrders() {
    // An empty date input yields '', which is not a date; an open program end is null.
    this.editor().startDate ||= null;
    this.editor().endDate ||= null;
    this.editor().notes.forEach((x: any, i: number) => (x.order = i));
    if (this.editorType() === 'Diet')
      this.editor().variants.forEach((v: any, vi: number) => {
        v.order = vi;
        v.meals.forEach((m: any, mi: number) => {
          m.order = mi;
          m.foodItems.forEach((f: any, fi: number) => (f.order = fi));
          (m.options ?? []).forEach((o: any, oi: number) => (o.order = oi));
        });
        v.replacementGroups.forEach((g: any, gi: number) => {
          g.order = gi;
          g.options.forEach((o: any, oi: number) => (o.order = oi));
        });
      });
    else
      this.editor().days.forEach((d: any, di: number) => {
        d.order = di;
        d.exercises.forEach((e: any, ei: number) => {
          e.order = ei;
          (e.sets ?? []).forEach((s: any, si: number) => (s.order = si));
        });
      });
  }
  private newMeal(type = 'Breakfast') {
    return {
      id: id(),
      nameEn: this.i18n.translate(type === 'Snack' ? 'plans.default.snack' : 'plans.default.meal'),
      nameAr: null,
      type,
      order: 0,
      notes: null,
      options: [],
      foodItems: [],
    };
  }
  private newDiet() {
    return {
      nameEn: '',
      nameAr: null,
      clientId: null,
      startDate: null,
      endDate: null,
      status: 'Active',
      targets: {},
      notes: [],
      variants: [
        {
          id: id(),
          nameEn: this.i18n.translate('plans.default.mainPlan'),
          nameAr: null,
          order: 0,
          isActiveForPdf: true,
          notes: null,
          meals: [this.newMeal()],
          replacementGroups: [],
        },
      ],
    };
  }
  private newWorkout() {
    return {
      nameEn: '',
      nameAr: null,
      clientId: null,
      startDate: null,
      endDate: null,
      status: 'Active',
      notes: [],
      days: [
        {
          id: id(),
          nameEn: this.i18n.translate('plans.default.day', { number: 1 }),
          nameAr: null,
          subtitle: null,
          notes: null,
          order: 0,
          exercises: [],
          setGroups: [],
        },
      ],
    };
  }
}
