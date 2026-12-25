import { Component, DestroyRef, ElementRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { firstValueFrom } from 'rxjs';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { AttendanceApi } from '../../core/api/attendance.api';
import { GroupsApi } from '../../core/api/groups.api';
import { AuthService } from '../../core/auth.service';
import { Permission } from '../../core/permissions';
import { AttendanceStatus, Group, SessionSheet } from '../../core/api/models';
import { Clock, isIsoDate, weekdayOf } from '../../shared/clock';
import { ConfirmService } from '../../shared/confirm';
import { DateInput } from '../../shared/date-input';
import { failureText, readApiFailure } from '../../shared/errors';
import { attendanceNames, formatDate } from '../../shared/format';
import { HasUnsavedChanges } from '../../shared/unsaved-changes';
import { meetingDays, meetingDaysText, nearestMeeting, stepMeeting } from './scheduled-days';

type Marks = Record<number, AttendanceStatus | null>;

const statuses: AttendanceStatus[] = [1, 2, 3];
export const notesMaxLength = 500;

/** A group's attendance sheet for one day: who was present, absent or excused. */
@Component({
  selector: 'app-attendance-page',
  imports: [DateInput, RouterLink],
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

    <div class="date-nav">
      <button
        type="button"
        class="secondary date-step"
        [attr.aria-label]="stepLabel(-1)"
        [title]="stepLabel(-1)"
        (click)="step(-1)"
        [disabled]="!previous()"
      >
        <span aria-hidden="true">→</span><span class="date-step-text">السابق</span>
      </button>
      <div class="date-field">
        <label for="session-date" class="visually-hidden">التاريخ</label>
        <app-date-input
          inputId="session-date"
          [value]="validDate() ? date() : ''"
          [max]="today"
          (valueChange)="pick($event)"
        />
      </div>
      <button
        type="button"
        class="secondary date-step"
        [attr.aria-label]="stepLabel(1)"
        [title]="stepLabel(1)"
        (click)="step(1)"
        [disabled]="!next()"
      >
        <span class="date-step-text">التالي</span><span aria-hidden="true">←</span>
      </button>
    </div>

    @if (problem(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }

    @if (offSchedule(); as nearest) {
      <div class="status notice off-schedule" role="status">
        <p>
          هذا اليوم ليس من مواعيد المجموعة ({{ daysText() }}). يمكنك تسجيل حصة تعويضية فيه، أو
          الانتقال إلى أقرب موعد.
        </p>
        <button type="button" class="secondary" (click)="go(nearest)">
          الذهاب إلى <span dir="ltr">{{ formatDate(nearest) }}</span>
        </button>
      </div>
    }

    @if (sheet(); as s) {
      <section class="card attendance-sheet" aria-labelledby="sheet-title">
        <h2 id="sheet-title">
          <span dir="ltr">{{ formatDate(s.date) }}</span>
          <span class="badge">{{ s.exists ? 'مسجلة' : 'حصة جديدة' }}</span>
        </h2>

        @if (!canRecord()) {
          <p class="status">المجموعة مؤرشفة، ولا يمكن تسجيل حصص جديدة لها.</p>
        } @else if (s.students.length === 0) {
          <p class="status">لا يوجد طلاب في المجموعة في هذا اليوم.</p>
        } @else {
          <table class="data attendance">
            <thead>
              <tr>
                <th scope="col">الطالب</th>
                <th scope="col">الحضور</th>
              </tr>
            </thead>
            <tbody>
              @for (row of s.students; track row.studentId) {
                <tr [attr.data-student]="row.studentId">
                  <td>
                    <a [routerLink]="studentLink(row.studentId)">{{ row.studentName }}</a>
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
                            [disabled]="!canEdit() || saving()"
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
            [readOnly]="!canEdit() || saving()"
            (input)="notes.set($any($event.target).value)"
          ></textarea>

          <section class="attendance-bar" aria-label="ملخص الحضور وحفظه">
            @if (saveError(); as message) {
              <p class="status error" role="alert">{{ message }}</p>
            }
            @if (savedMessage(); as message) {
              <p class="status success" role="status">{{ message }}</p>
            }
            <p class="counts" aria-live="polite">
              حاضر {{ counts()[1] }} · غائب {{ counts()[2] }} · بعذر {{ counts()[3] }} ·
              @if (canEdit() && unmarked() > 0) {
                <button
                  type="button"
                  class="link"
                  title="الذهاب إلى أول طالب بدون تسجيل"
                  (click)="goToUnmarked()"
                >
                  بدون تسجيل {{ unmarked() }}
                </button>
              } @else {
                بدون تسجيل {{ unmarked() }}
              }
            </p>
            @if (canEdit()) {
              <div class="actions">
                <button
                  type="button"
                  class="secondary"
                  (click)="markRest(1)"
                  [disabled]="saving() || unmarked() === 0"
                >
                  الكل حاضر
                </button>
                <button
                  type="button"
                  class="secondary"
                  (click)="markRest(2)"
                  [disabled]="saving() || unmarked() === 0"
                >
                  الباقي غائب
                </button>
                <button type="button" class="save" (click)="save()" [disabled]="saving()">
                  {{ saving() ? 'جار الحفظ…' : 'حفظ الحضور' }}
                </button>
              </div>
            } @else {
              <p class="muted read-only-note">عرض فقط: تسجيل الحضور يحتاج صلاحية الحضور.</p>
            }
          </section>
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
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  /**
   * Taking attendance needs the attendance permission; everyone can read a session. A teacher
   * takes attendance for their own groups (the server refuses any other group).
   */
  private readonly auth = inject(AuthService);
  protected readonly canEdit = computed(
    () => this.auth.can(Permission.attendance) || this.auth.isTeacher(),
  );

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
  /** Students marked one by one since the sheet was loaded or saved; a card scan yields to these. */
  private readonly markedByHand = new Set<number>();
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

  /** The weekdays the group meets on. */
  private readonly days = computed(() => meetingDays(this.group()));
  protected readonly daysText = computed(() => meetingDaysText(this.days()));
  protected readonly previous = computed(() =>
    this.validDate() ? stepMeeting(this.date(), -1, this.days(), this.today) : null,
  );
  protected readonly next = computed(() =>
    this.validDate() ? stepMeeting(this.date(), 1, this.days(), this.today) : null,
  );

  /**
   * A new sheet on a day the group does not meet: the nearest meeting day to offer instead.
   * Recording stays possible (make-up sessions).
   */
  protected readonly offSchedule = computed(() => {
    const sheet = this.sheet();
    const days = this.days();
    if (!sheet || sheet.exists || days.size === 0 || days.has(weekdayOf(sheet.date))) {
      return null;
    }
    return nearestMeeting(sheet.date, days, this.today);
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
    this.markedByHand.add(studentId);
    this.savedMessage.set(null);
  }

  /** Gives every student still unmarked this status; the others keep theirs. */
  protected markRest(status: AttendanceStatus): void {
    this.marks.update(
      (marks) =>
        Object.fromEntries(
          Object.entries(marks).map(([id, current]) => [id, current ?? status]),
        ) as Marks,
    );
    this.savedMessage.set(null);
  }

  /** Brings the first student still unmarked into view, ready to be marked from the keyboard. */
  protected goToUnmarked(): void {
    const student = this.sheet()?.students.find((s) => this.marks()[s.studentId] === null);
    const row = this.host.nativeElement.querySelector<HTMLElement>(
      `tr[data-student="${student?.studentId}"]`,
    );
    row?.scrollIntoView?.({ block: 'center' });
    row?.querySelector('input')?.focus({ preventScroll: true });
  }

  protected step(direction: -1 | 1): void {
    const target = direction < 0 ? this.previous() : this.next();
    if (target) {
      this.go(target);
    }
  }

  protected stepLabel(direction: -1 | 1): string {
    const scheduled = this.days().size > 0;
    return direction < 0
      ? scheduled
        ? 'الموعد السابق للمجموعة'
        : 'اليوم السابق'
      : scheduled
        ? 'الموعد التالي للمجموعة'
        : 'اليوم التالي';
  }

  protected pick(value: string): void {
    if (isIsoDate(value) && value <= this.today) {
      this.go(value);
    }
  }

  protected async save(): Promise<void> {
    const sheet = this.sheet();
    if (!sheet || this.saving()) {
      return;
    }
    this.saving.set(true);
    await this.keepScans(sheet);
    const unmarked = this.unmarked();
    if (
      unmarked > 0 &&
      !(await this.confirm.ask(
        `يوجد ${unmarked} من الطلاب بدون تسجيل، ولن يحفظ لهم حضور. حفظ الكشف؟`,
        'حفظ',
      ))
    ) {
      this.saving.set(false);
      return;
    }

    const records = Object.entries(this.marks())
      .filter(([, status]) => status !== null)
      .map(([studentId, status]) => ({ studentId: Number(studentId), status: status! }));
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

  /**
   * Cards scanned at the door while this sheet was open are saved on the server only. Saving
   * replaces the whole sheet, so students not marked one by one here (unmarked, filled in with the
   * rest, or as last saved) take the status recorded meanwhile instead of losing it.
   */
  private async keepScans(sheet: SessionSheet): Promise<void> {
    if (sheet.date !== this.today) {
      return;
    }
    let latest: SessionSheet;
    try {
      latest = await firstValueFrom(this.api.sheet(this.groupId, sheet.date));
    } catch {
      return;
    }
    const recorded = latest.students.filter(
      (row) => row.status !== null && !this.markedByHand.has(row.studentId),
    );
    if (recorded.length) {
      this.marks.update((current) => ({
        ...current,
        ...Object.fromEntries(recorded.map((row) => [row.studentId, row.status])),
      }));
    }
  }

  /** A teacher sees the student's history in this group; staff open the student's page. */
  protected studentLink(studentId: number): (string | number)[] {
    return this.auth.isTeacher()
      ? ['/groups', this.groupId, 'students', studentId]
      : ['/students', studentId];
  }

  protected go(date: string): void {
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
    this.markedByHand.clear();
    this.marks.set(Object.fromEntries(sheet.students.map((s) => [s.studentId, s.status])));
    this.notes.set(sheet.notes ?? '');
    this.baseline.set(this.snapshot());
  }

  private snapshot(): string {
    return JSON.stringify([this.marks(), this.notes().trim()]);
  }
}
