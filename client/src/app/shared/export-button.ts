import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { Component, inject, input, signal } from '@angular/core';
import { downloadName, saveFile } from '../core/api/backups.api';
import { failureText } from './errors';

/** Filter values as the list sends them; empty ones are left out of the request. */
export type ExportParams = Record<string, string | number | boolean | null | undefined>;

/** The most rows one export holds; the server refuses a larger list. */
export const maxExportRows = 50_000;

export const tooManyRowsText =
  'القائمة فيها أكثر من 50,000 صف، وده أكبر من المسموح في ملف واحد. ضيّق القائمة بالفلاتر ثم صدّرها مرة أخرى.';

function toParams(values: ExportParams): HttpParams {
  let result = new HttpParams();
  for (const [key, value] of Object.entries(values)) {
    if (value !== null && value !== undefined && value !== '') {
      result = result.set(key, String(value));
    }
  }
  return result;
}

/**
 * Downloads the list on the page as a CSV file Excel opens, with the filters it shows now. The
 * server applies the same filters and centre as the list, writes every matching row and records
 * the export in the audit trail.
 */
@Component({
  selector: 'app-export-button',
  host: { class: 'export-button' },
  template: `
    <button type="button" class="secondary" (click)="download()" [disabled]="busy()">
      {{ busy() ? 'جاري التصدير…' : 'تصدير Excel' }}
    </button>
    @if (error(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }
  `,
})
export class ExportButtonComponent {
  private readonly http = inject(HttpClient);

  /** The export endpoint, e.g. "/api/payments/export". */
  readonly url = input.required<string>();
  readonly params = input<ExportParams>({});
  /** The file name when the server gives none. */
  readonly fileName = input('export.csv');

  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  protected download(): void {
    this.busy.set(true);
    this.error.set(null);
    this.http
      .post(this.url(), null, {
        params: toParams(this.params()),
        observe: 'response',
        responseType: 'blob',
      })
      .subscribe({
        next: (response) => {
          saveFile(response.body!, downloadName(response, this.fileName()));
          this.busy.set(false);
        },
        error: (error: unknown) => void this.fail(error),
      });
  }

  /** A failed download's body is a Blob: read it as the JSON problem it is before wording it. */
  private async fail(error: unknown): Promise<void> {
    let failure = error;
    if (error instanceof HttpErrorResponse && error.error instanceof Blob) {
      let body: unknown = null;
      try {
        body = JSON.parse(await error.error.text());
      } catch {
        body = null;
      }
      failure = new HttpErrorResponse({
        error: body,
        status: error.status,
        statusText: error.statusText,
        url: error.url ?? undefined,
      });
    }

    const rows = (failure as HttpErrorResponse | null)?.error?.errors?.rows as string[] | undefined;
    this.error.set(rows?.includes('too_many') ? tooManyRowsText : failureText(failure));
    this.busy.set(false);
  }
}
