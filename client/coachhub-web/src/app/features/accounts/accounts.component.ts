import { Component, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Observable, finalize } from 'rxjs';
import { AuthService } from '../../core/auth/auth.service';
import { I18nService } from '../../core/i18n/i18n.service';
import { I18N_PIPES } from '../../shared/pipes/translate.pipe';
import { apiErrorMessage } from '../../shared/services/api-error';
import { AccountsService, AdministratorAccount } from './accounts.service';

const emptyDraft = () => ({ email: '', userName: '', displayName: '', password: '' });

/** Administrator accounts: who else runs the platform (P25). */
@Component({
  selector: 'app-accounts', standalone: true, imports: [FormsModule, ...I18N_PIPES], templateUrl: './accounts.component.html' })
export class AccountsComponent implements OnInit {
  readonly accounts = signal<AdministratorAccount[]>([]);
  readonly draft = signal(emptyDraft());
  readonly loading = signal(false);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly message = signal('');

  constructor(private readonly data: AccountsService, private readonly auth: AuthService, private readonly i18n: I18nService) {}

  ngOnInit(): void { this.load(); }

  load(): void {
    this.loading.set(true);
    this.data.list().pipe(finalize(() => this.loading.set(false)))
      .subscribe({ next: accounts => this.accounts.set(accounts), error: e => this.error.set(apiErrorMessage(e)) });
  }

  /** Nobody switches off the account they are using. */
  isOwn(account: AdministratorAccount): boolean { return account.id === this.auth.currentUser()?.userId; }

  create(): void {
    const draft = this.draft();
    this.run(this.data.create({ email: draft.email, displayName: draft.displayName, userName: draft.userName.trim() || null, password: draft.password || null }),
      account => { this.draft.set(emptyDraft()); return this.i18n.translate('coaches.created', { name: account.displayName }); });
  }

  toggle(account: AdministratorAccount): void {
    this.run(this.data.update(account.id, { displayName: account.displayName, isActive: !account.isActive }),
      updated => this.i18n.translate(updated.isActive ? 'coaches.nowActive' : 'coaches.nowInactive', { name: updated.displayName }));
  }

  private run(request: Observable<AdministratorAccount>, done: (account: AdministratorAccount) => string): void {
    if (this.busy()) return;
    this.busy.set(true); this.error.set(''); this.message.set('');
    request.pipe(finalize(() => this.busy.set(false))).subscribe({
      next: account => { this.message.set(done(account)); this.load(); },
      error: e => this.error.set(apiErrorMessage(e)),
    });
  }
}
