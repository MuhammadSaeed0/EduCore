import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { countOf, formatMoney } from '../../shared/format';
import { PagedResult } from './models';

/** 1 = share of collected, 2 = per session, 3 = fixed monthly (server enum values). */
export type PayKind = 1 | 2 | 3;

export const payKindNames: Record<PayKind, string> = {
  1: 'نسبة من المحصل',
  2: 'مبلغ عن كل حصة',
  3: 'مبلغ شهري ثابت',
};

export interface PayRule {
  kind: PayKind;
  percentBasisPoints: number | null;
  amountPiasters: number | null;
}

export interface GroupPayRuleItem {
  groupId: number;
  groupName: string;
  teacherId: number;
  teacherName: string;
  isActive: boolean;
  /** The rule as of the month asked for. */
  rule: PayRule | null;
  /** First day of the month that rule started; null without a rule. */
  from: string | null;
  /** First day of the next month with a change set in advance, if any. */
  nextChange: string | null;
}

export interface PayRuleInput {
  kind: PayKind | null;
  percentBasisPoints: number | null;
  amountPiasters: number | null;
  /** First day of the month the rule starts; earlier months keep theirs. */
  from: string;
}

export interface PayLine {
  groupId: number;
  groupName: string;
  rule: PayRule;
  charges: number;
  collectedPiasters: number;
  sessions: number;
  duePiasters: number;
  /** Sessions cancelled in the month; not among `sessions`. */
  cancelledSessions?: number;
  /** How many of `sessions` were make-ups. */
  makeUpSessions?: number;
}

export interface TeacherStatement {
  teacherId: number;
  teacherName: string;
  lines: PayLine[];
  duePiasters: number;
  paidPiasters: number;
  remainingPiasters: number;
}

export interface PayrollStatement {
  month: string;
  teachers: TeacherStatement[];
  groupsWithoutRule: {
    groupId: number;
    groupName: string;
    teacherId: number;
    teacherName: string;
  }[];
  duePiasters: number;
  paidPiasters: number;
  remainingPiasters: number;
}

export interface Payout {
  id: number;
  number: number;
  teacherId: number;
  teacherName: string;
  month: string;
  amountPiasters: number;
  paidOn: string;
  notes: string | null;
  recordedByName: string;
  createdAtUtc: string;
  isVoided: boolean;
  voidedAtUtc: string | null;
  voidedByName: string | null;
  voidReason: string | null;
}

export interface PayoutInput {
  teacherId: number;
  /** First day of the month, "yyyy-MM-01". */
  month: string;
  amountPiasters: number;
  paidOn: string | null;
  notes: string | null;
}

/** "70%" from 7000 basis points; "33.33%" from 3333. */
export function formatPercent(basisPoints: number): string {
  const value = basisPoints / 100;
  return `${Number.isInteger(value) ? value : value.toFixed(2).replace(/0$/, '')}%`;
}

/** A rule as one line of Arabic: "70% من المحصل", "150 ج.م عن كل حصة", "3,000 ج.م شهريًا". */
export function describeRule(rule: PayRule | null): string {
  if (!rule) {
    return 'بدون قاعدة';
  }
  switch (rule.kind) {
    case 1:
      return `${formatPercent(rule.percentBasisPoints ?? 0)} من المحصل`;
    case 2:
      return `${formatMoney(rule.amountPiasters ?? 0)} عن كل حصة`;
    default:
      return `${formatMoney(rule.amountPiasters ?? 0)} شهريًا`;
  }
}

/** How a line's amount was worked out: "70% من 3,000 ج.م", "4 حصص × 150 ج.م". */
export function describeBasis(rule: PayRule, collectedPiasters: number, sessions: number): string {
  switch (rule.kind) {
    case 1:
      return `${formatPercent(rule.percentBasisPoints ?? 0)} من ${formatMoney(collectedPiasters)}`;
    case 2:
      return `${countOf(sessions, 'sessions')} × ${formatMoney(rule.amountPiasters ?? 0)}`;
    default:
      return 'مبلغ شهري ثابت';
  }
}

/** "منها تعويضية: 1 · ملغية: 2" for a line with cancelled or make-up sessions; null otherwise. */
export function describeChanges(line: PayLine): string | null {
  const parts = [
    line.makeUpSessions ? `منها تعويضية: ${line.makeUpSessions}` : null,
    line.cancelledSessions ? `ملغية: ${line.cancelledSessions}` : null,
  ].filter(Boolean);
  return parts.length ? parts.join(' · ') : null;
}

/** Teacher pay (managers, full plan). Amounts are piasters; months "yyyy-MM". */
@Injectable({ providedIn: 'root' })
export class PayrollApi {
  private readonly http = inject(HttpClient);

  /** Each group's rule as of the month (yyyy-MM). */
  rules(month: string): Observable<GroupPayRuleItem[]> {
    return this.http.get<GroupPayRuleItem[]>('/api/payroll/rules', {
      params: new HttpParams().set('month', month),
    });
  }

  setRule(groupId: number, input: PayRuleInput): Observable<GroupPayRuleItem> {
    return this.http.put<GroupPayRuleItem>(`/api/payroll/rules/${groupId}`, input);
  }

  /** Cancels the group's rule change set ahead for a later month ('yyyy-MM'). */
  cancelChange(groupId: number, month: string): Observable<GroupPayRuleItem> {
    return this.http.delete<GroupPayRuleItem>(`/api/payroll/rules/${groupId}/${month}`);
  }

  statement(month: string): Observable<PayrollStatement> {
    return this.http.get<PayrollStatement>('/api/payroll', { params: { month } });
  }

  payouts(month: string): Observable<PagedResult<Payout>> {
    return this.http.get<PagedResult<Payout>>('/api/payroll/payouts', {
      params: new HttpParams().set('month', month).set('pageSize', 200),
    });
  }

  pay(input: PayoutInput): Observable<Payout> {
    return this.http.post<Payout>('/api/payroll/payouts', input);
  }

  void(id: number, reason: string): Observable<Payout> {
    return this.http.post<Payout>(`/api/payroll/payouts/${id}/void`, { reason });
  }
}
