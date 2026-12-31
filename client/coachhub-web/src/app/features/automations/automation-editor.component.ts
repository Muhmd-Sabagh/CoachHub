import { Component, OnInit, computed, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { finalize } from 'rxjs';
import { SearchItem, SearchSelectComponent } from '../../shared/components/search-select/search-select.component';
import { DialogDirective } from '../../shared/directives/dialog.directive';
import { I18N_PIPES } from '../../shared/pipes/translate.pipe';
import { I18nService } from '../../core/i18n/i18n.service';
import { apiErrorMessage } from '../../shared/services/api-error';
import { allPages } from '../../shared/utilities/all-pages';
import { AssessmentsService, FormSummary } from '../assessments/assessments.service';
import { weekdays } from '../check-ins/check-ins.service';
import { PlansService, SavedPlan } from '../plans/plans.service';
import { Automation, AutomationStepInput, AutomationStepKind, AutomationsService, stepKinds } from './automations.service';

type StepDraft = AutomationStepInput & { key: number };
let nextKey = 0;

/** Adds or changes a list of automatic steps (P31). The server keeps the fields of each step's kind and drops the rest. */
@Component({
  selector: 'app-automation-editor',
  standalone: true,
  imports: [DialogDirective, FormsModule, SearchSelectComponent, ...I18N_PIPES],
  template: `
    <div class="modal-backdrop"><section class="modal-card wide" role="dialog" aria-modal="true" aria-labelledby="automation-title" (dismiss)="closed.emit()">
      <header><h2 id="automation-title">{{ (automation() ? 'automations.edit' : 'automations.add') | translate }}</h2>
        <button class="icon-button" type="button" [attr.aria-label]="'common.close' | translate" (click)="closed.emit()">×</button></header>
      @if (automation()?.clientCount) { <p class="muted">{{ 'automations.editHint' | translate }}</p> }
      <form #form="ngForm" (ngSubmit)="form.valid && save()">
        <div class="form-grid">
          <label><span>{{ 'automations.name' | translate }} *</span><input name="name" maxlength="100" [(ngModel)]="name" required /></label>
          <label><span>{{ 'automations.runsAt' | translate }} *</span><input type="time" name="runsAt" [(ngModel)]="runsAt" required />
            <small class="muted">{{ 'automations.runsAtHint' | translate }}</small></label>
          <label class="checkbox-row span-2"><input type="checkbox" name="new" [(ngModel)]="startsForNewClients" />{{ 'automations.startsForNewClients' | translate }}</label>
          <label class="checkbox-row span-2"><input type="checkbox" name="active" [(ngModel)]="isActive" />{{ 'automations.active' | translate }}</label>
        </div>
        <h3>{{ 'automations.steps' | translate }}</h3>
        <p class="muted">{{ 'automations.dayHint' | translate }}</p>
        @for (step of steps(); track step.key; let i = $index) {
          <div class="nested-card" role="group" [attr.aria-label]="'automations.stepNumber' | translate: { number: i + 1 }">
            <div class="step">
              <label><span>{{ 'automations.day' | translate }}</span><input type="number" [name]="'day' + step.key" min="1" max="365" step="1" inputmode="numeric" [(ngModel)]="step.day" required /></label>
              <label><span>{{ 'automations.what' | translate }}</span>
                <select [name]="'kind' + step.key" [ngModel]="step.kind" (ngModelChange)="setKind(step, $event)">
                  @for (kind of kinds; track kind) { <option [value]="kind">{{ kind | enumLabel: 'automationStepKind' }}</option> }
                </select></label>
              <button type="button" class="link-button danger" [attr.aria-label]="'automations.removeStep' | translate: { number: i + 1 }" (click)="remove(step)">{{ 'automations.remove' | translate }}</button>
              @switch (step.kind) {
                @case ('SendMessage') {
                  <label class="whole"><span>{{ 'automations.message' | translate }}</span><textarea [name]="'text' + step.key" rows="3" maxlength="2000" dir="auto" [(ngModel)]="step.text" required></textarea>
                    <small class="muted">{{ 'automations.messageHint' | translate }}</small></label>
                }
                @case ('AskForm') {
                  <div class="whole field"><span>{{ 'automations.form' | translate }}</span>
                    <app-search-select [name]="'form' + step.key" [items]="forms()" [label]="'automations.form' | translate" [placeholder]="'automations.choose' | translate" [emptyValue]="null" [(ngModel)]="step.formDefinitionId" required />
                    <small class="muted">{{ 'automations.formHint' | translate }}</small></div>
                }
                @case ('StartCheckIns') {
                  <div class="whole field"><span>{{ 'automations.checkInForm' | translate }}</span>
                    <app-search-select [name]="'checkin' + step.key" [items]="checkInForms()" [label]="'automations.checkInForm' | translate" [placeholder]="'automations.choose' | translate" [emptyValue]="null" [(ngModel)]="step.formDefinitionId" required />
                    <small class="muted">{{ 'automations.checkInHint' | translate }}</small></div>
                  <div class="whole pair"><label><span>{{ 'automations.every' | translate }}</span>
                    <select [name]="'weeks' + step.key" [(ngModel)]="step.intervalWeeks">@for (n of intervals; track n) { <option [ngValue]="n">{{ 'automations.weeks' | translate: { count: n } }}</option> }</select></label>
                  <label><span>{{ 'automations.weekday' | translate }}</span>
                    <select [name]="'weekday' + step.key" [(ngModel)]="step.dueWeekday">@for (d of days; track d) { <option [value]="d">{{ d | enumLabel: 'weekday' }}</option> }</select></label></div>
                }
                @default {
                  <div class="whole field"><span>{{ 'automations.template' | translate }}</span>
                    <app-search-select [name]="'plan' + step.key" [items]="step.kind === 'GiveDietPlan' ? diets() : workouts()" [label]="'automations.template' | translate" [placeholder]="'automations.choose' | translate" [emptyValue]="null" [(ngModel)]="step.planId" required />
                    <small class="muted">{{ 'automations.templateHint' | translate }}</small></div>
                }
              }
            </div>
          </div>
        }
        <button type="button" class="button button-secondary add" [disabled]="steps().length >= 50" (click)="add()">{{ 'automations.addStep' | translate }}</button>
        @if (error()) { <p class="form-error" role="alert">{{ error() }}</p> }
        <footer class="modal-actions">
          <button class="button button-secondary" type="button" (click)="closed.emit()">{{ 'common.cancel' | translate }}</button>
          <button class="button button-primary" [disabled]="busy() || form.invalid || !steps().length">{{ 'common.save' | translate }}</button>
        </footer>
      </form>
    </section></div>
  `,
  styles: [`
    h3 { margin: 20px 0 4px; }
    .step { display: grid; grid-template-columns: 96px minmax(0, 1fr) auto; gap: 12px; align-items: end; }
    .step label { margin: 0; }
    .whole { grid-column: 1 / -1; }
    .pair { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 12px; }
    .step > .link-button { min-height: 48px; }
    .field { display: grid; gap: 6px; }
    .field > span { font-size: 14px; font-weight: 500; }
    .add { margin: 14px 0; }
    small { display: block; margin-top: 4px; }
    @media (max-width: 640px) {
      .step { grid-template-columns: 76px minmax(0, 1fr); }
      .step > .link-button { grid-column: 1 / -1; justify-self: start; order: 9; padding-inline: 0; }
    }
  `],
})
export class AutomationEditorComponent implements OnInit {
  readonly automation = input<Automation | null>(null);
  readonly closed = output<void>();
  readonly saved = output<void>();
  readonly kinds = stepKinds;
  readonly days = weekdays;
  /** As for a check-in schedule set by hand (P12). */
  readonly intervals = [1, 2, 4];
  readonly steps = signal<StepDraft[]>([]);
  readonly busy = signal(false);
  readonly error = signal('');
  private readonly plans = signal<SavedPlan[]>([]);
  private readonly allForms = signal<FormSummary[]>([]);
  readonly diets = computed(() => this.templates('Diet'));
  readonly workouts = computed(() => this.templates('Workout'));
  readonly forms = computed(() => this.formItems(false));
  readonly checkInForms = computed(() => this.formItems(true));
  name = '';
  runsAt = '09:00';
  isActive = true;
  startsForNewClients = true;

  constructor(private readonly api: AutomationsService, private readonly planApi: PlansService, private readonly formApi: AssessmentsService, private readonly i18n: I18nService) {}

  ngOnInit(): void {
    const item = this.automation();
    if (item) {
      this.name = item.name; this.runsAt = item.runsAt.slice(0, 5); this.isActive = item.isActive; this.startsForNewClients = item.startsForNewClients;
      this.steps.set(item.steps.map(x => ({ ...x, key: nextKey++ })));
    } else {
      this.steps.set([draft(1, 'SendMessage', this.i18n.translate('automations.welcome'))]);
    }
    const failed = (e: unknown) => this.error.set(apiErrorMessage(e));
    allPages(pageNumber => this.planApi.list({ isAssigned: false, pageNumber, pageSize: 100 })).subscribe({ next: x => this.plans.set(x), error: failed });
    allPages(pageNumber => this.formApi.listForms({ pageNumber, pageSize: 100 })).subscribe({ next: x => this.allForms.set(x), error: failed });
  }

  add(): void {
    const last = this.steps().at(-1)?.day;
    this.steps.update(x => [...x, draft(Number(last) || 1, 'SendMessage')]);
  }
  remove(step: StepDraft): void { this.steps.update(x => x.filter(y => y !== step)); }

  setKind(step: StepDraft, kind: AutomationStepKind): void {
    this.steps.update(x => x.map(y => (y === step ? { ...draft(step.day, kind), key: step.key } : y)));
  }

  save(): void {
    if (this.busy()) return;
    this.busy.set(true); this.error.set('');
    this.api.save(this.automation()?.id ?? null, {
      name: this.name.trim(), isActive: this.isActive, startsForNewClients: this.startsForNewClients, runsAt: `${this.runsAt.slice(0, 5)}:00`,
      steps: this.steps().map(x => ({
        day: Number(x.day), kind: x.kind, text: x.text, planId: x.planId, formDefinitionId: x.formDefinitionId, intervalWeeks: x.intervalWeeks, dueWeekday: x.dueWeekday,
      })),
    }).pipe(finalize(() => this.busy.set(false))).subscribe({ next: () => this.saved.emit(), error: e => this.error.set(apiErrorMessage(e)) });
  }

  private templates(type: SavedPlan['planType']): SearchItem[] {
    return this.plans().filter(x => x.planType === type).map(x => ({ id: x.id, nameEn: x.nameEn, nameAr: x.nameAr }));
  }
  private formItems(checkIn: boolean): SearchItem[] {
    return this.allForms().filter(x => !x.isArchived && (x.formType === 'CheckIn') === checkIn).map(x => ({ id: x.id, nameEn: x.name }));
  }
}

function draft(day: number, kind: AutomationStepKind, text = ''): StepDraft {
  const checkIns = kind === 'StartCheckIns';
  return { key: nextKey++, day, kind, text: text || null, planId: null, formDefinitionId: null, intervalWeeks: checkIns ? 1 : null, dueWeekday: checkIns ? 'Friday' : null };
}
