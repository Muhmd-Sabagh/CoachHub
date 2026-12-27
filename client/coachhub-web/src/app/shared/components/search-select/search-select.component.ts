import { Component, ElementRef, Input, computed, forwardRef, input, signal } from '@angular/core';
import { ControlValueAccessor, NG_VALUE_ACCESSOR } from '@angular/forms';
import { I18nService, Named } from '../../../core/i18n/i18n.service';
import { I18N_PIPES } from '../../pipes/translate.pipe';
import { searchText } from '../../utilities/search-text';

export interface SearchItem extends Named { id: string; isCustom?: boolean; }

/** The most matches listed at once; typing more narrows them. */
const LIMIT = 50;
let nextId = 0;

/**
 * A picker for long lists (foods, exercises): type part of the English or Arabic name, choose with the mouse or the
 * arrow keys and Enter. Works with ngModel, whose value is the item's id. Emptying the text clears the choice.
 */
@Component({
  selector: 'app-search-select',
  standalone: true,
  imports: [...I18N_PIPES],
  providers: [{ provide: NG_VALUE_ACCESSOR, useExisting: forwardRef(() => SearchSelectComponent), multi: true }],
  template: `
    <input type="text" role="combobox" autocomplete="off" aria-autocomplete="list" translate="no" [attr.dir]="(open() ? query() : selectedName()) ? 'auto' : null" [attr.aria-label]="label" [placeholder]="placeholder"
      [attr.aria-expanded]="open()" [attr.aria-controls]="listId" [attr.aria-activedescendant]="open() && matches().length ? listId + '-' + active() : null"
      [value]="open() ? query() : selectedName()" [disabled]="disabled()"
      (focus)="$any($event.target).select()" (click)="show()" (input)="type($any($event.target).value)" (keydown)="key($event)" (blur)="leave()" />
    @if (open()) {
      <ul role="listbox" [id]="listId" [attr.aria-label]="label">
        @for (item of matches(); track item.id; let i = $index) {
          <li role="option" [id]="listId + '-' + i" [class.active]="i === active()" [attr.aria-selected]="item.id === value()"
            (mousedown)="$event.preventDefault()" (click)="choose(item)"><span translate="no"><bdi>{{ item | localName }}</bdi></span>@if (item.isCustom) {{{ 'plans.custom' | translate }}}</li>
        } @empty { <li class="muted">{{ 'searchSelect.none' | translate }}</li> }
        @if (found().length > matches().length) { <li class="muted">{{ 'searchSelect.more' | translate: { count: found().length - matches().length } }}</li> }
      </ul>
    }
  `,
  styles: [`
    :host { display: block; position: relative; min-width: 0; }
    input { width: 100%; }
    ul { position: absolute; z-index: 5; inset-inline: 0; top: 100%; max-height: 260px; overflow: auto; margin: 4px 0 0; padding: 4px; list-style: none;
      background: var(--gray-25, white); border: 1px solid var(--gray-300); border-radius: 8px; box-shadow: var(--shadow-md); }
    li { padding: 9px 10px; border-radius: 6px; font-size: 14px; }
    li[role=option] { cursor: pointer; }
    li.active, li[role=option]:hover { background: var(--brand-soft); color: var(--brand-dark); }
    :host-context(.dark) ul { background: #1d2939; border-color: #475467; }
  `],
})
export class SearchSelectComponent implements ControlValueAccessor {
  readonly items = input.required<SearchItem[]>();
  /** The accessible name. */
  @Input() label = '';
  @Input() placeholder = '';
  /** What the model holds without a choice. */
  @Input() emptyValue: '' | null = '';
  readonly listId = `search-select-${nextId++}`;
  readonly value = signal<string | null>(null);
  readonly query = signal('');
  readonly open = signal(false);
  readonly active = signal(0);
  readonly disabled = signal(false);
  readonly selectedName = computed(() => this.i18n.name(this.items().find(x => x.id === this.value())));
  readonly found = computed(() => {
    const words = searchText(this.query().trim()).split(/\s+/);
    // Until something is typed over the current choice, the whole list shows.
    if (this.query() === this.selectedName()) return this.items();
    return this.items().filter(x => { const names = searchText(`${x.nameEn} ${x.nameAr ?? ''}`); return words.every(word => names.includes(word)); });
  });
  readonly matches = computed(() => this.found().slice(0, LIMIT));
  private changed: (value: string | null) => void = () => undefined;
  private touched: () => void = () => undefined;

  constructor(private readonly i18n: I18nService, private readonly host: ElementRef<HTMLElement>) {}

  writeValue(value: string | null): void { this.value.set(value); }
  registerOnChange(changed: (value: string | null) => void): void { this.changed = changed; }
  registerOnTouched(touched: () => void): void { this.touched = touched; }
  setDisabledState(disabled: boolean): void { this.disabled.set(disabled); }

  show(): void {
    if (this.open()) return;
    this.query.set(this.selectedName());
    this.active.set(0);
    this.open.set(true);
  }
  type(text: string): void {
    this.query.set(text);
    this.active.set(0);
    this.open.set(true);
  }
  choose(item: SearchItem): void {
    this.open.set(false);
    this.set(item.id);
  }
  /** Leaving without choosing keeps the previous choice, unless the text was emptied. */
  leave(): void {
    if (this.open() && !this.query().trim()) this.set(this.emptyValue);
    this.open.set(false);
    this.touched();
  }
  key(event: KeyboardEvent): void {
    if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
      event.preventDefault();
      if (!this.open()) return this.show();
      const last = this.matches().length - 1;
      this.active.update(i => Math.max(0, Math.min(last, i + (event.key === 'ArrowDown' ? 1 : -1))));
      this.host.nativeElement.querySelectorAll('[role=option]')[this.active()]?.scrollIntoView({ block: 'nearest' });
    } else if (event.key === 'Enter' && this.open()) {
      // Enter chooses here; it must not also submit the form.
      event.preventDefault();
      const item = this.matches()[this.active()];
      if (item) this.choose(item);
    } else if (event.key === 'Escape' && this.open()) {
      // Closes the list only, not the dialog around it.
      event.preventDefault();
      this.open.set(false);
    }
  }

  private set(value: string | null): void {
    if (value === this.value()) return;
    this.value.set(value);
    this.changed(value);
  }
}
