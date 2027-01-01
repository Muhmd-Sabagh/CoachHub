import { Component, computed, input } from '@angular/core';

/** 24 × 24 outlines, drawn for CoachHub. One path each, so they need no HTML injection. */
const ICONS = {
  dashboard: 'M4 4h7v7H4zM13 4h7v4h-7zM13 11h7v9h-7zM4 14h7v6H4z',
  home: 'M4 11l8-7 8 7M6 9.5V20h12V9.5M10 20v-6h4v6',
  users: 'M9 11a3.5 3.5 0 1 0 0-7 3.5 3.5 0 0 0 0 7zM2.5 20a6.5 6.5 0 0 1 13 0M16 4.3a3.5 3.5 0 0 1 0 6.4M18 14.2a6.5 6.5 0 0 1 3.5 5.8',
  user: 'M12 12a4 4 0 1 0 0-8 4 4 0 0 0 0 8zM4.5 20.5a7.5 7.5 0 0 1 15 0',
  whistle: 'M9 20a6 6 0 1 1 5.2-9H21v4h-6.1A6 6 0 0 1 9 20zM9 16a2 2 0 1 0 0-4 2 2 0 0 0 0 4zM12 3v3M7 4l1 2.5M17 4l-1 2.5',
  card: 'M3 6h18v12H3zM3 10h18M7 14.5h4',
  form: 'M6 4h12v17H6zM9.5 3h5v3h-5zM9 11h6M9 15h4',
  calendar: 'M4 6h16v14H4zM4 10.5h16M8.5 3.5V8M15.5 3.5V8',
  chat: 'M4 5h16v11h-8l-4.5 4v-4H4zM8 9.2h8M8 12.2h5',
  check: 'M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18zM8 12.3l2.8 2.7L16 9.5',
  timer: 'M12 21a7.5 7.5 0 1 0 0-15 7.5 7.5 0 0 0 0 15zM12 9.5v4l2.5 1.5M9.5 3h5M18 6l1.5 1.5',
  food: 'M7 3v18M4 3v5a3 3 0 0 0 6 0V3M17 21v-7M17 14c-2 0-3-2-3-5s1-6 3-6 3 3 3 6-1 5-3 5z',
  dumbbell: 'M3 10v4M6 7v10M18 7v10M21 10v4M6 12h12',
  plan: 'M12 3.5l9 4.5-9 4.5L3 8zM3.5 12.5l8.5 4 8.5-4M3.5 16.5l8.5 4 8.5-4',
  receipt: 'M6 3h12v18l-3-2-3 2-3-2-3 2zM9 8h6M9 12h6',
  shield: 'M12 3l7.5 3v5.5c0 4.5-3 8-7.5 9.5-4.5-1.5-7.5-5-7.5-9.500V6zM9 12l2.2 2.200L15.2 10',
  settings: 'M4 7h9M17 7h3M4 17h3M11 17h9M15 9.500a2.5 2.5 0 1 0 0-5 2.5 2.5 0 0 0 0 5zM9 19.500a2.5 2.5 0 1 0 0-5 2.5 2.5 0 0 0 0 5z',
  trend: 'M3 17l6-6 4 4 8-8M15 7h6v6',
  bell: 'M6 16.500V11a6 6 0 0 1 12 0v5.500l1.5 1.500h-15zM10 20.500h4',
  sun: 'M12 16a4 4 0 1 0 0-8 4 4 0 0 0 0 8zM12 2.500v2M12 19.500v2M2.5 12h2M19.5 12h2M5.3 5.300l1.4 1.400M17.3 17.300l1.4 1.400M5.3 18.700l1.4-1.400M17.3 6.700l1.4-1.4',
  moon: 'M20 14.500A8.5 8.5 0 0 1 9.5 4a8.5 8.5 0 1 0 10.5 10.500z',
  signOut: 'M14 4H5v16h9M10 12h11M17.5 8.500L21 12l-3.5 3.5',
  flame: 'M12 3c1 4 5.5 5.5 5.5 10.500a5.5 5.5 0 0 1-11 0c0-2 1-3.500 2.200-4.500.3 1.500 1 2.200 1.800 2.200C11 8.500 10.800 5.500 12 3z',
  medal: 'M12 15a6 6 0 1 0 0-12 6 6 0 0 0 0 12zM8.500 14L7 21l5-2.800L17 21l-1.500-7',
  plus: 'M12 5v14M5 12h14',
  clip: 'M8 12.500l6.5-6.500a3 3 0 0 1 4.3 4.300L10.5 18.500a5 5 0 0 1-7-7L11.5 3.5',
} as const;

export type IconName = keyof typeof ICONS;

/** A decorative icon in the text's color. Its button or link carries the label. */
@Component({
  selector: 'app-icon',
  template: `<svg viewBox="0 0 24 24" [attr.width]="size()" [attr.height]="size()" fill="none" stroke="currentColor" stroke-width="1.8"
    stroke-linecap="round" stroke-linejoin="round" aria-hidden="true" focusable="false"><path [attr.d]="path()" /></svg>`,
  styles: [`:host { display: inline-flex; flex: none; } svg { display: block; }`],
})
export class IconComponent {
  readonly name = input.required<IconName>();
  readonly size = input(20);
  protected readonly path = computed(() => ICONS[this.name()]);
}
