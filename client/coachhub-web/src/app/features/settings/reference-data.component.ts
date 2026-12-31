import { Component, OnInit, WritableSignal, signal } from '@angular/core';
import { finalize } from 'rxjs';
import { AuthService } from '../../core/auth/auth.service';
import { AppConfigService } from '../../core/config/app-config.service';
import { I18nService } from '../../core/i18n/i18n.service';
import { TranslationKey } from '../../core/i18n/translations';
import { emptyPage, PagedResult } from '../../shared/models/paged-result';
import { allPages } from '../../shared/utilities/all-pages';
import { apiErrorMessage } from '../../shared/services/api-error';
import { ReferenceDataService, ReferenceKey, ReferenceRecord } from './reference-data.service';

interface Resource {
  key: ReferenceKey;
  kind: 'bilingual' | 'package' | 'currency' | 'payment';
  /** Coach-owned data belongs to the signed-in coach; platform data is Admin-managed (D7). */
  owner: 'coach' | 'platform';
}
@Component({
  selector: 'app-reference-data',
  templateUrl: './reference-data.component.html',
  standalone: false,
})
export class ReferenceDataComponent implements OnInit {
  private readonly allResources: Resource[] = [
    { key: 'packages', kind: 'package', owner: 'coach' },
    { key: 'currencies', kind: 'currency', owner: 'platform' },
    { key: 'payment-accounts', kind: 'payment', owner: 'coach' },
    { key: 'food-categories', kind: 'bilingual', owner: 'platform' },
    { key: 'exercise-categories', kind: 'bilingual', owner: 'platform' },
    { key: 'equipment', kind: 'bilingual', owner: 'platform' },
    { key: 'muscle-groups', kind: 'bilingual', owner: 'platform' },
  ];
  /** Packages and payment accounts are how a coach sells to clients, so administrators don't have them (P25). */
  readonly resources: Resource[];
  readonly resource: WritableSignal<Resource>;
  readonly page = signal<PagedResult<ReferenceRecord>>(emptyPage());
  readonly search = signal('');
  readonly appliedSearch = signal('');
  readonly active = signal('');
  readonly loading = signal(false);
  readonly saving = signal(false);
  readonly error = signal('');
  readonly editorOpen = signal(false);
  readonly editingId = signal<string | null>(null);
  readonly editor = signal(this.emptyEditor());
  /** For a package's default currency; loaded when a package is first edited. */
  readonly currencies = signal<ReferenceRecord[]>([]);
  constructor(
    readonly config: AppConfigService,
    private readonly data: ReferenceDataService,
    private readonly auth: AuthService,
    private readonly i18n: I18nService,
  ) {
    this.resources = this.allResources.filter(item => item.owner === 'platform' || !auth.isAdmin());
    this.resource = signal(this.resources[0]);
  }
  resourceKey(resource: Resource): TranslationKey { return `ref.resource.${resource.key}`; }
  addKey(resource: Resource): TranslationKey { return `ref.add.${resource.key}`; }
  /** Coaches manage their own packages and accounts; administrators the platform's data. */
  get canModify(): boolean { return this.resource().owner === 'platform' ? this.auth.isAdmin() : this.auth.isCoach(); }
  ngOnInit(): void {
    this.load();
  }
  select(resource: Resource): void {
    this.resource.set(resource);
    this.search.set('');
    this.appliedSearch.set('');
    this.active.set('');
    this.closeEditor();
    this.load(1);
  }
  applySearch(): void {
    this.appliedSearch.set(this.search().trim());
    this.load(1);
  }
  clear(): void {
    this.search.set('');
    this.appliedSearch.set('');
    this.active.set('');
    this.load(1);
  }
  load(pageNumber = this.page().pageNumber): void {
    this.loading.set(true);
    this.error.set('');
    this.data
      .list(this.resource().key, {
        pageNumber,
        pageSize: 10,
        searchTerm: this.appliedSearch(),
        isActive: this.active(),
      })
      .pipe(finalize(() => (this.loading.set(false))))
      .subscribe({
        next: (page) => (this.page.set(page)),
        error: (e) => (this.error.set(apiErrorMessage(e))),
      });
  }
  private loadCurrencies(): void {
    if (this.resource().kind !== 'package' || this.currencies().length) return;
    allPages(pageNumber => this.data.list('currencies', { pageNumber, pageSize: 100 })).subscribe({ next: x => this.currencies.set(x), error: e => this.error.set(apiErrorMessage(e)) });
  }
  /** A retired currency is offered only to the package that already uses it. */
  currencyChoices(): ReferenceRecord[] { return this.currencies().filter(x => x.isActive || x.id === this.editor().defaultCurrencyId); }
  /** Price and currency go together. */
  get priceIncomplete(): boolean {
    const { defaultPrice, defaultCurrencyId } = this.editor();
    return this.resource().kind === 'package' && (defaultPrice !== null) !== !!defaultCurrencyId;
  }
  create(): void {
    this.loadCurrencies();
    this.error.set('');
    this.editingId.set(null);
    this.editor.set(this.emptyEditor());
    this.editorOpen.set(true);
  }
  edit(item: ReferenceRecord): void {
    this.loadCurrencies();
    this.error.set('');
    this.editingId.set(item.id);
    this.editor.set({
      nameEn: item.nameEn ?? '',
      nameAr: item.nameAr ?? '',
      name: item.name ?? '',
      code: item.code ?? '',
      symbol: item.symbol ?? '',
      description: item.description ?? '',
      details: item.details ?? '',
      defaultPrice: item.defaultPrice ?? null,
      defaultCurrencyId: item.defaultCurrencyId ?? '',
      defaultDurationMonths: item.defaultDurationMonths ?? null,
      isActive: item.isActive,
    });
    this.editorOpen.set(true);
  }
  closeEditor(): void {
    this.editorOpen.set(false);
    this.editingId.set(null);
    this.error.set('');
  }
  save(): void {
    const input = this.payload();
    this.saving.set(true);
    this.error.set('');
    const editingId = this.editingId();
    const request = editingId
      ? this.data.update(this.resource().key, editingId, input)
      : this.data.create(this.resource().key, input);
    request.pipe(finalize(() => (this.saving.set(false)))).subscribe({
      next: () => {
        this.closeEditor();
        this.load();
      },
      error: (e) => (this.error.set(apiErrorMessage(e))),
    });
  }
  remove(item: ReferenceRecord): void {
    if (!confirm(this.i18n.translate('common.confirmDelete', { name: this.displayName(item) }))) return;
    this.data
      .delete(this.resource().key, item.id)
      .subscribe({ next: () => this.load(), error: (e) => (this.error.set(apiErrorMessage(e))) });
  }
  displayName(item: ReferenceRecord): string {
    return item.nameEn ? this.i18n.name({ nameEn: item.nameEn, nameAr: item.nameAr }) : item.name ?? item.code ?? '';
  }
  private emptyEditor() {
    return {
      nameEn: '',
      nameAr: '',
      name: '',
      code: '',
      symbol: '',
      description: '',
      details: '',
      defaultPrice: null as number | null,
      defaultCurrencyId: '',
      defaultDurationMonths: null as number | null,
      isActive: true,
    };
  }
  private payload(): object {
    switch (this.resource().kind) {
      case 'currency':
        return {
          code: this.editor().code,
          name: this.editor().name,
          symbol: this.editor().symbol || null,
          isActive: this.editor().isActive,
        };
      case 'payment':
        return {
          name: this.editor().name,
          details: this.editor().details || null,
          isActive: this.editor().isActive,
        };
      case 'package':
        return {
          nameEn: this.editor().nameEn,
          nameAr: this.editor().nameAr || null,
          description: this.editor().description || null,
          defaultPrice: this.editor().defaultPrice,
          defaultCurrencyId: this.editor().defaultCurrencyId || null,
          defaultDurationMonths: this.editor().defaultDurationMonths,
          isActive: this.editor().isActive,
        };
      default:
        return {
          nameEn: this.editor().nameEn,
          nameAr: this.editor().nameAr || null,
          isActive: this.editor().isActive,
        };
    }
  }
}
