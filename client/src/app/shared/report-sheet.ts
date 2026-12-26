import { Component, computed, inject, input } from '@angular/core';
import { formatScore } from '../core/api/exams.api';
import { SharedReport } from '../core/api/models';
import { CentreService } from '../core/centre.service';
import { CardLabelsDirective } from './card-labels';
import { formatDate, formatMoney, formatMonth } from './format';

/**
 * A student's month as the guardian reads it, under the centre's name and logo: attendance per
 * group, the exams against the group's average, and the money side. Printed from the student's
 * report page, and shown as it is to whoever opens a report link. A section that did not come from
 * the server (its feature is off) is left out.
 */
@Component({
  selector: 'app-report-sheet',
  imports: [CardLabelsDirective],
  template: `
    <article class="card receipt guardian-report" aria-labelledby="report-title">
      <header>
        @if (centre.centre()?.branding?.logoUrl; as logo) {
          <img class="logo" [src]="logo" alt="" />
        }
        <p class="centre-name">{{ centre.centre()?.name }}</p>
        @if (contact(); as line) {
          <p class="contact">{{ line }}</p>
        }
        <h1 id="report-title">تقرير شهر {{ monthName(report().month) }}</h1>
      </header>

      <dl class="details">
        <dt>الطالب</dt>
        <dd class="student-name">{{ report().fullName }}</dd>
        <dt>الصف</dt>
        <dd>{{ report().gradeName }}</dd>
        @if (report().guardianName) {
          <dt>ولي الأمر</dt>
          <dd>{{ report().guardianName }}</dd>
        }
      </dl>

      @if (report().attendance; as rows) {
        <section class="report-attendance" aria-labelledby="report-attendance-title">
          <h2 id="report-attendance-title">الحضور</h2>
          @if (rows.length) {
            <table appCardLabels class="data compact">
              <thead>
                <tr>
                  <th scope="col">المجموعة</th>
                  <th scope="col">حضر</th>
                  <th scope="col">غاب</th>
                  <th scope="col">بعذر</th>
                </tr>
              </thead>
              <tbody>
                @for (a of rows; track $index) {
                  <tr>
                    <td class="phone-head">{{ a.groupName }}</td>
                    <td class="present phone-meta">{{ a.present }}</td>
                    <td class="absent phone-meta">{{ a.absent }}</td>
                    <td class="excused phone-meta">{{ a.excused }}</td>
                  </tr>
                }
              </tbody>
            </table>
          } @else {
            <p class="muted">لا توجد حصص في هذا الشهر.</p>
          }
        </section>
      }

      @if (report().exams; as exams) {
        <section class="report-exams" aria-labelledby="report-exams-title">
          <h2 id="report-exams-title">الامتحانات</h2>
          @if (exams.length) {
            <table appCardLabels class="data compact">
              <thead>
                <tr>
                  <th scope="col">التاريخ</th>
                  <th scope="col">الامتحان</th>
                  <th scope="col">المجموعة</th>
                  <th scope="col">الدرجة</th>
                  <th scope="col">متوسط المجموعة</th>
                </tr>
              </thead>
              <tbody>
                @for (x of exams; track $index) {
                  <tr>
                    <td class="phone-meta">{{ date(x.heldOn) }}</td>
                    <td class="phone-head">{{ x.title }}</td>
                    <td class="phone-meta">{{ x.groupName }}</td>
                    <td class="score phone-key">
                      {{ x.isAbsent ? 'غائب' : outOf(x.score ?? 0, x.maxScore) }}
                    </td>
                    <td class="average phone-meta">
                      {{ x.average === null ? '—' : outOf(x.average, x.maxScore) }}
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          } @else {
            <p class="muted">لا توجد امتحانات في هذا الشهر.</p>
          }
        </section>
      }

      @if (report().money; as money) {
        <section class="report-money" aria-labelledby="report-money-title">
          <h2 id="report-money-title">الحساب</h2>
          @if (money.lines.length) {
            <table appCardLabels class="data compact">
              <thead>
                <tr>
                  <th scope="col">المجموعة</th>
                  <th scope="col">الاشتراك</th>
                  <th scope="col">المدفوع</th>
                  <th scope="col">الباقي</th>
                </tr>
              </thead>
              <tbody>
                @for (l of money.lines; track $index) {
                  <tr>
                    <td class="phone-head">{{ l.groupName }}</td>
                    <td class="phone-meta">{{ amount(l.netPiasters) }}</td>
                    <td class="phone-meta">{{ amount(l.paidPiasters) }}</td>
                    <td class="phone-key">{{ amount(l.remainingPiasters) }}</td>
                  </tr>
                }
              </tbody>
              @if (money.lines.length > 1) {
                <tfoot>
                  <tr>
                    <th scope="row">الإجمالي</th>
                    <td>{{ amount(money.duePiasters) }}</td>
                    <td>{{ amount(money.paidPiasters) }}</td>
                    <td>{{ amount(money.remainingPiasters) }}</td>
                  </tr>
                </tfoot>
              }
            </table>
          } @else {
            <p class="muted">لا يوجد اشتراك لهذا الشهر.</p>
          }
          <dl class="details money-totals">
            @if (money.arrearsPiasters > 0) {
              <dt>متأخرات من شهور سابقة</dt>
              <dd class="arrears">{{ amount(money.arrearsPiasters) }}</dd>
            }
            <dt>المطلوب الآن</dt>
            <dd class="owed">{{ amount(money.remainingPiasters + money.arrearsPiasters) }}</dd>
          </dl>
        </section>
      }

      @if (note().trim(); as text) {
        <section class="report-note" aria-labelledby="report-note-title">
          <h2 id="report-note-title">ملاحظة</h2>
          <p>{{ text }}</p>
        </section>
      }

      @if (centre.centre()?.branding?.receiptFooter; as footer) {
        <p class="footer">{{ footer }}</p>
      }
    </article>
  `,
})
export class ReportSheetComponent {
  readonly report = input.required<SharedReport>();
  /** Typed by the front desk for the printout only. */
  readonly note = input('');

  protected readonly centre = inject(CentreService);
  protected readonly contact = computed(() => {
    const c = this.centre.centre();
    return [c?.address, c?.phone].filter(Boolean).join(' · ');
  });

  protected monthName(value: string): string {
    return formatMonth(value);
  }

  protected date(value: string): string {
    return formatDate(value);
  }

  protected amount(piasters: number): string {
    return formatMoney(piasters);
  }

  protected outOf(score: number, max: number): string {
    return `${formatScore(score)} من ${formatScore(max)}`;
  }
}
