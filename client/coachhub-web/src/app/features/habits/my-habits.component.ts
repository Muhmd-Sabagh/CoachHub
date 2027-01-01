import { Component, OnInit, booleanAttribute, computed, inject, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { finalize } from 'rxjs';
import { I18nService } from '../../core/i18n/i18n.service';
import { IconComponent } from '../../shared/components/icon/icon.component';
import { I18N_PIPES } from '../../shared/pipes/translate.pipe';
import { apiErrorMessage } from '../../shared/services/api-error';
import { MyAccessService, canWrite } from '../client-area/access-banner.component';
import { HabitProgressComponent } from './habit-progress.component';
import { Habit, HabitDay, HabitsService, habitAmount } from './habits.service';

/**
 * The client's habits (P32), phone first. On Home (`compact`) it shows what is due today, or nothing; its own page shows
 * every habit with the streak, badges and the last seven days, which can still be recorded.
 */
@Component({
  selector: 'app-my-habits',
  imports: [RouterLink, IconComponent, HabitProgressComponent, ...I18N_PIPES],
  template: `
    @if (!compact()) {
      <section class="dashboard-hero"><div><p class="eyebrow"><a routerLink="/app/progress">{{ 'habits.progressLink' | translate }}</a></p><h1>{{ 'habits.title' | translate }}</h1><p>{{ 'habits.intro' | translate }}</p></div></section>
      @if (loading()) { <p class="muted">{{ 'common.loading' | translate }}</p> }
      @else if (!habits().length && !error()) { <section class="card workbench"><p>{{ 'habits.noneYet' | translate }}</p></section> }
    }
    @if (shown().length) {
      <section [class]="compact() ? 'card today' : 'all'" [attr.aria-label]="'habits.title' | translate">
        @if (compact()) { <header><small class="muted">{{ 'habits.title' | translate }} · {{ doneToday() }}/{{ shown().length }}</small><a class="link-button" routerLink="/app/habits">{{ 'habits.all' | translate }}</a></header> }
        @for (habit of shown(); track habit.id) {
          <article [class]="compact() ? 'row' : 'card workbench'">
            <div class="line">
              <div class="text"><strong translate="no"><bdi>{{ habit.name }}</bdi></strong>
                @if (!compact() && habit.notes) { <small class="notes" translate="no" dir="auto">{{ habit.notes }}</small> }
                @if (!compact() && habit.hasEnded) { <small class="muted">{{ 'habits.endedOn' | translate: { date: (habit.endsOn | localDate: 'd MMM y') } }}</small> }
                @if (!compact() && !habit.hasEnded && !habit.progress.recentDays.length) { <small class="muted">{{ 'habits.startsOn' | translate: { date: (habit.startsOn | localDate: 'd MMM y') } }}</small> }
                @if (day(habit); as d) {
                  <small class="muted">@if (!compact() && d.date !== last(habit)?.date) { {{ d.date | localDate: 'EEE d MMM' }} · }
                    @if (habit.kind !== 'CheckOff') { <span translate="no">{{ amounts(habit, d) }}</span> } @else { {{ stateKey(d) | translate }} }
                    @if (compact() && habit.progress.currentStreak > 1) { · {{ 'habits.streak' | translate: { count: habit.progress.currentStreak } }} }</small>
                }
              </div>
              @if (day(habit); as d) {
                @if (writable()) {
                  @if (habit.kind === 'CheckOff') {
                    <button type="button" class="check" [class.done]="d.state === 'Done'" [disabled]="busy() === habit.id" [attr.aria-pressed]="d.state === 'Done'" translate="no" [attr.aria-label]="'habits.markDone' | translate: { name: habit.name }" (click)="save(habit, d, d.state === 'Done' ? null : 1)"><app-icon name="check" [size]="26" /></button>
                  } @else if (habit.isTracked) {
                    <a class="button button-secondary" routerLink="/app/progress" [queryParams]="{ section: 'lifestyle' }">{{ 'habits.record' | translate }}</a>
                  } @else {
                    <!-- Another day is another form, so a number typed for one day never stays for the next. -->
                    @for (one of [d]; track one.date) { <form (submit)="$event.preventDefault(); saveAmount(habit, d, amount.value)">
                      <input #amount type="number" inputmode="decimal" min="0" max="100000" step="any" [value]="d.value ?? ''" translate="no" [attr.aria-label]="'habits.amountFor' | translate: { name: habit.name }" />
                      <button class="button button-secondary" [disabled]="busy() === habit.id">{{ 'habits.save' | translate }}</button>
                    </form> }
                  }
                }
              }
            </div>
            @if (!compact()) { <app-habit-progress [habit]="habit" [count]="habit.hasEnded ? 28 : 7" [pickable]="writable() && !habit.isTracked && !habit.hasEnded" [chosen]="day(habit)?.date ?? ''" (pick)="choose(habit, $event)" />
              @if (!habit.hasEnded && next(habit); as n) { <p class="muted next">{{ 'habits.nextBadge' | translate: { count: n } }}</p> } }
          </article>
        }
        @if (message()) { <p class="success-message" role="status"><app-icon name="medal" /> {{ message() }}</p> }
      </section>
    }
    @if (error()) { <p class="form-error" role="alert">{{ error() }}</p> }
  `,
  styles: [`
    .today { display: grid; padding: 12px 16px; }
    .today header { display: flex; justify-content: space-between; align-items: center; }
    .all { display: grid; gap: 14px; }
    .row { padding: 8px 0; border-top: 1px solid var(--gray-200); }
    .line { display: flex; align-items: center; justify-content: space-between; gap: 12px; }
    .text { display: grid; gap: 2px; min-width: 0; overflow-wrap: anywhere; }
    .notes { white-space: pre-line; }
    .check { display: grid; place-items: center; flex: none; width: 48px; height: 48px; border: 2px solid var(--gray-300); border-radius: 50%; background: transparent; color: var(--gray-500); cursor: pointer; }
    .check.done { border-color: var(--success); background: var(--success-soft); color: var(--success); }
    form { display: flex; gap: 8px; flex: none; }
    form input { width: 84px; }
    .next { margin: 10px 0 0; }
    .success-message { display: flex; align-items: center; gap: 8px; margin: 10px 0 0; }
  `],
})
export class MyHabitsComponent implements OnInit {
  /** Only today's habits, for Home. */
  readonly compact = input(false, { transform: booleanAttribute });
  readonly habits = signal<Habit[]>([]);
  readonly loading = signal(true);
  /** Home knows the client's access already; the page asks for it. */
  readonly canRecord = input(true);
  private readonly pageAccess = signal(true);
  readonly writable = computed(() => this.compact() ? this.canRecord() : this.pageAccess());
  /** The habit being saved. */
  readonly busy = signal('');
  readonly error = signal('');
  readonly message = signal('');
  /** The day chosen per habit; otherwise its last one. */
  private readonly chosen = signal<Record<string, string>>({});
  readonly shown = computed(() => this.compact() ? this.habits().filter(x => !x.hasEnded && (this.last(x)?.state ?? 'Off') !== 'Off') : this.habits());
  readonly doneToday = computed(() => this.shown().filter(x => this.last(x)?.state === 'Done').length);

  private readonly api = inject(HabitsService);
  private readonly access = inject(MyAccessService);
  private readonly i18n = inject(I18nService);

  ngOnInit(): void {
    if (!this.compact()) this.access.get().subscribe({ next: x => this.pageAccess.set(canWrite(x, 'Progress')), error: () => undefined });
    this.api.mine().pipe(finalize(() => this.loading.set(false))).subscribe({ next: x => this.habits.set(x), error: e => this.fail(e) });
  }

  last(habit: Habit): HabitDay | undefined { return habit.hasEnded ? undefined : habit.progress.recentDays.at(-1); }
  /** The day on screen: the chosen one, else today when the habit asks for it. */
  day(habit: Habit): HabitDay | null {
    const date = this.chosen()[habit.id];
    const day = date ? habit.progress.recentDays.find(x => x.date === date) : this.last(habit);
    return day && day.state !== 'Off' ? day : null;
  }
  choose(habit: Habit, date: string): void { this.chosen.update(x => ({ ...x, [habit.id]: date })); }
  stateKey(day: HabitDay) { return `habits.state.${day.state}` as const; }
  amounts(habit: Habit, day: HabitDay): string {
    return this.i18n.translate('habits.ofTarget', { value: this.i18n.formatNumber(day.value ?? 0, '1.0-2'), target: habitAmount(habit, day.target, this.i18n) });
  }
  /** The next badge's days in a row, or null after the last one. */
  next(habit: Habit): number | null { return [3, 7, 14, 30, 60, 100, 200, 365].find(x => x > habit.progress.bestStreak) ?? null; }

  saveAmount(habit: Habit, day: HabitDay, text: string): void { this.save(habit, day, Number(text) || null); }

  save(habit: Habit, day: HabitDay, value: number | null): void {
    if (this.busy()) return;
    this.busy.set(habit.id); this.error.set(''); this.message.set('');
    this.api.record(habit.id, day.date, value).pipe(finalize(() => this.busy.set(''))).subscribe({
      next: saved => {
        this.habits.update(list => list.map(x => (x.id === saved.id ? saved : x)));
        const badge = saved.progress.badges.length > habit.progress.badges.length ? saved.progress.badges.at(-1) : null;
        if (badge) this.message.set(this.i18n.translate('habits.earned', { count: badge.days }));
      },
      error: e => this.fail(e),
    });
  }

  /** Home stays as it was when its habits can't be read; saving there still says why it failed. */
  private fail(e: unknown): void { if (!this.compact() || this.habits().length) this.error.set(apiErrorMessage(e)); }
}
