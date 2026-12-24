import { CardLabelsDirective } from '../../shared/card-labels';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { CentreService } from '../../core/centre.service';
import { Feature } from '../../core/features';
import { SessionSummary } from '../../core/api/models';
import { TeacherGroup, TeacherStudentRow, TeachingApi } from '../../core/api/teaching.api';
import { Clock } from '../../shared/clock';
import { readApiFailure } from '../../shared/errors';
import { formatDate } from '../../shared/format';
import { scheduleText } from '../groups/schedule-text';

/**
 * One of the teacher's groups: its students with their attendance counts, and the recent
 * sessions. Phone numbers show only when the manager allowed it (the server leaves them out).
 */
@Component({
  selector: 'app-my-group-page',
  imports: [CardLabelsDirective, RouterLink],
  template: `
    <p><a routerLink="/groups">العودة إلى مجموعاتي</a></p>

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
        <div class="actions">
          @if (attendanceOn() && g.isActive) {
            <a class="button" [routerLink]="['/groups', g.id, 'attendance', today]"
              >تسجيل حضور اليوم</a
            >
          }
          @if (examsOn()) {
            <a class="button secondary" routerLink="/exams" [queryParams]="{ group: g.id }"
              >الامتحانات</a
            >
          }
        </div>
      </div>

      <section class="card">
        <dl class="details">
          <dt>المادة</dt>
          <dd>{{ g.subjectName }}</dd>
          <dt>الصف</dt>
          <dd>{{ g.gradeName }}</dd>
          <dt>المواعيد</dt>
          <dd>{{ schedule(g) || 'لم تحدد بعد' }}</dd>
          <dt>عدد الطلاب الحاليين</dt>
          <dd>{{ g.activeStudents }}</dd>
        </dl>
      </section>

      <section class="card" aria-labelledby="students-title">
        <h2 id="students-title">الطلاب</h2>
        <table appCardLabels class="data roster">
          <thead>
            <tr>
              <th scope="col">الطالب</th>
              @if (showPhones()) {
                <th scope="col">الموبايل</th>
              }
              @if (attendanceOn()) {
                <th scope="col">حاضر</th>
                <th scope="col">غائب</th>
                <th scope="col">بعذر</th>
              }
            </tr>
          </thead>
          <tbody>
            @for (s of students(); track s.studentId) {
              <tr [class.archived]="!s.isMember" [attr.data-student]="s.studentId">
                <td>
                  <a [routerLink]="['/groups', g.id, 'students', s.studentId]">{{ s.fullName }}</a>
                  @if (!s.isMember) {
                    <small class="muted"> (غادر المجموعة)</small>
                  }
                </td>
                @if (showPhones()) {
                  <td dir="ltr">{{ s.phone }}</td>
                }
                @if (attendanceOn()) {
                  <td>{{ s.present }}</td>
                  <td>{{ s.absent }}</td>
                  <td>{{ s.excused }}</td>
                }
              </tr>
            } @empty {
              <tr>
                <td [attr.colspan]="columns()">لا يوجد طلاب في هذه المجموعة.</td>
              </tr>
            }
          </tbody>
        </table>
      </section>

      @if (attendanceOn()) {
        <section class="card" aria-labelledby="sessions-title">
          <h2 id="sessions-title">الحصص</h2>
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
export class MyGroupPage implements OnInit {
  private readonly api = inject(TeachingApi);
  private readonly centres = inject(CentreService);
  private readonly id = Number(inject(ActivatedRoute).snapshot.paramMap.get('id'));

  protected readonly today = inject(Clock).today();
  protected readonly attendanceOn = computed(() => this.centres.hasFeature(Feature.attendance));
  protected readonly examsOn = computed(() => this.centres.hasFeature(Feature.exams));
  protected readonly group = signal<TeacherGroup | null>(null);
  protected readonly students = signal<TeacherStudentRow[]>([]);
  protected readonly sessions = signal<SessionSummary[]>([]);
  protected readonly error = signal<string | null>(null);

  /** The server sends phones only when the manager allows this teacher to see them. */
  protected readonly showPhones = computed(() => this.students().some((s) => s.phone !== null));
  protected readonly columns = computed(
    () => 1 + (this.showPhones() ? 1 : 0) + (this.attendanceOn() ? 3 : 0),
  );

  ngOnInit(): void {
    this.api.group(this.id).subscribe({
      next: (group) => this.group.set(group),
      error: (error: unknown) => this.error.set(readApiFailure(error).general),
    });
    this.api.students(this.id).subscribe({
      next: (students) => this.students.set(students),
      error: () => this.students.set([]),
    });
    if (this.attendanceOn()) {
      this.api.sessions(this.id).subscribe({
        next: (sessions) => this.sessions.set(sessions),
        error: () => this.sessions.set([]),
      });
    }
  }

  protected schedule(group: TeacherGroup): string {
    return scheduleText(group.schedules);
  }

  protected date(value: string): string {
    return formatDate(value);
  }
}
