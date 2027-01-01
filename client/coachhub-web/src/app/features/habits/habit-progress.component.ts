import { Component, computed, input, output } from '@angular/core';
import { I18nService } from '../../core/i18n/i18n.service';
import { IconComponent } from '../../shared/components/icon/icon.component';
import { I18N_PIPES } from '../../shared/pipes/translate.pipe';
import { Habit, HabitDay, habitAmount } from './habits.service';

/** A habit's streak, recent days and badges (P32), the same for the client and the coach. The client can pick a day. */
@Component({
  selector: 'app-habit-progress',
  imports: [IconComponent, ...I18N_PIPES],
  template: `
    @let p = habit().progress;
    <p class="figures"><strong><app-icon name="flame" [size]="18" />{{ 'habits.streak' | translate: { count: p.currentStreak } }}</strong>
      <span class="muted">{{ 'habits.best' | translate: { count: p.bestStreak } }}</span>
      @if (p.recentPercent !== null) { <span class="muted">{{ 'habits.recent' | translate: { percent: p.recentPercent } }}</span> }</p>
    @if (days().length) {
      <ol [class.week]="pickable()" [attr.aria-label]="'habits.days' | translate">
        @for (day of days(); track day.date) {
          <li>
            @if (pickable() && day.state !== 'Off') {
              <button type="button" [class]="'day ' + day.state" [class.chosen]="day.date === chosen()" [attr.aria-pressed]="day.date === chosen()" translate="no" [attr.aria-label]="describe(day)" [title]="describe(day)" (click)="pick.emit(day.date)">{{ day.date | localDate: 'd' }}</button>
            } @else { <span [class]="'day ' + day.state" role="img" translate="no" [attr.aria-label]="describe(day)" [title]="describe(day)">{{ day.date | localDate: 'd' }}</span> }
            @if (pickable()) { <small aria-hidden="true">{{ day.date | localDate: 'EEE' }}</small> }
          </li>
        }
      </ol>
    }
    @if (p.badges.length) {
      <ul [attr.aria-label]="'habits.badges' | translate">
        @for (badge of p.badges; track badge.days) { <li class="badge-pill" [title]="badge.earnedOn | localDate: 'd MMM y'"><app-icon name="medal" [size]="16" />{{ 'habits.badge' | translate: { count: badge.days } }}</li> }
      </ul>
    }
  `,
  styles: [`
    .figures { display: flex; flex-wrap: wrap; align-items: center; gap: 4px 14px; margin: 10px 0; }
    .figures strong { display: inline-flex; align-items: center; gap: 6px; }
    .figures app-icon { color: var(--warning); }
    ol, ul { display: flex; flex-wrap: wrap; gap: 6px; list-style: none; margin: 10px 0 0; padding: 0; }
    ol > li { display: grid; justify-items: center; gap: 2px; }
    ol small { color: var(--gray-500); font-size: 12px; }
    .day { display: grid; place-items: center; width: 30px; height: 30px; padding: 0; border: 1px solid var(--gray-200); border-radius: 8px; background: transparent; color: var(--gray-500); font-size: 13px; }
    .week { display: grid; grid-template-columns: repeat(7, minmax(0, 52px)); }
    .week .day { width: 100%; height: 40px; }
    button.day { cursor: pointer; }
    .day.Done { background: var(--success-soft); border-color: var(--success); color: var(--success); font-weight: 700; }
    .day.Missed { border-color: var(--gray-500); text-decoration: line-through; }
    .day.Open { border: 2px dashed var(--brand-ink); color: var(--brand-ink); }
    .day.Off { border-color: transparent; }
    .day.chosen { outline: 2px solid var(--brand-ink); outline-offset: 2px; }
    .badge-pill { display: inline-flex; align-items: center; gap: 4px; padding: 4px 10px; border-radius: 999px; background: var(--warning-soft); color: var(--warning); font-size: 13px; font-weight: 600; }
  `],
})
export class HabitProgressComponent {
  readonly habit = input.required<Habit>();
  /** How many of the recent days to show. */
  readonly count = input(28);
  /** Days are buttons, for the client to choose the one to record. */
  readonly pickable = input(false);
  readonly chosen = input('');
  readonly pick = output<string>();
  readonly days = computed(() => this.habit().progress.recentDays.slice(-this.count()));

  constructor(private readonly i18n: I18nService) {}

  describe(day: HabitDay): string {
    const habit = this.habit();
    const amount = habit.kind === 'CheckOff' || day.state === 'Off' ? ''
      : ` · ${this.i18n.translate('habits.ofTarget', { value: this.i18n.formatNumber(day.value ?? 0, '1.0-2'), target: habitAmount(habit, day.target, this.i18n) })}`;
    return `${this.i18n.formatDate(day.date, 'EEE d MMM')}: ${this.i18n.translate(`habits.state.${day.state}`)}${amount}`;
  }
}
