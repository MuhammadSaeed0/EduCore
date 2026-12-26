import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { downloadName, saveFile } from '../../core/api/backups.api';
import {
  ImportRow,
  StudentImportApi,
  StudentImportPreview,
  maxImportBytes,
} from '../../core/api/student-import.api';
import { errorMessage, failureText } from '../../shared/errors';
import { countOf } from '../../shared/format';

type Filter = 'all' | 'ready' | 'errors' | 'duplicates';

const fieldNames: Record<string, string> = {
  fullName: 'الاسم',
  grade: 'الصف',
  phone: 'موبايل الطالب',
  guardianName: 'اسم ولي الأمر',
  guardianPhone: 'موبايل ولي الأمر',
  notes: 'الملاحظات',
};

/** What is wrong with a row, one line per problem. */
export function rowProblems(row: ImportRow): string[] {
  const lines: string[] = [];
  for (const [field, codes] of Object.entries(row.errors)) {
    const name = fieldNames[field] ?? field;
    for (const code of codes) {
      switch (code) {
        case 'required':
          lines.push(`${name} مطلوب`);
          break;
        case 'too_long':
          lines.push(`${name} أطول من المسموح`);
          break;
        case 'invalid_phone':
          lines.push(`${name} غير صحيح`);
          break;
        case 'not_found':
          lines.push(`الصف «${row.grade}» مش موجود في السنتر`);
          break;
        case 'archived':
          lines.push(`الصف «${row.grade}» مؤرشف`);
          break;
        default:
          lines.push(`${name}: ${errorMessage(code)}`);
      }
    }
  }
  return lines;
}

const isReady = (row: ImportRow): boolean => !hasErrors(row) && row.duplicate === null;
const hasErrors = (row: ImportRow): boolean => Object.keys(row.errors).length > 0;

/** A failure of the whole file, worded for the manager. */
function fileFailure(error: unknown): string {
  const body = (error as HttpErrorResponse | null)?.error as {
    errors?: Record<string, string[]>;
  } | null;
  const errors = error instanceof HttpErrorResponse ? (body?.errors ?? {}) : {};
  const missing = ['fullName', 'grade']
    .filter((f) => errors[f]?.includes('missing_column'))
    .map((f) => `«${fieldNames[f]}»`);
  if (missing.length) {
    return `الملف ناقصه عمود ${missing.join(' و')}. استخدم النموذج، وخلّي أول سطر فيه أسماء الأعمدة.`;
  }
  const file = errors['file'] ?? [];
  const rows = errors['rows'] ?? [];
  if (file.includes('too_large')) {
    return 'الملف أكبر من 1 ميجا. قسّمه على أكثر من ملف.';
  }
  if (file.includes('empty')) {
    return 'الملف مفيهوش طلاب. اكتب طالب في كل سطر تحت أسماء الأعمدة.';
  }
  if (file.includes('changed') || rows.includes('not_found')) {
    return 'الملف اتغير بعد المراجعة. اختاره تاني وراجعه قبل الاستيراد.';
  }
  if (rows.includes('too_many')) {
    return 'الملف فيه أكثر من 2,000 طالب. قسّمه على أكثر من ملف.';
  }
  if (rows.includes('has_errors')) {
    return 'فيه سطر مختار فيه أخطاء. راجع الملف تاني.';
  }
  if (rows.includes('required')) {
    return 'اختار طالب واحد على الأقل.';
  }
  return failureText(error);
}

/**
 * Adding many students from a CSV file saved from Excel: the template, a preview where every row
 * is checked on the server as one student is, then the import of the rows the manager ticks.
 */
