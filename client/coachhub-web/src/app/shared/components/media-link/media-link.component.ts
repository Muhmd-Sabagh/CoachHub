import { HttpClient } from '@angular/common/http';
import { Component, Input, signal } from '@angular/core';
import { finalize } from 'rxjs';
import { environment } from '../../../../environments/environment';
import { apiErrorMessage } from '../../services/api-error';
import { openFile } from '../../utilities/open-file';

/**
 * Opens an uploaded photo or PDF in a new tab. Media is served only with the session's token, which a plain link to
 * `/media/{id}` does not send, so the file is fetched first. The content is the button's text.
 */
@Component({
  selector: 'app-media-link',
  standalone: true,
  template: `
    <button class="link-button" type="button" [disabled]="loading()" (click)="open()"><ng-content /></button>
    @if (error()) { <small class="form-error" role="alert">{{ error() }}</small> }
  `,
})
export class MediaLinkComponent {
  @Input({ required: true }) mediaId!: string;
  readonly loading = signal(false);
  readonly error = signal('');

  constructor(private readonly http: HttpClient) {}

  open(): void {
    this.loading.set(true);
    this.error.set('');
    this.http.get(`${environment.apiBaseUrl}/media/${this.mediaId}`, { responseType: 'blob' })
      .pipe(finalize(() => this.loading.set(false)))
      .subscribe({ next: blob => openFile(blob), error: e => this.error.set(apiErrorMessage(e)) });
  }
}
