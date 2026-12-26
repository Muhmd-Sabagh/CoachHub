import { AfterViewInit, Directive, ElementRef, HostListener, Input, OnDestroy } from '@angular/core';

/**
 * Keyboard use of a modal dialog: focus moves into it when it opens, Tab stays inside, Escape presses its close
 * button, and focus returns to where it was when it closes.
 */
@Directive({ selector: '.modal-card[role=dialog]', standalone: true, host: { tabindex: '-1' } })
export class DialogDirective implements AfterViewInit, OnDestroy {
  /** Off for long editors, where one key must not discard the work. */
  @Input() escapeCloses = true;
  private readonly opener = document.activeElement as HTMLElement | null;

  constructor(private readonly host: ElementRef<HTMLElement>) {}

  ngAfterViewInit(): void { this.host.nativeElement.focus({ preventScroll: true }); }
  ngOnDestroy(): void { if (this.opener?.isConnected) this.opener.focus({ preventScroll: true }); }

  /** Listens on the page: focus leaves the dialog when the button just pressed is disabled while saving. */
  @HostListener('document:keydown', ['$event'])
  onKey(event: KeyboardEvent): void {
    const dialogs = document.querySelectorAll('.modal-card[role=dialog]');
    if (event.defaultPrevented || dialogs[dialogs.length - 1] !== this.host.nativeElement) return;
    if (event.key === 'Escape' && this.escapeCloses) {
      event.preventDefault();
      this.host.nativeElement.querySelector<HTMLElement>('header .icon-button')?.click();
    }
    if (event.key !== 'Tab') return;
    const stops = [...this.host.nativeElement.querySelectorAll<HTMLElement>('a[href], button, input, select, textarea, iframe, video')]
      .filter(x => !x.matches(':disabled') && x.offsetParent !== null);
    const first = stops[0], last = stops[stops.length - 1];
    const at = document.activeElement;
    const outside = !this.host.nativeElement.contains(at);
    if (outside || (event.shiftKey ? at === first || at === this.host.nativeElement : at === last)) {
      event.preventDefault();
      (event.shiftKey ? last : first)?.focus();
    }
  }
}