@Component({
  selector: 'app-student-import-page',
  imports: [RouterLink],
  template: `
    <div class="page-header">
      <div>
        <h1>استيراد الطلاب من ملف</h1>
        <p class="subtitle">من ملف Excel محفوظ CSV، لحد 2,000 طالب في المرة</p>
      </div>
      <div class="actions">
        <a class="button secondary" routerLink="/students">الطلاب</a>
      </div>
    </div>

    <section class="card import-start" aria-labelledby="import-steps-title">
      <h2 id="import-steps-title">الخطوات</h2>
      <ol class="import-howto">
        <li>
          نزّل النموذج واكتب فيه طالب في كل سطر. الاسم والصف مطلوبين، والصف يتكتب زي ما هو في
          الإعدادات.
          <button type="button" class="secondary" (click)="downloadTemplate()">
            تحميل النموذج
          </button>
        </li>
        <li>
          من Excel اختار «حفظ باسم» ثم نوع الملف «<bdi class="nowrap" dir="ltr">CSV UTF-8</bdi>».
        </li>
        <li>
          اختار الملف وراجع السطور قبل الاستيراد.
          <span class="file-picker">
            <input
              id="import-file"
              class="visually-hidden"
              type="file"
              accept=".csv,text/csv"
              [disabled]="busy()"
              (change)="choose($any($event.target))"
            />
            <label for="import-file" class="button" [class.secondary]="preview() !== null">
              {{ file() ? 'اختيار ملف آخر' : 'اختيار الملف' }}
            </label>
            @if (file(); as f) {
              <span class="muted" dir="auto">{{ f.name }}</span>
            }
          </span>
        </li>
      </ol>
      @if (reading()) {
        <p class="status" role="status">جاري قراءة الملف…</p>
      }
      @if (error(); as message) {
        <p class="status error" role="alert">{{ message }}</p>
      }
      @if (done(); as count) {
        <p class="status success" role="status">
          تم استيراد {{ count }}.
          <a routerLink="/students">افتح قائمة الطلاب</a>
        </p>
      }
    </section>

    @if (preview(); as p) {
      <section class="card list-card" aria-labelledby="import-rows-title">
        <div class="card-head">
          <h2 id="import-rows-title">مراجعة السطور</h2>
          <p class="muted">{{ summary() }}</p>
        </div>

        @if (p.unknownGrades.length) {
          <div class="status warning" role="alert">
            <h2>صفوف دراسية مش موجودة في السنتر</h2>
            <p>
              {{ p.unknownGrades.join('، ') }}. أضفها من
              <a routerLink="/settings" [queryParams]="{ tab: 'catalog' }">الإعدادات</a> أو صحّح
              اسمها في الملف، وبعدين راجع الملف تاني.
            </p>
            <button type="button" class="secondary" [disabled]="busy()" (click)="recheck()">
              راجع الملف تاني
            </button>
          </div>
        }

        @if (overRoom(); as room) {
          <p class="status error" role="alert">
            خطة السنتر تسمح بإضافة {{ room }} بس، والمختار
            {{ countOf(selectedCount(), 'students') }}. قلّل الاختيار قبل الاستيراد.
          </p>
        }

        <div class="chips" role="group" aria-label="عرض السطور">
          @for (f of filters; track f.key) {
            <button
              type="button"
              class="chip"
              [attr.aria-pressed]="filter() === f.key"
              (click)="filter.set(f.key)"
            >
              {{ f.label }} ({{ counts()[f.key] }})
            </button>
          }
        </div>

        <table class="data cards-on-phone compact import-table">
          <thead>
            <tr>
              <th scope="col" class="import-pick">
                <label class="tick">
                  <input
                    type="checkbox"
                    aria-label="تحديد كل السطور المعروضة اللي ينفع تتستورد"
                    [checked]="allShownPicked()"
                    [disabled]="shownPickable().length === 0"
                    (change)="pickShown($any($event.target).checked)"
                  />
                </label>
              </th>
              <th scope="col">السطر</th>
              <th scope="col">الطالب</th>
              <th scope="col">موبايل الطالب</th>
              <th scope="col">ولي الأمر</th>
              <th scope="col">الحالة</th>
            </tr>
          </thead>
          <tbody>
            @for (row of shown(); track row.row) {
              <tr [class.import-bad]="hasErrors(row)">
                <td class="import-pick">
                  <label class="tick">
                    <input
                      type="checkbox"
                      [attr.aria-label]="'استيراد ' + (row.fullName || 'سطر ' + row.row)"
                      [checked]="picked().has(row.row)"
                      [disabled]="hasErrors(row)"
                      (change)="pick(row.row, $any($event.target).checked)"
                    />
                  </label>
                </td>
                <td class="phone-meta" data-label="السطر">{{ row.row }}</td>
                <td class="phone-head" data-label="الطالب">
                  <span class="strong">{{ row.fullName || '—' }}</span>
                  <small class="sub">{{ row.grade || 'بدون صف' }}</small>
                </td>
                <td
                  class="phone-meta"
                  [class.phone-hide]="!row.phone"
                  data-label="موبايل الطالب"
                  dir="ltr"
                >
                  {{ row.phone || '—' }}
                </td>
                <td
                  class="phone-meta"
                  [class.phone-hide]="!row.guardianName && !row.guardianPhone"
                  data-label="ولي الأمر"
                >
                  {{ row.guardianName || '—' }}
                  @if (row.guardianPhone) {
                    <small class="sub" dir="ltr">{{ row.guardianPhone }}</small>
                  }
                </td>
                <td class="import-state" data-label="الحالة">
                  @if (hasErrors(row)) {
                    <ul class="import-problems">
                      @for (line of problems(row); track $index) {
                        <li>{{ line }}</li>
                      }
                    </ul>
                  } @else if (row.duplicate; as d) {
                    <span class="pill warning">مكرر؟</span>
                    {{ d.samePhone ? 'نفس موبايل' : 'نفس اسم' }}
                    @if (d.studentId !== null) {
                      <a [routerLink]="['/students', d.studentId]">{{ d.fullName }}</a>
                      {{ d.isActive ? '' : '(مؤرشف)' }}
                    } @else {
                      سطر {{ d.row }}
                    }
                  } @else {
                    <span class="pill positive">جاهز</span>
                  }
                </td>
              </tr>
            } @empty {
              <tr class="empty">
                <td colspan="6">مفيش سطور هنا.</td>
              </tr>
            }
          </tbody>
        </table>

        <div class="list-footer import-footer">
          <span class="muted">{{ selectedLine() }}</span>
          <div class="actions">
            <button type="button" class="secondary" [disabled]="busy()" (click)="reset()">
              إلغاء
            </button>
            <button
              type="button"
              [disabled]="busy() || selectedCount() === 0 || overRoom() !== null"
              (click)="importChosen()"
            >
              {{ saving() ? 'جاري الاستيراد…' : importLabel() }}
            </button>
          </div>
        </div>
      </section>
    }
  `,
})
export class StudentImportPage {
  private readonly api = inject(StudentImportApi);

