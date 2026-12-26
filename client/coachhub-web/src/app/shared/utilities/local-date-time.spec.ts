import { describe, expect, it } from 'vitest';
import { localDateTimeToIso } from './local-date-time';

describe('localDateTimeToIso', () => {
  it('sends the instant the field means where the user is', () => {
    expect(localDateTimeToIso('2027-01-05T10:00')).toBe(new Date(2027, 0, 5, 10, 0).toISOString());
  });
  it('sends nothing for an empty field', () => expect(localDateTimeToIso('')).toBeNull());
});
