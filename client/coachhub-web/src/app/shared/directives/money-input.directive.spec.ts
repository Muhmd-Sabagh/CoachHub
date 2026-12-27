import { FormControl } from '@angular/forms';
import { describe, expect, it } from 'vitest';
import { MoneyInputDirective } from './money-input.directive';

describe('MoneyInputDirective', () => {
  const check = (value: number | null) => new MoneyInputDirective().validate(new FormControl(value));
  it('accepts amounts to the cent', () => {
    for (const value of [null, 0.1, 33.33, 1.005 * 100, 999999.99].map(x => (x === null ? x : Number(x.toFixed(2))))) expect(check(value)).toBeNull();
  });
  it('refuses more decimals, which would be rounded when saved', () => {
    for (const value of [33.333, 0.001]) expect(check(value)).toEqual({ decimals: true });
  });
});
