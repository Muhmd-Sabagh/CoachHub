import { Component, Input } from '@angular/core';
import { EnumName } from '../../../core/i18n/enum-labels';
import { TranslationKey } from '../../../core/i18n/translations';
import { I18N_PIPES } from '../../pipes/translate.pipe';

/**
 * A status pill. Give it an enum value with its enum (`enumName="clientStatus"`) or a translation key (`label`); it shows
 * the label in the interface language (P21), never the raw name.
 */
@Component({
  selector: 'app-status-badge',
  template: `<span [class]="'status-badge ' + tone">{{
    label ? (label | translate) : enumName ? (value | enumLabel: enumName) : value
  }}</span>`,
  imports: [...I18N_PIPES],
})
export class StatusBadgeComponent {
  @Input() value = '';
  @Input() enumName?: EnumName;
  @Input() label?: TranslationKey;
  /** Shown in the brand colour; by default the values that mean "fine". */
  @Input() success?: boolean;
  /** Good, needs attention, or a problem; anything else stays neutral. The words always say it too. */
  get tone(): 'success' | 'warning' | 'danger' | 'neutral' {
    return this.success === undefined ? statusTone(this.value) : this.success ? 'success' : 'neutral';
  }
}

const tones: Record<string, 'success' | 'warning' | 'danger'> = {
  Active: 'success', Published: 'success', OnPlan: 'success', OnTrack: 'success', Paid: 'success', Trial: 'success',
  NeedsReview: 'warning', PartiallyPaid: 'warning', Pending: 'warning', Suspended: 'warning', PastDue: 'warning',
  SubscriptionExpired: 'danger', CheckInOverdue: 'danger', Ended: 'danger', Expired: 'danger', Overdue: 'danger',
};
/** The color of a status, shared by every pill. */
export function statusTone(value: string): 'success' | 'warning' | 'danger' | 'neutral' {
  return tones[value] ?? 'neutral';
}
