import { Component, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { finalize } from 'rxjs';
import { I18nService } from '../../core/i18n/i18n.service';
import { emptyPage, PagedResult } from '../../shared/models/paged-result';
import { DialogDirective } from '../../shared/directives/dialog.directive';
import { I18N_PIPES } from '../../shared/pipes/translate.pipe';
import { apiErrorMessage } from '../../shared/services/api-error';
import { fileSize } from '../../shared/utilities/file-size';
import { saveFile } from '../reports/reports.service';
import { SettingsService } from '../settings/settings.service';
import { Coach, CoachesService } from './coaches.service';

/** Administrators manage coaches (tenants) and their login accounts (§2 Admin, §56). */
@Component({
  selector: 'app-coaches', standalone: true, imports: [DialogDirective, FormsModule, ...I18N_PIPES], templateUrl: './coaches.component.html' })
export class CoachesComponent implements OnInit {
  readonly page = signal<PagedResult<Coach>>(emptyPage());
  readonly search = signal('');
  readonly loading = signal(false);
  readonly saving = signal(false);
  readonly error = signal('');
  readonly message = signal('');
  readonly editor = signal(this.emptyEditor());
  /** The coach whose web addresses are open, and what the form holds. */
  readonly hosts = signal<{ coach: Coach; subdomain: string; customDomain: string } | null>(null);
  readonly hostsError = signal('');

  constructor(private readonly data: CoachesService, private readonly settings: SettingsService, private readonly i18n: I18nService) {}

  ngOnInit(): void { this.load(1); }

  load(pageNumber = this.page().pageNumber): void {
    this.loading.set(true);
    this.data.list({ pageNumber, pageSize: 20, searchTerm: this.search().trim() })
      .pipe(finalize(() => (this.loading.set(false))))
      .subscribe({ next: page => (this.page.set(page)), error: e => (this.error.set(apiErrorMessage(e))) });
  }

  create(): void {
    this.saving.set(true); this.error.set(''); this.message.set('');
    this.data.create({
      displayName: this.editor().displayName,
      email: this.editor().email,
      userName: this.editor().userName.trim() || null,
      password: this.editor().password || null
    }).pipe(finalize(() => (this.saving.set(false)))).subscribe({
      next: coach => { this.message.set(this.i18n.translate('coaches.created', { name: coach.displayName })); this.editor.set(this.emptyEditor()); this.load(1); },
      error: e => (this.error.set(apiErrorMessage(e)))
    });
  }

  toggle(coach: Coach): void {
    this.error.set(''); this.message.set('');
    this.data.update(coach.id, { displayName: coach.displayName, isActive: !coach.isActive }).subscribe({
      next: updated => { this.message.set(this.i18n.translate(updated.isActive ? 'coaches.nowActive' : 'coaches.nowInactive', { name: updated.displayName })); this.load(); },
      error: e => (this.error.set(apiErrorMessage(e)))
    });
  }

  size(bytes: number): string { return fileSize(bytes, this.i18n); }

  export(): void {
    this.error.set('');
    this.data.export().subscribe({ next: file => saveFile(file), error: e => this.error.set(apiErrorMessage(e)) });
  }

  openHosts(coach: Coach): void {
    this.error.set(''); this.message.set(''); this.hostsError.set('');
    this.settings.hosts(coach.id).subscribe({
      next: hosts => this.hosts.set({ coach, subdomain: hosts.subdomain ?? '', customDomain: hosts.customDomain ?? '' }),
      error: e => this.error.set(apiErrorMessage(e)),
    });
  }

  saveHosts(): void {
    const draft = this.hosts();
    if (!draft || this.saving()) return;
    this.saving.set(true); this.hostsError.set('');
    this.settings.setHosts(draft.coach.id, { subdomain: draft.subdomain.trim() || null, customDomain: draft.customDomain.trim() || null })
      .pipe(finalize(() => this.saving.set(false))).subscribe({
        next: () => { this.hosts.set(null); this.message.set(this.i18n.translate('brand.hostsSaved')); },
        error: e => this.hostsError.set(apiErrorMessage(e)),
      });
  }

  private emptyEditor() { return { displayName: '', email: '', userName: '', password: '' }; }
}
