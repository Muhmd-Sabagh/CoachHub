import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { finalize } from 'rxjs';
import { environment } from '../../../environments/environment';
import { AuthService } from '../../core/auth/auth.service';
import { BrandingService, brandInitials } from '../../core/branding/branding.service';
import { I18nService } from '../../core/i18n/i18n.service';
import { TranslatePipe } from '../../shared/pipes/translate.pipe';
import { apiErrorMessage } from '../../shared/services/api-error';

/**
 * Asks for a reset link, or, opened from an emailed link, sets the password: a new one after "forgot password", or
 * the first one from a coach's invitation (`invite=1`), which signs the client in.
 */
@Component({
  selector: 'app-password-recovery', standalone: true, imports: [FormsModule, RouterLink, TranslatePipe], templateUrl: './password-recovery.component.html',
  styles: `.back { display: inline-block; margin-top: 16px; } ul { margin: 0; padding-inline-start: 18px; }`,
})
export class PasswordRecoveryComponent {
  email: string;
  password = '';
  showPassword = false;
  readonly token: string;
  readonly invited: boolean;
  /** Invited by the platform as a coach (`invite=coach`, P26), not by a coach as a client (`invite=1`). */
  readonly invitedCoach: boolean;
  readonly busy = signal(false);
  readonly message = signal('');
  /** Why the request was refused, one line each. */
  readonly errors = signal<string[]>([]);
  /** The link was used, replaced or has expired: only a new one helps. */
  readonly linkInvalid = signal(false);
  readonly initials = brandInitials;

  constructor(
    private readonly http: HttpClient, private readonly auth: AuthService, private readonly router: Router, route: ActivatedRoute,
    readonly branding: BrandingService, readonly i18n: I18nService,
  ) {
    const query = route.snapshot.queryParamMap;
    this.email = query.get('email') ?? '';
    this.token = query.get('token') ?? '';
    this.invitedCoach = !!this.token && query.get('invite') === 'coach';
    this.invited = this.invitedCoach || (!!this.token && query.get('invite') === '1');
  }

  submit(): void {
    if (this.busy()) return;
    this.busy.set(true); this.errors.set([]); this.message.set('');
    const body = this.token ? { email: this.email, token: this.token, newPassword: this.password } : { email: this.email };
    this.http.post(`${environment.apiBaseUrl}/auth/password-reset/${this.token ? 'complete' : 'request'}`, body)
      .pipe(finalize(() => this.busy.set(false)))
      .subscribe({
        next: () => {
          if (this.invited) this.signIn();
          else this.message.set(this.i18n.translate(this.token ? 'auth.passwordUpdated' : 'auth.linkScheduled'));
        },
        error: e => this.refused(e),
      });
  }

  /** An invited client has just proved who they are, so they go straight in. */
  private signIn(): void {
    this.auth.login({ login: this.email, password: this.password }).subscribe({
      next: () => void this.router.navigateByUrl(this.auth.landingRoute()),
      error: () => this.message.set(this.i18n.translate('auth.passwordUpdated')),
    });
  }

  private refused(error: unknown): void {
    const fields = error instanceof HttpErrorResponse ? (error.error as { errors?: Record<string, string[]> } | null)?.errors : undefined;
    if (fields?.['password']) this.errors.set(fields['password']);
    else if (this.token && (fields?.['token'] || fields?.['account'])) this.linkInvalid.set(true);
    else this.errors.set([apiErrorMessage(error)]);
  }
}
