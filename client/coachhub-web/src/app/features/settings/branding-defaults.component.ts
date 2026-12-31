import { Component, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { SubscriptionAccessComponent } from './subscription-access.component';
import { Observable, finalize } from 'rxjs';
import { AuthService } from '../../core/auth/auth.service';
import { BrandingService } from '../../core/branding/branding.service';
import { I18nService } from '../../core/i18n/i18n.service';
import { TranslationKey } from '../../core/i18n/translations';
import { I18N_PIPES } from '../../shared/pipes/translate.pipe';
import { isHexColor } from '../../core/theme/theme.service';
import { apiErrorMessage } from '../../shared/services/api-error';
import { fileTooLarge, uploadLimits } from '../../shared/utilities/file-size';
import {
  BrandImage, BrandInput, BrandRecord, CoachDefaults, MacroMode, OneRepMaxFormula, PlatformSettings, ReplacementRule, Scope, SettingsService, weightTotal,
} from './settings.service';

/**
 * Branding (§63) and settings (§49). A coach edits their own brand and calculation defaults; an
 * Administrator edits the platform brand and settings. A coach's web addresses are on the Coaches page.
 */
@Component({
  selector: 'app-branding-defaults', standalone: true, imports: [FormsModule, SubscriptionAccessComponent, ...I18N_PIPES], templateUrl: './branding-defaults.component.html' })
export class BrandingDefaultsComponent implements OnInit {
  readonly isAdmin: boolean;
  readonly images: BrandImage[] = ['Logo', 'Favicon', 'DefaultAvatar'];
  readonly macroModes: MacroMode[] = ['GramsPerKg', 'Percentages', 'FixedGrams'];
  readonly replacementRules: ReplacementRule[] = ['Calories', 'DominantMacro'];
  readonly oneRepMaxFormulas: OneRepMaxFormula[] = ['Epley', 'Brzycki'];
  readonly brand = signal<BrandRecord | null>(null);
  readonly brandForm = signal<BrandInput>(emptyBrand());
  readonly defaults = signal<CoachDefaults | null>(null);
  readonly platform = signal<PlatformSettings | null>(null);
  readonly saving = signal(false);
  readonly error = signal('');
  readonly message = signal('');

  constructor(
    private readonly data: SettingsService,
    private readonly branding: BrandingService,
    auth: AuthService,
    private readonly i18n: I18nService,
  ) {
    this.isAdmin = auth.isAdmin();
  }

  imageKey(image: BrandImage): TranslationKey { return `brand.image.${image}`; }
  modeKey(mode: MacroMode): TranslationKey { return `brand.mode.${mode}`; }
  ruleKey(rule: ReplacementRule): TranslationKey { return `brand.rule.${rule}`; }
  formulaKey(formula: OneRepMaxFormula): TranslationKey { return `brand.formula.${formula}`; }

  ngOnInit(): void {
    this.load();
  }

  get scope(): Scope { return this.isAdmin ? 'platform' : 'coach'; }
  get weightsTotal(): number { const defaults = this.defaults(); return defaults ? weightTotal(defaults.adherenceWeights) : 0; }

  load(): void {
    this.error.set(''); this.message.set('');
    this.data.brand(this.scope).subscribe({ next: brand => this.showBrand(brand), error: e => (this.error.set(apiErrorMessage(e))) });
    this.defaults.set(null); this.platform.set(null);
    if (!this.isAdmin) this.data.coachDefaults().subscribe({ next: d => (this.defaults.set(d)), error: e => (this.error.set(apiErrorMessage(e))) });
    else this.data.platformSettings().subscribe({ next: p => (this.platform.set(p)), error: e => (this.error.set(apiErrorMessage(e))) });
  }

  saveBrand(): void {
    this.run(this.data.saveBrand(this.scope, clean(this.brandForm())), brand => { this.showBrand(brand); this.refreshOwnBrand(); return this.i18n.translate('brand.brandSaved'); });
  }

  upload(image: BrandImage, event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    const tooLarge = fileTooLarge(file, uploadLimits.brandImage, this.i18n);
    if (tooLarge) { this.error.set(tooLarge); return; }
    this.run(this.data.setImage(this.scope, image, file), brand => { this.showBrand(brand); this.refreshOwnBrand(); return this.i18n.translate('brand.imageUpdated'); });
  }

  removeImage(image: BrandImage): void {
    this.run(this.data.removeImage(this.scope, image), brand => { this.showBrand(brand); this.refreshOwnBrand(); return this.i18n.translate('brand.imageRemoved'); });
  }

  imageUrl(image: BrandImage): string | null {
    const brand = this.brand();
    if (!brand) return null;
    const id = image === 'Logo' ? brand.logoMediaId : image === 'Favicon' ? brand.faviconMediaId : brand.defaultAvatarMediaId;
    return this.data.assetUrl(id);
  }

  saveDefaults(): void {
    const defaults = this.defaults();
    if (!defaults) return;
    if (this.weightsTotal !== 100) { this.error.set(this.i18n.translate('brand.weightsError')); return; }
    this.run(this.data.saveCoachDefaults(defaults), saved => { this.defaults.set(saved); return this.i18n.translate('brand.defaultsSaved'); });
  }

  savePlatform(): void {
    const platform = this.platform();
    if (!platform) return;
    this.run(this.data.savePlatformSettings({ ...platform, emailSenderName: platform.emailSenderName?.trim() || null }),
      saved => { this.platform.set(saved); return this.i18n.translate('brand.platformSaved'); });
  }

  colorValue(value: string | null, fallback: string): string { return isHexColor(value) ? value : fallback; }

  private showBrand(brand: BrandRecord): void {
    this.brand.set(brand);
    this.brandForm.set({
      brandName: brand.brandName, primaryColor: brand.primaryColor, secondaryColor: brand.secondaryColor,
      loginHeadline: brand.loginHeadline, loginMessage: brand.loginMessage, dashboardWelcome: brand.dashboardWelcome,
      emailHeader: brand.emailHeader, emailFooter: brand.emailFooter,
    });
  }

  /** The page itself shows the editor's own brand: refresh it after editing your own or the platform's. */
  private refreshOwnBrand(): void { this.branding.load().subscribe(); }

  private run<T>(request: Observable<T>, done: (value: T) => string): void {
    this.saving.set(true); this.error.set(''); this.message.set('');
    request.pipe(finalize(() => (this.saving.set(false)))).subscribe({
      next: value => (this.message.set(done(value))),
      error: e => (this.error.set(apiErrorMessage(e))),
    });
  }
}

function emptyBrand(): BrandInput {
  return { brandName: '', primaryColor: null, secondaryColor: null, loginHeadline: null, loginMessage: null, dashboardWelcome: null, emailHeader: null, emailFooter: null };
}

/** Empty text means "use the platform's"; send null rather than "". */
export function clean(input: BrandInput): BrandInput {
  const blank = (value: string | null) => (value && value.trim() ? value.trim() : null);
  return {
    brandName: input.brandName.trim(),
    primaryColor: blank(input.primaryColor), secondaryColor: blank(input.secondaryColor),
    loginHeadline: blank(input.loginHeadline), loginMessage: blank(input.loginMessage),
    dashboardWelcome: blank(input.dashboardWelcome), emailHeader: blank(input.emailHeader), emailFooter: blank(input.emailFooter),
  };
}
