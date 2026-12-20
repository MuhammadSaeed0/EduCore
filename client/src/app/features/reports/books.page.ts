import { CardLabelsDirective } from '../../shared/card-labels';
import { MonthPicker } from '../../shared/month-picker';
import { Component, OnInit, inject, signal } from '@angular/core';
import { BillingApi } from '../../core/api/billing.api';
import { Books } from '../../core/api/models';
import { ConfirmService } from '../../shared/confirm';
import { failureText, readApiFailure } from '../../shared/errors';
import { formatDateTime, formatMonth } from '../../shared/format';
import { ReportTabsComponent } from './report-tabs';

export const reopenReasonMaxLength = 200;

/**
 * Closing months (managers). A closed month locks the money dated in it; months close in order,
 * and only the latest closed month can be reopened, with a reason.
 */
@Component({
  selector: 'app-books-page',
  imports: [CardLabelsDirective, MonthPicker, ReportTabsComponent],
  template: `
    <h1>إقفال الشهور</h1>
    <app-report-tabs />

    @if (error(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }

    @if (books(); as b) {
      <section class="card" aria-labelledby="close-title">
        <h2 id="close-title">إقفال شهر</h2>
        @if (b.closedThrough; as through) {
          <p class="through">الشهور مقفولة حتى نهاية {{ monthName(through) }}.</p>
        } @else {
          <p class="through">لم يُقفل أي شهر بعد.</p>
        }
        <p class="muted">
          بعد إقفال الشهر لا يمكن تسجيل أو إلغاء دفعة أو مصروف أو صرف لمدرس بتاريخ فيه، ولا إنشاء
          اشتراكاته أو تعديل خصوماته. تحصيل اشتراك شهر مقفول أو الصرف لمدرس عنه بتاريخ لاحق مسموح.
        </p>

        @if (!b.closedThrough) {
          <label>
            الشهر
            <app-month-picker
              class="first-month"
              [max]="monthValue(b.latestClosable)"
              [value]="firstMonth()"
              (valueChange)="firstMonth.set($event)"
            />
          </label>
          <p class="muted">إقفال أول شهر يقفل معه كل ما قبله.</p>
          <button type="button" class="close" (click)="close(firstMonth())" [disabled]="busy()">
            إقفال الشهر
          </button>
        } @else if (b.nextToClose; as next) {
          <button type="button" class="close" (click)="close(monthValue(next))" [disabled]="busy()">
            إقفال {{ monthName(next) }}
          </button>
        } @else {
          <p class="none">لا يوجد شهر منتهٍ لم يُقفل بعد.</p>
        }
        @if (closeError(); as message) {
          <p class="status error close-error" role="alert">{{ message }}</p>
        }
      </section>

      @if (b.closed.length) {
        <section class="card" aria-labelledby="closed-title">
          <h2 id="closed-title">الشهور المقفولة</h2>
          <table appCardLabels class="data closed">
            <thead>
              <tr>
                <th scope="col">الشهر</th>
                <th scope="col">أقفله</th>
                <th scope="col">التاريخ</th>
              </tr>
            </thead>
            <tbody>
              @for (m of b.closed; track m.month) {
                <tr>
                  <td>{{ monthName(m.month) }}</td>
                  <td>{{ m.closedByName }}</td>
                  <td>{{ dateTime(m.closedAtUtc) }}</td>
                </tr>
              }
            </tbody>
          </table>

          <h3>إعادة فتح {{ monthName(b.closed[0].month) }}</h3>
          <label for="reopen-reason">سبب إعادة الفتح</label>
          <input
            id="reopen-reason"
            [maxLength]="reasonMaxLength"
            [value]="reason()"
            (input)="reason.set($any($event.target).value)"
          />
          @if (reopenError(); as message) {
            <p class="status error reopen-error" role="alert">{{ message }}</p>
          }
          <button
            type="button"
            class="danger reopen"
            (click)="reopen(b.closed[0].month)"
            [disabled]="busy()"
          >
            إعادة فتح الشهر
          </button>
        </section>
      }
    }
  `,
})
export class BooksPage implements OnInit {
  private readonly api = inject(BillingApi);
  private readonly confirm = inject(ConfirmService);

  protected readonly reasonMaxLength = reopenReasonMaxLength;
  protected readonly books = signal<Books | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly closeError = signal<string | null>(null);
  protected readonly reopenError = signal<string | null>(null);
  protected readonly firstMonth = signal('');
  protected readonly reason = signal('');
  protected readonly busy = signal(false);

  ngOnInit(): void {
    this.api.books().subscribe({
      next: (books) => this.show(books),
      error: (error: unknown) => this.error.set(readApiFailure(error).general),
    });
  }

  protected monthName(value: string): string {
    return formatMonth(value);
  }

  /** "yyyy-MM-dd" → "yyyy-MM". */
  protected monthValue(value: string): string {
    return value.slice(0, 7);
  }

  protected dateTime(utc: string): string {
    return formatDateTime(utc);
  }

  protected async close(month: string): Promise<void> {
    if (!/^\d{4}-\d{2}$/.test(month)) {
      this.closeError.set('اختر الشهر.');
      return;
    }

    if (!(await this.confirm.ask(`إقفال ${formatMonth(month)}؟`, 'إقفال الشهر'))) {
      return;
    }

    this.busy.set(true);
    this.closeError.set(null);
    this.api.closeMonth(month).subscribe({
      next: (books) => this.show(books),
      error: (error: unknown) => {
        this.busy.set(false);
        this.closeError.set(failureText(error));
      },
    });
  }

  protected async reopen(month: string): Promise<void> {
    const reason = this.reason().trim();
    if (!reason) {
      this.reopenError.set('اكتب سبب إعادة الفتح.');
      return;
    }

    if (!(await this.confirm.ask(`إعادة فتح ${formatMonth(month)}؟`, 'إعادة فتح الشهر'))) {
      return;
    }

    this.busy.set(true);
    this.reopenError.set(null);
    this.api.reopenMonth(this.monthValue(month), reason).subscribe({
      next: (books) => {
        this.reason.set('');
        this.show(books);
      },
      error: (error: unknown) => {
        this.busy.set(false);
        this.reopenError.set(failureText(error));
      },
    });
  }

  private show(books: Books): void {
    this.busy.set(false);
    this.books.set(books);
    this.firstMonth.set(this.monthValue(books.latestClosable));
  }
}
