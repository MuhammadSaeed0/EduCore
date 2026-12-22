import { Component, OnInit, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Observable } from 'rxjs';
import { CatalogApi } from '../../core/api/catalog.api';
import { Grade, SimilarStudent, Student, StudentInput } from '../../core/api/models';
import { StudentsApi } from '../../core/api/students.api';
import { FieldErrors, readApiFailure } from '../../shared/errors';
import { Clock } from '../../shared/clock';
import { FieldErrorsComponent } from '../../shared/field-errors';
import { DateInput } from '../../shared/date-input';

/** Add or edit a student (managers and employees). */
@Component({
  selector: 'app-student-form-page',
  imports: [DateInput, ReactiveFormsModule, RouterLink, FieldErrorsComponent],
  template: `
    <h1>{{ studentId === null ? 'طالب جديد' : 'تعديل بيانات الطالب' }}</h1>

    <form class="card" [formGroup]="form" (ngSubmit)="save()" novalidate>
      <fieldset>
        <legend>بيانات الطالب</legend>
        <div class="form-grid">
          <div class="field wide">
            <label for="student-name">الاسم</label>
            <input
              id="student-name"
              formControlName="fullName"
              maxlength="150"
              autocomplete="off"
            />
            <app-field-errors [errors]="errors()" field="fullName" />
          </div>
          <div class="field">
            <label for="student-phone">موبايل الطالب</label>
            <input
              id="student-phone"
              formControlName="phone"
              dir="ltr"
              inputmode="tel"
              autocomplete="off"
            />
            <app-field-errors [errors]="errors()" field="phone" />
          </div>
          <div class="field">
            <label for="student-grade">الصف</label>
            <select id="student-grade" formControlName="gradeId">
              <option [ngValue]="null" disabled>اختر الصف</option>
              @for (grade of selectableGrades(); track grade.id) {
                <option [ngValue]="grade.id">
                  {{ grade.name }}{{ grade.isActive ? '' : ' (مؤرشف)' }}
                </option>
              }
            </select>
            <app-field-errors [errors]="errors()" field="gradeId" />
          </div>
          <div class="field">
            <label for="student-school">المدرسة</label>
            <input
              id="student-school"
              formControlName="school"
              maxlength="150"
              autocomplete="off"
            />
            <app-field-errors [errors]="errors()" field="school" />
          </div>
          <div class="field">
            <label for="student-joined">تاريخ الالتحاق</label>
            <app-date-input inputId="student-joined" formControlName="joinedOn" />
            @if (studentId === null) {
              <p class="muted">اتركه فارغًا ليكون تاريخ اليوم.</p>
            }
            <app-field-errors [errors]="errors()" field="joinedOn" />
          </div>
        </div>
      </fieldset>

      <fieldset>
        <legend>ولي الأمر</legend>
        <div class="form-grid">
          <div class="field">
            <label for="guardian-name">الاسم</label>
            <input
              id="guardian-name"
              formControlName="guardianName"
              maxlength="150"
              autocomplete="off"
            />
            <app-field-errors [errors]="errors()" field="guardianName" />
          </div>
          <div class="field">
            <label for="guardian-phone">الموبايل</label>
            <input
              id="guardian-phone"
              formControlName="guardianPhone"
              dir="ltr"
              inputmode="tel"
              autocomplete="off"
            />
            <app-field-errors [errors]="errors()" field="guardianPhone" />
          </div>
          <div class="field">
            <label for="guardian-relation">صلة القرابة</label>
            <input
              id="guardian-relation"
              formControlName="guardianRelation"
              maxlength="30"
              placeholder="مثال: الأب"
              autocomplete="off"
            />
            <app-field-errors [errors]="errors()" field="guardianRelation" />
          </div>
        </div>
      </fieldset>

      <div class="field">
        <label for="student-notes">ملاحظات</label>
        <textarea id="student-notes" formControlName="notes" rows="2" maxlength="1000"></textarea>
        <app-field-errors [errors]="errors()" field="notes" />
      </div>

      @if (general(); as message) {
        <p class="status error" role="alert">{{ message }}</p>
      }

      @if (similar().length) {
        <section class="status warning similar" role="alert" aria-labelledby="similar-title">
          <h2 id="similar-title">قد يكون هذا الطالب مسجلًا بالفعل</h2>
          <ul>
            @for (s of similar(); track s.id) {
              <li>
                <a [routerLink]="['/students', s.id]">{{ s.fullName }}</a>،
                {{ s.gradeName }}
                @if (s.phone) {
                  ، <span dir="ltr">{{ s.phone }}</span>
                }
                @if (!s.isActive) {
                  <span class="badge">مؤرشف</span>
                }
                <span class="reason">{{ reason(s) }}</span>
              </li>
            }
          </ul>
          <p>إذا كان طالبًا مختلفًا اضغط حفظ مرة أخرى.</p>
        </section>
      }

      <div class="actions">
        <button type="submit" [disabled]="busy()">حفظ</button>
        <a
          class="button secondary"
          [routerLink]="studentId === null ? '/students' : ['/students', studentId]"
          >إلغاء</a
        >
      </div>
    </form>
  `,
})
export class StudentFormPage implements OnInit {
  private readonly api = inject(StudentsApi);
  private readonly catalog = inject(CatalogApi);
  private readonly router = inject(Router);

