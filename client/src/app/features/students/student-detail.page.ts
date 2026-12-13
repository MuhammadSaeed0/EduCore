import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { AuthService } from '../../core/auth.service';
import { AttendanceApi } from '../../core/api/attendance.api';
import { GroupsApi } from '../../core/api/groups.api';
import {
  AttendanceStatus,
  Group,
  Student,
  StudentAttendanceItem,
  StudentEnrollment,
} from '../../core/api/models';
import { StudentsApi } from '../../core/api/students.api';
import { ConfirmService } from '../../shared/confirm';
import { EndEnrollmentComponent } from '../../shared/end-enrollment';
import { failureText, readApiFailure } from '../../shared/errors';
import { attendanceNames, formatDate } from '../../shared/format';

/** One student: details, guardian, groups and attendance; enroll in or leave groups. */
@Component({
  selector: 'app-student-detail-page',
  imports: [RouterLink, EndEnrollmentComponent],
  template: `
    <p><a routerLink="/students">العودة إلى الطلاب</a></p>

    @if (error(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }

    @if (student(); as s) {
      <div class="page-header">
        <h1>
          {{ s.fullName }}
          @if (!s.isActive) {
            <span class="badge">مؤرشف</span>
          }
        </h1>
        <div class="actions">
          <a class="button" [routerLink]="['/students', s.id, 'edit']">تعديل</a>
          @if (auth.isManager()) {
            <button type="button" class="secondary" (click)="toggleActive(s)">
              {{ s.isActive ? 'أرشفة' : 'استرجاع' }}
            </button>
          }
        </div>
      </div>

      <section class="card">
        <dl class="details">
          <dt>الصف</dt>
          <dd>{{ s.gradeName }}</dd>
          <dt>الموبايل</dt>
          <dd dir="ltr">{{ s.phone || '—' }}</dd>
          <dt>المدرسة</dt>
          <dd>{{ s.school || '—' }}</dd>
          <dt>تاريخ الالتحاق</dt>
          <dd dir="ltr">{{ date(s.joinedOn) }}</dd>
          <dt>ولي الأمر</dt>
          <dd>
            {{ s.guardianName || '—'
            }}{{ s.guardianRelation ? ' (' + s.guardianRelation + ')' : '' }}
          </dd>
          <dt>موبايل ولي الأمر</dt>
          <dd dir="ltr">{{ s.guardianPhone || '—' }}</dd>
          @if (s.notes) {
            <dt>ملاحظات</dt>
            <dd>{{ s.notes }}</dd>
          }
        </dl>
      </section>

      <section class="card" aria-labelledby="groups-title">
        <h2 id="groups-title">المجموعات</h2>

        @if (s.isActive) {
          <form class="inline-form" (submit)="$event.preventDefault(); enroll(s)">
            <div class="field">
              <label for="enroll-group">تسجيل في مجموعة</label>
              <select
                id="enroll-group"
                [value]="groupId() ?? ''"
                (change)="groupId.set(toId($any($event.target).value))"
              >
                <option value="">اختر المجموعة</option>
                @for (group of availableGroups(); track group.id) {
                  <option [value]="group.id">{{ group.name }} · {{ group.teacherName }}</option>
                }
              </select>
            </div>
            <div class="field narrow">
              <label for="enroll-date">تاريخ التسجيل</label>
              <input
                id="enroll-date"
                type="date"
                dir="ltr"
                [value]="enrollDate()"
                (input)="enrollDate.set($any($event.target).value)"
              />
            </div>
            <div class="actions">
              <button type="submit" [disabled]="busy() || groupId() === null">تسجيل</button>
            </div>
          </form>
          @if (actionError(); as message) {
            <p class="status error" role="alert">{{ message }}</p>
          }
        }

        <table class="data">
          <thead>
            <tr>
              <th scope="col">المجموعة</th>
              <th scope="col">تاريخ التسجيل</th>
              <th scope="col">تاريخ المغادرة</th>
              <th scope="col"><span class="visually-hidden">إجراءات</span></th>
            </tr>
          </thead>
          <tbody>
            @for (e of s.enrollments; track e.id) {
              <tr [class.archived]="e.leftOn !== null">
                <td>
                  <a [routerLink]="['/groups', e.groupId]">{{ e.groupName }}</a>
                </td>
                <td dir="ltr">{{ date(e.enrolledOn) }}</td>
                <td dir="ltr">{{ e.leftOn ? date(e.leftOn) : '—' }}</td>
                <td class="row-actions">
                  @if (e.leftOn === null) {
                    <app-end-enrollment
                      [enrolledOn]="e.enrolledOn"
                      [busy]="busy()"
                      (ended)="end(e, $event)"
                    />
                  }
                </td>
              </tr>
            } @empty {
              <tr>
                <td colspan="4">لم يسجل في أي مجموعة.</td>
              </tr>
            }
          </tbody>
        </table>
      </section>

      <section class="card" aria-labelledby="attendance-title">
        <h2 id="attendance-title">الحضور</h2>
        @if (attendance().length > 0) {
          <p class="counts">
            حاضر {{ attendanceCounts()[1] }} · غائب {{ attendanceCounts()[2] }} · بعذر
            {{ attendanceCounts()[3] }}
          </p>
        }
        <table class="data">
          <thead>
            <tr>
              <th scope="col">التاريخ</th>
              <th scope="col">المجموعة</th>
              <th scope="col">الحضور</th>
            </tr>
          </thead>
          <tbody>
            @for (a of attendance(); track a.sessionId) {
              <tr>
                <td>
                  <a dir="ltr" [routerLink]="['/groups', a.groupId, 'attendance', a.date]">{{
                    date(a.date)
                  }}</a>
                </td>
                <td>
                  <a [routerLink]="['/groups', a.groupId]">{{ a.groupName }}</a>
                </td>
                <td [attr.data-status]="a.status">{{ attendanceNames[a.status] }}</td>
              </tr>
            } @empty {
              <tr>
                <td colspan="3">لم يسجل له حضور بعد.</td>
              </tr>
            }
          </tbody>
        </table>
      </section>
    }
  `,
})
export class StudentDetailPage implements OnInit {
  protected readonly auth = inject(AuthService);
  private readonly api = inject(StudentsApi);
  private readonly groupsApi = inject(GroupsApi);
  private readonly attendanceApi = inject(AttendanceApi);
  private readonly confirm = inject(ConfirmService);
  private readonly id = Number(inject(ActivatedRoute).snapshot.paramMap.get('id'));

