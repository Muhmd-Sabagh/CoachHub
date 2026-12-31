import { HttpClient } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { environment } from '../../../environments/environment';

/** Whose brand is being edited: the platform's by an administrator, their own by a coach. */
export type Scope = 'platform' | 'coach';
export type BrandImage = 'Logo' | 'Favicon' | 'DefaultAvatar';

export interface BrandRecord {
  coachId: string | null;
  isSaved: boolean;
  brandName: string;
  primaryColor: string | null;
  secondaryColor: string | null;
  logoMediaId: string | null;
  faviconMediaId: string | null;
  defaultAvatarMediaId: string | null;
  loginHeadline: string | null;
  loginMessage: string | null;
  dashboardWelcome: string | null;
  emailHeader: string | null;
  emailFooter: string | null;
}

/** A coach's web addresses, which administrators set (§63). */
export interface BrandHosts { subdomain: string | null; customDomain: string | null; }

export type BrandInput = Pick<BrandRecord, 'brandName' | 'primaryColor' | 'secondaryColor' | 'loginHeadline' |
  'loginMessage' | 'dashboardWelcome' | 'emailHeader' | 'emailFooter'>;

export interface ActivityFactors { sedentary: number; lightlyActive: number; moderatelyActive: number; veryActive: number; extraActive: number; }
export interface AdherenceWeights { nutrition: number; workout: number; checkIn: number; steps: number; water: number; sleep: number; }

export type MacroMode = 'GramsPerKg' | 'Percentages' | 'FixedGrams';
export type ReplacementRule = 'Calories' | 'DominantMacro';
/** The estimated one-rep max formula (§22) for PRs and strength analytics. */
export type OneRepMaxFormula = 'Epley' | 'Brzycki';

export interface CoachDefaults {
  activityFactors: ActivityFactors;
  deficitPercent: number;
  surplusPercent: number;
  proteinGramsPerKg: number;
  fatGramsPerKg: number;
  defaultMacroMode: MacroMode;
  adherenceWeights: AdherenceWeights;
  replacementRule: ReplacementRule;
  oneRepMaxFormula: OneRepMaxFormula;
  /** 0–1: how much a set counts for each secondary muscle in muscle analytics (§23); 0 counts the primary only. */
  secondaryMuscleWeight: number;
  /** Default daily targets for clients without their own (P11); each optional. */
  defaultTargets: { steps: number | null; waterMl: number | null; sleepHours: number | null } | null;
  /** P24: how near an end date counts as "ends soon", and how long without a record makes a client quiet. */
  endingSoonDays: number;
  quietDays: number;
  isSaved?: boolean;
}

export interface PlatformSettings {
  defaultLanguage: 'en' | 'ar';
  emailNotificationsEnabled: boolean;
  whatsAppNotificationsEnabled: boolean;
  emailSenderName: string | null;
}

/** Branding (§63) and settings (§49) for the platform (Administrator) or the signed-in coach. */
@Injectable({ providedIn: 'root' })
export class SettingsService {
  private readonly branding = `${environment.apiBaseUrl}/branding`;
  private readonly settings = `${environment.apiBaseUrl}/settings`;
  constructor(private readonly http: HttpClient) {}

  brand(scope: Scope) { return this.http.get<BrandRecord>(this.brandUrl(scope)); }
  saveBrand(scope: Scope, input: BrandInput) { return this.http.put<BrandRecord>(this.brandUrl(scope), input); }
  setImage(scope: Scope, image: BrandImage, file: File) {
    const form = new FormData();
    form.append('file', file, file.name);
    return this.http.put<BrandRecord>(this.brandUrl(scope, `/images/${image}`), form);
  }
  removeImage(scope: Scope, image: BrandImage) { return this.http.delete<BrandRecord>(this.brandUrl(scope, `/images/${image}`)); }
  hosts(coachId: string) { return this.http.get<BrandHosts>(`${this.branding}/coach/hosts`, { params: { coachId } }); }
  setHosts(coachId: string, hosts: BrandHosts) { return this.http.put<BrandHosts>(`${this.branding}/coach/hosts`, hosts, { params: { coachId } }); }
  assetUrl(mediaId: string | null): string | null { return mediaId ? `${this.branding}/assets/${mediaId}` : null; }

  coachDefaults() { return this.http.get<CoachDefaults>(`${this.settings}/coach`); }
  saveCoachDefaults(input: CoachDefaults) { return this.http.put<CoachDefaults>(`${this.settings}/coach`, input); }
  platformSettings() { return this.http.get<PlatformSettings>(`${this.settings}/platform`); }
  savePlatformSettings(input: PlatformSettings) { return this.http.put<PlatformSettings>(`${this.settings}/platform`, input); }

  private brandUrl(scope: Scope, suffix = ''): string { return `${this.branding}/${scope}${suffix}`; }
}

/** The adherence weights must add up to 100 (§30). */
export function weightTotal(weights: AdherenceWeights): number {
  return weights.nutrition + weights.workout + weights.checkIn + weights.steps + weights.water + weights.sleep;
}
