import { Component, input } from '@angular/core';
import { ControlContainer, FormsModule, NgForm } from '@angular/forms';
import { MoneyInputDirective } from '../../shared/directives/money-input.directive';
import { I18N_PIPES } from '../../shared/pipes/translate.pipe';
import { ReferenceRecord } from '../settings/reference-data.service';
import { PlanTerms } from './coach-plans.service';

/** The terms as they are typed: a price may still be empty. */
export interface TermsDraft extends Omit<PlanTerms, 'price' | 'billingMonths'> { price: number | null; billingMonths: number | null; }

/** Price, currency, period and limits: the same fields for a plan and for one coach's own terms. Part of the form around it. */
@Component({
  selector: 'app-plan-terms-fields',
  standalone: true,
  imports: [FormsModule, MoneyInputDirective, ...I18N_PIPES],
  viewProviders: [{ provide: ControlContainer, useExisting: NgForm }],
  template: `
    @let t = terms();
    <label><span>{{ 'coachPlan.price' | translate }} *</span><input type="number" min="0" max="1000000" step="0.01" name="price" #price="ngModel" appMoney [(ngModel)]="t.price" required />
      @if (price.hasError('decimals')) { <small class="field-error" role="alert">{{ 'common.twoDecimals' | translate }}</small> }</label>
    <label><span>{{ 'coachPlan.currency' | translate }} *</span><select name="currencyId" [(ngModel)]="t.currencyId" required>
      <option value="">{{ 'common.select' | translate }}</option>
      @for (c of currencies(); track c.id) { @if (c.isActive || c.id === t.currencyId) { <option [value]="c.id" translate="no">{{ c.code }} {{ c.name }}</option> } }
    </select></label>
    <label><span>{{ 'coachPlan.months' | translate }} *</span><input type="number" min="1" max="36" name="billingMonths" [(ngModel)]="t.billingMonths" required /></label>
    <label><span>{{ 'coachPlan.maxClients' | translate }}</span><input type="number" min="1" name="maxActiveClients" [(ngModel)]="t.maxActiveClients" [placeholder]="'coachPlan.noLimit' | translate" /></label>
    <label><span>{{ 'coachPlan.maxStorage' | translate }}</span><input type="number" min="0.01" step="0.01" name="storageGigabytes" [(ngModel)]="t.storageGigabytes" [placeholder]="'coachPlan.noLimit' | translate" /></label>
  `,
  styles: [`:host { display: contents; }`],
})
export class PlanTermsFieldsComponent {
  /** The form's own object, edited in place. */
  readonly terms = input.required<TermsDraft>();
  readonly currencies = input.required<ReferenceRecord[]>();
}
