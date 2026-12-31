import { Component, OnInit, computed, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Observable, finalize } from 'rxjs';
import { I18nService } from '../../core/i18n/i18n.service';
import { StatusBadgeComponent } from '../../shared/components/status-badge/status-badge.component';
import { I18N_PIPES } from '../../shared/pipes/translate.pipe';
import { apiErrorMessage } from '../../shared/services/api-error';
import { Automation, AutomationRun, AutomationRunStep, AutomationsService, stepDetail } from './automations.service';

/** One client's automatic steps (P31): start a list, see where the client is, skip, try again or stop. */
@Component({
  selector: 'app-client-automations',
  standalone: true,
  imports: [FormsModule, RouterLink, StatusBadgeComponent, ...I18N_PIPES],
  template: `
    <section class="card workbench">
      <div class="section-heading"><h2>{{ 'automations.title' | translate }}</h2><a class="link-button" routerLink="/automations">{{ 'automations.manage' | translate }}</a></div>
      @if (error()) { <p class="form-error" role="alert">{{ error() }}</p> }
      @if (message()) { <p class="success-message" role="status">{{ message() }}</p> }
      @if (available().length) {
        <form class="filter-row" (ngSubmit)="start()">
          <label><span>{{ 'automations.startList' | translate }}</span>
            <select name="automation" [ngModel]="choice()" (ngModelChange)="choice.set($event)"><option value="">{{ 'automations.choose' | translate }}</option>
              @for (x of available(); track x.id) { <option [value]="x.id" translate="no">{{ x.name }}</option> }</select></label>
          <button class="button button-primary" [disabled]="busy() || !choice()">{{ 'automations.start' | translate }}</button>
        </form>
        <p class="muted">{{ 'automations.startHint' | translate }}</p>
      }
      @if (loading()) { <p class="muted">{{ 'common.loading' | translate }}</p> }
      @else if (!runs().length && !error()) { <p>{{ (lists().length ? 'automations.clientNone' : 'automations.noLists') | translate }}</p> }
    </section>
    @for (run of runs(); track run.id) {
      <section class="card workbench stacked-card run">
        <header>
          <div><h2 translate="no">{{ run.name }}</h2>
            <p class="muted">@switch (run.status) {
              @case ('Waiting') { {{ 'automations.waitingHint' | translate }} }
              @case ('Running') { {{ 'automations.startedOn' | translate: { date: (run.startedOn | localDate: 'd MMM y') } }} }
              @default { {{ 'automations.endedOn' | translate: { date: (run.endedAt | localDate: 'd MMM y') } }} }
            }</p></div>
          <app-status-badge [value]="run.status" enumName="automationRunStatus" [success]="run.status === 'Running' || run.status === 'Finished'" />
        </header>
        <ol>
          @for (step of run.steps; track step.id) {
            <li>
              <span class="day">{{ 'automations.dayNumber' | translate: { day: step.day } }}
                @if (step.dueOn) { <small>{{ step.dueOn | localDate: 'EEE d MMM' }}</small> }</span>
              <div><strong>{{ step.kind | enumLabel: 'automationStepKind' }}</strong>
                @if (detail(step); as text) { <span class="detail" translate="no" [attr.dir]="step.kind === 'SendMessage' ? 'auto' : null">{{ text }}</span> }
                <span class="state" [class.failed]="step.status === 'Failed'">{{ step.status | enumLabel: 'automationStepStatus' }}@if (step.problem) {: {{ step.problem | enumLabel: 'automationProblem' }}}</span></div>
              @if (run.status !== 'Stopped' && step.status === 'Failed') {
                <button type="button" class="button button-secondary" [disabled]="busy()" (click)="act(run, step, 'retry')">{{ 'automations.retry' | translate }}</button>
              } @else if (!run.endedAt && step.status === 'Pending') {
                <button type="button" class="link-button" [disabled]="busy()" (click)="act(run, step, 'skip')">{{ 'automations.skip' | translate }}</button>
              }
            </li>
          }
        </ol>
        @if (!run.endedAt) { <button type="button" class="button button-secondary" [disabled]="busy()" (click)="stop(run)">{{ 'automations.stop' | translate }}</button> }
      </section>
    }
  `,
  styles: [`
    header { display: flex; justify-content: space-between; align-items: flex-start; gap: 12px; }
    header h2, header p { margin: 0; overflow-wrap: anywhere; }
    ol { list-style: none; margin: 14px 0; padding: 0; }
    li { display: grid; grid-template-columns: 92px minmax(0, 1fr) auto; gap: 12px; align-items: start; padding: 10px 0; border-top: 1px solid var(--gray-200); }
    .day { font-weight: 600; }
    .day small { display: block; font-weight: 400; color: var(--gray-600); }
    .detail, .state { display: block; overflow-wrap: anywhere; white-space: pre-line; }
    .detail { color: var(--gray-600); }
    .state { font-size: 14px; }
    .state.failed { color: var(--error); font-weight: 600; }
    @media (max-width: 640px) { li { grid-template-columns: 80px minmax(0, 1fr); } li > button { grid-column: 2; justify-self: start; } li > .link-button { padding-inline: 0; } }
  `],
})
export class ClientAutomationsComponent implements OnInit {
  readonly clientId = input.required<string>();
  readonly lists = signal<Automation[]>([]);
  readonly runs = signal<AutomationRun[]>([]);
  readonly choice = signal('');
  readonly loading = signal(true);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly message = signal('');
  /** Lists that are switched on and that the client isn't on now. */
  readonly available = computed(() => {
    const open = new Set(this.runs().filter(x => !x.endedAt).map(x => x.automationId));
    return this.lists().filter(x => x.isActive && !open.has(x.id));
  });

  constructor(private readonly api: AutomationsService, private readonly i18n: I18nService) {}

  ngOnInit(): void {
    this.api.list().subscribe({ next: x => this.lists.set(x), error: e => this.error.set(apiErrorMessage(e)) });
    this.load();
  }

  detail(step: AutomationRunStep): string { return stepDetail(step, this.i18n); }
  start(): void { if (this.choice()) this.run(this.api.start(this.clientId(), this.choice()), this.i18n.translate('automations.started')); }
  stop(run: AutomationRun): void {
    if (confirm(this.i18n.translate('automations.confirmStop', { name: run.name }))) this.run(this.api.stop(this.clientId(), run.id));
  }
  act(run: AutomationRun, step: AutomationRunStep, action: 'skip' | 'retry'): void { this.run(this.api.step(this.clientId(), run.id, step.id, action)); }

  /** The list is read again after a refusal too: the step may have run in the meantime. */
  private run(request: Observable<void>, done = ''): void {
    this.busy.set(true); this.error.set(''); this.message.set('');
    request.pipe(finalize(() => { this.busy.set(false); this.load(); })).subscribe({
      next: () => { this.message.set(done); this.choice.set(''); }, error: e => this.error.set(apiErrorMessage(e)),
    });
  }
  private load(): void {
    this.api.runs(this.clientId()).pipe(finalize(() => this.loading.set(false))).subscribe({ next: x => this.runs.set(x), error: e => this.error.set(apiErrorMessage(e)) });
  }
}
