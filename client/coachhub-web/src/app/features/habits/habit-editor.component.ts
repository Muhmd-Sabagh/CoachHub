import { Component, OnInit, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { finalize } from 'rxjs';
import { DialogDirective } from '../../shared/directives/dialog.directive';
import { I18N_PIPES } from '../../shared/pipes/translate.pipe';
import { apiErrorMessage } from '../../shared/services/api-error';
import { Weekday, weekdays } from '../check-ins/check-ins.service';
import { isoDate } from '../nutrition-tracking/nutrition-tracking.service';
import { LifestyleTargets, ProgressTrackingService } from '../progress-tracking/progress-tracking.service';
import { Habit, HabitKind, HabitsService, habitKinds } from './habits.service';

/** Gives a client a habit or changes one (P32). Steps, water and sleep start from the client's daily targets. */
@Component({
  selector: 'app-habit-editor',
  imports: [DialogDirective, FormsModule, ...I18N_PIPES],
  template: `
    <div class="modal-backdrop"><section class="modal-card" role="dialog" aria-modal="true" aria-labelledby="habit-title" (dismiss)="closed.emit()">
      <header><h2 id="habit-title">{{ (habit() ? 'habits.edit' : 'habits.add') | translate }}</h2>
        <button class="icon-button" type="button" [attr.aria-label]="'common.close' | translate" (click)="closed.emit()">×</button></header>
      @if (habit()) { <p class="muted">{{ 'habits.editHint' | translate }}</p> }
      <form #form="ngForm" (ngSubmit)="form.valid && save()">
        <div class="form-grid">
          <label class="span-2"><span>{{ 'habits.name' | translate }} *</span><input name="name" maxlength="100" dir="auto" [(ngModel)]="name" required /></label>
          <label class="span-2"><span>{{ 'habits.kind' | translate }}</span>
            <select name="kind" [ngModel]="kind()" (ngModelChange)="setKind($event)" [disabled]="!!habit()">@for (k of kinds; track k) { <option [value]="k">{{ k | enumLabel: 'habitKind' }}</option> }</select>
            <small class="muted">{{ hintKey() | translate }}</small></label>
          @if (kind() !== 'CheckOff') {
            <label><span>{{ 'habits.target' | translate }} *</span><input type="number" name="target" inputmode="decimal" min="0" step="any" [ngModel]="target()" (ngModelChange)="target.set($event)" required /></label>
            @if (kind() === 'Amount') { <label><span>{{ 'habits.unit' | translate }}</span><input name="unit" maxlength="20" dir="auto" [(ngModel)]="unit" [placeholder]="'habits.unitExample' | translate" /></label> }
          }
        </div>
        <fieldset><legend>{{ 'habits.weekdays' | translate }}</legend><div class="weekdays">
          @for (d of days; track d) { <label><input type="checkbox" [name]="d" [checked]="chosen().includes(d)" (change)="toggle(d)" /> {{ d | enumLabel: 'weekday' }}</label> }
        </div></fieldset>
        <div class="form-grid">
          <label><span>{{ 'habits.firstDay' | translate }}</span><input type="date" name="startsOn" [min]="habit() ? '' : today" [(ngModel)]="startsOn" [disabled]="!!habit()" required /></label>
          <label><span>{{ 'habits.lastDay' | translate }}</span><input type="date" name="endsOn" [min]="today" [(ngModel)]="endsOn" /><small class="muted">{{ 'habits.lastDayHint' | translate }}</small></label>
          <label class="span-2"><span>{{ 'habits.notes' | translate }}</span><textarea name="notes" rows="2" maxlength="500" dir="auto" [(ngModel)]="notes"></textarea></label>
        </div>
        @if (error()) { <p class="form-error" role="alert">{{ error() }}</p> }
        <footer class="modal-actions">
          <button class="button button-secondary" type="button" (click)="closed.emit()">{{ 'common.cancel' | translate }}</button>
          <button class="button button-primary" [disabled]="busy() || form.invalid || !chosen().length">{{ 'common.save' | translate }}</button>
        </footer>
      </form>
    </section></div>
  `,
  styles: [`
    fieldset { margin: 16px 0; padding: 0; border: 0; }
    legend { margin-bottom: 4px; padding: 0; font-size: 14px; font-weight: 500; }
    .weekdays { display: flex; flex-wrap: wrap; gap: 4px 14px; }
    .weekdays label { display: flex; align-items: center; gap: 6px; min-height: 40px; margin: 0; }
    small { display: block; margin-top: 4px; }
  `],
})
export class HabitEditorComponent implements OnInit {
  readonly clientId = input.required<string>();
  readonly habit = input<Habit | null>(null);
  readonly closed = output<void>();
  readonly saved = output<void>();
  readonly kinds = habitKinds;
  readonly days = weekdays;
  readonly today = isoDate(new Date());
  readonly kind = signal<HabitKind>('CheckOff');
  readonly target = signal<number | null>(null);
  readonly chosen = signal<Weekday[]>([...weekdays]);
  readonly busy = signal(false);
  readonly error = signal('');
  name = '';
  unit = '';
  notes = '';
  startsOn = this.today;
  endsOn = '';
  private targets: LifestyleTargets | null = null;

  private readonly api = inject(HabitsService);
  private readonly progress = inject(ProgressTrackingService);

  ngOnInit(): void {
    const item = this.habit();
    if (item) {
      this.kind.set(item.kind); this.target.set(item.target); this.chosen.set(item.weekdays);
      this.name = item.name; this.unit = item.unit ?? ''; this.notes = item.notes ?? ''; this.startsOn = item.startsOn; this.endsOn = item.endsOn ?? '';
    } else {
      // Only a suggestion: without it the coach types the target.
      this.progress.targets(this.clientId()).subscribe({ next: x => { this.targets = x.effective; if (this.target() === null) this.suggest(); }, error: () => undefined });
    }
  }

  setKind(kind: HabitKind): void { this.kind.set(kind); this.suggest(); }
  toggle(day: Weekday): void { this.chosen.update(x => weekdays.filter(d => (d === day ? !x.includes(d) : x.includes(d)))); }
  hintKey() { return `habits.kindHint.${this.kind()}` as const; }

  save(): void {
    if (this.busy()) return;
    this.busy.set(true); this.error.set('');
    const kind = this.kind();
    this.api.save(this.clientId(), this.habit()?.id ?? null, {
      kind, name: this.name.trim(), notes: this.notes.trim() || null, unit: kind === 'Amount' ? this.unit.trim() || null : null,
      target: kind === 'CheckOff' ? null : this.target(), weekdays: this.chosen(), startsOn: this.startsOn, endsOn: this.endsOn || null,
    }).pipe(finalize(() => this.busy.set(false))).subscribe({ next: () => this.saved.emit(), error: e => this.error.set(apiErrorMessage(e)) });
  }

  private suggest(): void {
    const t = this.targets;
    this.target.set(this.kind() === 'Steps' ? t?.steps ?? null : this.kind() === 'WaterMl' ? t?.waterMl ?? null : this.kind() === 'SleepHours' ? t?.sleepHours ?? null : null);
  }
}
