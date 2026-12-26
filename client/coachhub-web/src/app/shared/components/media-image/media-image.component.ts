import { HttpClient } from '@angular/common/http';
import { Component, OnDestroy, effect, input, signal } from '@angular/core';
import { environment } from '../../../../environments/environment';
import { apiErrorMessage } from '../../services/api-error';

/** An uploaded image. Media is served only to signed-in users, so it is fetched with the session, not by the `img`. */
@Component({
  selector: 'app-media-image',
  standalone: true,
  template: `
    @if (url(); as src) { <img [src]="src" [alt]="alt()" /> }
    @if (error()) { <small class="form-error" role="alert">{{ error() }}</small> }
  `,
  styles: [`img { display: block; max-width: 100%; max-height: 180px; border-radius: 8px; border: 1px solid var(--gray-200); }`],
})
export class MediaImageComponent implements OnDestroy {
  readonly mediaId = input.required<string>();
  /** What the image shows; empty when the text beside it already says so. */
  readonly alt = input('');
  readonly url = signal<string | null>(null);
  readonly error = signal('');
  private current: string | null = null;

  constructor(http: HttpClient) {
    effect(onCleanup => {
      const request = http.get(`${environment.apiBaseUrl}/media/${this.mediaId()}`, { responseType: 'blob' }).subscribe({
        next: blob => { this.error.set(''); this.show(URL.createObjectURL(blob)); },
        error: e => { this.show(null); this.error.set(apiErrorMessage(e)); },
      });
      onCleanup(() => request.unsubscribe());
    });
  }

  ngOnDestroy(): void { this.show(null); }

  private show(url: string | null): void {
    if (this.current) URL.revokeObjectURL(this.current);
    this.current = url;
    this.url.set(url);
  }
}
