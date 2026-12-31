import { Component, OnInit, computed, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { I18nService } from '../../core/i18n/i18n.service';
import { I18N_PIPES } from '../../shared/pipes/translate.pipe';
import { addDays, isoDate } from '../nutrition-tracking/nutrition-tracking.service';
import { CoachPlan, CoachPlansService } from './coach-plans.service';

/** How many days before the end the coach sees it coming, as with the notification. */
const NOTICE_DAYS = 7;

/** What the coach should know about their plan, or null: it ends within a week, it is due, or it is read-only. */
export function planNotice(plan: CoachPlan, today: string): 'ending' | 'due' | 'readOnly' | null {
  if (plan.status === 'Ended') return 'readOnly';
  if (plan.status === 'PastDue') return 'due';
  return plan.subscription && plan.subscription.endsOn <= addDays(today, NOTICE_DAYS) ? 'ending' : null;
}

/** A notice above every coach page while the platform plan needs attention (P26), so a refused save is no surprise. */
@Component({
  selector: 'app-plan-banner',
  standalone: true,
  imports: [RouterLink, ...I18N_PIPES],
  template: `
    @if (text(); as message) {
      <div class="plan-banner" [class.urgent]="notice() !== 'ending'" role="status">
        <span>{{ message }}</span> <a routerLink="/settings/plan">{{ 'coachPlan.mine' | translate }}</a>
      </div>
    }
  `,
  styles: [`
    .plan-banner { display: flex; flex-wrap: wrap; gap: 4px 12px; margin-bottom: 16px; padding: 12px 16px; border-radius: 10px;
      background: var(--gray-100); border-inline-start: 4px solid var(--brand); }
    .plan-banner a { color: var(--brand-ink); font-weight: 600; text-decoration: underline; }
    .plan-banner.urgent { border-inline-start-color: var(--error); }
  `],
})
export class PlanBannerComponent implements OnInit {
  private readonly plan = signal<CoachPlan | null>(null);
  readonly notice = computed(() => { const plan = this.plan(); return plan ? planNotice(plan, isoDate(new Date())) : null; });
  readonly text = computed(() => {
    const [notice, subscription] = [this.notice(), this.plan()?.subscription];
    if (!notice || !subscription) return null;
    const date = (value: string) => this.i18n.formatDate(value, 'd MMMM y');
    return this.i18n.translate(`coachPlan.banner.${notice}`, { ends: date(subscription.endsOn), readOnly: date(subscription.readOnlyFrom) });
  });
  constructor(private readonly api: CoachPlansService, private readonly i18n: I18nService) {}
  ngOnInit(): void { this.api.mine().subscribe({ next: x => this.plan.set(x), error: () => undefined }); }
}
