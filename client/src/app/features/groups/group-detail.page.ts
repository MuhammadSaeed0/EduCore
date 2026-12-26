import { CardLabelsDirective } from '../../shared/card-labels';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { AuthService } from '../../core/auth.service';
import { Permission } from '../../core/permissions';
import { CentreService } from '../../core/centre.service';
import { Feature } from '../../core/features';
import { AttendanceApi } from '../../core/api/attendance.api';
import { GroupsApi } from '../../core/api/groups.api';
import { Enrollment, Group, SessionSummary, StudentListItem } from '../../core/api/models';
import { Clock } from '../../shared/clock';
import { ConfirmService } from '../../shared/confirm';
import { EndEnrollmentComponent } from '../../shared/end-enrollment';
import { failureText, readApiFailure } from '../../shared/errors';
import { formatDate, formatMoney } from '../../shared/format';
import { StudentPickerComponent } from '../../shared/student-picker';
import { SessionChangesComponent } from '../sessions/session-changes';
import { scheduleText } from './schedule-text';

/** One group: its details, schedule, enrolled students and recent attendance. */
@Component({
  selector: 'app-group-detail-page',
  imports: [
    CardLabelsDirective,
    RouterLink,
    StudentPickerComponent,
    EndEnrollmentComponent,
    SessionChangesComponent,
  ],
  template: `
    <p><a routerLink="/groups">العودة إلى المجموعات</a></p>

    @if (error(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }

    @if (group(); as g) {
      <div class="page-header">
        <h1>
          {{ g.name }}
          @if (!g.isActive) {
            <span class="badge">مؤرشفة</span>
          }
        </h1>
        @if (auth.can(permission.groups)) {
          <div class="actions">
            <a class="button" [routerLink]="['/groups', g.id, 'edit']">تعديل</a>
            <button type="button" class="secondary" (click)="toggleActive(g)">
              {{ g.isActive ? 'أرشفة' : 'استرجاع' }}
            </button>
          </div>
        }
      </div>

      <section class="card">
        <dl class="details">
          <dt>المادة</dt>
          <dd>{{ g.subjectName }}</dd>
          <dt>الصف</dt>
          <dd>{{ g.gradeName }}</dd>
          <dt>المدرس</dt>
          <dd>{{ g.teacherName }}</dd>
          <dt>الاشتراك الشهري</dt>
          <dd>{{ money(g.monthlyFeePiasters) }}</dd>
          <dt>المواعيد</dt>
          <dd>{{ schedule(g) || 'لم تحدد بعد' }}</dd>
          <dt>عدد الطلاب الحاليين</dt>
          <dd>{{ g.activeStudents }}</dd>
        </dl>
      </section>

      <section class="card" aria-labelledby="students-title">
        <h2 id="students-title">الطلاب</h2>
        @if (g.isActive && auth.can(permission.students)) {
          <app-student-picker
            label="إضافة طالب إلى المجموعة"
            inputId="group-student-picker"
            [excludeIds]="currentStudentIds()"
            (picked)="enroll($event)"
          />
        }
        @if (actionError(); as message) {
          <p class="status error" role="alert">{{ message }}</p>
        }
        <label class="toggle">
          <input type="checkbox" [checked]="includeEnded()" (change)="toggleEnded()" />
          عرض من غادروا المجموعة
        </label>
        <table appCardLabels class="data">
          <thead>
            <tr>
              <th scope="col">الطالب</th>
              <th scope="col">الموبايل</th>
              <th scope="col">تاريخ التسجيل</th>
              <th scope="col">تاريخ المغادرة</th>
              <th scope="col"><span class="visually-hidden">إجراءات</span></th>
            </tr>
          </thead>
          <tbody>
            @for (e of enrollments(); track e.id) {
              <tr [class.archived]="e.leftOn !== null">
                <td>
                  <a [routerLink]="['/students', e.studentId]">{{ e.studentName }}</a>
                </td>
                <td dir="ltr">{{ e.studentPhone }}</td>
                <td dir="ltr">{{ date(e.enrolledOn) }}</td>
                <td dir="ltr">{{ e.leftOn ? date(e.leftOn) : '—' }}</td>
                <td class="row-actions">
                  @if (e.leftOn === null && auth.can(permission.students)) {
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
                <td colspan="5">لا يوجد طلاب في هذه المجموعة.</td>
              </tr>
            }
          </tbody>
        </table>
      </section>

      <app-session-changes [group]="g" />

      @if (attendanceOn()) {
        <section class="card" aria-labelledby="sessions-title">
          <div class="page-header">
            <h2 id="sessions-title">الحصص</h2>
            @if (g.isActive) {
              <div class="actions">
                @if (auth.can(permission.attendance)) {
                  <a class="button" [routerLink]="['/groups', g.id, 'attendance', today]">
                    تسجيل حضور اليوم
                  </a>
                  <a
                    class="button secondary"
                    routerLink="/attendance/scan"
                    [queryParams]="{ group: g.id }"
                    >الحضور بالكارت</a
                  >
                }
                <a class="button secondary" [routerLink]="['/groups', g.id, 'cards']"
                  >طباعة كروت الطلاب</a
                >
              </div>
            }
          </div>
          <table appCardLabels class="data">
            <thead>
              <tr>
                <th scope="col">التاريخ</th>
                <th scope="col">حاضر</th>
                <th scope="col">غائب</th>
                <th scope="col">بعذر</th>
                <th scope="col">ملاحظات</th>
              </tr>
            </thead>
            <tbody>
              @for (s of sessions(); track s.id) {
                <tr>
                  <td>
                    <a dir="ltr" [routerLink]="['/groups', g.id, 'attendance', s.date]">{{
                      date(s.date)
                    }}</a>
                  </td>
                  <td>{{ s.present }}</td>
                  <td>{{ s.absent }}</td>
                  <td>{{ s.excused }}</td>
                  <td>{{ s.notes }}</td>
                </tr>
              } @empty {
                <tr>
                  <td colspan="5">لم تسجل حصص في آخر 90 يومًا.</td>
                </tr>
              }
            </tbody>
          </table>
        </section>
      }
    }
  `,
})
export class GroupDetailPage implements OnInit {
  protected readonly auth = inject(AuthService);
  protected readonly permission = Permission;
  private readonly api = inject(GroupsApi);
  private readonly attendance = inject(AttendanceApi);
  private readonly confirm = inject(ConfirmService);
  private readonly centres = inject(CentreService);
  private readonly id = Number(inject(ActivatedRoute).snapshot.paramMap.get('id'));

