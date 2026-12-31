import { Component, OnInit, signal } from '@angular/core';
import { finalize } from 'rxjs';
import { I18nService } from '../../core/i18n/i18n.service';
import { StatusBadgeComponent } from '../../shared/components/status-badge/status-badge.component';
import { I18N_PIPES } from '../../shared/pipes/translate.pipe';
import { apiErrorMessage } from '../../shared/services/api-error';
import { AutomationEditorComponent } from './automation-editor.component';
import { Automation, AutomationsService, stepDetail } from './automations.service';

/** The coach's automatic steps (P31): what happens on which day after a client starts. */
@Component({
  selector: 'app-automations',
  standalone: true,
  imports: [AutomationEditorComponent, StatusBadgeComponent, ...I18N_PIPES],
  template: `
    <section class="dashboard-hero"><div>
      <p class="eyebrow">{{ 'nav.groupClients' | translate }}</p>
      <h1>{{ 'automations.title' | translate }}</h1>
      <p>{{ 'automations.intro' | translate }}</p>
    </div>
      <button type="button" class="button button-primary" (click)="edit(null)">{{ 'automations.add' | translate }}</button>
    </section>
    @if (error()) { <p class="form-error" role="alert">{{ error() }}</p> }
    @if (message()) { <p class="success-message" role="status">{{ message() }}</p> }
    @if (loading()) { <p class="muted">{{ 'common.loading' | translate }}</p> }
    @else if (!automations().length && !error()) {
      <section class="card workbench empty"><h2>{{ 'automations.empty' | translate }}</h2><p class="muted">{{ 'automations.emptyHint' | translate }}</p></section>
    }
    @for (item of automations(); track item.id) {
      <section class="card workbench automation">
        <header>
          <div>
            <h2 translate="no">{{ item.name }}</h2>
            <p class="muted">{{ (item.startsForNewClients ? 'automations.startsForNew' : 'automations.startsByHand') | translate }}
              · {{ 'automations.runsAtTime' | translate: { time: item.runsAt.slice(0, 5) } }}
              · {{ 'automations.clientCount' | translate: { count: item.clientCount } }}</p>
          </div>
          <app-status-badge [value]="item.isActive ? 'Active' : 'Inactive'" [label]="item.isActive ? 'automations.on' : 'automations.off'" />
        </header>
        <ol>
          @for (step of item.steps; track step.id) {
            <li>
              <span class="day">{{ 'automations.dayNumber' | translate: { day: step.day } }}</span>
              <span><strong>{{ step.kind | enumLabel: 'automationStepKind' }}</strong>
                @if (detail(step); as text) { <span class="detail" translate="no" [attr.dir]="step.kind === 'SendMessage' ? 'auto' : null">{{ text }}</span> }
                @else { <span class="detail missing">{{ (step.planId ? 'automations.planGone' : 'automations.formGone') | translate }}</span> }</span>
            </li>
          }
        </ol>
        <div class="form-actions">
          <button type="button" class="button button-secondary" (click)="edit(item)">{{ 'common.edit' | translate }}</button>
          <button type="button" class="link-button danger" [disabled]="busy()" (click)="remove(item)">{{ 'common.delete' | translate }}</button>
        </div>
      </section>
    }
    @if (editing(); as e) { <app-automation-editor [automation]="e.item" (closed)="editing.set(null)" (saved)="saved()" /> }
  `,
  styles: [`
    .automation, .empty { margin-bottom: 16px; }
    header { display: flex; justify-content: space-between; align-items: flex-start; gap: 12px; }
    header h2, header p { margin: 0; overflow-wrap: anywhere; }
    ol { list-style: none; margin: 14px 0; padding: 0; }
    li { display: grid; grid-template-columns: 76px minmax(0, 1fr); gap: 12px; padding: 10px 0; border-top: 1px solid var(--gray-200); }
    .day { color: var(--gray-600); font-weight: 600; }
    .detail { display: block; overflow-wrap: anywhere; white-space: pre-line; color: var(--gray-600); }
    .missing { color: var(--error); }
  `],
})
export class AutomationsComponent implements OnInit {
  readonly automations = signal<Automation[]>([]);
  readonly editing = signal<{ item: Automation | null } | null>(null);
  readonly loading = signal(true);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly message = signal('');

  constructor(private readonly api: AutomationsService, private readonly i18n: I18nService) {}

  ngOnInit(): void { this.load(); }

  detail(step: Automation['steps'][number]): string { return stepDetail(step, this.i18n); }
  edit(item: Automation | null): void { this.message.set(''); this.editing.set({ item }); }
  saved(): void { this.editing.set(null); this.message.set(this.i18n.translate('automations.saved')); this.load(); }

  remove(item: Automation): void {
    if (!confirm(this.i18n.translate('automations.confirmDelete', { name: item.name }))) return;
    this.busy.set(true); this.error.set(''); this.message.set('');
    this.api.delete(item.id).pipe(finalize(() => this.busy.set(false))).subscribe({ next: () => this.load(), error: e => this.error.set(apiErrorMessage(e)) });
  }

  private load(): void {
    this.api.list().pipe(finalize(() => this.loading.set(false))).subscribe({
      next: x => { this.automations.set(x); this.error.set(''); }, error: e => this.error.set(apiErrorMessage(e)),
    });
  }
}
