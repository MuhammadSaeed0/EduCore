import { Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { AttendanceApi } from '../../core/api/attendance.api';
import { GroupsApi } from '../../core/api/groups.api';
import { AttendanceStatus, Group, SessionSheet } from '../../core/api/models';
import { Clock, addDays, isIsoDate } from '../../shared/clock';
import { ConfirmService } from '../../shared/confirm';
import { failureText, readApiFailure } from '../../shared/errors';
import { attendanceNames, formatDate } from '../../shared/format';
import { HasUnsavedChanges } from '../../shared/unsaved-changes';

type Marks = Record<number, AttendanceStatus | null>;

const statuses: AttendanceStatus[] = [1, 2, 3];
export const notesMaxLength = 500;

/** A group's attendance sheet for one day: who was present, absent or excused. */
@Component({
  selector: 'app-attendance-page',
  imports: [RouterLink],
  host: { '(window:beforeunload)': 'onBeforeUnload($event)' },
  template: `
    <p><a [routerLink]="['/groups', groupId]">العودة إلى المجموعة</a></p>

    <div class="page-header">
      <h1>
        حضور {{ group()?.name ?? sheet()?.groupName ?? '' }}
        @if (group() && !group()!.isActive) {
          <span class="badge">مؤرشفة</span>
        }
      </h1>
    </div>

    <div class="toolbar date-nav">
      <button type="button" class="secondary" (click)="shift(-1)" [disabled]="!validDate()">
        اليوم السابق
      </button>
      <label for="session-date">التاريخ</label>
      <input
        id="session-date"
        type="date"
        [value]="validDate() ? date() : ''"
        [max]="today"
        (change)="pick($event)"
      />
      <button
        type="button"
        class="secondary"
        (click)="shift(1)"
        [disabled]="!validDate() || date() >= today"
      >
        اليوم التالي
      </button>
    </div>

    @if (problem(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }

    @if (sheet(); as s) {
      <section class="card" aria-labelledby="sheet-title">
        <h2 id="sheet-title">
          <span dir="ltr">{{ formatDate(s.date) }}</span>
          <span class="badge">{{ s.exists ? 'مسجلة' : 'حصة جديدة' }}</span>
        </h2>

        @if (!canRecord()) {
          <p class="status">المجموعة مؤرشفة، ولا يمكن تسجيل حصص جديدة لها.</p>
        } @else if (s.students.length === 0) {
          <p class="status">لا يوجد طلاب في المجموعة في هذا اليوم.</p>
        } @else {
          <p class="counts" aria-live="polite">
            حاضر {{ counts()[1] }} · غائب {{ counts()[2] }} · بعذر {{ counts()[3] }} · بدون تسجيل
            {{ unmarked() }}
          </p>
          <div class="actions">
            <button
              type="button"
              class="secondary"
              (click)="markRestPresent()"
              [disabled]="unmarked() === 0"
            >
              الكل حاضر
            </button>
          </div>

          <table class="data attendance">
            <thead>
              <tr>
                <th scope="col">الطالب</th>
                <th scope="col">الحضور</th>
              </tr>
            </thead>
            <tbody>
              @for (row of s.students; track row.studentId) {
                <tr>
                  <td>
                    <a [routerLink]="['/students', row.studentId]">{{ row.studentName }}</a>
                  </td>
                  <td>
                    <div class="choices" role="radiogroup" [attr.aria-label]="row.studentName">
                      @for (status of statuses; track status) {
                        <label
                          class="choice"
                          [attr.data-status]="status"
                          [class.selected]="marks()[row.studentId] === status"
                        >
                          <input
                            type="radio"
                            [name]="'status-' + row.studentId"
                            [value]="status"
                            [checked]="marks()[row.studentId] === status"
                            (change)="mark(row.studentId, status)"
                          />
                          {{ names[status] }}
                        </label>
                      }
                    </div>
                  </td>
                </tr>
              }
            </tbody>
          </table>

          <label for="session-notes">ملاحظات الحصة</label>
          <textarea
            id="session-notes"
            rows="2"
            [maxLength]="notesMaxLength"
            [value]="notes()"
            (input)="notes.set($any($event.target).value)"
          ></textarea>

          @if (saveError(); as message) {
            <p class="status error" role="alert">{{ message }}</p>
          }
          @if (savedMessage(); as message) {
            <p class="status success" role="status">{{ message }}</p>
          }
          <div class="actions">
            <button type="button" (click)="save()" [disabled]="saving()">
              {{ saving() ? 'جار الحفظ…' : 'حفظ الحضور' }}
            </button>
          </div>
        }
      </section>
    }
  `,
})
export class AttendancePage implements OnInit, HasUnsavedChanges {
  private readonly api = inject(AttendanceApi);
  private readonly groupsApi = inject(GroupsApi);
  private readonly confirm = inject(ConfirmService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly groupId = Number(this.route.snapshot.paramMap.get('id'));
  protected readonly today = inject(Clock).today();
  protected readonly statuses = statuses;
  protected readonly names = attendanceNames;
  protected readonly notesMaxLength = notesMaxLength;
  protected readonly formatDate = formatDate;

  protected readonly group = signal<Group | null>(null);
  protected readonly date = signal('');
  protected readonly validDate = signal(false);
  protected readonly problem = signal<string | null>(null);
  protected readonly sheet = signal<SessionSheet | null>(null);
  protected readonly marks = signal<Marks>({});
  protected readonly notes = signal('');
  protected readonly saving = signal(false);
  protected readonly saveError = signal<string | null>(null);
  protected readonly savedMessage = signal<string | null>(null);
  /** The sheet as last loaded or saved, to tell whether there are unsaved edits. */
  private readonly baseline = signal('');

  /** Existing sheets can always be corrected; new ones need an active group. */
  protected readonly canRecord = computed(() => {
    const sheet = this.sheet();
    return sheet !== null && (sheet.exists || this.group()?.isActive === true);
  });

  protected readonly counts = computed(() => {
    const counts: Record<AttendanceStatus, number> = { 1: 0, 2: 0, 3: 0 };
    for (const status of Object.values(this.marks())) {
      if (status !== null) {
        counts[status]++;
      }
    }
    return counts;
  });

  protected readonly unmarked = computed(
    () => Object.values(this.marks()).filter((status) => status === null).length,
  );

  private loadSubscription: { unsubscribe(): void } | null = null;

  ngOnInit(): void {
    this.groupsApi.get(this.groupId).subscribe({
      next: (group) => this.group.set(group),
      error: (error: unknown) => this.problem.set(readApiFailure(error).general),
    });
    this.route.paramMap
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((params) => this.open(params.get('date') ?? ''));
  }

  hasUnsavedChanges(): boolean {
    return this.sheet() !== null && this.canRecord() && this.snapshot() !== this.baseline();
  }

  protected onBeforeUnload(event: BeforeUnloadEvent): void {
    if (this.hasUnsavedChanges()) {
      event.preventDefault();
    }
  }

  protected mark(studentId: number, status: AttendanceStatus): void {
    this.marks.update((marks) => ({ ...marks, [studentId]: status }));
    this.savedMessage.set(null);
  }

  protected markRestPresent(): void {
    this.marks.update(
      (marks) =>
        Object.fromEntries(Object.entries(marks).map(([id, status]) => [id, status ?? 1])) as Marks,
    );
    this.savedMessage.set(null);
  }

  protected shift(days: number): void {
    this.go(addDays(this.date(), days));
  }

  protected pick(event: Event): void {
    const value = (event.target as HTMLInputElement).value;
    if (isIsoDate(value) && value <= this.today) {
      this.go(value);
    } else {
      (event.target as HTMLInputElement).value = this.validDate() ? this.date() : '';
    }
  }

  protected async save(): Promise<void> {
    const sheet = this.sheet();
    if (!sheet || this.saving()) {
      return;
    }
    const unmarked = this.unmarked();
    if (
      unmarked > 0 &&
      !(await this.confirm.ask(
        `يوجد ${unmarked} من الطلاب بدون تسجيل، ولن يحفظ لهم حضور. حفظ الكشف؟`,
        'حفظ',
      ))
    ) {
      return;
    }

    const records = Object.entries(this.marks())
      .filter(([, status]) => status !== null)
      .map(([studentId, status]) => ({ studentId: Number(studentId), status: status! }));
    this.saving.set(true);
    this.saveError.set(null);
    this.savedMessage.set(null);
    this.api
      .save(this.groupId, sheet.date, { notes: this.notes().trim() || null, records })
      .subscribe({
        next: (saved) => {
          this.saving.set(false);
          this.apply(saved);
          this.savedMessage.set('تم حفظ الحضور.');
        },
        error: (error: unknown) => {
          this.saving.set(false);
          this.saveError.set(failureText(error));
        },
      });
  }

  private go(date: string): void {
    void this.router.navigate(['/groups', this.groupId, 'attendance', date]);
  }

  private open(date: string): void {
    this.loadSubscription?.unsubscribe();
    this.date.set(date);
    this.sheet.set(null);
    this.saveError.set(null);
    this.savedMessage.set(null);

    if (!isIsoDate(date)) {
      this.validDate.set(false);
      this.problem.set('التاريخ غير صحيح.');
      return;
    }
    this.validDate.set(true);
    if (date > this.today) {
      this.problem.set('لا يمكن تسجيل حضور ليوم لم يأت بعد.');
      return;
    }

    this.problem.set(null);
    this.loadSubscription = this.api.sheet(this.groupId, date).subscribe({
      next: (sheet) => this.apply(sheet),
      error: (error: unknown) => this.problem.set(failureText(error)),
    });
  }

  private apply(sheet: SessionSheet): void {
    this.sheet.set(sheet);
    this.marks.set(Object.fromEntries(sheet.students.map((s) => [s.studentId, s.status])));
    this.notes.set(sheet.notes ?? '');
    this.baseline.set(this.snapshot());
  }

  private snapshot(): string {
    return JSON.stringify([this.marks(), this.notes().trim()]);
  }
}