  protected readonly attendanceOn = computed(() => this.centres.hasFeature(Feature.attendance));
  protected readonly group = signal<Group | null>(null);
  protected readonly enrollments = signal<Enrollment[]>([]);
  protected readonly sessions = signal<SessionSummary[]>([]);
  protected readonly today = inject(Clock).today();
  protected readonly includeEnded = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly actionError = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly currentStudentIds = computed(() =>
    this.enrollments()
      .filter((e) => e.leftOn === null)
      .map((e) => e.studentId),
  );

  ngOnInit(): void {
    this.loadGroup();
    this.loadEnrollments();
    if (this.attendanceOn()) {
      this.attendance.sessions(this.id).subscribe({
        next: (sessions) => this.sessions.set(sessions),
        error: () => this.sessions.set([]),
      });
    }
  }

  loadGroup(): void {
    this.api.get(this.id).subscribe({
      next: (group) => this.group.set(group),
      error: (error: unknown) => this.error.set(readApiFailure(error).general),
    });
  }

  enroll(student: StudentListItem): void {
    this.change(this.api.enroll(this.id, student.id));
  }

  end(enrollment: Enrollment, leftOn: string | null): void {
    this.change(this.api.endEnrollment(this.id, enrollment.id, leftOn));
  }

  loadEnrollments(): void {
    this.api.enrollments(this.id, this.includeEnded()).subscribe({
      next: (items) => this.enrollments.set(items),
      error: () => this.enrollments.set([]),
    });
  }

  toggleEnded(): void {
    this.includeEnded.set(!this.includeEnded());
    this.loadEnrollments();
  }

  async toggleActive(group: Group): Promise<void> {
    if (group.isActive && !(await this.confirm.ask(`أرشفة المجموعة "${group.name}"؟`, 'أرشفة'))) {
      return;
    }
    this.api.setActive(group.id, !group.isActive).subscribe({
      next: (updated) => this.group.set(updated),
      error: (error: unknown) => this.error.set(readApiFailure(error).general),
    });
  }

  protected schedule(group: Group): string {
    return scheduleText(group.schedules);
  }

  protected money(piasters: number): string {
    return formatMoney(piasters);
  }

  protected date(value: string): string {
    return formatDate(value);
  }

  /** Sends an enrollment change, then refreshes the list and the student count. */
  private change(request: ReturnType<GroupsApi['enroll']>): void {
    if (this.busy()) {
      return;
    }
    this.busy.set(true);
    this.actionError.set(null);
    request.subscribe({
      next: () => {
        this.busy.set(false);
        this.loadGroup();
        this.loadEnrollments();
      },
      error: (error: unknown) => {
        this.busy.set(false);
        this.actionError.set(failureText(error));
      },
    });
  }
}
