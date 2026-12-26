import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

/** Server enum values. */
export type ExpenseCategory = 1 | 2 | 3 | 4 | 5 | 6 | 99;

export const expenseCategoryNames: Record<ExpenseCategory, string> = {
  1: 'إيجار',
  2: 'رواتب الموظفين',
  3: 'كهرباء ومياه وإنترنت',
  4: 'أدوات ومستلزمات',
  5: 'دعاية وإعلان',
  6: 'صيانة',
  99: 'أخرى',
};

export const expenseCategories = Object.keys(expenseCategoryNames).map(Number) as ExpenseCategory[];

export function expenseCategoryName(value: unknown): string {
  return expenseCategoryNames[value as ExpenseCategory] ?? '';
}

export interface Expense {
  id: number;
  number: number;
  category: ExpenseCategory;
  amountPiasters: number;
  spentOn: string;
  description: string;
  recordedByName: string;
  createdAtUtc: string;
  isVoided: boolean;
  voidedAtUtc: string | null;
  voidedByName: string | null;
  voidReason: string | null;
}

export interface ExpensePage {
  items: Expense[];
  total: number;
  page: number;
  pageSize: number;
  /** Total of the expenses that count (not voided) over the whole filter. */
  amountPiasters: number;
}

export interface ExpenseQuery {
  from?: string | null;
  to?: string | null;
  category?: ExpenseCategory | null;
  includeVoided?: boolean;
  page?: number;
  pageSize?: number;
}

export interface ExpenseInput {
  category: ExpenseCategory;
  amountPiasters: number;
  spentOn: string | null;
  description: string;
}

export interface ProfitReport {
  month: string;
  cashReceivedPiasters: number;
  refundedPiasters: number;
  expensesPiasters: number;
  teacherPayoutsPiasters: number;
  netPiasters: number;
  categories: { category: ExpenseCategory; count: number; amountPiasters: number }[];
}

/** Expenses and the month's profit (managers, full plan). Amounts are piasters. */
@Injectable({ providedIn: 'root' })
export class ExpensesApi {
  private readonly http = inject(HttpClient);

  list(query: ExpenseQuery = {}): Observable<ExpensePage> {
    let params = new HttpParams();
    for (const [key, value] of Object.entries(query)) {
      if (value !== null && value !== undefined && value !== '') {
        params = params.set(key, String(value));
      }
    }
    return this.http.get<ExpensePage>('/api/expenses', { params });
  }

  create(input: ExpenseInput): Observable<Expense> {
    return this.http.post<Expense>('/api/expenses', input);
  }

  void(id: number, reason: string): Observable<Expense> {
    return this.http.post<Expense>(`/api/expenses/${id}/void`, { reason });
  }

  profit(month: string): Observable<ProfitReport> {
    return this.http.get<ProfitReport>('/api/reports/profit', { params: { month } });
  }
}
