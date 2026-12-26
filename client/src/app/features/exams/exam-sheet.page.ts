import { CardLabelsDirective } from '../../shared/card-labels';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import {
  ExamResultInput,
  ExamSheet,
  ExamsApi,
  examTitleMaxLength,
  formatScore,
  parseScore,
} from '../../core/api/exams.api';
import { AuthService } from '../../core/auth.service';
import { Permission } from '../../core/permissions';
import { Clock } from '../../shared/clock';
import { ConfirmService } from '../../shared/confirm';
import { FieldErrors, failureText, readApiFailure } from '../../shared/errors';
import { FieldErrorsComponent } from '../../shared/field-errors';
import { formatDate } from '../../shared/format';
import { HasUnsavedChanges } from '../../shared/unsaved-changes';
import { DateInput } from '../../shared/date-input';

interface Mark {
  score: string;
  absent: boolean;
}

/** One exam: its marks sheet (a mark or an absence per student), and changing or deleting it. */
@Component({
  selector: 'app-exam-sheet-page',
  imports: [CardLabelsDirective, DateInput, RouterLink, FieldErrorsComponent],
  host: { '(window:beforeunload)': 'onBeforeUnload($event)' },
  template: `
    <p><a routerLink="/exams">العودة إلى الامتحانات</a></p>

    @if (problem(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }

    @if (exam(); as e) {
      <div class="page-header">
        <h1>{{ e.title }}</h1>
        <div class="actions">
          @if (canEdit()) {
            <button type="button" class="secondary" (click)="startEdit(e)">تعديل</button>
          }
          @if (auth.isManager()) {
            <button type="button" class="danger" (click)="remove(e)" [disabled]="busy()">
              حذف
            </button>
          }
        </div>
      </div>
      <dl class="details exam-info">
        <dt>المجموعة</dt>
        <dd>
          <a [routerLink]="['/groups', e.groupId]">{{ e.groupName }}</a>
        </dd>
        <dt>التاريخ</dt>
        <dd dir="ltr">{{ formatDate(e.heldOn) }}</dd>
        <dt>الدرجة النهائية</dt>
        <dd class="max">{{ formatScore(e.maxScore) }}</dd>
      </dl>

      @if (editing()) {
        <section class="card edit-exam" aria-labelledby="edit-exam-title">
          <h2 id="edit-exam-title">تعديل الامتحان</h2>
          <form class="form-grid" (submit)="$event.preventDefault(); saveExam(e)">
            <div class="field">
              <label for="edit-title">اسم الامتحان</label>
              <input
                id="edit-title"
                [maxLength]="titleMaxLength"
                [value]="editTitle()"
                (input)="editTitle.set($any($event.target).value)"
              />
              <app-field-errors [errors]="editErrors()" field="title" />
            </div>
            <div class="field">
              <label for="edit-date">التاريخ</label>
              <app-date-input
                inputId="edit-date"
                [value]="editDate()"
                (valueChange)="editDate.set($event)"
              />
              <app-field-errors [errors]="editErrors()" field="heldOn" />
            </div>
            <div class="field">
              <label for="edit-max">الدرجة النهائية</label>
              <input
                id="edit-max"
                class="amount"
                inputmode="decimal"
                [value]="editMax()"
                (input)="editMax.set($any($event.target).value)"
              />
              <app-field-errors [errors]="editErrors()" field="maxScore" />
            </div>
            @if (editError(); as message) {
              <p class="status error" role="alert">{{ message }}</p>
            }
            <div class="actions">
              <button type="submit" [disabled]="busy()">حفظ</button>
              <button type="button" class="secondary" (click)="editing.set(false)">رجوع</button>
            </div>
          </form>
        </section>
      }

      <section class="card" aria-labelledby="marks-title">
        <h2 id="marks-title">الدرجات</h2>
        @if (e.heldOn > today) {
          <p class="status">لا يمكن تسجيل الدرجات قبل يوم الامتحان.</p>
        } @else if (e.students.length === 0) {
          <p class="status">لا يوجد طلاب في المجموعة في يوم الامتحان.</p>
        } @else {
          <p class="counts" aria-live="polite">
            حضر {{ counts().sat }} · غاب {{ counts().absent }} · بدون درجة {{ counts().empty }}
          </p>
          <table appCardLabels class="data marks">
            <thead>
              <tr>
                <th scope="col">الطالب</th>
                <th scope="col">الدرجة من {{ formatScore(e.maxScore) }}</th>
                <th scope="col">غائب</th>
              </tr>
            </thead>
            <tbody>
              @for (row of e.students; track row.studentId) {
                <tr
                  [attr.data-student]="row.studentId"
                  [class.invalid]="invalid().has(row.studentId)"
                >
                  <td>
                    <a
                      [routerLink]="
                        auth.isTeacher()
                          ? ['/groups', e.groupId, 'students', row.studentId]
                          : ['/students', row.studentId]
                      "
                      >{{ row.studentName }}</a
                    >
                  </td>
                  <td>
                    <input
                      class="score"
                      inputmode="decimal"
                      [attr.aria-label]="'درجة ' + row.studentName"
                      [disabled]="!canEdit() || marks()[row.studentId]?.absent"
                      [value]="marks()[row.studentId]?.score ?? ''"
                      (input)="setScore(row.studentId, $any($event.target).value)"
                    />
                  </td>
                  <td>
                    <label class="tick">
                      <input
                        type="checkbox"
                        class="absent"
                        [attr.aria-label]="'غياب ' + row.studentName"
                        [disabled]="!canEdit()"
                        [checked]="marks()[row.studentId]?.absent"
                        (change)="setAbsent(row.studentId, $any($event.target).checked)"
                      />
                    </label>
                  </td>
                </tr>
              }
            </tbody>
          </table>

          @if (saveError(); as message) {
            <p class="status error" role="alert">{{ message }}</p>
          }
          @if (savedMessage(); as message) {
            <p class="status success" role="status">{{ message }}</p>
          }
          @if (canEdit()) {
            <div class="actions">
              <button type="button" (click)="save(e)" [disabled]="busy()">
                {{ busy() ? 'جار الحفظ…' : 'حفظ الدرجات' }}
              </button>
            </div>
          } @else {
            <p class="muted read-only-note">
              عرض فقط: تسجيل الدرجات يحتاج صلاحية الامتحانات والدرجات.
            </p>
          }
        }
      </section>
    }
  `,
})
export class ExamSheetPage implements OnInit, HasUnsavedChanges {
  private readonly api = inject(ExamsApi);
  private readonly confirm = inject(ConfirmService);
  private readonly router = inject(Router);
  protected readonly auth = inject(AuthService);
  /** Editing the exam and its marks needs the exams permission; everyone can read them. */
  /** A teacher enters marks for their own groups' exams (the server refuses any other). */
  protected readonly canEdit = computed(
    () => this.auth.can(Permission.exams) || this.auth.isTeacher(),
  );

