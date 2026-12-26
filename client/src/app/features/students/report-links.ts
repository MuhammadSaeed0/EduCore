import { Component, effect, inject, input, signal } from '@angular/core';
import { ReportLink, ReportLinksApi } from '../../core/api/report-links.api';
import { CardLabelsDirective } from '../../shared/card-labels';
import { ConfirmService } from '../../shared/confirm';
import { failureText } from '../../shared/errors';
import { formatDate, formatMonth } from '../../shared/format';

/** For managers: the student's report links that still open, each with a button that stops it. */
@Component({
  selector: 'app-report-links',
  imports: [CardLabelsDirective],
  template: `
    @if (links().length || error()) {
      <section class="card" aria-labelledby="report-links-title">
        <h2 id="report-links-title">روابط التقارير المرسلة</h2>
        <p class="muted">من معه الرابط يفتح تقرير الشهر بدون تسجيل دخول حتى ينتهي أو توقفه.</p>
        @if (error(); as message) {
          <p class="status error" role="alert">{{ message }}</p>
        }
        <table appCardLabels class="data">
          <thead>
            <tr>
              <th scope="col">الشهر</th>
              <th scope="col">أرسله</th>
              <th scope="col">تاريخ الإرسال</th>
              <th scope="col">ينتهي في</th>
              <th scope="col"><span class="visually-hidden">إجراءات</span></th>
            </tr>
          </thead>
          <tbody>
            @for (link of links(); track link.id) {
              <tr>
                <td>{{ month(link.month) }}</td>
                <td>{{ link.createdByName }}</td>
                <td>{{ date(link.createdAtUtc) }}</td>
                <td>{{ date(link.expiresAtUtc) }}</td>
                <td class="row-actions">
                  <button type="button" class="secondary" [disabled]="busy()" (click)="stop(link)">
                    إيقاف الرابط
                  </button>
                </td>
              </tr>
            }
          </tbody>
        </table>
      </section>
    }
  `,
})
export class ReportLinksComponent {
  readonly studentId = input.required<number>();

  private readonly api = inject(ReportLinksApi);
  private readonly confirm = inject(ConfirmService);

  protected readonly links = signal<ReportLink[]>([]);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  constructor() {
    // The student page is reused when a link leads to another student.
    effect((onCleanup) => {
      const request = this.api.list(this.studentId()).subscribe({
        next: (links) => this.links.set(links),
        error: () => undefined,
      });
      onCleanup(() => {
        request.unsubscribe();
        this.links.set([]);
        this.error.set(null);
      });
    });
  }

  protected async stop(link: ReportLink): Promise<void> {
    const student = this.studentId();
    const question = `إيقاف رابط تقرير ${this.month(link.month)}؟ لن يفتح بعد ذلك عند ولي الأمر.`;
    if (this.busy() || !(await this.confirm.ask(question, 'إيقاف الرابط'))) {
      return;
    }
    this.busy.set(true);
    this.error.set(null);
    this.api.revoke(student, link.id).subscribe({
      next: () => {
        this.busy.set(false);
        this.links.update((links) => links.filter((l) => l.id !== link.id));
      },
      error: (error: unknown) => {
        this.busy.set(false);
        this.error.set(failureText(error));
      },
    });
  }

  protected month(value: string): string {
    return formatMonth(value);
  }

  protected date(value: string): string {
    return formatDate(value.slice(0, 10));
  }
}
