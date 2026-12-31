import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { NgModule, inject, provideAppInitializer, provideBrowserGlobalErrorListeners } from '@angular/core';
import { FormsModule, ReactiveFormsModule } from '@angular/forms';
import { BrowserModule } from '@angular/platform-browser';
import { RouteReuseStrategy } from '@angular/router';
import { AppRoutingModule } from './app-routing-module';
import { App } from './app';
import { firstValueFrom } from 'rxjs';
import { authInterceptor } from './core/auth/auth.interceptor';
import { languageInterceptor } from './core/i18n/language.interceptor';
import { timeZoneInterceptor } from './core/i18n/time-zone.interceptor';
import { AuthService } from './core/auth/auth.service';
import { provideMissingPageFileReload } from './core/navigation/missing-page-file';
import { RecordRouteReuse } from './core/navigation/record-route-reuse';
import { BrandingService } from './core/branding/branding.service';
import { ShellComponent } from './core/layout/shell.component';
import { AssessmentsComponent } from './features/assessments/assessments.component';
import { LoginComponent } from './features/auth/login/login.component';
import { CatalogComponent } from './features/catalog/catalog.component';
import { ClientsComponent } from './features/clients/clients.component';
import { DashboardComponent } from './features/dashboard/dashboard.component';
import { PlansComponent } from './features/plans/plans.component';
import { ReferenceDataComponent } from './features/settings/reference-data.component';
import { PaginationComponent } from './shared/components/pagination/pagination.component';
import { SearchFilterComponent } from './shared/components/search-filter/search-filter.component';
import { StatusBadgeComponent } from './shared/components/status-badge/status-badge.component';
import { MoneyInputDirective } from './shared/directives/money-input.directive';
import { MediaVideoComponent } from './shared/components/media-video/media-video.component';
import { HandoverDialogComponent } from './features/clients/handover-dialog.component';
import { HandoversComponent } from './features/clients/handovers.component';
import { DialogDirective } from './shared/directives/dialog.directive';
import { SearchSelectComponent } from './shared/components/search-select/search-select.component';
import { MediaImageComponent } from './shared/components/media-image/media-image.component';
import { MediaLinkComponent } from './shared/components/media-link/media-link.component';
import { IconComponent } from './shared/components/icon/icon.component';
import { PlanCopyComponent } from './features/plans/plan-copy.component';
import { I18N_PIPES } from './shared/pipes/translate.pipe';
import { PlanBannerComponent } from './features/coach-plans/plan-banner.component';
import { NotificationBellComponent } from './features/notifications/notification-bell.component';
@NgModule({
  declarations: [
    App,
    ShellComponent,
    LoginComponent,
    DashboardComponent,
    ReferenceDataComponent,
    CatalogComponent,
    ClientsComponent,
    AssessmentsComponent,
    PlansComponent,
    PaginationComponent,
    SearchFilterComponent,
  ],
  imports: [BrowserModule, FormsModule, ReactiveFormsModule, AppRoutingModule, NotificationBellComponent, DialogDirective, HandoverDialogComponent, HandoversComponent, IconComponent, MediaImageComponent, MediaLinkComponent, MediaVideoComponent, MoneyInputDirective, PlanBannerComponent, PlanCopyComponent, SearchSelectComponent, StatusBadgeComponent, ...I18N_PIPES],
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideMissingPageFileReload(),
    { provide: RouteReuseStrategy, useClass: RecordRouteReuse },
    provideHttpClient(withInterceptors([languageInterceptor, timeZoneInterceptor, authInterceptor])),
    // A new tab, or a reload after the access token expired, signs in again from the refresh cookie.
    // Then the brand: the user's coach once signed in, otherwise the host's (D1, §63).
    provideAppInitializer(() => {
      const auth = inject(AuthService);
      const branding = inject(BrandingService);
      return firstValueFrom(auth.ensureSession()).then(() => firstValueFrom(branding.load()));
    }),
  ],
  bootstrap: [App],
})
export class AppModule {}
