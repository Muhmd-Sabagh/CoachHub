import { Component, computed, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { finalize } from 'rxjs';
import { I18N_PIPES } from '../../shared/pipes/translate.pipe';
import { apiErrorMessage } from '../../shared/services/api-error';
import { Client } from '../clients/clients.service';
import { Account, OperationsService } from './operations.service';

const emptyDraft = () => ({ email: '', userName: '', displayName: '', password: '', clientId: '', role: 'Client' });

/** Administrators create client and administrator logins; a client's login is linked to a client without one. */
@Component({
  selector: 'app-account-form', standalone: true, imports: [FormsModule, ...I18N_PIPES],
  template: `
    <article class="card workbench">
      <div class="section-heading"><h2>{{ 'ops.provision' | translate }}</h2><span>{{ 'ops.users' | translate: { count: accounts().length } }}</span></div>
      @if (error()) { <p class="form-error" role="alert">{{ error() }}</p> }
      @if (created()) { <p class="success-message" role="status">{{ 'ops.accountCreated' | translate }}</p> }
      <form class="form-grid" #form="ngForm" (ngSubmit)="create()">
        <label><span>{{ 'ops.role' | translate }}</span><select name="role" [(ngModel)]="draft().role">
          <option value="Client">{{ 'Client' | enumLabel: 'role' }}</option><option value="Administrator">{{ 'Administrator' | enumLabel: 'role' }}</option>
        </select></label>
        @if (draft().role === 'Client') {
          <label><span>{{ 'common.client' | translate }}</span><select name="client" [ngModel]="draft().clientId" (ngModelChange)="chooseClient($event)" required>
            <option value="">{{ 'common.select' | translate }}</option>
            @for (c of candidates(); track c.id) { <option [value]="c.id" translate="no">{{ c.name }}{{ c.email ? ' · ' + c.email : '' }}</option> }
          </select><small>{{ 'ops.clientsWithoutLogin' | translate }}</small></label>
        }
        <label><span>{{ 'ops.email' | translate }}</span><input type="email" name="email" [(ngModel)]="draft().email" required email /></label>
        <label><span>{{ 'ops.displayName' | translate }}</span><input name="displayName" maxlength="200" [(ngModel)]="draft().displayName" required /></label>
        <label><span>{{ 'ops.userName' | translate }}</span><input name="userName" autocomplete="off" [(ngModel)]="draft().userName" [placeholder]="'ops.userNameHint' | translate" /></label>
        <label><span>{{ 'ops.password' | translate }}</span><input type="password" name="password" autocomplete="new-password" [(ngModel)]="draft().password" /></label>
        <button class="button button-primary span-2" [disabled]="busy() || form.invalid">{{ 'ops.createAccount' | translate }}</button>
      </form>
    </article>`,
})
export class AccountFormComponent {
  readonly clients = input.required<Client[]>();
  readonly accounts = input.required<Account[]>();
  readonly changed = output<void>();
  readonly draft = signal(emptyDraft());
  readonly busy = signal(false);
  readonly error = signal('');
  readonly created = signal(false);
  /** A client has at most one login, so those with one are not offered. */
  readonly candidates = computed(() => {
    const taken = new Set(this.accounts().map(account => account.clientId));
    return this.clients().filter(client => !taken.has(client.id));
  });

  constructor(private readonly data: OperationsService) {}

  /** Fills in the client's own name and email; both can still be changed. */
  chooseClient(clientId: string): void {
    const client = this.clients().find(x => x.id === clientId);
    this.draft.update(draft => ({ ...draft, clientId, ...(client && { email: client.email ?? '', displayName: client.name }) }));
  }

  create(): void {
    if (this.busy()) return;
    const draft = this.draft();
    this.busy.set(true); this.error.set(''); this.created.set(false);
    this.data.createAccount({
      email: draft.email, displayName: draft.displayName, role: draft.role, userName: draft.userName || null, password: draft.password || null,
      clientId: draft.role === 'Client' ? draft.clientId : null,
    }).pipe(finalize(() => this.busy.set(false))).subscribe({
      next: () => { this.draft.set(emptyDraft()); this.created.set(true); this.changed.emit(); },
      error: e => this.error.set(apiErrorMessage(e)),
    });
  }
}
