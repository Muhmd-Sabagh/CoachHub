import { Component, OnInit, signal } from '@angular/core';
import { I18N_PIPES } from '../../shared/pipes/translate.pipe';
import { apiErrorMessage } from '../../shared/services/api-error';
import { allPages } from '../../shared/utilities/all-pages';
import { BillingComponent } from '../billing/billing.component';
import { Client, ClientsService } from '../clients/clients.service';
import { PlanDeliveryComponent } from './plan-delivery.component';
import { ReminderFormComponent } from './reminder-form.component';

@Component({
  selector: 'app-operations', standalone: true, templateUrl: './operations.component.html',
  imports: [BillingComponent, PlanDeliveryComponent, ReminderFormComponent, ...I18N_PIPES],
  styles: `app-billing, app-reminder-form, app-plan-delivery { display: block; } app-billing, app-reminder-form { margin-bottom: 24px; }`,
})
export class OperationsComponent implements OnInit {
  readonly clients = signal<Client[]>([]);
  readonly error = signal('');

  constructor(private readonly clientsApi: ClientsService) {}

  ngOnInit(): void {
    allPages(pageNumber => this.clientsApi.list({ pageNumber, pageSize: 100, sortBy: 'name' }))
      .subscribe({ next: clients => this.clients.set(clients), error: e => this.error.set(apiErrorMessage(e)) });
  }
}
