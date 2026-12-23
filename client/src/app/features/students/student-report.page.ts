import { DOCUMENT } from '@angular/common';
import {
  Component,
  ElementRef,
  OnDestroy,
  OnInit,
  computed,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { formatScore } from '../../core/api/exams.api';
import { StudentMonthlyReport } from '../../core/api/models';
import { StudentsApi } from '../../core/api/students.api';
import { CentreService } from '../../core/centre.service';
import { CardLabelsDirective } from '../../shared/card-labels';
import { Clock } from '../../shared/clock';
import { readApiFailure } from '../../shared/errors';
import { formatDate, formatMoney, formatMonth } from '../../shared/format';
import { MonthPicker } from '../../shared/month-picker';

/** The longest note the front desk may add before printing. */
const noteMaxLength = 500;

/** A4 portrait less the 12 mm margins, with a little room to spare, in millimetres. */
const printableMm = { width: 210 - 24 - 2, height: 297 - 24 - 4 };

/**
 * One student's month to print for the guardian on a single A4 page: attendance per group, the
 * month's exams against the group average, and the money side with earlier arrears. Sections
 * whose feature is off do not come from the server, so they are not shown. The note is typed
 * here for the printout only and is never saved.
 */
@Component({
  selector: 'app-student-report-page',
  imports: [CardLabelsDirective, MonthPicker, RouterLink],
  template: `
    <div class="page-header no-print">
      <p><a [routerLink]="['/students', id]">العودة إلى الطالب</a></p>
      <div class="actions">
        <app-month-picker
          [value]="month()"
          [max]="thisMonth"
          label="شهر التقرير"
          (valueChange)="pickMonth($event)"
        />
        <button type="button" (click)="print()" [disabled]="!report()">طباعة</button>
      </div>
    </div>

    @if (error(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }

    @if (report(); as r) {
      <label class="report-note-field no-print">
        ملاحظة لولي الأمر تظهر في الطباعة ولا تُحفظ
        <textarea
          id="report-note"
          rows="2"
          [attr.maxlength]="noteMaxLength"
          [value]="note()"
          (input)="note.set($any($event.target).value)"
        ></textarea>
      </label>

      <article #sheet class="card receipt guardian-report" aria-labelledby="report-title">
        <header>
          @if (centre.centre()?.branding?.logoUrl; as logo) {
            <img class="logo" [src]="logo" alt="" />
          }
          <p class="centre-name">{{ centre.centre()?.name }}</p>
          @if (contact(); as line) {
            <p class="contact">{{ line }}</p>
          }
          <h1 id="report-title">تقرير شهر {{ monthName(r.month) }}</h1>
        </header>

        <dl class="details">
          <dt>الطالب</dt>
          <dd class="student-name">{{ r.fullName }}</dd>
          <dt>الصف</dt>
          <dd>{{ r.gradeName }}</dd>
          @if (r.guardianName) {
            <dt>ولي الأمر</dt>
            <dd>{{ r.guardianName }}</dd>
          }
        </dl>

        @if (r.attendance; as rows) {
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
                  @for (a of rows; track a.groupId) {
                    <tr [attr.data-group]="a.groupId">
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

        @if (r.exams; as exams) {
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
                  @for (x of exams; track x.examId) {
                    <tr [attr.data-exam]="x.examId">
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

        @if (r.money; as money) {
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
                  @for (l of money.lines; track l.chargeId) {
                    <tr [attr.data-charge]="l.chargeId">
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
    }
  `,
})
export class StudentReportPage implements OnInit, OnDestroy {
  protected readonly centre = inject(CentreService);
  private readonly api = inject(StudentsApi);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly doc = inject(DOCUMENT);
  protected readonly id = Number(this.route.snapshot.paramMap.get('id'));
  protected readonly thisMonth = inject(Clock).today().slice(0, 7);
  protected readonly noteMaxLength = noteMaxLength;

  protected readonly month = signal(this.startMonth());
  protected readonly report = signal<StudentMonthlyReport | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly note = signal('');
  protected readonly contact = computed(() => {
    const c = this.centre.centre();
    return [c?.address, c?.phone].filter(Boolean).join(' · ');
  });
  private readonly sheet = viewChild<ElementRef<HTMLElement>>('sheet');
  private pageStyle: HTMLStyleElement | null = null;
  private readonly fit = () => this.fitToPage();
  private readonly unfit = () => this.clearFit();

  ngOnInit(): void {
    window.addEventListener('beforeprint', this.fit);
    window.addEventListener('afterprint', this.unfit);
    this.load();
  }

  ngOnDestroy(): void {
    window.removeEventListener('beforeprint', this.fit);
    window.removeEventListener('afterprint', this.unfit);
    this.pageStyle?.remove();
  }

  protected pickMonth(month: string): void {
    this.month.set(month);
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: { month },
      replaceUrl: true,
    });
    this.load();
  }

  protected print(): void {
    this.pageStyle ??= this.doc.head.appendChild(this.doc.createElement('style'));
    this.pageStyle.textContent = '@page { size: A4 portrait; margin: 12mm; }';
    this.fitToPage();
    window.print();
  }

  /**
   * Lays the report out as printed, at the paper's width, and scales it down if a busy month is
   * still taller than one page. On narrow screens the tables are cards until printing starts, so
   * it is not measured there and only the compact layout applies.
   */
  private fitToPage(): void {
    const sheet = this.sheet()?.nativeElement;
    if (!sheet) {
      return;
    }
    this.clearFit();
    sheet.classList.add('print-fit');
    if (window.matchMedia?.('screen and (max-width: 60rem)').matches) {
      return;
    }
    const px = 96 / 25.4;
    sheet.style.width = `${printableMm.width * px}px`;
    const zoom = Math.min(1, (printableMm.height * px) / sheet.scrollHeight);
    if (zoom < 1) {
      sheet.style.width = `${(printableMm.width * px) / zoom}px`;
      sheet.style.zoom = String(Math.min(zoom, (printableMm.height * px) / sheet.scrollHeight));
    }
  }

  private clearFit(): void {
    const sheet = this.sheet()?.nativeElement;
    sheet?.classList.remove('print-fit');
    sheet?.style.removeProperty('width');
    sheet?.style.removeProperty('zoom');
  }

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

  /** The month in the address when it is a real month up to this one, else this month. */
  private startMonth(): string {
    const asked = this.route.snapshot.queryParamMap.get('month');
    return asked && /^\d{4}-(0[1-9]|1[0-2])$/.test(asked) && asked <= this.thisMonth
      ? asked
      : this.thisMonth;
  }

  private load(): void {
    const month = this.month();
    this.error.set(null);
    this.api.monthlyReport(this.id, month).subscribe({
      next: (report) => {
        if (month === this.month()) {
          this.report.set(report);
        }
      },
      error: (error: unknown) => {
        if (month === this.month()) {
          this.report.set(null);
          this.error.set(readApiFailure(error).general);
        }
      },
    });
  }
}
