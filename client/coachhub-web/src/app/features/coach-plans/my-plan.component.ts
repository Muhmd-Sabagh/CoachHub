import { Component, OnInit, signal } from '@angular/core';
import { I18N_PIPES } from '../../shared/pipes/translate.pipe';
import { apiErrorMessage } from '../../shared/services/api-error';
import { CoachPlan, CoachPlansService } from './coach-plans.service';
import { PlanOverviewComponent } from './plan-overview.component';

/** The coach's own plan with the platform (P26): limits, end date and payments. The administrator changes them. */
@Component({
  selector: 'app-my-plan',
  standalone: true,
  imports: [PlanOverviewComponent, ...I18N_PIPES],
  template: `
    @if (error()) { <p class="form-error" role="alert">{{ error() }}</p> }
    <section class="card workbench">
      <div class="section-heading"><h2>{{ 'coachPlan.mine' | translate }}</h2></div>
      <p class="muted">{{ (plan()?.status === 'None' ? 'coachPlan.mineNone' : 'coachPlan.mineIntro') | translate }}</p>
      @if (plan(); as p) { <app-plan-overview [plan]="p" /> }
      @else if (!error()) { <p class="table-message">{{ 'common.loading' | translate }}</p> }
    </section>
  `,
})
export class MyPlanComponent implements OnInit {
  readonly plan = signal<CoachPlan | null>(null);
  readonly error = signal('');
  constructor(private readonly api: CoachPlansService) {}
  ngOnInit(): void { this.api.mine().subscribe({ next: x => this.plan.set(x), error: e => this.error.set(apiErrorMessage(e)) }); }
}
