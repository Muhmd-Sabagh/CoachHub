import { Component, Input } from '@angular/core';
import { I18N_PIPES } from '../../shared/pipes/translate.pipe';
import { TrendChartComponent } from '../progress-tracking/trend-chart.component';
import { percentText } from '../progress-tracking/progress-tracking.service';
import { CheckInContext } from './check-ins.service';

/** What happened since the client's previous check-in (P24): weight over the last 8 weeks and adherence, for the review. */
@Component({
  selector: 'app-check-in-context',
  standalone: true,
  imports: [TrendChartComponent, ...I18N_PIPES],
  template: `
    @if (context.previousCheckInOn; as since) {
      <h3>{{ 'checkIns.sincePrevious' | translate: { date: (since | localDate: 'd MMM y') } }}</h3>
      <div class="report-metrics">
        <article><small>{{ 'checkIns.weightChange' | translate }}</small>
          <strong>@if (context.weight.changeSincePrevious !== null) { <bdi dir="ltr">{{ signed(context.weight.changeSincePrevious) }}</bdi> {{ 'unit.kg' | translate }} } @else { – }</strong></article>
        @if (context.adherence; as a) {
          <article><small>{{ 'checkIns.overallAdherence' | translate }}</small><strong>{{ percent(a.overallPercent) }}</strong></article>
          @for (x of a.areas; track x.area) {
            @if (x.percent !== null) { <article><small>{{ x.area | enumLabel: 'adherenceArea' }}</small><strong>{{ percent(x.percent) }}</strong></article> }
          }
        }
      </div>
    } @else { <p class="muted">{{ 'checkIns.firstCheckIn' | translate }}</p> }
    <h3>{{ 'checkIns.weightTrend' | translate }}</h3>
    @if (context.weight.points.length > 1) {
      <app-trend-chart [points]="context.weight.points" [series]="'progress.weight' | translate" [unit]="'unit.kg' | translate" [label]="'checkIns.weightTrend' | translate" />
    }
    @if (context.weight.points.length) {
      <details>
        <summary>{{ 'checkIns.showWeights' | translate: { count: context.weight.points.length } }}</summary>
        <ul>@for (p of context.weight.points; track p.date) { <li>{{ p.date | localDate: 'd MMM y' }}: {{ p.value | localNumber: '1.0-2' }} {{ 'unit.kg' | translate }}</li> }</ul>
      </details>
    } @else { <p class="muted">{{ 'checkIns.noWeights' | translate }}</p> }
  `,
  styles: `:host { display: grid; gap: 10px; } ul { margin: 8px 0 0; padding-inline-start: 20px; } summary { cursor: pointer; }`,
})
export class CheckInContextComponent {
  @Input({ required: true }) context!: CheckInContext;
  readonly percent = percentText;

  /** A change with its sign, so a gain and a loss can't be confused: "+0.4", "−1.2". */
  signed(value: number): string {
    return `${value > 0 ? '+' : value < 0 ? '−' : ''}${Math.abs(value)}`;
  }
}
