import { DOCUMENT } from '@angular/common';
import { Inject, Injectable, signal } from '@angular/core';

export type Theme = 'light' | 'dark';

/** The dark theme's --surface (styles.css). */
const darkSurface = '#141b2b';

/** Light/dark mode, plus the brand colors (D1, §63) applied to the TailAdmin design tokens at runtime. */
@Injectable({ providedIn: 'root' })
export class ThemeService {
  private readonly storageKey = 'coachhub.theme';
  private primary = '#465fff';
  private secondary = '#12b76a';
  readonly theme = signal<Theme>(this.restoreTheme());
  constructor(@Inject(DOCUMENT) private readonly document: Document) { this.apply(this.theme()); }
  toggle(): void { this.set(this.theme() === 'light' ? 'dark' : 'light'); }
  set(theme: Theme): void {
    this.theme.set(theme);
    try { localStorage.setItem(this.storageKey, theme); } catch { /* Not persisted. */ }
    this.apply(theme);
  }

  /**
   * Overrides the brand tokens every feature uses. Invalid colors are ignored so a bad value can never break the page.
   */
  applyBrand(primary: string, secondary: string): void {
    if (isHexColor(primary)) this.primary = primary;
    if (isHexColor(secondary)) this.secondary = secondary;
    this.applyTokens();
  }

  /** The brand's tokens for the current theme. A coach may pick any color, so the text ones are kept readable. */
  private applyTokens(): void {
    const dark = this.theme() === 'dark';
    const soft = dark ? mix(this.primary, darkSurface, 0.8) : mix(this.primary, '#ffffff', 0.9);
    const style = this.document.documentElement.style;
    style.setProperty('--brand', this.primary);
    style.setProperty('--brand-dark', mix(this.primary, '#000000', 0.15));
    style.setProperty('--brand-soft', soft);
    style.setProperty('--brand-ink', readable(this.primary, soft, dark ? '#ffffff' : '#000000'));
    style.setProperty('--on-brand', contrast('#ffffff', this.primary) >= 4 ? '#ffffff' : '#101828');
    style.setProperty('--brand-secondary', this.secondary);
  }

  /** The browser tab: brand name as title, brand favicon when there is one. */
  applyIdentity(title: string, faviconUrl: string | null): void {
    this.document.title = title;
    let link = this.document.querySelector<HTMLLinkElement>('link[rel="icon"]');
    if (!faviconUrl) return;
    if (!link) {
      link = this.document.createElement('link');
      link.rel = 'icon';
      this.document.head.appendChild(link);
    }
    link.href = faviconUrl;
  }

  private restoreTheme(): Theme {
    let stored: string | null = null;
    try { stored = localStorage.getItem(this.storageKey); } catch { /* Unavailable. */ }
    if (stored === 'light' || stored === 'dark') return stored;
    return typeof matchMedia === 'function' && matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light';
  }
  private apply(theme: Theme): void { this.document.documentElement.classList.toggle('dark', theme === 'dark'); this.document.documentElement.style.colorScheme = theme; this.applyTokens(); }
}

export function isHexColor(value: string | null | undefined): value is string {
  return !!value && /^#[0-9a-fA-F]{6}$/.test(value);
}

/** Mixes two #rrggbb colors; weight is the share of the second color (0–1). */
export function mix(color: string, other: string, weight: number): string {
  const channel = (hex: string, index: number) => parseInt(hex.slice(1 + index * 2, 3 + index * 2), 16);
  const parts = [0, 1, 2].map(index =>
    Math.round(channel(color, index) * (1 - weight) + channel(other, index) * weight).toString(16).padStart(2, '0'));
  return `#${parts.join('')}`;
}

/** The WCAG contrast ratio of two #rrggbb colors (1–21). */
export function contrast(a: string, b: string): number {
  const luminance = (hex: string) => {
    const [r, g, blue] = [1, 3, 5].map(at => parseInt(hex.slice(at, at + 2), 16) / 255).map(c => (c <= 0.04045 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4));
    return 0.2126 * r + 0.7152 * g + 0.0722 * blue;
  };
  const [x, y] = [luminance(a), luminance(b)];
  return (Math.max(x, y) + 0.05) / (Math.min(x, y) + 0.05);
}

/** The color itself, or the nearest mix with `toward` that reads as text on the background (4.5:1). */
export function readable(color: string, background: string, toward: string): string {
  for (let weight = 0; weight < 1; weight += 0.05) {
    const candidate = mix(color, toward, weight);
    if (contrast(candidate, background) >= 4.5) return candidate;
  }
  return toward;
}
