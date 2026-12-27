import { Component, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Subscription, finalize } from 'rxjs';
import { I18nService } from '../../core/i18n/i18n.service';
import { Language } from '../../core/i18n/translations';
import { I18N_PIPES } from '../../shared/pipes/translate.pipe';
import { apiErrorMessage } from '../../shared/services/api-error';
import { allPages } from '../../shared/utilities/all-pages';
import { Client } from '../clients/clients.service';
import { PlanVersion, PlansService, SavedPlan } from '../plans/plans.service';
import { DeliveredPlan, DeliveryChannel, OperationsService, contactFor } from './operations.service';

interface Variant { id: string; nameEn: string; nameAr?: string | null; }

/** Records a plan sent to a client, down to its version (D4) and diet variant, and lists what was sent before. */
@Component({
  selector: 'app-plan-delivery', standalone: true, imports: [FormsModule, ...I18N_PIPES],
  template: `
    <section class="card workbench">
      <div class="section-heading"><h2>{{ 'ops.delivered' | translate }}</h2><span>{{ 'ops.immutable' | translate }}</span></div>
      @if (error()) { <p class="form-error" role="alert">{{ error() }}</p> }
      @if (recorded()) { <p class="success-message" role="status">{{ 'ops.deliveryRecorded' | translate }}</p> }
      <form class="form-grid" #form="ngForm" (ngSubmit)="deliver()">
        <label><span>{{ 'common.client' | translate }}</span><select name="client" [ngModel]="clientId()" (ngModelChange)="chooseClient($event)" required>
          <option value="">{{ 'common.select' | translate }}</option>
          @for (c of clients(); track c.id) { <option [value]="c.id" translate="no">{{ c.name }}{{ c.email ? ' · ' + c.email : '' }}</option> }
        </select></label>
        <label><span>{{ 'ops.plan' | translate }}</span><select name="plan" [ngModel]="planId()" (ngModelChange)="choosePlan($event)" [disabled]="!plans().length" required>
          <option value="">{{ 'common.select' | translate }}</option>
          @for (p of plans(); track p.id) { <option [value]="p.id" translate="no">{{ p | localName }} · {{ p.planType | enumLabel: 'planType' }}</option> }
        </select>@if (clientId() && !loading() && !plans().length) { <small>{{ 'ops.noPlans' | translate }}</small> }</label>
        <label><span>{{ 'ops.version' | translate }}</span><select name="version" [ngModel]="version()" (ngModelChange)="chooseVersion($event)" [disabled]="!versions().length" required>
          <option [ngValue]="null">{{ 'common.select' | translate }}</option>
          @for (v of versions(); track v.id) { <option [ngValue]="v.versionNumber">{{ v.versionNumber }} · {{ v.status | enumLabel: 'planRevisionStatus' }}</option> }
        </select></label>
        @if (plan()?.planType === 'Diet') {
          <label><span>{{ 'ops.variant' | translate }}</span><select name="variant" [ngModel]="variantId()" (ngModelChange)="variantId.set($event)" [disabled]="!variants().length" required>
            <option value="">{{ 'common.select' | translate }}</option>
            @for (v of variants(); track v.id) { <option [value]="v.id" translate="no">{{ v | localName }}</option> }
          </select></label>
        }
        <label><span>{{ 'ops.language' | translate }}</span><select name="language" [ngModel]="language()" (ngModelChange)="language.set($event)">
          <option value="en" translate="no">English</option><option value="ar" translate="no">العربية</option>
        </select></label>
        <label><span>{{ 'ops.channel' | translate }}</span><select name="channel" [ngModel]="channel()" (ngModelChange)="chooseChannel($event)">
          <option value="Download">{{ 'ops.channel.Download' | translate }}</option><option value="Email">{{ 'ops.channel.Email' | translate }}</option><option value="WhatsApp">{{ 'ops.channel.WhatsApp' | translate }}</option>
        </select></label>
        @if (channel() !== 'Download') {
          <label><span>{{ (channel() === 'Email' ? 'ops.email' : 'ops.phone') | translate }}</span><input name="recipient" [type]="channel() === 'Email' ? 'email' : 'tel'" [ngModel]="recipient()" (ngModelChange)="recipient.set($event)" required /></label>
        }
        <button class="button button-primary span-2" [disabled]="busy() || form.invalid">{{ 'ops.recordDelivery' | translate }}</button>
      </form>
      @if (clientId() && history().length) {
        <div class="table-scroll"><table>
          <thead><tr><th>{{ 'ops.sentOn' | translate }}</th><th>{{ 'ops.plan' | translate }}</th><th>{{ 'ops.version' | translate }}</th><th>{{ 'ops.channel' | translate }}</th></tr></thead>
          <tbody>@for (d of history(); track d.id) {
            <tr><td>{{ d.deliveredAt | localDate: 'd MMM y, HH:mm' }}</td><td><strong translate="no"><bdi>{{ d.planName }}</bdi></strong><small>{{ d.planType | enumLabel: 'planType' }}</small></td>
              <td>{{ d.versionNumber ?? '—' }}</td><td>{{ channelKey(d.channel) | translate }}</td></tr>
          }</tbody>
        </table></div>
      }
    </section>`,
})
export class PlanDeliveryComponent {
  readonly clients = input.required<Client[]>();
  readonly clientId = signal('');
  readonly plans = signal<SavedPlan[]>([]);
  readonly planId = signal('');
  readonly versions = signal<PlanVersion[]>([]);
  readonly version = signal<number | null>(null);
  readonly variants = signal<Variant[]>([]);
  readonly variantId = signal('');
  readonly language = signal<Language>('en');
  readonly channel = signal<DeliveryChannel>('Download');
  readonly recipient = signal('');
  readonly history = signal<DeliveredPlan[]>([]);
  readonly loading = signal(false);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly recorded = signal(false);
  /** One lookup per picker: a newer choice cancels the answer to the previous one. */
  private planLookup?: Subscription;
  private versionLookup?: Subscription;
  private variantLookup?: Subscription;
  private historyLookup?: Subscription;

