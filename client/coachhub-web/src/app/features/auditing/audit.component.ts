import { Component, OnInit, computed, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { finalize } from 'rxjs';
import { emptyPage, PagedResult } from '../../shared/models/paged-result';
import { I18N_PIPES } from '../../shared/pipes/translate.pipe';
import { AuthService } from '../../core/auth/auth.service';
import { apiErrorMessage } from '../../shared/services/api-error';
import { allPages } from '../../shared/utilities/all-pages';
import { localDateTimeToIso } from '../../shared/utilities/local-date-time';
import { Client, ClientsService } from '../clients/clients.service';
import { AuditRecord, AuditService } from './audit.service';

const coachEntityTypes = [
  'Client', 'ClientTransfer', 'Subscription', 'Invoice', 'Payment', 'FormDefinition', 'FormSubmission', 'DietPlan', 'Meal', 'WorkoutPlan',
  'WorkoutDay', 'FoodItem', 'FoodItemChange', 'Exercise', 'ExerciseChange', 'Package', 'MediaAsset', 'User', 'UserSession',
  'CoachClientRules', 'CoachAccessRule', 'ClientHandover', 'Automation', 'AutomationRun', 'AutomationRunStep', 'Habit', 'HabitLog', 'GroupMessage',
  'CoachSubscription', 'CoachPayment',
];
const adminEntityTypes = [
  'Coach', 'PlatformPlan', 'CoachSubscription', 'CoachPayment', 'User', 'UserSession', 'FoodItem', 'Exercise', 'TestDefinition', 'FoodCategory', 'ExerciseCategory', 'Equipment', 'MuscleGroup',
  'Currency', 'Brand', 'PlatformSettings', 'SubscriptionAccessRule', 'MediaAsset', 'DataExport',
];

@Component({
  selector: 'app-audit',
  templateUrl: './audit.component.html',
  standalone: true,
  imports: [FormsModule, ...I18N_PIPES],
})
export class AuditComponent implements OnInit {
  readonly page = signal<PagedResult<AuditRecord>>(emptyPage());
  readonly search = signal('');
  readonly entityType = signal('');
  readonly clientId = signal('');
  readonly operation = signal('');
  readonly expanded = signal<string | null>(null);
  readonly actorKind = signal('');
  readonly occurredFrom = signal('');
  readonly occurredTo = signal('');
  readonly loading = signal(false);
  readonly error = signal('');

  private applied = this.filters();

  readonly clients = signal<Client[]>([]);
  private readonly clientNames = computed(() => new Map(this.clients().map(client => [client.id, client.name])));

  /** Administrators read what administrators did, so there is no client and only one role to filter by (P25). */
  readonly isAdmin: boolean;
  readonly entityTypes: string[];

  constructor(private readonly data: AuditService, private readonly clientsApi: ClientsService, auth: AuthService) {
    this.isAdmin = auth.isAdmin();
    this.entityTypes = this.isAdmin ? adminEntityTypes : coachEntityTypes;
  }

  ngOnInit(): void {
    if (!this.isAdmin) allPages(pageNumber => this.clientsApi.list({ pageNumber, pageSize: 100, sortBy: 'name' }))
      .subscribe({ next: clients => this.clients.set(clients), error: e => this.error.set(apiErrorMessage(e)) });
    this.load(1);
  }

  applySearch(): void {
    this.applied = this.filters();
    this.load(1);
  }

  reset(): void {
    this.search.set('');
    this.entityType.set('');
    this.clientId.set('');
    this.operation.set('');
    this.actorKind.set('');
    this.occurredFrom.set('');
    this.occurredTo.set('');
    this.applySearch();
  }

  load(pageNumber = this.page().pageNumber): void {
    this.loading.set(true);
    this.error.set('');
    this.data.list({ pageNumber, pageSize: 20, ...this.applied })
      .pipe(finalize(() => (this.loading.set(false))))
      .subscribe({
        next: (page) => (this.page.set(page)),
        error: (error) => (this.error.set(apiErrorMessage(error))),
      });
  }

  previous(): void {
    if (this.page().pageNumber > 1) this.load(this.page().pageNumber - 1);
  }

  next(): void {
    if (this.page().pageNumber < this.page().totalPages) this.load(this.page().pageNumber + 1);
  }

  readonly operations = ['Create', 'Update', 'Delete'];
  readonly actorKinds = ['Administrator', 'Coach', 'Client', 'System'];

  /** The actor's name; without one, the role is shown in the next line only. */
  actor(record: AuditRecord): string {
    return record.actorDisplayName || '—';
  }

  /** Null for a client who was deleted or moved to another coach; the trail keeps their entries. */
  clientName(id: string): string | null { return this.clientNames().get(id) ?? null; }

  toggle(record: AuditRecord): void {
    this.expanded.set(this.expanded() === record.id ? null : record.id);
  }

  /** Shows only this client's history (§58: the affected client). */
  showClient(clientId: string): void {
    this.clientId.set(clientId);
    this.applySearch();
  }

  value(value: unknown): string { return formatAuditValue(value); }

  private filters() {
    return {
      searchTerm: this.search().trim() || undefined,
      entityType: this.entityType() || undefined,
      clientId: this.clientId() || undefined,
      operation: this.operation() || undefined,
      actorKind: this.actorKind() || undefined,
      occurredFrom: localDateTimeToIso(this.occurredFrom()) ?? undefined,
      occurredTo: localDateTimeToIso(this.occurredTo()) ?? undefined,
    };
  }
}

/** A readable audit value: "—" for none, text as is, other JSON compactly. */
export function formatAuditValue(value: unknown): string {
  if (value === undefined || value === null) return '—';
  if (typeof value === 'string') return value === '' ? '""' : value;
  return JSON.stringify(value);
}
