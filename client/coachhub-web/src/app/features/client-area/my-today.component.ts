import { Component, OnInit, output, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { catchError, of } from 'rxjs';
import { I18N_PIPES } from '../../shared/pipes/translate.pipe';
import { CheckInsService, MyCheckIns } from '../check-ins/check-ins.service';
import { NutritionDay, NutritionTrackingService, isoDate } from '../nutrition-tracking/nutrition-tracking.service';
import { MyHabitsComponent } from '../habits/my-habits.component';
import { ClientFeature } from '../settings/subscription-access.component';
import { TrainingDay, TrainingTrackingService } from '../training-tracking/training-tracking.service';
import { MyAccess, MyAccessService, canRead, canWrite } from './access-banner.component';

/**
 * Today on the client's Home (P24): the next workout, the planned meals, a check-in that is due and today's habits (P32). It shows what those
 * screens' own services return, so the figures never differ. A blocked feature is left out, and so is one that fails to load.
 */
@Component({
  selector: 'app-my-today',
  standalone: true,
  imports: [RouterLink, MyHabitsComponent, ...I18N_PIPES],
  template: `
    <section class="today" [attr.aria-label]="'client.today.title' | translate">
      <h2>{{ 'client.today.title' | translate }}</h2>
      @if (checkIns(); as c) {
        @if (c.resubmitCheckInId && resubmitForm(c); as formId) {
          <a class="card row urgent" [routerLink]="writable('FormsAndCheckIns') ? ['/app/forms', formId] : ['/app/forms']">
            <span class="text"><small class="muted">{{ 'client.today.checkIn' | translate }}</small><strong>{{ 'checkIn.changesAsked' | translate }}</strong></span>
            @if (writable('FormsAndCheckIns')) { <span class="button button-primary">{{ 'checkIn.resubmit' | translate }}</span> }
          </a>
        } @else if (c.schedule; as s) {
          @if (s.nextDueOn && s.state !== 'Upcoming') {
            <a class="card row" [class.urgent]="s.state === 'Overdue'" [routerLink]="writable('FormsAndCheckIns') ? ['/app/forms', s.formDefinitionId] : ['/app/forms']">
              <span class="text"><small class="muted">{{ 'client.today.checkIn' | translate }} · {{ s.state | enumLabel: 'checkInDueState' }}</small>
                <strong translate="no"><bdi>{{ s.formName }}</bdi></strong><small class="muted">{{ s.nextDueOn | localDate: 'EEE d MMM' }}</small></span>
              @if (writable('FormsAndCheckIns')) { <span class="button button-primary">{{ 'checkIn.now' | translate }}</span> }
            </a>
          }
        }
      }
      @if (training(); as t) {
        <a class="card row" routerLink="/app/training">
          <span class="text"><small class="muted">{{ 'client.today.workout' | translate }}</small>
            @if (t.inProgress; as w) { <strong translate="no"><bdi>{{ w | localName }}</bdi></strong><small class="muted">{{ 'training.inProgress' | translate: { count: w.completedSets } }}</small> }
            @else if (t.plan) {
              @if (nextDay(t); as day) { <strong translate="no"><bdi>{{ day | localName }}</bdi></strong><small class="muted">{{ 'training.dayLine' | translate: { exercises: ('training.exercises' | translate: { count: day.exerciseCount }), sets: ('training.sets' | translate: { count: day.setCount }) } }}</small> }
              @else { <strong>{{ 'training.rotationDone' | translate }}</strong> }
            } @else { <strong>{{ 'training.noPlanReadOnly' | translate }}</strong> }
          </span>
          @if (writable('Training') && (t.inProgress || nextDay(t))) { <span class="button button-primary">{{ (t.inProgress ? 'training.resume' : 'client.today.open') | translate }}</span> }
        </a>
      }
      @if (nutrition(); as n) {
        <a class="card row" routerLink="/app/nutrition">
          <span class="text"><small class="muted">{{ 'client.today.meals' | translate }}@if (n.plan) { · {{ n.summary.completedMeals }}/{{ n.summary.plannedMeals }} }</small>
            @if (n.plan; as plan) {
              @for (meal of plan.meals; track meal.id) {
                <span class="meal" [class.done]="meal.isLogged"><span translate="no"><bdi>{{ meal | localName }}</bdi></span>
                  <small>{{ meal.isLogged ? ('nutrition.mealLogged' | translate) : ('nutrition.kcal' | translate: { value: (meal.totals.calories | localNumber: '1.0-0') }) }}</small></span>
              }
            } @else { <strong>{{ 'nutrition.noPlanReadOnly' | translate }}</strong> }
          </span>
          @if (writable('Nutrition') && n.plan && !n.summary.isCompleted) { <span class="button button-secondary">{{ 'client.today.log' | translate }}</span> }
        </a>
      }
      @if (readable()) { <app-my-habits compact [canRecord]="writable('Progress')" /> }
    </section>
  `,
  styles: [`
    .today { display: grid; gap: 12px; margin-bottom: 20px; }
    h2 { margin: 0; font-size: 1.05rem; }
    .row { display: flex; align-items: center; justify-content: space-between; gap: 12px; padding: 16px; color: inherit; }
    .row.urgent { border-color: var(--error); }
    .text { display: grid; gap: 4px; flex: 1; min-width: 0; }
    .meal { display: flex; justify-content: space-between; gap: 8px; }
    .meal small { white-space: nowrap; color: var(--gray-500); }
    .meal.done small { color: var(--success); font-weight: 600; }
  `],
})
export class MyTodayComponent implements OnInit {
  readonly access = signal<MyAccess | null>(null);
  /** The access rules once known (null when they can't be read), so Home doesn't request them again. */
  readonly accessLoaded = output<MyAccess | null>();
  /** Habits follow the rule for progress; they wait for it, so a blocked client asks for nothing. */
  readonly readable = signal(false);
  readonly training = signal<TrainingDay | null>(null);
  readonly nutrition = signal<NutritionDay | null>(null);
  readonly checkIns = signal<MyCheckIns | null>(null);

  constructor(
    private readonly accessApi: MyAccessService, private readonly trainingApi: TrainingTrackingService,
    private readonly nutritionApi: NutritionTrackingService, private readonly checkInApi: CheckInsService) {}

  ngOnInit(): void {
    const today = isoDate(new Date());
    this.accessApi.get().pipe(catchError(() => of(null))).subscribe(access => {
      this.access.set(access);
      this.accessLoaded.emit(access);
      const open = (feature: ClientFeature) => canRead(access, feature);
      this.readable.set(open('Progress'));
      if (open('Training')) this.trainingApi.myDay(today).subscribe({ next: x => this.training.set(x), error: () => undefined });
      if (open('Nutrition')) this.nutritionApi.myDay(today).subscribe({ next: x => this.nutrition.set(x), error: () => undefined });
      if (open('FormsAndCheckIns')) this.checkInApi.mine().subscribe({ next: x => this.checkIns.set(x), error: () => undefined });
    });
  }

  writable(feature: ClientFeature): boolean {
    const access = this.access();
    return !access || canWrite(access, feature);
  }
  /** The workout due next in the rotation, or null once the week's are done. */
  nextDay(day: TrainingDay) { return day.plan?.days.find(x => x.id === day.plan!.suggestedDayId) ?? null; }
  resubmitForm(data: MyCheckIns): string | null { return data.history.find(x => x.id === data.resubmitCheckInId)?.formDefinitionId ?? null; }
}