  constructor(private readonly data: OperationsService, private readonly plansApi: PlansService, i18n: I18nService) {
    this.language.set(i18n.language());
  }

  plan(): SavedPlan | undefined { return this.plans().find(x => x.id === this.planId()); }
  channelKey(channel: DeliveryChannel) { return `ops.channel.${channel}` as const; }

  chooseClient(clientId: string): void {
    this.planLookup?.unsubscribe(); this.historyLookup?.unsubscribe();
    this.clientId.set(clientId);
    this.recorded.set(false); this.error.set('');
    this.plans.set([]); this.history.set([]);
    this.choosePlan('');
    this.fillRecipient();
    if (!clientId) return;
    this.loading.set(true);
    this.planLookup = allPages(pageNumber => this.plansApi.list({ clientId, pageNumber, pageSize: 100 }))
      .pipe(finalize(() => this.loading.set(false)))
      .subscribe({ next: plans => this.plans.set(plans), error: e => this.error.set(apiErrorMessage(e)) });
    this.loadHistory();
  }

  choosePlan(planId: string): void {
    this.versionLookup?.unsubscribe();
    this.planId.set(planId);
    this.versions.set([]);
    this.chooseVersion(null);
    const plan = this.plan();
    if (!plan) return;
    this.versionLookup = this.plansApi.versions(plan.planType, planId).subscribe({
      next: versions => { this.versions.set(versions); this.chooseVersion(versions.find(x => x.isCurrent)?.versionNumber ?? null); },
      error: e => this.error.set(apiErrorMessage(e)),
    });
  }

  /** Variants belong to a version, so another version brings its own. */
  chooseVersion(version: number | null): void {
    this.variantLookup?.unsubscribe();
    this.version.set(version);
    this.variants.set([]); this.variantId.set('');
    const plan = this.plan();
    if (version === null || plan?.planType !== 'Diet') return;
    this.variantLookup = this.plansApi.version('Diet', plan.id, version).subscribe({
      next: content => {
        const variants: Variant[] = content.variants ?? [];
        this.variants.set(variants);
        if (variants.length === 1) this.variantId.set(variants[0].id);
      },
      error: e => this.error.set(apiErrorMessage(e)),
    });
  }

  chooseChannel(channel: DeliveryChannel): void { this.channel.set(channel); this.fillRecipient(); }

  deliver(): void {
    const plan = this.plan();
    if (this.busy() || !plan) return;
    this.busy.set(true); this.error.set(''); this.recorded.set(false);
    this.data.deliver({
      clientId: this.clientId(), planType: plan.planType, planId: plan.id, versionNumber: this.version(),
      variantId: plan.planType === 'Diet' ? this.variantId() : null, language: this.language(), channel: this.channel(),
      recipient: this.channel() === 'Download' ? null : this.recipient(),
    }).pipe(finalize(() => this.busy.set(false))).subscribe({
      next: () => { this.recorded.set(true); this.choosePlan(''); this.loadHistory(); },
      error: e => this.error.set(apiErrorMessage(e)),
    });
  }

  private loadHistory(): void {
    this.historyLookup?.unsubscribe();
    this.historyLookup = this.data.deliveries(this.clientId()).subscribe({
      next: history => this.history.set(history), error: e => this.error.set(apiErrorMessage(e)),
    });
  }
  private fillRecipient(): void {
    const client = this.clients().find(x => x.id === this.clientId());
    const channel = this.channel();
    this.recipient.set(client && channel !== 'Download' ? contactFor(client, channel) : '');
  }
}
