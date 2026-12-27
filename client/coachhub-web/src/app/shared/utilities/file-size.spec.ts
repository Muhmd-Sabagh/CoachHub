import { TestBed } from '@angular/core/testing';
import { I18nService } from '../../core/i18n/i18n.service';
import { fileSize, fileTooLarge, uploadLimits } from './file-size';

describe('file sizes', () => {
  const i18n = () => TestBed.inject(I18nService);
  const fileOf = (bytes: number) => {
    const file = new File([''], 'over.webm');
    Object.defineProperty(file, 'size', { value: bytes });
    return file;
  };

  afterEach(() => i18n().setLanguage('en'));

  it('accepts a file at the limit and names one over it, in both languages', () => {
    const limit = uploadLimits.video * 1024 * 1024;
    expect(fileTooLarge(fileOf(limit), uploadLimits.video, i18n())).toBeNull();
    expect(fileTooLarge(fileOf(limit + 1), uploadLimits.video, i18n())).toBe('\u2068over.webm\u2069 is larger than 50 MB.');
    i18n().setLanguage('ar');
    expect(fileTooLarge(fileOf(limit + 1), uploadLimits.video, i18n())).toBe('حجم \u2068over.webm\u2069 أكبر من 50 ميغابايت.');
  });

  it('writes sizes with the unit of the language', () => {
    expect([500, 2048, 50 * 1024 * 1024].map(x => fileSize(x, i18n()))).toEqual(['500 B', '2 KB', '50.0 MB']);
    i18n().setLanguage('ar');
    expect([500, 2048, 50 * 1024 * 1024].map(x => fileSize(x, i18n()))).toEqual(['500 بايت', '2 كيلوبايت', '50.0 ميغابايت']);
  });
});
