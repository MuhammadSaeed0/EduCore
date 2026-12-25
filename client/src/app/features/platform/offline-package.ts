import { Component, inject, input, output, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { downloadName, saveFile } from '../../core/api/backups.api';
import { OfflineCopyApi, OfflineOverview, OfflinePackage } from '../../core/api/offline-copy.api';
import { ConfirmService } from '../../shared/confirm';
import { failureText } from '../../shared/errors';
import { formatDateTime } from '../../shared/format';

/** The most the server takes. */
const maxBytes = 10 * 1024 * 1024;

const megabytes = new Intl.NumberFormat('ar-EG-u-nu-latn', { maximumFractionDigits: 1 });

/** The file customers get with their code: uploaded once for each version, downloaded from anywhere. */
@Component({
  selector: 'app-offline-package',
  template: `
    <section class="card" aria-labelledby="package-title">
      <h2 id="package-title">ملف البرنامج</h2>
      <p class="muted">الملف الذي ترسله للعميل مع الكود. فيه البرنامج وشرح تشغيله على جهازه.</p>
      @if (file(); as f) {
        <dl class="details">
          <dt>الملف الحالي</dt>
          <dd>
            <bdi dir="ltr">{{ f.fileName }}</bdi>، {{ size(f) }} ميجابايت
          </dd>
          <dt>رُفع في</dt>
          <dd>
            <bdi>{{ dateTime(f.uploadedAtUtc) }}</bdi>، بواسطة {{ f.uploadedBy }}
          </dd>
        </dl>
      } @else {
        <p>لم يُرفع ملف البرنامج بعد.</p>
      }
      <div class="actions">
        @if (file()) {
          <button type="button" class="download" [disabled]="busy() !== null" (click)="download()">
            {{ busy() === 'download' ? 'جاري التنزيل…' : 'تنزيل الملف' }}
          </button>
        }
        <span class="file-picker">
          <input
            id="package-file"
            class="visually-hidden"
            type="file"
            accept=".zip"
            [disabled]="busy() !== null"
            (change)="upload($any($event.target))"
          />
          <label for="package-file" class="button" [class.secondary]="file() !== null">
            {{ busy() === 'upload' ? 'جاري الرفع…' : file() ? 'رفع إصدار جديد' : 'رفع الملف' }}
          </label>
        </span>
      </div>
      <p class="muted">
        يُصنع الملف على جهازك بالأمر <bdi dir="ltr">npm run package</bdi> في مشروع النسخة الأوفلاين،
        وتجده في مجلد <bdi dir="ltr">release</bdi>.
      </p>
      @if (done(); as message) {
        <p class="status success" role="status">{{ message }}</p>
      }
      @if (error(); as message) {
        <p class="status error" role="alert">{{ message }}</p>
      }
    </section>
  `,
})
export class OfflinePackageComponent {
  private readonly api = inject(OfflineCopyApi);
  private readonly confirm = inject(ConfirmService);

  readonly file = input.required<OfflinePackage | null>();
  readonly changed = output<OfflineOverview>();

  protected readonly busy = signal<'download' | 'upload' | null>(null);
  protected readonly done = signal<string | null>(null);
  protected readonly error = signal<string | null>(null);

  protected size(file: OfflinePackage): string {
    return megabytes.format(file.size / 1024 / 1024);
  }

  protected dateTime(utc: string): string {
    return formatDateTime(utc);
  }

  protected async download(): Promise<void> {
    await this.run('download', async () => {
      const response = await firstValueFrom(this.api.download());
      saveFile(response.body!, downloadName(response, 'EduCore-Offline.zip'));
    });
  }

  protected async upload(field: HTMLInputElement): Promise<void> {
    const file = field.files?.[0];
    field.value = '';
    this.done.set(null);
    this.error.set(null);
    if (!file) {
      return;
    }
    if (file.size > maxBytes) {
      this.error.set(
        `حجم الملف أكبر من المسموح، وهو ${megabytes.format(maxBytes / 1024 / 1024)} ميجابايت.`,
      );
      return;
    }
    if (
      this.file() &&
      !(await this.confirm.ask(
        'رفع هذا الإصدار مكان الملف الحالي؟ لا يحتفظ الموقع بالإصدار القديم.',
        'رفع الإصدار',
      ))
    ) {
      return;
    }
    await this.run('upload', async () => {
      this.changed.emit(await firstValueFrom(this.api.upload(file)));
      this.done.set('تم رفع الملف.');
    });
  }

  private async run(what: 'download' | 'upload', work: () => Promise<void>): Promise<void> {
    this.busy.set(what);
    this.done.set(null);
    this.error.set(null);
    try {
      await work();
    } catch (error) {
      this.error.set(failureText(error));
    } finally {
      this.busy.set(null);
    }
  }
}