  private readonly id = Number(inject(ActivatedRoute).snapshot.paramMap.get('id'));
  protected readonly today = inject(Clock).today();
  protected readonly titleMaxLength = examTitleMaxLength;
  protected readonly formatDate = formatDate;
  protected readonly formatScore = formatScore;

  protected readonly exam = signal<ExamSheet | null>(null);
  protected readonly problem = signal<string | null>(null);
  protected readonly marks = signal<Record<number, Mark>>({});
  protected readonly invalid = signal<Set<number>>(new Set());
  protected readonly busy = signal(false);
  protected readonly saveError = signal<string | null>(null);
  protected readonly savedMessage = signal<string | null>(null);

  protected readonly editing = signal(false);
  protected readonly editTitle = signal('');
  protected readonly editDate = signal('');
  protected readonly editMax = signal('');
  protected readonly editErrors = signal<FieldErrors>({});
  protected readonly editError = signal<string | null>(null);

  /** The marks as last loaded or saved, to tell whether there are unsaved edits. */
  private readonly baseline = signal('');

  protected readonly counts = computed(() => {
    const marks = Object.values(this.marks());
    return {
      sat: marks.filter((m) => !m.absent && m.score.trim() !== '').length,
      absent: marks.filter((m) => m.absent).length,
      empty: marks.filter((m) => !m.absent && m.score.trim() === '').length,
    };
  });

  ngOnInit(): void {
    this.api.get(this.id).subscribe({
      next: (exam) => this.apply(exam),
      error: (error: unknown) => this.problem.set(failureText(error)),
    });
  }

