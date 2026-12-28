import { Component } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { BrandingService, brandInitials } from '../../core/branding/branding.service';
import { I18nService } from '../../core/i18n/i18n.service';
import { ThemeService } from '../../core/theme/theme.service';
import { IconComponent } from '../../shared/components/icon/icon.component';
import { TranslatePipe } from '../../shared/pipes/translate.pipe';
import { NotificationBellComponent } from '../notifications/notification-bell.component';
import { AccessBannerComponent } from './access-banner.component';

/**
 * The client area (§53): mobile first, branded with the client's coach (§63), with a bottom
 * navigation that thumbs can reach. Separate from the staff shell.
 */
@Component({
  selector: 'app-client-shell',
  standalone: true,
  imports: [RouterOutlet, RouterLink, RouterLinkActive, NotificationBellComponent, AccessBannerComponent, IconComponent, TranslatePipe],
  template: `
    <div class="client-shell">
      <header class="client-topbar">
        @if (branding.brand().logoUrl; as logo) { <img class="brand-logo" [src]="logo" [alt]="branding.brand().brandName" /> }
        @else { <span class="brand-mark">{{ initials(branding.brand().brandName) }}</span> }
        <strong translate="no">{{ branding.brand().brandName }}</strong>
        <span class="topbar-spacer"></span>
        <app-notification-bell />
        <button class="icon-button" type="button" [attr.aria-label]="'shell.theme' | translate" [title]="'shell.theme' | translate" (click)="theme.toggle()"><app-icon [name]="theme.theme() === 'light' ? 'moon' : 'sun'" /></button>
        <a class="icon-button" routerLink="/app/account" [attr.aria-label]="'client.nav.account' | translate" [title]="'client.nav.account' | translate"><app-icon name="user" /></a>
        <button class="language-button" type="button" (click)="i18n.toggle()" [attr.aria-label]="'client.nav.language' | translate">{{ i18n.language() === 'en' ? 'ع' : 'EN' }}</button>
        <button class="icon-button" type="button" (click)="auth.logout()" [attr.aria-label]="'client.nav.signOut' | translate" [title]="'client.nav.signOut' | translate"><app-icon class="flip-rtl" name="signOut" /></button>
      </header>
      <main class="client-content"><app-access-banner /><router-outlet /></main>
      <nav class="client-tabbar" [attr.aria-label]="'client.nav.label' | translate">
        <a routerLink="/app" routerLinkActive="active" [routerLinkActiveOptions]="{ exact: true }"><app-icon name="home" [size]="22" />{{ 'client.nav.home' | translate }}</a>
        <a routerLink="/app/training" routerLinkActive="active"><app-icon name="dumbbell" [size]="22" />{{ 'client.nav.training' | translate }}</a>
        <a routerLink="/app/nutrition" routerLinkActive="active"><app-icon name="food" [size]="22" />{{ 'client.nav.nutrition' | translate }}</a>
        <a routerLink="/app/progress" routerLinkActive="active"><app-icon name="trend" [size]="22" />{{ 'client.nav.progress' | translate }}</a>
        <a routerLink="/app/forms" routerLinkActive="active"><app-icon name="form" [size]="22" />{{ 'client.nav.forms' | translate }}</a>
        <a routerLink="/app/chat" routerLinkActive="active"><app-icon name="chat" [size]="22" />{{ 'client.nav.chat' | translate }}</a>
      </nav>
    </div>
  `,
  styles: [`
    .client-shell { min-height: 100dvh; display: flex; flex-direction: column; background: var(--page); }
    .client-topbar { position: sticky; top: 0; z-index: 20; display: flex; align-items: center; gap: 10px;
      padding: 10px 16px; background: var(--surface); border-bottom: 1px solid var(--gray-200); }
    .client-topbar > strong { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    @media (max-width: 480px) {
      .client-topbar { gap: 2px; padding: 8px 12px; }
      .client-topbar > strong { margin-inline-start: 6px; }
      .client-topbar .icon-button, .client-topbar ::ng-deep .bell .icon-button, .client-topbar .language-button { width: 38px; padding: 0; border-color: transparent; background: transparent; }
    }
    .topbar-spacer { flex: 1; }
    .client-content { flex: 1; width: 100%; max-width: 960px; margin: 0 auto; padding: 16px 16px 96px; }
    .client-tabbar { position: fixed; inset: auto 0 0 0; z-index: 10; display: grid; grid-template-columns: repeat(6, 1fr);
      background: var(--surface); border-top: 1px solid var(--gray-200); padding-bottom: env(safe-area-inset-bottom); }
    .client-tabbar a { display: flex; flex-direction: column; align-items: center; gap: 2px; padding: 10px 4px;
      min-height: 56px; color: var(--gray-500); font-size: 0.8rem; }
    .client-tabbar a.active { color: var(--brand-ink); font-weight: 600; }
    @media (min-width: 761px) { .client-tabbar { inset: auto 0 0 0; max-width: 480px; margin: 0 auto; border-radius: 12px 12px 0 0; } }
  `],
})
export class ClientShellComponent {
  readonly initials = brandInitials;
  constructor(readonly auth: AuthService, readonly branding: BrandingService, readonly i18n: I18nService, readonly theme: ThemeService) {}
}