  protected readonly student = signal<Student | null>(null);
  protected readonly groups = signal<Group[]>([]);
  protected readonly attendance = signal<StudentAttendanceItem[]>([]);
  protected readonly attendanceNames = attendanceNames;
  protected readonly attendanceCounts = computed(() => {
    const counts: Record<AttendanceStatus, number> = { 1: 0, 2: 0, 3: 0 };
    for (const item of this.attendance()) {
      counts[item.status]++;
    }
    return counts;
  });
  protected readonly groupId = signal<number | null>(null);
  protected readonly enrollDate = signal('');
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly actionError = signal<string | null>(null);

  /** Active groups the student is not currently in. */
  protected readonly availableGroups = computed(() => {
    const current = new Set(
      (this.student()?.enrollments ?? []).filter((e) => e.leftOn === null).map((e) => e.groupId),
    );
    return this.groups().filter((g) => !current.has(g.id));
  });

  ngOnInit(): void {
    this.load();
    this.groupsApi
      .list()
      .subscribe({ next: (groups) => this.groups.set(groups), error: () => undefined });
    this.attendanceApi
      .forStudent(this.id)
      .subscribe({ next: (items) => this.attendance.set(items), error: () => undefined });
  }

  load(): void {
    this.api.get(this.id).subscribe({
      next: (student) => this.student.set(student),
      error: (error: unknown) => this.error.set(readApiFailure(error).general),
    });
  }

  enroll(student: Student): void {
    const groupId = this.groupId();
    if (groupId === null || this.busy()) {
      return;
    }
    this.run(this.groupsApi.enroll(groupId, student.id, this.enrollDate() || null), () => {
      this.groupId.set(null);
      this.enrollDate.set('');
    });
  }

  end(enrollment: StudentEnrollment, leftOn: string | null): void {
    if (!this.busy()) {
      this.run(this.groupsApi.endEnrollment(enrollment.groupId, enrollment.id, leftOn));
    }
  }

  async toggleActive(student: Student): Promise<void> {
    if (student.isActive) {
      const open = student.enrollments.filter((e) => e.leftOn === null).length;
      const message =
        open > 0
          ? `أرشفة الطالب "${student.fullName}"؟ سيتم إنهاء تسجيله في ${open} مجموعة بتاريخ اليوم.`
          : `أرشفة الطالب "${student.fullName}"؟`;
      if (!(await this.confirm.ask(message, 'أرشفة'))) {
        return;
      }
    }
    this.api.setActive(student.id, !student.isActive).subscribe({
      next: (updated) => this.student.set(updated),
      error: (error: unknown) => this.error.set(readApiFailure(error).general),
    });
  }

  protected toId(value: string): number | null {
    return value ? Number(value) : null;
  }

  protected date(value: string): string {
    return formatDate(value);
  }

  private run(request: ReturnType<GroupsApi['enroll']>, done?: () => void): void {
    this.busy.set(true);
    this.actionError.set(null);
    request.subscribe({
      next: () => {
        this.busy.set(false);
        done?.();
        this.load();
      },
      error: (error: unknown) => {
        this.busy.set(false);
        this.actionError.set(failureText(error));
      },
    });
  }
}
