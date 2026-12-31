import { Component, OnInit, signal } from '@angular/core';
import { Router } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { I18nService } from '../../core/i18n/i18n.service';
import { apiErrorMessage } from '../../shared/services/api-error';
import { AdminDashboard, CoachDashboard, DashboardService } from './dashboard.service';
import { fileSize } from '../../shared/utilities/file-size';

@Component({ selector: 'app-dashboard', templateUrl: './dashboard.component.html', standalone: false })
export class DashboardComponent implements OnInit {
  from = this.isoDate(-29);
  to = this.isoDate(0);
  /** §38 for coaches, §48 for administrators. */
  readonly coach = signal<CoachDashboard | null>(null);
  readonly admin = signal<AdminDashboard | null>(null);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly isAdmin: boolean;

  constructor(
    readonly auth: AuthService,
    readonly i18n: I18nService,
    private readonly router: Router,
    private readonly data: DashboardService,
  ) {
    this.isAdmin = auth.isAdmin();
  }

  ngOnInit(): void {
    this.load();
  }

  load(): void {
    this.loading.set(true);
    this.error.set('');
    const done = () => this.loading.set(false);
    const failed = (e: unknown) => { this.error.set(apiErrorMessage(e)); done(); };
    if (this.isAdmin) {
      this.data.admin(this.from, this.to).subscribe({ next: x => { this.admin.set(x); done(); }, error: failed });
    } else {
      this.data.coach(this.from, this.to).subscribe({ next: x => { this.coach.set(x); done(); }, error: failed });
    }
  }

  findClient(term: string): void {
    void this.router.navigate(['/clients'], { queryParams: term ? { search: term } : {} });
  }

  size(bytes: number): string { return fileSize(bytes, this.i18n); }

  maxActive(): number { return Math.max(1, ...(this.admin()?.userActivity.map(x => x.activeUsers) ?? [1])); }

  private isoDate(offset: number): string {
    const date = new Date();
    date.setDate(date.getDate() + offset);
    const year = date.getFullYear();
    const month = String(date.getMonth() + 1).padStart(2, '0');
    const day = String(date.getDate()).padStart(2, '0');
    return `${year}-${month}-${day}`;
  }
}
