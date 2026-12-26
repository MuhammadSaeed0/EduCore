import { DOCUMENT } from '@angular/common';
import { Component, ElementRef, OnDestroy, OnInit, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { StudentMonthlyReport } from '../../core/api/models';
import { ReportLinksApi } from '../../core/api/report-links.api';
import { StudentsApi } from '../../core/api/students.api';
import { CentreService } from '../../core/centre.service';
import { Feature } from '../../core/features';
import { Clock } from '../../shared/clock';
import { failureText, readApiFailure } from '../../shared/errors';
import { formatDate } from '../../shared/format';
import { MonthPicker } from '../../shared/month-picker';
import { ReportSheetComponent } from '../../shared/report-sheet';
import { openWhatsApp } from '../../shared/whatsapp-reminder';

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
  imports: [MonthPicker, ReportSheetComponent, RouterLink],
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
        @if (linkOn()) {
          <button
            type="button"
            class="secondary send-link"
            (click)="send()"
            [disabled]="!report() || sending()"
          >
            إرسال لولي الأمر
          </button>
        }
        <button type="button" (click)="print()" [disabled]="!report()">طباعة</button>
      </div>
    </div>

    @if (sendError(); as message) {
      <p class="status error no-print" role="alert">{{ message }}</p>
    }
    @if (sentUntil(); as until) {
      <p class="status no-print link-sent" role="status">
        واتساب مفتوح برسالة فيها رابط التقرير. الرابط يفتح هذا التقرير وحده بدون تسجيل دخول حتى
        {{ until }}، ويمكن للمدير إيقافه من صفحة الطالب.
      </p>
    }

    @if (error(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }

    @if (report(); as r) {
      <label class="report-note-field no-print">
        ملاحظة لولي الأمر تظهر في الطباعة فقط، ولا تُحفظ{{ linkOn() ? ' ولا تصل مع الرابط' : '' }}
        <textarea
          id="report-note"
          rows="2"
          [attr.maxlength]="noteMaxLength"
          [value]="note()"
          (input)="note.set($any($event.target).value)"
        ></textarea>
      </label>

      <app-report-sheet [report]="r" [note]="note()" />
    }
  `,
})
export class StudentReportPage implements OnInit, OnDestroy {
  private readonly api = inject(StudentsApi);
  private readonly linksApi = inject(ReportLinksApi);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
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
  private readonly centres = inject(CentreService);
  /** The link to the report is part of the bigger plans; printing is in all of them. */
  protected readonly linkOn = computed(() => this.centres.hasFeature(Feature.reportLink));
  protected readonly sending = signal(false);
  /** After WhatsApp opened with a link: until when it opens. */
  protected readonly sentUntil = signal<string | null>(null);
  protected readonly sendError = signal<string | null>(null);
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
    this.sentUntil.set(null);
    this.sendError.set(null);
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: { month },
      replaceUrl: true,
    });
    this.load();
  }

  /**
   * Makes a read-only link for the month shown and opens WhatsApp with it. The server builds the
   * message, and the staff member presses send there.
   */
  protected send(): void {
    this.sendError.set(null);
    this.sentUntil.set(null);
    this.sending.set(true);
    openWhatsApp(this.linksApi.create(this.id, this.month())).subscribe({
      next: (message) => {
        this.sending.set(false);
        this.sentUntil.set(formatDate(message.expiresAtUtc.slice(0, 10)));
      },
      error: (error: unknown) => {
        this.sending.set(false);
        this.sendError.set(failureText(error));
      },
    });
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
    const sheet = this.sheet();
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

  private sheet(): HTMLElement | null {
    return this.host.nativeElement.querySelector('.guardian-report');
  }

  private clearFit(): void {
    const sheet = this.sheet();
    sheet?.classList.remove('print-fit');
    sheet?.style.removeProperty('width');
    sheet?.style.removeProperty('zoom');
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
