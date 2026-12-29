import { AfterViewInit, Component, ElementRef, Input, OnChanges, OnDestroy, ViewChild } from '@angular/core';
import type ApexCharts from 'apexcharts';
import type { ApexAxisChartSeries, ApexOptions } from 'apexcharts';
import { I18nService } from '../../core/i18n/i18n.service';
import { TranslatePipe } from '../../shared/pipes/translate.pipe';

/**
 * A measure over time (§24 weight trend graph, §25, §27, §31–§33) as a line, with the target as a dashed line on the
 * same axis when there is one. A line's date axis is to scale, so a long gap between entries looks long. Colours come from the theme tokens at render time; ApexCharts loads only when a chart
 * is shown. The table next to each chart carries the same numbers.
 */
@Component({
  selector: 'app-trend-chart',
  standalone: true,
  imports: [TranslatePipe],
  template: `@if (empty) { <p class="table-message">{{ 'chart.nothingRecorded' | translate }}</p> }
    <div #host class="trend-chart" role="img" [hidden]="empty" [attr.aria-label]="label"></div>`,
  styles: [`.trend-chart { min-height: 240px; }`],
})
export class TrendChartComponent implements AfterViewInit, OnChanges, OnDestroy {
  @Input({ required: true }) points: { date: string; value: number | null }[] = [];
  @Input({ required: true }) series = '';
  @Input({ required: true }) unit = '';
  @Input() target: number | null = null;
  @Input() bars = false;
  @Input() label = '';
  @ViewChild('host', { static: true }) host!: ElementRef<HTMLElement>;
  private chart: ApexCharts | null = null;

  constructor(private readonly i18n: I18nService) {}
  private ready = false;
  /** Without values a chart would invent an axis, so a sentence stands in for it. */
  get empty(): boolean { return !this.points.some(point => point.value !== null); }

  ngAfterViewInit(): void {
    this.ready = true;
    void this.render();
  }

  ngOnChanges(): void {
    if (this.ready) void this.render();
  }

  ngOnDestroy(): void {
    this.chart?.destroy();
  }

  private async render(): Promise<void> {
    if (this.empty) return;
    const { default: Apex } = await import('apexcharts');
    const style = getComputedStyle(document.documentElement);
    const token = (name: string, fallback: string) => style.getPropertyValue(name).trim() || fallback;
    const dark = document.documentElement.classList.contains('dark');
    const ink = token('--gray-500', '#667085');
    const unit = this.unit;
    const format = (value: number | null) => (value === null || value === undefined ? '–' : `${Math.round(value * 100) / 100} ${unit}`);
    const days = this.points.map(x => dayNumber(x.date));
    const day = (value: string | number) => this.i18n.formatDate(dateOfDay(Math.round(Number(value))), 'd MMM');
    // Bars are daily totals: one named column a day, because a numeric axis would cut off the first and last.
    const x = this.bars ? days.map(day) : days;
    const xaxis: ApexOptions['xaxis'] = this.bars ? { type: 'category', tickAmount: Math.min(days.length, 6) } : { type: 'numeric', ...dayAxis(days), labels: { formatter: day } };
    const series: ApexAxisChartSeries = [{ name: this.series, type: this.bars ? 'column' : 'line', data: this.points.map((point, i) => ({ x: x[i], y: point.value })) }];
    if (this.target !== null) series.push({ name: this.i18n.translate('chart.target'), type: 'line', data: x.map(at => ({ x: at, y: this.target })) });
    const options: ApexOptions = {
      chart: { type: 'line', height: 240, toolbar: { show: false }, zoom: { enabled: false }, fontFamily: 'inherit', foreColor: ink,
        background: 'transparent', animations: { enabled: false } },
      theme: { mode: dark ? 'dark' : 'light' },
      series,
      colors: [token('--brand', '#465fff'), token('--gray-700', '#344054')],
      stroke: { width: [this.bars ? 0 : 3, 2], dashArray: [0, 6], curve: 'straight' },
      markers: { size: this.bars ? 0 : 4, hover: { size: 6 } },
      plotOptions: { bar: { columnWidth: '55%', borderRadius: 4, borderRadiusApplication: 'end' } },
      dataLabels: { enabled: false },
      xaxis: { ...xaxis, tooltip: { enabled: false }, axisBorder: { show: false }, axisTicks: { show: false } },
      yaxis: { labels: { formatter: (value: number) => `${Math.round(value * 10) / 10}` }, title: { text: unit } },
      grid: { borderColor: token('--gray-200', '#e4e7ec'), strokeDashArray: 3 },
      legend: { show: this.target !== null, position: 'top', horizontalAlign: 'left' },
      tooltip: { shared: true, intersect: false, ...(!this.bars && { x: { formatter: day } }), y: { formatter: format } },
    };
    if (this.chart) {
      await this.chart.updateOptions(options, true, false);
    } else {
      this.chart = new Apex(this.host.nativeElement, options);
      await this.chart.render();
    }
  }
}

/** Days since 1970 for a yyyy-MM-dd date, so equal distances on the axis are equal times. */
export function dayNumber(date: string): number {
  return Date.parse(`${date.slice(0, 10)}T00:00:00Z`) / 86_400_000;
}

/** The same calendar day in the reader's time zone, for formatting. */
function dateOfDay(day: number): Date {
  const utc = new Date(day * 86_400_000);
  return new Date(utc.getUTCFullYear(), utc.getUTCMonth(), utc.getUTCDate());
}

/** At most five labels, each on a whole day: the last one may lie a little after the last entry. */
export function dayAxis(days: number[]): { min?: number; max?: number; tickAmount?: number } {
  if (!days.length) return {};
  const min = Math.min(...days);
  const span = Math.max(1, Math.max(...days) - min);
  const step = Math.ceil(span / 4);
  const tickAmount = Math.ceil(span / step);
  return { min, max: min + step * tickAmount, tickAmount };
}
