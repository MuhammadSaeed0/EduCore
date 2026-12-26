import { Component, OnInit, inject, signal } from '@angular/core';
import {
  FormArray,
  FormControl,
  FormGroup,
  NonNullableFormBuilder,
  ReactiveFormsModule,
} from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Observable, forkJoin } from 'rxjs';
import { CatalogApi } from '../../core/api/catalog.api';
import { GroupsApi } from '../../core/api/groups.api';
import { DayOfWeek, Grade, Group, GroupInput, Subject, Teacher } from '../../core/api/models';
import { TeachersApi } from '../../core/api/teachers.api';
import { FieldErrors, readApiFailure } from '../../shared/errors';
import { FieldErrorsComponent } from '../../shared/field-errors';
import {
  dayNames,
  moneyInput,
  parseMoney,
  toApiTime,
  toInputTime,
  toWesternDigits,
  weekOrder,
} from '../../shared/format';

type ScheduleForm = FormGroup<{
  day: FormControl<number>;
  start: FormControl<string>;
  end: FormControl<string>;
}>;

interface Option {
  id: number;
  name: string;
  isActive: boolean;
}

const maxSchedules = 14;
const maxCapacity = 1000;

/** Create or edit a group (managers). */
@Component({
  selector: 'app-group-form-page',
  imports: [ReactiveFormsModule, RouterLink, FieldErrorsComponent],
  template: `
    <h1>{{ groupId === null ? 'مجموعة جديدة' : 'تعديل المجموعة' }}</h1>

    <form class="card" [formGroup]="form" (ngSubmit)="save()" novalidate>
      <div class="form-grid">
        <div class="field wide">
          <label for="group-name">اسم المجموعة</label>
          <input id="group-name" formControlName="name" maxlength="150" autocomplete="off" />
          <app-field-errors [errors]="errors()" field="name" />
        </div>

        <div class="field">
          <label for="group-subject">المادة</label>
          <select id="group-subject" formControlName="subjectId">
            <option [ngValue]="null" disabled>اختر المادة</option>
            @for (option of selectable(subjects(), group()?.subjectId); track option.id) {
              <option [ngValue]="option.id">
                {{ option.name }}{{ option.isActive ? '' : ' (مؤرشفة)' }}
              </option>
            }
          </select>
          <app-field-errors [errors]="errors()" field="subjectId" />
        </div>

        <div class="field">
          <label for="group-grade">الصف</label>
          <select id="group-grade" formControlName="gradeId">
            <option [ngValue]="null" disabled>اختر الصف</option>
            @for (option of selectable(grades(), group()?.gradeId); track option.id) {
              <option [ngValue]="option.id">
                {{ option.name }}{{ option.isActive ? '' : ' (مؤرشف)' }}
              </option>
            }
          </select>
          <app-field-errors [errors]="errors()" field="gradeId" />
        </div>

        <div class="field">
          <label for="group-teacher">المدرس</label>
          <select id="group-teacher" formControlName="teacherId">
            <option [ngValue]="null" disabled>اختر المدرس</option>
            @for (option of selectable(teachers(), group()?.teacherId); track option.id) {
              <option [ngValue]="option.id">
                {{ option.name }}{{ option.isActive ? '' : ' (مؤرشف)' }}
              </option>
            }
          </select>
          <app-field-errors [errors]="errors()" field="teacherId" />
        </div>

        <div class="field">
          <label for="group-fee">الاشتراك الشهري (جنيه)</label>
          <input
            id="group-fee"
            formControlName="fee"
            inputmode="decimal"
            dir="ltr"
            autocomplete="off"
          />
          <app-field-errors [errors]="errors()" field="monthlyFee" />
        </div>

        <div class="field">
          <label for="group-capacity">أقصى عدد للطلاب (اختياري)</label>
          <input
            id="group-capacity"
            formControlName="capacity"
            inputmode="numeric"
            dir="ltr"
            autocomplete="off"
          />
          <app-field-errors [errors]="errors()" field="capacity" />
        </div>
      </div>

      <fieldset class="schedules">
        <legend>المواعيد الأسبوعية</legend>
        @for (row of schedules.controls; track row; let i = $index) {
          <div class="schedule-row" [formGroup]="row">
            <label>
              <span class="visually-hidden">اليوم {{ i + 1 }}</span>
              <select formControlName="day">
                @for (day of days; track day) {
                  <option [ngValue]="day">{{ dayName(day) }}</option>
                }
              </select>
            </label>
            <label>
              من
              <input type="time" formControlName="start" dir="ltr" />
            </label>
            <label>
              إلى
              <input type="time" formControlName="end" dir="ltr" />
            </label>
            <button type="button" class="link" (click)="removeSchedule(i)">حذف</button>
          </div>
        } @empty {
          <p class="muted">لا توجد مواعيد بعد.</p>
        }
        @if (schedules.length < maxSchedules) {
          <button type="button" class="secondary" (click)="addSchedule()">إضافة موعد</button>
        }
        <app-field-errors [errors]="errors()" field="schedules" />
      </fieldset>

      @if (general(); as message) {
        <p class="status error" role="alert">{{ message }}</p>
      }

      <div class="actions">
        <button type="submit" [disabled]="busy()">حفظ</button>
        <a
          class="button secondary"
          [routerLink]="groupId === null ? '/groups' : ['/groups', groupId]"
          >إلغاء</a
        >
      </div>
    </form>
  `,
})
export class GroupFormPage implements OnInit {
  private readonly api = inject(GroupsApi);
  private readonly catalog = inject(CatalogApi);
  private readonly teachersApi = inject(TeachersApi);
  private readonly router = inject(Router);
  private readonly fb = inject(NonNullableFormBuilder);

