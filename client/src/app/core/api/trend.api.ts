import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

/**
 * One month of the trend. Money by the date it moved, as in the profit report; `collectedPiasters`
 * is less what was refunded. A figure is null when the centre does not have its feature.
 */
export interface TrendMonth {
  month: string;
  collectedPiasters: number | null;
  expensesPiasters: number | null;
  payoutsPiasters: number | null;
  netPiasters: number | null;
  present: number | null;
  recorded: number | null;
}

/** The last six months, oldest first, ending with the current one. */
export interface TrendReport {
  months: TrendMonth[];
}

/** For managers only: employees are refused. */
@Injectable({ providedIn: 'root' })
export class TrendApi {
  private readonly http = inject(HttpClient);

  get(): Observable<TrendReport> {
    return this.http.get<TrendReport>('/api/reports/trend');
  }
}
