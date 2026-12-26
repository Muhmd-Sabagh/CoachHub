import { describe, expect, it } from 'vitest';
import { dayAxis, dayNumber } from './trend-chart.component';

describe('trend chart date axis', () => {
  it('spaces entries by the days between them, across months and clock changes', () => {
    expect(dayNumber('2026-12-26') - dayNumber('2026-11-26')).toBe(30);
    expect(dayNumber('2026-11-02') - dayNumber('2026-11-01')).toBe(1);
  });

  it('labels whole days only, and always covers every entry', () => {
    expect(dayAxis([])).toEqual({});
    expect(dayAxis([10])).toEqual({ min: 10, max: 11, tickAmount: 1 });
    expect(dayAxis([10, 12])).toEqual({ min: 10, max: 12, tickAmount: 2 });
    expect(dayAxis([60, 10, 11])).toEqual({ min: 10, max: 62, tickAmount: 4 });
  });
});