  protected readonly countOf = countOf;
  protected readonly hasErrors = hasErrors;
  protected readonly problems = rowProblems;
  protected readonly filters: { key: Filter; label: string }[] = [
    { key: 'all', label: 'الكل' },
    { key: 'ready', label: 'جاهزة' },
    { key: 'errors', label: 'فيها أخطاء' },
    { key: 'duplicates', label: 'مكررة' },
  ];

  protected readonly file = signal<File | null>(null);
  protected readonly preview = signal<StudentImportPreview | null>(null);
  protected readonly picked = signal<ReadonlySet<number>>(new Set());
  protected readonly filter = signal<Filter>('all');
  protected readonly reading = signal(false);
  protected readonly saving = signal(false);
  protected readonly busy = computed(() => this.reading() || this.saving());
  protected readonly error = signal<string | null>(null);
  /** "3 طلاب" after an import, until the next file. */
  protected readonly done = signal<string | null>(null);

  private readonly rows = computed(() => this.preview()?.rows ?? []);

  protected readonly counts = computed(() => {
    const rows = this.rows();
    return {
      all: rows.length,
      ready: rows.filter(isReady).length,
      errors: rows.filter(hasErrors).length,
      duplicates: rows.filter((r) => !hasErrors(r) && r.duplicate !== null).length,
    } satisfies Record<Filter, number>;
  });

  protected readonly shown = computed(() => {
    const rows = this.rows();
    switch (this.filter()) {
      case 'ready':
        return rows.filter(isReady);
      case 'errors':
        return rows.filter(hasErrors);
      case 'duplicates':
        return rows.filter((r) => !hasErrors(r) && r.duplicate !== null);
      default:
        return rows;
    }
  });

  protected readonly shownPickable = computed(() => this.shown().filter((r) => !hasErrors(r)));
  protected readonly allShownPicked = computed(() => {
    const pickable = this.shownPickable();
    const picked = this.picked();
    return pickable.length > 0 && pickable.every((r) => picked.has(r.row));
  });
  protected readonly selectedCount = computed(() => this.picked().size);

