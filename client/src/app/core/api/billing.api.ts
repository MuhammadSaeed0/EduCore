import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import {
  Books,
  Charge,
  ChargePage,
  ChargeQuery,
  DailyCashReport,
  GenerateResult,
  MonthlyReport,
  AgingSummary,
  FamilyStatement,
  OverdueItem,
  PagedResult,
  Payment,
  PaymentInput,
  PaymentPage,
  PaymentQuery,
  RefundInput,
  SiblingDiscountRule,
  StudentBalance,
} from './models';

/** Only the parameters that are set, as query-string values. */
function params(values: Record<string, string | number | boolean | null | undefined>): HttpParams {
  let result = new HttpParams();
  for (const [key, value] of Object.entries(values)) {
    if (value !== null && value !== undefined && value !== '') {
      result = result.set(key, String(value));
    }
  }
  return result;
}

/** Monthly charges, payments and money reports. Amounts are piasters; months "yyyy-MM". */
@Injectable({ providedIn: 'root' })
export class BillingApi {
  private readonly http = inject(HttpClient);

  charges(query: ChargeQuery = {}): Observable<ChargePage> {
    return this.http.get<ChargePage>('/api/charges', {
      params: params({ ...query, status: query.status || null, search: query.search || null }),
    });
  }

  generate(month: string): Observable<GenerateResult> {
    return this.http.post<GenerateResult>('/api/charges/generate', null, {
      params: params({ month }),
    });
  }

  setDiscount(
    chargeId: number,
    discountPiasters: number,
    reason: string | null,
  ): Observable<Charge> {
    return this.http.put<Charge>(`/api/charges/${chargeId}/discount`, { discountPiasters, reason });
  }

  siblingDiscount(): Observable<SiblingDiscountRule> {
    return this.http.get<SiblingDiscountRule>('/api/charges/sibling-discount');
  }

  /** The discount given when a month's charges are made (managers). */
  setSiblingDiscount(rule: SiblingDiscountRule): Observable<SiblingDiscountRule> {
    return this.http.put<SiblingDiscountRule>('/api/charges/sibling-discount', rule);
  }

  /** Takes a student out of the siblings discount, or back in (managers). */
  excludeFromSiblingDiscount(
    studentId: number,
    excluded: boolean,
  ): Observable<{ excluded: boolean }> {
    return this.http.put<{ excluded: boolean }>(`/api/students/${studentId}/sibling-discount`, {
      excluded,
    });
  }

  payments(query: PaymentQuery = {}): Observable<PaymentPage> {
    return this.http.get<PaymentPage>('/api/payments', {
      params: params({
        ...query,
        includeVoided: query.includeVoided === false ? false : null,
        search: query.search || null,
      }),
    });
  }

  payment(id: number): Observable<Payment> {
    return this.http.get<Payment>(`/api/payments/${id}`);
  }

  pay(input: PaymentInput): Observable<Payment> {
    return this.http.post<Payment>('/api/payments', input);
  }

  void(id: number, reason: string): Observable<Payment> {
    return this.http.post<Payment>(`/api/payments/${id}/void`, { reason });
  }

  /** Gives part of a payment back (managers); answers with the payment as it is now. */
  refund(id: number, input: RefundInput): Observable<Payment> {
    return this.http.post<Payment>(`/api/payments/${id}/refunds`, input);
  }

  balance(studentId: number): Observable<StudentBalance> {
    return this.http.get<StudentBalance>(`/api/students/${studentId}/balance`);
  }

  familyStatement(studentId: number): Observable<FamilyStatement> {
    return this.http.get<FamilyStatement>(`/api/students/${studentId}/family-statement`);
  }

  /** Students owing up to this month; `minAge` keeps those owing for a charge at least that many months old. */
  overdue(page = 1, pageSize?: number, minAge = 0): Observable<PagedResult<OverdueItem>> {
    return this.http.get<PagedResult<OverdueItem>>('/api/reports/overdue', {
      params: params({
        page: page > 1 ? page : null,
        pageSize,
        minAge: minAge > 0 ? minAge : null,
      }),
    });
  }

  aging(): Observable<AgingSummary> {
    return this.http.get<AgingSummary>('/api/reports/overdue/aging');
  }

  /** One day's cash; `date` is "yyyy-MM-dd" (default today). */
  daily(date?: string): Observable<DailyCashReport> {
    return this.http.get<DailyCashReport>('/api/reports/daily', { params: params({ date }) });
  }

  books(): Observable<Books> {
    return this.http.get<Books>('/api/books');
  }

  /** Closes a month; `month` is "yyyy-MM". */
  closeMonth(month: string): Observable<Books> {
    return this.http.post<Books>(`/api/books/${month}/close`, {});
  }

  reopenMonth(month: string, reason: string): Observable<Books> {
    return this.http.post<Books>(`/api/books/${month}/reopen`, { reason });
  }

  monthly(month: string): Observable<MonthlyReport> {
    return this.http.get<MonthlyReport>('/api/reports/monthly', { params: params({ month }) });
  }
}