  protected readonly studentId: number | null;
  protected readonly grades = signal<Grade[]>([]);
  protected readonly currentGradeId = signal<number | null>(null);
  protected readonly busy = signal(false);
  protected readonly errors = signal<FieldErrors>({});
  protected readonly general = signal<string | null>(null);
  protected readonly similar = signal<SimilarStudent[]>([]);
  /** Name and phone already checked for duplicates; saving again with them goes ahead. */
  private checked: string | null = null;

  protected readonly form = inject(NonNullableFormBuilder).group({
    fullName: '',
    phone: '',
    gradeId: inject(NonNullableFormBuilder).control<number | null>(null),
    school: '',
    // A new student joins today unless told otherwise; editing loads the saved date.
    joinedOn: inject(Clock).today(),
    guardianName: '',
    guardianPhone: '',
    guardianRelation: '',
    notes: '',
  });

  constructor() {
    const id = inject(ActivatedRoute).snapshot.paramMap.get('id');
    this.studentId = id === null ? null : Number(id);
  }

  ngOnInit(): void {
    // Archived grades are loaded too, so an existing student keeps an archived grade.
    this.catalog.grades(true).subscribe({
      next: (grades) => this.grades.set(grades),
      error: (error: unknown) => this.general.set(readApiFailure(error).general),
    });
    if (this.studentId !== null) {
      this.api.get(this.studentId).subscribe({
        next: (student) => this.fill(student),
        error: (error: unknown) => this.general.set(readApiFailure(error).general),
      });
    }
  }

  /** Active grades, plus the archived one the student already has. */
  protected selectableGrades(): Grade[] {
    const current = this.currentGradeId();
    return this.grades().filter((g) => g.isActive || g.id === current);
  }

  save(): void {
    if (this.busy()) {
      return;
    }
    const value = this.form.getRawValue();
    const local: FieldErrors = {};
    if (!value.fullName.trim()) {
      local['fullName'] = ['required'];
    }
    if (value.gradeId === null) {
      local['gradeId'] = ['required'];
    }
    if (Object.keys(local).length > 0) {
      this.errors.set(local);
      this.general.set(null);
      return;
    }

    const input: StudentInput = {
      fullName: value.fullName,
      phone: value.phone.trim() || null,
      gradeId: value.gradeId!,
      guardianName: value.guardianName.trim() || null,
      guardianPhone: value.guardianPhone.trim() || null,
      guardianRelation: value.guardianRelation.trim() || null,
      school: value.school.trim() || null,
      notes: value.notes.trim() || null,
      joinedOn: value.joinedOn || null,
    };
    if (this.studentId === null) {
      const key = `${input.fullName.trim()}|${input.phone ?? ''}`;
      if (key !== this.checked) {
        this.busy.set(true);
        this.errors.set({});
        this.general.set(null);
        this.api.similar(input.fullName.trim(), input.phone).subscribe({
          next: (found) => {
            this.busy.set(false);
            this.checked = key;
            this.similar.set(found);
            if (found.length === 0) {
              this.send(input);
            }
          },
          // Only a warning: if the check fails, save anyway.
          error: () => {
            this.busy.set(false);
            this.checked = key;
            this.similar.set([]);
            this.send(input);
          },
        });
        return;
      }
    }
    this.send(input);
  }

  protected reason(s: SimilarStudent): string {
    return s.sameName && s.samePhone
      ? 'نفس الاسم ورقم الهاتف'
      : s.sameName
        ? 'نفس الاسم'
        : 'نفس رقم الهاتف';
  }

  private send(input: StudentInput): void {
    const request: Observable<Student> =
      this.studentId === null ? this.api.create(input) : this.api.update(this.studentId, input);

    this.busy.set(true);
    this.errors.set({});
    this.general.set(null);
    request.subscribe({
      next: (student) => {
        this.busy.set(false);
        void this.router.navigate(['/students', student.id]);
      },
      error: (error: unknown) => {
        this.busy.set(false);
        const failure = readApiFailure(error);
        this.errors.set(failure.fields);
        this.general.set(failure.general);
      },
    });
  }

  private fill(student: Student): void {
    this.currentGradeId.set(student.gradeId);
    this.form.setValue({
      fullName: student.fullName,
      phone: student.phone ?? '',
      gradeId: student.gradeId,
      school: student.school ?? '',
      joinedOn: student.joinedOn,
      guardianName: student.guardianName ?? '',
      guardianPhone: student.guardianPhone ?? '',
      guardianRelation: student.guardianRelation ?? '',
      notes: student.notes ?? '',
    });
  }
}
