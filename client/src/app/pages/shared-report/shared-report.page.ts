import { HttpErrorResponse } from '@angular/common/http';
import { Component, OnInit, inject, signal } from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import { SharedReport } from '../../core/api/models';
import { ReportLinksApi } from '../../core/api/report-links.api';
import { ReportSheetComponent } from '../../shared/report-sheet';

/**
 * A student's monthly report opened from the link a guardian was sent. No sign-in, and nothing
 * here leads into the site.
 */
@Component({
  selector: 'app-shared-report-page',
  imports: [ReportSheetComponent],
  host: { class: 'shared-report' },
  template: `
    <main>
      @if (report(); as r) {
        <app-report-sheet [report]="r" />
      } @else if (state() === 'missing') {
        <section class="card">
          <h1>الرابط غير متاح</h1>
          <p>انتهت مدة هذا الرابط أو تم إيقافه. اطلب من السنتر رابطًا جديدًا.</p>
        </section>
      } @else if (state() === 'failed') {
        <section class="card">
          <p class="status error" role="alert">تعذر فتح التقرير. حاول مرة أخرى بعد دقيقة.</p>
          <div class="actions">
            <button type="button" (click)="load()">إعادة المحاولة</button>
          </div>
        </section>
      } @else {
        <p class="status" role="status">جاري التحميل…</p>
      }
    </main>
  `,
})
export class SharedReportPage implements OnInit {
  private readonly api = inject(ReportLinksApi);
  private readonly token = inject(ActivatedRoute).snapshot.paramMap.get('token') ?? '';

  protected readonly report = signal<SharedReport | null>(null);
  protected readonly state = signal<'loading' | 'missing' | 'failed'>('loading');

  ngOnInit(): void {
    this.load();
  }

  protected load(): void {
    this.state.set('loading');
    this.api.read(this.token).subscribe({
      next: (report) => this.report.set(report),
      error: (error: unknown) =>
        this.state.set(
          error instanceof HttpErrorResponse && error.status === 404 ? 'missing' : 'failed',
        ),
    });
  }
}
