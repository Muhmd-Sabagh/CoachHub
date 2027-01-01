import { HttpClient } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { environment } from '../../../environments/environment';
import { I18nService } from '../../core/i18n/i18n.service';
import { Weekday } from '../check-ins/check-ins.service';

export type HabitKind = 'CheckOff' | 'Amount' | 'Steps' | 'WaterMl' | 'SleepHours';
export type HabitDayState = 'Off' | 'Done' | 'Missed' | 'Open';
export const habitKinds: HabitKind[] = ['CheckOff', 'Amount', 'Steps', 'WaterMl', 'SleepHours'];

export interface HabitDay { date: string; state: HabitDayState; value: number | null; target: number; }
export interface HabitBadge { days: number; earnedOn: string; }
/** `recentDays` are the last four weeks, oldest first; today is the last one while the habit runs. */
export interface HabitProgress {
  currentStreak: number; bestStreak: number; doneDays: number; recentPercent: number | null; badges: HabitBadge[]; recentDays: HabitDay[];
}
export interface HabitInput {
  kind: HabitKind; name: string; notes: string | null; unit: string | null; target: number | null; weekdays: Weekday[];
  startsOn: string | null; endsOn: string | null;
}
/** A tracked habit fills in from the client's steps, water or sleep entries. */
export interface Habit extends HabitInput { id: string; target: number; startsOn: string; hasEnded: boolean; isTracked: boolean; progress: HabitProgress; }

/** An amount in the habit's unit: "9,000 steps", "7.5 h", "12 pages". */
export function habitAmount(habit: Pick<Habit, 'kind' | 'unit'>, value: number, i18n: I18nService): string {
  const unit = habit.kind === 'Steps' ? i18n.translate('unit.steps') : habit.kind === 'WaterMl' ? i18n.translate('unit.ml')
    : habit.kind === 'SleepHours' ? i18n.translate('habits.hours') : habit.unit ?? '';
  return `${i18n.formatNumber(value, '1.0-2')} ${unit}`.trim();
}

/** Habits (P32): the coach gives and changes them, the client records the days. */
@Injectable({ providedIn: 'root' })
export class HabitsService {
  constructor(private readonly http: HttpClient) {}

  mine() { return this.http.get<Habit[]>(`${environment.apiBaseUrl}/me/habits`); }
  /** 1 for a check-off, otherwise the amount; null clears the day. */
  record(id: string, date: string, value: number | null) { return this.http.put<Habit>(`${environment.apiBaseUrl}/me/habits/${id}/days/${date}`, { value }); }

  list(clientId: string) { return this.http.get<Habit[]>(this.client(clientId)); }
  save(clientId: string, id: string | null, input: HabitInput) {
    return id ? this.http.put<Habit>(`${this.client(clientId)}/${id}`, input) : this.http.post<Habit>(this.client(clientId), input);
  }
  delete(clientId: string, id: string) { return this.http.delete<void>(`${this.client(clientId)}/${id}`); }
  private client(id: string) { return `${environment.apiBaseUrl}/clients/${id}/habits`; }
}
