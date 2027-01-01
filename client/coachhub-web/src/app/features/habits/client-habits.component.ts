import { Component, OnInit, inject, input, signal } from '@angular/core';
import { finalize } from 'rxjs';
import { I18nService } from '../../core/i18n/i18n.service';
import { I18N_PIPES } from '../../shared/pipes/translate.pipe';
import { apiErrorMessage } from '../../shared/services/api-error';
import { weekdays } from '../check-ins/check-ins.service';
import { HabitEditorComponent } from './habit-editor.component';
import { HabitProgressComponent } from './habit-progress.component';
import { Habit, HabitsService, habitAmount } from './habits.service';

/** One client's habits for the coach (P32): give, change, end or delete them, and see how each one goes. */
@Component({
  selector: 'app-client-habits',
  imports: [HabitEditorComponent, HabitProgressComponent, ...I18N_PIPES],
  template: `
    <section class="card workbench">
      <div class="section-heading"><h2>{{ 'habits.title' | translate }}</h2><button type="button" class="button button-primary" (click)="edit(null)">{{ 'habits.add' | translate }}</button></div>
      <p class="muted">{{ 'habits.coachIntro' | translate }}</p>
      @if (error()) { <p class="form-error" role="alert">{{ error() }}</p> }
      @if (message()) { <p class="success-message" role="status">{{ message() }}</p> }
      @if (loading()) { <p class="muted">{{ 'common.loading' | translate }}</p> }
      @else if (!habits().length && !error()) { <p>{{ 'habits.clientNone' | translate }}</p> }
    </section>
    @for (habit of habits(); track habit.id) {
      <section class="card workbench stacked-card">
        <header><div><h3 translate="no"><bdi>{{ habit.name }}</bdi></h3>
            <p class="muted">{{ habit.kind | enumLabel: 'habitKind' }}@if (habit.kind !== 'CheckOff') { · <span translate="no">{{ target(habit) }}</span> } · {{ dayNames(habit) }}</p>
            <p class="muted">{{ (habit.hasEnded ? 'habits.endedOn' : habit.endsOn ? 'habits.until' : 'habits.since') | translate: { date: ((habit.endsOn ?? habit.startsOn) | localDate: 'd MMM y') } }}</p></div>
          <div class="actions">
            @if (!habit.hasEnded) { <button type="button" class="link-button" translate="no" [attr.aria-label]="'habits.editNamed' | translate: { name: habit.name }" (click)="edit(habit)">{{ 'common.edit' | translate }}</button> }
            @if (habit.isTracked || !habit.progress.doneDays) { <button type="button" class="link-button danger" translate="no" [attr.aria-label]="'habits.deleteNamed' | translate: { name: habit.name }" [disabled]="busy()" (click)="remove(habit)">{{ 'common.delete' | translate }}</button> }
          </div></header>
        <app-habit-progress [habit]="habit" />
      </section>
    }
    @if (editing()) { <app-habit-editor [clientId]="clientId()" [habit]="chosen()" (closed)="editing.set(false)" (saved)="saved()" /> }
  `,
  styles: [`
    header { display: flex; justify-content: space-between; align-items: flex-start; gap: 12px; }
    header h3, header p { margin: 0; overflow-wrap: anywhere; }
    .actions { display: flex; flex-wrap: wrap; justify-content: flex-end; gap: 4px 16px; }
  `],
})
export class ClientHabitsComponent implements OnInit {
  readonly clientId = input.required<string>();
  readonly habits = signal<Habit[]>([]);
  readonly loading = signal(true);
  readonly busy = signal(false);
  readonly editing = signal(false);
  readonly chosen = signal<Habit | null>(null);
  readonly error = signal('');
  readonly message = signal('');

  private readonly api = inject(HabitsService);
  private readonly i18n = inject(I18nService);

  ngOnInit(): void { this.load(); }

  edit(habit: Habit | null): void { this.message.set(''); this.chosen.set(habit); this.editing.set(true); }
  saved(): void { this.editing.set(false); this.message.set(this.i18n.translate('habits.saved')); this.load(); }
  target(habit: Habit): string { return habitAmount(habit, habit.target, this.i18n); }
  dayNames(habit: Habit): string {
    return habit.weekdays.length === 7 ? this.i18n.translate('habits.everyDay')
      // 2026-11-02 is a Monday.
      : habit.weekdays.map(x => this.i18n.formatDate(new Date(2026, 10, 2 + weekdays.indexOf(x)), 'EEE')).join(this.i18n.language() === 'ar' ? '، ' : ', ');
  }

  remove(habit: Habit): void {
    if (!confirm(this.i18n.translate('habits.confirmDelete', { name: habit.name }))) return;
    this.busy.set(true); this.error.set(''); this.message.set('');
    this.api.delete(this.clientId(), habit.id).pipe(finalize(() => this.busy.set(false))).subscribe({ next: () => this.load(), error: e => this.error.set(apiErrorMessage(e)) });
  }

  private load(): void {
    this.api.list(this.clientId()).pipe(finalize(() => this.loading.set(false))).subscribe({ next: x => this.habits.set(x), error: e => this.error.set(apiErrorMessage(e)) });
  }
}
