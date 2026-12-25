import { Component, computed, inject, input, output, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import {
  OfflineCode,
  OfflineCodeList,
  OfflineCopyApi,
  OfflineImportResult,
  OfflineLogLine,
} from '../../core/api/offline-copy.api';
import { formatDeviceId, normalizeDeviceId } from '../../core/offline-licence';
import { CardLabelsDirective } from '../../shared/card-labels';
import { Clock, addDays } from '../../shared/clock';
import { CopyButton } from '../../shared/copy-button';
import { failureText } from '../../shared/errors';
import { countOf, formatDate, formatDateTime } from '../../shared/format';

/** Rows shown at first, and added by each "show more". */
const pageSize = 50;
/** Days before its end that a code is marked as ending soon. */
const soonDays = 14;
/** Lines of an old log sent at once. */
const importChunk = 1000;

/** The codes made so far, newest first, with the log of the seller's local tools taken in on request. */
@Component({
  selector: 'app-offline-codes',
  imports: [CardLabelsDirective, CopyButton],
  template: `
    <section class="card" aria-labelledby="codes-title">
      <h2 id="codes-title">
        الأكواد
        @if (list(); as l) {
          <span class="badge total">{{ l.total }}</span>
        }
      </h2>
      @if (list(); as l) {
        @if (l.codes.length > 0) {
          <label class="search">
            <span class="visually-hidden">بحث في الأكواد</span>
            <input
              type="search"
              placeholder="ابحث باسم العميل أو رقم الجهاز أو الملاحظة"
              [value]="search()"
              (input)="find($any($event.target).value)"
            />
          </label>
        }
        <table appCardLabels class="data codes">
          <thead>
            <tr>
              <th scope="col">تاريخ العمل</th>
              <th scope="col">العميل</th>
              <th scope="col">الجهاز</th>
              <th scope="col">المدة</th>
              <th scope="col">ملاحظة</th>
              <th scope="col"><span class="visually-hidden">إجراءات</span></th>
            </tr>
          </thead>
          <tbody>
            @for (c of shown(); track c.id) {
              <tr [attr.data-code]="c.id">
                <td>
                  <bdi>{{ dateTime(c.createdAtUtc) }}</bdi>
                </td>
                <td>{{ c.name }}</td>
                <td>
                  @if (c.device) {
                    <bdi class="mono" dir="ltr">{{ deviceText(c.device) }}</bdi>
                  } @else {
                    أي جهاز
                  }
                </td>
                <td>
                  <span>
                    {{ c.expiresOn ? 'حتى ' + date(c.expiresOn) : 'بلا نهاية' }}
                    @if (state(c); as s) {
                      <span class="pill" [class.warning]="s === 'soon'">{{
                        s === 'ended' ? 'انتهى' : 'ينتهي قريبًا'
                      }}</span>
                    }
                  </span>
                </td>
                <td>{{ c.note }}</td>
                <td class="row-actions">
                  <app-copy-button [text]="c.code" label="نسخ الكود" />
                </td>
              </tr>
            } @empty {
              <tr>
                <td colspan="6">
                  {{ l.codes.length > 0 ? 'لا توجد أكواد بهذا البحث.' : 'لم تُعمل أي أكواد بعد.' }}
                </td>
              </tr>
            }
          </tbody>
        </table>
        @if (found().length > shown().length) {
          <div class="actions">
            <button type="button" class="secondary more" (click)="more()">عرض المزيد</button>
          </div>
        } @else if (l.total > l.codes.length) {
          <p class="muted">تظهر هنا أحدث الأكواد فقط، وعددها {{ l.codes.length }}.</p>
        }
      }

      <details>
        <summary>استيراد الأكواد التي عُملت على الجهاز</summary>
        <p class="muted">
          الأكواد التي عملتها من نافذة <bdi dir="ltr">Activation-Codes.cmd</bdi> مسجلة في ملف
          <bdi dir="ltr">issued.jsonl</bdi> بجانب ملف المفتاح. ارفعه لتظهر هنا مع باقي الأكواد.
          ورفعه أكثر من مرة لا يكرر شيئًا.
        </p>
        <div class="file-picker">
          <input
            id="codes-log"
            class="visually-hidden"
            type="file"
            accept=".jsonl"
            [disabled]="busy()"
            (change)="importLog($any($event.target))"
          />
          <label for="codes-log" class="button secondary">
            {{ busy() ? 'جاري الاستيراد…' : 'اختيار ملف السجل' }}
          </label>
        </div>
        @if (imported(); as message) {
          <p class="status success" role="status">{{ message }}</p>
        }
        @if (error(); as message) {
          <p class="status error" role="alert">{{ message }}</p>
        }
      </details>
    </section>
  `,
  styles: `
    .pill {
      margin-inline-start: 0.35rem;
    }

    .search input {
      width: 100%;
      max-width: 28rem;
    }

    .mono {
      font-family: ui-monospace, 'Cascadia Mono', Consolas, monospace;
      white-space: nowrap;
    }

    summary {
      cursor: pointer;
    }

    details > * + * {
      margin-block-start: 0.75rem;
    }
  `,
})
export class OfflineCodesComponent {
  private readonly api = inject(OfflineCopyApi);
  private readonly clock = inject(Clock);

  /** Null until the list is read. */
  readonly list = input.required<OfflineCodeList | null>();
  /** Codes were taken in: the list is to be read again. */
  readonly importedCodes = output<void>();

  protected readonly search = signal('');
  private readonly limit = signal(pageSize);
  protected readonly busy = signal(false);
  protected readonly imported = signal<string | null>(null);
  protected readonly error = signal<string | null>(null);

  protected readonly found = computed(() => {
    const codes = this.list()?.codes ?? [];
    const query = this.search().trim().toLowerCase();
    const device = normalizeDeviceId(query);
    return query
      ? codes.filter(
          (c) =>
            c.name.toLowerCase().includes(query) ||
            c.note?.toLowerCase().includes(query) ||
            (device !== '' && c.device?.includes(device)),
        )
      : codes;
  });
  protected readonly shown = computed(() => this.found().slice(0, this.limit()));

  protected find(text: string): void {
    this.search.set(text);
    this.limit.set(pageSize);
  }

  protected more(): void {
    this.limit.update((n) => n + pageSize);
  }

  protected state(code: OfflineCode): 'ended' | 'soon' | null {
    const today = this.clock.today();
    if (!code.expiresOn || code.expiresOn > addDays(today, soonDays)) {
      return null;
    }
    return code.expiresOn < today ? 'ended' : 'soon';
  }

  protected date(value: string): string {
    return formatDate(value);
  }

  protected dateTime(utc: string): string {
    return formatDateTime(utc);
  }

  protected deviceText(id: string): string {
    return formatDeviceId(id);
  }

  protected async importLog(field: HTMLInputElement): Promise<void> {
    const file = field.files?.[0];
    field.value = '';
    if (!file) {
      return;
    }
    this.busy.set(true);
    this.error.set(null);
    this.imported.set(null);
    try {
      const { lines, unreadable } = readLog(await file.text());
      const total: OfflineImportResult = { added: 0, known: 0, refused: unreadable };
      for (let i = 0; i < lines.length; i += importChunk) {
        const part = await firstValueFrom(this.api.importCodes(lines.slice(i, i + importChunk)));
        total.added += part.added;
        total.known += part.known;
        total.refused += part.refused;
      }
      this.imported.set(importSummary(total));
      if (total.added > 0) {
        this.importedCodes.emit();
      }
    } catch (error) {
      this.error.set(failureText(error));
    } finally {
      this.busy.set(false);
    }
  }
}

/** One JSON object to a line, as the local tools write them; a damaged line is only counted. */
function readLog(text: string): { lines: OfflineLogLine[]; unreadable: number } {
  const lines: OfflineLogLine[] = [];
  let unreadable = 0;
  for (const line of text.split(/\r?\n/).filter((l) => l.trim())) {
    try {
      const entry = JSON.parse(line) as Record<string, unknown>;
      const field = (name: string) =>
        typeof entry[name] === 'string' ? (entry[name] as string) : null;
      const at = field('at');
      lines.push({
        code: field('code'),
        note: field('note'),
        at: at && !Number.isNaN(Date.parse(at)) ? new Date(at).toISOString() : null,
      });
    } catch {
      unreadable++;
    }
  }
  return { lines, unreadable };
}

function importSummary({ added, known, refused }: OfflineImportResult): string {
  if (added + known + refused === 0) {
    return 'الملف فارغ.';
  }
  return [
    added > 0 ? `أُضيف: ${countOf(added, 'codes')}.` : 'لا توجد أكواد جديدة في الملف.',
    known > 0 ? `موجود من قبل: ${countOf(known, 'codes')}.` : '',
    refused > 0 ? `لم يُقبل لأنه ليس كودًا بمفتاحك: ${countOf(refused, 'codes')}.` : '',
  ]
    .filter(Boolean)
    .join(' ');
}