  protected readonly groupId: number | null;
  protected readonly maxSchedules = maxSchedules;
  protected readonly days = weekOrder;

  protected readonly group = signal<Group | null>(null);
  protected readonly subjects = signal<Option[]>([]);
  protected readonly grades = signal<Option[]>([]);
  protected readonly teachers = signal<Option[]>([]);
  protected readonly busy = signal(false);
  protected readonly errors = signal<FieldErrors>({});
  protected readonly general = signal<string | null>(null);

  protected readonly schedules: FormArray<ScheduleForm> = this.fb.array<ScheduleForm>([]);
  protected readonly form = this.fb.group({
    name: '',
    subjectId: this.fb.control<number | null>(null),
    gradeId: this.fb.control<number | null>(null),
    teacherId: this.fb.control<number | null>(null),
    fee: '',
    capacity: '',
    schedules: this.schedules,
  });

  constructor() {
    const id = inject(ActivatedRoute).snapshot.paramMap.get('id');
    this.groupId = id === null ? null : Number(id);
  }

  ngOnInit(): void {
    // Archived options are loaded too, so an existing group can keep an archived reference.
    forkJoin({
      subjects: this.catalog.subjects(true),
      grades: this.catalog.grades(true),
      teachers: this.teachersApi.list(true),
    }).subscribe({
      next: ({ subjects, grades, teachers }) => {
        this.subjects.set(subjects.map(toOption));
        this.grades.set(grades.map(toOption));
        this.teachers.set(
          teachers.map((t) => ({ id: t.id, name: t.fullName, isActive: t.isActive })),
        );
      },
      error: (error: unknown) => this.general.set(readApiFailure(error).general),
    });

    if (this.groupId !== null) {
      this.api.get(this.groupId).subscribe({
        next: (group) => this.fill(group),
        error: (error: unknown) => this.general.set(readApiFailure(error).general),
      });
    }
  }

  /** Active options, plus the archived one the group already uses. */
  protected selectable(options: Option[], currentId: number | undefined): Option[] {
    return options.filter((o) => o.isActive || o.id === currentId);
  }

  protected dayName(day: DayOfWeek): string {
    return dayNames[day];
  }

  addSchedule(day: DayOfWeek = 6, start = '16:00', end = '18:00'): void {
    this.schedules.push(
      this.fb.group({
        day: this.fb.control<number>(day),
        start: this.fb.control(start),
        end: this.fb.control(end),
      }),
    );
  }

  removeSchedule(index: number): void {
    this.schedules.removeAt(index);
  }

  save(): void {
    if (this.busy()) {
      return;
    }
    const value = this.form.getRawValue();
    const local: FieldErrors = {};
    const fee = parseMoney(value.fee);
    if (!value.name.trim()) {
      local['name'] = ['required'];
    }
    if (value.subjectId === null) {
      local['subjectId'] = ['required'];
    }
    if (value.gradeId === null) {
      local['gradeId'] = ['required'];
    }
    if (value.teacherId === null) {
      local['teacherId'] = ['required'];
    }
    if (fee === null) {
      local['monthlyFee'] = [value.fee.trim() ? 'invalid_amount' : 'required'];
    }
    const seats = toWesternDigits(value.capacity.trim());
    const capacity = seats ? Number(seats) : null;
    if (capacity !== null && !(/^\d+$/.test(seats) && capacity >= 1 && capacity <= maxCapacity)) {
      local['capacity'] = ['invalid_capacity'];
    }
    if (value.schedules.some((s) => !s.start || !s.end || s.end <= s.start)) {
      local['schedules'] = ['invalid_times'];
    }
    if (Object.keys(local).length > 0) {
      this.errors.set(local);
      this.general.set(null);
      return;
    }

    const input: GroupInput = {
      name: value.name,
      subjectId: value.subjectId!,
      gradeId: value.gradeId!,
      teacherId: value.teacherId!,
      monthlyFeePiasters: fee!,
      capacity,
      schedules: value.schedules.map((s) => ({
        day: s.day as DayOfWeek,
        startTime: toApiTime(s.start),
        endTime: toApiTime(s.end),
      })),
    };
    const request: Observable<Group> =
      this.groupId === null ? this.api.create(input) : this.api.update(this.groupId, input);

    this.busy.set(true);
    this.errors.set({});
    this.general.set(null);
    request.subscribe({
      next: (group) => {
        this.busy.set(false);
        void this.router.navigate(['/groups', group.id]);
      },
      error: (error: unknown) => {
        this.busy.set(false);
        const failure = readApiFailure(error);
        this.errors.set(failure.fields);
        this.general.set(failure.general);
      },
    });
  }

  private fill(group: Group): void {
    this.group.set(group);
    this.form.patchValue({
      name: group.name,
      subjectId: group.subjectId,
      gradeId: group.gradeId,
      teacherId: group.teacherId,
      fee: moneyInput(group.monthlyFeePiasters),
      capacity: group.capacity == null ? '' : String(group.capacity),
    });
    this.schedules.clear();
    for (const s of group.schedules) {
      this.addSchedule(s.day, toInputTime(s.startTime), toInputTime(s.endTime));
    }
  }
}

function toOption(item: Grade | Subject): Option {
  return { id: item.id, name: item.name, isActive: item.isActive };
}
