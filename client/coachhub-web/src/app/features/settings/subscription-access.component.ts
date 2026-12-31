import { HttpClient } from '@angular/common/http';
import { Component, Injectable, OnInit, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import { I18nService } from '../../core/i18n/i18n.service';
import { TranslationKey } from '../../core/i18n/translations';
import { I18N_PIPES } from '../../shared/pipes/translate.pipe';
import { apiErrorMessage } from '../../shared/services/api-error';

export type RestrictableStatus = 'Expired' | 'Suspended' | 'Pending' | 'Inactive';
export type ClientFeature = 'Nutrition' | 'Training' | 'Progress' | 'FormsAndCheckIns' | 'Chat' | 'Files' | 'Calendar';
export type FeatureAccess = 'Full' | 'ReadOnly' | 'Blocked';

export interface AccessRule { status: RestrictableStatus; feature: ClientFeature; access: FeatureAccess; isDefault?: boolean; }
export interface SubscriptionSettings { durationPresets: number[]; rules: AccessRule[]; overdueSuspensionDays?: number | null; hasOwnRules?: boolean; }

/** Subscription presets and access rules (§47, §57). */
@Injectable({ providedIn: 'root' })
export class SubscriptionSettingsService {
  private readonly url = `${environment.apiBaseUrl}/settings/subscriptions`;
  constructor(private readonly http: HttpClient) {}
  get() { return this.http.get<SubscriptionSettings>(this.url); }
  save(input: SubscriptionSettings) { return this.http.put<SubscriptionSettings>(this.url, input); }
  /** A coach's way back to the Administrator's rules (P29). */
  followDefault() { return this.http.delete<SubscriptionSettings>(this.url); }
}

/**
 * The subscription rules (§47, §57): the duration presets, and for each status other than Active and each part of the
 * client area, Full, Read-only (history visible, nothing new) or Blocked. The Administrator sets the starting values;
 * a coach sets their own for their clients, and what they leave alone follows the Administrator (P29). Rules never
 * delete data.
 */
@Component({
  selector: 'app-subscription-access',
  standalone: true,
  imports: [FormsModule, ...I18N_PIPES],
  template: `
    <section class="card workbench access">
      <div class="section-heading"><h2>{{ (coach() ? 'access.coachTitle' : 'access.title') | translate }}</h2><span>{{ 'access.hint' | translate }}</span></div>
      <p class="muted">{{ (coach() ? 'access.coachIntro' : 'access.platformIntro') | translate }}</p>
      @if (error()) { <p class="form-error" role="alert">{{ error() }}</p> }
      @if (saved()) { <p class="success-message" role="status">{{ 'access.saved' | translate }}</p> }
      <label><span>{{ 'access.presets' | translate }}</span>
        <input [(ngModel)]="presets" name="presets" placeholder="1, 3, 6, 12" dir="ltr" /></label>
      <label><span>{{ 'access.overdueDays' | translate }}</span>
        <input type="number" min="0" max="90" [(ngModel)]="overdueDays" name="overdueDays" dir="ltr" />
        <small class="muted">{{ 'access.overdueDaysHint' | translate }}</small></label>
      <div class="table-scroll"><table class="access-grid">
        <thead><tr><th>{{ 'access.feature' | translate }}</th>@for (s of statuses; track s) { <th>{{ statusKey(s) | translate }}</th> }</tr></thead>
        <tbody>
          @for (f of features; track f) {
            <tr><th scope="row">{{ f | enumLabel: 'clientFeature' }}</th>
              @for (s of statuses; track s) {
                <td [attr.data-label]="statusKey(s) | translate"><select [ngModel]="cell(s, f)" (ngModelChange)="set(s, f, $event)" [name]="s + f"
                  [attr.aria-label]="'access.cellLabel' | translate: { feature: (f | enumLabel: 'clientFeature'), status: (statusKey(s) | translate) }">
                  <option value="Full">{{ 'access.full' | translate }}</option><option value="ReadOnly">{{ 'access.readOnly' | translate }}</option><option value="Blocked">{{ 'access.blocked' | translate }}</option>
                </select>@if (isOwn(s, f)) { <small class="own">{{ 'access.own' | translate }}</small> }</td>
              }
            </tr>
          }
        </tbody>
      </table></div>
      <p class="muted">{{ 'access.explain' | translate }}</p>
      <div class="form-actions">
        <button type="button" class="button button-primary" (click)="save()" [disabled]="busy()">{{ 'access.save' | translate }}</button>
        @if (!coach()) { <button type="button" class="button button-secondary" (click)="reset()" [disabled]="busy()">{{ 'access.restore' | translate }}</button> }
        @else if (hasOwnRules()) { <button type="button" class="button button-secondary" (click)="followDefault()" [disabled]="busy()">{{ 'access.followDefault' | translate }}</button> }
      </div>
    </section>
  `,
  styles: [`
    .access { display: grid; gap: 12px; } .access label { display: grid; gap: 4px; max-width: 320px; }
    .own { display: block; color: var(--brand-ink); }
    /* P18: on phones each feature becomes a card of labelled choices instead of a sideways-scrolling grid. */
    @media (max-width: 760px) {
      .access-grid { min-width: 0; }
      .access-grid thead { display: none; }
      .access-grid, .access-grid tbody, .access-grid tr, .access-grid th, .access-grid td { display: block; width: 100%; }
      .access-grid tr { padding: 10px 0; border-bottom: 1px solid var(--gray-200); }
      .access-grid th[scope=row] { padding: 0 0 6px; text-align: start; }
      .access-grid td { display: flex; align-items: center; justify-content: space-between; gap: 12px; padding: 4px 0; border: 0; }
      .access-grid td::before { content: attr(data-label); color: var(--gray-600); font-size: 14px; }
      .access-grid select { max-width: 60%; }
    }
  `],
})
export class SubscriptionAccessComponent implements OnInit {
  /** For a coach's own clients rather than the platform's starting values. */
  readonly coach = input(false);
  readonly hasOwnRules = signal(false);
  readonly statuses: RestrictableStatus[] = ['Expired', 'Suspended', 'Pending', 'Inactive'];
  readonly features: ClientFeature[] = ['Nutrition', 'Training', 'Progress', 'FormsAndCheckIns', 'Chat', 'Files', 'Calendar'];
  readonly rules = signal<AccessRule[]>([]);
  readonly busy = signal(false);
  readonly saved = signal(false);
  readonly error = signal('');
  presets = '';
  /** P22: days after an invoice's due date before its subscription is suspended; empty is off. */
  overdueDays: number | null = null;

  constructor(private readonly api: SubscriptionSettingsService, private readonly i18n: I18nService) {}

  statusKey(status: RestrictableStatus): TranslationKey { return `access.status.${status}`; }

  ngOnInit(): void { this.api.get().subscribe({ next: x => this.show(x), error: e => this.error.set(apiErrorMessage(e)) }); }

  cell(status: RestrictableStatus, feature: ClientFeature): FeatureAccess {
    return this.rules().find(x => x.status === status && x.feature === feature)?.access ?? 'Full';
  }

  /** Whether the coach set this cell differently from the Administrator, as last saved. */
  isOwn(status: RestrictableStatus, feature: ClientFeature): boolean {
    return this.coach() && this.rules().some(x => x.status === status && x.feature === feature && x.isDefault === false);
  }

  set(status: RestrictableStatus, feature: ClientFeature, access: FeatureAccess): void {
    this.rules.update(rules => rules.map(x => (x.status === status && x.feature === feature ? { ...x, access } : x)));
    this.saved.set(false);
  }

  save(): void {
    this.send({
      durationPresets: parsePresets(this.presets),
      rules: this.rules().map(({ status, feature, access }) => ({ status, feature, access })),
      overdueSuspensionDays: this.overdueDays === null || `${this.overdueDays}` === '' ? null : Number(this.overdueDays),
    });
  }

  reset(): void { this.send({ durationPresets: [1, 3, 6, 12], rules: [] }); }

  followDefault(): void {
    if (confirm(this.i18n.translate('access.confirmFollow'))) this.finish(this.api.followDefault());
  }

  private send(settings: SubscriptionSettings): void { this.finish(this.api.save(settings)); }

  private finish(request: Observable<SubscriptionSettings>): void {
    this.busy.set(true);
    request.subscribe({
      next: x => { this.show(x); this.busy.set(false); this.saved.set(true); this.error.set(''); },
      error: e => { this.busy.set(false); this.error.set(apiErrorMessage(e)); },
    });
  }

  private show(settings: SubscriptionSettings): void {
    this.hasOwnRules.set(settings.hasOwnRules ?? false);
    this.rules.set(settings.rules);
    this.presets = settings.durationPresets.join(', ');
    this.overdueDays = settings.overdueSuspensionDays ?? null;
  }
}

/** "1, 3, 6,12" → [1, 3, 6, 12]; anything that isn't a whole number is left for the API to reject. */
export function parsePresets(text: string): number[] {
  return text.split(',').map(x => x.trim()).filter(Boolean).map(Number);
}
