import { Component, OnInit, inject, signal } from '@angular/core';
import { BackupStatus, BackupsApi, downloadName, saveFile } from '../../core/api/backups.api';
import { failureText } from '../../shared/errors';
import { formatDateTime } from '../../shared/format';

/**
 * A backup of the whole platform (every centre and account) for its super admins. The hosting
 * keeps no backups, so this file is the only copy: it is downloaded and kept off the server.
 */
@Component({
  selector: 'app-platform-backup',
  template: `
    <section class="card" aria-labelledby="backup-title">
      <h2 id="backup-title">النسخة الاحتياطية</h2>
      <p class="muted">
        ملف واحد فيه كل بيانات المنصة: كل السناتر وحساباتها. الاستضافة الحالية لا تحتفظ بنسخ
        احتياطية، فنزّل نسخة كل أسبوع على الأقل واحفظها في مكان آمن خارج الموقع. طريقة استرجاعها في
        ملف <bdi dir="ltr">README</bdi> بالمشروع.
      </p>
      @if (status(); as s) {
        <p class="backup-last" [class.overdue]="s.overdue">
          @if (s.lastBackupAtUtc; as at) {
            آخر نسخة: <bdi>{{ dateTime(at) }}</bdi>، بواسطة {{ s.lastBackupBy }}.
          } @else {
            لم تُؤخذ أي نسخة احتياطية بعد.
          }
        </p>
      }
      @if (error(); as message) {
        <p class="status error" role="alert">{{ message }}</p>
      }
      <div class="actions">
        <button type="button" (click)="download()" [disabled]="busy()">
          {{ busy() ? 'جاري تجهيز النسخة…' : 'تنزيل نسخة احتياطية' }}
        </button>
      </div>
    </section>
  `,
})
export class PlatformBackupComponent implements OnInit {
  private readonly api = inject(BackupsApi);

  protected readonly status = signal<BackupStatus | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  ngOnInit(): void {
    this.load();
  }

  protected dateTime(utc: string): string {
    return formatDateTime(utc);
  }

  protected download(): void {
    this.busy.set(true);
    this.error.set(null);
    this.api.platformBackup().subscribe({
      next: (response) => {
        saveFile(response.body!, downloadName(response, 'educore-backup.zip'));
        this.busy.set(false);
        this.load();
      },
      error: (error: unknown) => {
        this.busy.set(false);
        this.error.set(failureText(error));
      },
    });
  }

  private load(): void {
    this.api.platformStatus().subscribe({
      next: (status) => this.status.set(status),
      error: () => undefined,
    });
  }
}
