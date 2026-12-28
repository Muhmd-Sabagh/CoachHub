import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { ThemeService, contrast, readable } from './theme.service';

const token = (name: string) => document.documentElement.style.getPropertyValue(name);

describe('ThemeService', () => {
  beforeEach(() => { localStorage.clear(); document.documentElement.removeAttribute('style'); });
  afterEach(() => { localStorage.clear(); document.documentElement.classList.remove('dark'); });

  it('recalculates the brand tokens when the theme changes', () => {
    localStorage.setItem('coachhub.theme', 'light');
    const theme = TestBed.inject(ThemeService);
    theme.applyBrand('#465fff', '#12b76a');
    const light = [token('--brand-soft'), token('--brand-ink')];

    theme.toggle();

    expect(document.documentElement.classList.contains('dark')).toBe(true);
    expect(token('--brand')).toBe('#465fff');
    expect([token('--brand-soft'), token('--brand-ink')]).not.toEqual(light);
  });

  it.each(['#465fff', '#ffe600', '#101010', '#aa0000', '#f5f5f5'])('keeps text readable for a %s brand in both themes', color => {
    const theme = TestBed.inject(ThemeService);
    theme.applyBrand(color, '#12b76a');
    for (const mode of ['light', 'dark'] as const) {
      theme.set(mode);
      expect(contrast(token('--brand-ink'), token('--brand-soft'))).toBeGreaterThanOrEqual(4.5);
      expect(contrast(token('--on-brand'), token('--brand'))).toBeGreaterThanOrEqual(4);
    }
  });
});

describe('contrast', () => {
  it('follows the WCAG formula', () => {
    expect(contrast('#000000', '#ffffff')).toBeCloseTo(21, 1);
    expect(contrast('#777777', '#ffffff')).toBeCloseTo(4.48, 1);
  });

  it('keeps a color that already reads well', () => {
    expect(readable('#000080', '#ffffff', '#000000')).toBe('#000080');
  });
});
