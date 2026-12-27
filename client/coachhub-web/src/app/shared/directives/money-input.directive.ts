import { Directive } from '@angular/core';
import { AbstractControl, NG_VALIDATORS, ValidationErrors, Validator } from '@angular/forms';

/**
 * Refuses amounts with more than two decimals, which would be rounded when saved. Template forms check `min` and
 * `max` but not `step`. The error is `decimals`.
 */
@Directive({ selector: 'input[appMoney]', standalone: true, providers: [{ provide: NG_VALIDATORS, useExisting: MoneyInputDirective, multi: true }] })
export class MoneyInputDirective implements Validator {
  validate(control: AbstractControl): ValidationErrors | null {
    const value: unknown = control.value;
    return typeof value === 'number' && Number(value.toFixed(2)) !== value ? { decimals: true } : null;
  }
}