  /** The limit's room when the choice passes it; null when it fits. */
  protected readonly overRoom = computed(() => {
    const room = this.preview()?.room;
    return room !== null && room !== undefined && this.selectedCount() > room
      ? countOf(room, 'ofStudents')
      : null;
  });

  protected readonly summary = computed(() => {
    const c = this.counts();
    const parts = [`${c.ready} جاهز`];
    if (c.duplicates) {
      parts.push(`${c.duplicates} ممكن يكون مكرر`);
    }
    if (c.errors) {
      parts.push(`${c.errors} فيه أخطاء`);
    }
    return `${countOf(c.all, 'students')} في الملف: ${parts.join('، ')}.`;
  });

  protected readonly selectedLine = computed(() =>
    this.selectedCount() === 0
      ? 'مفيش طلاب مختارين'
      : `المختار: ${countOf(this.selectedCount(), 'students')}`,
  );

  protected readonly importLabel = computed(() =>
    this.selectedCount() === 0
      ? 'استيراد'
      : `استيراد ${countOf(this.selectedCount(), 'ofStudents')}`,
  );

  protected downloadTemplate(): void {
    this.error.set(null);
    this.api.template().subscribe({
      next: (response) => saveFile(response.body!, downloadName(response, 'students-template.csv')),
      error: (error: unknown) => this.error.set(failureText(error)),
    });
  }

  protected choose(input: HTMLInputElement): void {
    const file = input.files?.[0] ?? null;
    // The same file may be chosen again after it was edited.
    input.value = '';
    if (!file) {
      return;
    }
    this.done.set(null);
    this.preview.set(null);
    this.file.set(file);
    if (/\.xlsx?$/i.test(file.name)) {
      this.error.set(
        'الملف لازم يكون CSV: من Excel اختار «حفظ باسم» ثم «CSV UTF-8»، وارفع الملف الجديد.',
      );
      return;
    }
    if (file.size > maxImportBytes) {
      this.error.set('الملف أكبر من 1 ميجا. قسّمه على أكثر من ملف.');
      return;
    }
    this.read(file);
  }

  /** Reads the same file again, after grades were added or the file was fixed. */
  protected recheck(): void {
    const file = this.file();
    if (file) {
      this.read(file);
    }
  }

  protected pick(row: number, on: boolean): void {
    this.picked.update((picked) => {
      const next = new Set(picked);
      if (on) {
        next.add(row);
      } else {
        next.delete(row);
      }
      return next;
    });
  }

  protected pickShown(on: boolean): void {
    const rows = this.shownPickable().map((r) => r.row);
    this.picked.update((picked) => {
      const next = new Set(picked);
      for (const row of rows) {
        if (on) {
          next.add(row);
        } else {
          next.delete(row);
        }
      }
      return next;
    });
  }

  protected reset(): void {
    this.file.set(null);
    this.preview.set(null);
    this.picked.set(new Set());
    this.error.set(null);
  }

  protected importChosen(): void {
    const file = this.file();
    const preview = this.preview();
    if (!file || !preview || this.selectedCount() === 0) {
      return;
    }
    const rows = preview.rows.filter((r) => this.picked().has(r.row)).map((r) => r.row);
    this.saving.set(true);
    this.error.set(null);
    this.api.import(file, preview.token, rows).subscribe({
      next: (result) => {
        this.saving.set(false);
        this.reset();
        this.done.set(countOf(result.imported, 'ofStudents'));
      },
      error: (error: unknown) => {
        this.saving.set(false);
        this.error.set(fileFailure(error));
      },
    });
  }

  private read(file: File): void {
    this.reading.set(true);
    this.error.set(null);
    this.api.preview(file).subscribe({
      next: (preview) => {
        this.reading.set(false);
        this.preview.set(preview);
        this.filter.set('all');
        // Ready rows start ticked; a possible repeat is left for the manager to tick.
        this.picked.set(new Set(preview.rows.filter(isReady).map((r) => r.row)));
      },
      error: (error: unknown) => {
        this.reading.set(false);
        this.preview.set(null);
        this.error.set(fileFailure(error));
      },
    });
  }
}
