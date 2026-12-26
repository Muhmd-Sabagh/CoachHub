import { Component, OnInit, signal } from '@angular/core';
import { AuthService } from '../../core/auth/auth.service';
import { I18N_PIPES } from '../../shared/pipes/translate.pipe';
import { apiErrorMessage } from '../../shared/services/api-error';
import { allPages } from '../../shared/utilities/all-pages';
import { BillingComponent } from '../billing/billing.component';
import { Client, ClientsService } from '../clients/clients.service';
import { AccountFormComponent } from './account-form.component';
import { Account, OperationsService } from './operations.service';
import { PlanDeliveryComponent } from './plan-delivery.component';
import { ReminderFormComponent } from './reminder-form.component';

@Component({
  selector: 'app-operations', standalone: true, templateUrl: './operations.component.html',
  imports: [AccountFormComponent, BillingComponent, PlanDeliveryComponent, ReminderFormComponent, ...I18N_PIPES],
  styles: `app-billing, app-plan-delivery { display: block; } app-billing, .report-columns { margin-bottom: 24px; }`,
})
export class OperationsComponent implements OnInit {
  readonly accounts = signal<Account[]>([]);
  readonly clients = signal<Client[]>([]);
  readonly error = signal('');

  constructor(private readonly data: OperationsService, private readonly clientsApi: ClientsService, private readonly auth: AuthService) {}

  /** Platform administration (accounts) is Admin-only; coaching operations are open to coaches. */
  get isAdmin() { return this.auth.isAdmin(); }

  ngOnInit(): void {
    allPages(pageNumber => this.clientsApi.list({ pageNumber, pageSize: 100, sortBy: 'name' }))
      .subscribe({ next: clients => this.clients.set(clients), error: e => this.error.set(apiErrorMessage(e)) });
    if (this.isAdmin) this.loadAccounts();
  }
  loadAccounts(): void {
    this.data.accounts().subscribe({ next: accounts => this.accounts.set(accounts), error: e => this.error.set(apiErrorMessage(e)) });
  }
}
