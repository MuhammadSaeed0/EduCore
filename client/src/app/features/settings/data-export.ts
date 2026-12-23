import { Component, inject, signal } from '@angular/core';
import { BackupsApi, downloadName, saveFile } from '../../core/api/backups.api';
import { failureText } from '../../shared/errors';

/**
 * A copy of all the centre's data for its managers: one spreadsheet (CSV) per table, in a ZIP.
 * The server builds it from this centre only, records the download and allows a few per hour.
 */
@Component({
  selector: 'app-data-export',
  template: `
    <section class="card" aria-labelledby="export-title">
      <h2 id="export-title">نسخة من بيانات السنتر</h2>
      <p class="muted">
        ملف مضغوط فيه كل بيانات السنتر: الطلاب، والمدرسين، والمجموعات، والحضور، والمصروفات،
        والمدفوعات، والامتحانات، والمرتبات، وسجل العمليات. كل جدول في ملف يفتح في
        <bdi dir="ltr">Excel</bdi>. احتفظ بالملف في مكان آمن لأن فيه أرقام تليفونات الطلاب وأولياء
        الأمور.
      </p>
      @if (error(); as message) {
        <p class="status error" role="alert">{{ message }}</p>
      }
      @if (done()) {
        <p class="status success" role="status">تم تنزيل النسخة.</p>
      }
      <div class="actions">
        <button type="button" (click)="download()" [disabled]="busy()">
          {{ busy() ? 'جاري تجهيز النسخة…' : 'تنزيل نسخة من بيانات السنتر' }}
        </button>
      </div>
    </section>
  `,
})
export class DataExportComponent {
  private readonly api = inject(BackupsApi);

  protected readonly busy = signal(false);
  protected readonly done = signal(false);
  protected readonly error = signal<string | null>(null);

  protected download(): void {
    this.busy.set(true);
    this.done.set(false);
    this.error.set(null);
    this.api.centreExport().subscribe({
      next: (response) => {
        saveFile(response.body!, downloadName(response, 'centre-data.zip'));
        this.busy.set(false);
        this.done.set(true);
      },
      error: (error: unknown) => {
        this.busy.set(false);
        this.error.set(failureText(error));
      },
    });
  }
}
