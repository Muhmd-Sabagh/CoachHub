import { Component, OnInit } from '@angular/core';
import { AuthService } from '../auth/auth.service';
import { BrandingService, brandInitials } from '../branding/branding.service';
import { AppConfigService } from '../config/app-config.service';
import { I18nService } from '../i18n/i18n.service';
import { ThemeService } from '../theme/theme.service';

import { TranslationKey } from '../i18n/translations';
import { enumLabelKey } from '../i18n/enum-labels';
import { IconName } from '../../shared/components/icon/icon.component';

interface NavItem { route: string; label: TranslationKey; icon: IconName; adminOnly?: boolean; }
interface NavGroup { label?: TranslationKey; items: NavItem[]; }

@Component({
  selector: 'app-shell', templateUrl: './shell.component.html', standalone: false })
export class ShellComponent implements OnInit {
  sidebarOpen = false;
  /** Grouped by the work they belong to, most used first. */
  private readonly allNavGroups: NavGroup[] = [
    { items: [{ route: '/dashboard', label: 'nav.dashboard', icon: 'dashboard' }] },
    { label: 'nav.groupClients', items: [
      { route: '/clients', label: 'nav.clients', icon: 'users' },
      { route: '/check-ins', label: 'nav.checkIns', icon: 'check' },
      { route: '/messages', label: 'nav.messages', icon: 'chat' },
      { route: '/calendar', label: 'nav.calendar', icon: 'calendar' },
      { route: '/assessments', label: 'nav.assessments', icon: 'form' },
    ] },
    { label: 'nav.groupPrograms', items: [
      { route: '/plans', label: 'nav.plans', icon: 'plan' },
      { route: '/nutrition', label: 'nav.nutrition', icon: 'food' },
      { route: '/training', label: 'nav.training', icon: 'dumbbell' },
      { route: '/fitness-tests', label: 'nav.fitnessTests', icon: 'timer' },
    ] },
    { label: 'nav.groupBusiness', items: [
      { route: '/coaches', label: 'nav.coaches', icon: 'whistle', adminOnly: true },
      { route: '/subscriptions', label: 'nav.subscriptions', icon: 'card' },
      { route: '/operations', label: 'nav.operations', icon: 'receipt' },
      { route: '/audit', label: 'nav.audit', icon: 'shield' },
      { route: '/settings', label: 'nav.settings', icon: 'settings' },
    ] },
  ];
  get navGroups(): NavGroup[] {
    const admin = this.auth.hasRole('Administrator');
    return this.allNavGroups.map(group => ({ ...group, items: group.items.filter(item => admin || !item.adminOnly) }));
  }
  constructor(readonly auth: AuthService, readonly config: AppConfigService, readonly i18n: I18nService, readonly theme: ThemeService, readonly branding: BrandingService) {}
  readonly initials = brandInitials;
  ngOnInit(): void { this.config.load().subscribe(); }
  closeSidebar(): void { this.sidebarOpen = false; }
  /** The signed-in user's roles in the interface language. */
  roles(): string {
    return (this.auth.currentUser()?.roles ?? []).map(role => {
      const key = enumLabelKey('role', role);
      return key ? this.i18n.translate(key) : role;
    }).join(this.i18n.language() === 'ar' ? '، ' : ', ');
  }
}