  hasUnsavedChanges(): boolean {
    return this.exam() !== null && JSON.stringify(this.marks()) !== this.baseline();
  }

  protected onBeforeUnload(event: BeforeUnloadEvent): void {
    if (this.hasUnsavedChanges()) {
      event.preventDefault();
    }
  }

  protected setScore(studentId: number, score: string): void {
    this.marks.update((marks) => ({ ...marks, [studentId]: { ...marks[studentId], score } }));
    this.savedMessage.set(null);
  }

  protected setAbsent(studentId: number, absent: boolean): void {
    this.marks.update((marks) => ({
      ...marks,
      [studentId]: { score: absent ? '' : marks[studentId].score, absent },
    }));
    this.savedMessage.set(null);
  }

  protected save(exam: ExamSheet): void {
    if (this.busy()) {
      return;
    }
    const results: ExamResultInput[] = [];
    const invalid = new Set<number>();
    for (const [key, mark] of Object.entries(this.marks())) {
      const studentId = Number(key);
      if (mark.absent) {
        results.push({ studentId, score: null, isAbsent: true });
      } else if (mark.score.trim() !== '') {
        const score = parseScore(mark.score);
        if (score === null || score > exam.maxScore) {
          invalid.add(studentId);
        } else {
          results.push({ studentId, score, isAbsent: false });
        }
      }
    }
    this.invalid.set(invalid);
    this.savedMessage.set(null);
    if (invalid.size > 0) {
      this.saveError.set(
        `اكتب درجة من 0 إلى ${formatScore(exam.maxScore)}، بحد أقصى رقمين بعد العلامة العشرية.`,
      );
      return;
    }

    this.saveError.set(null);
    this.busy.set(true);
    this.api.saveResults(exam.id, results).subscribe({
      next: (saved) => {
        this.busy.set(false);
        this.apply(saved);
        this.savedMessage.set('تم حفظ الدرجات.');
      },
      error: (error: unknown) => {
        this.busy.set(false);
        this.saveError.set(failureText(error));
      },
    });
  }

  protected startEdit(exam: ExamSheet): void {
    this.editTitle.set(exam.title);
    this.editDate.set(exam.heldOn);
    this.editMax.set(String(exam.maxScore));
    this.editErrors.set({});
    this.editError.set(null);
    this.editing.set(true);
  }

  protected saveExam(exam: ExamSheet): void {
    if (this.busy()) {
      return;
    }
    const maxScore = parseScore(this.editMax());
    if (maxScore === null || maxScore <= 0) {
      this.editErrors.set({ maxScore: ['out_of_range'] });
      return;
    }
    this.editErrors.set({});
    this.editError.set(null);
    this.busy.set(true);
    this.api
      .update(exam.id, {
        groupId: exam.groupId,
        title: this.editTitle().trim(),
        heldOn: this.editDate(),
        maxScore,
      })
      .subscribe({
        next: (saved) => {
          this.busy.set(false);
          this.editing.set(false);
          this.apply(saved);
        },
        error: (error: unknown) => {
          this.busy.set(false);
          const failure = readApiFailure(error);
          this.editErrors.set(failure.fields);
          this.editError.set(failure.general);
        },
      });
  }

  protected async remove(exam: ExamSheet): Promise<void> {
    if (
      this.busy() ||
      !(await this.confirm.ask(`حذف امتحان "${exam.title}" بكل درجاته؟ لا يمكن التراجع.`, 'حذف'))
    ) {
      return;
    }
    this.busy.set(true);
    this.api.delete(exam.id).subscribe({
      next: () => {
        this.busy.set(false);
        // Nothing left to lose: leave without the unsaved-changes question.
        this.baseline.set(JSON.stringify(this.marks()));
        void this.router.navigate(['/exams']);
      },
      error: (error: unknown) => {
        this.busy.set(false);
        this.problem.set(failureText(error));
      },
    });
  }

  private apply(exam: ExamSheet): void {
    this.exam.set(exam);
    this.invalid.set(new Set());
    this.marks.set(
      Object.fromEntries(
        exam.students.map((s) => [
          s.studentId,
          { score: s.score === null ? '' : String(s.score), absent: s.isAbsent },
        ]),
      ),
    );
    this.baseline.set(JSON.stringify(this.marks()));
  }
}
